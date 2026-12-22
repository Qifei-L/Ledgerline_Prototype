using Ledgerline.Core.Primitives;
using System.Text.Json.Serialization;

namespace Ledgerline.Modules.Tax;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum TaxKind
{
    Vat,
    Wht,
    Other
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum TaxCalcType
{
    Normal,
    ReverseCharge,
    FullVat,
    GrossUp
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum TaxDirection
{
    Sales,
    Purchase
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum TaxAccountSource
{
    Fixed,
    LineAccount
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum VatReportingPeriod
{
    Monthly,
    Quarterly,
    Annual
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum DefaultVatDate
{
    PostingDate,
    DocumentDate
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum TaxEntryType
{
    Purchase,
    Sale,
    Settlement
}



[JsonConverter(typeof(JsonStringEnumConverter))]
public enum TaxSettlementKind
{
    Vat,
    Wht
}

/// <summary>
/// Book-level tax configuration mirroring Rust ledger/tax/src/posting_setup.rs (VatSetup).
/// </summary>
public sealed class TaxSetup
{
    public int Id { get; set; } = 1;
    public decimal MaxVatDifference { get; set; }
    public string VatRoundingMode { get; set; } = "HalfEven";
    public VatReportingPeriod ReportingPeriod { get; set; } = VatReportingPeriod.Monthly;
    public bool ReportingEnabled { get; set; } = true;
    public bool PmtDiscExclVat { get; set; }
    public bool AdjustForPaymentDiscount { get; set; }
    public bool UseForItemCost { get; set; }
    public bool UnrealizedVat { get; set; }
    public DefaultVatDate DefaultVatDate { get; set; } = DefaultVatDate.PostingDate;
    public DateOnly? AllowVatFrom { get; set; }
    public DateOnly? AllowVatTo { get; set; }
    public int Version { get; set; }
}

/// <summary>
/// Three-level tax architecture — Level 1a: VAT/Tax Business Posting Group.
/// Mirrors Rust 0039_tax_three_level.sql (flat_tax_vat_bus_groups).
/// </summary>
public sealed class VatBusGroup
{
    public string Code { get; set; } = "";
    public string Description { get; set; } = "";
    public bool Blocked { get; set; }
    public int Version { get; set; }
}

/// <summary>
/// Three-level tax architecture — Level 1b: VAT/Tax Product Posting Group.
/// Mirrors Rust 0039_tax_three_level.sql (flat_tax_vat_prod_groups).
/// </summary>
public sealed class VatProdGroup
{
    public string Code { get; set; } = "";
    public string Description { get; set; } = "";
    public bool Blocked { get; set; }
    public int Version { get; set; }
}

/// <summary>
/// Three-level tax architecture — Level 2: Atomic Tax Type definition.
/// Mirrors Rust 0039_tax_three_level.sql (flat_tax_types).
/// </summary>
public sealed class TaxType : IHasSystemId
{
    public Guid SystemId { get; set; }
    public string Code { get; set; } = "";
    public string Description { get; set; } = "";
    public TaxKind Kind { get; set; } = TaxKind.Vat;
    public decimal RatePct { get; set; }
    public TaxCalcType CalcType { get; set; } = TaxCalcType.Normal;
    public bool Unrealized { get; set; }
    public bool InRegister { get; set; } = true;
    public bool Blocked { get; set; }
    public int Version { get; set; }

    public List<TaxTypeAllocation> Allocations { get; set; } = [];
}

/// <summary>
/// Allocation leg for a TaxType describing how tax splits across G/L accounts by direction.
/// Mirrors Rust 0039_tax_three_level.sql (flat_tax_type_allocations).
/// </summary>
public sealed class TaxTypeAllocation
{
    public string TaxTypeCode { get; set; } = "";
    public int LineNo { get; set; }
    public TaxDirection Direction { get; set; }
    public decimal Pct { get; set; }
    public TaxAccountSource AccountSource { get; set; } = TaxAccountSource.Fixed;
    public int? AccountId { get; set; }
    public int? UnrealizedAccountId { get; set; }

    public TaxType? TaxType { get; set; }
}

/// <summary>
/// Three-level tax architecture — Level 3: Posting Setup Matrix cell (Bus × Prod).
/// Mirrors Rust 0039_tax_three_level.sql (flat_tax_vat_posting_setup).
/// </summary>
public sealed class VatPostingSetup
{
    public string BusCode { get; set; } = "";
    public string ProdCode { get; set; } = "";
    public string Description { get; set; } = "";
    public bool Blocked { get; set; }
    public string VatIdentifier { get; set; } = "";
    public string? VatClauseCode { get; set; }
    public bool AdjustForPaymentDiscount { get; set; }
    public int Version { get; set; }

    public List<VatPostingSetupTax> Taxes { get; set; } = [];
}

/// <summary>
/// Ordered tax type stack attached to a VatPostingSetup matrix cell.
/// Mirrors Rust 0039_tax_three_level.sql (flat_tax_vat_posting_setup_taxes).
/// </summary>
public sealed class VatPostingSetupTax
{
    public string BusCode { get; set; } = "";
    public string ProdCode { get; set; } = "";
    public int Seq { get; set; }
    public string TaxTypeCode { get; set; } = "";
    public bool AffectsSubsequentBase { get; set; }

    public VatPostingSetup? Setup { get; set; }
}

/// <summary>
/// Append-only VAT register entry linked to a posted G/L transaction.
/// </summary>
public sealed class VatEntry : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public int EntryNo { get; init; }
    public int TransactionNo { get; init; }
    public DateOnly PostingDate { get; init; }
    public DateOnly VatDate { get; internal set; }
    public string DocumentNo { get; init; } = "";
    public TaxEntryType Type { get; init; }
    public string TaxTypeCode { get; init; } = "";
    public string BusCode { get; init; } = "";
    public string ProdCode { get; init; } = "";
    public decimal BaseAmount { get; init; }
    public decimal VatAmount { get; init; }
    public decimal NonDeductibleAmount { get; init; }
    public bool Unrealized { get; set; }
    public bool Reversed { get; set; }
    public int? ReversedByTransactionNo { get; set; }
    public int? SettlementId { get; set; }
    public string CreatedBy { get; init; } = "";
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;

    internal VatEntry CreateReversal(int reversalEntryNo, int reversalTxNo, DateOnly revDate, string createdBy)
    {
        Reversed = true;
        ReversedByTransactionNo = reversalTxNo;
        return new VatEntry
        {
            EntryNo = reversalEntryNo,
            TransactionNo = reversalTxNo,
            PostingDate = revDate,
            VatDate = revDate,
            DocumentNo = $"REV-{DocumentNo}",
            Type = Type,
            TaxTypeCode = TaxTypeCode,
            BusCode = BusCode,
            ProdCode = ProdCode,
            BaseAmount = -BaseAmount,
            VatAmount = -VatAmount,
            NonDeductibleAmount = -NonDeductibleAmount,
            Unrealized = Unrealized,
            Reversed = true,
            CreatedBy = createdBy
        };
    }
}

/// <summary>
/// Append-only Withholding Tax (WHT) register entry linked to a posted G/L transaction.
/// </summary>
public sealed class WhtEntry : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public int EntryNo { get; set; }
    public int TransactionNo { get; set; }
    public DateOnly PostingDate { get; set; }
    public string DocumentNo { get; set; } = "";
    public TaxEntryType Type { get; set; }
    public string TaxTypeCode { get; set; } = "";
    public string BusCode { get; set; } = "";
    public string ProdCode { get; set; } = "";
    public decimal BaseAmount { get; set; }
    public decimal WhtAmount { get; set; }
    public bool Reversed { get; set; }
    public int? ReversedByTransactionNo { get; set; }
    public int? SettlementId { get; set; }
    public string CreatedBy { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>
/// Tracks posted VAT or WHT settlements and supports reversal (mirrors Rust 0022_tax_settlement_reversed.sql).
/// </summary>
public sealed class TaxSettlement : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public TaxSettlementKind Kind { get; set; }
    public string DocumentNo { get; set; } = "";
    public DateOnly FromDate { get; set; }
    public DateOnly ToDate { get; set; }
    public DateOnly PostingDate { get; set; }
    public decimal NetPayable { get; set; }
    public int TransactionNo { get; set; }
    public int SettlementAccountId { get; set; }
    public bool Reversed { get; set; }
    public int? ReversalTransactionNo { get; set; }
    public string CreatedBy { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

