using System.Text.Json.Serialization;
using Ledgerline.Prototypes.GeneralLedger;

namespace Ledgerline.Application.Trade;

// 贷项 / 借项通知单、退货订单的只读数据。字段名就是 API 的 JSON 字段名。

/// 一张通知单：草稿（DraftNoteView）或已过账（PostedNoteView）。JSON 按实际类型输出，不加类型标记。
[JsonDerivedType(typeof(DraftNoteView))]
[JsonDerivedType(typeof(PostedNoteView))]
public abstract record NoteView;

public sealed record DraftNoteView(int Id, string No, string Kind, string Type, string Side, string Status, string StatusText, bool IsDraft,
    int ContactId, string? Contact, string Date, string? Location, string? Currency, string? ExternalDocumentNo, string? AppliesToDocNo,
    string? ReasonCode, bool ExactCostReversing, string? PostedDocNo, decimal TotalAmount, IReadOnlyList<DraftNoteLineView> Lines) : NoteView;

public sealed record DraftNoteLineView(int LineNo, string LineType, int? ItemId, string? Item, int? AccountId, string? Account, string? ChargeNo,
    string Description, decimal Qty, decimal UnitPrice, decimal Amount, IReadOnlyList<string> Taxes, string? LotNo, string? SerialNo, string? Expiry,
    string? UnitOfMeasure, string? VariantCode, IReadOnlyList<string> AssignToDocs, ChargeAssignMethod? AssignMethod, int? OrigLine, int? OrigIleNo,
    string? Dept, string? Project);

public sealed record PostedNoteView(int Id, string No, string? DraftNo, string Kind, string Type, string Side, string Status, string StatusText, bool IsDraft,
    int ContactId, string? Contact, string Date, string? DueDate, string? Location, string? Currency, decimal? CurrencyRate, string? ExternalDocumentNo,
    string? AppliesToDocNo, string? ReasonCode, string? Origin, int Register, decimal TotalAmount, decimal? TotalAmountLcy, bool? Open,
    decimal? RemainingAmount, decimal? RemainingAmountLcy, int? CvEntryNo, string? CvDocType,
    IReadOnlyList<PostedNoteLineView> Lines, IReadOnlyList<NoteGlEntryView> Entries, IReadOnlyList<NoteVatEntryView> VatEntries) : NoteView;

public sealed record PostedNoteLineView(int LineNo, string LineType, string? Item, string? Account, string? ChargeNo, string Description,
    decimal Qty, decimal UnitPrice, decimal NetAmount, IReadOnlyList<string> Taxes, string? LotNo, string? SerialNo, string? Expiry,
    string? UnitOfMeasure, string? VariantCode, int? ReturnReceiptIleNo, int? ReturnShipmentIleNo, IReadOnlyList<ChargeAssignmentView>? Assignments);

public sealed record ChargeAssignmentView(int ItemLedgerEntryNo, string Doc, string? Item, decimal QtyToAssign, decimal AmountToAssign);
public sealed record NoteGlEntryView(int No, string Date, string Doc, string Account, decimal Debit, decimal Credit, string Memo, string Source);
public sealed record NoteVatEntryView(int No, string Type, string TaxCode, decimal Base, decimal Amount, decimal NonDeductible, string Account);

public sealed record CreditMemoAppliedView(int ApplicationNo, string DocumentNo, int EntryNo, bool Open, decimal RemainingAmount, decimal RemainingAmountLcy);

public sealed record ReturnOrderView(int Id, string No, string Side, string Type, int ContactId, string? Contact, string Date, string Location,
    string? Currency, string? ExternalDocumentNo, string? OrigInvoiceNo, string? ReasonCode, bool ExactCostReversing, string Status, string StatusText,
    IReadOnlyList<string> PostedDocuments, IReadOnlyList<ReturnOrderLineView> Lines);

public sealed record ReturnOrderLineView(int LineNo, int ItemId, string? Item, decimal Qty, decimal UnitPrice, IReadOnlyList<string> Taxes,
    decimal QtyReturned, decimal QtyCredited, decimal OutstandingToReturn, decimal OutstandingToCredit, int? OrigIleNo, string? LotNo, string? SerialNo,
    string? Expiry, string? UnitOfMeasure, string? VariantCode, IReadOnlyList<ReturnFulfillmentView> ReceiptsOrShipments);

public sealed record ReturnFulfillmentView(string DocNo, int LineNo, int IleNo, decimal Qty, decimal QtyCredited, decimal QtyUndone, decimal OpenToCredit);

/// 退货过账后得到的单据。
public sealed record ReturnDocView(string No, string Kind, string Type, string Date, int Register, int EntriesCount);

public sealed record ReturnedNotCreditedView(string AsOf, IReadOnlyList<ReturnedNotCreditedLine> Lines, decimal TotalSalesReturnExpected, decimal TotalPurchaseReturnExpected);
public sealed record ReturnedNotCreditedLine(string Side, string DocNo, string DocType, string Date, string? Contact, string? Item, int ItemLedgerEntryNo,
    decimal QtyReturned, decimal QtyCredited, decimal QtyNotCredited, decimal ExpectedCostOpen);
