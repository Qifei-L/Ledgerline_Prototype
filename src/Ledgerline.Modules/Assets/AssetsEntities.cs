using Ledgerline.Core.Primitives;
using System.Text.Json.Serialization;

namespace Ledgerline.Modules.Assets;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum FaStatus
{
    New,
    Active,
    FullyDepreciated,
    Disposed,
    Inactive
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum DepreciationMethod
{
    StraightLine,
    DecliningBalance,
    DoubleDecliningBalance,
    SumOfYearsDigits,
    Manual
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum FaPostingType
{
    AcquisitionCost,
    Depreciation,
    WriteDown,
    Appreciation,
    DisposalProceeds,
    GainLoss,
    Maintenance,
    Reclassification
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum DeprSkipReason
{
    None,
    Blocked,
    Disposed,
    NoAcquisitionCost,
    FullyDepreciated,
    BeforeStartDate,
    AlreadyDepreciatedInPeriod,
    ZeroAmount
}

public sealed class FaClass
{
    public string Code { get; set; } = "";
    public string Description { get; set; } = "";
    public int Version { get; set; }
}

public sealed class FaPostingGroup
{
    public string Code { get; set; } = "";
    public string Description { get; set; } = "";
    public int AcquisitionAccountId { get; set; }
    public int AccumDeprAccountId { get; set; }
    public int DeprExpenseAccountId { get; set; }
    public int? DisposalGainLossAccountId { get; set; }
    public int? WriteDownExpenseAccountId { get; set; }
    public int? AppreciationAccountId { get; set; }
    public int? MaintenanceExpenseAccountId { get; set; }
    public int? WriteDownAccountId { get; set; }
    public int? AppreciationBalAccountId { get; set; }
    public int? DisposalGainAccountId { get; set; }
    public int? DisposalLossAccountId { get; set; }
    public int? Custom1AccountId { get; set; }
    public int? Custom2AccountId { get; set; }
    public int? AcqCostAccOnDisposalId { get; set; }
    public int? AccumDeprAccOnDisposalId { get; set; }
    public int? AcquisitionCostBalAccountId { get; set; }
    public int? MaintenanceBalAccountId { get; set; }
    public int? SalesBalAccountId { get; set; }
    public int? Custom1ExpenseAccountId { get; set; }
    public int? Custom2ExpenseAccountId { get; set; }
    public int? WriteDownAccOnDisposalId { get; set; }
    public int? AppreciationAccOnDisposalId { get; set; }
    public int? Custom1AccOnDisposalId { get; set; }
    public int? Custom2AccOnDisposalId { get; set; }
    public int Version { get; set; }
}

public sealed class FaSubclass
{
    public string Code { get; set; } = "";
    public string Description { get; set; } = "";
    public string FaClassCode { get; set; } = "";
    public string PostingGroupCode { get; set; } = "";
    public int DefaultUsefulLifeMonths { get; set; } = 60;
    public DepreciationMethod DefaultMethod { get; set; } = DepreciationMethod.StraightLine;
    public int Version { get; set; }
}

public sealed class DepreciationBook
{
    public string Code { get; set; } = "";
    public string Description { get; set; } = "";
    public bool IntegrationWithGl { get; set; } = true;
    public int Version { get; set; }
}

public sealed class FixedAsset : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public string AssetNo { get; set; } = "";
    public string Description { get; set; } = "";
    public string FaClassCode { get; set; } = "";
    public string FaSubclassCode { get; set; } = "";
    public string SerialNo { get; set; } = "";
    public string LocationNote { get; set; } = "";
    public string ResponsiblePerson { get; set; } = "";
    public FaStatus Status { get; set; } = FaStatus.New;
    public bool Blocked { get; set; }
    public string CreatedBy { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public int Version { get; set; }

    public List<FaDepreciationBookSetup> Books { get; set; } = [];
}

public sealed class FaDepreciationBookSetup
{
    public int Id { get; set; }
    public int FixedAssetId { get; set; }
    public string BookCode { get; set; } = "";
    public string PostingGroupCode { get; set; } = "";
    public DepreciationMethod Method { get; set; } = DepreciationMethod.StraightLine;
    public DateOnly? DeprStartingDate { get; set; }
    public int UsefulLifeMonths { get; set; } = 60;
    public decimal SalvageValue { get; set; }
    public decimal DecliningBalancePct { get; set; }
    public DateOnly? LastDepreciationDate { get; set; }
    public bool Disposed { get; set; }
    public DateOnly? DisposalDate { get; set; }
    public int Version { get; set; }

    public FixedAsset? FixedAsset { get; set; }
}

/// <summary>
/// Append-only fixed asset ledger entry linked to a posted G/L transaction (when book integrates with G/L).
/// </summary>
public sealed class FaLedgerEntry : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public int EntryNo { get; set; }
    public int? TransactionNo { get; set; }
    public int FixedAssetId { get; set; }
    public string BookCode { get; set; } = "";
    public DateOnly PostingDate { get; set; }
    public DateOnly DocumentDate { get; set; }
    public string DocumentNo { get; set; } = "";
    public FaPostingType PostingType { get; set; }
    public decimal Amount { get; set; }
    public string Description { get; set; } = "";
    public bool Reversed { get; set; }
    public int? ReversedByTransactionNo { get; set; }
    public string CreatedBy { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>
/// Fixed asset insurance policy and coverage tracking (mirrors Rust assets/core/src/fa_books/insurance.rs).
/// </summary>
public sealed class FaInsurancePolicy : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public string PolicyNo { get; set; } = "";
    public int FixedAssetId { get; set; }
    public string Insurer { get; set; } = "";
    public decimal CoverageAmount { get; set; }
    public decimal AnnualPremium { get; set; }
    public DateOnly EffectiveDate { get; set; }
    public DateOnly ExpiryDate { get; set; }
    public bool Active { get; set; } = true;
    public int Version { get; set; }
}
