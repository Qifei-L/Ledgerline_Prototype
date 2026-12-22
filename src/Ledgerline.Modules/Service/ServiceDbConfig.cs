using Ledgerline.Core.Persistence;
using Ledgerline.Modules.Inventory;
using Ledgerline.Modules.Sales;
using Microsoft.EntityFrameworkCore;

namespace Ledgerline.Modules.Service;

public static class ServiceDbExtensions
{
    extension(BookDbContext db)
    {
        public DbSet<ServiceItem> ServiceItems => db.Set<ServiceItem>();
        public DbSet<LoanerItem> LoanerItems => db.Set<LoanerItem>();
        public DbSet<ServiceContract> ServiceContracts => db.Set<ServiceContract>();
        public DbSet<ServiceDeferralEntry> ServiceDeferralEntries => db.Set<ServiceDeferralEntry>();
        public DbSet<ServiceOrder> ServiceOrders => db.Set<ServiceOrder>();
        public DbSet<ServiceOrderLine> ServiceOrderLines => db.Set<ServiceOrderLine>();
    }
}

public sealed class ServiceDbConfig : IBookModelConfigurer
{
    public void Configure(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<ServiceItem>(b =>
        {
            b.ToTable("srv_item");
            b.HasKey(x => x.Id);
            b.Property(x => x.Code).HasMaxLength(32).IsRequired();
            b.Property(x => x.Name).HasMaxLength(200).IsRequired();
            b.Property(x => x.SerialNo).HasMaxLength(64).IsRequired();
            b.Property(x => x.Status).HasConversion<string>().HasMaxLength(24);
            b.Property(x => x.CreatedBy).HasMaxLength(160).IsRequired();
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasIndex(x => x.Code).IsUnique();
            b.HasOne<Customer>().WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<Item>().WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<LoanerItem>(b =>
        {
            b.ToTable("srv_loaner");
            b.HasKey(x => x.Id);
            b.Property(x => x.Code).HasMaxLength(32).IsRequired();
            b.Property(x => x.Name).HasMaxLength(200).IsRequired();
            b.Property(x => x.SerialNo).HasMaxLength(64).IsRequired();
            b.Property(x => x.Status).HasConversion<string>().HasMaxLength(24);
            b.Property(x => x.CreatedBy).HasMaxLength(160).IsRequired();
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasIndex(x => x.Code).IsUnique();
        });

        modelBuilder.Entity<ServiceContract>(b =>
        {
            b.ToTable("srv_contract");
            b.HasKey(x => x.Id);
            b.Property(x => x.ContractNo).HasMaxLength(32).IsRequired();
            b.Property(x => x.AnnualAmount).HasPrecision(20, 4);
            b.Property(x => x.Status).HasConversion<string>().HasMaxLength(24);
            b.Property(x => x.CreatedBy).HasMaxLength(160).IsRequired();
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasIndex(x => x.ContractNo).IsUnique();
            b.HasOne<Customer>().WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<ServiceDeferralEntry>(b =>
        {
            b.ToTable("srv_deferral");
            b.HasKey(x => x.Id);
            b.Property(x => x.Amount).HasPrecision(20, 4);
            b.Property(x => x.GlDocNo).HasMaxLength(64);
            b.HasIndex(x => new { x.ServiceContractId, x.InstallmentNo }).IsUnique();
            b.HasOne(x => x.Contract).WithMany(c => c.Deferrals).HasForeignKey(x => x.ServiceContractId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ServiceOrder>(b =>
        {
            b.ToTable("srv_order");
            b.HasKey(x => x.Id);
            b.Property(x => x.OrderNo).HasMaxLength(32).IsRequired();
            b.Property(x => x.Priority).HasConversion<string>().HasMaxLength(24);
            b.Property(x => x.SlaResponseHours).HasPrecision(10, 2);
            b.Property(x => x.SlaResolveHours).HasPrecision(10, 2);
            b.Property(x => x.AssignedTechnician).HasMaxLength(160);
            b.Property(x => x.Status).HasConversion<string>().HasMaxLength(24);
            b.Property(x => x.InvoicedGlDocNo).HasMaxLength(64);
            b.Property(x => x.CreatedBy).HasMaxLength(160).IsRequired();
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasIndex(x => x.OrderNo).IsUnique();
            b.HasOne<Customer>().WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<ServiceItem>().WithMany().HasForeignKey(x => x.ServiceItemId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<ServiceOrderLine>(b =>
        {
            b.ToTable("srv_order_line");
            b.HasKey(x => x.Id);
            b.Property(x => x.Kind).HasConversion<string>().HasMaxLength(24);
            b.Property(x => x.Description).HasMaxLength(240).IsRequired();
            b.Property(x => x.Qty).HasPrecision(20, 6);
            b.Property(x => x.UnitPrice).HasPrecision(20, 6);
            b.HasIndex(x => new { x.ServiceOrderId, x.LineNo }).IsUnique();
            b.HasOne(x => x.ServiceOrder).WithMany(o => o.Lines).HasForeignKey(x => x.ServiceOrderId).OnDelete(DeleteBehavior.Cascade);
        });
    }
}
