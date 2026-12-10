using Npgsql;

namespace Ledgerline.Infrastructure.Postgres;

/// 管理库里一张"一行一个对象"的表的读写：按条件查、插入、按主键更新、按条件删除。
/// 条件里的参数写成 $1、$2……，按位置传。每次调用自己取一个连接（连接池）。
public sealed class PgEntity<T> where T : class, new()
{
    readonly PgDatabase _db;
    readonly PgMap<T> _map;
    readonly string _q;
    readonly Func<T, long>? _getId;
    readonly Action<T, long>? _setId;

    public PgTableInfo Table => _map.Table;

    /// getId/setId：表的 id 列是自增的，Add 时没给 id（≤0）就让数据库给，给了且没被占用就照用。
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

    /// 自己写的语句，结果列必须是这张表的全部列、按表里的列顺序（select 列表用 Table.ColumnList，update … returning 同理）。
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

    /// 插入。有自增 id 的表：id>0 且没被占用就用它，否则让数据库给并回填。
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
                // 显式给了 id：把自增序列推到它后面，之后让数据库给的 id 不会撞上。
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

    /// 按主键更新其余列；返回是否找到这一行。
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

    /// 插入，主键已存在就改（主键就是表的主键列）。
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
