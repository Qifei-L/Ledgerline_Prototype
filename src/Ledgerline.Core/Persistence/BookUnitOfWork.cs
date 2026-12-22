using System.Data;
using System.Globalization;
using System.Text.RegularExpressions;
using Ledgerline.Core.Primitives;
using Ledgerline.Core.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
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

    private static readonly Regex CreateTableRegex = new(@"(?m)^CREATE TABLE (?!IF NOT EXISTS )", RegexOptions.Compiled);
    private static readonly Regex CreateUniqueIndexRegex = new(@"(?m)^CREATE UNIQUE INDEX (?!IF NOT EXISTS )", RegexOptions.Compiled);
    private static readonly Regex CreateIndexRegex = new(@"(?m)^CREATE INDEX (?!IF NOT EXISTS )", RegexOptions.Compiled);
    private static readonly Regex CreateSequenceRegex = new(@"(?m)^CREATE SEQUENCE (?!IF NOT EXISTS )", RegexOptions.Compiled);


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

        long existing;
        using (var check = conn.CreateCommand())
        {
            check.CommandText = "SELECT count(*) FROM information_schema.tables WHERE table_schema = @s";
            var p = check.CreateParameter();
            p.ParameterName = "@s";
            p.Value = schema;
            check.Parameters.Add(p);
            existing = Convert.ToInt64(await check.ExecuteScalarAsync(ct));
        }

        var creator = db.GetService<IRelationalDatabaseCreator>();
        var script = creator.GenerateCreateScript();

        if (existing == 0)
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = script;
            await cmd.ExecuteNonQueryAsync(ct);
            return;
        }

        // Existing schema upgrade path: idempotently create any newly added tables, columns, and indexes.
        var idempotentScript = CreateTableRegex.Replace(script, "CREATE TABLE IF NOT EXISTS ");
        idempotentScript = CreateUniqueIndexRegex.Replace(idempotentScript, "CREATE UNIQUE INDEX IF NOT EXISTS ");
        idempotentScript = CreateIndexRegex.Replace(idempotentScript, "CREATE INDEX IF NOT EXISTS ");
        idempotentScript = CreateSequenceRegex.Replace(idempotentScript, "CREATE SEQUENCE IF NOT EXISTS ");

        var statements = SplitPostgresStatements(idempotentScript);

        var deferredIndexStatements = new List<string>();
        foreach (var stmt in statements)
        {
            if (stmt.StartsWith("CREATE INDEX ", StringComparison.OrdinalIgnoreCase)
                || stmt.StartsWith("CREATE UNIQUE INDEX ", StringComparison.OrdinalIgnoreCase))
            {
                deferredIndexStatements.Add(stmt);
                continue;
            }
            await ExecuteIdempotentStatementAsync(conn, stmt, ct);
        }

        await EnsureMissingColumnsAsync(db, conn, schema, ct);

        foreach (var idxStmt in deferredIndexStatements)
        {
            await ExecuteIdempotentStatementAsync(conn, idxStmt, ct);
        }
    }

    private static List<string> SplitPostgresStatements(string sql)
    {
        var list = new List<string>();
        var sb = new System.Text.StringBuilder();
        var inSingleQuote = false;
        string? dollarTag = null;

        for (int i = 0; i < sql.Length; i++)
        {
            var c = sql[i];
            if (dollarTag != null)
            {
                if (c == '$' && sql.AsSpan(i).StartsWith(dollarTag.AsSpan()))
                {
                    sb.Append(dollarTag);
                    i += dollarTag.Length - 1;
                    dollarTag = null;
                    continue;
                }
                sb.Append(c);
                continue;
            }

            if (inSingleQuote)
            {
                sb.Append(c);
                if (c == '\'')
                {
                    if (i + 1 < sql.Length && sql[i + 1] == '\'')
                    {
                        sb.Append('\'');
                        i++;
                    }
                    else
                    {
                        inSingleQuote = false;
                    }
                }
                continue;
            }

            if (c == '\'')
            {
                inSingleQuote = true;
                sb.Append(c);
                continue;
            }

            if (c == '$')
            {
                int end = i + 1;
                while (end < sql.Length && (char.IsLetterOrDigit(sql[end]) || sql[end] == '_'))
                    end++;
                if (end < sql.Length && sql[end] == '$')
                {
                    dollarTag = sql.Substring(i, end - i + 1);
                    sb.Append(dollarTag);
                    i = end;
                    continue;
                }
            }

            if (c == ';')
            {
                var stmt = sb.ToString().Trim();
                if (!string.IsNullOrWhiteSpace(stmt))
                    list.Add(stmt);
                sb.Clear();
                continue;
            }

            sb.Append(c);
        }

        var tail = sb.ToString().Trim();
        if (!string.IsNullOrWhiteSpace(tail))
            list.Add(tail);
        return list;
    }

    private static async Task ExecuteIdempotentStatementAsync(System.Data.Common.DbConnection conn, string statement, CancellationToken ct)
    {
        try
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = statement + ";";
            await cmd.ExecuteNonQueryAsync(ct);
        }
        catch (PostgresException ex) when (ex.SqlState is
            PostgresErrorCodes.DuplicateTable or
            PostgresErrorCodes.DuplicateObject or
            PostgresErrorCodes.DuplicateColumn or
            PostgresErrorCodes.DuplicateSchema)
        {
            // Already exists in upgraded schema; safe to skip.
        }
    }

    private static async Task EnsureMissingColumnsAsync(DbContext db, System.Data.Common.DbConnection conn, string schema, CancellationToken ct)
    {
        var existingCols = new HashSet<(string Table, string Column)>(EqualityComparer<(string, string)>.Default);
        using (var colCmd = conn.CreateCommand())
        {
            colCmd.CommandText = "SELECT table_name, column_name FROM information_schema.columns WHERE table_schema = @s";
            var p = colCmd.CreateParameter();
            p.ParameterName = "@s";
            p.Value = schema;
            colCmd.Parameters.Add(p);
            await using var reader = await colCmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                existingCols.Add((reader.GetString(0), reader.GetString(1)));
            }
        }

        foreach (var entityType in db.Model.GetEntityTypes())
        {
            var tableName = entityType.GetTableName();
            if (string.IsNullOrWhiteSpace(tableName)) continue;
            var tableSchema = entityType.GetSchema() ?? schema;
            if (!string.Equals(tableSchema, schema, StringComparison.Ordinal)) continue;

            var storeId = StoreObjectIdentifier.Table(tableName, tableSchema);
            foreach (var prop in entityType.GetProperties())
            {
                var colName = prop.GetColumnName(storeId);
                if (string.IsNullOrWhiteSpace(colName)) continue;
                if (existingCols.Contains((tableName, colName))) continue;

                var storeType = prop.GetColumnType(storeId);
                var alterSql = prop.IsNullable
                    ? $"ALTER TABLE \"{tableSchema}\".\"{tableName}\" ADD COLUMN IF NOT EXISTS \"{colName}\" {storeType}"
                    : $"ALTER TABLE \"{tableSchema}\".\"{tableName}\" ADD COLUMN IF NOT EXISTS \"{colName}\" {storeType} NOT NULL DEFAULT {GetSafeDefaultSql(prop, storeType)}";

                await ExecuteIdempotentStatementAsync(conn, alterSql, ct);
                existingCols.Add((tableName, colName));
            }
        }
    }

    private static string GetSafeDefaultSql(IProperty prop, string storeType)
    {
        var defaultSql = prop.GetDefaultValueSql();
        if (!string.IsNullOrWhiteSpace(defaultSql))
            return defaultSql;

        var defaultVal = prop.GetDefaultValue();
        if (defaultVal is bool b) return b ? "TRUE" : "FALSE";
        if (defaultVal is string s) return $"'{s.Replace("'", "''")}'";
        if (defaultVal is int or long or short or byte or decimal or double or float)
            return Convert.ToString(defaultVal, CultureInfo.InvariantCulture) ?? "0";

        var t = storeType.ToLowerInvariant();
        if (t.Contains("bool")) return "FALSE";
        if (t.Contains("int") || t.Contains("numeric") || t.Contains("decimal") || t.Contains("real") || t.Contains("double")) return "0";
        if (t.Contains("timestamp with time zone") || t.Contains("timestamptz")) return "TIMESTAMPTZ '1970-01-01 00:00:00+00'";
        if (t.Contains("timestamp")) return "TIMESTAMP '1970-01-01 00:00:00'";
        if (t == "date") return "DATE '1970-01-01'";
        if (t.Contains("json")) return "'{}'::jsonb";
        if (t.Contains("bytea")) return "'\\x'::bytea";
        if (t.Contains("uuid")) return "'00000000-0000-0000-0000-000000000000'::uuid";
        return "''";
    }

    public static string ValidateSchemaName(string schema)
    {
        if (string.IsNullOrWhiteSpace(schema) || schema.Length > 63 || !schema.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '_'))
            throw new ValidationDomainException($"Invalid book schema name: '{schema}'");
        return schema;
    }

    public ValueTask DisposeAsync() => _dataSource.DisposeAsync();
}
