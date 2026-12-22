using Ledgerline.Core.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Ledgerline.Modules.Resources;

public static class ResourcesDbExtensions
{
    extension(BookDbContext db)
    {
        public DbSet<Resource> Resources => db.Set<Resource>();
        public DbSet<ResourceLedgerEntry> ResourceLedgerEntries => db.Set<ResourceLedgerEntry>();
    }
}

public sealed class ResourcesDbConfig : IBookModelConfigurer
{
    public void Configure(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Resource>(b =>
        {
            b.ToTable("res_resource");
            b.HasKey(x => x.Id);
            b.Property(x => x.ResourceNo).HasMaxLength(32).IsRequired();
            b.Property(x => x.Name).HasMaxLength(200).IsRequired();
            b.Property(x => x.Type).HasConversion<string>().HasMaxLength(24);
            b.Property(x => x.BaseUom).HasMaxLength(16).IsRequired();
            b.Property(x => x.DirectUnitCost).HasPrecision(20, 6);
            b.Property(x => x.IndirectCostPct).HasPrecision(10, 4);
            b.Property(x => x.UnitCost).HasPrecision(20, 6);
            b.Property(x => x.UnitPrice).HasPrecision(20, 6);
            b.Property(x => x.CreatedBy).HasMaxLength(160).IsRequired();
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasIndex(x => x.ResourceNo).IsUnique();
        });

        modelBuilder.Entity<ResourceLedgerEntry>(b =>
        {
            b.ToTable("res_ledger_entry");
            b.HasKey(x => x.Id);
            b.Property(x => x.EntryType).HasConversion<string>().HasMaxLength(24);
            b.Property(x => x.Quantity).HasPrecision(20, 6);
            b.Property(x => x.UnitCost).HasPrecision(20, 6);
            b.Property(x => x.TotalCost).HasPrecision(20, 4);
            b.Property(x => x.UnitPrice).HasPrecision(20, 6);
            b.Property(x => x.TotalPrice).HasPrecision(20, 4);
            b.Property(x => x.TaskCode).HasMaxLength(32);
            b.Property(x => x.DocumentNo).HasMaxLength(64).IsRequired();
            b.Property(x => x.Description).HasMaxLength(300).IsRequired();
            b.Property(x => x.GlDocNo).HasMaxLength(64);
            b.Property(x => x.CreatedBy).HasMaxLength(160).IsRequired();
            b.HasIndex(x => x.EntryNo).IsUnique();
            b.HasIndex(x => new { x.ResourceId, x.PostingDate });
            b.HasOne<Resource>().WithMany().HasForeignKey(x => x.ResourceId).OnDelete(DeleteBehavior.Restrict);
        });
    }
}
