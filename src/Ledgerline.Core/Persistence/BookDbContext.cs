using Ledgerline.Core.Primitives;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace Ledgerline.Core.Persistence;

internal static class SystemIdDbHelper
{
    internal static void ConfigureSystemIds(ModelBuilder modelBuilder)
    {
        foreach (var entityType in modelBuilder.Model.GetEntityTypes())
        {
            if (typeof(IHasSystemId).IsAssignableFrom(entityType.ClrType))
            {
                var eb = modelBuilder.Entity(entityType.ClrType);
                eb.Property<Guid>(nameof(IHasSystemId.SystemId))
                    .IsRequired()
                    .HasDefaultValueSql("gen_random_uuid()");
                eb.HasIndex(nameof(IHasSystemId.SystemId)).IsUnique();
            }
        }
    }

    internal static void StampSystemIds(ChangeTracker changeTracker)
    {
        foreach (var entry in changeTracker.Entries<IHasSystemId>())
        {
            if (entry.State == EntityState.Added)
            {
                if (entry.Entity.SystemId == Guid.Empty)
                    entry.Entity.SystemId = Guid.CreateVersion7();
            }
            else if (entry.State == EntityState.Modified)
            {
                entry.Property(x => x.SystemId).IsModified = false;
            }
        }
    }
}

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
        SystemIdDbHelper.ConfigureSystemIds(modelBuilder);
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        SystemIdDbHelper.StampSystemIds(ChangeTracker);
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        SystemIdDbHelper.StampSystemIds(ChangeTracker);
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }
}
