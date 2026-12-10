using Ledgerline.Domain.GeneralLedger;
using Ledgerline.Domain.Reporting;

namespace Ledgerline.Application.Trade;

// The read-only data that the trade application layer hands to the UI and the API: copied out of the ledger while the lock is held, without the original objects of the ledger.
// Field names are the JSON field names of the API (camelCase); renaming them changes the API.

public sealed record OrderView(int Id, string No, string Type, string Contact, string Date, string Location, string? Currency, string? ExternalDocumentNo,
    decimal PrepaymentPercent, string Status, IReadOnlyList<OrderLineView> Lines, IReadOnlyList<string> PostedDocuments, string? Comment = null,
    string? ReasonCode = null, string? PaymentTerms = null, string? DueDate = null, string? VatDate = null, string? Dept = null, string? Project = null,
    string? DocumentDate = null, decimal? CurrencyRate = null, bool PricesIncludeTax = false, string? Salesperson = null,
    DocAddress? ShipTo = null, DocAddress? BillTo = null)
{
    /// Version: add 1 on every save; it is sent back when saving, and refused if someone else changed it first.
    public int Version { get; init; } = 1;
}
/// Item is the item name (empty on a draft line with no item picked yet); ItemId is the item system id (0 when not picked). DefaultTaxes = the taxes invoicing will use when none was picked on the line (the item's default tax, through the party's tax mapping).
public sealed record OrderLineView(int LineNo, string Item, decimal Qty, decimal Price, IReadOnlyList<string>? Taxes, decimal QtyDelivered, decimal QtyInvoiced,
    decimal PrepaidGross, decimal PrepaidDeducted, int ItemId = 0, string? Dept = null, string? Project = null, IReadOnlyList<string>? DefaultTaxes = null,
    decimal LineDiscountPct = 0);
/// One document posted from an order: number, type, date; CanUndo = a receipt / shipment still has a quantity that is not invoiced and can be undone.
public sealed record OrderDocView(string No, string Type, string Date, bool IsReceiptOrShipment, bool CanUndo);
/// The order page and invoice page (read-only for the UI): parties (by name), warehouses, currency codes, tax codes (not blocked), default warehouse, default posting date,
/// whether the "default ship / receive quantity" is blank (if so the ship / receive dialog defaults to 0).
public sealed record TradeDocPageData(IReadOnlyList<PartyPick> Parties, IReadOnlyList<string> Locations, IReadOnlyList<string> Currencies,
    IReadOnlyList<TaxPick> Taxes, string? DefaultLocation, DateTime PostDate, bool BlankQtyToShip, bool BlankQtyToReceive,
    IReadOnlyList<CodePick>? ReasonCodes = null, IReadOnlyList<CodePick>? PaymentTerms = null,
    IReadOnlyList<CodePick>? PaymentMethods = null, IReadOnlyList<CodePick>? ShipmentMethods = null, IReadOnlyList<CodePick>? ShippingAgents = null,
    IReadOnlyList<CodePick>? GenBusGroups = null, IReadOnlyList<PartyGroupPick>? CustomerGroups = null, IReadOnlyList<PartyGroupPick>? VendorGroups = null,
    IReadOnlyList<GenSetupPick>? GenSetups = null);
/// One row of the general posting setup (only what the invoice header needs): business group x product group -> sales account, purchase account (code name; empty = not filled in).
public sealed record GenSetupPick(string Bus, string Prod, string Sales, string Purchase);
/// For picking a customer / vendor posting group: code, description, receivable / payable account (code name), alternative groups.
public sealed record PartyGroupPick(string Code, string Description, string Account, IReadOnlyList<string> Alternatives);
/// For picking a party: name, whether customer / vendor, the currency on the card (empty = local currency), payment terms, default department / project (default dimensions);
/// the payment method and shipping method on the customer side / vendor side of the card, and the carrier on the customer side (empty = none).
public sealed record PartyPick(int Id, string Name, bool IsCustomer, bool IsVendor, string Currency, string PaymentTerms = "",
    string? Dept = null, string? Project = null,
    string CustPaymentMethod = "", string CustShipmentMethod = "", string CustShippingAgent = "",
    string VendPaymentMethod = "", string VendShipmentMethod = "",
    string GenBus = "", string? CustomerGroup = null, string? VendorGroup = null);
/// FullTax = full-amount tax (the whole amount is tax, and a tax base must be filled in).
public sealed record TaxPick(string Code, string Name, decimal Rate, bool FullTax = false);
/// For picking a code (reason code, payment terms): the code and description.
public sealed record CodePick(string Code, string Description);
/// What the additional fee lines of a purchase invoice need to pick from: item charges, posted purchase receipts / purchase invoices that additional fees can be allocated to, and the receipt entries for entry-by-entry allocation.
public sealed record InvoiceChargePageData(IReadOnlyList<ItemChargePick> Charges, IReadOnlyList<InboundDocPick> InboundDocs,
    IReadOnlyList<InboundEntryPick>? InboundEntries = null);
public sealed record ItemChargePick(string No, string Description);
/// Posted purchase receipts / purchase invoices that have an inbound quantity: number, type, vendor, date.
public sealed record InboundDocPick(string No, string Type, string Contact, string Date);
/// One purchase receipt item ledger entry (for entry-by-entry allocation of additional fees): entry number, document number, item, quantity, date.
public sealed record InboundEntryPick(int Entry, string DocNo, string Item, decimal Qty, string Date);
/// Posted receipt lines / shipment lines that are not invoiced yet (for bringing in from receipts / shipments): document number, which line, date, item, lot / serial number, how much is left uninvoiced, unit price.
public sealed record SourceLinePick(string DocNo, int LineNo, string Date, string Item, string? Track, decimal Open, decimal Price);
/// Document totals: worked out by the same algorithm as posting (trial posting). Currency empty = local currency; Net / Tax / Gross are in the document currency, *Lcy are in local currency;
/// Error not empty = it cannot be posted now (the reason), the tax amount and total including tax cannot be worked out, and only the total of line amounts excluding tax, LineNet, is given.
/// Parallel: the total including tax and tax amount in each parallel currency (by the parallel currency rate on the document, or by the rate table if not filled in; empty when the book has no parallel currency).
/// TaxByCategory: tax amounts separated by tax category (VAT / withholding tax / other taxes), in local currency, with the categories in enum order.
public sealed record DocTotalsView(string? Currency, decimal LineNet, decimal? Gross, decimal? GrossLcy, decimal? TaxLcy, decimal? NetLcy, string? Error,
    IReadOnlyList<Ledgerline.Application.Ledger.DocParallelTotalView>? Parallel = null, IReadOnlyList<DocTaxPartView>? TaxByCategory = null);
/// The tax amount of one tax category in the document totals (local currency): Category is the category name.
public sealed record DocTaxPartView(string Category, decimal AmountLcy);

/// The invoice print page (read-only for the UI): posted sales / purchase invoices, credit memos, debit memos. All amounts are positive.
/// Lines / Net / Taxes / Gross are in the document currency (Currency); Others are the totals of the same invoice converted into local currency and each parallel currency
/// (local currency taken from the G/L, parallel currencies taken from the parallel-currency amounts recorded on the party entries and tax entries at posting).
public sealed record InvoicePrintView(string No, string Title, string Company, DateTime Date, DateTime? DocumentDate, DateTime? DueDate,
    string ContactLabel, string ContactName, string ContactVatRegNo, string? BillTo, string ExtDocNo, string PaymentTerms,
    string Currency, int Decimals, bool PriceIncluded, IReadOnlyList<InvoicePrintLine> Lines,
    decimal Net, IReadOnlyList<InvoicePrintTax> Taxes, decimal Gross, IReadOnlyList<InvoicePrintTotal> Others);
public sealed record InvoicePrintLine(int LineNo, string No, string Desc, decimal Qty, string Unit, decimal Price, decimal DiscPct, decimal Amount);
/// The tax amount of one tax (by tax name) in the document currency.
public sealed record InvoicePrintTax(string Name, decimal Amount);
/// The totals in one currency: local currency (Parallel = false) or a parallel currency. Rate = how much of this currency 1 document currency is worth (obtained by dividing the totals including tax, for reference only).
public sealed record InvoicePrintTotal(string Currency, int Decimals, bool Parallel, decimal Net, decimal Tax, decimal Gross, decimal Rate);

/// Invoice draft: Side = sales / purchase, Type = Sales invoice / Purchase invoice, Status = Unposted / Posted; PostedDocument is the number of the invoice it posted.
/// PostsAsBill = only account lines (posts as an expense invoice / bill: by the party's payment terms, without a separate VAT date).
public sealed record InvoiceDraftView(int Id, string No, string Side, string Type, string Status, int ContactId, string? Contact, string Date,
    string? DueDate, string? Location, string? Currency, string? ExternalDocumentNo, string? Comment, string? PostedDocument, decimal TotalAmount,
    IReadOnlyList<InvoiceDraftLineView> Lines, string? ReasonCode = null, string? VatDate = null, string? PaymentTerms = null,
    string? Dept = null, string? Project = null, bool PostsAsBill = false, string? DocumentDate = null, decimal? CurrencyRate = null, bool PricesIncludeTax = false,
    string? Salesperson = null, DocAddress? ShipTo = null, DocAddress? BillTo = null, IReadOnlyDictionary<string, decimal>? ParallelRates = null,
    string? PaymentMethod = null, string? ShipmentMethod = null, string? ShippingAgent = null, string? PackageTrackingNo = null,
    decimal InvoiceDiscountPct = 0, decimal InvoiceDiscountAmount = 0, string? GenBus = null, string? PartyGroup = null)
{
    /// Version: add 1 on every save; it is sent back when saving, and refused if someone else changed it first.
    public int Version { get; init; } = 1;
}
/// One line of an invoice draft: LineType = Item / Account / Charge; the item (system id, name), account (code, "code name") or item charge number; tax code;
/// for an additional fee line the documents allocated to and the allocation method (empty if not picked), entry-by-entry allocation; the tax base of a full-amount tax; the source document number and line brought in from a receipt / shipment.
/// Deferral = the deferral template code picked on the line (empty = no deferral), DeferralStart / DeferralPeriods = the start date and number of periods changed on the line (empty = per template).
public sealed record InvoiceDraftLineView(int LineNo, string LineType, int ItemId, string? Item, string? Account, string? AccountLabel,
    string Description, decimal Qty, decimal UnitPrice, decimal Amount, IReadOnlyList<string> Taxes, string? Lot, string? Serial, string? Expiry,
    string? Dept, string? Project, string? Charge = null, IReadOnlyList<string>? AssignTo = null, ChargeAssignMethod? AssignMethod = null,
    decimal? VatBaseAmount = null, string? SourceDoc = null, int? SourceLine = null, IReadOnlyList<AssignReq>? Assignments = null,
    decimal LineDiscountPct = 0, string? Deferral = null, string? DeferralStart = null, int? DeferralPeriods = null);

public sealed record PriceView(int Id, string Type, string Item, string? Contact, string? Currency, decimal MinQty, decimal UnitPrice, string? StartDate, string? EndDate);
/// The price list page (read-only for the UI): price rows, parties (sorted by name), currencies, items by system id.
public sealed record PriceListPageData(List<PriceLine> Lines, List<Contact> Contacts, List<Currency> Currencies, IReadOnlyDictionary<int, Item> Items);
/// The documents obtained after posting: number, type, date.
public sealed record DocRefView(string No, string Type, string Date);
public sealed record CorrectView(DocRefView CreditMemo, DocReq NewInvoice);
public sealed record PrepaymentSetupView(string? SalesAccount, string? PurchaseAccount);

public static class TradeViews
{
    // A draft order may have no party or item picked yet (system id 0): the name is empty.
    public static OrderView Order(GlBook gl, TradeOrder o) => new OrderView(o.Id, o.No, o.Side.Text(), gl.M.ContactById(o.ContactId)?.Name ?? "", o.Date.ToString("yyyy-MM-dd"),
        gl.M.LocName(o.LocationId), o.Currency == "" ? null : o.Currency, o.ExtDocNo == "" ? null : o.ExtDocNo, o.PrepaymentPct, o.Status.Text(),
        o.Lines.Select(l => new OrderLineView(l.LineNo, gl.M.ItemById(l.ItemId)?.Name ?? "", l.Qty, l.Price,
            l.TaxIds?.Select(id => gl.M.Tax(id)!.Code).ToList(), l.QtyDelivered, l.QtyInvoiced, l.PrepaidGross, l.PrepaidDeducted, l.ItemId,
            l.Dept, l.Project, l.TaxIds == null ? OrderOps.DefaultTaxCodes(gl.M, o, l) : null, l.LineDiscountPct)).ToList(),
        o.PostedDocs.ToList(), o.Comment == "" ? null : o.Comment,
        o.ReasonCode, o.PaymentTerms, o.DueDate?.ToString("yyyy-MM-dd"), o.VatDate?.ToString("yyyy-MM-dd"), o.Dept, o.Project,
        o.DocumentDate?.ToString("yyyy-MM-dd"), o.CurrencyRate, o.PricesIncludeTax, o.Salesperson, o.ShipTo, o.BillTo) with { Version = o.Version };

    public static InvoiceDraftView InvoiceDraft(GlBook gl, InvoiceDraft d) => new InvoiceDraftView(d.Id, d.No, d.Side == OrderSide.Sales ? "sales" : "purchase",
        InvoiceDraftOps.InvoiceText(d.Side), d.Status.StatusText(), d.ContactId, gl.M.ContactById(d.ContactId)?.Name, d.Date.ToString("yyyy-MM-dd"),
        d.DueDate?.ToString("yyyy-MM-dd"), d.LocationId == 0 ? null : gl.M.LocName(d.LocationId), d.Currency == "" ? null : d.Currency,
        d.ExtDocNo == "" ? null : d.ExtDocNo, d.Comment == "" ? null : d.Comment, d.PostedDocNo == "" ? null : d.PostedDocNo, d.Lines.Sum(l => l.Amount),
        d.Lines.Select(l => new InvoiceDraftLineView(l.LineNo, l.LineType, l.ItemId, l.ItemId == 0 ? null : gl.M.ItemById(l.ItemId)?.Name,
            l.AccountId == 0 ? null : gl.M.Code(l.AccountId), l.AccountId == 0 ? null : gl.M.AccLabel(l.AccountId), l.Description, l.Qty, l.UnitPrice,
            l.Amount, l.TaxIds.Select(id => gl.M.Tax(id)?.Code).Where(x => x != null).Select(x => x!).ToList(), l.LotNo, l.SerialNo,
            l.Expiry?.ToString("yyyy-MM-dd"), l.Dept, l.Project, l.ChargeNo, l.AssignToDocs.ToList(),
            l.AssignMethod == ChargeAssignMethod.None ? null : l.AssignMethod, l.VatBaseAmount, l.SourceDocNo, l.SourceLineNo, l.Assignments.ToList(), l.LineDiscountPct,
            l.DeferralCode, l.DeferralStart?.ToString("yyyy-MM-dd"), l.DeferralPeriods)).ToList(),
        d.ReasonCode, d.VatDate?.ToString("yyyy-MM-dd"), d.PaymentTerms, d.Dept, d.Project, InvoiceDraftOps.PostsAsBill(d),
        d.DocumentDate?.ToString("yyyy-MM-dd"), d.CurrencyRate, d.PricesIncludeTax, d.Salesperson, d.ShipTo, d.BillTo,
        d.ParallelRates?.ToDictionary(kv => kv.Key, kv => kv.Value),
        d.PaymentMethod, d.ShipmentMethod, d.ShippingAgent, d.PackageTrackingNo,
        d.InvoiceDiscountPct, InvoiceDraftOps.InvoiceDiscountAmount(gl, d),
        // Posting groups: changed on the document, and if not changed = those on the party card (what the page drop-down shows is what posting will use).
        d.GenBus ?? gl.M.ContactById(d.ContactId)?.GenBus,
        d.PartyGroup ?? (gl.M.ContactById(d.ContactId) is { } pc ? d.Side == OrderSide.Sales ? pc.CustomerGroup : pc.VendorGroup : null)) with { Version = d.Version };

    /// The totals that posting a document will produce: trial posting (GlBook.DryRun, the same algorithm as posting), the total including tax from the party entry (document currency, local currency),
    /// the tax amount from the tax entries (local currency). When it cannot be posted only the total of line amounts and the reason are given.
    public static DocTotalsView Totals(GlBook gl, string? currency, decimal lineNet, Func<object?> post)
    {
        var p = gl.DryRunForTotals(L.T("Total"), post);
        var cur = string.IsNullOrEmpty(currency) ? null : currency;
        if (p.Error != null) return new DocTotalsView(cur, lineNet, null, null, null, null, p.Error);
        var cv = p.Cv.FirstOrDefault();
        decimal? gross = cv == null ? null : Math.Abs(cv.Amount), grossLcy = cv == null ? null : Math.Abs(cv.AmountLcy);
        var taxLcy = Math.Abs(p.Vat.Sum(v => v.Amount));
        var byCategory = p.Vat.GroupBy(v => gl.M.Tax(v.TaxId)?.Category ?? TaxCategory.Vat).OrderBy(g => g.Key)
            .Select(g => new DocTaxPartView(g.Key.Text(), Math.Abs(g.Sum(v => v.Amount)))).ToList();
        return new DocTotalsView(cur, lineNet, gross, grossLcy, taxLcy, grossLcy - taxLcy, null, ParallelTotals(gl, p), byCategory);
    }

    /// The parallel-currency totals from trial posting: the parallel-currency amount on the party entry (initial detail) is the total including tax, and on the tax entry it is the tax amount; both taken as positive.
    public static IReadOnlyList<Ledgerline.Application.Ledger.DocParallelTotalView>? ParallelTotals(GlBook gl, PostingPreview p) =>
        gl.M.ParallelCurrencies.Count == 0 ? null : gl.M.ParallelCurrencies.Select(pc => new Ledgerline.Application.Ledger.DocParallelTotalView(pc.Currency, pc.Decimals,
            Math.Abs(p.Dtl.Where(x => x.Type == DtlType.InitialEntry).Sum(x => x.Parallel?.GetValueOrDefault(pc.Slot) ?? 0)),
            Math.Abs(p.Vat.Sum(v => v.Par(VatAmountType.Amount, pc.Slot))))).ToList();
}
