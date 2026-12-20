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

public sealed class GlAccount
{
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

public sealed class Currency
{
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

public sealed class AccountingPeriod
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public DateOnly StartingDate { get; set; }
    public DateOnly EndDate { get; set; }
    public bool NewFiscalYear { get; set; }
    public bool Closed { get; set; }
    public int Version { get; set; } = 1;
}

public sealed class Dimension
{
    public int Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public bool Blocked { get; set; }
    public int Version { get; set; } = 1;
    public List<DimensionValue> Values { get; set; } = [];
}

public sealed class DimensionValue
{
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

public sealed class JournalVoucher
{
    public int Id { get; set; }
    public string VoucherNo { get; set; } = string.Empty;
    public DateOnly PostingDate { get; set; }
    public DateOnly DocumentDate { get; set; }
    public string Description { get; set; } = string.Empty;
    public string? ExternalDocumentNo { get; set; }
    public string SourceCode { get; set; } = "GENJNL";
    public string? ReasonCode { get; set; }
    public DocumentStatus Status { get; set; } = DocumentStatus.Draft;
    public int? PostedTransactionNo { get; set; }
    public int? ReversalTransactionNo { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
    public string? PostedBy { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? PostedAt { get; set; }
    public int Version { get; set; } = 1;
    public List<JournalVoucherLine> Lines { get; set; } = [];
}

public sealed class JournalVoucherLine
{
    public int Id { get; set; }
    public int VoucherId { get; set; }
    public int LineNo { get; set; }
    public int AccountId { get; set; }
    public string Description { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public bool Correction { get; set; }
    public string? SourceCurrencyCode { get; set; }
    public decimal? SourceAmount { get; set; }
    public decimal? AcyAmount { get; set; }
    public int? DimensionSetId { get; set; }
    public JournalVoucher Voucher { get; set; } = null!;
}

public sealed class GlSequence
{
    public string Name { get; set; } = string.Empty;
    public int LastValue { get; set; }
}

public sealed class GlEntry
{
    public int EntryNo { get; set; }
    public int TransactionNo { get; set; }
    public int LineNo { get; set; }
    public int AccountId { get; set; }
    public string AccountCode { get; set; } = string.Empty;
    public DateOnly PostingDate { get; set; }
    public DateOnly DocumentDate { get; set; }
    public string DocumentNo { get; set; } = string.Empty;
    public string? DocumentType { get; set; }
    public string? ExternalDocumentNo { get; set; }
    public string Description { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public decimal DebitAmount { get; set; }
    public decimal CreditAmount { get; set; }
    public bool Correction { get; set; }
    public string? SourceCurrencyCode { get; set; }
    public decimal? SourceAmount { get; set; }
    public decimal AcyAmount { get; set; }
    public decimal AcyDebitAmount { get; set; }
    public decimal AcyCreditAmount { get; set; }
    public int? DimensionSetId { get; set; }
    public string SourceCode { get; set; } = "GENJNL";
    public string? ReasonCode { get; set; }
    public bool SystemCreated { get; set; }
    public bool IsClosingEntry { get; set; }
    public bool Reversed { get; set; }
    public int? ReversedByEntryNo { get; set; }
    public int? ReversedEntryNo { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public sealed class GlRegister
{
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
