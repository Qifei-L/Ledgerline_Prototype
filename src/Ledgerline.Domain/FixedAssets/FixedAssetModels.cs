using System.Text.Json.Serialization;
using Ledgerline.Prototypes.GeneralLedger;

namespace Ledgerline.Domain.FixedAssets;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum FaStatus
{
    Draft = 0,
    Active = 1,
    Disposed = 2,
    Inactive = 3
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum DepreciationMethod
{
    StraightLine = 0,
    DecliningBalance1 = 1,
    DecliningBalance2 = 2,
    Manual = 3,
    DecliningBalance1SwitchToStraightLine = 4,
    DecliningBalance2SwitchToStraightLine = 5
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum FaEntryType
{
    AcquisitionCost = 0,
    Depreciation = 1,
    WriteDown = 2,
    Appreciation = 3,
    Reclassification = 4,
    Disposal = 5,
    Maintenance = 6
}

/// Fixed Asset master card. System Id is immutable; business Code can be safely renamed without breaking ledger history.
public sealed class FixedAsset : IMasterEntity
{
    public int Id { get; set; }
    public int BookId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string ClassCode { get; set; } = "";
    public string SubclassCode { get; set; } = "";
    public string LocationCode { get; set; } = "";
    public string SerialNo { get; set; } = "";
    public string ResponsibleEmployee { get; set; } = "";
    public FaStatus Status { get; set; } = FaStatus.Draft;
    public bool Blocked { get; set; }
    public string Notes { get; set; } = "";
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public FixedAsset Clone() => new()
    {
        Id = Id,
        BookId = BookId,
        Code = Code,
        Name = Name,
        ClassCode = ClassCode,
        SubclassCode = SubclassCode,
        LocationCode = LocationCode,
        SerialNo = SerialNo,
        ResponsibleEmployee = ResponsibleEmployee,
        Status = Status,
        Blocked = Blocked,
        Notes = Notes,
        CreatedAtUtc = CreatedAtUtc
    };
}

/// Depreciation book definition per accounting book (e.g., COMPANY with G/L integration, TAX without G/L integration).
public sealed class FaBookDefinition
{
    public int Id { get; set; }
    public int BookId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public bool GlIntegrated { get; set; }
    public DepreciationMethod DefaultMethod { get; set; } = DepreciationMethod.StraightLine;
    public int RoundingPrecision { get; set; } = 2;

    public FaBookDefinition Clone() => new()
    {
        Id = Id,
        BookId = BookId,
        Code = Code,
        Name = Name,
        GlIntegrated = GlIntegrated,
        DefaultMethod = DefaultMethod,
        RoundingPrecision = RoundingPrecision
    };
}

/// Per-(FixedAsset, DepreciationBook) depreciation configuration and G/L posting accounts.
public sealed class FaAssetBook
{
    public int AssetId { get; set; }
    public string BookCode { get; set; } = "COMPANY";
    public DateTime? AcquisitionDate { get; set; }
    public DateTime DepreciationStartDate { get; set; }
    public int UsefulLifeMonths { get; set; }
    public decimal SalvageValue { get; set; }
    public decimal AnnualDecliningPct { get; set; }
    public DepreciationMethod Method { get; set; } = DepreciationMethod.StraightLine;
    public string CostAccountCode { get; set; } = "";
    public string AccumDepAccountCode { get; set; } = "";
    public string DepExpenseAccountCode { get; set; } = "";
    public string GainLossAccountCode { get; set; } = "";
    public DateTime? LastDepreciatedTo { get; set; }
    public decimal DisposedPct { get; set; }

    public FaAssetBook Clone() => new()
    {
        AssetId = AssetId,
        BookCode = BookCode,
        AcquisitionDate = AcquisitionDate,
        DepreciationStartDate = DepreciationStartDate,
        UsefulLifeMonths = UsefulLifeMonths,
        SalvageValue = SalvageValue,
        AnnualDecliningPct = AnnualDecliningPct,
        Method = Method,
        CostAccountCode = CostAccountCode,
        AccumDepAccountCode = AccumDepAccountCode,
        DepExpenseAccountCode = DepExpenseAccountCode,
        GainLossAccountCode = GainLossAccountCode,
        LastDepreciatedTo = LastDepreciatedTo,
        DisposedPct = DisposedPct
    };
}

/// Append-only fixed asset ledger entry tied to an immutable AssetId and depreciation book code.
public sealed class FaLedgerEntry
{
    public int Id { get; set; }
    public int BookId { get; set; }
    public int AssetId { get; set; }
    public string BookCode { get; set; } = "";
    public DateTime PostingDate { get; set; }
    public FaEntryType EntryType { get; set; }
    public decimal Amount { get; set; }
    public string? GlDocNo { get; set; }
    public string Description { get; set; } = "";
    public bool Reversed { get; set; }

    public FaLedgerEntry Clone() => new()
    {
        Id = Id,
        BookId = BookId,
        AssetId = AssetId,
        BookCode = BookCode,
        PostingDate = PostingDate,
        EntryType = EntryType,
        Amount = Amount,
        GlDocNo = GlDocNo,
        Description = Description,
        Reversed = Reversed
    };
}

/// Fixed asset insurance policy covering one or more fixed assets.
public sealed class FaInsurancePolicy
{
    public int Id { get; set; }
    public int BookId { get; set; }
    public string PolicyNo { get; set; } = "";
    public string Insurer { get; set; } = "";
    public List<int> AssetIds { get; set; } = [];
    public decimal CoverageAmount { get; set; }
    public decimal AnnualPremium { get; set; }
    public DateTime EffectiveDate { get; set; }
    public DateTime ExpiryDate { get; set; }
    public bool Active { get; set; } = true;

    public FaInsurancePolicy Clone() => new()
    {
        Id = Id,
        BookId = BookId,
        PolicyNo = PolicyNo,
        Insurer = Insurer,
        AssetIds = [.. AssetIds],
        CoverageAmount = CoverageAmount,
        AnnualPremium = AnnualPremium,
        EffectiveDate = EffectiveDate,
        ExpiryDate = ExpiryDate,
        Active = Active
    };
}

/// Repository port for Fixed Assets master cards, depreciation books, ledger entries, and insurance policies.
public interface IFixedAssetStore
{
    // Fixed Asset cards
    IReadOnlyList<FixedAsset> ListAssets(int bookId);
    FixedAsset? FindAssetById(int bookId, int assetId);
    FixedAsset? FindAssetByCode(int bookId, string code);
    bool AssetCodeExists(int bookId, string code, int excludeAssetId = 0);
    FixedAsset AddAsset(FixedAsset asset);
    FixedAsset UpdateAsset(FixedAsset asset);
    FixedAsset RenameAssetCode(int bookId, int assetId, string newCode);

    // Depreciation book definitions
    IReadOnlyList<FaBookDefinition> ListBookDefinitions(int bookId);
    FaBookDefinition? FindBookDefinition(int bookId, string code);
    FaBookDefinition UpsertBookDefinition(FaBookDefinition definition);

    // Asset depreciation books
    IReadOnlyList<FaAssetBook> ListAssetBooks(int bookId, int? assetId = null, string? bookCode = null);
    FaAssetBook? FindAssetBook(int assetId, string bookCode);
    FaAssetBook UpsertAssetBook(FaAssetBook assetBook);

    // FA ledger entries
    IReadOnlyList<FaLedgerEntry> ListLedgerEntries(int bookId, int? assetId = null, string? bookCode = null);
    FaLedgerEntry AddLedgerEntry(FaLedgerEntry entry);
    FaLedgerEntry UpdateLedgerEntry(FaLedgerEntry entry);

    // Insurance policies
    IReadOnlyList<FaInsurancePolicy> ListInsurancePolicies(int bookId);
    FaInsurancePolicy? FindInsurancePolicy(int bookId, int policyId);
    bool InsurancePolicyNoExists(int bookId, string policyNo, int excludePolicyId = 0);
    FaInsurancePolicy AddInsurancePolicy(FaInsurancePolicy policy);
    FaInsurancePolicy UpdateInsurancePolicy(FaInsurancePolicy policy);
}
