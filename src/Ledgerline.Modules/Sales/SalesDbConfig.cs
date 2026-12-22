using Ledgerline.Modules.Foundation;
using Ledgerline.Core.Persistence;
using Ledgerline.Modules.Gl;
using Ledgerline.Modules.Inventory;
using Microsoft.EntityFrameworkCore;

namespace Ledgerline.Modules.Sales;

internal static class SalesDbExtensions
{
    extension(BookDbContext db)
    {
        internal DbSet<CustomerPostingGroup> CustomerPostingGroups => db.Set<CustomerPostingGroup>();
        internal DbSet<Customer> Customers => db.Set<Customer>();
        internal DbSet<SalesDocument> SalesDocuments => db.Set<SalesDocument>();
        internal DbSet<SalesDocumentLine> SalesDocumentLines => db.Set<SalesDocumentLine>();
        internal DbSet<SalesShipment> SalesShipments => db.Set<SalesShipment>();
        internal DbSet<SalesShipmentLine> SalesShipmentLines => db.Set<SalesShipmentLine>();
        internal DbSet<CustLedgerEntry> CustLedgerEntries => db.Set<CustLedgerEntry>();
        internal DbSet<CustApplicationEntry> CustApplicationEntries => db.Set<CustApplicationEntry>();
    }
}

public sealed class SalesDbConfig : IBookModelConfigurer
{
    public void Configure(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<CustomerPostingGroup>(b =>
        {
            b.ToTable("sales_customer_posting_group");
            b.HasKey(x => x.Code);
            b.Property(x => x.Code).HasMaxLength(32);
            b.Property(x => x.Description).HasMaxLength(200).IsRequired();
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasOne<GlAccount>().WithMany().HasForeignKey(x => x.ReceivablesAccountId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<GlAccount>().WithMany().HasForeignKey(x => x.SalesRevenueAccountId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Customer>(b =>
        {
            b.ToTable("sales_customer");
            b.HasKey(x => x.Id);
            b.Property(x => x.CustomerNo).HasMaxLength(32).IsRequired();
            b.Property(x => x.Name).HasMaxLength(200).IsRequired();
            b.Property(x => x.PostingGroupCode).HasMaxLength(32).IsRequired();
            b.Property(x => x.VatBusGroupCode).HasMaxLength(32).IsRequired();
            b.Property(x => x.CurrencyCode).HasMaxLength(10).IsRequired();
            b.Property(x => x.TaxId).HasMaxLength(64).IsRequired();
            b.Property(x => x.Email).HasMaxLength(160).IsRequired();
            b.Property(x => x.Phone).HasMaxLength(64).IsRequired();
            b.Property(x => x.Address).HasMaxLength(300).IsRequired();
            b.Property(x => x.CreditLimit).HasPrecision(20, 6);
            b.Property(x => x.CreatedBy).HasMaxLength(160).IsRequired();
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasIndex(x => x.CustomerNo).IsUnique();
            b.HasOne<CustomerPostingGroup>().WithMany().HasForeignKey(x => x.PostingGroupCode).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<SalesDocument>(b =>
        {
            b.ToTable("sales_document");
            b.HasKey(x => x.Id);
            b.Property(x => x.DocumentNo).HasMaxLength(32).IsRequired();
            b.Property(x => x.DocumentType).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.ExternalDocumentNo).HasMaxLength(64).IsRequired();
            b.Property(x => x.CurrencyCode).HasMaxLength(10).IsRequired();
            b.Property(x => x.Description).HasMaxLength(300).IsRequired();
            b.Property(x => x.NetAmount).HasPrecision(20, 6);
            b.Property(x => x.TaxAmount).HasPrecision(20, 6);
            b.Property(x => x.GrossAmount).HasPrecision(20, 6);
            b.Property(x => x.Status).HasConversion<string>().HasMaxLength(24);
            b.Property(x => x.CreatedBy).HasMaxLength(160).IsRequired();
            b.Property(x => x.PostedBy).HasMaxLength(160);
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasIndex(x => x.DocumentNo).IsUnique();
            b.HasIndex(x => new { x.CustomerId, x.PostingDate });
            b.HasIndex(x => x.SourceOrderId);
            b.HasOne<Customer>().WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<SalesDocument>().WithMany().HasForeignKey(x => x.SourceOrderId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<SalesDocumentLine>(b =>
        {
            b.ToTable("sales_document_line");
            b.HasKey(x => x.Id);
            b.Property(x => x.LineType).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.LocationCode).HasMaxLength(32).IsRequired();
            b.Property(x => x.LotNo).HasMaxLength(64).IsRequired();
            b.Property(x => x.SerialNo).HasMaxLength(64).IsRequired();
            b.Property(x => x.Description).HasMaxLength(300).IsRequired();
            b.Property(x => x.Quantity).HasPrecision(20, 6);
            b.Property(x => x.QuantityShipped).HasPrecision(20, 6);
            b.Property(x => x.QuantityInvoiced).HasPrecision(20, 6);
            b.Property(x => x.UnitPrice).HasPrecision(20, 6);
            b.Property(x => x.VatProdGroupCode).HasMaxLength(32).IsRequired();
            b.Property(x => x.LineNetAmount).HasPrecision(20, 6);
            b.Property(x => x.LineTaxAmount).HasPrecision(20, 6);
            b.Property(x => x.LineGrossAmount).HasPrecision(20, 6);
            b.HasIndex(x => new { x.DocumentId, x.LineNo }).IsUnique();
            b.HasOne(x => x.Document).WithMany(d => d.Lines).HasForeignKey(x => x.DocumentId).OnDelete(DeleteBehavior.Cascade);
            b.HasOne<GlAccount>().WithMany().HasForeignKey(x => x.GlAccountId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<Item>().WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<SalesShipment>(b =>
        {
            b.ToTable("sales_shipment");
            b.HasKey(x => x.Id);
            b.Property(x => x.ShipmentNo).HasMaxLength(32).IsRequired();
            b.Property(x => x.Description).HasMaxLength(300).IsRequired();
            b.Property(x => x.CreatedBy).HasMaxLength(160).IsRequired();
            b.HasIndex(x => x.ShipmentNo).IsUnique();
            b.HasIndex(x => x.OrderId);
            b.HasOne<SalesDocument>().WithMany().HasForeignKey(x => x.OrderId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<Customer>().WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<SalesShipmentLine>(b =>
        {
            b.ToTable("sales_shipment_line");
            b.HasKey(x => x.Id);
            b.Property(x => x.LocationCode).HasMaxLength(32).IsRequired();
            b.Property(x => x.LotNo).HasMaxLength(64).IsRequired();
            b.Property(x => x.SerialNo).HasMaxLength(64).IsRequired();
            b.Property(x => x.Quantity).HasPrecision(20, 6);
            b.Property(x => x.QuantityInvoiced).HasPrecision(20, 6);
            b.HasIndex(x => x.OrderLineId);
            b.HasOne(x => x.Shipment).WithMany(s => s.Lines).HasForeignKey(x => x.ShipmentId).OnDelete(DeleteBehavior.Cascade);
            b.HasOne<SalesDocumentLine>().WithMany().HasForeignKey(x => x.OrderLineId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<Item>().WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<ItemLedgerEntry>().WithMany().HasForeignKey(x => x.ItemLedgerEntryId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<CustLedgerEntry>(b =>
        {
            b.ToTable("sales_cust_ledger_entry");
            b.HasKey(x => x.Id);
            b.Property(x => x.DocumentType).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.DocumentNo).HasMaxLength(32).IsRequired();
            b.Property(x => x.ExternalDocumentNo).HasMaxLength(64).IsRequired();
            b.Property(x => x.Description).HasMaxLength(300).IsRequired();
            b.Property(x => x.CurrencyCode).HasMaxLength(10).IsRequired();
            b.Property(x => x.Amount).HasPrecision(20, 6);
            b.Property(x => x.RemainingAmount).HasPrecision(20, 6);
            b.Property(x => x.CreatedBy).HasMaxLength(160).IsRequired();
            b.HasIndex(x => x.EntryNo).IsUnique();
            b.HasIndex(x => x.TransactionNo);
            b.HasIndex(x => new { x.CustomerId, x.Open });
            b.HasOne<Customer>().WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<CustApplicationEntry>(b =>
        {
            b.ToTable("sales_cust_application_entry");
            b.HasKey(x => x.Id);
            b.Property(x => x.AppliedAmount).HasPrecision(20, 6);
            b.Property(x => x.UnappliedBy).HasMaxLength(160);
            b.Property(x => x.CreatedBy).HasMaxLength(160).IsRequired();
            b.HasIndex(x => x.InvoiceEntryId);
            b.HasIndex(x => x.PaymentEntryId);
            b.HasOne<CustLedgerEntry>().WithMany().HasForeignKey(x => x.InvoiceEntryId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<CustLedgerEntry>().WithMany().HasForeignKey(x => x.PaymentEntryId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<SalesModuleSetup>(b =>
        {
            b.ToTable("sales_module_setup");
            b.HasKey(x => x.Id);
            b.Property(x => x.CreditWarnings).HasMaxLength(32).IsRequired();
            b.Property(x => x.CreditLimitAction).HasMaxLength(24).IsRequired();
            b.Property(x => x.DefaultPostingDatePolicy).HasMaxLength(24).IsRequired();
            b.Property(x => x.DiscountPosting).HasMaxLength(32).IsRequired();
            b.Property(x => x.InvoiceRoundingRulesJson).HasMaxLength(4000);
            b.Property(x => x.InvoiceRoundingVatProdGroup).HasMaxLength(32);
            b.Property(x => x.Version).IsConcurrencyToken();
        });
    }
}
