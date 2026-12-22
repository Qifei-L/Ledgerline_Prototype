using Ledgerline.Core.Persistence;
using Ledgerline.Modules.Inventory;
using Ledgerline.Modules.Purchases;
using Microsoft.EntityFrameworkCore;

namespace Ledgerline.Modules.Mfg;

public static class MfgDbExtensions
{
    extension(BookDbContext db)
    {
        public DbSet<ProductionBom> ProductionBoms => db.Set<ProductionBom>();
        public DbSet<ProductionBomLine> ProductionBomLines => db.Set<ProductionBomLine>();
        public DbSet<WorkCenter> WorkCenters => db.Set<WorkCenter>();
        public DbSet<Routing> Routings => db.Set<Routing>();
        public DbSet<RoutingOperation> RoutingOperations => db.Set<RoutingOperation>();
        public DbSet<ProductionOrder> ProductionOrders => db.Set<ProductionOrder>();
        public DbSet<SubcontractOrder> SubcontractOrders => db.Set<SubcontractOrder>();
    }
}

public sealed class MfgDbConfig : IBookModelConfigurer
{
    public void Configure(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<ProductionBom>(b =>
        {
            b.ToTable("mfg_bom");
            b.HasKey(x => x.Id);
            b.Property(x => x.Code).HasMaxLength(32).IsRequired();
            b.Property(x => x.VersionCode).HasMaxLength(16).IsRequired();
            b.Property(x => x.Status).HasConversion<string>().HasMaxLength(24);
            b.Property(x => x.CreatedBy).HasMaxLength(160).IsRequired();
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasIndex(x => new { x.Code, x.VersionCode }).IsUnique();
            b.HasOne<Item>().WithMany().HasForeignKey(x => x.ParentItemId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<ProductionBomLine>(b =>
        {
            b.ToTable("mfg_bom_line");
            b.HasKey(x => x.Id);
            b.Property(x => x.QtyPer).HasPrecision(20, 6);
            b.Property(x => x.ScrapPct).HasPrecision(10, 4);
            b.HasIndex(x => new { x.ProductionBomId, x.LineNo }).IsUnique();
            b.HasOne(x => x.Bom).WithMany(h => h.Lines).HasForeignKey(x => x.ProductionBomId).OnDelete(DeleteBehavior.Cascade);
            b.HasOne<Item>().WithMany().HasForeignKey(x => x.ComponentItemId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<WorkCenter>(b =>
        {
            b.ToTable("mfg_work_center");
            b.HasKey(x => x.Id);
            b.Property(x => x.Code).HasMaxLength(32).IsRequired();
            b.Property(x => x.Name).HasMaxLength(200).IsRequired();
            b.Property(x => x.CapacityMinutesPerDay).HasPrecision(14, 4);
            b.Property(x => x.DirectCostPerMinute).HasPrecision(20, 6);
            b.Property(x => x.OverheadRatePct).HasPrecision(10, 4);
            b.Property(x => x.CreatedBy).HasMaxLength(160).IsRequired();
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasIndex(x => x.Code).IsUnique();
        });

        modelBuilder.Entity<Routing>(b =>
        {
            b.ToTable("mfg_routing");
            b.HasKey(x => x.Id);
            b.Property(x => x.Code).HasMaxLength(32).IsRequired();
            b.Property(x => x.VersionCode).HasMaxLength(16).IsRequired();
            b.Property(x => x.Status).HasConversion<string>().HasMaxLength(24);
            b.Property(x => x.CreatedBy).HasMaxLength(160).IsRequired();
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasIndex(x => new { x.Code, x.VersionCode }).IsUnique();
        });

        modelBuilder.Entity<RoutingOperation>(b =>
        {
            b.ToTable("mfg_routing_op");
            b.HasKey(x => x.Id);
            b.Property(x => x.WorkCenterCode).HasMaxLength(32).IsRequired();
            b.Property(x => x.Description).HasMaxLength(200).IsRequired();
            b.Property(x => x.SetupMinutes).HasPrecision(14, 4);
            b.Property(x => x.RunMinutesPerUnit).HasPrecision(14, 4);
            b.Property(x => x.SubcontractUnitFee).HasPrecision(20, 6);
            b.HasIndex(x => new { x.RoutingId, x.OpNo }).IsUnique();
            b.HasOne(x => x.Routing).WithMany(r => r.Operations).HasForeignKey(x => x.RoutingId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ProductionOrder>(b =>
        {
            b.ToTable("mfg_prod_order");
            b.HasKey(x => x.Id);
            b.Property(x => x.OrderNo).HasMaxLength(32).IsRequired();
            b.Property(x => x.Status).HasConversion<string>().HasMaxLength(24);
            b.Property(x => x.LocationCode).HasMaxLength(32).IsRequired();
            b.Property(x => x.Quantity).HasPrecision(20, 6);
            b.Property(x => x.QtyCompleted).HasPrecision(20, 6);
            b.Property(x => x.QtyScrapped).HasPrecision(20, 6);
            b.Property(x => x.StandardUnitCost).HasPrecision(20, 6);
            b.Property(x => x.ActualMaterialCost).HasPrecision(20, 4);
            b.Property(x => x.ActualCapacityCost).HasPrecision(20, 4);
            b.Property(x => x.SubcontractCost).HasPrecision(20, 4);
            b.Property(x => x.TotalVariance).HasPrecision(20, 4);
            b.Property(x => x.OutputDocNo).HasMaxLength(64);
            b.Property(x => x.FinishedGlDocNo).HasMaxLength(64);
            b.Property(x => x.CreatedBy).HasMaxLength(160).IsRequired();
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasIndex(x => x.OrderNo).IsUnique();
            b.HasOne<Item>().WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<SubcontractOrder>(b =>
        {
            b.ToTable("mfg_subcontract_order");
            b.HasKey(x => x.Id);
            b.Property(x => x.OrderNo).HasMaxLength(32).IsRequired();
            b.Property(x => x.Status).HasConversion<string>().HasMaxLength(24);
            b.Property(x => x.QtySent).HasPrecision(20, 6);
            b.Property(x => x.QtyReceived).HasPrecision(20, 6);
            b.Property(x => x.UnitFee).HasPrecision(20, 6);
            b.Property(x => x.TotalFee).HasPrecision(20, 4);
            b.Property(x => x.SettledGlDocNo).HasMaxLength(64);
            b.Property(x => x.CreatedBy).HasMaxLength(160).IsRequired();
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasIndex(x => x.OrderNo).IsUnique();
            b.HasOne<ProductionOrder>().WithMany().HasForeignKey(x => x.ProductionOrderId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<Vendor>().WithMany().HasForeignKey(x => x.VendorId).OnDelete(DeleteBehavior.Restrict);
        });
    }
}
