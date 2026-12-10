using System.Text.Json;
using System.Threading.Channels;
using Ledgerline.Domain.Abstractions;
using Ledgerline.Domain.Platform;
using Ledgerline.Infrastructure.Logging;
using Ledgerline.Infrastructure.Mail;
using Ledgerline.Infrastructure.Postgres;
using Npgsql;
using NpgsqlTypes;

namespace Ledgerline.Infrastructure.ManagementStore;

// The PostgreSQL implementation of state the platform used to keep only in service memory (backups, data residency, runtime log, development outbox); the tables are in the management database (Sql/0001_management.sql).
// The behavior of the methods corresponds one to one to the in-memory implementation; each method queries the table directly.

/// A small helper: one command with positional parameters ($1, $2 ...).
static class PgSql
{
    public static NpgsqlCommand Cmd(NpgsqlConnection c, string sql, params object?[] ps)
    {
        var cmd = new NpgsqlCommand(sql, c);
        foreach (var p in ps) cmd.Parameters.Add(new NpgsqlParameter { Value = p ?? DBNull.Value });
        return cmd;
    }

    public static NpgsqlParameter Bytes(byte[]? v) => new() { NpgsqlDbType = NpgsqlDbType.Bytea, Value = (object?)v ?? DBNull.Value };
}

/// Backups are stored in mgmt.book_backup: the ledger snapshot, the copy of the book's registry row, and the module table content, one column each.
public sealed class PostgresBackupStore(PgDatabase db) : IBackupStore
{
    const string Meta = "backup_id, source_book_id, source_book_code, source_book_name, created_at_utc, size_bytes, sha256, is_automatic, notes";

    public void Save(StoredBackup b)
    {
        using var c = db.Source.OpenConnection();
        using var cmd = new NpgsqlCommand(
            "insert into mgmt.book_backup (" + Meta + ", snapshot_utf8, source_book_json, module_data) " +
            "values ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11, $12) " +
            "on conflict (backup_id) do update set source_book_id = excluded.source_book_id, source_book_code = excluded.source_book_code, " +
            "source_book_name = excluded.source_book_name, created_at_utc = excluded.created_at_utc, size_bytes = excluded.size_bytes, " +
            "sha256 = excluded.sha256, is_automatic = excluded.is_automatic, notes = excluded.notes, snapshot_utf8 = excluded.snapshot_utf8, " +
            "source_book_json = excluded.source_book_json, module_data = excluded.module_data", c);
        var m = b.Meta;
        foreach (var v in new object?[] { m.BackupId, m.SourceBookId, m.SourceBookCode, m.SourceBookName, m.CreatedAtUtc, m.SizeBytes, m.Sha256, m.IsAutomatic, m.Notes })
            cmd.Parameters.Add(new NpgsqlParameter { Value = v ?? DBNull.Value });
        cmd.Parameters.Add(PgSql.Bytes(b.SnapshotUtf8));
        cmd.Parameters.Add(new NpgsqlParameter { Value = JsonSerializer.Serialize(b.SourceBook) });
        cmd.Parameters.Add(PgSql.Bytes(b.ModuleData));
        cmd.ExecuteNonQuery();
    }

    public StoredBackup? Find(string backupId)
    {
        using var c = db.Source.OpenConnection();
        // Backup ids are case-insensitive (like the dictionary of the in-memory version).
        using var cmd = PgSql.Cmd(c, "select " + Meta + ", snapshot_utf8, source_book_json, module_data from mgmt.book_backup where lower(backup_id) = lower($1)", backupId);
        using var r = cmd.ExecuteReader();
        if (!r.Read()) return null;
        var book = JsonSerializer.Deserialize<BookRecord>(r.GetString(10)) ?? new BookRecord();
        return new StoredBackup(ReadMeta(r), (byte[])r.GetValue(9), book, r.IsDBNull(11) ? null : (byte[])r.GetValue(11));
    }

    public IReadOnlyList<BookBackupRecord> List(int? bookId = null)
    {
        using var c = db.Source.OpenConnection();
        // backup_id uses collate "C": consistent with the Ordinal comparison of the in-memory version.
        using var cmd = PgSql.Cmd(c, "select " + Meta + " from mgmt.book_backup where $1::integer is null or source_book_id = $1 " +
                                     "order by created_at_utc desc, backup_id collate \"C\" desc", bookId);
        using var r = cmd.ExecuteReader();
        var list = new List<BookBackupRecord>();
        while (r.Read()) list.Add(ReadMeta(r));
        return list;
    }

    public bool Delete(string backupId)
    {
        using var c = db.Source.OpenConnection();
        using var cmd = PgSql.Cmd(c, "delete from mgmt.book_backup where lower(backup_id) = lower($1)", backupId);
        return cmd.ExecuteNonQuery() > 0;
    }

    public int Prune(int bookId, int keepCount)
    {
        using var c = db.Source.OpenConnection();
        using var cmd = PgSql.Cmd(c,
            "delete from mgmt.book_backup where backup_id in (select backup_id from mgmt.book_backup where source_book_id = $1 " +
            "order by created_at_utc desc, backup_id collate \"C\" desc offset $2)", bookId, keepCount);
        return cmd.ExecuteNonQuery();
    }

    static BookBackupRecord ReadMeta(NpgsqlDataReader r) => new(
        BackupId: r.GetString(0),
        SourceBookId: r.GetInt32(1),
        SourceBookCode: r.IsDBNull(2) ? "" : r.GetString(2),
        SourceBookName: r.IsDBNull(3) ? "" : r.GetString(3),
        CreatedAtUtc: r.GetDateTime(4),
        SizeBytes: r.GetInt64(5),
        Sha256: r.IsDBNull(6) ? "" : r.GetString(6),
        IsAutomatic: !r.IsDBNull(7) && r.GetBoolean(7),
        Notes: r.IsDBNull(8) ? "" : r.GetString(8));
}

/// Data residency regions that were explicitly assigned are in mgmt.book_residency, one row per book.
public sealed class PostgresResidencyStore(PgDatabase db) : IResidencyStore
{
    public BookResidencyAssignment? Find(int bookId)
    {
        using var c = db.Source.OpenConnection();
        using var cmd = PgSql.Cmd(c,
            "select book_id, book_code, region_code, database_shard, encryption_at_rest, assigned_at_utc, notes from mgmt.book_residency where book_id = $1", bookId);
        using var r = cmd.ExecuteReader();
        if (!r.Read()) return null;
        return new BookResidencyAssignment(
            r.GetInt32(0), r.IsDBNull(1) ? "" : r.GetString(1), r.GetString(2), r.GetString(3), r.GetBoolean(4),
            r.GetDateTime(5), r.IsDBNull(6) ? "" : r.GetString(6));
    }

    public void Save(BookResidencyAssignment a)
    {
        using var c = db.Source.OpenConnection();
        using var cmd = PgSql.Cmd(c,
            "insert into mgmt.book_residency (book_id, book_code, region_code, database_shard, encryption_at_rest, assigned_at_utc, notes) " +
            "values ($1, $2, $3, $4, $5, $6, $7) on conflict (book_id) do update set book_code = excluded.book_code, " +
            "region_code = excluded.region_code, database_shard = excluded.database_shard, encryption_at_rest = excluded.encryption_at_rest, " +
            "assigned_at_utc = excluded.assigned_at_utc, notes = excluded.notes",
            a.BookId, a.BookCode, a.RegionCode, a.DatabaseShard, a.EncryptionAtRest, a.AssignedAtUtc, a.Notes);
        cmd.ExecuteNonQuery();
    }
}

/// The runtime log is in mgmt.runtime_log: append-only, keeping at most the latest 2000 entries (like the in-memory ring buffer).
/// Every log entry goes through here, so writing to the database is done in batches in the background: Append only takes an id (issued in order in the program) and enqueues; the background writes a batch every half second, and the queue is written out before a query.
public sealed class PostgresRuntimeLogStore : IRuntimeLogStore, IDisposable
{
    readonly PgDatabase _db;
    readonly int _capacity;
    readonly Channel<LogRecordEntry> _queue = Channel.CreateUnbounded<LogRecordEntry>();
    readonly object _flushLock = new();
    readonly CancellationTokenSource _stop = new();
    readonly Task _loop;
    long _lastId;

    public PostgresRuntimeLogStore(PgDatabase db, int capacity = InMemoryRuntimeLogStore.DefaultCapacity)
    {
        _db = db;
        _capacity = Math.Clamp(capacity, 100, 50_000);
        using (var c = db.Source.OpenConnection())
        using (var cmd = new NpgsqlCommand("select coalesce(max(id), 0) from mgmt.runtime_log", c))
            _lastId = Convert.ToInt64(cmd.ExecuteScalar());
        _loop = Task.Run(async () =>
        {
            while (!_stop.IsCancellationRequested)
            {
                try { await Task.Delay(500, _stop.Token); } catch (OperationCanceledException) { break; }
                Flush();
            }
        });
    }

    public LogRecordEntry Append(string level, string category, string message, string? exception = null)
    {
        var entry = new LogRecordEntry(
            Id: Interlocked.Increment(ref _lastId),
            TimestampUtc: DateTime.UtcNow,
            Level: InMemoryRuntimeLogStore.NormalizeLevel(level),
            Category: category?.Trim() ?? "",
            Message: message ?? "",
            Exception: string.IsNullOrWhiteSpace(exception) ? null : exception);
        _queue.Writer.TryWrite(entry);
        return entry;
    }

    public IReadOnlyList<LogRecordEntry> Query(string? minLevel = null, string? categoryPrefix = null, int limit = 100)
    {
        Flush();
        var minRank = string.IsNullOrWhiteSpace(minLevel) ? 0 : InMemoryRuntimeLogStore.LevelRank(minLevel);
        var prefix = categoryPrefix?.Trim();
        var take = Math.Clamp(limit, 1, _capacity);

        using var c = _db.Source.OpenConnection();
        using var cmd = PgSql.Cmd(c,
            "select id, timestamp_utc, level, category, message, exception from mgmt.runtime_log " +
            "where level_rank >= $1 and ($2::text is null or starts_with(lower(category), lower($2))) order by id desc limit $3",
            (short)minRank, string.IsNullOrEmpty(prefix) ? null : prefix, take);
        using var r = cmd.ExecuteReader();
        var list = new List<LogRecordEntry>();
        while (r.Read())
            list.Add(new LogRecordEntry(r.GetInt64(0), r.GetDateTime(1), r.GetString(2), r.GetString(3), r.GetString(4), r.IsDBNull(5) ? null : r.GetString(5)));
        return list;
    }

    /// Write the queued logs to the database in a batch, then delete old logs beyond the capacity. If it cannot be written the batch is dropped (the log must not drag the program down in return).
    void Flush()
    {
        lock (_flushLock)
        {
            var batch = new List<LogRecordEntry>();
            while (_queue.Reader.TryRead(out var e)) batch.Add(e);
            if (batch.Count == 0) return;
            try
            {
                using var c = _db.Source.OpenConnection();
                using (var w = c.BeginBinaryImport("copy mgmt.runtime_log (id, timestamp_utc, level_rank, level, category, message, exception) from stdin (format binary)"))
                {
                    foreach (var e in batch)
                    {
                        w.StartRow();
                        w.Write(e.Id, NpgsqlDbType.Bigint);
                        w.Write(DateTime.SpecifyKind(e.TimestampUtc, DateTimeKind.Utc), NpgsqlDbType.TimestampTz);
                        w.Write((short)InMemoryRuntimeLogStore.LevelRank(e.Level), NpgsqlDbType.Smallint);
                        w.Write(e.Level, NpgsqlDbType.Text);
                        w.Write(e.Category, NpgsqlDbType.Text);
                        w.Write(e.Message, NpgsqlDbType.Text);
                        if (e.Exception == null) w.WriteNull(); else w.Write(e.Exception, NpgsqlDbType.Text);
                    }
                    w.Complete();
                }
                using var del = PgSql.Cmd(c, "delete from mgmt.runtime_log where id <= $1", batch[^1].Id - _capacity);
                del.ExecuteNonQuery();
            }
            catch
            {
                // A failure to write the log to the database must not affect the running of the program
            }
        }
    }

    public void Dispose()
    {
        _stop.Cancel();
        try { _loop.Wait(1000); } catch { }
        Flush();
    }
}

/// The development outbox is in mgmt.outbox_mail: append-only, keeping at most the latest 2000 mails.
public sealed class PostgresOutboxMailStore(PgDatabase db) : IOutboxMailStore
{
    public void Add(DispatchedEmail mail, int keep)
    {
        using var c = db.Source.OpenConnection();
        using var tx = c.BeginTransaction();
        using (var cmd = new NpgsqlCommand("insert into mgmt.outbox_mail (account_code, dispatched_at_utc, message) values ($1, $2, $3)", c, tx))
        {
            cmd.Parameters.Add(new NpgsqlParameter { Value = mail.AccountCode });
            cmd.Parameters.Add(new NpgsqlParameter { Value = mail.DispatchedAtUtc });
            cmd.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Jsonb, Value = JsonSerializer.Serialize(mail.Message) });
            cmd.ExecuteNonQuery();
        }
        using (var cmd = new NpgsqlCommand("delete from mgmt.outbox_mail where id <= (select max(id) from mgmt.outbox_mail) - $1", c, tx))
        {
            cmd.Parameters.Add(new NpgsqlParameter { Value = keep });
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
    }

    public IReadOnlyList<DispatchedEmail> List()
    {
        using var c = db.Source.OpenConnection();
        using var cmd = new NpgsqlCommand("select account_code, dispatched_at_utc, message::text from mgmt.outbox_mail order by id", c);
        using var r = cmd.ExecuteReader();
        var list = new List<DispatchedEmail>();
        while (r.Read())
            list.Add(new DispatchedEmail(r.GetString(0), JsonSerializer.Deserialize<EmailMessage>(r.GetString(2))!, r.GetDateTime(1)));
        return list;
    }
}

/// In-app notifications are in mgmt.user_notification, personal preferences in mgmt.notification_setting.
public sealed class PostgresNotificationStore(PgDatabase db) : INotificationStore
{
    readonly PgEntity<UserNotification> _n = new(db, "user_notification", x => x.Id, (x, id) => x.Id = id);
    readonly PgEntity<MyNotificationSetting> _s = new(db, "notification_setting");

    public UserNotification Add(UserNotification item, int maxStored)
    {
        var copy = item.Clone();
        copy.Id = 0; // The auto-increment id is given by the database
        _n.Insert(copy);
        // Over the limit: delete the excess in the order "closed first, read first, oldest first" (same as the in-memory version).
        _n.Execute(
            "delete from mgmt.user_notification where id in (select id from mgmt.user_notification " +
            "order by dismissed desc, is_read desc, created_at_utc asc, id asc " +
            "limit greatest((select count(*) from mgmt.user_notification) - $1, 0))", (long)maxStored);
        return copy.Clone();
    }

    public IReadOnlyList<UserNotification> List(int userId, bool unreadOnly, bool includeDismissed, string? categoryFilter, int take)
    {
        var where = new List<string> { "user_id = $1" };
        var ps = new List<object?> { userId };
        if (!includeDismissed) where.Add("not dismissed");
        if (unreadOnly) where.Add("not is_read");
        if (categoryFilter != null) { ps.Add(categoryFilter); where.Add($"lower(category) = lower(${ps.Count})"); }
        return _n.Many(string.Join(" and ", where), "created_at_utc desc, id desc", take, ps.ToArray());
    }

    public int UnreadCount(int userId)
    {
        using var c = db.Source.OpenConnection();
        using var cmd = PgSql.Cmd(c, "select count(*) from mgmt.user_notification where user_id = $1 and not is_read and not dismissed", userId);
        return Convert.ToInt32(cmd.ExecuteScalar());
    }

    public UserNotification? MarkRead(int userId, long notificationId, DateTime nowUtc) =>
        _n.Raw("update mgmt.user_notification set read_at_utc = case when is_read then read_at_utc else $3 end, is_read = true " +
               "where id = $1 and user_id = $2 returning " + _n.Table.ColumnList, notificationId, userId, nowUtc).FirstOrDefault();

    public int MarkAllRead(int userId, string? categoryFilter, DateTime nowUtc) =>
        categoryFilter == null
            ? _n.Execute("update mgmt.user_notification set is_read = true, read_at_utc = $2 where user_id = $1 and not is_read and not dismissed", userId, nowUtc)
            : _n.Execute("update mgmt.user_notification set is_read = true, read_at_utc = $2 where user_id = $1 and not is_read and not dismissed and lower(category) = lower($3)",
                userId, nowUtc, categoryFilter);

    public bool Dismiss(int userId, long notificationId, DateTime nowUtc) =>
        _n.Execute("update mgmt.user_notification set dismissed = true, read_at_utc = case when is_read then read_at_utc else $3 end, is_read = true " +
                   "where id = $1 and user_id = $2", notificationId, userId, nowUtc) > 0;

    public int PurgeOlderThan(DateTime cutoffUtc, bool dryRun, int? bookId)
    {
        if (dryRun)
        {
            using var c = db.Source.OpenConnection();
            using var cmd = PgSql.Cmd(c, "select count(*) from mgmt.user_notification where created_at_utc < $1 and ($2::integer is null or book_id = $2)", cutoffUtc, bookId);
            return Convert.ToInt32(cmd.ExecuteScalar());
        }
        return _n.Execute("delete from mgmt.user_notification where created_at_utc < $1 and ($2::integer is null or book_id = $2)", cutoffUtc, bookId);
    }

    public IReadOnlyList<MyNotificationSetting> Settings(int userId) => _s.Many("user_id = $1", "category", null, userId);

    public MyNotificationSetting? Setting(int userId, string category) => _s.One("user_id = $1 and category = $2", userId, category);

    public void PutSetting(MyNotificationSetting setting) => _s.Upsert(setting.Clone());
}

/// Retention policies are in mgmt.retention_policy.
public sealed class PostgresRetentionPolicyStore(PgDatabase db) : IRetentionPolicyStore
{
    readonly PgEntity<RetentionPolicy> _t = new(db, "retention_policy", p => p.Id, (p, id) => p.Id = (int)id);

    public IReadOnlyList<RetentionPolicy> All() => _t.Many(null, "id");

    public RetentionPolicy? Find(int id) => _t.One("id = $1", id);

    public RetentionPolicy? FindByTarget(RetentionTarget target, int? bookId) =>
        _t.One("target = $1 and book_id is not distinct from $2::integer", target.ToString(), bookId);

    public RetentionPolicy Add(RetentionPolicy policy)
    {
        var copy = policy.Clone();
        copy.Id = 0; // The auto-increment id is given by the database
        _t.Insert(copy);
        return copy.Clone();
    }

    public void Save(RetentionPolicy policy) => _t.Update(policy.Clone());
}
