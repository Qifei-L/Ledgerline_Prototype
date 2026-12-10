using System.Reflection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Ledgerline.Infrastructure.Postgres;

/// 选哪种存储：Ledgerline:Store = json（默认，和以前完全一样）、postgres（Ledgerline:Postgres:ConnectionString）
/// 或 direct（同一个连接串；账本不常驻内存，每次操作一个数据库事务，见 DirectBookStore）。
public static class StoreMode
{
    /// 数据放在 PostgreSQL 里（postgres 和 direct 两种）：管理库、模块表、备份等都一样走数据库。
    public static bool IsPostgres(IServiceProvider sp) =>
        string.Equals(Mode(sp), "postgres", StringComparison.OrdinalIgnoreCase) || IsDirect(sp);

    /// direct：账本本身也不常驻内存，每次操作载入、写回、提交。
    public static bool IsDirect(IServiceProvider sp) =>
        string.Equals(Mode(sp), "direct", StringComparison.OrdinalIgnoreCase);

    static string? Mode(IServiceProvider sp) => sp.GetService<IConfiguration>()?["Ledgerline:Store"];

    public static string ConnectionString(IServiceProvider sp) =>
        sp.GetService<IConfiguration>()?["Ledgerline:Postgres:ConnectionString"]
        ?? throw new InvalidOperationException(L.T("Ledgerline:Store=postgres / direct needs Ledgerline:Postgres:ConnectionString to be configured"));

    /// 注册一个存储端口：postgres 模式用 Pg 实现，其余模式用原来的内存实现。
    public static IServiceCollection AddStore<TPort, TMemory, TPg>(this IServiceCollection services)
        where TPort : class where TMemory : class, TPort where TPg : class, TPort =>
        services.AddSingleton<TPort>(sp => IsPostgres(sp)
            ? ActivatorUtilities.CreateInstance<TPg>(sp)
            : ActivatorUtilities.CreateInstance<TMemory>(sp));
}

/// 一个 PostgreSQL 数据库：一个管理区（schema mgmt）加每个账套一个 schema（book_&lt;小写代码&gt;）。
/// 建表只有两份嵌入的脚本：0001_management.sql、0001_book.sql（账套那份在每个账套的 schema 里各应用一次）。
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

    /// 账套代码 → schema 名：book_ + 小写，非字母数字的字符换成下划线。
    public static string SchemaOf(string code) =>
        "book_" + new string(code.Trim().ToLowerInvariant().Select(c => char.IsAsciiLetterOrDigit(c) ? c : '_').ToArray());

    /// 账套库的表结构（读自第一个建好的账套 schema；所有账套一样）。
    public PgCatalog BookCatalog => _bookCatalog ?? throw new InvalidOperationException(L.T("No book schema has been created yet"));

    BookTables? _bookTables;

    /// 快照 ↔ 表的对应（登记一次，所有账套共用）。要先建过一个账套 schema。
    public BookTables BookTables
    {
        get
        {
            lock (_lock) return _bookTables ??= new BookTables(BookCatalog);
        }
    }

    /// 保证账套的 schema 和表都在（没有就按嵌入脚本建）。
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

    /// 删掉一个账套的整个 schema（目前没有页面或接口调它；删账套流程出现时用）。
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

    /// schema 已经在库里被别处删掉了：只更新"已建好"登记。
    public void ForgetBookSchema(string schema)
    {
        lock (_lock) _ready.Remove(schema);
    }

    /// 账套改了代码（schema 已经在库里改名）：参数依次是旧代码、新代码、旧 schema、新 schema。
    /// 各账套的存储（PostgresBookStore）靠它把内存里"上次保存的行"和当前公司代码换到新键下。
    public event Action<string, string, string, string>? BookRenamed;

    /// 库里的 schema 改名成功后调：更新"已建好"登记并通知各存储。
    public void NotifyBookRenamed(string oldCode, string newCode, string oldSchema, string newSchema)
    {
        lock (_lock)
        {
            if (_ready.Remove(oldSchema)) _ready.Add(newSchema);
        }
        BookRenamed?.Invoke(oldCode, newCode, oldSchema, newSchema);
    }

    /// 一个账套的模块数据被整体换掉（复制、重置、从备份恢复、删除）：参数是账套 id。
    /// 在内存里缓存了这个账套设置的服务（BcConfigService）靠它丢掉缓存。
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
