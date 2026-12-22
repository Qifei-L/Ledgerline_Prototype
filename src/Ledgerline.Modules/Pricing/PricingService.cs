using Ledgerline.Core.Persistence;
using Ledgerline.Core.Primitives;
using Ledgerline.Modules.Foundation;
using Ledgerline.Modules.Inventory;
using Microsoft.EntityFrameworkCore;

namespace Ledgerline.Modules.Pricing;

public sealed record SavePriceListLineRequest(
    PriceSide Side,
    PriceScope Scope,
    string ScopeCode,
    int ItemId,
    string UnitOfMeasureCode,
    string CurrencyCode,
    decimal MinimumQuantity,
    decimal UnitPrice,
    decimal LineDiscountPct = 0m,
    DateOnly? StartingDate = null,
    DateOnly? EndingDate = null,
    bool Active = true);

public sealed record SaveLineDiscountRuleRequest(
    PriceSide Side,
    PriceScope Scope,
    string ScopeCode,
    int? ItemId,
    decimal MinimumQuantity,
    decimal DiscountPct,
    DateOnly? StartingDate = null,
    DateOnly? EndingDate = null,
    bool Active = true);

public sealed record ResolvedPriceResult(
    int ItemId,
    decimal BaseUnitPrice,
    decimal DiscountPct,
    decimal EffectiveUnitPrice,
    int? MatchedPriceLineId,
    int? MatchedDiscountRuleId);

public sealed class PricingService(IBookContextFactory factory)
{
    public Task<List<PriceListLine>> ListPricesAsync(CallerContext caller, PriceSide? side = null, int? itemId = null, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
        {
            var q = db.PriceListLines.AsQueryable();
            if (side.HasValue) q = q.Where(x => x.Side == side.Value);
            if (itemId.HasValue) q = q.Where(x => x.ItemId == itemId.Value);
            return q.OrderBy(x => x.ItemId).ThenBy(x => x.MinimumQuantity).ToListAsync(ct);
        }, ct);

    public Task<PriceListLine> CreatePriceAsync(CallerContext caller, SavePriceListLineRequest req, CancellationToken ct = default)
    {
        if (req.UnitPrice < 0m || req.MinimumQuantity < 0m || req.LineDiscountPct is < 0m or > 100m)
            throw new ValidationDomainException("Invalid price, quantity, or discount percentage.");

        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var itemExists = await db.Set<Item>().AnyAsync(i => i.Id == req.ItemId, ct);
            if (!itemExists) throw new NotFoundDomainException($"Item #{req.ItemId} not found.");

            var line = new PriceListLine
            {
                Side = req.Side,
                Scope = req.Scope,
                ScopeCode = (req.ScopeCode ?? "").Trim().ToUpperInvariant(),
                ItemId = req.ItemId,
                UnitOfMeasureCode = (req.UnitOfMeasureCode ?? "").Trim().ToUpperInvariant(),
                CurrencyCode = (req.CurrencyCode ?? "").Trim().ToUpperInvariant(),
                MinimumQuantity = req.MinimumQuantity,
                UnitPrice = Math.Round(req.UnitPrice, 6, MidpointRounding.ToEven),
                LineDiscountPct = req.LineDiscountPct,
                StartingDate = req.StartingDate,
                EndingDate = req.EndingDate,
                Active = req.Active
            };
            db.PriceListLines.Add(line);
            await db.SaveChangesAsync(ct);
            return line;
        }, ct);
    }

    public Task DeletePriceAsync(CallerContext caller, int id, CancellationToken ct = default)
    {
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var row = await db.PriceListLines.FirstOrDefaultAsync(x => x.Id == id, ct)
                ?? throw new NotFoundDomainException($"Price list line #{id} not found.");
            db.PriceListLines.Remove(row);
            return true;
        }, ct);
    }

    public Task DeleteDiscountAsync(CallerContext caller, int id, CancellationToken ct = default)
    {
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var row = await db.LineDiscountRules.FirstOrDefaultAsync(x => x.Id == id, ct)
                ?? throw new NotFoundDomainException($"Line discount rule #{id} not found.");
            db.LineDiscountRules.Remove(row);
            return true;
        }, ct);
    }

    public Task<List<LineDiscountRule>> ListDiscountsAsync(CallerContext caller, PriceSide? side = null, int? itemId = null, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
        {
            var q = db.LineDiscountRules.AsQueryable();
            if (side.HasValue) q = q.Where(x => x.Side == side.Value);
            if (itemId.HasValue) q = q.Where(x => x.ItemId == itemId.Value);
            return q.OrderBy(x => x.ItemId).ThenBy(x => x.MinimumQuantity).ToListAsync(ct);
        }, ct);

    public Task<LineDiscountRule> CreateDiscountAsync(CallerContext caller, SaveLineDiscountRuleRequest req, CancellationToken ct = default)
    {
        if (req.MinimumQuantity < 0m || req.DiscountPct is < 0m or > 100m)
            throw new ValidationDomainException("Invalid discount quantity or percentage.");

        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var rule = new LineDiscountRule
            {
                Side = req.Side,
                Scope = req.Scope,
                ScopeCode = (req.ScopeCode ?? "").Trim().ToUpperInvariant(),
                ItemId = req.ItemId,
                MinimumQuantity = req.MinimumQuantity,
                DiscountPct = req.DiscountPct,
                StartingDate = req.StartingDate,
                EndingDate = req.EndingDate,
                Active = req.Active
            };
            db.LineDiscountRules.Add(rule);
            await db.SaveChangesAsync(ct);
            return rule;
        }, ct);
    }

    public Task<ResolvedPriceResult> ResolveBestPriceAsync(
        CallerContext caller,
        PriceSide side,
        int itemId,
        string? partyCode,
        string? priceGroup,
        string? uomCode,
        string? currencyCode,
        decimal quantity,
        DateOnly docDate,
        CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
            ResolveBestPriceInTxAsync(db, side, itemId, partyCode, priceGroup, uomCode, currencyCode, quantity, docDate, ct), ct);

    internal static async Task<ResolvedPriceResult> ResolveBestPriceInTxAsync(
        BookDbContext db,
        PriceSide side,
        int itemId,
        string? partyCode,
        string? priceGroup,
        string? uomCode,
        string? currencyCode,
        decimal quantity,
        DateOnly docDate,
        CancellationToken ct = default)
    {
        var item = await db.Set<Item>().AsNoTracking().FirstOrDefaultAsync(i => i.Id == itemId, ct)
            ?? throw new NotFoundDomainException($"Item #{itemId} not found.");

        var pCode = (partyCode ?? "").Trim().ToUpperInvariant();
        var pgCode = (priceGroup ?? "").Trim().ToUpperInvariant();
        var uCode = (uomCode ?? "").Trim().ToUpperInvariant();
        var cCode = (currencyCode ?? "").Trim().ToUpperInvariant();

        bool ScopeMatches(PriceScope scope, string scopeCode) => scope switch
        {
            PriceScope.All => true,
            PriceScope.Party => !string.IsNullOrEmpty(pCode) && scopeCode == pCode,
            PriceScope.PriceGroup => !string.IsNullOrEmpty(pgCode) && scopeCode == pgCode,
            _ => false
        };

        var prices = await db.PriceListLines.AsNoTracking()
            .Where(x => x.Active && x.Side == side && x.ItemId == itemId && x.MinimumQuantity <= quantity)
            .ToListAsync(ct);

        var matchingPrices = prices.Where(x =>
            ScopeMatches(x.Scope, x.ScopeCode)
            && (string.IsNullOrEmpty(x.UnitOfMeasureCode) || x.UnitOfMeasureCode == uCode)
            && (string.IsNullOrEmpty(x.CurrencyCode) || x.CurrencyCode == cCode)
            && (!x.StartingDate.HasValue || x.StartingDate.Value <= docDate)
            && (!x.EndingDate.HasValue || x.EndingDate.Value >= docDate))
            .OrderBy(x => x.UnitPrice)
            .ToList();

        var bestPriceLine = matchingPrices.FirstOrDefault();
        var basePrice = bestPriceLine?.UnitPrice ?? (side == PriceSide.Sales ? item.UnitPrice : item.StandardCost);

        var discounts = await db.LineDiscountRules.AsNoTracking()
            .Where(x => x.Active && x.Side == side && (x.ItemId == null || x.ItemId == itemId) && x.MinimumQuantity <= quantity)
            .ToListAsync(ct);

        var bestDiscountRule = discounts.Where(x =>
            ScopeMatches(x.Scope, x.ScopeCode)
            && (!x.StartingDate.HasValue || x.StartingDate.Value <= docDate)
            && (!x.EndingDate.HasValue || x.EndingDate.Value >= docDate))
            .OrderByDescending(x => x.DiscountPct)
            .FirstOrDefault();

        var discountPct = Math.Max(bestPriceLine?.LineDiscountPct ?? 0m, bestDiscountRule?.DiscountPct ?? 0m);
        // Full decimal precision intermediate, Banker's rounding at output
        var effectivePrice = Math.Round(basePrice * (1m - discountPct / 100m), 6, MidpointRounding.ToEven);

        return new ResolvedPriceResult(itemId, basePrice, discountPct, effectivePrice, bestPriceLine?.Id, bestDiscountRule?.Id);
    }
}
