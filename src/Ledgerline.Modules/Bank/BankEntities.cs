using Ledgerline.Core.Primitives;
using System.Text.Json.Serialization;

namespace Ledgerline.Modules.Bank;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum BankStatementFormat
{
    Csv,
    Mt940,
    Ofx,
    Camt053
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum BankDocumentType
{
    Payment,
    Receipt,
    Transfer,
    Charge,
    Interest,
    Adjustment
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum StatementStatus
{
    Open,
    BankAccEntryApplied,
    CheckEntryApplied,
    Closed
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ReconciliationStatus
{
    Draft,
    Posted
}

public sealed class BankPostingGroup
{
    public string Code { get; set; } = "";
    public string Description { get; set; } = "";
    public int GlAccountId { get; set; }
    public int Version { get; set; }
}

public sealed class BankAccount : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string PostingGroupCode { get; set; } = "";
    public string CurrencyCode { get; set; } = "";
    public string BankAccountNo { get; set; } = "";
    public string Iban { get; set; } = "";
    public string SwiftCode { get; set; } = "";
    public string BranchName { get; set; } = "";
    public string NoSeriesCode { get; set; } = "BANK";
    public bool Blocked { get; set; }
    public string? LastStatementNo { get; set; }
    public decimal LastStatementBalance { get; set; }
    public int Version { get; set; }
}

public sealed class PaymentMethod
{
    public string Code { get; set; } = "";
    public string Description { get; set; } = "";
    public int? BalAccountId { get; set; }
    public bool UseForReceipts { get; set; } = true;
    public bool UseForPayments { get; set; } = true;
    public bool Blocked { get; set; }
    public int Version { get; set; }
}

/// <summary>
/// Append-only bank subledger entry linked to a posted G/L transaction.
/// </summary>
public sealed class BankLedgerEntry : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public int EntryNo { get; init; }
    public int TransactionNo { get; init; }
    public int BankAccountId { get; init; }
    public DateOnly PostingDate { get; init; }
    public DateOnly DocumentDate { get; init; }
    public BankDocumentType DocumentType { get; init; }
    public string DocumentNo { get; init; } = "";
    public string ExternalDocumentNo { get; init; } = "";
    public string Description { get; init; } = "";
    public string CurrencyCode { get; init; } = "";
    public decimal Amount { get; init; }
    public decimal AmountLcy { get; init; }
    public decimal RemainingAmount { get; set; }
    public bool Open { get; set; } = true;
    public StatementStatus StatementStatus { get; set; } = StatementStatus.Open;
    public int? ReconciliationId { get; set; }
    public bool Reversed { get; set; }
    public int? ReversedByTransactionNo { get; set; }
    public string CreatedBy { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class BankReconciliation : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public int BankAccountId { get; set; }
    public string StatementNo { get; set; } = "";
    public DateOnly StatementDate { get; set; }
    public decimal BalanceLastStatement { get; set; }
    public decimal StatementEndingBalance { get; set; }
    public ReconciliationStatus Status { get; set; } = ReconciliationStatus.Draft;
    public BankStatementFormat? ImportFormat { get; set; }
    public string? SourceFileName { get; set; }
    public string CreatedBy { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public string? PostedBy { get; set; }
    public DateTimeOffset? PostedAt { get; set; }
    public int Version { get; set; }

    public List<BankReconciliationLine> Lines { get; set; } = [];
}

public sealed class BankReconciliationLine
{
    public int Id { get; set; }
    public int ReconciliationId { get; set; }
    public int LineNo { get; set; }
    public DateOnly TransactionDate { get; set; }
    public DateOnly? ValueDate { get; set; }
    public string Description { get; set; } = "";
    public string Reference { get; set; } = "";
    public string Counterparty { get; set; } = "";
    public string ExternalId { get; set; } = "";
    public string FingerprintSha256 { get; set; } = "";
    public decimal StatementAmount { get; set; }
    public decimal AppliedAmount { get; set; }
    public int? MatchedBankEntryId { get; set; }
    public bool IsMatched { get; set; }

    public BankReconciliation? Reconciliation { get; set; }
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum BankDocStatus
{
    Draft,
    Posted,
    Reversed
}

/// <summary>
/// Direct-to-G/L bank document (payments for expenses, interest receipts, bank charges, adjustments)
/// supporting multi-line G/L splits with Draft -> Posted -> Reversed lifecycle.
/// </summary>
public sealed class BankDocument : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public string DocumentNo { get; set; } = "";
    public int BankAccountId { get; set; }
    public BankDocumentType DocumentType { get; set; } = BankDocumentType.Payment;
    public DateOnly PostingDate { get; set; }
    public DateOnly DocumentDate { get; set; }
    public string ExternalDocumentNo { get; set; } = "";
    public string Description { get; set; } = "";
    public string CurrencyCode { get; set; } = "";
    public decimal TotalBankAmount { get; set; }
    public BankDocStatus Status { get; set; } = BankDocStatus.Draft;
    public int? TransactionNo { get; set; }
    public int? ReversalTransactionNo { get; set; }
    public string CreatedBy { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public string? PostedBy { get; set; }
    public DateTimeOffset? PostedAt { get; set; }
    public int Version { get; set; }

    public List<BankDocumentLine> Lines { get; set; } = [];
}

public sealed class BankDocumentLine
{
    public int Id { get; set; }
    public int DocumentId { get; set; }
    public int LineNo { get; set; }
    public int GlAccountId { get; set; }
    public string Description { get; set; } = "";
    /// <summary>Signed G/L offset amount (+ debit expense/asset, - credit income/liability).</summary>
    public decimal Amount { get; set; }

    public BankDocument? Document { get; set; }
}
