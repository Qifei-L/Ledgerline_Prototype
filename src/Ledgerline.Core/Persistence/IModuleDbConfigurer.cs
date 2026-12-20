using Microsoft.EntityFrameworkCore;

namespace Ledgerline.Core.Persistence;

/// <summary>Implemented by L1 management modules (e.g. IAM) to register EF Core entities in the mgmt schema.</summary>
public interface IManagementModelConfigurer
{
    void Configure(ModelBuilder modelBuilder);
}

/// <summary>Implemented by per-book modules (Foundation, GL, Bank, Tax, ...) to register EF Core entities in book_&lt;slug&gt;.</summary>
public interface IBookModelConfigurer
{
    void Configure(ModelBuilder modelBuilder);
}

/// <summary>Optional hook run after a book schema's DDL is created (e.g. installing PostgreSQL immutability triggers).</summary>
public interface IBookSchemaInitializer
{
    Task InitializeAsync(BookDbContext db, string safeSchemaName, CancellationToken ct = default);
}

public sealed record BookSeedContext(
    string Slug,
    string SchemaName,
    string Name,
    string BaseCurrency,
    decimal AmountRoundingPrecision,
    string CountryCode,
    string LocalName,
    string LocalAddress,
    string VatTin,
    string ActorEmail);

/// <summary>Implemented by per-book modules to seed initial rows when a new book schema is provisioned.</summary>
public interface IBookDataSeeder
{
    int Order { get; }
    Task SeedAsync(BookDbContext db, BookSeedContext ctx, CancellationToken ct = default);
}
