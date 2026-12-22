using Ledgerline.Core.Primitives;

namespace Ledgerline.Modules.Gl;

public enum AccountType
{
    Posting,
    Heading,
    Total,
    BeginTotal,
    EndTotal
}

public enum IncomeBalance
{
    IncomeStatement,
    BalanceSheet
}

public enum AccountCategory
{
    Assets,
    Liabilities,
    Equity,
    Income,
    CostOfGoodsSold,
    Expense
}

public enum DebitCreditRestriction
{
    Both,
    Debit,
    Credit
}

public enum SourceCurrencyPosting
{
    Any,
    SameCurrency,
    MultipleCurrencies
}

public enum DefaultDimensionPosting
{
    Blank,
    CodeMandatory,
    SameCode,
    NoCode
}

public sealed class GlSetup
{
    public int Id { get; set; } = 1;
    public string LcyCode { get; set; } = "USD";
    public decimal AmountRoundingPrecision { get; set; } = 0.01m;
    public string? AdditionalReportingCurrency { get; set; }
    public decimal? AcyRoundingPrecision { get; set; }
    public int? AcyRoundingAccountId { get; set; }
    public DateOnly? AllowPostingFrom { get; set; }
    public DateOnly? AllowPostingTo { get; set; }
    public DateOnly? LockDate { get; set; }
    public string? DefaultVoucherNoSeries { get; set; }
    public int? RetainedEarningsAccountId { get; set; }
    public int Version { get; set; } = 1;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

public sealed class GlAccount : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public AccountType AccountType { get; set; } = AccountType.Posting;
    public IncomeBalance IncomeBalance { get; set; } = IncomeBalance.BalanceSheet;
    public AccountCategory Category { get; set; } = AccountCategory.Assets;
    public bool DirectPosting { get; set; } = true;
    public bool Blocked { get; set; }
    public DebitCreditRestriction DebitCredit { get; set; } = DebitCreditRestriction.Both;
    public SourceCurrencyPosting SourceCurrencyPosting { get; set; } = SourceCurrencyPosting.Any;
    public string? SourceCurrencyCode { get; set; }
    public int Indentation { get; set; }
    public string? Totaling { get; set; }
    public int Version { get; set; } = 1;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

public sealed class Currency : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Symbol { get; set; } = string.Empty;
    public decimal AmountRoundingPrecision { get; set; } = 0.01m;
    public decimal UnitAmountRoundingPrecision { get; set; } = 0.0001m;
    public int? RealizedGainsAccountId { get; set; }
    public int? RealizedLossesAccountId { get; set; }
    public int? UnrealizedGainsAccountId { get; set; }
    public int? UnrealizedLossesAccountId { get; set; }
    public int Version { get; set; } = 1;
}

public sealed class ExchangeRate
{
    public int Id { get; set; }
    public string CurrencyCode { get; set; } = string.Empty;
    public DateOnly StartingDate { get; set; }
    public decimal CurrencyAmount { get; set; } = 1m;
    public decimal RelationalAmount { get; set; } = 1m;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public sealed class AccountingPeriod : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public DateOnly StartingDate { get; set; }
    public DateOnly EndDate { get; set; }
    public bool NewFiscalYear { get; set; }
    public bool Closed { get; set; }
    public int Version { get; set; } = 1;
}

public sealed class Dimension : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public bool Blocked { get; set; }
    public int Version { get; set; } = 1;
    public List<DimensionValue> Values { get; set; } = [];
}

public sealed class DimensionValue : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public int DimensionId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public bool Blocked { get; set; }
    public int Version { get; set; } = 1;
    public Dimension Dimension { get; set; } = null!;
}

public sealed class DimensionSet
{
    public int Id { get; set; }
    public string SignatureHash { get; set; } = string.Empty;
    public List<DimensionSetEntry> Entries { get; set; } = [];
}

public sealed class DimensionSetEntry
{
    public int DimensionSetId { get; set; }
    public string DimensionCode { get; set; } = string.Empty;
    public string DimensionValueCode { get; set; } = string.Empty;
    public DimensionSet DimensionSet { get; set; } = null!;
}

public sealed class AccountDefaultDimension
{
    public int Id { get; set; }
    public int AccountId { get; set; }
    public string DimensionCode { get; set; } = string.Empty;
    public string? DimensionValueCode { get; set; }
    public DefaultDimensionPosting ValuePosting { get; set; } = DefaultDimensionPosting.CodeMandatory;
}

public sealed class GlSequence
{
    public string Name { get; set; } = string.Empty;
    public int LastValue { get; set; }
}

public sealed class GlEntry : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int EntryNo { get; init; }
    public int TransactionNo { get; init; }
    public int LineNo { get; init; }
    public int AccountId { get; init; }
    public string AccountCode { get; init; } = string.Empty;
    public DateOnly PostingDate { get; init; }
    public DateOnly DocumentDate { get; init; }
    public string DocumentNo { get; init; } = string.Empty;
    public string? DocumentType { get; init; }
    public string? ExternalDocumentNo { get; init; }
    public string Description { get; init; } = string.Empty;
    public decimal Amount { get; init; }
    public decimal DebitAmount { get; init; }
    public decimal CreditAmount { get; init; }
    public bool Correction { get; init; }
    public string? SourceCurrencyCode { get; init; }
    public decimal? SourceAmount { get; init; }
    public decimal AcyAmount { get; init; }
    public decimal AcyDebitAmount { get; init; }
    public decimal AcyCreditAmount { get; init; }
    public int? DimensionSetId { get; internal set; }
    public string SourceCode { get; init; } = "GENJNL";
    public string? ReasonCode { get; init; }
    public bool SystemCreated { get; init; }
    public bool IsClosingEntry { get; init; }
    public bool Reversed { get; private set; }
    public int? ReversedByEntryNo { get; private set; }
    public int? ReversedEntryNo { get; init; }
    public string CreatedBy { get; init; } = string.Empty;
    public DateTime CreatedAt { get; init; } = DateTime.UtcNow;

    internal void MarkReversed(int reversedByEntryNo)
    {
        Reversed = true;
        ReversedByEntryNo = reversedByEntryNo;
    }
}

public sealed class GlRegister : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int RegisterNo { get; set; }
    public int TransactionNo { get; set; }
    public int FromEntryNo { get; set; }
    public int ToEntryNo { get; set; }
    public DateOnly PostingDate { get; set; }
    public string DocumentNo { get; set; } = string.Empty;
    public string SourceCode { get; set; } = "GENJNL";
    public string? ReasonCode { get; set; }
    public string UserId { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public sealed record PostingLineInput(
    int LineNo,
    int AccountId,
    DateOnly PostingDate,
    DateOnly DocumentDate,
    string DocumentNo,
    decimal Amount,
    string Description = "",
    bool Correction = false,
    string? DocumentType = null,
    string? ExternalDocumentNo = null,
    string? SourceCurrencyCode = null,
    decimal? SourceAmount = null,
    decimal? AcyAmount = null,
    int? DimensionSetId = null,
    string SourceCode = "GENJNL",
    string? ReasonCode = null,
    bool SystemCreated = false,
    bool IsClosingEntry = false,
    int? ReversedEntryNo = null);

public enum RecurringMethod
{
    Fixed,
    Reversing,
    Variable
}

public enum RecurringFrequency
{
    Monthly,
    Quarterly,
    Annual
}

public sealed class RecurringTemplate : IHasSystemId
{
    public int Id { get; set; }
    public Guid SystemId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public RecurringMethod Method { get; set; } = RecurringMethod.Fixed;
    public RecurringFrequency Frequency { get; set; } = RecurringFrequency.Monthly;
    public DateOnly NextPostingDate { get; set; }
    public DateOnly? ExpirationDate { get; set; }
    public string SourceCode { get; set; } = "RECURRING";
    public bool Active { get; set; } = true;
    public int Version { get; set; } = 1;
    public List<RecurringTemplateLine> Lines { get; set; } = [];
}

public sealed class RecurringTemplateLine
{
    public int Id { get; set; }
    public int TemplateId { get; set; }
    public int LineNo { get; set; }
    public int AccountId { get; set; }
    public string Description { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public int? DimensionSetId { get; set; }
    public RecurringTemplate Template { get; set; } = null!;
}

public sealed class GlBudget : IHasSystemId
{
    public int Id { get; set; }
    public Guid SystemId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public bool Blocked { get; set; }
    public int Version { get; set; } = 1;
    public List<GlBudgetEntry> Entries { get; set; } = [];
}

public sealed class GlBudgetEntry
{
    public int Id { get; set; }
    public int BudgetId { get; set; }
    public int AccountId { get; set; }
    public DateOnly Date { get; set; }
    public decimal Amount { get; set; }
    public int? DimensionSetId { get; set; }
    public string Description { get; set; } = string.Empty;
    public GlBudget Budget { get; set; } = null!;
}
