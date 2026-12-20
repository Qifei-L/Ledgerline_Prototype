using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace Ledgerline.Core.Persistence;

public sealed class BookModelCacheKeyFactory : IModelCacheKeyFactory
{
    public object Create(DbContext context, bool designTime) =>
        context is BookDbContext book
            ? (context.GetType(), book.SchemaName, designTime)
            : (context.GetType(), designTime);
}

public sealed class BookDbContext(
    DbContextOptions<BookDbContext> options,
    string schemaName,
    IEnumerable<IBookModelConfigurer> configurers) : DbContext(options)
{
    public string SchemaName { get; } = schemaName;

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(SchemaName);
        foreach (var cfg in configurers)
            cfg.Configure(modelBuilder);
    }
}
