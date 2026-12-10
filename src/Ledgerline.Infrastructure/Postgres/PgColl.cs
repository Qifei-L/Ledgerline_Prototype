using System.Linq.Expressions;
using Npgsql;
using NpgsqlTypes;

namespace Ledgerline.Infrastructure.Postgres;

/// One table for a collection in a business module (in the book schema): one row per object, columns matched to object properties by name (PgMap),
/// and the child lists on the object go to child tables (parent table id + pos). All methods work in the session (connection + transaction) given by the caller.
/// The objects read out are all newly built, so whatever the caller does to them never touches the rows in the database (like the in-memory version returning clones).
public sealed class PgColl<T> where T : class
{
    readonly PgDatabase _db;
    readonly string _table;
    readonly Func<T, int> _bookOf;
    readonly List<IPgKid<T>> _kids = [];
    readonly List<string> _skip = [];
    readonly object _gate = new();
    PgMap<T>? _map;

    public PgColl(PgDatabase db, string table, Func<T, int> bookOf)
    {
        _db = db;
        _table = table;
        _bookOf = bookOf;
    }

    /// Hang a child table under the collection: prop is the child list on the object, and parentCol is the column in the child table holding the parent table's id.
    public PgColl<T> Kid<TC>(string table, Expression<Func<T, List<TC>>> prop, string parentCol) where TC : class
    {
        var (get, set) = BookList<T>.Accessors(prop);
        _kids.Add(new PgKid<T, TC>(_db, table, parentCol, p => get(p), (p, l) => set(p, l)));
        _skip.Add(((MemberExpression)prop.Body).Member.Name);
        return this;
    }

    PgTableInfo Info => _db.BookCatalog[_table];

    PgMap<T> Map
    {
        get
        {
            lock (_gate) return _map ??= new PgMap<T>(Info, skip: _skip.ToArray());
        }
    }

    // ---------- Read ----------

    /// Read by condition (the condition's parameters are written as $1, $2 ...), ordered by primary key; with child tables.
    public List<T> Select(PgBookSession s, string? where = null, params object?[] ps)
    {
        var info = Info;
        var sql = $"select {info.ColumnList} from {PgRows.Q(s.Schema, _table)}" + (where == null ? "" : " where " + where) +
                  " order by " + string.Join(", ", info.KeyColumns.Select(k => "\"" + k + "\""));
        var rows = new List<object?[]>();
        using (var cmd = s.Cmd(sql, ps))
        using (var r = cmd.ExecuteReader())
        {
            var n = info.Columns.Length;
            while (PgStats.Read(r))
            {
                var row = new object?[n];
                for (var i = 0; i < n; i++) row[i] = r.IsDBNull(i) ? null : r.GetValue(i);
                rows.Add(row);
            }
        }

        var map = Map;
        var items = rows.Select(map.FromRow).ToList();
        if (_kids.Count > 0 && items.Count > 0)
        {
            var keyIdx = info.KeyIdx[0];
            var byId = new Dictionary<int, T>();
            for (var i = 0; i < items.Count; i++) byId[Convert.ToInt32(rows[i][keyIdx])] = items[i];
            foreach (var kid in _kids) kid.Read(s, byId);
        }
        return items;
    }

    /// Everything in one book (empty if the book does not exist).
    public List<T> ForBook(PgBooks books, int bookId)
    {
        using var s = books.TryRead(bookId);
        return s == null ? [] : Select(s, "book_id = $1", bookId);
    }

    /// Get by id, and it must belong to this book (the same as TryGetValue(id) && BookId == bookId in the in-memory version).
    public T? Get(PgBooks books, int bookId, int id)
    {
        using var s = books.TryRead(bookId);
        if (s == null) return null;
        var found = Select(s, "id = $1", id).FirstOrDefault();
        return found != null && _bookOf(found) == bookId ? found : null;
    }

    /// Only an id is given: search the book schemas one by one.
    public T? FindAnywhere(PgBooks books, int id)
    {
        using var c = books.Open();
        var schema = books.OwnerOf(c, _table, id);
        if (schema == null) return null;
        using var s = books.OpenSchema(schema, write: false);
        return Select(s, "id = $1", id).FirstOrDefault();
    }

    /// Already in a session: get by id (the book is not looked at).
    public T? One(PgBookSession s, int id) => Select(s, "id = $1", id).FirstOrDefault();

    // ---------- Write ----------

    /// Add one row (with child tables).
    public void Insert(PgBookSession s, T obj)
    {
        var row = Map.ToRow(obj);
        PgRows.Insert(s.Conn, s.Schema, Info, [row]);
        if (_kids.Count == 0) return;
        var key = Convert.ToInt32(row[Info.KeyIdx[0]]);
        foreach (var kid in _kids) kid.Write(s, obj, key);
    }

    /// Replace the whole thing: first delete the old row by primary key (child tables are deleted along), then write the new one (with child tables).
    public void Put(PgBookSession s, T obj)
    {
        var info = Info;
        var row = Map.ToRow(obj);
        PgRows.Delete(s.Conn, s.Tx, s.Schema, info, [row]);
        PgRows.Insert(s.Conn, s.Schema, info, [row]);
        if (_kids.Count == 0) return;
        var key = Convert.ToInt32(row[info.KeyIdx[0]]);
        foreach (var kid in _kids) kid.Write(s, obj, key);
    }

    /// Delete one row by primary key (child tables are deleted along); returns how many rows were deleted.
    public int Delete(PgBookSession s, T obj)
    {
        var row = Map.ToRow(obj);
        return DeleteWhere(s, string.Join(" and ", Info.KeyIdx.Select((c, n) => $"\"{Info.Columns[c].Name}\" = ${n + 1}")),
            Info.KeyIdx.Select(c => Info.Columns[c].DbType == NpgsqlDbType.Integer ? (object?)Convert.ToInt32(row[c]) : row[c]).ToArray());
    }

    public int DeleteWhere(PgBookSession s, string where, params object?[] ps)
    {
        using var cmd = s.Cmd($"delete from {PgRows.Q(s.Schema, _table)} where {where}", ps);
        return cmd.ExecuteNonQuery();
    }

    public bool Exists(PgBookSession s, string where, params object?[] ps)
    {
        using var cmd = s.Cmd($"select exists (select 1 from {PgRows.Q(s.Schema, _table)} where {where})", ps);
        return (bool)cmd.ExecuteScalar()!;
    }
}

/// Child table: hangs under a list property of the parent object, primary key = parent table id + pos.
interface IPgKid<TP>
{
    void Write(PgBookSession s, TP parent, int parentId);
    void Read(PgBookSession s, Dictionary<int, TP> parents);
}

sealed class PgKid<TP, TC> : IPgKid<TP> where TC : class
{
    readonly PgDatabase _db;
    readonly string _table;
    readonly string _parentCol;
    readonly Func<TP, IList<TC>?> _get;
    readonly Action<TP, List<TC>> _set;
    readonly object _gate = new();
    PgMap<TC>? _map;

    public PgKid(PgDatabase db, string table, string parentCol, Func<TP, IList<TC>?> get, Action<TP, List<TC>> set)
    {
        _db = db;
        _table = table;
        _parentCol = parentCol;
        _get = get;
        _set = set;
    }

    PgTableInfo Info => _db.BookCatalog[_table];

    PgMap<TC> Map
    {
        get
        {
            lock (_gate) return _map ??= new PgMap<TC>(Info);
        }
    }

    public void Write(PgBookSession s, TP parent, int parentId)
    {
        var items = _get(parent);
        if (items == null || items.Count == 0) return;
        var info = Info;
        var parentIdx = info.Index(_parentCol);
        var posIdx = info.Index("pos");
        var map = Map;
        var rows = new List<object?[]>(items.Count);
        for (var i = 0; i < items.Count; i++)
        {
            var row = map.ToRow(items[i]);
            row[parentIdx] = parentId;
            row[posIdx] = i;
            rows.Add(row);
        }
        PgRows.Insert(s.Conn, s.Schema, info, rows);
    }

    public void Read(PgBookSession s, Dictionary<int, TP> parents)
    {
        var info = Info;
        var parentIdx = info.Index(_parentCol);
        var sql = $"select {info.ColumnList} from {PgRows.Q(s.Schema, _table)} where \"{_parentCol}\" = any($1) order by \"{_parentCol}\", pos";
        var lists = new Dictionary<int, List<TC>>();
        var map = Map;
        using var cmd = new NpgsqlCommand(sql, s.Conn, s.Tx);
        cmd.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Integer, Value = parents.Keys.ToArray() });
        using var r = cmd.ExecuteReader();
        var n = info.Columns.Length;
        while (PgStats.Read(r))
        {
            var row = new object?[n];
            for (var i = 0; i < n; i++) row[i] = r.IsDBNull(i) ? null : r.GetValue(i);
            var pid = Convert.ToInt32(row[parentIdx]);
            if (!lists.TryGetValue(pid, out var list)) lists[pid] = list = new();
            list.Add(map.FromRow(row));
        }
        foreach (var (pid, list) in lists)
            if (parents.TryGetValue(pid, out var parent)) _set(parent, list);
    }
}
