using Ledgerline.Core.Persistence;
using Ledgerline.Modules.Gl;
using Microsoft.EntityFrameworkCore;

namespace Ledgerline.Modules.Journals;

internal static class JournalsDbExtensions
{
    extension(BookDbContext db)
    {
        internal DbSet<JournalVoucher> JournalVouchers => db.Set<JournalVoucher>();
        internal DbSet<JournalVoucherLine> JournalVoucherLines => db.Set<JournalVoucherLine>();
    }
}

public sealed class JournalsDbConfig : IBookModelConfigurer
{
    public void Configure(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<JournalVoucher>(b =>
        {
            b.ToTable("journal_voucher");
            b.HasKey(x => x.Id);
            b.Property(x => x.VoucherNo).HasMaxLength(32).IsRequired();
            b.Property(x => x.Description).HasMaxLength(300).IsRequired();
            b.Property(x => x.ExternalDocumentNo).HasMaxLength(64);
            b.Property(x => x.SourceCode).HasMaxLength(20).IsRequired();
            b.Property(x => x.ReasonCode).HasMaxLength(20);
            b.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.CreatedBy).HasMaxLength(160).IsRequired();
            b.Property(x => x.PostedBy).HasMaxLength(160);
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasIndex(x => x.VoucherNo).IsUnique();
        });

        modelBuilder.Entity<JournalVoucherLine>(b =>
        {
            b.ToTable("journal_voucher_line");
            b.HasKey(x => x.Id);
            b.Property(x => x.AccountType).HasConversion<string>().HasMaxLength(20).HasDefaultValue(JournalAccountType.GlAccount);
            b.Property(x => x.FaBookCode).HasMaxLength(32);
            b.Property(x => x.FaPostingType).HasConversion<string>().HasMaxLength(32);
            b.Property(x => x.Description).HasMaxLength(300).IsRequired();
            b.Property(x => x.Amount).HasPrecision(20, 6);
            b.Property(x => x.SourceCurrencyCode).HasMaxLength(10);
            b.Property(x => x.SourceAmount).HasPrecision(20, 6);
            b.Property(x => x.AcyAmount).HasPrecision(20, 6);
            b.HasIndex(x => new { x.VoucherId, x.LineNo }).IsUnique();
            b.HasOne(x => x.Voucher)
                .WithMany(v => v.Lines)
                .HasForeignKey(x => x.VoucherId)
                .OnDelete(DeleteBehavior.Cascade);
            // Unidirectional FK: prevents deleting any G/L account referenced by a voucher line
            // without requiring Gl to know about Journals or maintain delete-guard callbacks.
            b.HasOne<GlAccount>()
                .WithMany()
                .HasForeignKey(x => x.AccountId)
                .OnDelete(DeleteBehavior.Restrict);
        });
    }
}
