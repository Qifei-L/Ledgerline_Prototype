using System.Text.Json.Serialization;
using Ledgerline.Core.Primitives;

namespace Ledgerline.Modules.Approval;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ApprovalStatus
{
    Open = 0,
    Pending = 1,
    Approved = 2,
    Rejected = 3,
    Cancelled = 4
}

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
    ReturnOrder = 13,
    PurchaseRequisition = 14
}

public sealed class ApprovalRule : IHasSystemId
{
    public int Id { get; set; }
    public Guid SystemId { get; set; }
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
    public int Version { get; set; } = 1;

    public bool Matches(ApprovalDocType docType, decimal amount, string? currency)
    {
        if (!Active || DocType != docType) return false;
        if (amount < MinAmount) return false;
        if (MaxAmount.HasValue && amount > MaxAmount.Value) return false;
        if (!string.IsNullOrWhiteSpace(Currency))
        {
            var reqCur = currency?.Trim() ?? "";
            if (!Currency.Trim().Equals(reqCur, StringComparison.OrdinalIgnoreCase))
                return false;
        }
        return true;
    }
}

public sealed class ApprovalDelegate : IHasSystemId
{
    public int Id { get; set; }
    public Guid SystemId { get; set; }
    public int UserId { get; set; }
    public int SubstituteUserId { get; set; }
    public DateOnly FromDate { get; set; }
    public DateOnly ToDate { get; set; }
    public bool Active { get; set; } = true;

    public bool IsEffectiveOn(DateOnly asOfDate) =>
        Active && asOfDate >= FromDate && asOfDate <= ToDate;
}

public sealed class ApprovalRequest : IHasSystemId
{
    public int Id { get; set; }
    public Guid SystemId { get; set; }
    public ApprovalDocType DocType { get; set; }
    public Guid? DocumentSystemId { get; set; }
    public string DocNo { get; set; } = "";
    public decimal Amount { get; set; }
    public string Currency { get; set; } = "USD";
    public int RequesterUserId { get; set; }
    public ApprovalStatus Status { get; set; } = ApprovalStatus.Pending;
    public int CurrentStep { get; set; } = 1;
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? CompletedAtUtc { get; set; }
    public string? Comment { get; set; }
    public int Version { get; set; } = 1;

    public List<ApprovalEntry> Entries { get; set; } = [];
}

public sealed class ApprovalEntry
{
    public int Id { get; set; }
    public int RequestId { get; set; }
    public int Step { get; set; }
    public int RuleId { get; set; }
    public int ApproverUserId { get; set; }
    public int EffectiveApproverUserId { get; set; }
    public ApprovalStatus Status { get; set; } = ApprovalStatus.Open;
    public DateTime? DueAtUtc { get; set; }
    public DateTime? DecidedAtUtc { get; set; }
    public int? DecidedByUserId { get; set; }
    public string? Comment { get; set; }

    public ApprovalRequest Request { get; set; } = null!;
}
