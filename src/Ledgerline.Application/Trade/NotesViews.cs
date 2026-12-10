using System.Text.Json.Serialization;
using Ledgerline.Domain.GeneralLedger;

namespace Ledgerline.Application.Trade;

// The read-only data of credit / debit memos and return orders. Field names are the JSON field names of the API.

/// One memo: a draft (DraftNoteView) or posted (PostedNoteView). JSON is written by the actual type, with no type marker.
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
    /// Version: add 1 on every save; it is sent back when saving, and refused if someone else changed it first.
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
    /// Version: add 1 on every save; it is sent back when saving, and refused if someone else changed it first.
    public int Version { get; init; } = 1;
}

/// OrigLine: the line number on the original invoice (from 1, empty if none).
public sealed record ReturnOrderLineView(int LineNo, int ItemId, string? Item, decimal Qty, decimal UnitPrice, IReadOnlyList<string> Taxes,
    decimal QtyReturned, decimal QtyCredited, decimal OutstandingToReturn, decimal OutstandingToCredit, int? OrigIleNo, string? LotNo, string? SerialNo,
    string? Expiry, string? UnitOfMeasure, string? VariantCode, IReadOnlyList<ReturnFulfillmentView> ReceiptsOrShipments, int? OrigLine = null,
    decimal LineDiscountPct = 0);

public sealed record ReturnFulfillmentView(string DocNo, int LineNo, int IleNo, decimal Qty, decimal QtyCredited, decimal QtyUndone, decimal OpenToCredit);

/// The documents obtained after a return is posted.
public sealed record ReturnDocView(string No, string Kind, string Type, string Date, int Register, int EntriesCount);

public sealed record ReturnedNotCreditedView(string AsOf, IReadOnlyList<ReturnedNotCreditedLine> Lines, decimal TotalSalesReturnExpected, decimal TotalPurchaseReturnExpected);
public sealed record ReturnedNotCreditedLine(string Side, string DocNo, string DocType, string Date, string? Contact, string? Item, int ItemLedgerEntryNo,
    decimal QtyReturned, decimal QtyCredited, decimal QtyNotCredited, decimal ExpectedCostOpen);

/// The credit / debit memo page (read-only for the UI): company name, drafts, posted memos, party entries and reversed document numbers by document system id, parties, posted invoices,
/// purchase receipts / invoices that have an inbound quantity, detail accounts, items and tax codes that are not blocked, warehouses, default warehouse name, item charges, open invoice / debit-memo party entries, the name table.
public sealed record NotePageData(string CompanyName, IReadOnlyList<NoteDraft> Drafts, IReadOnlyList<GlDoc> Posted,
    IReadOnlyDictionary<int, CvEntry> Cv, IReadOnlyDictionary<int, string?> AppliesTo, IReadOnlyList<Contact> Contacts,
    IReadOnlyList<GlDoc> Invoices, IReadOnlyList<GlDoc> InboundDocs, IReadOnlyList<Account> PostingAccounts, IReadOnlyList<Item> Items,
    IReadOnlyList<Tax> Taxes, IReadOnlyList<Location> Locations, string? DefaultLocation, IReadOnlyList<ItemCharge> ItemCharges,
    IReadOnlyList<CvEntry> OpenEntries, Ledgerline.Application.Ledger.NamesView Names);

/// The totals obtained by trial-posting a memo draft (document currency): excluding tax, tax amount, total including tax; a foreign-currency document also gives the local-currency total including tax. Error = the reason posting would be refused (the amount is then only excluding tax).
/// Parallel: the total including tax and tax amount in each parallel currency (trial posting, by the parallel currency rate on the document; empty when the book has no parallel currency or it cannot be posted).
public sealed record NoteTotalsView(string? Error, decimal Net, decimal Tax, decimal Total, string Currency, decimal? TotalLcy, string BaseCurrency,
    IReadOnlyList<Ledgerline.Application.Ledger.DocParallelTotalView>? Parallel = null);

/// Reason codes: code, description.
public sealed record ReasonPick(string Code, string Description);

/// Posted sales / purchase invoices: number, direction (sales / purchase), party, date, currency (empty = local currency), warehouse.
public sealed record NoteInvoicePick(string No, string Side, string Contact, string Date, string? Currency, string? Location);

/// What the memo card needs to pick from (read-only for the UI): parties, warehouses, currencies, local currency, tax codes, reason codes, item charges, posted receipts / invoices that additional fees can be allocated to,
/// posted invoices (newest first), default posting date, default warehouse.
public sealed record NoteCardData(IReadOnlyList<PartyPick> Parties, IReadOnlyList<string> Locations, IReadOnlyList<string> Currencies, string BaseCurrency,
    IReadOnlyList<TaxPick> Taxes, IReadOnlyList<ReasonPick> ReasonCodes, IReadOnlyList<ItemChargePick> Charges, IReadOnlyList<InboundDocPick> InboundDocs,
    IReadOnlyList<NoteInvoicePick> Invoices, DateTime PostDate, string? DefaultLocation);

/// One line (an item line) selectable when copying from an invoice: line number (from 1), item, whether it is inventory, invoiced quantity, quantity that can still be credited / returned (the invoiced quantity for debit memos),
/// unit price, tax, lot, serial number, expiry date, unit, variant, original item entry number.
public sealed record InvoiceCopyLineView(int LineNo, int ItemId, string? Item, bool IsInventory, decimal Qty, decimal Open, decimal UnitPrice,
    IReadOnlyList<string> Taxes, string? Lot, string? Serial, string? Expiry, string? UnitOfMeasure, string? VariantCode, int OrigIleNo);

/// What the return order card needs to pick from (read-only for the UI): parties, warehouses, currencies, local currency, tax codes, reason codes, posted invoices, default posting date, default warehouse.
public sealed record ReturnCardData(IReadOnlyList<PartyPick> Parties, IReadOnlyList<string> Locations, IReadOnlyList<string> Currencies, string BaseCurrency,
    IReadOnlyList<TaxPick> Taxes, IReadOnlyList<ReasonPick> ReasonCodes, IReadOnlyList<NoteInvoicePick> Invoices, DateTime PostDate, string? DefaultLocation);

/// The return order page (read-only for the UI): company name, return orders, the cut-off date and rows of returned-not-invoiced, parties, posted documents, inventory items that are not blocked, warehouses, default warehouse name, the name table,
/// Item number by item system id.
public sealed record ReturnPageData(string CompanyName, IReadOnlyList<ReturnOrder> Orders, DateTime RncAsOf, List<RncRow> RncRows,
    IReadOnlyList<Contact> Contacts, IReadOnlyList<GlDoc> PostedDocs, IReadOnlyList<Item> InventoryItems, IReadOnlyList<Location> Locations,
    string DefaultLocation, Ledgerline.Application.Ledger.NamesView Names, IReadOnlyDictionary<int, string> ItemNos);
