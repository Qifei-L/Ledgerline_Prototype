using System.Diagnostics;
using Npgsql;

namespace Ledgerline.Infrastructure.Postgres;

/// Debug counters (for direct mode stress tests, off by default): number of database statements, number of rows read back from the database.
/// The number of statements comes from the Activity of Npgsql (one per command); the number of rows is accumulated in each read loop (PgStats.Read replaces reader.Read).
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

    /// Equal to reader.Read(); when counting is on, one row is also recorded.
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

    /// The number of rows read back, accumulated by statement text (only turned on when investigating which statement reads a lot).
    public static bool TrackSql { get; set; }
    public static readonly Dictionary<string, long> BySql = new();
    /// The call stack when a statement reads its 3000th row (to find out who started a full table scan).
    public static readonly Dictionary<string, string> Stacks = new();
}
