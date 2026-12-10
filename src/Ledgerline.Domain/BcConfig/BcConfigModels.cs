using System.Text.Json.Serialization;
using Ledgerline.Domain.GeneralLedger;
using Ledgerline.Domain.Reporting;

namespace Ledgerline.Domain.BcConfig;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum VatRoundingType
{
    Nearest = 0,
    Up = 1,
    Down = 2
}

/// Default quantity to ship / receive (BC: Default Quantity to Ship / Receive): the order's remaining quantity, or blank (every line says how much).
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum DefaultQtyMode
{
    Remainder = 0,
    Blank = 1
}

public static class RoundingTypeText
{
    public static string Text(this VatRoundingType t) => t switch
    {
        VatRoundingType.Up => L.T("Up"), VatRoundingType.Down => L.T("Down"), _ => L.T("Nearest")
    };

    /// Round v to a multiple of precision in the given direction; Up / Down act on the absolute value, the sign stays.
    public static decimal RoundTo(this VatRoundingType t, decimal v, decimal precision)
    {
        if (precision <= 0) return v;
        var a = Math.Abs(v) / precision;
        var r = t switch
        {
            VatRoundingType.Up => Math.Ceiling(a),
            VatRoundingType.Down => Math.Floor(a),
            _ => Math.Round(a, MidpointRounding.AwayFromZero)
        } * precision;
        return v < 0 ? -r : r;
    }
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum DimensionValueType
{
    Standard = 0,
    Heading = 1,
    Total = 2,
    BeginTotal = 3,
    EndTotal = 4
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum DefaultDimEntityType
{
    Account = 0,
    Item = 1,
    Customer = 2,
    Vendor = 3,
    Bank = 4
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum DimensionValuePosting
{
    Optional = 0,
    CodeMandatory = 1,
    SameCode = 2,
    NoCode = 3
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum DimensionCombinationRuleType
{
    Blocked = 0,
    Limited = 1
}

/// Canonical Business Central Role Center codes supported out of the box.
public static class RoleCenterCodes
{
    public const string Admin = "Admin";
    public const string Accountant = "Accountant";
    public const string SalesClerk = "SalesClerk";
    public const string PurchasingAgent = "PurchasingAgent";
    public const string WarehouseManager = "WarehouseManager";
    public const string CFO = "CFO";

    public static readonly IReadOnlyList<string> All =
    [
        Admin,
        Accountant,
        SalesClerk,
        PurchasingAgent,
        WarehouseManager,
        CFO
    ];
}

/// General Ledger Setup (BC Table 98) scoped per accounting book.
public sealed class GlSetup
{
    public BookId BookId { get; set; } = BookId.None;
    public DateTime? AllowPostingFrom { get; set; }
    public DateTime? AllowPostingTo { get; set; }
    public bool RegisterTime { get; set; }
    public bool CheckGlAccountUsage { get; set; } = true;
    public decimal InvoiceRoundingPrecision { get; set; } = 0.01m;
    /// Invoice rounding type (Inv. Rounding Type (LCY)).
    public VatRoundingType InvRoundingType { get; set; } = VatRoundingType.Nearest;
    /// Local currency: the same as the company information's currency (GetGlSetup fills it from there; it is not kept separately).
    public string LocalCurrencyCode { get; set; } = "CNY";
    /// Allow unrealized VAT: off = tax codes recognised on payment (not on the invoice) can't post.
    public bool UnrealizedVatEnabled { get; set; }
    public VatRoundingType VatRoundingType { get; set; } = VatRoundingType.Nearest;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;

    public GlSetup Clone() => new()
    {
        BookId = BookId,
        AllowPostingFrom = AllowPostingFrom,
        AllowPostingTo = AllowPostingTo,
        RegisterTime = RegisterTime,
        CheckGlAccountUsage = CheckGlAccountUsage,
        InvoiceRoundingPrecision = InvoiceRoundingPrecision,
        InvRoundingType = InvRoundingType,
        LocalCurrencyCode = LocalCurrencyCode,
        UnrealizedVatEnabled = UnrealizedVatEnabled,
        VatRoundingType = VatRoundingType,
        UpdatedAtUtc = UpdatedAtUtc
    };
}

/// Sales & Receivables Setup (BC Table 311) scoped per accounting book.
public sealed class SalesReceivablesSetup
{
    public BookId BookId { get; set; } = BookId.None;
    public bool ExactCostReversingMandatory { get; set; } = true;
    public bool CreditLimitWarning { get; set; } = true;
    public bool BlockOverCreditLimit { get; set; }
    public bool InvoiceRounding { get; set; } = true;
    public bool DefaultShipmentOnInvoice { get; set; } = true;
    public bool AllowDirectCreditMemo { get; set; } = true;
    public bool AllowDirectDebitNote { get; set; } = true;
    public bool CopyCommentsToInvoice { get; set; } = true;
    /// Overdue balance warning (Credit Warnings: Overdue Balance).
    public bool OverdueWarning { get; set; } = true;
    /// Stock-out warning (Stockout Warning).
    public bool StockoutWarning { get; set; } = true;
    /// Automatic return receipt on credit memo (Return Receipt on Credit Memo): off = stock lines come from posted return receipts.
    public bool ReturnReceiptOnCreditMemo { get; set; } = true;
    /// External document no. mandatory (Ext. Doc. No. Mandatory).
    public bool ExtDocNoMandatory { get; set; }
    /// Check prepayment when posting (Check Prepmt. when Posting): an order's prepayment must be paid before it ships or is invoiced.
    public bool CheckPrepmtWhenPosting { get; set; }
    /// Default quantity to ship (Default Quantity to Ship).
    public DefaultQtyMode DefaultQtyToShip { get; set; } = DefaultQtyMode.Remainder;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;

    public SalesReceivablesSetup Clone() => new()
    {
        BookId = BookId,
        ExactCostReversingMandatory = ExactCostReversingMandatory,
        CreditLimitWarning = CreditLimitWarning,
        BlockOverCreditLimit = BlockOverCreditLimit,
        InvoiceRounding = InvoiceRounding,
        DefaultShipmentOnInvoice = DefaultShipmentOnInvoice,
        AllowDirectCreditMemo = AllowDirectCreditMemo,
        AllowDirectDebitNote = AllowDirectDebitNote,
        CopyCommentsToInvoice = CopyCommentsToInvoice,
        OverdueWarning = OverdueWarning,
        StockoutWarning = StockoutWarning,
        ReturnReceiptOnCreditMemo = ReturnReceiptOnCreditMemo,
        ExtDocNoMandatory = ExtDocNoMandatory,
        CheckPrepmtWhenPosting = CheckPrepmtWhenPosting,
        DefaultQtyToShip = DefaultQtyToShip,
        UpdatedAtUtc = UpdatedAtUtc
    };
}

/// Purchases & Payables Setup (BC Table 312) scoped per accounting book.
public sealed class PurchasesPayablesSetup
{
    public BookId BookId { get; set; } = BookId.None;
    public bool ExactCostReversingMandatory { get; set; } = true;
    public bool ExtDocNoMandatory { get; set; } = true;
    public bool ReceiptOnInvoice { get; set; } = true;
    public bool AllowDirectCreditMemo { get; set; } = true;
    public bool AllowDirectDebitNote { get; set; } = true;
    public bool StrictPurchasePricing { get; set; }
    /// Invoice rounding (Invoice Rounding): the purchase document's total rounds like a sales one, to the vendor group's rounding account.
    public bool InvoiceRounding { get; set; } = true;
    /// Automatic return shipment on credit memo (Return Shipment on Credit Memo): off = stock lines come from posted return shipments.
    public bool ReturnShipmentOnCreditMemo { get; set; } = true;
    /// Copy order comments to the invoice (Copy Comments Order to Invoice).
    public bool CopyCommentsToInvoice { get; set; } = true;
    /// Check prepayment when posting (Check Prepmt. when Posting).
    public bool CheckPrepmtWhenPosting { get; set; }
    /// Default quantity to receive (Default Qty. to Receive).
    public DefaultQtyMode DefaultQtyToReceive { get; set; } = DefaultQtyMode.Remainder;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;

    public PurchasesPayablesSetup Clone() => new()
    {
        BookId = BookId,
        ExactCostReversingMandatory = ExactCostReversingMandatory,
        ExtDocNoMandatory = ExtDocNoMandatory,
        ReceiptOnInvoice = ReceiptOnInvoice,
        AllowDirectCreditMemo = AllowDirectCreditMemo,
        AllowDirectDebitNote = AllowDirectDebitNote,
        StrictPurchasePricing = StrictPurchasePricing,
        InvoiceRounding = InvoiceRounding,
        ReturnShipmentOnCreditMemo = ReturnShipmentOnCreditMemo,
        CopyCommentsToInvoice = CopyCommentsToInvoice,
        CheckPrepmtWhenPosting = CheckPrepmtWhenPosting,
        DefaultQtyToReceive = DefaultQtyToReceive,
        UpdatedAtUtc = UpdatedAtUtc
    };
}

/// User Setup (BC Table 91): per-book, per-user allowed posting date window and responsibility centers.
public sealed class UserPostingSetup
{
    public BookId BookId { get; set; } = BookId.None;
    public UserId UserId { get; set; } = UserId.None;
    public string Username { get; set; } = "";
    public DateTime? AllowPostingFrom { get; set; }
    public DateTime? AllowPostingTo { get; set; }
    public bool RegisterTime { get; set; }
    public string SalesRespCenter { get; set; } = "";
    public string PurchaseRespCenter { get; set; } = "";
    public string Notes { get; set; } = "";
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;

    public UserPostingSetup Clone() => new()
    {
        BookId = BookId,
        UserId = UserId,
        Username = Username,
        AllowPostingFrom = AllowPostingFrom,
        AllowPostingTo = AllowPostingTo,
        RegisterTime = RegisterTime,
        SalesRespCenter = SalesRespCenter,
        PurchaseRespCenter = PurchaseRespCenter,
        Notes = Notes,
        UpdatedAtUtc = UpdatedAtUtc
    };
}

/// Dimension Value (BC Table 349) belonging to a DimensionDef.
public sealed class DimensionValueDef
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public DimensionValueType ValueType { get; set; } = DimensionValueType.Standard;
    public bool Blocked { get; set; }

    public DimensionValueDef Clone() => new()
    {
        Code = Code,
        Name = Name,
        ValueType = ValueType,
        Blocked = Blocked
    };
}

/// Dimension definition (BC Table 348) scoped per accounting book (e.g. DEPT, PROJECT, CHANNEL, COSTCENTER).
public sealed class DimensionDef
{
    public BookId BookId { get; set; } = BookId.None;
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string CodeCaption { get; set; } = "";
    public bool Blocked { get; set; }
    public bool IsGlobal1 { get; set; }
    public bool IsGlobal2 { get; set; }
    public List<DimensionValueDef> Values { get; set; } = [];

    public DimensionDef Clone() => new()
    {
        BookId = BookId,
        Code = Code,
        Name = Name,
        CodeCaption = CodeCaption,
        Blocked = Blocked,
        IsGlobal1 = IsGlobal1,
        IsGlobal2 = IsGlobal2,
        Values = Values.Select(v => v.Clone()).ToList()
    };
}

/// Default Dimension rule (BC Table 352) binding an entity (Account / Item / Customer / Vendor / Bank) to a Dimension policy.
public sealed class DefaultDimensionRule
{
    public int Id { get; set; }
    public BookId BookId { get; set; } = BookId.None;
    public DefaultDimEntityType EntityType { get; set; } = DefaultDimEntityType.Account;
    public string EntityCode { get; set; } = "";
    public AccountId? AccountId { get; set; }
    public ItemId? ItemId { get; set; }
    public ContactId? ContactId { get; set; }
    public BankAccountId? BankAccountId { get; set; }
    public string DimensionCode { get; set; } = "";
    public string? DimensionValueCode { get; set; }
    public DimensionValuePosting ValuePosting { get; set; } = DimensionValuePosting.Optional;

    public DefaultDimensionRule Clone() => new()
    {
        Id = Id,
        BookId = BookId,
        EntityType = EntityType,
        EntityCode = EntityCode,
        AccountId = AccountId,
        ItemId = ItemId,
        ContactId = ContactId,
        BankAccountId = BankAccountId,
        DimensionCode = DimensionCode,
        DimensionValueCode = DimensionValueCode,
        ValuePosting = ValuePosting
    };
}

/// Blocked pair of dimension values used by Limited DimensionCombinationRule entries.
public sealed class DimValuePair
{
    public string Dim1Value { get; set; } = "";
    public string Dim2Value { get; set; } = "";

    public DimValuePair Clone() => new()
    {
        Dim1Value = Dim1Value,
        Dim2Value = Dim2Value
    };
}

/// Dimension Combination rule (BC Table 350 / 351): blocks all combinations or specific value pairs between two dimensions.
public sealed class DimensionCombinationRule
{
    public int Id { get; set; }
    public BookId BookId { get; set; } = BookId.None;
    public string Dimension1Code { get; set; } = "";
    public string Dimension2Code { get; set; } = "";
    public DimensionCombinationRuleType RuleType { get; set; } = DimensionCombinationRuleType.Blocked;
    public List<DimValuePair> BlockedPairs { get; set; } = [];

    public DimensionCombinationRule Clone() => new()
    {
        Id = Id,
        BookId = BookId,
        Dimension1Code = Dimension1Code,
        Dimension2Code = Dimension2Code,
        RuleType = RuleType,
        BlockedPairs = BlockedPairs.Select(p => p.Clone()).ToList()
    };
}

/// Item Unit of Measure conversion factor (BC Table 5404) for multi-UOM trade & warehouse operations.
public sealed class ItemUom
{
    public int Id { get; set; }
    public BookId BookId { get; set; } = BookId.None;
    public ItemId ItemId { get; set; } = ItemId.None;
    public string ItemCode { get; set; } = "";
    public string Code { get; set; } = "";
    public decimal QtyPerUnitOfMeasure { get; set; } = 1m;
    public bool IsBase { get; set; }
    public decimal Length { get; set; }
    public decimal Width { get; set; }
    public decimal Height { get; set; }
    public decimal Weight { get; set; }

    public ItemUom Clone() => new()
    {
        Id = Id,
        BookId = BookId,
        ItemId = ItemId,
        ItemCode = ItemCode,
        Code = Code,
        QtyPerUnitOfMeasure = QtyPerUnitOfMeasure,
        IsBase = IsBase,
        Length = Length,
        Width = Width,
        Height = Height,
        Weight = Weight
    };
}

/// Item Variant (BC Table 5401) distinguishing SKU attributes such as color, size, or material grade.
public sealed class ItemVariant
{
    public int Id { get; set; }
    public BookId BookId { get; set; } = BookId.None;
    public ItemId ItemId { get; set; } = ItemId.None;
    public string ItemCode { get; set; } = "";
    public string Code { get; set; } = "";
    public string Description { get; set; } = "";
    public bool Blocked { get; set; }

    public ItemVariant Clone() => new()
    {
        Id = Id,
        BookId = BookId,
        ItemId = ItemId,
        ItemCode = ItemCode,
        Code = Code,
        Description = Description,
        Blocked = Blocked
    };
}

/// One quick-launch action button shown in a Role Center workbench.
public sealed class RoleQuickAction
{
    public string Id { get; set; } = "";
    public string Label { get; set; } = "";
    public string Route { get; set; } = "";
    public string Icon { get; set; } = "";
    public string? RequiredPermission { get; set; }

    public RoleQuickAction Clone() => new()
    {
        Id = Id,
        Label = Label,
        Route = Route,
        Icon = Icon,
        RequiredPermission = RequiredPermission
    };
}

/// One live KPI / operational cue tile shown on a Role Center workbench.
public sealed class RoleCueDef
{
    public string Key { get; set; } = "";
    public string Label { get; set; } = "";
    public string Route { get; set; } = "";
    public string Tone { get; set; } = "default";
    public string Unit { get; set; } = L.T("transactions");
    public int Count { get; set; }
    public decimal? Amount { get; set; }
    public string? Description { get; set; }

    public RoleCueDef Clone() => new()
    {
        Key = Key,
        Label = Label,
        Route = Route,
        Tone = Tone,
        Unit = Unit,
        Count = Count,
        Amount = Amount,
        Description = Description
    };
}

/// Role Center profile defining workspace layout, pinned menus, quick actions, and live cue tiles.
public sealed class RoleCenterProfile
{
    public string RoleCode { get; set; } = "";
    public string Title { get; set; } = "";
    public string Subtitle { get; set; } = "";
    public string DefaultRoute { get; set; } = "/";
    public List<RoleQuickAction> QuickActions { get; set; } = [];
    public List<RoleCueDef> Cues { get; set; } = [];
    public List<string> PinnedMenus { get; set; } = [];

    public RoleCenterProfile Clone() => new()
    {
        RoleCode = RoleCode,
        Title = Title,
        Subtitle = Subtitle,
        DefaultRoute = DefaultRoute,
        QuickActions = QuickActions.Select(a => a.Clone()).ToList(),
        Cues = Cues.Select(c => c.Clone()).ToList(),
        PinnedMenus = [.. PinnedMenus]
    };
}

/// Live hydrated Role Center workbench payload returned for the current user and book.
public sealed record RoleCenterWorkbench(
    BookId BookId,
    string BookCode,
    string BookName,
    UserId UserId,
    string Username,
    string DisplayName,
    string AssignedBookRole,
    DateTime AsOfDate,
    RoleCenterProfile Profile,
    IReadOnlyList<string> AvailableRoles);
