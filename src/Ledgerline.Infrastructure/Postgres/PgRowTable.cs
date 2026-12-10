using Ledgerline.Domain.Tables;
using Npgsql;
using NpgsqlTypes;

namespace Ledgerline.Infrastructure.Postgres;

/// The common part of the database implementation of row tables (random numbers, deletable, with child tables: documents, drafts, orders ...).
///   - One row = one primary key (a single column: id / no / pos) + a pos column (append order, which the list order and TrimTo rely on). The child table tree uses the mapping already in BookTables (BookList / BookKid).
///   - Identity table: the same row has only one object in one operation, and querying twice gets the same one. Key = the string form of the primary key.
///   - Every loaded object remembers the row and child rows "as of the last sync with the database" (regenerated from the object's current properties, not the rows read back - so differences in how dates, decimals and jsonb are written cause no false changes).
///   - Added rows are first put in a pending-write buffer; Flush (before every query) regenerates all loaded objects and compares them with what is remembered, UPDATEs those that changed, and for a parent row whose child rows changed deletes the child rows first and inserts again.
///     In-place changes to this table (`Lines = ...`, status, quantity) mostly do not go through Touch, so each Flush compares all loaded objects; not many rows are loaded in one operation.
///   - Remove deletes the row at once (child tables by on delete cascade); TrimTo(count) = delete the rows with the largest pos (undo / trial posting rollback).
///   - Count cache: the first time the count and max(pos) in the database are read, and after that it changes with Add / Remove / TrimTo; the book lock is taken inside an operation, so nobody else changes it.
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
    /// Another table in the same book schema (used by subqueries).
    protected string Tb(string table) => PgRows.Q(Ctx.Schema, table);

    // ---------------------------------------------------------------------------------------------
    // Count, add and remove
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

    /// Is this object in the table (loaded or added).
    public bool Contains(T row) => _st.ContainsKey(row) || _pending.Any(x => ReferenceEquals(x, row));

    /// The object of this primary key in the identity table (loaded and already written to the database); none = null (the caller queries the database again).
    protected T? Loaded(object key) => _byKey.GetValueOrDefault(PgTableInfo.Join([key]));

    /// The append position (pos) of this object; not in the table = -1. Flush first, so that added objects have a position.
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

    /// Cut back to count rows: delete the rows with the largest pos, and drop these rows from the identity table at the same time.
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
    // Queries
    // ---------------------------------------------------------------------------------------------

    public IEnumerable<T> ScanAll()
    {
        PgScanLog.ScanAll(Info.Name);
        return Query("", ScanOrder);
    }

    /// The order of a full table scan (by append order pos by default).
    protected virtual string? ScanOrder => null;

    public IEnumerable<object> ScanRows() => Query("").Cast<object>();

    /// A query with conditions: Flush first, then select, and each row is replaced by the object in the identity table (those never loaded are newly built and registered, child rows fetched in a batch). order defaults to pos.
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

    /// The rows of all descendant tables of these parent rows, fetched in a batch (by top-level parent key = any).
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
    // Write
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

        var deletes = new List<object?[]>();                 // A row whose primary key changed: the old row
        var rewrite = new List<(T Obj, State St)>();         // A row whose primary key changed: inserted again as a whole
        var updates = new List<object?[]>();
        var kidFix = new List<(object Key, State St)>();     // A parent row whose child rows changed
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
    // Small helpers for writing the query shapes of each table (Flush first)
    // ---------------------------------------------------------------------------------------------

    /// Turn a property value into the database value of this column (query parameter).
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

    /// Result of two columns (integer id, text): id -> name.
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

    /// Largest sequence in prefix-sequence + 1 (same as the in-memory implementation: a row whose sequence is not an integer counts as 0). Only what is all digits after "prefix-" counts; with ignoreCase the prefix is case-insensitive.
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
