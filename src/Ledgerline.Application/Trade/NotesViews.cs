using System.Text.Json.Serialization;
using Ledgerline.Domain.GeneralLedger;

namespace Ledgerline.Application.Trade;

// 贷项 / 借项通知单、退货订单的只读数据。字段名就是 API 的 JSON 字段名。

/// 一张通知单：草稿（DraftNoteView）或已过账（PostedNoteView）。JSON 按实际类型输出，不加类型标记。
[JsonDerivedType(typeof(DraftNoteView))]
[JsonDerivedType(typeof(PostedNoteView))]
public abstract record NoteView;

public sealed record DraftNoteView(int Id, string No, string Kind, string Type, string Side, string Status, string StatusText, bool IsDraft,
    int ContactId, string? Contact, string Date, string? Location, string? Currency, string? ExternalDocumentNo, string? AppliesToDocNo,
    string? ReasonCode, bool ExactCostReversing, string? PostedDocNo, decimal TotalAmount, IReadOnlyList<DraftNoteLineView> Lines,
    string? Dept = null, string? Project = null, string? VatDate = null, string? Comment = null, string? DueDate = null,
    string? DocumentDate = null, decimal? CurrencyRate = null, bool PricesIncludeTax = false, string? Salesperson = null,
    DocAddress? ShipTo = null, DocAddress? BillTo = null, IReadOnlyDictionary<string, decimal>? ParallelRates = null) : NoteView
{
    /// 版本：每保存一次加 1；保存时带回来，别人先改过就拒绝。
    public int Version { get; init; } = 1;
}

public sealed record DraftNoteLineView(int LineNo, string LineType, int? ItemId, string? Item, int? AccountId, string? Account, string? ChargeNo,
    string Description, decimal Qty, decimal UnitPrice, decimal Amount, IReadOnlyList<string> Taxes, string? LotNo, string? SerialNo, string? Expiry,
    string? UnitOfMeasure, string? VariantCode, IReadOnlyList<string> AssignToDocs, ChargeAssignMethod? AssignMethod, int? OrigLine, int? OrigIleNo,
    string? Dept, string? Project, decimal LineDiscountPct = 0);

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
    IReadOnlyList<string> PostedDocuments, IReadOnlyList<ReturnOrderLineView> Lines,
    string? Dept = null, string? Project = null, string? VatDate = null, string? Comment = null, bool Editable = false,
    string? DocumentDate = null, decimal? CurrencyRate = null, bool PricesIncludeTax = false, string? Salesperson = null,
    DocAddress? ShipTo = null, DocAddress? BillTo = null)
{
    /// 版本：每保存一次加 1；保存时带回来，别人先改过就拒绝。
    public int Version { get; init; } = 1;
}

/// OrigLine：原发票上的行号（从 1 起，没有为空）。
public sealed record ReturnOrderLineView(int LineNo, int ItemId, string? Item, decimal Qty, decimal UnitPrice, IReadOnlyList<string> Taxes,
    decimal QtyReturned, decimal QtyCredited, decimal OutstandingToReturn, decimal OutstandingToCredit, int? OrigIleNo, string? LotNo, string? SerialNo,
    string? Expiry, string? UnitOfMeasure, string? VariantCode, IReadOnlyList<ReturnFulfillmentView> ReceiptsOrShipments, int? OrigLine = null,
    decimal LineDiscountPct = 0);

public sealed record ReturnFulfillmentView(string DocNo, int LineNo, int IleNo, decimal Qty, decimal QtyCredited, decimal QtyUndone, decimal OpenToCredit);

/// 退货过账后得到的单据。
public sealed record ReturnDocView(string No, string Kind, string Type, string Date, int Register, int EntriesCount);

public sealed record ReturnedNotCreditedView(string AsOf, IReadOnlyList<ReturnedNotCreditedLine> Lines, decimal TotalSalesReturnExpected, decimal TotalPurchaseReturnExpected);
public sealed record ReturnedNotCreditedLine(string Side, string DocNo, string DocType, string Date, string? Contact, string? Item, int ItemLedgerEntryNo,
    decimal QtyReturned, decimal QtyCredited, decimal QtyNotCredited, decimal ExpectedCostOpen);

/// 贷项 / 借项通知单页（界面只读）：公司名、草稿、已过账通知单、按单据系统号的往来分录和冲的单据号、往来方、已过账发票、
/// 有入库数量的采购收货单 / 发票、明细科目、未冻结的商品和税种、仓库、默认仓库名、商品附加费、未结清的发票 / 借项往来分录、名称表。
public sealed record NotePageData(string CompanyName, IReadOnlyList<NoteDraft> Drafts, IReadOnlyList<GlDoc> Posted,
    IReadOnlyDictionary<int, CvEntry> Cv, IReadOnlyDictionary<int, string?> AppliesTo, IReadOnlyList<Contact> Contacts,
    IReadOnlyList<GlDoc> Invoices, IReadOnlyList<GlDoc> InboundDocs, IReadOnlyList<Account> PostingAccounts, IReadOnlyList<Item> Items,
    IReadOnlyList<Tax> Taxes, IReadOnlyList<Location> Locations, string? DefaultLocation, IReadOnlyList<ItemCharge> ItemCharges,
    IReadOnlyList<CvEntry> OpenEntries, Ledgerline.Application.Ledger.NamesView Names);

/// 通知单草稿试过账得出的合计（单据币种）：不含税、税额、含税合计；外币单据另给本位币含税合计。Error = 过账会被拒绝的原因（这时金额只有不含税）。
/// Parallel：每个平行币种的含税合计、税额（试过账，按单据上的平行币种汇率；账套没有平行币种或过不了账时为空）。
public sealed record NoteTotalsView(string? Error, decimal Net, decimal Tax, decimal Total, string Currency, decimal? TotalLcy, string BaseCurrency,
    IReadOnlyList<Ledgerline.Application.Ledger.DocParallelTotalView>? Parallel = null);

/// 原因代码：代码、说明。
public sealed record ReasonPick(string Code, string Description);

/// 已过账的销售 / 采购发票：单号、方向（sales / purchase）、往来方、日期、币种（空 = 本位币）、仓库。
public sealed record NoteInvoicePick(string No, string Side, string Contact, string Date, string? Currency, string? Location);

/// 通知单卡片要选的（界面只读）：往来方、仓库、币种、本位币、税种、原因代码、商品附加费、可分摊附加费的已过账收货单 / 发票、
/// 已过账发票（新的在前）、默认过账日期、默认仓库。
public sealed record NoteCardData(IReadOnlyList<PartyPick> Parties, IReadOnlyList<string> Locations, IReadOnlyList<string> Currencies, string BaseCurrency,
    IReadOnlyList<TaxPick> Taxes, IReadOnlyList<ReasonPick> ReasonCodes, IReadOnlyList<ItemChargePick> Charges, IReadOnlyList<InboundDocPick> InboundDocs,
    IReadOnlyList<NoteInvoicePick> Invoices, DateTime PostDate, string? DefaultLocation);

/// 从发票复制时可选的一行（商品行）：行号（从 1 起）、商品、是不是存货、开票数量、还能冲减 / 退的数量（借项通知单为开票数量）、
/// 单价、税、批号、序列号、到期日、单位、变体、原商品分录号。
public sealed record InvoiceCopyLineView(int LineNo, int ItemId, string? Item, bool IsInventory, decimal Qty, decimal Open, decimal UnitPrice,
    IReadOnlyList<string> Taxes, string? Lot, string? Serial, string? Expiry, string? UnitOfMeasure, string? VariantCode, int OrigIleNo);

/// 退货订单卡片要选的（界面只读）：往来方、仓库、币种、本位币、税种、原因代码、已过账发票、默认过账日期、默认仓库。
public sealed record ReturnCardData(IReadOnlyList<PartyPick> Parties, IReadOnlyList<string> Locations, IReadOnlyList<string> Currencies, string BaseCurrency,
    IReadOnlyList<TaxPick> Taxes, IReadOnlyList<ReasonPick> ReasonCodes, IReadOnlyList<NoteInvoicePick> Invoices, DateTime PostDate, string? DefaultLocation);

/// 退货订单页（界面只读）：公司名、退货订单、已退未开票的截止日期和行、往来方、已过账单据、未冻结的存货商品、仓库、默认仓库名、名称表、
/// 按商品系统号的商品编号。
public sealed record ReturnPageData(string CompanyName, IReadOnlyList<ReturnOrder> Orders, DateTime RncAsOf, List<RncRow> RncRows,
    IReadOnlyList<Contact> Contacts, IReadOnlyList<GlDoc> PostedDocs, IReadOnlyList<Item> InventoryItems, IReadOnlyList<Location> Locations,
    string DefaultLocation, Ledgerline.Application.Ledger.NamesView Names, IReadOnlyDictionary<int, string> ItemNos);
