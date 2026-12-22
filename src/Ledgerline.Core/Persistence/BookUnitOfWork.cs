using System.Data;
using Ledgerline.Core.Primitives;
using Ledgerline.Core.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;

namespace Ledgerline.Core.Persistence;

public sealed class PersistenceOptions
{
    public string ConnectionString { get; set; } = "Host=127.0.0.1;Port=5432;Database=ledgerline_v2;Username=postgres;Password=postgres";
}

public interface IBookContextFactory
{
    Task EnsureManagementSchemaAsync(CancellationToken ct = default);
    Task EnsureBookSchemaAsync(string schemaName, CancellationToken ct = default);
    ManagementDbContext CreateManagementDb();
    Task<T> ReadBookAsync<T>(string schemaName, Func<BookDbContext, Task<T>> action, CancellationToken ct = default);
    Task<T> WriteBookAsync<T>(string schemaName, bool lockBook, Func<BookDbContext, Task<T>> action, CancellationToken ct = default);
    Task<T> WriteBookAsync<T>(CallerContext caller, bool lockBook, Func<BookDbContext, Task<T>> action, CancellationToken ct = default)
    {
        if (caller.ReadOnly)
            throw new PermissionDeniedDomainException("Read-only users cannot modify book data.");
        return WriteBookAsync(caller.BookSchema, lockBook, action, ct);
    }
    Task<T> PreviewBookAsync<T>(string schemaName, Func<BookDbContext, Task<T>> action, CancellationToken ct = default);
    /// <summary>
    /// Opens a pooled read-only NpgsqlConnection scoped to the validated book schema (via SET LOCAL search_path)
    /// for pure-SQL reporting and dataset queries, bypassing EF Core change tracking and model overhead.
    /// </summary>
    Task<T> ReadSqlAsync<T>(string schemaName, Func<NpgsqlConnection, string, Task<T>> action, CancellationToken ct = default);
}

public sealed class PostgresBookContextFactory : IBookContextFactory, IAsyncDisposable
{
    private readonly NpgsqlDataSource _dataSource;
    private readonly IReadOnlyList<IManagementModelConfigurer> _mgmtConfigurers;
    private readonly IReadOnlyList<IBookModelConfigurer> _bookConfigurers;
    private readonly IReadOnlyList<IBookSchemaInitializer> _schemaInitializers;

    public PostgresBookContextFactory(
        PersistenceOptions options,
        IEnumerable<IManagementModelConfigurer> mgmtConfigurers,
        IEnumerable<IBookModelConfigurer> bookConfigurers,
        IEnumerable<IBookSchemaInitializer> schemaInitializers)
    {
        var builder = new NpgsqlDataSourceBuilder(options.ConnectionString);
        _dataSource = builder.Build();
        _mgmtConfigurers = mgmtConfigurers.ToList();
        _bookConfigurers = bookConfigurers.ToList();
        _schemaInitializers = schemaInitializers.ToList();
    }

    public ManagementDbContext CreateManagementDb()
    {
        var opts = new DbContextOptionsBuilder<ManagementDbContext>()
            .UseNpgsql(_dataSource)
            .Options;
        return new ManagementDbContext(opts, _mgmtConfigurers);
    }

    private BookDbContext CreateBookDb(string schemaName)
    {
        var safe = ValidateSchemaName(schemaName);
        var opts = new DbContextOptionsBuilder<BookDbContext>()
            .UseNpgsql(_dataSource)
            .ReplaceService<IModelCacheKeyFactory, BookModelCacheKeyFactory>()
            .Options;
        return new BookDbContext(opts, safe, _bookConfigurers);
    }

    public async Task EnsureManagementSchemaAsync(CancellationToken ct = default)
    {
        await using var db = CreateManagementDb();
        await ExecuteSchemaAndDdlAsync(db, ManagementDbContext.Schema, ct);
    }

    public async Task EnsureBookSchemaAsync(string schemaName, CancellationToken ct = default)
    {
        var safe = ValidateSchemaName(schemaName);
        await using var db = CreateBookDb(safe);
        await ExecuteSchemaAndDdlAsync(db, safe, ct);
        foreach (var init in _schemaInitializers)
            await init.InitializeAsync(db, safe, ct);
    }

    public async Task<T> ReadSqlAsync<T>(string schemaName, Func<NpgsqlConnection, string, Task<T>> action, CancellationToken ct = default)
    {
        var safe = ValidateSchemaName(schemaName);
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        await using (var setupCmd = new NpgsqlCommand($"SET TRANSACTION READ ONLY; SET LOCAL search_path TO \"{safe}\", public;", conn, tx))
        {
            await setupCmd.ExecuteNonQueryAsync(ct);
        }
        var result = await action(conn, safe);
        await tx.CommitAsync(ct);
        return result;
    }

    public async Task<T> ReadBookAsync<T>(string schemaName, Func<BookDbContext, Task<T>> action, CancellationToken ct = default)
    {
        await using var db = CreateBookDb(schemaName);
        db.ChangeTracker.QueryTrackingBehavior = QueryTrackingBehavior.NoTracking;
        return await action(db);
    }

    public async Task<T> WriteBookAsync<T>(string schemaName, bool lockBook, Func<BookDbContext, Task<T>> action, CancellationToken ct = default)
    {
        var safe = ValidateSchemaName(schemaName);
        await using var db = CreateBookDb(safe);
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        if (lockBook)
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtext({safe}))", ct);
        try
        {
            var result = await action(db);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return result;
        }
        catch (DbUpdateConcurrencyException)
        {
            await tx.RollbackAsync(ct);
            throw new ConflictDomainException("The record was modified by another user. Please refresh and try again.");
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.ForeignKeyViolation })
        {
            await tx.RollbackAsync(ct);
            throw new ConflictDomainException("This record is still referenced by another record and cannot be deleted. Block or deactivate it instead.");
        }
        catch
        {
            await tx.RollbackAsync(ct);
            throw;
        }
    }

    public async Task<T> PreviewBookAsync<T>(string schemaName, Func<BookDbContext, Task<T>> action, CancellationToken ct = default)
    {
        var safe = ValidateSchemaName(schemaName);
        await using var db = CreateBookDb(safe);
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        await tx.CreateSavepointAsync("ll_preview", ct);
        try
        {
            var result = await action(db);
            await tx.RollbackToSavepointAsync("ll_preview", ct);
            await tx.RollbackAsync(ct);
            return result;
        }
        catch
        {
            try { await tx.RollbackAsync(ct); } catch (Exception rollbackEx) { System.Diagnostics.Trace.TraceWarning($"Preview rollback warning: {rollbackEx.Message}"); }
            throw;
        }
    }

    private static async Task ExecuteSchemaAndDdlAsync(DbContext db, string schema, CancellationToken ct)
    {
        var conn = db.Database.GetDbConnection();
        if (conn.State != ConnectionState.Open)
            await conn.OpenAsync(ct);

        using (var createSchema = conn.CreateCommand())
        {
            createSchema.CommandText = $"CREATE SCHEMA IF NOT EXISTS \"{schema}\";";
            await createSchema.ExecuteNonQueryAsync(ct);
        }

        using (var check = conn.CreateCommand())
        {
            check.CommandText = "SELECT count(*) FROM information_schema.tables WHERE table_schema = @s";
            var p = check.CreateParameter();
            p.ParameterName = "@s";
            p.Value = schema;
            check.Parameters.Add(p);
            var existing = Convert.ToInt64(await check.ExecuteScalarAsync(ct));
            if (existing > 0) return;
        }

        var creator = db.GetService<IRelationalDatabaseCreator>();
        var script = creator.GenerateCreateScript();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = script;
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public static string ValidateSchemaName(string schema)
    {
        if (string.IsNullOrWhiteSpace(schema) || schema.Length > 63 || !schema.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '_'))
            throw new ValidationDomainException($"Invalid book schema name: '{schema}'");
        return schema;
    }

    public ValueTask DisposeAsync() => _dataSource.DisposeAsync();
}
