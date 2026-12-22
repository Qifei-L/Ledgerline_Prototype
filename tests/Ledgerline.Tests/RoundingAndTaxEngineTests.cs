using Ledgerline.Core.Primitives;
using Ledgerline.Modules.Tax;
using Xunit;

namespace Ledgerline.Tests;

public sealed class RoundingAndTaxEngineTests
{
    [Theory]
    [InlineData(0.005, 0.00)]
    [InlineData(0.015, 0.02)]
    [InlineData(0.025, 0.02)]
    [InlineData(0.035, 0.04)]
    [InlineData(1.235, 1.24)]
    [InlineData(1.245, 1.24)]
    [InlineData(-0.005, 0.00)]
    [InlineData(-0.015, -0.02)]
    public void RoundingPrecision_DefaultsToBankersRounding_HalfEven(double rawDouble, double expectedDouble)
    {
        var raw = (decimal)rawDouble;
        var expected = (decimal)expectedDouble;
        var p = new RoundingPrecision(0.01m);

        Assert.Equal(expected, p.Round(raw));
    }

    [Fact]
    public void TaxEngine_CalcWht_UsesBankersRounding()
    {
        // 100.05 * 10% = 10.005 -> 10.00 (even); 100.15 * 10% = 10.015 -> 10.02 (even)
        Assert.Equal(10.00m, TaxEngine.CalcWht(100.05m, 10m));
        Assert.Equal(10.02m, TaxEngine.CalcWht(100.15m, 10m));
    }

    [Theory]
    [InlineData(100.00, 10)]
    [InlineData(100.00, 7)]
    [InlineData(100.00, 15)]
    [InlineData(19.99, 10)]
    [InlineData(333.33, 13)]
    public void TaxEngine_PricesIncludeTax_HasZeroPennyDrift(double grossDouble, double rateDouble)
    {
        var gross = (decimal)grossDouble;
        var rate = (decimal)rateDouble;
        var vat = new TaxType { Code = "VAT", Kind = TaxKind.Vat, CalcType = TaxCalcType.Normal, RatePct = rate };

        var res = TaxEngine.Calculate(gross, pricesIncludeTax: true, TaxDirection.Sales, [(vat, false)]);

        Assert.Equal(gross, res.GrossAmount);
        Assert.Equal(gross, res.NetAmount + res.TotalTaxAmount);
    }

    [Fact]
    public void TaxEngine_CascadingTaxes_KeepsFullIntermediatePrecision_RoundsOnlyOnOutput()
    {
        // Base = 100.00 / 3 = 33.3333333333... (unrounded intermediate)
        // Tax1 = 10% (AffectsSubsequentBase = true): rawTax1 = 3.333333... -> rounded 3.33
        // Running raw base = 36.666666...
        // Tax2 = 15%: rawTax2 = 5.500000... -> exact 5.50 (if Tax1 had been rounded first: (33.33 + 3.33) * 0.15 = 5.499 -> 5.50;
        // let's test an exact case where premature rounding drifts:
        // Base = 10.00m / 3m = 3.333333...; Tax1 = 10% -> raw 0.333333...; rawBase2 = 3.666666...; Tax2 = 10% -> raw 0.366666... -> 0.37
        // (Premature rounding: 3.33 + 0.33 = 3.66 -> 3.66 * 10% = 0.366 -> 0.37; try 100m/3m * 3 = 100m with 10% + 10% on 1/3)
        // Better exact drift proof: lineAmount = 10m / 3m * 3m = 10m? No, pass unrounded 33.334m:
        // rawNet = 33.334m, Tax1 (10%, cascading) = 3.3334m (rounds to 3.33), rawBase2 = 36.6674m
        // Tax2 (15%): unrounded 36.6674 * 0.15 = 5.50011 -> 5.50; whereas premature rounded (33.33 + 3.33) * 0.15 = 5.499 -> 5.50.
        // Concrete drift proof: rawNet = 10.044m, Tax1 = 10% (cascading) -> raw 1.0044 (rounds to 1.00),
        // rawBase2 = 11.0484, Tax2 = 50% -> raw 5.5242 -> 5.52.
        // With premature rounding: net=10.04, tax1=1.00, base2=11.04, tax2=5.52.
        // Exact drift proof: rawNet = 10.044m, Tax1 = 50% (cascading) -> raw 5.022 (rounds to 5.02),
        // rawBase2 = 15.066, Tax2 = 50% -> raw 7.533 -> 7.53.
        // With premature rounding: net=10.04, tax1=5.02, base2=15.06, tax2=7.53.
        // Exact drift proof where intermediate rounding changes output by 0.01:
        // rawNet = 10.004m, Tax1 = 100% (cascading) -> raw 10.004, rawBase2 = 20.008, Tax2 = 100% -> raw 20.008 -> 20.01!
        // (Premature rounding would round net to 10.00, tax1 to 10.00, base2 to 20.00, tax2 to 20.00 — off by 0.01!)
        var t1 = new TaxType { Code = "T1", Kind = TaxKind.Vat, CalcType = TaxCalcType.Normal, RatePct = 100m };
        var t2 = new TaxType { Code = "T2", Kind = TaxKind.Vat, CalcType = TaxCalcType.Normal, RatePct = 100m };

        var res = TaxEngine.Calculate(10.004m, pricesIncludeTax: false, TaxDirection.Sales, [(t1, true), (t2, false)]);

        Assert.Equal(10.00m, res.NetAmount);
        Assert.Equal(10.00m, res.Taxes[0].TaxAmount);
        Assert.Equal(20.01m, res.Taxes[1].TaxAmount);
        Assert.Equal(30.01m, res.TotalTaxAmount);
    }

    [Fact]
    public void TaxEngine_ReverseCharge_ExcludedFromGrossAndTotalTax_PreservedInRegisterLine()
    {
        var rc = new TaxType { Code = "VAT-RC", Kind = TaxKind.Vat, CalcType = TaxCalcType.ReverseCharge, RatePct = 10m, InRegister = true };
        var res = TaxEngine.Calculate(1000m, pricesIncludeTax: false, TaxDirection.Purchase, [(rc, false)]);

        Assert.Equal(1000m, res.NetAmount);
        Assert.Equal(0m, res.TotalTaxAmount);
        Assert.Equal(1000m, res.GrossAmount);
        Assert.Single(res.Taxes);
        Assert.Equal(100m, res.Taxes[0].TaxAmount);
    }

    [Fact]
    public void TaxEngine_GrossUpWht_ReconcilesGrossNetTax()
    {
        var (gross, tax) = TaxEngine.CalcWhtGrossUp(1000m, 15m);
        // 1000 * 100 / 85 = 1176.470588... -> tax = 176.47, gross = 1176.47
        Assert.Equal(176.47m, tax);
        Assert.Equal(1176.47m, gross);
        Assert.Equal(gross, 1000m + tax);
    }

    [Fact]
    public void TaxEngine_AllocationLegs_AbsorbRoundingRemainderOnLastPositiveLeg()
    {
        var vat = new TaxType
        {
            Code = "VAT-SPLIT",
            Kind = TaxKind.Vat,
            CalcType = TaxCalcType.Normal,
            RatePct = 10m,
            Allocations =
            [
                new TaxTypeAllocation { LineNo = 10, Direction = TaxDirection.Sales, AccountSource = TaxAccountSource.Fixed, AccountId = 1, Pct = 33.33m },
                new TaxTypeAllocation { LineNo = 20, Direction = TaxDirection.Sales, AccountSource = TaxAccountSource.Fixed, AccountId = 2, Pct = 33.33m },
                new TaxTypeAllocation { LineNo = 30, Direction = TaxDirection.Sales, AccountSource = TaxAccountSource.Fixed, AccountId = 3, Pct = 33.34m },
            ]
        };

        var res = TaxEngine.Calculate(100m, pricesIncludeTax: false, TaxDirection.Sales, [(vat, false)]);
        Assert.Equal(10.00m, res.TotalTaxAmount);
        Assert.Equal(10.00m, res.Taxes[0].Legs.Sum(l => l.Amount));
    }
}
