namespace Ledgerline.Modules.Assets;

public sealed record FaBookValues(
    decimal AcquisitionCost,
    decimal Appreciation,
    decimal AccumDepreciation,
    decimal WriteDown,
    decimal NetBookValue)
{
    public decimal GrossCost => AcquisitionCost + Appreciation;
    public decimal TotalAccumReduction => AccumDepreciation + WriteDown;
}

public sealed record DeprCalcResult(
    int FixedAssetId,
    string AssetNo,
    string Description,
    string BookCode,
    DepreciationMethod Method,
    decimal ProposedAmount,
    decimal CurrentNbv,
    decimal ProjectedNbv,
    DeprSkipReason SkipReason);

/// <summary>
/// Pure multi-method depreciation engine aligned with BC Codeunit 5616 and Rust depr_engine.rs:
/// StraightLine, DecliningBalance, DoubleDecliningBalance, SumOfYearsDigits, and Manual.
/// </summary>
public static class FaDepreciationEngine
{
    public static FaBookValues ComputeBookValues(IEnumerable<FaLedgerEntry> activeEntries)
    {
        decimal acq = 0m, appr = 0m, depr = 0m, wd = 0m;
        foreach (var e in activeEntries)
        {
            if (e.Reversed) continue;
            switch (e.PostingType)
            {
                case FaPostingType.AcquisitionCost:
                    acq += e.Amount;
                    break;
                case FaPostingType.Appreciation:
                    appr += e.Amount;
                    break;
                case FaPostingType.Depreciation:
                    depr += -e.Amount; // stored negative
                    break;
                case FaPostingType.WriteDown:
                    wd += -e.Amount;   // stored negative
                    break;
                case FaPostingType.Reclassification:
                    // Positive amounts adjust cost; negative reduction handled symmetrically via separate entries.
                    acq += e.Amount;
                    break;
            }
        }
        var nbv = acq + appr - depr - wd;
        return new FaBookValues(acq, appr, depr, wd, nbv);
    }

    public static DeprCalcResult CalculateForPeriod(
        FixedAsset asset,
        FaDepreciationBookSetup setup,
        FaBookValues values,
        DateOnly postingDate,
        decimal? manualAmount = null)
    {
        if (asset.Blocked)
            return Skip(asset, setup, values, DeprSkipReason.Blocked);
        if (setup.Disposed || asset.Status == FaStatus.Disposed)
            return Skip(asset, setup, values, DeprSkipReason.Disposed);
        if (values.GrossCost <= 0m)
            return Skip(asset, setup, values, DeprSkipReason.NoAcquisitionCost);

        var depreciableLeft = values.NetBookValue - setup.SalvageValue;
        if (depreciableLeft <= 0m)
            return Skip(asset, setup, values, DeprSkipReason.FullyDepreciated);

        if (setup.DeprStartingDate.HasValue && postingDate < setup.DeprStartingDate.Value)
            return Skip(asset, setup, values, DeprSkipReason.BeforeStartDate);

        if (setup.LastDepreciationDate.HasValue && postingDate <= setup.LastDepreciationDate.Value)
            return Skip(asset, setup, values, DeprSkipReason.AlreadyDepreciatedInPeriod);

        var months = ComputeElapsedMonths(setup.LastDepreciationDate, setup.DeprStartingDate, postingDate);
        if (months <= 0m)
            return Skip(asset, setup, values, DeprSkipReason.AlreadyDepreciatedInPeriod);

        decimal raw;
        if (manualAmount.HasValue)
        {
            raw = manualAmount.Value;
        }
        else
        {
            var lifeMonths = Math.Max(1, setup.UsefulLifeMonths);
            var lifeYears = lifeMonths / 12m;
            var depreciableBase = Math.Max(0m, values.GrossCost - setup.SalvageValue);

            switch (setup.Method)
            {
                case DepreciationMethod.StraightLine:
                    raw = depreciableBase / lifeMonths * months;
                    break;

                case DepreciationMethod.DecliningBalance:
                {
                    var annualRate = setup.DecliningBalancePct > 0m
                        ? setup.DecliningBalancePct / 100m
                        : (lifeYears > 0m ? 1m / lifeYears : 0m);
                    raw = values.NetBookValue * annualRate * (months / 12m);
                    break;
                }

                case DepreciationMethod.DoubleDecliningBalance:
                {
                    var annualRate = lifeYears > 0m ? 2m / lifeYears : 0m;
                    raw = values.NetBookValue * annualRate * (months / 12m);
                    break;
                }

                case DepreciationMethod.SumOfYearsDigits:
                {
                    var totalYears = Math.Max(1, (int)Math.Ceiling(lifeYears));
                    var sumOfYears = totalYears * (totalYears + 1) / 2m;
                    var start = setup.DeprStartingDate ?? postingDate;
                    var yearsElapsed = Math.Max(0, (postingDate.Year - start.Year) * 12 + (postingDate.Month - start.Month)) / 12;
                    var remainingYears = Math.Max(1, totalYears - yearsElapsed);
                    raw = depreciableBase * (remainingYears / sumOfYears) * (months / 12m);
                    break;
                }

                case DepreciationMethod.Manual:
                default:
                    raw = 0m;
                    break;
            }
        }

        var rounded = Math.Round(raw, 2, MidpointRounding.ToEven);
        var capped = Math.Min(rounded, depreciableLeft);
        if (capped <= 0m)
            return Skip(asset, setup, values, DeprSkipReason.ZeroAmount);

        return new DeprCalcResult(
            asset.Id,
            asset.AssetNo,
            asset.Description,
            setup.BookCode,
            setup.Method,
            capped,
            values.NetBookValue,
            values.NetBookValue - capped,
            DeprSkipReason.None);
    }

    private static decimal ComputeElapsedMonths(DateOnly? lastDeprDate, DateOnly? startDate, DateOnly postingDate)
    {
        if (!lastDeprDate.HasValue)
        {
            if (!startDate.HasValue) return 1m;
            var daySpan = postingDate.DayNumber - startDate.Value.DayNumber + 1;
            return daySpan <= 0 ? 0m : Math.Max(1m, daySpan / 30m);
        }

        // Standard 30/360 monthly step when posting month-end to month-end, else pro-rata days/30.
        var days = postingDate.DayNumber - lastDeprDate.Value.DayNumber;
        if (days <= 0) return 0m;
        if (days is >= 28 and <= 31) return 1m;
        return days / 30m;
    }

    private static DeprCalcResult Skip(FixedAsset asset, FaDepreciationBookSetup setup, FaBookValues values, DeprSkipReason reason) =>
        new(asset.Id, asset.AssetNo, asset.Description, setup.BookCode, setup.Method, 0m, values.NetBookValue, values.NetBookValue, reason);
}
