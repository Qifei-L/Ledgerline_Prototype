using Microsoft.EntityFrameworkCore;

namespace Ledgerline.Core.Persistence;

public sealed class ManagementDbContext(
    DbContextOptions<ManagementDbContext> options,
    IEnumerable<IManagementModelConfigurer> configurers) : DbContext(options)
{
    public const string Schema = "mgmt";

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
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
