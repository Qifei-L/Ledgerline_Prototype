using System.Diagnostics;
using Npgsql;

namespace Ledgerline.Infrastructure.Postgres;

/// 调试用计数器（直连模式压测用，默认关闭）：数据库语句条数、从数据库读回的行数。
/// 语句条数来自 Npgsql 的 Activity（每条命令一个）；行数在各读取循环里累加（PgStats.Read 代替 reader.Read）。
public static class PgStats
{
    static long _rows, _statements;
    static ActivityListener? _listener;

    public static bool Enabled { get; private set; }

    public static void Enable()
    {
        if (Enabled) return;
        Enabled = true;
        _listener = new ActivityListener
        {
            ShouldListenTo = s => s.Name == "Npgsql",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.PropagationData,
            ActivityStopped = a => { if (a.OperationName == "postgresql") Interlocked.Increment(ref _statements); },
        };
        ActivitySource.AddActivityListener(_listener);
    }

    public static long Rows => Interlocked.Read(ref _rows);
    public static long Statements => Interlocked.Read(ref _statements);

    /// 等于 reader.Read()；开着计数时顺手记一行。
    public static bool Read(NpgsqlDataReader r)
    {
        var ok = r.Read();
        if (ok && Enabled)
        {
            Interlocked.Increment(ref _rows);
            if (TrackSql)
            {
                var sql = r.Statements.Count > 0 ? r.Statements[0].CommandText : "?";
                lock (BySql)
                {
                    var n = BySql[sql] = BySql.GetValueOrDefault(sql) + 1;
                    if (n == 3000) Stacks[sql] = Environment.StackTrace;
                }
            }
        }
        return ok;
    }

    /// 按语句文字累计读回的行数（排查哪条语句读得多时才开）。
    public static bool TrackSql { get; set; }
    public static readonly Dictionary<string, long> BySql = new();
    /// 某条语句读到第 3000 行时的调用栈（找整表扫描是谁发起的）。
    public static readonly Dictionary<string, string> Stacks = new();
}
