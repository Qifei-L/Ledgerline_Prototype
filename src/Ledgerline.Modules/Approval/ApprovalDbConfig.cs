using Ledgerline.Core.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Ledgerline.Modules.Approval;

internal static class ApprovalDbExtensions
{
    extension(BookDbContext db)
    {
        internal DbSet<ApprovalRule> ApprovalRules => db.Set<ApprovalRule>();
        internal DbSet<ApprovalDelegate> ApprovalDelegates => db.Set<ApprovalDelegate>();
        internal DbSet<ApprovalRequest> ApprovalRequests => db.Set<ApprovalRequest>();
        internal DbSet<ApprovalEntry> ApprovalEntries => db.Set<ApprovalEntry>();
    }
}

public sealed class ApprovalDbConfig : IBookModelConfigurer
{
    public void Configure(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<ApprovalRule>(b =>
        {
            b.ToTable("approval_rule");
            b.HasKey(x => x.Id);
            b.Property(x => x.Name).HasMaxLength(160).IsRequired();
            b.Property(x => x.DocType).HasConversion<string>().HasMaxLength(32);
            b.Property(x => x.MinAmount).HasPrecision(20, 6);
            b.Property(x => x.MaxAmount).HasPrecision(20, 6);
            b.Property(x => x.Currency).HasMaxLength(10);
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasIndex(x => new { x.DocType, x.Active, x.Sequence });
        });

        modelBuilder.Entity<ApprovalDelegate>(b =>
        {
            b.ToTable("approval_delegate");
            b.HasKey(x => x.Id);
            b.HasIndex(x => new { x.UserId, x.Active });
        });

        modelBuilder.Entity<ApprovalRequest>(b =>
        {
            b.ToTable("approval_request");
            b.HasKey(x => x.Id);
            b.Property(x => x.DocType).HasConversion<string>().HasMaxLength(32);
            b.Property(x => x.DocNo).HasMaxLength(40).IsRequired();
            b.Property(x => x.Amount).HasPrecision(20, 6);
            b.Property(x => x.Currency).HasMaxLength(10).IsRequired();
            b.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            b.Property(x => x.Comment).HasMaxLength(500);
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasIndex(x => new { x.DocType, x.DocNo });
            b.HasIndex(x => x.Status);
        });

        modelBuilder.Entity<ApprovalEntry>(b =>
        {
            b.ToTable("approval_entry");
            b.HasKey(x => x.Id);
            b.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            b.Property(x => x.Comment).HasMaxLength(500);
            b.HasOne(x => x.Request).WithMany(r => r.Entries).HasForeignKey(x => x.RequestId).OnDelete(DeleteBehavior.Cascade);
            b.HasIndex(x => new { x.RequestId, x.Step }).IsUnique();
            b.HasIndex(x => new { x.EffectiveApproverUserId, x.Status });
        });
    }
}
