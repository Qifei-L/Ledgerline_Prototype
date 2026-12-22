using Ledgerline.Core.Persistence;
using Ledgerline.Modules.Inventory;
using Microsoft.EntityFrameworkCore;

namespace Ledgerline.Modules.Wms;

internal static class WmsDbExtensions
{
    extension(BookDbContext db)
    {
        internal DbSet<Bin> Bins => db.Set<Bin>();
        internal DbSet<BinContent> BinContents => db.Set<BinContent>();
        internal DbSet<WarehouseActivity> WarehouseActivities => db.Set<WarehouseActivity>();
        internal DbSet<WarehouseActivityLine> WarehouseActivityLines => db.Set<WarehouseActivityLine>();
        internal DbSet<TransferOrder> TransferOrders => db.Set<TransferOrder>();
        internal DbSet<TransferOrderLine> TransferOrderLines => db.Set<TransferOrderLine>();
        internal DbSet<InventoryRevaluation> InventoryRevaluations => db.Set<InventoryRevaluation>();
        internal DbSet<PhysCount> PhysCounts => db.Set<PhysCount>();
        internal DbSet<PhysCountLine> PhysCountLines => db.Set<PhysCountLine>();
    }
}

public sealed class WmsDbConfig : IBookModelConfigurer
{
    public void Configure(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Bin>(b =>
        {
            b.ToTable("wms_bin");
            b.HasKey(x => new { x.LocationCode, x.Code });
            b.Property(x => x.LocationCode).HasMaxLength(32);
            b.Property(x => x.Code).HasMaxLength(32);
            b.Property(x => x.Description).HasMaxLength(200).IsRequired();
            b.Property(x => x.ZoneCode).HasMaxLength(32).IsRequired();
            b.Property(x => x.ZoneType).HasConversion<string>().HasMaxLength(24);
            b.Property(x => x.CapacityQty).HasPrecision(20, 6);
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasOne<Location>()
                .WithMany()
                .HasForeignKey(x => x.LocationCode)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<BinContent>(b =>
        {
            b.ToTable("wms_bin_content");
            b.HasKey(x => x.Id);
            b.Property(x => x.LocationCode).HasMaxLength(32).IsRequired();
            b.Property(x => x.BinCode).HasMaxLength(32).IsRequired();
            b.Property(x => x.LotNo).HasMaxLength(64).IsRequired();
            b.Property(x => x.Qty).HasPrecision(20, 6);
            b.HasIndex(x => new { x.LocationCode, x.BinCode, x.ItemId, x.LotNo }).IsUnique();
            b.HasOne<Item>().WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<WarehouseActivity>(b =>
        {
            b.ToTable("wms_activity");
            b.HasKey(x => x.Id);
            b.Property(x => x.ActivityNo).HasMaxLength(32).IsRequired();
            b.Property(x => x.Type).HasConversion<string>().HasMaxLength(24);
            b.Property(x => x.LocationCode).HasMaxLength(32).IsRequired();
            b.Property(x => x.Status).HasConversion<string>().HasMaxLength(24);
            b.Property(x => x.SourceDocNo).HasMaxLength(64).IsRequired();
            b.Property(x => x.CreatedBy).HasMaxLength(160).IsRequired();
            b.Property(x => x.RegisteredBy).HasMaxLength(160);
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasIndex(x => x.ActivityNo).IsUnique();
            b.HasOne<Location>().WithMany().HasForeignKey(x => x.LocationCode).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<WarehouseActivityLine>(b =>
        {
            b.ToTable("wms_activity_line");
            b.HasKey(x => x.Id);
            b.Property(x => x.LotNo).HasMaxLength(64).IsRequired();
            b.Property(x => x.SourceBinCode).HasMaxLength(32).IsRequired();
            b.Property(x => x.DestBinCode).HasMaxLength(32).IsRequired();
            b.Property(x => x.Qty).HasPrecision(20, 6);
            b.HasIndex(x => new { x.WarehouseActivityId, x.LineNo }).IsUnique();
            b.HasOne(x => x.Activity).WithMany(a => a.Lines).HasForeignKey(x => x.WarehouseActivityId).OnDelete(DeleteBehavior.Cascade);
            b.HasOne<Item>().WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<TransferOrder>(b =>
        {
            b.ToTable("wms_transfer_order");
            b.HasKey(x => x.Id);
            b.Property(x => x.OrderNo).HasMaxLength(32).IsRequired();
            b.Property(x => x.FromLocationCode).HasMaxLength(32).IsRequired();
            b.Property(x => x.InTransitLocationCode).HasMaxLength(32).IsRequired();
            b.Property(x => x.ToLocationCode).HasMaxLength(32).IsRequired();
            b.Property(x => x.Status).HasConversion<string>().HasMaxLength(24);
            b.Property(x => x.Memo).HasMaxLength(300).IsRequired();
            b.Property(x => x.CreatedBy).HasMaxLength(160).IsRequired();
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasIndex(x => x.OrderNo).IsUnique();
        });

        modelBuilder.Entity<TransferOrderLine>(b =>
        {
            b.ToTable("wms_transfer_order_line");
            b.HasKey(x => x.Id);
            b.Property(x => x.Qty).HasPrecision(20, 6);
            b.Property(x => x.QtyShipped).HasPrecision(20, 6);
            b.Property(x => x.QtyReceived).HasPrecision(20, 6);
            b.Property(x => x.ShippedDocNo).HasMaxLength(64);
            b.Property(x => x.ReceivedDocNo).HasMaxLength(64);
            b.Ignore(x => x.OutstandingQty);
            b.Ignore(x => x.QtyInTransit);
            b.HasIndex(x => new { x.TransferOrderId, x.LineNo }).IsUnique();
            b.HasOne(x => x.TransferOrder).WithMany(t => t.Lines).HasForeignKey(x => x.TransferOrderId).OnDelete(DeleteBehavior.Cascade);
            b.HasOne<Item>().WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<InventoryRevaluation>(b =>
        {
            b.ToTable("wms_inventory_revaluation");
            b.HasKey(x => x.Id);
            b.Property(x => x.RevalNo).HasMaxLength(32).IsRequired();
            b.Property(x => x.LocationCode).HasMaxLength(32).IsRequired();
            b.Property(x => x.QtyOnHand).HasPrecision(20, 6);
            b.Property(x => x.OldUnitCost).HasPrecision(20, 6);
            b.Property(x => x.NewUnitCost).HasPrecision(20, 6);
            b.Property(x => x.RevalAmount).HasPrecision(20, 4);
            b.Property(x => x.GlDocNo).HasMaxLength(64).IsRequired();
            b.Property(x => x.Reason).HasMaxLength(300).IsRequired();
            b.Property(x => x.CreatedBy).HasMaxLength(160).IsRequired();
            b.HasIndex(x => x.RevalNo).IsUnique();
            b.HasOne<Item>().WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<PhysCount>(b =>
        {
            b.ToTable("wms_phys_count");
            b.HasKey(x => x.Id);
            b.Property(x => x.CountNo).HasMaxLength(32).IsRequired();
            b.Property(x => x.LocationCode).HasMaxLength(32).IsRequired();
            b.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.Notes).HasMaxLength(300).IsRequired();
            b.Property(x => x.CreatedBy).HasMaxLength(160).IsRequired();
            b.Property(x => x.PostedBy).HasMaxLength(160);
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasIndex(x => x.CountNo).IsUnique();
            b.HasOne<Location>()
                .WithMany()
                .HasForeignKey(x => x.LocationCode)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<PhysCountLine>(b =>
        {
            b.ToTable("wms_phys_count_line");
            b.HasKey(x => x.Id);
            b.Property(x => x.QtyExpected).HasPrecision(20, 6);
            b.Property(x => x.QtyCounted).HasPrecision(20, 6);
            b.Ignore(x => x.QtyVariance);
            b.HasIndex(x => new { x.PhysCountId, x.LineNo }).IsUnique();
            b.HasOne(x => x.PhysCount).WithMany(c => c.Lines).HasForeignKey(x => x.PhysCountId).OnDelete(DeleteBehavior.Cascade);
            b.HasOne<Item>().WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
        });
    }
}
