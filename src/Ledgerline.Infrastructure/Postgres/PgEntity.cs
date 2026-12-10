using Npgsql;

namespace Ledgerline.Infrastructure.Postgres;

/// Reading and writing a "one row, one object" table in the management database: query by condition, insert, update by primary key, delete by condition.
/// The parameters in a condition are written as $1, $2 ... and passed by position. Each call takes its own connection (connection pool).
public sealed class PgEntity<T> where T : class, new()
{
    readonly PgDatabase _db;
    readonly PgMap<T> _map;
    readonly string _q;
    readonly Func<T, long>? _getId;
    readonly Action<T, long>? _setId;

    public PgTableInfo Table => _map.Table;

    /// getId/setId: the id column of the table is auto-increment, so when Add is given no id (<= 0) the database gives one, and when one is given and not taken it is used as it is.
    public PgEntity(PgDatabase db, string table, Func<T, long>? getId = null, Action<T, long>? setId = null, bool honorJsonIgnore = true)
    {
        _db = db;
        _map = new PgMap<T>(db.MgmtCatalog[table], honorJsonIgnore: honorJsonIgnore);
        _q = PgDatabase.Mgmt + "." + table;
        _getId = getId;
        _setId = setId;
    }

    NpgsqlCommand Cmd(NpgsqlConnection c, string sql, object?[] ps)
    {
        var cmd = new NpgsqlCommand(sql, c);
        foreach (var p in ps) cmd.Parameters.Add(new NpgsqlParameter { Value = p ?? DBNull.Value });
        return cmd;
    }

    public List<T> Many(string? where = null, string? orderBy = null, int? limit = null, params object?[] ps) =>
        Raw($"select {_map.Table.ColumnList} from {_q}" + (where == null ? "" : " where " + where) +
            (orderBy == null ? "" : " order by " + orderBy) + (limit == null ? "" : " limit " + limit), ps);

    /// For statements you write yourself, the result columns must be all the columns of this table, in the table's column order (the select list uses Table.ColumnList, and so does update ... returning).
    public List<T> Raw(string sql, params object?[] ps)
    {
        using var c = _db.Source.OpenConnection();
        using var cmd = Cmd(c, sql, ps);
        using var r = cmd.ExecuteReader();
        var list = new List<T>();
        var n = _map.Table.Columns.Length;
        while (PgStats.Read(r))
        {
            var row = new object?[n];
            for (var i = 0; i < n; i++) row[i] = r.IsDBNull(i) ? null : r.GetValue(i);
            list.Add(_map.FromRow(row));
        }
        return list;
    }

    public T? One(string where, params object?[] ps) => Many(where, null, 1, ps).FirstOrDefault();

    public bool Exists(string where, params object?[] ps)
    {
        using var c = _db.Source.OpenConnection();
        using var cmd = Cmd(c, $"select exists (select 1 from {_q} where {where})", ps);
        return (bool)cmd.ExecuteScalar()!;
    }

    /// Insert. For tables with an auto-increment id: an id > 0 that is not taken is used, otherwise the database gives one and it is filled back.
    public T Insert(T obj)
    {
        using var c = _db.Source.OpenConnection();
        var t = _map.Table;
        var row = _map.ToRow(obj);
        var idCol = _getId == null ? -1 : t.Index("id");
        var withId = idCol >= 0 && _getId!(obj) > 0 && !ExistsOn(c, _getId(obj));
        var cols = Enumerable.Range(0, t.Columns.Length).Where(i => i != idCol || withId).ToArray();
        var sql = $"insert into {_q} ({string.Join(", ", cols.Select(i => "\"" + t.Columns[i].Name + "\""))}) " +
                  $"values ({string.Join(", ", cols.Select((_, n) => "$" + (n + 1)))})" + (idCol >= 0 ? " returning id" : "");
        using var cmd = new NpgsqlCommand(sql, c);
        foreach (var i in cols) cmd.Parameters.Add(PgRows.Param(t.Columns[i], row[i]));
        var id = cmd.ExecuteScalar();
        if (idCol >= 0)
        {
            _setId!(obj, Convert.ToInt64(id));
            if (withId)
            {
                // An id was given explicitly: push the auto-increment sequence past it, so that ids the database gives later will not collide with it.
                using var seq = new NpgsqlCommand($"select setval(pg_get_serial_sequence('{_q}', 'id'), (select max(id) from {_q}))", c);
                seq.ExecuteNonQuery();
            }
        }
        return obj;
    }

    bool ExistsOn(NpgsqlConnection c, long id)
    {
        using var cmd = new NpgsqlCommand($"select exists (select 1 from {_q} where id = $1)", c);
        cmd.Parameters.Add(new NpgsqlParameter { Value = id });
        return (bool)cmd.ExecuteScalar()!;
    }

    /// Update the other columns by primary key; returns whether the row was found.
    public bool Update(T obj)
    {
        using var c = _db.Source.OpenConnection();
        var t = _map.Table;
        var row = _map.ToRow(obj);
        var keyIdx = t.KeyIdx;
        var setIdx = Enumerable.Range(0, t.Columns.Length).Where(i => !keyIdx.Contains(i)).ToArray();
        var sql = $"update {_q} set " + string.Join(", ", setIdx.Select((i, n) => $"\"{t.Columns[i].Name}\" = ${n + 1}")) +
                  " where " + string.Join(" and ", keyIdx.Select((i, n) => $"\"{t.Columns[i].Name}\" = ${setIdx.Length + n + 1}"));
        using var cmd = new NpgsqlCommand(sql, c);
        foreach (var i in setIdx.Concat(keyIdx)) cmd.Parameters.Add(PgRows.Param(t.Columns[i], row[i]));
        return cmd.ExecuteNonQuery() > 0;
    }

    /// Insert, and if the primary key already exists change it (the primary key is the table's primary key columns).
    public void Upsert(T obj)
    {
        if (!Update(obj)) Insert(obj);
    }

    public int Delete(string where, params object?[] ps)
    {
        using var c = _db.Source.OpenConnection();
        using var cmd = Cmd(c, $"delete from {_q} where {where}", ps);
        return cmd.ExecuteNonQuery();
    }

    public int Execute(string sql, params object?[] ps)
    {
        using var c = _db.Source.OpenConnection();
        using var cmd = Cmd(c, sql, ps);
        return cmd.ExecuteNonQuery();
    }
}
