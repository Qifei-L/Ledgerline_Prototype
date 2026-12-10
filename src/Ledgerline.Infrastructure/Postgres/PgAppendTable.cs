using System.Diagnostics;
using Ledgerline.Domain.Tables;
using Npgsql;

namespace Ledgerline.Infrastructure.Postgres;

/// The database connection used by one direct-mode operation: connection, transaction, book schema. The database table objects all hang under it; they are all Flushed together before the operation ends (at save time).
public sealed class PgOpContext(NpgsqlConnection conn, NpgsqlTransaction tx, string schema, PgCatalog catalog, BookTables books)
{
    /// Table structure + child table mapping tree (used by row tables to read and write child rows).
    public BookTables Books { get; } = books;
    public NpgsqlConnection Conn { get; } = conn;
    public NpgsqlTransaction Tx { get; } = tx;
    public string Schema { get; } = schema;
    public PgCatalog Catalog { get; } = catalog;

    readonly List<IPgTable> _tables = new();
    public IReadOnlyList<IPgTable> Tables => _tables;
    public void Add(IPgTable t) => _tables.Add(t);

    /// All database table objects write their added and changed rows to the database (in the same transaction). This is the one before the operation ends: it compares all loaded rows once more (a safety net).
    public void FlushAll()
    {
        foreach (var t in _tables) t.FlushFull();
    }
    /// Business code calls Touch (GlBook.Touch) before changing a row in place, and this records "this row may have changed"; the later Flush only compares these rows and the added rows.
    public void MarkDirty(object row)
    {
        foreach (var t in _tables) t.MarkDirty(row);
    }
}

public interface IPgTable : IDbBacked
{
    /// The corresponding table name (this table is no longer read or written whole from the snapshot).
    string TableName { get; }
    /// Write the added rows and the changes of rows that were Touched (called before every query).
    void Flush();
    /// Before the operation ends: also compare all loaded rows once more (an in-place change that was not Touched is not lost either).
    void FlushFull();
    void MarkDirty(object row);
}

/// Debug check of dirty row detection: when the environment variable LEDGERLINE_DIRTYCHECK=1, every Flush compares all loaded rows,
/// and a row that "changed without being Touched" is recorded (table name + row number), used to find in-place changes that missed Touch.
public static class PgDirtyCheck
{
    public static bool On { get; set; } = Environment.GetEnvironmentVariable("LEDGERLINE_DIRTYCHECK") == "1";
    public static Action<string>? Sink { get; set; } = Console.Error.WriteLine;
    public static void Missed(string table, string key) => Sink?.Invoke($"[dirty-miss] {table} {key}");
}

/// Child table (such as gl_entry_parallel): a child list on the parent object, one row per child object, key = parent key columns + other columns.
public interface IPgChild<T> where T : class
{
    PgTableInfo Info { get; }
    /// The column in the child table holding the parent row's no (when loading fetched by it = any(numbers)).
    string NoColumn { get; }
    /// The child rows the parent object has now (whole rows, with the parent key columns and pos filled in).
    List<object?[]> RowsOf(T parent, int no);
    /// When loading: put the child rows back into the parent object (rows already sorted by parent key and pos; not called when the parent has no child rows).
    void Apply(T parent, List<object?[]> rows);
}

/// Child rows of a table that is a Dictionary&lt;int, decimal&gt; (slot -> amount): gl_entry_parallel, dtl_entry_parallel.
public sealed class PgSlotChild<T> : IPgChild<T> where T : class
{
    readonly Func<T, Dictionary<int, decimal>?> _get;
    readonly Action<T, Dictionary<int, decimal>> _set;
    readonly Action<object?[], T, int> _fillKey;
    readonly int _slot, _amount, _pos;
    public PgTableInfo Info { get; }
    public string NoColumn { get; }

    /// fillKey: fill the parent key columns into the child row (parameters: child row, parent object, parent no).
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

/// Full table scan log: in direct mode every ScanAll() records a line (table name + call site), to see which places still scan whole tables.
/// No output by default; when the environment variable LEDGERLINE_SCANLOG=1 it is written to Console, and other handlers can also be attached to Sink.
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

/// The common part of the database implementation of append-only tables (row number = position).
///   - Identity table: one row (by No) has only one object in one operation, and querying twice gets the same one.
///   - Added rows are first put in a pending-write buffer, and INSERTed at Flush.
///   - Dirty rows: before business code changes a row in place it Touches (GlBook.Touch -> PgOpContext.MarkDirty), and rows that were Touched are recorded in _dirty
///     (kept for the whole operation); Flush only regenerates database rows for the rows in _dirty, compares them with the row at load / last write, and only UPDATEs those that differ.
///     FlushFull before the operation ends compares all rows in the identity table once more, so in-place changes without Touch are not lost either (for the debug check see PgDirtyCheck).
///   - Before any aggregate / range query this table is Flushed first, so that the SQL sees the additions and changes of this operation.
///   - TrimTo(count) (undo / trial posting rollback) = delete where no > count, and those rows in the identity table are dropped at the same time.
///   - Count is cached in the object: the first time max(no) is taken, Add adds one, TrimTo sets it back; the book lock is taken inside an operation, so nobody else changes it.
///   - Child tables (AddChild): fetched in a batch by parent number when loading, and child rows are compared at Flush; for a changed parent row the child rows are deleted first and then inserted.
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

    /// keyColumn / keyOffset: the column the row number corresponds to (default no; the number of cv_entry is numbered on each side separately, the position uses the pos column, number = pos + 1).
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

    /// Used when a subclass records rows by another key (such as "side + number" of cv_entry): a row entered the identity table (added or loaded).
    protected virtual void Registered(T row, int key) { }

    /// The row of this number in the identity table (null if never loaded).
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

    /// Get a row: a number out of range throws ArgumentOutOfRangeException (same as the earlier List index).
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
        Exec($"delete from {Q} where \"{_keyCol}\" > {count - _off}");   // Child tables are deleted along by on delete cascade
        _count = count;
    }

    /// A query with conditions: Flush first, then select, and each row is replaced by the object in the identity table (those never loaded are newly built and registered). order defaults to no.
    protected List<T> Query(string where, string? order = null, params (string Name, object? Value)[] args) =>
        QueryCore(where, order, null, null, args);

    /// Only the first row (order must be given): limit 1.
    protected T? QueryOne(string where, string order, params (string Name, object? Value)[] args) =>
        QueryCore(where, order, 1, null, args).FirstOrDefault();

    /// Paging: offset / limit.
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

    // The child rows of rows never loaded, fetched in a batch and put in _pendingKids to wait for Identity to use.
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

    /// Turn a property value into the database value of this column (query parameter).
    protected object? Db(string column, object? value) => Map.ToDb(column, value);

    protected decimal ScalarDecimal(string sql, params (string Name, object? Value)[] args) =>
        Scalar(sql, args) is { } v ? Convert.ToDecimal(v) : 0m;

    protected int ScalarInt(string sql, params (string Name, object? Value)[] args) =>
        Scalar(sql, args) is { } v ? Convert.ToInt32(v) : 0;

    protected bool Exists(string where, params (string Name, object? Value)[] args) =>
        Scalar($"select exists (select 1 from {Q} {where})", args) is true;

    protected string Table => Q;

    /// A scalar query (aggregate): Flush first.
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
                (kidChanged ??= new()).Add(c * 100_000_000 + no);   // Child table index + parent number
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

    /// A parent row whose child rows changed: delete its child rows first, then insert the new ones.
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

    // Results of simple two-column / three-column / one-column integers; Flush first and then query.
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

    /// One integer + two amounts (the debit and credit turnover per account).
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

    /// Fetch a scalar; null if none (empty table).
    protected T2? ScalarOf<T2>(string sql, params (string Name, object? Value)[] args) where T2 : struct =>
        Scalar(sql, args) is { } v ? (T2)Convert.ChangeType(v, typeof(T2)) : null;
}
