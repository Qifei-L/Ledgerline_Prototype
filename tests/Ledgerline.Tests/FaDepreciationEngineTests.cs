using Ledgerline.Modules.Assets;
using Xunit;

namespace Ledgerline.Tests;

public sealed class FaDepreciationEngineTests
{
    private static FixedAsset MakeAsset(bool blocked = false, FaStatus status = FaStatus.Active) =>
        new() { Id = 1, AssetNo = "FA-001", Description = "CNC Machine", Blocked = blocked, Status = status };

    [Fact]
    public void StraightLine_Proration_NoPrematureIntermediateRounding()
    {
        // GrossCost = 3600, Salvage = 0, Life = 12 months => 300/month.
        // 10 days elapsed after last depreciation: exact 10/30 = 1/3 month => 300 * (10/30) = 100.00 exact!
        // (Prematurely rounding 10/30 to 0.3333 would yield 99.99 — a 1-cent drift!)
        var asset = MakeAsset();
        var setup = new FaDepreciationBookSetup
        {
            BookCode = "COMPANY",
            Method = DepreciationMethod.StraightLine,
            UsefulLifeMonths = 12,
            SalvageValue = 0m,
            DeprStartingDate = new DateOnly(2026, 1, 1),
            LastDepreciationDate = new DateOnly(2026, 1, 31)
        };
        var values = new FaBookValues(3600m, 0m, 300m, 0m, 3300m);

        var res = FaDepreciationEngine.CalculateForPeriod(asset, setup, values, new DateOnly(2026, 2, 10));

        Assert.Equal(DeprSkipReason.None, res.SkipReason);
        Assert.Equal(100.00m, res.ProposedAmount);
        Assert.Equal(3200.00m, res.ProjectedNbv);
    }

    [Fact]
    public void StraightLine_UsesBankersRounding_OnHalfCentMidpoint()
    {
        var asset = MakeAsset();
        var setup = new FaDepreciationBookSetup
        {
            BookCode = "COMPANY",
            Method = DepreciationMethod.StraightLine,
            UsefulLifeMonths = 12,
            SalvageValue = 0m,
            DeprStartingDate = new DateOnly(2026, 1, 1),
            LastDepreciationDate = new DateOnly(2026, 1, 31)
        };

        // 120.06 / 12 = 10.005 -> Banker's rounding (ToEven) = 10.00
        var r1 = FaDepreciationEngine.CalculateForPeriod(asset, setup, new FaBookValues(120.06m, 0m, 0m, 0m, 120.06m), new DateOnly(2026, 2, 28));
        Assert.Equal(10.00m, r1.ProposedAmount);

        // 120.18 / 12 = 10.015 -> Banker's rounding (ToEven) = 10.02
        var r2 = FaDepreciationEngine.CalculateForPeriod(asset, setup, new FaBookValues(120.18m, 0m, 0m, 0m, 120.18m), new DateOnly(2026, 2, 28));
        Assert.Equal(10.02m, r2.ProposedAmount);
    }

    [Fact]
    public void DoubleDecliningBalance_And_SalvageCap_WorkCorrectly()
    {
        var asset = MakeAsset();
        var setup = new FaDepreciationBookSetup
        {
            BookCode = "COMPANY",
            Method = DepreciationMethod.DoubleDecliningBalance,
            UsefulLifeMonths = 48, // 4 years => 2/4 = 50% annual
            SalvageValue = 500m,
            DeprStartingDate = new DateOnly(2026, 1, 1),
            LastDepreciationDate = new DateOnly(2026, 1, 31)
        };

        // NBV = 12000 * 50% / 12 = 500.00
        var r1 = FaDepreciationEngine.CalculateForPeriod(asset, setup, new FaBookValues(12000m, 0m, 0m, 0m, 12000m), new DateOnly(2026, 2, 28));
        Assert.Equal(500.00m, r1.ProposedAmount);

        // Near salvage floor: NBV = 520, salvage = 500 => capped at 20.00
        var r2 = FaDepreciationEngine.CalculateForPeriod(asset, setup, new FaBookValues(12000m, 0m, 11480m, 0m, 520m), new DateOnly(2026, 2, 28));
        Assert.Equal(20.00m, r2.ProposedAmount);
        Assert.Equal(500.00m, r2.ProjectedNbv);
    }

    [Fact]
    public void SumOfYearsDigits_DecreasesWeightEachYear()
    {
        var asset = MakeAsset();
        var setup = new FaDepreciationBookSetup
        {
            BookCode = "COMPANY",
            Method = DepreciationMethod.SumOfYearsDigits,
            UsefulLifeMonths = 36, // 3 years => sum = 6; Year 1 = 3/6 = 50%, Year 2 = 2/6 = 33.333%
            SalvageValue = 0m,
            DeprStartingDate = new DateOnly(2026, 1, 1),
            LastDepreciationDate = new DateOnly(2026, 1, 31)
        };
        var values = new FaBookValues(12000m, 0m, 0m, 0m, 12000m);

        var y1 = FaDepreciationEngine.CalculateForPeriod(asset, setup, values, new DateOnly(2026, 2, 28));
        Assert.Equal(500.00m, y1.ProposedAmount); // 12000 * (3/6) / 12

        setup.LastDepreciationDate = new DateOnly(2027, 1, 31);
        var y2 = FaDepreciationEngine.CalculateForPeriod(asset, setup, values, new DateOnly(2027, 2, 28));
        Assert.Equal(333.33m, y2.ProposedAmount); // 12000 * (2/6) / 12 = 333.3333... -> 333.33
    }

    [Fact]
    public void ComputeBookValues_AggregatesAllTypesAndIgnoresReversed()
    {
        var entries = new[]
        {
            new FaLedgerEntry { PostingType = FaPostingType.AcquisitionCost, Amount = 10000m },
            new FaLedgerEntry { PostingType = FaPostingType.Appreciation, Amount = 1000m },
            new FaLedgerEntry { PostingType = FaPostingType.Depreciation, Amount = -1500m },
            new FaLedgerEntry { PostingType = FaPostingType.WriteDown, Amount = -500m },
            new FaLedgerEntry { PostingType = FaPostingType.Depreciation, Amount = -999m, Reversed = true }
        };

        var v = FaDepreciationEngine.ComputeBookValues(entries);

        Assert.Equal(10000m, v.AcquisitionCost);
        Assert.Equal(1000m, v.Appreciation);
        Assert.Equal(1500m, v.AccumDepreciation);
        Assert.Equal(500m, v.WriteDown);
        Assert.Equal(11000m, v.GrossCost);
        Assert.Equal(2000m, v.TotalAccumReduction);
        Assert.Equal(9000m, v.NetBookValue);
    }

    [Fact]
    public void SkipReasons_AreReturnedAccurately()
    {
        var setup = new FaDepreciationBookSetup { BookCode = "COMPANY", Method = DepreciationMethod.StraightLine, UsefulLifeMonths = 12, SalvageValue = 100m, DeprStartingDate = new DateOnly(2026, 3, 1) };
        var values = new FaBookValues(1000m, 0m, 0m, 0m, 1000m);

        Assert.Equal(DeprSkipReason.Blocked, FaDepreciationEngine.CalculateForPeriod(MakeAsset(blocked: true), setup, values, new DateOnly(2026, 3, 31)).SkipReason);
        Assert.Equal(DeprSkipReason.Disposed, FaDepreciationEngine.CalculateForPeriod(MakeAsset(status: FaStatus.Disposed), setup, values, new DateOnly(2026, 3, 31)).SkipReason);
        Assert.Equal(DeprSkipReason.NoAcquisitionCost, FaDepreciationEngine.CalculateForPeriod(MakeAsset(), setup, new FaBookValues(0m, 0m, 0m, 0m, 0m), new DateOnly(2026, 3, 31)).SkipReason);
        Assert.Equal(DeprSkipReason.FullyDepreciated, FaDepreciationEngine.CalculateForPeriod(MakeAsset(), setup, new FaBookValues(1000m, 0m, 900m, 0m, 100m), new DateOnly(2026, 3, 31)).SkipReason);
        Assert.Equal(DeprSkipReason.BeforeStartDate, FaDepreciationEngine.CalculateForPeriod(MakeAsset(), setup, values, new DateOnly(2026, 2, 28)).SkipReason);
    }
}
