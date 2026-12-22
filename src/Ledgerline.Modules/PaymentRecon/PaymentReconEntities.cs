using Ledgerline.Core.Primitives;
using System.Text.Json.Serialization;

namespace Ledgerline.Modules.PaymentRecon;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum MatchDirection
{
    Both,
    Credit,
    Debit
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum MatchConfidence
{
    None,
    Rule,
    Medium,
    High,
    Exact
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum MatchTargetKind
{
    CustomerInvoice,
    VendorInvoice,
    DirectGlAccount
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ProposalStatus
{
    Pending,
    Applied,
    Dismissed
}

/// <summary>
/// Deterministic text/direction rule mapping bank statement lines to a direct G/L account.
/// </summary>
public sealed class PaymentMatchRule : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public int Priority { get; set; } = 100;
    public string Name { get; set; } = "";
    public MatchDirection Direction { get; set; } = MatchDirection.Both;
    public string KeywordContains { get; set; } = "";
    public int TargetGlAccountId { get; set; }
    public bool Active { get; set; } = true;
    public int Version { get; set; }
}

/// <summary>
/// Persisted match proposal linking a BankReconciliationLine to an open AR/AP entry or direct G/L account.
/// </summary>
public sealed class PaymentMatchProposal : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public int ReconciliationId { get; set; }
    public int ReconciliationLineId { get; set; }
    public MatchTargetKind TargetKind { get; set; }
    public MatchConfidence Confidence { get; set; }
    public int? CustLedgerEntryId { get; set; }
    public int? VendLedgerEntryId { get; set; }
    public int? DirectGlAccountId { get; set; }
    public int? RuleId { get; set; }
    public decimal ProposedAmount { get; set; }
    public string Reason { get; set; } = "";
    public ProposalStatus Status { get; set; } = ProposalStatus.Pending;
    public int? PostedTransactionNo { get; set; }
    public string CreatedBy { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}
