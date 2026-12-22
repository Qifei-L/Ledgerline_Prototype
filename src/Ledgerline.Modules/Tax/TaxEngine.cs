using Ledgerline.Core.Primitives;

namespace Ledgerline.Modules.Tax;

public sealed record TaxLegResult(
    int LineNo,
    TaxAccountSource AccountSource,
    int? AccountId,
    int? UnrealizedAccountId,
    decimal Pct,
    decimal Amount);

public sealed record ComputedTaxLine(
    string TaxTypeCode,
    TaxKind Kind,
    TaxCalcType CalcType,
    decimal RatePct,
    bool Unrealized,
    bool InRegister,
    decimal BaseAmount,
    decimal TaxAmount,
    IReadOnlyList<TaxLegResult> Legs);

public sealed record TaxCalculationResult(
    decimal InputAmount,
    bool PricesIncludeTax,
    decimal NetAmount,
    decimal TotalTaxAmount,
    decimal GrossAmount,
    IReadOnlyList<ComputedTaxLine> Taxes);

/// <summary>
/// Pure three-level tax calculation engine combining Rust ledger/tax/src/calc.rs
/// and C# TaxEngine.cs: Normal, ReverseCharge, FullVat, GrossUp, stacked cascading bases,
/// and percentage allocation legs with deterministic rounding.
/// </summary>
public static class TaxEngine
{
    public static decimal CalcWht(decimal taxableBase, decimal ratePct, decimal precision = 0.01m)
    {
        if (taxableBase < 0m)
            throw new ValidationDomainException("Taxable base cannot be negative.");
        ValidateRate(ratePct);
        return Round(taxableBase * ratePct / 100m, precision);
    }

    /// <summary>
    /// Gross-up WHT formula matching Rust calc_wht_gross_up:
    /// gross = net * 100 / (100 - ratePct), tax = gross - net.
    /// </summary>
    public static (decimal Gross, decimal Tax) CalcWhtGrossUp(decimal netBase, decimal ratePct, decimal precision = 0.01m)
    {
        if (netBase < 0m)
            throw new ValidationDomainException("Net base cannot be negative.");
        if (ratePct < 0m || ratePct >= 100m)
            throw new ValidationDomainException($"Gross-up tax rate {ratePct}% must be >= 0 and < 100.");
        if (ratePct == 0m || netBase == 0m)
            return (Round(netBase, precision), 0m);

        var rawGross = netBase * 100m / (100m - ratePct);
        var gross = Round(rawGross, precision);
        var tax = Round(rawGross - netBase, precision);
        gross = Round(netBase, precision) + tax;
        return (gross, tax);
    }

    public static TaxCalculationResult Calculate(
        decimal lineAmount,
        bool pricesIncludeTax,
        TaxDirection direction,
        IReadOnlyList<(TaxType TaxType, bool AffectsSubsequentBase)> orderedTaxes,
        decimal precision = 0.01m)
    {
        if (orderedTaxes.Count == 0)
        {
            var amt = Round(lineAmount, precision);
            return new TaxCalculationResult(amt, pricesIncludeTax, amt, 0m, amt, []);
        }

        // Keep full 28-digit decimal precision through all intermediate math; apply Banker's rounding (HalfEven) only on output.
        decimal rawNet;
        if (pricesIncludeTax)
        {
            var multiplier = 1m;
            foreach (var (tax, affectsNext) in orderedTaxes)
            {
                if (tax.Kind != TaxKind.Vat || tax.CalcType != TaxCalcType.Normal || tax.RatePct == 0m)
                    continue;
                var rate = tax.RatePct / 100m;
                if (affectsNext)
                    multiplier *= 1m + rate;
                else
                    multiplier += rate;
            }
            rawNet = multiplier == 0m ? lineAmount : lineAmount / multiplier;
        }
        else
        {
            rawNet = lineAmount;
        }

        var runningRawBase = rawNet;
        var totalTax = 0m;
        var computed = new List<ComputedTaxLine>(orderedTaxes.Count);

        foreach (var (tax, affectsNext) in orderedTaxes)
        {
            ValidateRate(tax.RatePct);
            var rawBase = runningRawBase;
            decimal rawTax;

            switch (tax.CalcType)
            {
                case TaxCalcType.FullVat:
                    rawTax = rawBase;
                    break;
                case TaxCalcType.GrossUp:
                    if (tax.RatePct < 0m || tax.RatePct >= 100m)
                        throw new ValidationDomainException($"Gross-up tax rate {tax.RatePct}% must be >= 0 and < 100.");
                    rawTax = (tax.RatePct == 0m || rawBase == 0m) ? 0m : rawBase * 100m / (100m - tax.RatePct) - rawBase;
                    break;
                case TaxCalcType.ReverseCharge:
                case TaxCalcType.Normal:
                default:
                    rawTax = rawBase * tax.RatePct / 100m;
                    break;
            }

            var taxBase = Round(rawBase, precision);
            var taxAmount = Round(rawTax, precision);
            var legs = SplitAllocations(tax, direction, taxAmount, precision);
            computed.Add(new ComputedTaxLine(
                tax.Code,
                tax.Kind,
                tax.CalcType,
                tax.RatePct,
                tax.Unrealized,
                tax.InRegister,
                taxBase,
                taxAmount,
                legs));

            if (tax.Kind == TaxKind.Vat && tax.CalcType != TaxCalcType.ReverseCharge)
                totalTax += taxAmount;

            if (affectsNext && tax.CalcType != TaxCalcType.ReverseCharge)
                runningRawBase += rawTax;
        }

        var netAmount = pricesIncludeTax
            ? Round(lineAmount, precision) - totalTax
            : Round(rawNet, precision);
        var grossAmount = netAmount + totalTax;
        return new TaxCalculationResult(Round(lineAmount, precision), pricesIncludeTax, netAmount, totalTax, grossAmount, computed);
    }

    private static List<TaxLegResult> SplitAllocations(
        TaxType tax,
        TaxDirection direction,
        decimal taxAmount,
        decimal precision)
    {
        var allocs = tax.Allocations
            .Where(a => a.Direction == direction)
            .OrderBy(a => a.LineNo)
            .ToList();

        if (allocs.Count == 0)
            return [];

        var legs = new List<TaxLegResult>(allocs.Count);
        var positiveSum = 0m;
        var lastPosIdx = allocs.FindLastIndex(a => a.Pct > 0m);

        for (var i = 0; i < allocs.Count; i++)
        {
            var a = allocs[i];
            var legAmt = Round(taxAmount * a.Pct / 100m, precision);

            // Absorb rounding remainder on the last 100%-summing positive leg when allocations total 100%.
            if (i == lastPosIdx && allocs.Where(x => x.Pct > 0m).Sum(x => x.Pct) == 100m)
                legAmt = taxAmount - positiveSum;
            else if (a.Pct > 0m)
                positiveSum += legAmt;

            legs.Add(new TaxLegResult(a.LineNo, a.AccountSource, a.AccountId, a.UnrealizedAccountId, a.Pct, legAmt));
        }

        return legs;
    }

    public static void ValidateRate(decimal ratePct)
    {
        if (ratePct < 0m || ratePct > 100m)
            throw new ValidationDomainException($"Tax rate {ratePct}% must be between 0 and 100.");
    }

    private static decimal Round(decimal value, decimal precision)
    {
        if (precision <= 0m) precision = 0.01m;
        return new RoundingPrecision(precision).Round(value);
    }
}
