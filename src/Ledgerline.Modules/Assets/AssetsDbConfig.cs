using Ledgerline.Modules.Foundation;
using Ledgerline.Core.Persistence;
using Ledgerline.Modules.Gl;
using Microsoft.EntityFrameworkCore;

namespace Ledgerline.Modules.Assets;

internal static class AssetsDbExtensions
{
    extension(BookDbContext db)
    {
        internal DbSet<FaClass> FaClasses => db.Set<FaClass>();
        internal DbSet<FaPostingGroup> FaPostingGroups => db.Set<FaPostingGroup>();
        internal DbSet<FaSubclass> FaSubclasses => db.Set<FaSubclass>();
        internal DbSet<DepreciationBook> DepreciationBooks => db.Set<DepreciationBook>();
        internal DbSet<FixedAsset> FixedAssets => db.Set<FixedAsset>();
        internal DbSet<FaDepreciationBookSetup> FaDepreciationBookSetups => db.Set<FaDepreciationBookSetup>();
        internal DbSet<FaLedgerEntry> FaLedgerEntries => db.Set<FaLedgerEntry>();
        internal DbSet<FaInsurancePolicy> FaInsurancePolicies => db.Set<FaInsurancePolicy>();
    }
}

public sealed class AssetsDbConfig : IBookModelConfigurer
{
    public void Configure(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<FaClass>(b =>
        {
            b.ToTable("fa_class");
            b.HasKey(x => x.Code);
            b.Property(x => x.Code).HasMaxLength(32);
            b.Property(x => x.Description).HasMaxLength(200).IsRequired();
            b.Property(x => x.Version).IsConcurrencyToken();
        });

        modelBuilder.Entity<FaPostingGroup>(b =>
        {
            b.ToTable("fa_posting_group");
            b.HasKey(x => x.Code);
            b.Property(x => x.Code).HasMaxLength(32);
            b.Property(x => x.Description).HasMaxLength(200).IsRequired();
            b.Property(x => x.Version).IsConcurrencyToken();
            // Unidirectional FKs to GlAccount: prevents deleting referenced asset control accounts.
            b.HasOne<GlAccount>().WithMany().HasForeignKey(x => x.AcquisitionAccountId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<GlAccount>().WithMany().HasForeignKey(x => x.AccumDeprAccountId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<GlAccount>().WithMany().HasForeignKey(x => x.DeprExpenseAccountId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<GlAccount>().WithMany().HasForeignKey(x => x.DisposalGainLossAccountId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<GlAccount>().WithMany().HasForeignKey(x => x.WriteDownExpenseAccountId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<GlAccount>().WithMany().HasForeignKey(x => x.AppreciationAccountId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<GlAccount>().WithMany().HasForeignKey(x => x.MaintenanceExpenseAccountId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<FaSubclass>(b =>
        {
            b.ToTable("fa_subclass");
            b.HasKey(x => x.Code);
            b.Property(x => x.Code).HasMaxLength(32);
            b.Property(x => x.Description).HasMaxLength(200).IsRequired();
            b.Property(x => x.FaClassCode).HasMaxLength(32).IsRequired();
            b.Property(x => x.PostingGroupCode).HasMaxLength(32).IsRequired();
            b.Property(x => x.DefaultMethod).HasConversion<string>().HasMaxLength(24);
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasOne<FaClass>().WithMany().HasForeignKey(x => x.FaClassCode).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<FaPostingGroup>().WithMany().HasForeignKey(x => x.PostingGroupCode).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<DepreciationBook>(b =>
        {
            b.ToTable("fa_depreciation_book");
            b.HasKey(x => x.Code);
            b.Property(x => x.Code).HasMaxLength(32);
            b.Property(x => x.Description).HasMaxLength(200).IsRequired();
            b.Property(x => x.Version).IsConcurrencyToken();
        });

        modelBuilder.Entity<FixedAsset>(b =>
        {
            b.ToTable("fa_fixed_asset");
            b.HasKey(x => x.Id);
            b.Property(x => x.AssetNo).HasMaxLength(32).IsRequired();
            b.Property(x => x.Description).HasMaxLength(200).IsRequired();
            b.Property(x => x.FaClassCode).HasMaxLength(32).IsRequired();
            b.Property(x => x.FaSubclassCode).HasMaxLength(32).IsRequired();
            b.Property(x => x.SerialNo).HasMaxLength(100).IsRequired();
            b.Property(x => x.LocationNote).HasMaxLength(200).IsRequired();
            b.Property(x => x.ResponsiblePerson).HasMaxLength(120).IsRequired();
            b.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            b.Property(x => x.CreatedBy).HasMaxLength(160).IsRequired();
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasIndex(x => x.AssetNo).IsUnique();
            b.HasOne<FaClass>().WithMany().HasForeignKey(x => x.FaClassCode).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<FaSubclass>().WithMany().HasForeignKey(x => x.FaSubclassCode).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<FaDepreciationBookSetup>(b =>
        {
            b.ToTable("fa_asset_depr_book");
            b.HasKey(x => x.Id);
            b.Property(x => x.BookCode).HasMaxLength(32).IsRequired();
            b.Property(x => x.PostingGroupCode).HasMaxLength(32).IsRequired();
            b.Property(x => x.Method).HasConversion<string>().HasMaxLength(24);
            b.Property(x => x.SalvageValue).HasPrecision(20, 6);
            b.Property(x => x.DecliningBalancePct).HasPrecision(10, 6);
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasIndex(x => new { x.FixedAssetId, x.BookCode }).IsUnique();
            b.HasOne(x => x.FixedAsset).WithMany(a => a.Books).HasForeignKey(x => x.FixedAssetId).OnDelete(DeleteBehavior.Cascade);
            b.HasOne<DepreciationBook>().WithMany().HasForeignKey(x => x.BookCode).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<FaPostingGroup>().WithMany().HasForeignKey(x => x.PostingGroupCode).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<FaLedgerEntry>(b =>
        {
            b.ToTable("fa_ledger_entry");
            b.HasKey(x => x.Id);
            b.Property(x => x.BookCode).HasMaxLength(32).IsRequired();
            b.Property(x => x.DocumentNo).HasMaxLength(32).IsRequired();
            b.Property(x => x.PostingType).HasConversion<string>().HasMaxLength(24);
            b.Property(x => x.Amount).HasPrecision(20, 6);
            b.Property(x => x.Description).HasMaxLength(300).IsRequired();
            b.Property(x => x.CreatedBy).HasMaxLength(160).IsRequired();
            b.HasIndex(x => x.EntryNo).IsUnique();
            b.HasIndex(x => new { x.FixedAssetId, x.BookCode, x.PostingDate });
            b.HasIndex(x => x.TransactionNo);
            b.HasOne<FixedAsset>().WithMany().HasForeignKey(x => x.FixedAssetId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<FaInsurancePolicy>(b =>
        {
            b.ToTable("fa_insurance_policy");
            b.HasKey(x => x.Id);
            b.Property(x => x.PolicyNo).HasMaxLength(64).IsRequired();
            b.Property(x => x.Insurer).HasMaxLength(200).IsRequired();
            b.Property(x => x.CoverageAmount).HasPrecision(20, 6);
            b.Property(x => x.AnnualPremium).HasPrecision(20, 6);
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasIndex(x => x.PolicyNo).IsUnique();
            b.HasOne<FixedAsset>().WithMany().HasForeignKey(x => x.FixedAssetId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<FaModuleSetup>(b =>
        {
            b.ToTable("fa_module_setup");
            b.HasKey(x => x.Id);
            b.Property(x => x.Version).IsConcurrencyToken();
        });

        modelBuilder.Entity<FaPostingTypeSetupRow>(b =>
        {
            b.ToTable("fa_posting_type_setup");
            b.HasKey(x => x.Id);
            b.Property(x => x.PostingType).HasMaxLength(32).IsRequired();
            b.Property(x => x.DepreciationType).HasMaxLength(24).IsRequired();
            b.HasIndex(x => x.PostingType).IsUnique();
            b.Property(x => x.Version).IsConcurrencyToken();
        });
    }
}
