using Ledgerline.Modules.Foundation;
using Ledgerline.Core.Persistence;
using Ledgerline.Modules.Gl;
using Microsoft.EntityFrameworkCore;

namespace Ledgerline.Modules.Inventory;

internal static class InventoryDbExtensions
{
    extension(BookDbContext db)
    {
        internal DbSet<Location> Locations => db.Set<Location>();
        internal DbSet<InventoryPostingGroup> InventoryPostingGroups => db.Set<InventoryPostingGroup>();
        internal DbSet<InventoryPostingSetup> InventoryPostingSetups => db.Set<InventoryPostingSetup>();
        internal DbSet<Item> Items => db.Set<Item>();
        internal DbSet<ItemUnitOfMeasure> ItemUnitsOfMeasure => db.Set<ItemUnitOfMeasure>();
        internal DbSet<ItemLedgerEntry> ItemLedgerEntries => db.Set<ItemLedgerEntry>();
        internal DbSet<ItemValueEntry> ItemValueEntries => db.Set<ItemValueEntry>();
        internal DbSet<ItemApplicationEntry> ItemApplicationEntries => db.Set<ItemApplicationEntry>();
    }
}

public sealed class InventoryDbConfig : IBookModelConfigurer
{
    public void Configure(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Location>(b =>
        {
            b.ToTable("inv_location");
            b.HasKey(x => x.Code);
            b.Property(x => x.Code).HasMaxLength(32);
            b.Property(x => x.Name).HasMaxLength(200).IsRequired();
            b.Property(x => x.Address).HasMaxLength(300).IsRequired();
            b.Property(x => x.Version).IsConcurrencyToken();
        });

        modelBuilder.Entity<InventoryPostingGroup>(b =>
        {
            b.ToTable("inv_posting_group");
            b.HasKey(x => x.Code);
            b.Property(x => x.Code).HasMaxLength(32);
            b.Property(x => x.Description).HasMaxLength(200).IsRequired();
            b.Property(x => x.Version).IsConcurrencyToken();
        });

        modelBuilder.Entity<InventoryPostingSetup>(b =>
        {
            b.ToTable("inv_posting_setup");
            b.HasKey(x => new { x.LocationCode, x.InventoryPostingGroupCode });
            b.Property(x => x.LocationCode).HasMaxLength(32);
            b.Property(x => x.InventoryPostingGroupCode).HasMaxLength(32);
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasOne<Location>().WithMany().HasForeignKey(x => x.LocationCode).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<InventoryPostingGroup>().WithMany().HasForeignKey(x => x.InventoryPostingGroupCode).OnDelete(DeleteBehavior.Restrict);
            // Unidirectional FKs to GlAccount: prevents deleting referenced inventory accounts.
            b.HasOne<GlAccount>().WithMany().HasForeignKey(x => x.InventoryAccountId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<GlAccount>().WithMany().HasForeignKey(x => x.CogsAccountId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<GlAccount>().WithMany().HasForeignKey(x => x.AdjustmentAccountId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<GlAccount>().WithMany().HasForeignKey(x => x.VarianceAccountId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<GlAccount>().WithMany().HasForeignKey(x => x.ExpectedCostAccountId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<GlAccount>().WithMany().HasForeignKey(x => x.ExpectedCostInterimAccountId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Item>(b =>
        {
            b.ToTable("inv_item");
            b.HasKey(x => x.Id);
            b.Property(x => x.ItemNo).HasMaxLength(32).IsRequired();
            b.Property(x => x.Description).HasMaxLength(200).IsRequired();
            b.Property(x => x.Type).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.CostingMethod).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.TrackingPolicy).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.BaseUnitOfMeasure).HasMaxLength(16).IsRequired();
            b.Property(x => x.InventoryPostingGroupCode).HasMaxLength(32).IsRequired();
            b.Property(x => x.VatProdGroupCode).HasMaxLength(32).IsRequired();
            b.Property(x => x.StandardCost).HasPrecision(20, 6);
            b.Property(x => x.UnitPrice).HasPrecision(20, 6);
            b.Property(x => x.CreatedBy).HasMaxLength(160).IsRequired();
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasIndex(x => x.ItemNo).IsUnique();
        });

        modelBuilder.Entity<ItemUnitOfMeasure>(b =>
        {
            b.ToTable("inv_item_uom");
            b.HasKey(x => x.Id);
            b.Property(x => x.Code).HasMaxLength(16).IsRequired();
            b.Property(x => x.QtyPerUnit).HasPrecision(20, 6);
            b.HasIndex(x => new { x.ItemId, x.Code }).IsUnique();
            b.HasOne(x => x.Item).WithMany(i => i.UnitsOfMeasure).HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ItemLedgerEntry>(b =>
        {
            b.ToTable("inv_item_ledger_entry");
            b.HasKey(x => x.Id);
            b.Property(x => x.LocationCode).HasMaxLength(32).IsRequired();
            b.Property(x => x.EntryType).HasConversion<string>().HasMaxLength(20);
            b.Property(x => x.DocumentNo).HasMaxLength(32).IsRequired();
            b.Property(x => x.Description).HasMaxLength(300).IsRequired();
            b.Property(x => x.LotNo).HasMaxLength(64).IsRequired();
            b.Property(x => x.SerialNo).HasMaxLength(64).IsRequired();
            b.Property(x => x.Quantity).HasPrecision(20, 6);
            b.Property(x => x.RemainingQuantity).HasPrecision(20, 6);
            b.Property(x => x.UnitCost).HasPrecision(20, 6);
            b.Property(x => x.CreatedBy).HasMaxLength(160).IsRequired();
            b.HasIndex(x => x.EntryNo).IsUnique();
            b.HasIndex(x => new { x.ItemId, x.LocationCode, x.PostingDate });
            b.HasOne<Item>().WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<ItemValueEntry>(b =>
        {
            b.ToTable("inv_value_entry");
            b.HasKey(x => x.Id);
            b.Property(x => x.LocationCode).HasMaxLength(32).IsRequired();
            b.Property(x => x.ValueEntryType).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.DocumentNo).HasMaxLength(32).IsRequired();
            b.Property(x => x.Description).HasMaxLength(300).IsRequired();
            b.Property(x => x.ValuedQuantity).HasPrecision(20, 6);
            b.Property(x => x.CostAmountActual).HasPrecision(20, 6);
            b.Property(x => x.CostAmountExpected).HasPrecision(20, 6);
            b.Property(x => x.SalesAmountActual).HasPrecision(20, 6);
            b.Property(x => x.CreatedBy).HasMaxLength(160).IsRequired();
            b.HasIndex(x => x.EntryNo).IsUnique();
            b.HasIndex(x => new { x.ItemId, x.LocationCode, x.PostingDate });
            b.HasOne<ItemLedgerEntry>().WithMany().HasForeignKey(x => x.ItemLedgerEntryId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<ItemApplicationEntry>(b =>
        {
            b.ToTable("inv_item_application_entry");
            b.HasKey(x => x.Id);
            b.Property(x => x.Quantity).HasPrecision(20, 6);
            b.HasIndex(x => x.InboundItemEntryId);
            b.HasIndex(x => x.OutboundItemEntryId);
        });

        modelBuilder.Entity<InventoryModuleSetup>(b =>
        {
            b.ToTable("inv_module_setup");
            b.HasKey(x => x.Id);
            b.Property(x => x.AutomaticCostAdjustment).HasMaxLength(24).IsRequired();
            b.Property(x => x.AverageCostCalcType).HasMaxLength(32).IsRequired();
            b.Property(x => x.AverageCostPeriod).HasMaxLength(32).IsRequired();
            b.Property(x => x.DefaultCostingMethod).HasMaxLength(24).IsRequired();
            b.Property(x => x.DefaultLocationCode).HasMaxLength(32);
            b.Property(x => x.Version).IsConcurrencyToken();
        });
    }
}
