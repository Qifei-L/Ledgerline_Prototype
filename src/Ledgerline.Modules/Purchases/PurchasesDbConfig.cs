using Ledgerline.Modules.Foundation;
using Ledgerline.Core.Persistence;
using Ledgerline.Modules.Assets;
using Ledgerline.Modules.Gl;
using Ledgerline.Modules.Inventory;
using Microsoft.EntityFrameworkCore;

namespace Ledgerline.Modules.Purchases;

internal static class PurchasesDbExtensions
{
    extension(BookDbContext db)
    {
        internal DbSet<VendorPostingGroup> VendorPostingGroups => db.Set<VendorPostingGroup>();
        internal DbSet<Vendor> Vendors => db.Set<Vendor>();
        internal DbSet<PurchaseDocument> PurchaseDocuments => db.Set<PurchaseDocument>();
        internal DbSet<PurchaseDocumentLine> PurchaseDocumentLines => db.Set<PurchaseDocumentLine>();
        internal DbSet<PurchaseReceipt> PurchaseReceipts => db.Set<PurchaseReceipt>();
        internal DbSet<PurchaseReceiptLine> PurchaseReceiptLines => db.Set<PurchaseReceiptLine>();
        internal DbSet<VendLedgerEntry> VendLedgerEntries => db.Set<VendLedgerEntry>();
        internal DbSet<VendApplicationEntry> VendApplicationEntries => db.Set<VendApplicationEntry>();
    }
}

public sealed class PurchasesDbConfig : IBookModelConfigurer
{
    public void Configure(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<VendorPostingGroup>(b =>
        {
            b.ToTable("purch_vendor_posting_group");
            b.HasKey(x => x.Code);
            b.Property(x => x.Code).HasMaxLength(32);
            b.Property(x => x.Description).HasMaxLength(200).IsRequired();
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasOne<GlAccount>().WithMany().HasForeignKey(x => x.PayablesAccountId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<GlAccount>().WithMany().HasForeignKey(x => x.DefaultExpenseAccountId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Vendor>(b =>
        {
            b.ToTable("purch_vendor");
            b.HasKey(x => x.Id);
            b.Property(x => x.VendorNo).HasMaxLength(32).IsRequired();
            b.Property(x => x.Name).HasMaxLength(200).IsRequired();
            b.Property(x => x.PostingGroupCode).HasMaxLength(32).IsRequired();
            b.Property(x => x.VatBusGroupCode).HasMaxLength(32).IsRequired();
            b.Property(x => x.CurrencyCode).HasMaxLength(10).IsRequired();
            b.Property(x => x.TaxId).HasMaxLength(64).IsRequired();
            b.Property(x => x.Email).HasMaxLength(160).IsRequired();
            b.Property(x => x.Phone).HasMaxLength(64).IsRequired();
            b.Property(x => x.Address).HasMaxLength(300).IsRequired();
            b.Property(x => x.CreatedBy).HasMaxLength(160).IsRequired();
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasIndex(x => x.VendorNo).IsUnique();
            b.HasOne<VendorPostingGroup>().WithMany().HasForeignKey(x => x.PostingGroupCode).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<PurchaseDocument>(b =>
        {
            b.ToTable("purch_document");
            b.HasKey(x => x.Id);
            b.Property(x => x.DocumentNo).HasMaxLength(32).IsRequired();
            b.Property(x => x.DocumentType).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.VendorInvoiceNo).HasMaxLength(64).IsRequired();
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
            b.HasIndex(x => new { x.VendorId, x.PostingDate });
            b.HasIndex(x => x.SourceOrderId);
            b.HasOne<Vendor>().WithMany().HasForeignKey(x => x.VendorId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<PurchaseDocument>().WithMany().HasForeignKey(x => x.SourceOrderId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<PurchaseDocumentLine>(b =>
        {
            b.ToTable("purch_document_line");
            b.HasKey(x => x.Id);
            b.Property(x => x.LineType).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.LocationCode).HasMaxLength(32).IsRequired();
            b.Property(x => x.LotNo).HasMaxLength(64).IsRequired();
            b.Property(x => x.SerialNo).HasMaxLength(64).IsRequired();
            b.Property(x => x.FaBookCode).HasMaxLength(32).IsRequired();
            b.Property(x => x.Description).HasMaxLength(300).IsRequired();
            b.Property(x => x.Quantity).HasPrecision(20, 6);
            b.Property(x => x.QuantityReceived).HasPrecision(20, 6);
            b.Property(x => x.QuantityInvoiced).HasPrecision(20, 6);
            b.Property(x => x.UnitCost).HasPrecision(20, 6);
            b.Property(x => x.VatProdGroupCode).HasMaxLength(32).IsRequired();
            b.Property(x => x.LineNetAmount).HasPrecision(20, 6);
            b.Property(x => x.LineTaxAmount).HasPrecision(20, 6);
            b.Property(x => x.LineGrossAmount).HasPrecision(20, 6);
            b.Property(x => x.ItemChargeCode).HasMaxLength(32).IsRequired();
            b.Property(x => x.ChargeAllocationMethod).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.ChargeTargetEntryIdsJson).HasMaxLength(2000).IsRequired();
            b.Property(x => x.ChargeTargetDocLineNosJson).HasMaxLength(500).IsRequired();
            b.HasIndex(x => new { x.DocumentId, x.LineNo }).IsUnique();
            b.HasOne(x => x.Document).WithMany(d => d.Lines).HasForeignKey(x => x.DocumentId).OnDelete(DeleteBehavior.Cascade);
            b.HasOne<GlAccount>().WithMany().HasForeignKey(x => x.GlAccountId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<Item>().WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<FixedAsset>().WithMany().HasForeignKey(x => x.FixedAssetId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<PurchaseReceipt>(b =>
        {
            b.ToTable("purch_receipt");
            b.HasKey(x => x.Id);
            b.Property(x => x.ReceiptNo).HasMaxLength(32).IsRequired();
            b.Property(x => x.Description).HasMaxLength(300).IsRequired();
            b.Property(x => x.CreatedBy).HasMaxLength(160).IsRequired();
            b.HasIndex(x => x.ReceiptNo).IsUnique();
            b.HasIndex(x => x.OrderId);
            b.HasOne<PurchaseDocument>().WithMany().HasForeignKey(x => x.OrderId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<Vendor>().WithMany().HasForeignKey(x => x.VendorId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<PurchaseReceiptLine>(b =>
        {
            b.ToTable("purch_receipt_line");
            b.HasKey(x => x.Id);
            b.Property(x => x.LocationCode).HasMaxLength(32).IsRequired();
            b.Property(x => x.LotNo).HasMaxLength(64).IsRequired();
            b.Property(x => x.SerialNo).HasMaxLength(64).IsRequired();
            b.Property(x => x.Quantity).HasPrecision(20, 6);
            b.Property(x => x.QuantityInvoiced).HasPrecision(20, 6);
            b.Property(x => x.ExpectedUnitCost).HasPrecision(20, 6);
            b.HasIndex(x => x.OrderLineId);
            b.HasOne(x => x.Receipt).WithMany(r => r.Lines).HasForeignKey(x => x.ReceiptId).OnDelete(DeleteBehavior.Cascade);
            b.HasOne<PurchaseDocumentLine>().WithMany().HasForeignKey(x => x.OrderLineId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<Item>().WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<ItemLedgerEntry>().WithMany().HasForeignKey(x => x.ItemLedgerEntryId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<VendLedgerEntry>(b =>
        {
            b.ToTable("purch_vend_ledger_entry");
            b.HasKey(x => x.Id);
            b.Property(x => x.DocumentType).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.DocumentNo).HasMaxLength(32).IsRequired();
            b.Property(x => x.VendorInvoiceNo).HasMaxLength(64).IsRequired();
            b.Property(x => x.Description).HasMaxLength(300).IsRequired();
            b.Property(x => x.CurrencyCode).HasMaxLength(10).IsRequired();
            b.Property(x => x.Amount).HasPrecision(20, 6);
            b.Property(x => x.RemainingAmount).HasPrecision(20, 6);
            b.Property(x => x.CreatedBy).HasMaxLength(160).IsRequired();
            b.HasIndex(x => x.EntryNo).IsUnique();
            b.HasIndex(x => x.TransactionNo);
            b.HasIndex(x => new { x.VendorId, x.Open });
            b.HasOne<Vendor>().WithMany().HasForeignKey(x => x.VendorId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<VendApplicationEntry>(b =>
        {
            b.ToTable("purch_vend_application_entry");
            b.HasKey(x => x.Id);
            b.Property(x => x.AppliedAmount).HasPrecision(20, 6);
            b.Property(x => x.UnappliedBy).HasMaxLength(160);
            b.Property(x => x.CreatedBy).HasMaxLength(160).IsRequired();
            b.HasIndex(x => x.InvoiceEntryId);
            b.HasIndex(x => x.PaymentEntryId);
            b.HasOne<VendLedgerEntry>().WithMany().HasForeignKey(x => x.InvoiceEntryId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<VendLedgerEntry>().WithMany().HasForeignKey(x => x.PaymentEntryId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<PurchasesModuleSetup>(b =>
        {
            b.ToTable("purch_module_setup");
            b.HasKey(x => x.Id);
            b.Property(x => x.DefaultPostingDatePolicy).HasMaxLength(24).IsRequired();
            b.Property(x => x.DiscountPosting).HasMaxLength(32).IsRequired();
            b.Property(x => x.InvoiceRoundingRulesJson).HasMaxLength(4000);
            b.Property(x => x.InvoiceRoundingVatProdGroup).HasMaxLength(32);
            b.Property(x => x.Version).IsConcurrencyToken();
        });
    }
}
