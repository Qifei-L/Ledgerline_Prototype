using Ledgerline.Domain.Abstractions;
using Ledgerline.Infrastructure.Postgres;
using Npgsql;
using NpgsqlTypes;

namespace Ledgerline.Infrastructure.ManagementStore;

/// 遥测状态存在管理库：mgmt.telemetry_state（总计，一行）、mgmt.telemetry_route（每条路由的累计 + 最近样本数组）、
/// mgmt.telemetry_slow_operation（慢操作）。只在启动时读、后台每 60 秒写，请求路径不碰数据库。
public sealed class PostgresTelemetryStore(PgDatabase db) : ITelemetryStore
{
    public bool IsPersistent => true;

    static DateTime Utc(DateTime t) => DateTime.SpecifyKind(t, DateTimeKind.Utc);

    public TelemetryState? Load()
    {
        using var c = db.Source.OpenConnection();

        DateTime started;
        long totalRequests, totalErrors, totalMicros, nextSlowId;
        using (var cmd = PgSql.Cmd(c,
            "select started_at_utc, total_requests, total_errors, total_duration_micros, next_slow_id from mgmt.telemetry_state where id = 1"))
        using (var r = cmd.ExecuteReader())
        {
            if (!r.Read()) return null;
            started = Utc(r.GetDateTime(0));
            totalRequests = r.GetInt64(1);
            totalErrors = r.GetInt64(2);
            totalMicros = r.GetInt64(3);
            nextSlowId = r.GetInt64(4);
        }

        var routes = new List<TelemetryRouteState>();
        using (var cmd = PgSql.Cmd(c,
            "select route_key, total_count, error_count, total_duration_ms, max_ms, last_seen_utc, samples from mgmt.telemetry_route order by route_key"))
        using (var r = cmd.ExecuteReader())
            while (r.Read())
                routes.Add(new TelemetryRouteState(r.GetString(0), r.GetInt64(1), r.GetInt64(2), r.GetDouble(3), r.GetDouble(4),
                    Utc(r.GetDateTime(5)), r.GetFieldValue<double[]>(6)));

        var slow = new List<SlowOperationEntry>();
        using (var cmd = PgSql.Cmd(c,
            "select id, operation, route, status_code, duration_ms, is_error, detail, timestamp_utc from mgmt.telemetry_slow_operation order by id"))
        using (var r = cmd.ExecuteReader())
            while (r.Read())
                slow.Add(new SlowOperationEntry(r.GetInt64(0), r.GetString(1), r.IsDBNull(2) ? null : r.GetString(2),
                    r.IsDBNull(3) ? null : r.GetInt32(3), r.GetDouble(4), r.GetBoolean(5), r.IsDBNull(6) ? null : r.GetString(6),
                    Utc(r.GetDateTime(7))));

        return new TelemetryState(started, totalRequests, totalErrors, totalMicros, nextSlowId, routes, slow);
    }

    public void Save(TelemetryState s)
    {
        using var c = db.Source.OpenConnection();
        using var tx = c.BeginTransaction();

        using (var cmd = PgSql.Cmd(c,
            "insert into mgmt.telemetry_state (id, started_at_utc, total_requests, total_errors, total_duration_micros, next_slow_id, saved_at_utc) " +
            "values (1, $1, $2, $3, $4, $5, $6) on conflict (id) do update set started_at_utc = excluded.started_at_utc, " +
            "total_requests = excluded.total_requests, total_errors = excluded.total_errors, " +
            "total_duration_micros = excluded.total_duration_micros, next_slow_id = excluded.next_slow_id, saved_at_utc = excluded.saved_at_utc",
            Utc(s.StartedAtUtc), s.TotalRequests, s.TotalErrors, s.TotalDurationMicros, s.NextSlowId, DateTime.UtcNow))
        {
            cmd.Transaction = tx;
            cmd.ExecuteNonQuery();
        }

        // 路由：覆盖累计数字、整体替换样本；快照里没有的路由（被重置掉的）删掉。
        using (var cmd = PgSql.Cmd(c, "delete from mgmt.telemetry_route where route_key <> all ($1)", (object)s.Routes.Select(r => r.RouteKey).ToArray()))
        {
            cmd.Transaction = tx;
            cmd.ExecuteNonQuery();
        }
        foreach (var r in s.Routes)
        {
            using var cmd = PgSql.Cmd(c,
                "insert into mgmt.telemetry_route (route_key, total_count, error_count, total_duration_ms, max_ms, last_seen_utc, samples) " +
                "values ($1, $2, $3, $4, $5, $6, $7) on conflict (route_key) do update set total_count = excluded.total_count, " +
                "error_count = excluded.error_count, total_duration_ms = excluded.total_duration_ms, max_ms = excluded.max_ms, " +
                "last_seen_utc = excluded.last_seen_utc, samples = excluded.samples",
                r.RouteKey, r.TotalCount, r.ErrorCount, r.TotalDurationMs, r.MaxMs, Utc(r.LastSeenUtc), r.Samples);
            cmd.Transaction = tx;
            cmd.ExecuteNonQuery();
        }

        // 慢操作：先裁掉被环挤出去的（编号比快照里最小的还小；快照空 = 全清），再追加编号比库里最大的还大的。
        long maxStored;
        using (var cmd = PgSql.Cmd(c, "select coalesce(max(id), 0) from mgmt.telemetry_slow_operation"))
        {
            cmd.Transaction = tx;
            maxStored = Convert.ToInt64(cmd.ExecuteScalar());
        }
        using (var cmd = PgSql.Cmd(c, "delete from mgmt.telemetry_slow_operation where id < $1",
            s.SlowOperations.Count == 0 ? long.MaxValue : s.SlowOperations.Min(o => o.Id)))
        {
            cmd.Transaction = tx;
            cmd.ExecuteNonQuery();
        }
        foreach (var o in s.SlowOperations.Where(o => o.Id > maxStored))
        {
            using var cmd = PgSql.Cmd(c,
                "insert into mgmt.telemetry_slow_operation (id, operation, route, status_code, duration_ms, is_error, detail, timestamp_utc) " +
                "values ($1, $2, $3, $4, $5, $6, $7, $8) on conflict (id) do nothing",
                o.Id, o.Operation, o.Route, o.StatusCode, o.DurationMs, o.IsError, o.Detail, Utc(o.TimestampUtc));
            cmd.Transaction = tx;
            cmd.ExecuteNonQuery();
        }

        tx.Commit();
    }
}
