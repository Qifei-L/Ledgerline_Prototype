using System.Text.Json.Serialization;
using Ledgerline.Core.Primitives;
using Ledgerline.Modules.Assets;

namespace Ledgerline.Modules.Journals;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum JournalAccountType
{
    GlAccount = 0,
    BankAccount = 1,
    Customer = 2,
    Vendor = 3,
    FixedAsset = 4
}

public sealed class JournalVoucher : IHasSystemId
{
    public Guid SystemId { get; set; }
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
    public JournalAccountType AccountType { get; set; } = JournalAccountType.GlAccount;
    public int? SubledgerAccountId { get; set; }
    public string? FaBookCode { get; set; }
    public FaPostingType? FaPostingType { get; set; }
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
