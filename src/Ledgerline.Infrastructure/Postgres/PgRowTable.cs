using Ledgerline.Domain.Tables;
using Npgsql;
using NpgsqlTypes;

namespace Ledgerline.Infrastructure.Postgres;

/// 行表（随机编号、可删除、有子表：单据、草稿、订单……）的数据库实现的公共部分。
///   · 一行 = 一个主键（单列：id / no / pos）+ pos 列（追加顺序，列表的顺序和 TrimTo 靠它）。子表树用 BookTables 里已有的映射（BookList / BookKid）。
///   · 身份表：同一行在一次操作里只有一个对象，查两次拿到同一个。键 = 主键的字符串形式。
///   · 每个已载入的对象记着"上次和库同步时"的行和子行（用对象现在的属性重新生成，不是读回来的行——日期、小数、jsonb 的写法差异不会造成假的改动）。
///   · 新增的行先放在待写缓冲里；Flush（每次查询之前）把所有已载入的对象重新生成一遍和记着的比较，变了的 UPDATE，子行变了的父行先删子行再插。
///     这张表的原地修改（`Lines = ...`、状态、数量）大多不经过 Touch，所以每次 Flush 比较全部已载入的对象；一次操作里载入的行不多。
///   · Remove 立刻删行（子表靠 on delete cascade）；TrimTo(count) = 删 pos 最大的几行（撤销 / 试过账回滚）。
///   · Count 缓存：第一次读库里的 count 和 max(pos)，之后随 Add / Remove / TrimTo 变；操作内有账套锁，没有别人改。
public abstract class PgRowTable<T> : IRowTable<T>, IRowScan, IRowReplace, IPgTable where T : class
{
    protected readonly PgOpContext Ctx;
    protected readonly BookList<T> Node;
    protected PgTableInfo Info => Node.TableInfo;
    readonly (string Table, string TopCol)[] _kidTables;
    readonly int _posIdx;
    readonly int _keyIdx;

    sealed class State
    {
        public object?[] Row = null!;
        public RowSet? Kids;
        public int Pos;
    }

    readonly Dictionary<T, State> _st = new(ReferenceEqualityComparer.Instance);
    readonly Dictionary<string, T> _byKey = new();
    readonly List<T> _pending = new();
    int? _dbCount;
    int _nextPos;
    bool _cleared;

    protected PgRowTable(PgOpContext ctx, string table)
    {
        Ctx = ctx;
        Node = ctx.Books.Node<T>(table);
        _kidTables = Node.KidTables().ToArray();
        _posIdx = Info.Index("pos");
        if (Info.KeyColumns.Length != 1) throw new InvalidOperationException(L.T("The primary key of table {0} is not a single column; row tables do not support it", table));
        _keyIdx = Info.KeyIdx[0];
        ctx.Add(this);
    }

    public string TableName => Info.Name;
    protected string Table => PgRows.Q(Ctx.Schema, Info.Name);
    /// 同一账套 schema 里另一张表（子查询用）。
    protected string Tb(string table) => PgRows.Q(Ctx.Schema, table);

    // ---------------------------------------------------------------------------------------------
    // 数量、增删
    // ---------------------------------------------------------------------------------------------

    void EnsureCounts()
    {
        if (_dbCount != null) return;
        if (_cleared) { _dbCount = 0; _nextPos = 0; return; }
        using var cmd = new NpgsqlCommand($"select count(*), coalesce(max(pos) + 1, 0) from {Table}", Ctx.Conn, Ctx.Tx);
        using var r = cmd.ExecuteReader();
        r.Read();
        _dbCount = Convert.ToInt32(r.GetValue(0));
        _nextPos = Convert.ToInt32(r.GetValue(1));
    }

    public int Count { get { EnsureCounts(); return _dbCount!.Value + _pending.Count; } }

    public void Add(T row) => _pending.Add(row);

    /// 这个对象在表里（载入过或新增了）吗。
    public bool Contains(T row) => _st.ContainsKey(row) || _pending.Any(x => ReferenceEquals(x, row));

    /// 身份表里这个主键的对象（载入过且已写进库的）；没有 = null（调用方再查库）。
    protected T? Loaded(object key) => _byKey.GetValueOrDefault(PgTableInfo.Join([key]));

    /// 这个对象的追加位置（pos）；不在表里 = -1。先 Flush，保证新增的对象有位置。
    protected int PosOf(T row)
    {
        Flush();
        return _st.TryGetValue(row, out var st) ? st.Pos : -1;
    }

    public bool Remove(T row)
    {
        for (var i = 0; i < _pending.Count; i++)
            if (ReferenceEquals(_pending[i], row)) { _pending.RemoveAt(i); return true; }
        if (!_st.TryGetValue(row, out var st)) return false;
        EnsureCounts();
        PgRows.Delete(Ctx.Conn, Ctx.Tx, Ctx.Schema, Info, [st.Row]);
        _st.Remove(row);
        _byKey.Remove(Info.KeyOf(st.Row));
        _dbCount--;
        return true;
    }

    public void ReplaceAll(IEnumerable<T> rows)
    {
        var list = rows.ToList();
        _st.Clear();
        _byKey.Clear();
        _pending.Clear();
        _cleared = true;
        _dbCount = 0;
        _nextPos = 0;
        foreach (var r in list) Add(r);
    }

    public void ReplaceRows(IEnumerable<object> rows) => ReplaceAll(rows.Cast<T>());

    /// 砍回 count 行：删 pos 最大的几行，同时丢掉身份表里这些行。
    public void TrimTo(int count)
    {
        Flush();
        EnsureCounts();
        var n = _dbCount!.Value - count;
        if (n <= 0) return;
        var keys = new List<string>();
        using (var cmd = new NpgsqlCommand($"select \"{Info.Columns[_keyIdx].Name}\" from {Table} order by pos desc limit {n}", Ctx.Conn, Ctx.Tx))
        using (var r = cmd.ExecuteReader())
            while (PgStats.Read(r)) keys.Add(PgTableInfo.Join([PgRows.Norm(r.GetValue(0))]));
        using (var cmd = new NpgsqlCommand($"delete from {Table} where pos in (select pos from {Table} order by pos desc limit {n})", Ctx.Conn, Ctx.Tx))
            cmd.ExecuteNonQuery();
        foreach (var k in keys)
            if (_byKey.Remove(k, out var obj)) _st.Remove(obj);
        _dbCount -= n;
    }

    // ---------------------------------------------------------------------------------------------
    // 查询
    // ---------------------------------------------------------------------------------------------

    public IEnumerable<T> ScanAll()
    {
        PgScanLog.ScanAll(Info.Name);
        return Query("", ScanOrder);
    }

    /// 整表扫描的顺序（缺省按追加顺序 pos）。
    protected virtual string? ScanOrder => null;

    public IEnumerable<object> ScanRows() => Query("").Cast<object>();

    /// 带条件的查询：先 Flush，再 select，每一行换成身份表里的对象（没载入过的新造并登记，子行一批取回）。order 缺省按 pos。
    protected List<T> Query(string where, string? order = null, params (string Name, object? Value)[] args) =>
        QueryCore(where, order, null, null, args);

    protected T? QueryOne(string where, string order, params (string Name, object? Value)[] args) =>
        QueryCore(where, order, 1, null, args).FirstOrDefault();

    protected List<T> QueryPage(string where, string order, int skip, int? take, params (string Name, object? Value)[] args) =>
        QueryCore(where, order, take, skip, args);

    List<T> QueryCore(string where, string? order, int? limit, int? offset, (string Name, object? Value)[] args)
    {
        Flush();
        var sql = $"select {Info.ColumnList} from {Table} {where} order by {order ?? "pos"}"
                  + (limit is { } lim ? $" limit {lim}" : "") + (offset is > 0 ? $" offset {offset}" : "");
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
        return Materialize(rows);
    }

    List<T> Materialize(List<object?[]> rows)
    {
        var fresh = rows.Where(r => !_byKey.ContainsKey(Info.KeyOf(r))).ToList();
        if (fresh.Count > 0)
        {
            var objs = fresh.Select(r => (Obj: Node.RowMap.FromRow(r), Row: r)).ToList();
            if (Node.HasKids) Node.ApplyKidRows(objs, ReadKidRows(fresh));
            foreach (var (o, r) in objs)
            {
                var pos = Convert.ToInt32(r[_posIdx]);
                var row = RowOf(o, pos);
                _st[o] = new State { Row = row, Kids = Node.HasKids ? Node.CollectKidRows(o, row) : null, Pos = pos };
                _byKey[Info.KeyOf(row)] = o;
            }
        }
        return rows.Select(r => _byKey[Info.KeyOf(r)]).ToList();
    }

    /// 这些父行的所有子孙表的行，一批取回（按最上层父键 = any）。
    RowSet ReadKidRows(List<object?[]> parents)
    {
        var rs = new RowSet();
        var keyCol = Info.Columns[_keyIdx];
        var keys = parents.Select(r => r[_keyIdx]!).Distinct().ToArray();
        foreach (var (table, topCol) in _kidTables)
        {
            var info = Ctx.Catalog[table];
            var list = rs.Of(table);
            var order = BookTables.OrderBy(info);
            var sql = $"select {info.ColumnList} from {PgRows.Q(Ctx.Schema, table)} where \"{topCol}\" = any(@k)" + (order == null ? "" : " order by " + order);
            using var cmd = new NpgsqlCommand(sql, Ctx.Conn, Ctx.Tx);
            cmd.Parameters.Add(KeysParam("k", keyCol, keys));
            using var r = cmd.ExecuteReader();
            while (PgStats.Read(r))
            {
                var row = new object?[info.Columns.Length];
                for (var i = 0; i < row.Length; i++) row[i] = r.IsDBNull(i) ? null : PgRows.Norm(r.GetValue(i));
                list.Add(row);
            }
        }
        return rs;
    }

    static NpgsqlParameter KeysParam(string name, PgColumn col, object[] keys) =>
        col.DbType == NpgsqlDbType.Integer || col.DbType == NpgsqlDbType.Smallint || col.DbType == NpgsqlDbType.Bigint
            ? new NpgsqlParameter(name, NpgsqlDbType.Array | NpgsqlDbType.Integer) { Value = keys.Select(Convert.ToInt32).ToArray() }
            : new NpgsqlParameter(name, NpgsqlDbType.Array | NpgsqlDbType.Text) { Value = keys.Select(k => Convert.ToString(k, System.Globalization.CultureInfo.InvariantCulture)!).ToArray() };

    object?[] RowOf(T obj, int pos)
    {
        var row = Node.RowMap.ToRow(obj);
        row[_posIdx] = pos;
        return row;
    }

    // ---------------------------------------------------------------------------------------------
    // 写
    // ---------------------------------------------------------------------------------------------

    public void MarkDirty(object row) { }

    public void Flush()
    {
        if (!_cleared && _pending.Count == 0 && _st.Count == 0) return;
        EnsureCounts();
        if (_cleared)
        {
            Exec($"delete from {Table}");
            _cleared = false;
        }

        var deletes = new List<object?[]>();                 // 主键变了的行：旧行
        var rewrite = new List<(T Obj, State St)>();         // 主键变了的行：整个重新插入
        var updates = new List<object?[]>();
        var kidFix = new List<(object Key, State St)>();     // 子行变了的父行
        foreach (var (obj, st) in _st.ToList())
        {
            var now = RowOf(obj, st.Pos);
            var kidsNow = Node.HasKids ? Node.CollectKidRows(obj, now) : null;
            var oldKey = Info.KeyOf(st.Row);
            var newKey = Info.KeyOf(now);
            if (oldKey != newKey)
            {
                deletes.Add(st.Row);
                _byKey.Remove(oldKey);
                _byKey[newKey] = obj;
                st.Row = now;
                st.Kids = kidsNow;
                rewrite.Add((obj, st));
                continue;
            }
            if (!PgRows.Same(st.Row, now)) { updates.Add(now); st.Row = now; }
            if (kidsNow != null && !SameKids(st.Kids!, kidsNow))
            {
                kidFix.Add((st.Row[_keyIdx]!, st));
                st.Kids = kidsNow;
            }
        }

        PgRows.Delete(Ctx.Conn, Ctx.Tx, Ctx.Schema, Info, deletes);
        PgRows.Update(Ctx.Conn, Ctx.Tx, Ctx.Schema, Info, updates);
        if (kidFix.Count > 0) DeleteKids(kidFix.Select(x => x.Key).ToArray());
        PgRows.Insert(Ctx.Conn, Ctx.Schema, Info, rewrite.Select(x => x.St.Row).ToList());
        InsertKids(kidFix.Select(x => x.St).Concat(rewrite.Select(x => x.St)));

        if (_pending.Count > 0)
        {
            var batch = _pending.ToList();
            _pending.Clear();
            var inserts = new List<object?[]>();
            var states = new List<State>();
            foreach (var obj in batch)
            {
                var pos = _nextPos++;
                var row = RowOf(obj, pos);
                var st = new State { Row = row, Kids = Node.HasKids ? Node.CollectKidRows(obj, row) : null, Pos = pos };
                _st[obj] = st;
                _byKey[Info.KeyOf(row)] = obj;
                inserts.Add(row);
                states.Add(st);
            }
            PgRows.Insert(Ctx.Conn, Ctx.Schema, Info, inserts);
            InsertKids(states);
            _dbCount += batch.Count;
        }
    }

    public void FlushFull() => Flush();

    static bool SameKids(RowSet a, RowSet b)
    {
        foreach (var (table, rows) in b)
        {
            var x = a.GetValueOrDefault(table) ?? [];
            if (x.Count != rows.Count) return false;
            for (var i = 0; i < x.Count; i++)
                if (!PgRows.Same(x[i], rows[i])) return false;
        }
        return true;
    }

    void DeleteKids(object[] topKeys)
    {
        var keyCol = Info.Columns[_keyIdx];
        for (var i = _kidTables.Length - 1; i >= 0; i--)
        {
            var (table, topCol) = _kidTables[i];
            using var cmd = new NpgsqlCommand($"delete from {PgRows.Q(Ctx.Schema, table)} where \"{topCol}\" = any(@k)", Ctx.Conn, Ctx.Tx);
            cmd.Parameters.Add(KeysParam("k", keyCol, topKeys));
            cmd.ExecuteNonQuery();
        }
    }

    void InsertKids(IEnumerable<State> states)
    {
        if (!Node.HasKids) return;
        var list = states.ToList();
        if (list.Count == 0) return;
        foreach (var (table, _) in _kidTables)
        {
            var all = list.SelectMany(s => s.Kids!.GetValueOrDefault(table) ?? []).ToList();
            PgRows.Insert(Ctx.Conn, Ctx.Schema, Ctx.Catalog[table], all);
        }
    }

    void Exec(string sql)
    {
        using var cmd = new NpgsqlCommand(sql, Ctx.Conn, Ctx.Tx);
        cmd.ExecuteNonQuery();
    }

    // ---------------------------------------------------------------------------------------------
    // 给各表写查询形状用的小工具（先 Flush）
    // ---------------------------------------------------------------------------------------------

    /// 一个属性值换成这一列的数据库值（查询参数）。
    protected object? Db(string column, object? value) => Node.RowMap.ToDb(column, value);

    protected object? Scalar(string sql, params (string Name, object? Value)[] args)
    {
        Flush();
        using var cmd = new NpgsqlCommand(sql, Ctx.Conn, Ctx.Tx);
        foreach (var (n, v) in args) cmd.Parameters.AddWithValue(n, v ?? DBNull.Value);
        var res = cmd.ExecuteScalar();
        return res is DBNull or null ? null : PgRows.Norm(res);
    }

    protected int ScalarInt(string sql, params (string Name, object? Value)[] args) =>
        Scalar(sql, args) is { } v ? Convert.ToInt32(v) : 0;

    protected bool Exists(string where, params (string Name, object? Value)[] args) =>
        Scalar($"select exists (select 1 from {Table} {where})", args) is true;

    protected List<string> Strings(string sql, params (string Name, object? Value)[] args)
    {
        Flush();
        var res = new List<string>();
        using var cmd = new NpgsqlCommand(sql, Ctx.Conn, Ctx.Tx);
        foreach (var (n, v) in args) cmd.Parameters.AddWithValue(n, v ?? DBNull.Value);
        using var r = cmd.ExecuteReader();
        while (PgStats.Read(r)) res.Add(r.GetString(0));
        return res;
    }

    /// 两列（整数 id、文字）的结果：id → 名称。
    protected Dictionary<int, string> IdNames(string sql, params (string Name, object? Value)[] args)
    {
        Flush();
        var res = new Dictionary<int, string>();
        using var cmd = new NpgsqlCommand(sql, Ctx.Conn, Ctx.Tx);
        foreach (var (n, v) in args) cmd.Parameters.AddWithValue(n, v ?? DBNull.Value);
        using var r = cmd.ExecuteReader();
        while (PgStats.Read(r)) res[r.GetInt32(0)] = r.GetString(1);
        return res;
    }

    protected List<int> Ints(string sql, params (string Name, object? Value)[] args)
    {
        Flush();
        var res = new List<int>();
        using var cmd = new NpgsqlCommand(sql, Ctx.Conn, Ctx.Tx);
        foreach (var (n, v) in args) cmd.Parameters.AddWithValue(n, v ?? DBNull.Value);
        using var r = cmd.ExecuteReader();
        while (PgStats.Read(r)) res.Add(r.GetInt32(0));
        return res;
    }

    /// 前缀-序号 里最大序号 + 1（和内存实现一样：序号不是整数的行算 0）。「前缀-」之后全是数字的才算；ignoreCase 时前缀不分大小写。
    protected int NextSeqOf(string noColumn, string prefix, bool ignoreCase)
    {
        var p = prefix + "-";
        var left = ignoreCase ? $"lower(left(\"{noColumn}\", {p.Length}))" : $"left(\"{noColumn}\", {p.Length})";
        var arg = ignoreCase ? p.ToLowerInvariant() : p;
        var tail = $"substring(\"{noColumn}\" from {p.Length + 1})";
        var max = ScalarInt($"select coalesce(max(case when {tail} ~ '^[0-9]{{1,9}}$' then ({tail})::int else 0 end), 0) from {Table} where {left} = @p", ("p", arg));
        return max + 1;
    }
}
