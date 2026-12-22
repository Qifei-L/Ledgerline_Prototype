using Ledgerline.Core.Persistence;
using Ledgerline.Modules.Bank;
using Ledgerline.Modules.Gl;
using Ledgerline.Modules.Purchases;
using Ledgerline.Modules.Sales;
using Microsoft.EntityFrameworkCore;

namespace Ledgerline.Modules.PaymentRecon;

internal static class PaymentReconDbExtensions
{
    extension(BookDbContext db)
    {
        internal DbSet<PaymentMatchRule> PaymentMatchRules => db.Set<PaymentMatchRule>();
        internal DbSet<PaymentMatchProposal> PaymentMatchProposals => db.Set<PaymentMatchProposal>();
    }
}

public sealed class PaymentReconDbConfig : IBookModelConfigurer
{
    public void Configure(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<PaymentMatchRule>(b =>
        {
            b.ToTable("precon_match_rule");
            b.HasKey(x => x.Id);
            b.Property(x => x.Name).HasMaxLength(160).IsRequired();
            b.Property(x => x.Direction).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.KeywordContains).HasMaxLength(160).IsRequired();
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasOne<GlAccount>().WithMany().HasForeignKey(x => x.TargetGlAccountId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<PaymentMatchProposal>(b =>
        {
            b.ToTable("precon_match_proposal");
            b.HasKey(x => x.Id);
            b.Property(x => x.TargetKind).HasConversion<string>().HasMaxLength(24);
            b.Property(x => x.Confidence).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.ProposedAmount).HasPrecision(20, 6);
            b.Property(x => x.Reason).HasMaxLength(300).IsRequired();
            b.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.CreatedBy).HasMaxLength(160).IsRequired();
            b.HasIndex(x => new { x.ReconciliationId, x.Status });
            b.HasOne<BankReconciliation>().WithMany().HasForeignKey(x => x.ReconciliationId).OnDelete(DeleteBehavior.Cascade);
            b.HasOne<BankReconciliationLine>().WithMany().HasForeignKey(x => x.ReconciliationLineId).OnDelete(DeleteBehavior.Cascade);
            b.HasOne<CustLedgerEntry>().WithMany().HasForeignKey(x => x.CustLedgerEntryId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<VendLedgerEntry>().WithMany().HasForeignKey(x => x.VendLedgerEntryId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<GlAccount>().WithMany().HasForeignKey(x => x.DirectGlAccountId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<PaymentMatchRule>().WithMany().HasForeignKey(x => x.RuleId).OnDelete(DeleteBehavior.SetNull);
        });
    }
}
