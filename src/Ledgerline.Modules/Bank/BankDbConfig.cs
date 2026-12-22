using Ledgerline.Core.Persistence;
using Ledgerline.Modules.Gl;
using Microsoft.EntityFrameworkCore;

namespace Ledgerline.Modules.Bank;

internal static class BankDbExtensions
{
    extension(BookDbContext db)
    {
        internal DbSet<BankPostingGroup> BankPostingGroups => db.Set<BankPostingGroup>();
        internal DbSet<BankAccount> BankAccounts => db.Set<BankAccount>();
        internal DbSet<PaymentMethod> PaymentMethods => db.Set<PaymentMethod>();
        internal DbSet<BankLedgerEntry> BankLedgerEntries => db.Set<BankLedgerEntry>();
        internal DbSet<BankReconciliation> BankReconciliations => db.Set<BankReconciliation>();
        internal DbSet<BankReconciliationLine> BankReconciliationLines => db.Set<BankReconciliationLine>();
        internal DbSet<BankDocument> BankDocuments => db.Set<BankDocument>();
        internal DbSet<BankDocumentLine> BankDocumentLines => db.Set<BankDocumentLine>();
    }
}

public sealed class BankDbConfig : IBookModelConfigurer
{
    public void Configure(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<BankPostingGroup>(b =>
        {
            b.ToTable("bank_posting_group");
            b.HasKey(x => x.Code);
            b.Property(x => x.Code).HasMaxLength(32);
            b.Property(x => x.Description).HasMaxLength(200).IsRequired();
            b.Property(x => x.Version).IsConcurrencyToken();
            // Unidirectional FK to GlAccount: prevents deleting referenced bank control accounts.
            b.HasOne<GlAccount>()
                .WithMany()
                .HasForeignKey(x => x.GlAccountId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<BankAccount>(b =>
        {
            b.ToTable("bank_account");
            b.HasKey(x => x.Id);
            b.Property(x => x.Code).HasMaxLength(32).IsRequired();
            b.Property(x => x.Name).HasMaxLength(200).IsRequired();
            b.Property(x => x.PostingGroupCode).HasMaxLength(32).IsRequired();
            b.Property(x => x.CurrencyCode).HasMaxLength(10).IsRequired();
            b.Property(x => x.BankAccountNo).HasMaxLength(64).IsRequired();
            b.Property(x => x.Iban).HasMaxLength(64).IsRequired();
            b.Property(x => x.SwiftCode).HasMaxLength(32).IsRequired();
            b.Property(x => x.BranchName).HasMaxLength(120).IsRequired();
            b.Property(x => x.NoSeriesCode).HasMaxLength(20).IsRequired();
            b.Property(x => x.LastStatementNo).HasMaxLength(32);
            b.Property(x => x.LastStatementBalance).HasPrecision(20, 6);
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasIndex(x => x.Code).IsUnique();
            b.HasOne<BankPostingGroup>()
                .WithMany()
                .HasForeignKey(x => x.PostingGroupCode)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<PaymentMethod>(b =>
        {
            b.ToTable("bank_payment_method");
            b.HasKey(x => x.Code);
            b.Property(x => x.Code).HasMaxLength(32);
            b.Property(x => x.Description).HasMaxLength(200).IsRequired();
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasOne<GlAccount>()
                .WithMany()
                .HasForeignKey(x => x.BalAccountId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<BankLedgerEntry>(b =>
        {
            b.ToTable("bank_ledger_entry");
            b.HasKey(x => x.Id);
            b.Property(x => x.DocumentType).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.DocumentNo).HasMaxLength(32).IsRequired();
            b.Property(x => x.ExternalDocumentNo).HasMaxLength(64).IsRequired();
            b.Property(x => x.Description).HasMaxLength(300).IsRequired();
            b.Property(x => x.CurrencyCode).HasMaxLength(10).IsRequired();
            b.Property(x => x.Amount).HasPrecision(20, 6);
            b.Property(x => x.AmountLcy).HasPrecision(20, 6);
            b.Property(x => x.RemainingAmount).HasPrecision(20, 6);
            b.Property(x => x.StatementStatus).HasConversion<string>().HasMaxLength(24);
            b.Property(x => x.CreatedBy).HasMaxLength(160).IsRequired();
            b.HasIndex(x => x.EntryNo).IsUnique();
            b.HasIndex(x => x.TransactionNo);
            b.HasIndex(x => new { x.BankAccountId, x.PostingDate });
            b.HasOne<BankAccount>()
                .WithMany()
                .HasForeignKey(x => x.BankAccountId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<BankReconciliation>(b =>
        {
            b.ToTable("bank_reconciliation");
            b.HasKey(x => x.Id);
            b.Property(x => x.StatementNo).HasMaxLength(32).IsRequired();
            b.Property(x => x.BalanceLastStatement).HasPrecision(20, 6);
            b.Property(x => x.StatementEndingBalance).HasPrecision(20, 6);
            b.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.ImportFormat).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.SourceFileName).HasMaxLength(200);
            b.Property(x => x.CreatedBy).HasMaxLength(160).IsRequired();
            b.Property(x => x.PostedBy).HasMaxLength(160);
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasIndex(x => new { x.BankAccountId, x.StatementNo }).IsUnique();
            b.HasOne<BankAccount>()
                .WithMany()
                .HasForeignKey(x => x.BankAccountId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<BankReconciliationLine>(b =>
        {
            b.ToTable("bank_reconciliation_line");
            b.HasKey(x => x.Id);
            b.Property(x => x.Description).HasMaxLength(300).IsRequired();
            b.Property(x => x.Reference).HasMaxLength(120).IsRequired();
            b.Property(x => x.Counterparty).HasMaxLength(200).IsRequired();
            b.Property(x => x.ExternalId).HasMaxLength(120).IsRequired();
            b.Property(x => x.FingerprintSha256).HasMaxLength(64).IsRequired();
            b.Property(x => x.StatementAmount).HasPrecision(20, 6);
            b.Property(x => x.AppliedAmount).HasPrecision(20, 6);
            b.HasIndex(x => new { x.ReconciliationId, x.LineNo }).IsUnique();
            b.HasIndex(x => x.FingerprintSha256);
            b.HasOne(x => x.Reconciliation)
                .WithMany(r => r.Lines)
                .HasForeignKey(x => x.ReconciliationId)
                .OnDelete(DeleteBehavior.Cascade);
            b.HasOne<BankLedgerEntry>()
                .WithMany()
                .HasForeignKey(x => x.MatchedBankEntryId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<BankDocument>(b =>
        {
            b.ToTable("bank_document");
            b.HasKey(x => x.Id);
            b.Property(x => x.DocumentNo).HasMaxLength(32).IsRequired();
            b.Property(x => x.DocumentType).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.ExternalDocumentNo).HasMaxLength(64).IsRequired();
            b.Property(x => x.Description).HasMaxLength(300).IsRequired();
            b.Property(x => x.CurrencyCode).HasMaxLength(10).IsRequired();
            b.Property(x => x.TotalBankAmount).HasPrecision(20, 6);
            b.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.CreatedBy).HasMaxLength(160).IsRequired();
            b.Property(x => x.PostedBy).HasMaxLength(160);
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasIndex(x => x.DocumentNo).IsUnique();
            b.HasIndex(x => new { x.BankAccountId, x.PostingDate });
            b.HasOne<BankAccount>()
                .WithMany()
                .HasForeignKey(x => x.BankAccountId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<BankDocumentLine>(b =>
        {
            b.ToTable("bank_document_line");
            b.HasKey(x => x.Id);
            b.Property(x => x.Description).HasMaxLength(300).IsRequired();
            b.Property(x => x.Amount).HasPrecision(20, 6);
            b.HasIndex(x => new { x.DocumentId, x.LineNo }).IsUnique();
            b.HasOne(x => x.Document)
                .WithMany(d => d.Lines)
                .HasForeignKey(x => x.DocumentId)
                .OnDelete(DeleteBehavior.Cascade);
            // Unidirectional FK to GlAccount: prevents deleting referenced accounts.
            b.HasOne<GlAccount>()
                .WithMany()
                .HasForeignKey(x => x.GlAccountId)
                .OnDelete(DeleteBehavior.Restrict);
        });
    }
}
