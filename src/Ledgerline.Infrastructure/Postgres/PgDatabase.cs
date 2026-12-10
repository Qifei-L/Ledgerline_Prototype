using System.Reflection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Ledgerline.Infrastructure.Postgres;

/// Which storage to use: Ledgerline:Store = json (default, exactly as before), postgres (Ledgerline:Postgres:ConnectionString)
/// or direct (the same connection string; the ledger is not kept resident in memory, one database transaction per operation, see DirectBookStore).
public static class StoreMode
{
    /// Data is kept in PostgreSQL (the two modes postgres and direct): the management database, module tables, backups etc. all go through the database the same way.
    public static bool IsPostgres(IServiceProvider sp) =>
        string.Equals(Mode(sp), "postgres", StringComparison.OrdinalIgnoreCase) || IsDirect(sp);

    /// direct: the ledger itself is not kept resident in memory either; each operation loads, writes back and commits.
    public static bool IsDirect(IServiceProvider sp) =>
        string.Equals(Mode(sp), "direct", StringComparison.OrdinalIgnoreCase);

    static string? Mode(IServiceProvider sp) => sp.GetService<IConfiguration>()?["Ledgerline:Store"];

    public static string ConnectionString(IServiceProvider sp) =>
        sp.GetService<IConfiguration>()?["Ledgerline:Postgres:ConnectionString"]
        ?? throw new InvalidOperationException(L.T("Ledgerline:Store=postgres / direct needs Ledgerline:Postgres:ConnectionString to be configured"));

    /// Register a storage port: postgres mode uses the Pg implementation, other modes use the original in-memory implementation.
    public static IServiceCollection AddStore<TPort, TMemory, TPg>(this IServiceCollection services)
        where TPort : class where TMemory : class, TPort where TPg : class, TPort =>
        services.AddSingleton<TPort>(sp => IsPostgres(sp)
            ? ActivatorUtilities.CreateInstance<TPg>(sp)
            : ActivatorUtilities.CreateInstance<TMemory>(sp));
}

/// One PostgreSQL database: one management area (schema mgmt) plus one schema per book (book_&lt;lowercase code&gt;).
/// There are only two embedded scripts for creating tables: 0001_management.sql, 0001_book.sql (the book one is applied once in the schema of each book).
public sealed class PgDatabase : IDisposable
{
    public const string Mgmt = "mgmt";

    readonly object _lock = new();
    readonly HashSet<string> _ready = new(StringComparer.Ordinal);
    PgCatalog? _bookCatalog;

    public NpgsqlDataSource Source { get; }
    public PgCatalog MgmtCatalog { get; }

    public PgDatabase(string connectionString)
    {
        Source = NpgsqlDataSource.Create(connectionString);
        using var conn = Source.OpenConnection();
        Apply(conn, "create schema if not exists " + Mgmt, Mgmt, "Ledgerline.Sql.0001_management.sql");
        MgmtCatalog = PgCatalog.Load(conn, Mgmt);
    }

    public PgDatabase(IServiceProvider sp) : this(StoreMode.ConnectionString(sp)) { }

    /// Book code -> schema name: book_ + lower case, with non-alphanumeric characters replaced by underscores.
    public static string SchemaOf(string code) =>
        "book_" + new string(code.Trim().ToLowerInvariant().Select(c => char.IsAsciiLetterOrDigit(c) ? c : '_').ToArray());

    /// The table structure of the book database (read from the first created book schema; the same for all books).
    public PgCatalog BookCatalog => _bookCatalog ?? throw new InvalidOperationException(L.T("No book schema has been created yet"));

    BookTables? _bookTables;

    /// The mapping between snapshot <-> tables (registered once, shared by all books). A book schema must have been created first.
    public BookTables BookTables
    {
        get
        {
            lock (_lock) return _bookTables ??= new BookTables(BookCatalog);
        }
    }

    /// Make sure the book's schema and tables are there (if not, create them from the embedded script).
    public void EnsureBookSchema(string schema)
    {
        lock (_lock)
        {
            if (_ready.Contains(schema)) return;
            using var conn = Source.OpenConnection();
            Apply(conn, "create schema if not exists \"" + schema + "\"", schema, "Ledgerline.Sql.0001_book.sql");
            _bookCatalog ??= PgCatalog.Load(conn, schema);
            _ready.Add(schema);
        }
    }

    public bool SchemaExists(string schema)
    {
        using var conn = Source.OpenConnection();
        using var cmd = new NpgsqlCommand("select exists (select 1 from information_schema.schemata where schema_name = @s)", conn);
        cmd.Parameters.AddWithValue("s", schema);
        return (bool)cmd.ExecuteScalar()!;
    }

    /// Delete the whole schema of a book (no page or interface calls it at present; to be used when the delete-book flow appears).
    public void DropBookSchema(string schema)
    {
        if (!schema.StartsWith("book_", StringComparison.Ordinal)) throw new ArgumentException(L.T("Only book schemas can be dropped"));
        lock (_lock)
        {
            using var conn = Source.OpenConnection();
            using var cmd = new NpgsqlCommand("drop schema if exists \"" + schema + "\" cascade", conn);
            cmd.ExecuteNonQuery();
            _ready.Remove(schema);
        }
    }

    /// The schema has already been deleted elsewhere in the database: only update the "already created" registry.
    public void ForgetBookSchema(string schema)
    {
        lock (_lock) _ready.Remove(schema);
    }

    /// A book's code was changed (the schema was already renamed in the database): the parameters are old code, new code, old schema, new schema in order.
    /// The store of each book (PostgresBookStore) uses it to move the in-memory "rows of the last save" and the current company code to the new key.
    public event Action<string, string, string, string>? BookRenamed;

    /// Called after the schema rename in the database succeeds: update the "already created" registry and notify the stores.
    public void NotifyBookRenamed(string oldCode, string newCode, string oldSchema, string newSchema)
    {
        lock (_lock)
        {
            if (_ready.Remove(oldSchema)) _ready.Add(newSchema);
        }
        BookRenamed?.Invoke(oldCode, newCode, oldSchema, newSchema);
    }

    /// A book's module data was replaced as a whole (copy, reset, restore from backup, delete): the parameter is the book id.
    /// Services that cache this book's settings in memory (BcConfigService) use it to drop their cache.
    public event Action<int>? BookDataReplaced;

    public void NotifyBookDataReplaced(int bookId) => BookDataReplaced?.Invoke(bookId);

    static void Apply(NpgsqlConnection conn, string createSchema, string schema, string resource)
    {
        using var tx = conn.BeginTransaction();
        using (var cmd = new NpgsqlCommand(createSchema, conn, tx)) cmd.ExecuteNonQuery();
        using (var cmd = new NpgsqlCommand("set local search_path to \"" + schema + "\"", conn, tx)) cmd.ExecuteNonQuery();
        using (var cmd = new NpgsqlCommand(ReadSql(resource), conn, tx)) cmd.ExecuteNonQuery();
        tx.Commit();
    }

    static string ReadSql(string resource)
    {
        using var s = typeof(PgDatabase).Assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException(L.T("The embedded table script {0} was not found", resource));
        using var r = new StreamReader(s);
        return r.ReadToEnd();
    }

    public void Dispose() => Source.Dispose();
}
