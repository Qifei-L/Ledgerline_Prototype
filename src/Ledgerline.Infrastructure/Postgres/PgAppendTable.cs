using System.Diagnostics;
using Ledgerline.Domain.Tables;
using Npgsql;

namespace Ledgerline.Infrastructure.Postgres;

/// 直连模式一次操作用的库连接：连接、事务、账套 schema。数据库表对象都挂在它上面；操作结束前（保存时）统一 Flush。
public sealed class PgOpContext(NpgsqlConnection conn, NpgsqlTransaction tx, string schema, PgCatalog catalog, BookTables books)
{
    /// 表结构 + 子表映射树（行表读写子行用）。
    public BookTables Books { get; } = books;
    public NpgsqlConnection Conn { get; } = conn;
    public NpgsqlTransaction Tx { get; } = tx;
    public string Schema { get; } = schema;
    public PgCatalog Catalog { get; } = catalog;

    readonly List<IPgTable> _tables = new();
    public IReadOnlyList<IPgTable> Tables => _tables;
    public void Add(IPgTable t) => _tables.Add(t);

    /// 所有数据库表对象把新增和改动的行写进库（在同一个事务里）。这是操作结束前的一次：对所有已载入的行再比较一遍（安全网）。
    public void FlushAll()
    {
        foreach (var t in _tables) t.FlushFull();
    }
    /// 业务代码在原地修改一行之前调 Touch（GlBook.Touch），这里记下"这一行可能变了"；之后的 Flush 只比较这些行和新增的行。
    public void MarkDirty(object row)
    {
        foreach (var t in _tables) t.MarkDirty(row);
    }
}

public interface IPgTable : IDbBacked
{
    /// 对应的表名（这张表不再从快照整表读写）。
    string TableName { get; }
    /// 写出新增的行和被 Touch 过的行的改动（每次查询之前调）。
    void Flush();
    /// 操作结束前：另外把所有已载入的行再比较一遍（没有 Touch 的原地修改也不会丢）。
    void FlushFull();
    void MarkDirty(object row);
}

/// 脏行检测的调试检查：环境变量 LEDGERLINE_DIRTYCHECK=1 时，每次 Flush 都把所有已载入的行比较一遍，
/// 发现"没有 Touch 过却变了"的行就记一行（表名 + 行号），用来找漏掉 Touch 的原地修改。
public static class PgDirtyCheck
{
    public static bool On { get; set; } = Environment.GetEnvironmentVariable("LEDGERLINE_DIRTYCHECK") == "1";
    public static Action<string>? Sink { get; set; } = Console.Error.WriteLine;
    public static void Missed(string table, string key) => Sink?.Invoke($"[dirty-miss] {table} {key}");
}

/// 子表（如 gl_entry_parallel）：父对象上的一个子列表，每个子对象一行，键 = 父键列 + 别的列。
public interface IPgChild<T> where T : class
{
    PgTableInfo Info { get; }
    /// 子表里装父行 no 的列（载入时按它 = any(号) 取）。
    string NoColumn { get; }
    /// 父对象现在的子行（整行，父键列和 pos 已填好）。
    List<object?[]> RowsOf(T parent, int no);
    /// 载入时：把子行放回父对象（行已按父键、pos 排好；父没有子行时不调）。
    void Apply(T parent, List<object?[]> rows);
}

/// 子表是 Dictionary&lt;int, decimal&gt;（槽位 → 金额）的子行：gl_entry_parallel、dtl_entry_parallel。
public sealed class PgSlotChild<T> : IPgChild<T> where T : class
{
    readonly Func<T, Dictionary<int, decimal>?> _get;
    readonly Action<T, Dictionary<int, decimal>> _set;
    readonly Action<object?[], T, int> _fillKey;
    readonly int _slot, _amount, _pos;
    public PgTableInfo Info { get; }
    public string NoColumn { get; }

    /// fillKey：把父键列填进子行（参数：子行、父对象、父 no）。
    public PgSlotChild(PgTableInfo info, string noColumn, Action<object?[], T, int> fillKey,
        Func<T, Dictionary<int, decimal>?> get, Action<T, Dictionary<int, decimal>> set)
    {
        Info = info;
        NoColumn = noColumn;
        _fillKey = fillKey;
        _get = get;
        _set = set;
        _slot = info.Index("slot");
        _amount = info.Index("amount");
        _pos = info.Index("pos");
    }

    public List<object?[]> RowsOf(T parent, int no)
    {
        var d = _get(parent);
        var res = new List<object?[]>();
        if (d == null) return res;
        var i = 0;
        foreach (var (slot, amount) in d)
        {
            var row = Info.NewRow();
            _fillKey(row, parent, no);
            row[_slot] = slot;
            row[_pos] = i++;
            row[_amount] = amount;
            res.Add(row);
        }
        return res;
    }

    public void Apply(T parent, List<object?[]> rows) =>
        _set(parent, rows.ToDictionary(r => Convert.ToInt32(r[_slot]), r => Convert.ToDecimal(r[_amount])));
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
        var frames = new StackTrace(2, true).GetFrames()
            .Where(f => f.GetMethod()?.DeclaringType is { } t && t.Namespace is { } ns
                && !ns.StartsWith("Ledgerline.Infrastructure.Postgres", StringComparison.Ordinal)
                && !ns.StartsWith("Ledgerline.Domain.Tables", StringComparison.Ordinal)
                && !ns.StartsWith("System", StringComparison.Ordinal))
            .Take(3)
            .Select(f => $"{f.GetMethod()!.DeclaringType!.Name}.{f.GetMethod()!.Name}@{Path.GetFileName(f.GetFileName())}:{f.GetFileLineNumber()}");
        Sink($"[scan-all] {table} <- {string.Join(" < ", frames)}");
    }
}

/// 追加型表（行号 = 位置）的数据库实现的公共部分。
///   · 身份表：一行（按 No）在一次操作里只有一个对象，查两次拿到同一个。
///   · 新增的行先放在待写缓冲里，Flush 时 INSERT。
///   · 脏行：业务代码原地改一行之前会 Touch（GlBook.Touch → PgOpContext.MarkDirty），被 Touch 过的行记在 _dirty 里
///     （整个操作里一直留着）；Flush 只把 _dirty 里的行重新生成数据库行，和载入 / 上次写入时的行比较，不同的才 UPDATE。
///     操作结束前的 FlushFull 再把身份表里所有行比较一遍，没有 Touch 的原地修改也不会丢（调试检查见 PgDirtyCheck）。
///   · 任何聚合 / 范围查询之前先 Flush 这张表，保证 SQL 看得到本次操作里的新增和改动。
///   · TrimTo(count)（撤销 / 试过账回滚）= delete where no > count，同时丢掉身份表里那些行。
///   · Count 缓存在对象里：第一次取 max(no)，Add 加一，TrimTo 设回；操作内加了账套锁，没有别人改。
///   · 子表（AddChild）：载入时按父号一批取，Flush 时比较子行，变了的父行先删子行再插。
public abstract class PgAppendTable<T> : IAppendTable<T>, IPgTable where T : class
{
    protected readonly PgOpContext Ctx;
    protected readonly PgTableInfo Info;
    protected readonly PgMap<T> Map;
    readonly Func<T, int> _noOf;
    readonly int _posIdx;
    readonly Dictionary<int, T> _loaded = new();
    readonly Dictionary<int, object?[]> _rows = new();
    readonly HashSet<T> _dirty = new(ReferenceEqualityComparer.Instance);
    readonly List<T> _pending = new();
    readonly List<IPgChild<T>> _children = new();
    readonly List<Dictionary<int, List<object?[]>>> _kidRows = new();
    int? _count;
    bool _cleared;

    readonly string _keyCol;
    readonly int _off;

    /// keyColumn / keyOffset：行号对应的列（缺省 no；cv_entry 的号在每一方各自编，位置用 pos 列，号 = pos + 1）。
    protected PgAppendTable(PgOpContext ctx, string table, Func<T, int> noOf, string[]? skip = null, string keyColumn = "no", int keyOffset = 0)
    {
        Ctx = ctx;
        Info = ctx.Catalog[table];
        Map = new PgMap<T>(Info, skip: skip);
        _noOf = noOf;
        _keyCol = keyColumn;
        _off = keyOffset;
        _posIdx = Info.TryIndex("pos") ?? -1;
        ctx.Add(this);
    }

    protected void AddChild(IPgChild<T> child)
    {
        _children.Add(child);
        _kidRows.Add(new());
    }

    public string TableName => Info.Name;
    string Q => PgRows.Q(Ctx.Schema, Info.Name);

    public int Count => _count ??= ReadCount();

    int ReadCount()
    {
        using var cmd = new NpgsqlCommand($"select coalesce(max(\"{_keyCol}\") + {_off}, 0) from {Q}", Ctx.Conn, Ctx.Tx);
        return Convert.ToInt32(cmd.ExecuteScalar());
    }

    public virtual void Add(T row)
    {
        var no = _noOf(row);
        _count = Math.Max(Count, no);
        _loaded[no] = row;
        Registered(row, no);
        _pending.Add(row);
    }

    /// 子类要按别的键记行（如 cv_entry 的"一方 + 号"）时用：一行进了身份表（新增或载入）。
    protected virtual void Registered(T row, int key) { }

    /// 身份表里这个号的行（没载入过 = null）。
    protected T? LoadedAt(int key) => _loaded.GetValueOrDefault(key);

    public void MarkDirty(object row)
    {
        if (row is not T t) return;
        var no = _noOf(t);
        if (_rows.ContainsKey(no) && _loaded.TryGetValue(no, out var hit) && ReferenceEquals(hit, t)) _dirty.Add(t);
    }

    public T? Find(int no)
    {
        if (no < 1) return null;
        if (_loaded.TryGetValue(no, out var hit)) return hit;
        if (no > Count) return null;
        return Query($"where \"{_keyCol}\" = {no - _off}").FirstOrDefault();
    }

    public T? Last() => Count == 0 ? null : Find(Count);

    /// 取行：号不在范围内抛 ArgumentOutOfRangeException（和以前 List 下标一样）。
    protected T GetOrThrow(int no) => Find(no) ?? throw new ArgumentOutOfRangeException(nameof(no));

    public IEnumerable<T> ScanAll()
    {
        PgScanLog.ScanAll(Info.Name);
        return Query("");
    }

    public IReadOnlyList<T> After(int count) => Query($"where \"{_keyCol}\" > {count - _off}");

    public void ReplaceAll(IEnumerable<T> rows)
    {
        _loaded.Clear();
        _rows.Clear();
        _dirty.Clear();
        foreach (var k in _kidRows) k.Clear();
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
        _dirty.RemoveWhere(r => _noOf(r) > count);
        foreach (var k in _kidRows)
            foreach (var no in k.Keys.Where(n => n > count).ToList()) k.Remove(no);
        Exec($"delete from {Q} where \"{_keyCol}\" > {count - _off}");   // 子表靠 on delete cascade 跟着删
        _count = count;
    }

    /// 带条件的查询：先 Flush，再 select，每一行换成身份表里的对象（没载入过的新造并登记）。order 缺省按 no。
    protected List<T> Query(string where, string? order = null, params (string Name, object? Value)[] args) =>
        QueryCore(where, order, null, null, args);

    /// 只要第一行（order 要给）：limit 1。
    protected T? QueryOne(string where, string order, params (string Name, object? Value)[] args) =>
        QueryCore(where, order, 1, null, args).FirstOrDefault();

    /// 分页：offset / limit。
    protected List<T> QueryPage(string where, string order, int skip, int? take, params (string Name, object? Value)[] args) =>
        QueryCore(where, order, take, skip, args);

    List<T> QueryCore(string where, string? order, int? limit, int? offset, (string Name, object? Value)[] args)
    {
        Flush();
        var sql = $"select {Info.ColumnList} from {Q} {where} order by {order ?? "\"" + _keyCol + "\""}" + (limit is { } lim ? $" limit {lim}" : "") + (offset is > 0 ? $" offset {offset}" : "");
        var rows = new List<object?[]>();
        using (var cmd = new NpgsqlCommand(sql, Ctx.Conn, Ctx.Tx))
        {
            foreach (var (n, v) in args) cmd.Parameters.AddWithValue(n, v ?? DBNull.Value);
            using var r = cmd.ExecuteReader();
            var cols = Info.Columns.Length;
            while (PgStats.Read(r))
            {
                var row = new object?[cols];
                for (var i = 0; i < cols; i++) row[i] = r.IsDBNull(i) ? null : PgRows.Norm(r.GetValue(i));
                rows.Add(row);
            }
        }
        LoadKids(rows);
        return rows.Select(Identity).ToList();
    }

    // 没载入过的行的子行，一批取回来，放在 _pendingKids 里等 Identity 用。
    Dictionary<int, List<object?[]>[]>? _incomingKids;

    void LoadKids(List<object?[]> rows)
    {
        _incomingKids = null;
        if (_children.Count == 0 || rows.Count == 0) return;
        var noIdx = Info.Index(_keyCol);
        var fresh = rows.Select(r => Convert.ToInt32(r[noIdx]) + _off).Where(n => !_loaded.ContainsKey(n)).Distinct().ToArray();
        if (fresh.Length == 0) return;
        var res = fresh.ToDictionary(n => n, _ => new List<object?[]>[_children.Count]);
        for (var c = 0; c < _children.Count; c++)
        {
            var kid = _children[c];
            var info = kid.Info;
            var noCol = info.Index(kid.NoColumn);
            var sql = $"select {info.ColumnList} from {PgRows.Q(Ctx.Schema, info.Name)} where \"{kid.NoColumn}\" = any(@n) order by \"{kid.NoColumn}\", pos";
            using var cmd = new NpgsqlCommand(sql, Ctx.Conn, Ctx.Tx);
            cmd.Parameters.AddWithValue("n", fresh);
            using var r = cmd.ExecuteReader();
            while (PgStats.Read(r))
            {
                var row = new object?[info.Columns.Length];
                for (var i = 0; i < row.Length; i++) row[i] = r.IsDBNull(i) ? null : PgRows.Norm(r.GetValue(i));
                var pno = Convert.ToInt32(row[noCol]);
                (res[pno][c] ??= new()).Add(row);
            }
        }
        _incomingKids = res;
    }

    T Identity(object?[] row)
    {
        var no = Convert.ToInt32(row[Info.Index(_keyCol)]) + _off;
        if (_loaded.TryGetValue(no, out var hit)) return hit;
        var obj = Map.FromRow(row);
        _loaded[no] = obj;
        Registered(obj, no);
        _rows[no] = row;
        if (_children.Count > 0)
        {
            var kids = _incomingKids != null && _incomingKids.TryGetValue(no, out var k) ? k : new List<object?[]>[_children.Count];
            for (var c = 0; c < _children.Count; c++)
            {
                var rowsOfKid = kids[c] ?? new();
                if (rowsOfKid.Count > 0) _children[c].Apply(obj, rowsOfKid);
                _kidRows[c][no] = rowsOfKid;
            }
        }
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
        return res is DBNull or null ? null : PgRows.Norm(res);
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

    public void Flush() => Flush(PgDirtyCheck.On);

    public void FlushFull() => Flush(true);

    void Flush(bool full)
    {
        if (_cleared)
        {
            Exec($"delete from {Q}");
            _cleared = false;
        }

        List<object?[]>? updates = null;
        List<int>? kidChanged = null;
        IEnumerable<int> check = full ? _rows.Keys.ToList() : _dirty.Select(_noOf).Where(_rows.ContainsKey).ToList();
        foreach (var no in check)
        {
            var obj = _loaded[no];
            var now = RowOf(obj, no);
            if (!PgRows.Same(_rows[no], now))
            {
                if (full && !_dirty.Contains(obj)) PgDirtyCheck.Missed(Info.Name, no + " " + PgRowDiff.Cols(Info, _rows[no], now));
                (updates ??= new()).Add(now);
                _rows[no] = now;
            }
            for (var c = 0; c < _children.Count; c++)
            {
                var kr = _children[c].RowsOf(obj, no);
                if (SameRows(_kidRows[c][no], kr)) continue;
                if (full && !_dirty.Contains(obj)) PgDirtyCheck.Missed(_children[c].Info.Name, no.ToString());
                (kidChanged ??= new()).Add(c * 100_000_000 + no);   // 子表下标 + 父号
                _kidRows[c][no] = kr;
            }
        }
        if (updates != null) PgRows.Update(Ctx.Conn, Ctx.Tx, Ctx.Schema, Info, updates);
        if (kidChanged != null) WriteKids(kidChanged);

        if (_pending.Count > 0)
        {
            var inserts = new List<object?[]>();
            var batch = _pending.ToList();
            _pending.Clear();
            foreach (var obj in batch)
            {
                var no = _noOf(obj);
                var row = RowOf(obj, no);
                inserts.Add(row);
                _rows[no] = row;
            }
            PgRows.Insert(Ctx.Conn, Ctx.Schema, Info, inserts);
            for (var c = 0; c < _children.Count; c++)
            {
                var all = new List<object?[]>();
                foreach (var obj in batch)
                {
                    var no = _noOf(obj);
                    var kr = _children[c].RowsOf(obj, no);
                    _kidRows[c][no] = kr;
                    all.AddRange(kr);
                }
                PgRows.Insert(Ctx.Conn, Ctx.Schema, _children[c].Info, all);
            }
        }
    }

    static bool SameRows(List<object?[]> a, List<object?[]> b)
    {
        if (a.Count != b.Count) return false;
        for (var i = 0; i < a.Count; i++)
            if (!PgRows.Same(a[i], b[i])) return false;
        return true;
    }

    /// 子行变了的父行：先删它的子行，再插新的。
    void WriteKids(List<int> changed)
    {
        for (var c = 0; c < _children.Count; c++)
        {
            var nos = changed.Where(x => x / 100_000_000 == c).Select(x => x % 100_000_000).ToList();
            if (nos.Count == 0) continue;
            var kid = _children[c];
            using (var cmd = new NpgsqlCommand($"delete from {PgRows.Q(Ctx.Schema, kid.Info.Name)} where \"{kid.NoColumn}\" = any(@n)", Ctx.Conn, Ctx.Tx))
            {
                cmd.Parameters.AddWithValue("n", nos.ToArray());
                cmd.ExecuteNonQuery();
            }
            PgRows.Insert(Ctx.Conn, Ctx.Schema, kid.Info, nos.SelectMany(n => _kidRows[c][n]).ToList());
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
        while (PgStats.Read(r)) res.Add(((T1)Convert.ChangeType(r.GetValue(0), typeof(T1)), (T2)Convert.ChangeType(r.GetValue(1), typeof(T2))));
        return res;
    }

    protected List<(int, int, decimal)> Triples(string sql, params (string Name, object? Value)[] args)
    {
        var res = new List<(int, int, decimal)>();
        Flush();
        using var cmd = new Npgsql.NpgsqlCommand(sql, Ctx.Conn, Ctx.Tx);
        foreach (var (n, v) in args) cmd.Parameters.AddWithValue(n, v ?? DBNull.Value);
        using var r = cmd.ExecuteReader();
        while (PgStats.Read(r)) res.Add((r.GetInt32(0), r.GetInt32(1), r.GetDecimal(2)));
        return res;
    }

    /// 一个整数 + 两个金额（按科目的借方、贷方发生额）。
    protected List<(int, decimal, decimal)> IntDecDec(string sql, params (string Name, object? Value)[] args)
    {
        var res = new List<(int, decimal, decimal)>();
        Flush();
        using var cmd = new Npgsql.NpgsqlCommand(sql, Ctx.Conn, Ctx.Tx);
        foreach (var (n, v) in args) cmd.Parameters.AddWithValue(n, v ?? DBNull.Value);
        using var r = cmd.ExecuteReader();
        while (PgStats.Read(r)) res.Add((r.GetInt32(0), r.GetDecimal(1), r.GetDecimal(2)));
        return res;
    }

    protected List<int> Ints(string sql, params (string Name, object? Value)[] args)
    {
        var res = new List<int>();
        Flush();
        using var cmd = new Npgsql.NpgsqlCommand(sql, Ctx.Conn, Ctx.Tx);
        foreach (var (n, v) in args) cmd.Parameters.AddWithValue(n, v ?? DBNull.Value);
        using var r = cmd.ExecuteReader();
        while (PgStats.Read(r)) res.Add(r.GetInt32(0));
        return res;
    }

    protected List<string> Strings(string sql, params (string Name, object? Value)[] args)
    {
        var res = new List<string>();
        Flush();
        using var cmd = new Npgsql.NpgsqlCommand(sql, Ctx.Conn, Ctx.Tx);
        foreach (var (n, v) in args) cmd.Parameters.AddWithValue(n, v ?? DBNull.Value);
        using var r = cmd.ExecuteReader();
        while (PgStats.Read(r)) res.Add(r.GetString(0));
        return res;
    }

    /// 取一个标量，取不到（空表）是 null。
    protected T2? ScalarOf<T2>(string sql, params (string Name, object? Value)[] args) where T2 : struct =>
        Scalar(sql, args) is { } v ? (T2)Convert.ChangeType(v, typeof(T2)) : null;
}
