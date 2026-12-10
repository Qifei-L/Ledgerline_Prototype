using Ledgerline.Domain.Platform;
using Npgsql;

namespace Ledgerline.Infrastructure.Postgres;

/// One access to a book schema: one connection; when writing, a transaction too (only counts once Commit is called, rolled back without Commit).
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

/// How business module stores find the book schema:
///   * book id (the BookId in module data is the id in the book registry) -> the book code in the registry -> schema.
///   * The ids of module data are unique across the database (the counter is in mgmt.module_counter), so lookups that "only give an id" can search the book schemas one by one.
public sealed class PgBooks(PgDatabase db)
{
    public PgDatabase Db => db;

    /// Book id -> schema name; null if the registry does not have this book.
    public string? SchemaOf(int bookId)
    {
        using var c = db.Source.OpenConnection();
        using var cmd = new NpgsqlCommand("select code from mgmt.book where id = $1", c);
        cmd.Parameters.Add(new NpgsqlParameter { Value = bookId });
        return cmd.ExecuteScalar() is string code ? PgDatabase.SchemaOf(code) : null;
    }

    /// Read: if the book does not exist return null (the caller takes it as "no data").
    public PgBookSession? TryRead(int bookId)
    {
        var schema = SchemaOf(bookId);
        return schema == null ? null : OpenSchema(schema, write: false);
    }

    /// Write: if the book does not exist throw "book does not exist".
    public PgBookSession Write(int bookId)
    {
        var schema = SchemaOf(bookId) ?? throw new NotFoundDomainException(L.T("Book does not exist: #{0}", bookId));
        return OpenSchema(schema, write: true);
    }

    /// Write: if the book does not exist return null (used by the in-memory version for methods that "do nothing when not found").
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

    // ---------- Search the books one by one (for methods that only give an id) ----------

    /// All book schemas that have this table.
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

    /// Which book schema has a row in this table that meets the condition (the condition's parameters are written as $1, $2 ...); null if none.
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

    // ---------- id counters ----------

    /// The next id (the counter is in mgmt.module_counter and follows the caller's transaction, so a rollback does not use up a number).
    public int NextId(PgBookSession s, string counter)
    {
        using var cmd = s.Cmd(
            "insert into mgmt.module_counter (name, last_id) values ($1, 1) " +
            "on conflict (name) do update set last_id = module_counter.last_id + 1 returning last_id", counter);
        return Convert.ToInt32(cmd.ExecuteScalar());
    }

    /// A specified id was used: the counter is pushed at least to it.
    public void Reserve(PgBookSession s, string counter, int id)
    {
        using var cmd = s.Cmd(
            "insert into mgmt.module_counter (name, last_id) values ($1, $2) " +
            "on conflict (name) do update set last_id = greatest(module_counter.last_id, excluded.last_id)", counter, id);
        cmd.ExecuteNonQuery();
    }

    /// Same as the in-memory version: a given id (> 0) that nobody in the whole database uses is used as it is, otherwise the next one is taken; if a larger id was used the counter is pushed past it.
    /// Counter name = table name.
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
