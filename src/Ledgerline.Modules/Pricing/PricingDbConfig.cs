using Ledgerline.Core.Persistence;
using Ledgerline.Modules.Inventory;
using Microsoft.EntityFrameworkCore;

namespace Ledgerline.Modules.Pricing;

internal static class PricingDbExtensions
{
    extension(BookDbContext db)
    {
        internal DbSet<PriceListLine> PriceListLines => db.Set<PriceListLine>();
        internal DbSet<LineDiscountRule> LineDiscountRules => db.Set<LineDiscountRule>();
    }
}

public sealed class PricingDbConfig : IBookModelConfigurer
{
    public void Configure(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<PriceListLine>(b =>
        {
            b.ToTable("price_list_line");
            b.HasKey(x => x.Id);
            b.Property(x => x.Side).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.Scope).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.ScopeCode).HasMaxLength(32).IsRequired();
            b.Property(x => x.UnitOfMeasureCode).HasMaxLength(20).IsRequired();
            b.Property(x => x.CurrencyCode).HasMaxLength(10).IsRequired();
            b.Property(x => x.MinimumQuantity).HasPrecision(20, 6);
            b.Property(x => x.UnitPrice).HasPrecision(20, 6);
            b.Property(x => x.LineDiscountPct).HasPrecision(9, 4);
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasOne<Item>().WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
            b.HasIndex(x => new { x.Side, x.ItemId, x.Active });
        });

        modelBuilder.Entity<LineDiscountRule>(b =>
        {
            b.ToTable("line_discount_rule");
            b.HasKey(x => x.Id);
            b.Property(x => x.Side).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.Scope).HasConversion<string>().HasMaxLength(16);
            b.Property(x => x.ScopeCode).HasMaxLength(32).IsRequired();
            b.Property(x => x.MinimumQuantity).HasPrecision(20, 6);
            b.Property(x => x.DiscountPct).HasPrecision(9, 4);
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasOne<Item>().WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
            b.HasIndex(x => new { x.Side, x.ItemId, x.Active });
        });
    }
}
