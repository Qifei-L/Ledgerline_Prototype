using Ledgerline.Domain.Platform;
using Npgsql;

namespace Ledgerline.Infrastructure.Postgres;

/// 一次对一个账套 schema 的访问：一个连接；写的时候再带一个事务（Commit 了才算数，没 Commit 就回滚）。
public sealed class PgBookSession : IDisposable
{
    public NpgsqlConnection Conn { get; }
    public NpgsqlTransaction? Tx { get; }
    public string Schema { get; }

    internal PgBookSession(NpgsqlConnection conn, NpgsqlTransaction? tx, string schema)
    {
        Conn = conn;
        Tx = tx;
        Schema = schema;
    }

    public void Commit() => Tx?.Commit();

    public NpgsqlCommand Cmd(string sql, params object?[] ps)
    {
        var cmd = new NpgsqlCommand(sql, Conn, Tx);
        foreach (var p in ps) cmd.Parameters.Add(new NpgsqlParameter { Value = p ?? DBNull.Value });
        return cmd;
    }

    public void Dispose()
    {
        Tx?.Dispose();
        Conn.Dispose();
    }
}

/// 业务模块存储（审批、文件、固定资产……）找账套 schema 的办法：
///   * 账套 id（各模块数据里的 BookId，就是账套登记里的 id）→ 登记里的账套代码 → schema。
///   * 模块数据的 id 全库唯一（计数器在 mgmt.module_counter），所以"只给 id"的查找可以逐个账套 schema 找。
public sealed class PgBooks(PgDatabase db)
{
    public PgDatabase Db => db;

    /// 账套 id → schema 名；登记里没有这个账套返回 null。
    public string? SchemaOf(int bookId)
    {
        using var c = db.Source.OpenConnection();
        using var cmd = new NpgsqlCommand("select code from mgmt.book where id = $1", c);
        cmd.Parameters.Add(new NpgsqlParameter { Value = bookId });
        return cmd.ExecuteScalar() is string code ? PgDatabase.SchemaOf(code) : null;
    }

    /// 读：账套不存在返回 null（调用方当成"没有数据"）。
    public PgBookSession? TryRead(int bookId)
    {
        var schema = SchemaOf(bookId);
        return schema == null ? null : OpenSchema(schema, write: false);
    }

    /// 写：账套不存在抛"账套不存在"。
    public PgBookSession Write(int bookId)
    {
        var schema = SchemaOf(bookId) ?? throw new NotFoundDomainException(L.T("Book does not exist: #{0}", bookId));
        return OpenSchema(schema, write: true);
    }

    /// 写：账套不存在返回 null（内存版对"找不到就不动"的方法用）。
    public PgBookSession? TryWrite(int bookId)
    {
        var schema = SchemaOf(bookId);
        return schema == null ? null : OpenSchema(schema, write: true);
    }

    public PgBookSession OpenSchema(string schema, bool write)
    {
        db.EnsureBookSchema(schema);
        var conn = db.Source.OpenConnection();
        return new PgBookSession(conn, write ? conn.BeginTransaction() : null, schema);
    }

    public NpgsqlConnection Open() => db.Source.OpenConnection();

    // ---------- 逐个账套找（只给 id 的方法用） ----------

    /// 有这张表的所有账套 schema。
    public List<string> Schemas(NpgsqlConnection c, string table)
    {
        var list = new List<string>();
        using var cmd = new NpgsqlCommand(
            "select table_schema from information_schema.tables where table_name = $1 and table_schema like 'book\\_%' order by table_schema", c);
        cmd.Parameters.Add(new NpgsqlParameter { Value = table });
        using var r = cmd.ExecuteReader();
        while (r.Read()) list.Add(r.GetString(0));
        return list;
    }

    /// 哪个账套 schema 里这张表有满足条件的行（条件的参数写成 $1、$2……）；没有返回 null。
    public string? OwnerWhere(NpgsqlConnection c, string table, string where, params object?[] ps)
    {
        var schemas = Schemas(c, table);
        if (schemas.Count == 0) return null;
        var sql = string.Join(" union all ", schemas.Select(s => $"(select '{s}' from {PgRows.Q(s, table)} where {where} limit 1)")) + " limit 1";
        using var cmd = new NpgsqlCommand(sql, c);
        foreach (var p in ps) cmd.Parameters.Add(new NpgsqlParameter { Value = p ?? DBNull.Value });
        return cmd.ExecuteScalar() as string;
    }

    public string? OwnerOf(NpgsqlConnection c, string table, int id) => OwnerWhere(c, table, "id = $1", id);

    // ---------- id 计数器 ----------

    /// 下一个 id（计数器在 mgmt.module_counter，跟着调用方的事务走，回滚了就不占号）。
    public int NextId(PgBookSession s, string counter)
    {
        using var cmd = s.Cmd(
            "insert into mgmt.module_counter (name, last_id) values ($1, 1) " +
            "on conflict (name) do update set last_id = module_counter.last_id + 1 returning last_id", counter);
        return Convert.ToInt32(cmd.ExecuteScalar());
    }

    /// 用了一个指定的 id：计数器至少推到它。
    public void Reserve(PgBookSession s, string counter, int id)
    {
        using var cmd = s.Cmd(
            "insert into mgmt.module_counter (name, last_id) values ($1, $2) " +
            "on conflict (name) do update set last_id = greatest(module_counter.last_id, excluded.last_id)", counter, id);
        cmd.ExecuteNonQuery();
    }

    /// 和内存版一样：给了 id（>0）且全库没人用就照用，否则取下一个；用了更大的 id 就把计数器推到它后面。
    /// 计数器名 = 表名。
    public int AllocateId(PgBookSession s, string table, int requested)
    {
        if (requested > 0 && OwnerOf(s.Conn, table, requested) == null)
        {
            Reserve(s, table, requested);
            return requested;
        }
        return NextId(s, table);
    }
}
