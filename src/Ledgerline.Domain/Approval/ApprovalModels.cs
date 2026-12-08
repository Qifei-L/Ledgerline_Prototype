using System.Text.Json.Serialization;

namespace Ledgerline.Domain.Approval;

/// Lifecycle status of an approval request or step entry.
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ApprovalStatus
{
    Open = 0,
    Pending = 1,
    Approved = 2,
    Rejected = 3,
    Cancelled = 4
}

/// Document categories governed by book-scoped approval workflows.
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ApprovalDocType
{
    SalesInvoice = 0,
    PurchaseInvoice = 1,
    PurchaseOrder = 2,
    SalesOrder = 3,
    VendorBill = 4,
    DirectPayment = 5,
    Voucher = 6,
    FixedAsset = 7,
    TransferOrder = 8,
    SalesCreditMemo = 9,
    PurchaseCreditMemo = 10,
    SalesDebitNote = 11,
    PurchaseDebitNote = 12,
    ReturnOrder = 13
}

/// Configurable approval workflow rule matching document type, amount bracket, and optional currency.
public sealed class ApprovalRule
{
    public int Id { get; set; }
    public int BookId { get; set; }
    public string Name { get; set; } = "";
    public ApprovalDocType DocType { get; set; }
    public decimal MinAmount { get; set; }
    public decimal? MaxAmount { get; set; }
    public string? Currency { get; set; }
    public int ApproverUserId { get; set; }
    public int? SubstituteUserId { get; set; }
    public int DueHours { get; set; } = 48;
    public int Sequence { get; set; } = 1;
    public bool Active { get; set; } = true;

    public bool Matches(ApprovalDocType docType, decimal amount, string? currency)
    {
        if (!Active || DocType != docType)
            return false;
        if (amount < MinAmount)
            return false;
        if (MaxAmount.HasValue && amount > MaxAmount.Value)
            return false;
        if (!string.IsNullOrWhiteSpace(Currency))
        {
            var reqCur = currency?.Trim() ?? "";
            if (!Currency.Trim().Equals(reqCur, StringComparison.OrdinalIgnoreCase))
                return false;
        }
        return true;
    }

    public ApprovalRule Clone() => new()
    {
        Id = Id,
        BookId = BookId,
        Name = Name,
        DocType = DocType,
        MinAmount = MinAmount,
        MaxAmount = MaxAmount,
        Currency = Currency,
        ApproverUserId = ApproverUserId,
        SubstituteUserId = SubstituteUserId,
        DueHours = DueHours,
        Sequence = Sequence,
        Active = Active
    };
}

/// Out-of-office approval delegation assigning a substitute approver for a date window.
public sealed class ApprovalDelegate
{
    public int Id { get; set; }
    public int BookId { get; set; }
    public int UserId { get; set; }
    public int SubstituteUserId { get; set; }
    public DateTime FromDate { get; set; }
    public DateTime ToDate { get; set; }
    public bool Active { get; set; } = true;

    public bool IsEffectiveOn(DateTime asOfUtc) =>
        Active && asOfUtc.Date >= FromDate.Date && asOfUtc.Date <= ToDate.Date;

    public ApprovalDelegate Clone() => new()
    {
        Id = Id,
        BookId = BookId,
        UserId = UserId,
        SubstituteUserId = SubstituteUserId,
        FromDate = FromDate,
        ToDate = ToDate,
        Active = Active
    };
}

/// One approval step within a multi-level approval request.
public sealed class ApprovalEntry
{
    public int Step { get; set; }
    public int RuleId { get; set; }
    public int ApproverUserId { get; set; }
    public int EffectiveApproverUserId { get; set; }
    public ApprovalStatus Status { get; set; } = ApprovalStatus.Open;
    public DateTime? DueAtUtc { get; set; }
    public DateTime? DecidedAtUtc { get; set; }
    public int? DecidedByUserId { get; set; }
    public string? Comment { get; set; }

    public ApprovalEntry Clone() => new()
    {
        Step = Step,
        RuleId = RuleId,
        ApproverUserId = ApproverUserId,
        EffectiveApproverUserId = EffectiveApproverUserId,
        Status = Status,
        DueAtUtc = DueAtUtc,
        DecidedAtUtc = DecidedAtUtc,
        DecidedByUserId = DecidedByUserId,
        Comment = Comment
    };
}

/// Submitted document approval workflow instance tracking overall state and step entries.
public sealed class ApprovalRequest
{
    public int Id { get; set; }
    public int BookId { get; set; }
    public ApprovalDocType DocType { get; set; }
    public string DocNo { get; set; } = "";
    public decimal Amount { get; set; }
    public string Currency { get; set; } = "CNY";
    public int RequesterUserId { get; set; }
    public ApprovalStatus Status { get; set; } = ApprovalStatus.Pending;
    public int CurrentStep { get; set; } = 1;
    public List<ApprovalEntry> Entries { get; set; } = [];
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? CompletedAtUtc { get; set; }
    public string? Comment { get; set; }

    public ApprovalRequest Clone() => new()
    {
        Id = Id,
        BookId = BookId,
        DocType = DocType,
        DocNo = DocNo,
        Amount = Amount,
        Currency = Currency,
        RequesterUserId = RequesterUserId,
        Status = Status,
        CurrentStep = CurrentStep,
        Entries = Entries.Select(e => e.Clone()).ToList(),
        CreatedAtUtc = CreatedAtUtc,
        CompletedAtUtc = CompletedAtUtc,
        Comment = Comment
    };
}

/// Storage port for approval rules, out-of-office delegates, and workflow requests.
public interface IApprovalStore
{
    // Rules
    IReadOnlyList<ApprovalRule> ListRules(int bookId);
    ApprovalRule? FindRuleById(int id);
    ApprovalRule AddRule(ApprovalRule rule);
    ApprovalRule UpdateRule(ApprovalRule rule);
    bool DeleteRule(int bookId, int id);

    // Delegates
    IReadOnlyList<ApprovalDelegate> ListDelegates(int bookId);
    ApprovalDelegate? FindDelegateById(int id);
    ApprovalDelegate AddDelegate(ApprovalDelegate approvalDelegate);
    bool DeleteDelegate(int bookId, int id);

    // Requests
    IReadOnlyList<ApprovalRequest> ListRequests(int bookId, ApprovalStatus? status = null);
    ApprovalRequest? FindRequestById(int id);
    ApprovalRequest? FindActiveRequest(int bookId, ApprovalDocType docType, string docNo);
    ApprovalRequest AddRequest(ApprovalRequest request);
    ApprovalRequest UpdateRequest(ApprovalRequest request);
}
