using Ledgerline.Core.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Ledgerline.Modules.Iam;

internal static class IamDbExtensions
{
    extension(ManagementDbContext db)
    {
        internal DbSet<IamRole> Roles => db.Set<IamRole>();
        internal DbSet<IamUser> Users => db.Set<IamUser>();
        internal DbSet<IamBook> Books => db.Set<IamBook>();
        internal DbSet<IamBookMembership> Memberships => db.Set<IamBookMembership>();
        internal DbSet<IamRefreshToken> RefreshTokens => db.Set<IamRefreshToken>();
        internal DbSet<AuthAuditEntry> AuthAudits => db.Set<AuthAuditEntry>();
    }
}

public sealed class IamDbConfig : IManagementModelConfigurer
{
    public void Configure(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<IamRole>(b =>
        {
            b.ToTable("iam_role");
            b.HasKey(x => x.Id);
            b.Property(x => x.Code).HasMaxLength(32).IsRequired();
            b.Property(x => x.Name).HasMaxLength(100).IsRequired();
            b.Property(x => x.PermissionsCsv).HasMaxLength(1000).IsRequired();
            b.HasIndex(x => x.Code).IsUnique();
        });

        modelBuilder.Entity<IamUser>(b =>
        {
            b.ToTable("iam_user");
            b.HasKey(x => x.Id);
            b.Property(x => x.UserNo).HasMaxLength(20).IsRequired();
            b.Property(x => x.Email).HasMaxLength(160).IsRequired();
            b.Property(x => x.DisplayName).HasMaxLength(120).IsRequired();
            b.Property(x => x.PasswordHash).HasMaxLength(256).IsRequired();
            b.Property(x => x.PreferredLanguage).HasMaxLength(10).IsRequired();
            b.HasIndex(x => x.UserNo).IsUnique();
            b.HasIndex(x => x.Email).IsUnique();
        });

        modelBuilder.Entity<IamBook>(b =>
        {
            b.ToTable("iam_book");
            b.HasKey(x => x.Id);
            b.Property(x => x.Slug).HasMaxLength(40).IsRequired();
            b.Property(x => x.SchemaName).HasMaxLength(64).IsRequired();
            b.Property(x => x.Name).HasMaxLength(160).IsRequired();
            b.Property(x => x.BaseCurrency).HasMaxLength(10).IsRequired();
            b.Property(x => x.CountryCode).HasMaxLength(10).IsRequired();
            b.HasIndex(x => x.Slug).IsUnique();
            b.HasIndex(x => x.SchemaName).IsUnique();
        });

        modelBuilder.Entity<IamBookMembership>(b =>
        {
            b.ToTable("iam_book_membership");
            b.HasKey(x => x.Id);
            b.HasIndex(x => new { x.UserId, x.BookId }).IsUnique();
            b.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            b.HasOne(x => x.Book).WithMany().HasForeignKey(x => x.BookId).OnDelete(DeleteBehavior.Cascade);
            b.HasOne(x => x.Role).WithMany().HasForeignKey(x => x.RoleId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<IamRefreshToken>(b =>
        {
            b.ToTable("iam_refresh_token");
            b.HasKey(x => x.Id);
            b.Property(x => x.TokenHash).HasMaxLength(128).IsRequired();
            b.HasIndex(x => x.TokenHash).IsUnique();
        });

        modelBuilder.Entity<AuthAuditEntry>(b =>
        {
            b.ToTable("auth_audit");
            b.HasKey(x => x.Id);
            b.Property(x => x.ActorEmail).HasMaxLength(160).IsRequired();
            b.Property(x => x.Action).HasMaxLength(64).IsRequired();
            b.Property(x => x.Detail).HasMaxLength(500).IsRequired();
            b.HasIndex(x => x.CreatedAt);
        });
    }
}
