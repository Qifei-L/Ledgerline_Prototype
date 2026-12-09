using System.Diagnostics;
using Ledgerline.Domain.Tables;
using Npgsql;

namespace Ledgerline.Infrastructure.Postgres;

/// 直连模式一次操作用的库连接：连接、事务、账套 schema。数据库表对象都挂在它上面；操作结束前（保存时）统一 Flush。
public sealed class PgOpContext(NpgsqlConnection conn, NpgsqlTransaction tx, string schema, PgCatalog catalog)
{
    public NpgsqlConnection Conn { get; } = conn;
    public NpgsqlTransaction Tx { get; } = tx;
    public string Schema { get; } = schema;
    public PgCatalog Catalog { get; } = catalog;

    readonly List<IPgTable> _tables = new();
    public IReadOnlyList<IPgTable> Tables => _tables;
    public void Add(IPgTable t) => _tables.Add(t);

    /// 所有数据库表对象把新增和改动的行写进库（在同一个事务里）。
    public void FlushAll()
    {
        foreach (var t in _tables) t.Flush();
    }
}

public interface IPgTable : IDbBacked
{
    /// 对应的表名（这张表不再从快照整表读写）。
    string TableName { get; }
    void Flush();
}

/// 整表扫描日志：直连模式下每次 ScanAll() 都记一行（表名 + 调用点），看哪些地方还在整表扫描。
/// 默认不输出；环境变量 LEDGERLINE_SCANLOG=1 时写到 Console，也可以给 Sink 挂别的处理。
public static class PgScanLog
{
    public static Action<string>? Sink { get; set; } =
        Environment.GetEnvironmentVariable("LEDGERLINE_SCANLOG") == "1" ? Console.Error.WriteLine : null;

    public static void ScanAll(string table)
    {
        if (Sink == null) return;
        var site = new StackTrace(2, true).GetFrames()
            .Select(f => f.GetMethod())
            .FirstOrDefault(m => m?.DeclaringType is { } t && t.Namespace is { } ns
                && !ns.StartsWith("Ledgerline.Infrastructure.Postgres", StringComparison.Ordinal)
                && !ns.StartsWith("Ledgerline.Domain.Tables", StringComparison.Ordinal)
                && !ns.StartsWith("System", StringComparison.Ordinal));
        Sink($"[scan-all] {table} <- {site?.DeclaringType?.Name}.{site?.Name}");
    }
}

/// 追加型表（行号 = 位置）的数据库实现的公共部分。
///   · 身份表：一行（按 No）在一次操作里只有一个对象，查两次拿到同一个。
///   · 新增的行先放在待写缓冲里，Flush 时 INSERT；之后的原地修改不靠 Touch 发现：
///     Flush 时对身份表里所有已载入的行重新生成数据库行，和载入 / 上次写入时的行比较，不同的才 UPDATE。
///   · 任何聚合 / 范围查询之前先 Flush 这张表，保证 SQL 看得到本次操作里的新增和改动。
///   · TrimTo(count)（撤销 / 试过账回滚）= delete where no > count，同时丢掉身份表里那些行。
///   · Count 缓存在对象里：第一次取 max(no)，Add 加一，TrimTo 设回；操作内加了账套锁，没有别人改。
public abstract class PgAppendTable<T> : IAppendTable<T>, IPgTable where T : class
{
    protected readonly PgOpContext Ctx;
    protected readonly PgTableInfo Info;
    protected readonly PgMap<T> Map;
    readonly Func<T, int> _noOf;
    readonly int _posIdx;
    readonly Dictionary<int, T> _loaded = new();
    readonly Dictionary<int, object?[]> _rows = new();
    readonly List<T> _pending = new();
    int? _count;
    bool _cleared;

    protected PgAppendTable(PgOpContext ctx, string table, Func<T, int> noOf)
    {
        Ctx = ctx;
        Info = ctx.Catalog[table];
        Map = new PgMap<T>(Info);
        _noOf = noOf;
        _posIdx = Info.TryIndex("pos") ?? -1;
        ctx.Add(this);
    }

    public string TableName => Info.Name;
    string Q => PgRows.Q(Ctx.Schema, Info.Name);

    public int Count => _count ??= ReadCount();

    int ReadCount()
    {
        using var cmd = new NpgsqlCommand($"select coalesce(max(no), 0) from {Q}", Ctx.Conn, Ctx.Tx);
        return Convert.ToInt32(cmd.ExecuteScalar());
    }

    public void Add(T row)
    {
        var no = _noOf(row);
        _count = Math.Max(Count, no);
        _loaded[no] = row;
        _pending.Add(row);
    }

    public T? Find(int no)
    {
        if (no < 1) return null;
        if (_loaded.TryGetValue(no, out var hit)) return hit;
        if (no > Count) return null;
        return Query($"where no = {no}").FirstOrDefault();
    }

    public T? Last() => Count == 0 ? null : Find(Count);

    /// 取行：号不在范围内抛 ArgumentOutOfRangeException（和以前 List 下标一样）。
    protected T GetOrThrow(int no) => Find(no) ?? throw new ArgumentOutOfRangeException(nameof(no));

    public IEnumerable<T> ScanAll()
    {
        PgScanLog.ScanAll(Info.Name);
        return Query("");
    }

    public IReadOnlyList<T> After(int count) => Query($"where no > {count}");

    public void ReplaceAll(IEnumerable<T> rows)
    {
        _loaded.Clear();
        _rows.Clear();
        _pending.Clear();
        _cleared = true;
        _count = 0;
        foreach (var r in rows) Add(r);
    }

    public void TrimTo(int count)
    {
        if (Count <= count) return;
        _pending.RemoveAll(r => _noOf(r) > count);
        foreach (var no in _loaded.Keys.Where(n => n > count).ToList()) _loaded.Remove(no);
        foreach (var no in _rows.Keys.Where(n => n > count).ToList()) _rows.Remove(no);
        Exec($"delete from {Q} where no > {count}");
        _count = count;
    }

    /// 带条件的查询：先 Flush，再 select，每一行换成身份表里的对象（没载入过的新造并登记）。order 缺省按 no。
    protected List<T> Query(string where, string? order = null, params (string Name, object? Value)[] args) =>
        QueryCore(where, order, null, args);

    /// 只要第一行（order 要给）：limit 1。
    protected T? QueryOne(string where, string order, params (string Name, object? Value)[] args) =>
        QueryCore(where, order, 1, args).FirstOrDefault();

    List<T> QueryCore(string where, string? order, int? limit, (string Name, object? Value)[] args)
    {
        Flush();
        var sql = $"select {Info.ColumnList} from {Q} {where} order by {order ?? "no"}" + (limit is { } lim ? $" limit {lim}" : "");
        var rows = new List<object?[]>();
        using (var cmd = new NpgsqlCommand(sql, Ctx.Conn, Ctx.Tx))
        {
            foreach (var (n, v) in args) cmd.Parameters.AddWithValue(n, v ?? DBNull.Value);
            using var r = cmd.ExecuteReader();
            var cols = Info.Columns.Length;
            while (r.Read())
            {
                var row = new object?[cols];
                for (var i = 0; i < cols; i++) row[i] = r.IsDBNull(i) ? null : r.GetValue(i);
                rows.Add(row);
            }
        }
        return rows.Select(Identity).ToList();
    }

    T Identity(object?[] row)
    {
        var no = Convert.ToInt32(row[Info.Index("no")]);
        if (_loaded.TryGetValue(no, out var hit)) return hit;
        var obj = Map.FromRow(row);
        _loaded[no] = obj;
        _rows[no] = row;
        return obj;
    }

    /// 一个属性值换成这一列的数据库值（查询参数）。
    protected object? Db(string column, object? value) => Map.ToDb(column, value);

    protected decimal ScalarDecimal(string sql, params (string Name, object? Value)[] args) =>
        Scalar(sql, args) is { } v ? Convert.ToDecimal(v) : 0m;

    protected int ScalarInt(string sql, params (string Name, object? Value)[] args) =>
        Scalar(sql, args) is { } v ? Convert.ToInt32(v) : 0;

    protected bool Exists(string where, params (string Name, object? Value)[] args) =>
        Scalar($"select exists (select 1 from {Q} {where})", args) is true;

    protected string Table => Q;

    /// 一个标量查询（聚合）：先 Flush。
    protected object? Scalar(string sql, params (string Name, object? Value)[] args)
    {
        Flush();
        using var cmd = new NpgsqlCommand(sql, Ctx.Conn, Ctx.Tx);
        foreach (var (n, v) in args) cmd.Parameters.AddWithValue(n, v ?? DBNull.Value);
        var res = cmd.ExecuteScalar();
        return res is DBNull ? null : res;
    }

    void Exec(string sql)
    {
        using var cmd = new NpgsqlCommand(sql, Ctx.Conn, Ctx.Tx);
        cmd.ExecuteNonQuery();
    }

    object?[] RowOf(T obj, int no)
    {
        var row = Map.ToRow(obj);
        if (_posIdx >= 0) row[_posIdx] = no - 1;
        return row;
    }

    public void Flush()
    {
        if (_cleared)
        {
            Exec($"delete from {Q}");
            _cleared = false;
        }

        List<object?[]>? updates = null;
        foreach (var (no, old) in _rows.ToList())
        {
            var now = RowOf(_loaded[no], no);
            if (PgRows.Same(old, now)) continue;
            (updates ??= new()).Add(now);
            _rows[no] = now;
        }
        if (updates != null) PgRows.Update(Ctx.Conn, Ctx.Tx, Ctx.Schema, Info, updates);

        if (_pending.Count > 0)
        {
            var inserts = new List<object?[]>();
            foreach (var obj in _pending)
            {
                var no = _noOf(obj);
                var row = RowOf(obj, no);
                inserts.Add(row);
                _rows[no] = row;
            }
            _pending.Clear();
            PgRows.Insert(Ctx.Conn, Ctx.Schema, Info, inserts);
        }
    }

    // 简单的两列 / 三列 / 一列整数的结果；先 Flush 再查。
    protected List<(T1, T2)> Pairs<T1, T2>(string sql, (string, object?)[] args)
    {
        var res = new List<(T1, T2)>();
        Flush();
        using var cmd = new Npgsql.NpgsqlCommand(sql, Ctx.Conn, Ctx.Tx);
        foreach (var (n, v) in args) cmd.Parameters.AddWithValue(n, v ?? DBNull.Value);
        using var r = cmd.ExecuteReader();
        while (r.Read()) res.Add(((T1)Convert.ChangeType(r.GetValue(0), typeof(T1)), (T2)Convert.ChangeType(r.GetValue(1), typeof(T2))));
        return res;
    }

    protected List<(int, int, decimal)> Triples(string sql)
    {
        var res = new List<(int, int, decimal)>();
        Flush();
        using var cmd = new Npgsql.NpgsqlCommand(sql, Ctx.Conn, Ctx.Tx);
        using var r = cmd.ExecuteReader();
        while (r.Read()) res.Add((r.GetInt32(0), r.GetInt32(1), r.GetDecimal(2)));
        return res;
    }

    protected List<int> Ints(string sql)
    {
        var res = new List<int>();
        Flush();
        using var cmd = new Npgsql.NpgsqlCommand(sql, Ctx.Conn, Ctx.Tx);
        using var r = cmd.ExecuteReader();
        while (r.Read()) res.Add(r.GetInt32(0));
        return res;
    }
}
