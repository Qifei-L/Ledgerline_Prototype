using Ledgerline.Modules.Foundation;
using Ledgerline.Core.Persistence;
using Ledgerline.Modules.Gl;
using Microsoft.EntityFrameworkCore;

namespace Ledgerline.Modules.Tax;

internal static class TaxDbExtensions
{
    extension(BookDbContext db)
    {
        internal DbSet<TaxSetup> TaxSetups => db.Set<TaxSetup>();
        internal DbSet<VatBusGroup> VatBusGroups => db.Set<VatBusGroup>();
        internal DbSet<VatProdGroup> VatProdGroups => db.Set<VatProdGroup>();
        internal DbSet<TaxType> TaxTypes => db.Set<TaxType>();
        internal DbSet<TaxTypeAllocation> TaxTypeAllocations => db.Set<TaxTypeAllocation>();
        internal DbSet<VatPostingSetup> VatPostingSetups => db.Set<VatPostingSetup>();
        internal DbSet<VatPostingSetupTax> VatPostingSetupTaxes => db.Set<VatPostingSetupTax>();
        internal DbSet<VatEntry> VatEntries => db.Set<VatEntry>();
        internal DbSet<WhtEntry> WhtEntries => db.Set<WhtEntry>();
        internal DbSet<TaxSettlement> TaxSettlements => db.Set<TaxSettlement>();
    }
}

public sealed class TaxDbConfig : IBookModelConfigurer
{
    public void Configure(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<TaxSetup>(b =>
        {
            b.ToTable("tax_setup");
            b.HasKey(x => x.Id);
            b.Property(x => x.MaxVatDifference).HasPrecision(20, 6);
            b.Property(x => x.VatRoundingMode).HasMaxLength(20).IsRequired();
            b.Property(x => x.ReportingPeriod).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.DefaultVatDate).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.Version).IsConcurrencyToken();
        });

        modelBuilder.Entity<VatBusGroup>(b =>
        {
            b.ToTable("tax_vat_bus_group");
            b.HasKey(x => x.Code);
            b.Property(x => x.Code).HasMaxLength(32);
            b.Property(x => x.Description).HasMaxLength(200).IsRequired();
            b.Property(x => x.Version).IsConcurrencyToken();
        });

        modelBuilder.Entity<VatProdGroup>(b =>
        {
            b.ToTable("tax_vat_prod_group");
            b.HasKey(x => x.Code);
            b.Property(x => x.Code).HasMaxLength(32);
            b.Property(x => x.Description).HasMaxLength(200).IsRequired();
            b.Property(x => x.Version).IsConcurrencyToken();
        });

        modelBuilder.Entity<TaxType>(b =>
        {
            b.ToTable("tax_type");
            b.HasKey(x => x.Code);
            b.Property(x => x.Code).HasMaxLength(32);
            b.Property(x => x.Description).HasMaxLength(200).IsRequired();
            b.Property(x => x.Kind).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.CalcType).HasConversion<string>().HasMaxLength(20);
            b.Property(x => x.RatePct).HasPrecision(10, 6);
            b.Property(x => x.Version).IsConcurrencyToken();
        });

        modelBuilder.Entity<TaxTypeAllocation>(b =>
        {
            b.ToTable("tax_type_allocation");
            b.HasKey(x => new { x.TaxTypeCode, x.LineNo });
            b.Property(x => x.TaxTypeCode).HasMaxLength(32);
            b.Property(x => x.Direction).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.Pct).HasPrecision(10, 6);
            b.Property(x => x.AccountSource).HasConversion<string>().HasMaxLength(16);
            b.HasOne(x => x.TaxType)
                .WithMany(t => t.Allocations)
                .HasForeignKey(x => x.TaxTypeCode)
                .OnDelete(DeleteBehavior.Cascade);
            // Unidirectional FKs to GlAccount: prevents deleting referenced accounts without reverse guards.
            b.HasOne<GlAccount>()
                .WithMany()
                .HasForeignKey(x => x.AccountId)
                .OnDelete(DeleteBehavior.Restrict);
            b.HasOne<GlAccount>()
                .WithMany()
                .HasForeignKey(x => x.UnrealizedAccountId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<VatPostingSetup>(b =>
        {
            b.ToTable("tax_vat_posting_setup");
            b.HasKey(x => new { x.BusCode, x.ProdCode });
            b.Property(x => x.BusCode).HasMaxLength(32);
            b.Property(x => x.ProdCode).HasMaxLength(32);
            b.Property(x => x.Description).HasMaxLength(200).IsRequired();
            b.Property(x => x.VatIdentifier).HasMaxLength(32).IsRequired();
            b.Property(x => x.VatClauseCode).HasMaxLength(32);
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasOne<VatBusGroup>()
                .WithMany()
                .HasForeignKey(x => x.BusCode)
                .OnDelete(DeleteBehavior.Restrict);
            b.HasOne<VatProdGroup>()
                .WithMany()
                .HasForeignKey(x => x.ProdCode)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<VatPostingSetupTax>(b =>
        {
            b.ToTable("tax_vat_posting_setup_tax");
            b.HasKey(x => new { x.BusCode, x.ProdCode, x.Seq });
            b.Property(x => x.BusCode).HasMaxLength(32);
            b.Property(x => x.ProdCode).HasMaxLength(32);
            b.Property(x => x.TaxTypeCode).HasMaxLength(32);
            b.HasIndex(x => new { x.BusCode, x.ProdCode, x.TaxTypeCode }).IsUnique();
            b.HasOne(x => x.Setup)
                .WithMany(s => s.Taxes)
                .HasForeignKey(x => new { x.BusCode, x.ProdCode })
                .OnDelete(DeleteBehavior.Cascade);
            b.HasOne<TaxType>()
                .WithMany()
                .HasForeignKey(x => x.TaxTypeCode)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<VatEntry>(b =>
        {
            b.ToTable("tax_vat_entry");
            b.HasKey(x => x.Id);
            b.Property(x => x.DocumentNo).HasMaxLength(32).IsRequired();
            b.Property(x => x.Type).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.TaxTypeCode).HasMaxLength(32).IsRequired();
            b.Property(x => x.BusCode).HasMaxLength(32).IsRequired();
            b.Property(x => x.ProdCode).HasMaxLength(32).IsRequired();
            b.Property(x => x.BaseAmount).HasPrecision(20, 6);
            b.Property(x => x.VatAmount).HasPrecision(20, 6);
            b.Property(x => x.NonDeductibleAmount).HasPrecision(20, 6);
            b.Property(x => x.CreatedBy).HasMaxLength(160).IsRequired();
            b.HasIndex(x => x.EntryNo).IsUnique();
            b.HasIndex(x => x.TransactionNo);
            b.HasIndex(x => x.VatDate);
            b.HasIndex(x => x.SettlementId);
        });

        modelBuilder.Entity<WhtEntry>(b =>
        {
            b.ToTable("tax_wht_entry");
            b.HasKey(x => x.Id);
            b.Property(x => x.DocumentNo).HasMaxLength(32).IsRequired();
            b.Property(x => x.Type).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.TaxTypeCode).HasMaxLength(32).IsRequired();
            b.Property(x => x.BusCode).HasMaxLength(32).IsRequired();
            b.Property(x => x.ProdCode).HasMaxLength(32).IsRequired();
            b.Property(x => x.BaseAmount).HasPrecision(20, 6);
            b.Property(x => x.WhtAmount).HasPrecision(20, 6);
            b.Property(x => x.CreatedBy).HasMaxLength(160).IsRequired();
            b.HasIndex(x => x.EntryNo).IsUnique();
            b.HasIndex(x => x.TransactionNo);
            b.HasIndex(x => x.PostingDate);
            b.HasIndex(x => x.SettlementId);
        });

        modelBuilder.Entity<TaxSettlement>(b =>
        {
            b.ToTable("tax_settlement");
            b.HasKey(x => x.Id);
            b.Property(x => x.Kind).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.DocumentNo).HasMaxLength(32).IsRequired();
            b.Property(x => x.NetPayable).HasPrecision(20, 6);
            b.Property(x => x.CreatedBy).HasMaxLength(160).IsRequired();
            b.HasIndex(x => x.DocumentNo).IsUnique();
            b.HasOne<GlAccount>()
                .WithMany()
                .HasForeignKey(x => x.SettlementAccountId)
                .OnDelete(DeleteBehavior.Restrict);
        });


        modelBuilder.Entity<VatModuleSetup>(b =>
        {
            b.ToTable("tax_vat_module_setup");
            b.HasKey(x => x.Id);
            b.Property(x => x.MaxVatDifference).HasPrecision(20, 4);
            b.Property(x => x.VatRoundingMode).HasMaxLength(24).IsRequired();
            b.Property(x => x.ReportingPeriod).HasMaxLength(24).IsRequired();
            b.Property(x => x.UnrealizedVat).HasMaxLength(32).IsRequired();
            b.Property(x => x.DefaultVatDate).HasMaxLength(24).IsRequired();
            b.Property(x => x.Version).IsConcurrencyToken();
        });
    }
}
