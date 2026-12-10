using Ledgerline.Domain.Reporting;

namespace Ledgerline.Domain.GeneralLedger;

// Invoice draft (BC: Sales Invoice / Purchase Invoice before posting): the accountant enters an invoice, it is saved as a draft
// while typing (lines may still lack an item, account, quantity or price), edited, then posted. Posting goes through the
// existing invoice postings unchanged, so there stays one way to post an invoice:
//   item lines, additional fee lines -> GlOps.Post with a "sale" / "purchase" DocReq (the sales invoice / purchase invoice the API and MCP post);
//   account lines -> GlBook.PostBill with a BillReq (expense invoice / expense bill).
// A purchase invoice may mix item lines, additional fee lines and account lines: it then posts through GlOps.Post, its account lines posted as a purchase debit
// note's G/L account lines are; so does a purchase invoice whose account lines include a negative amount. A sales invoice keeps account lines on their own.
// Additional fee lines (BC: Charge (Item)) only on a purchase invoice: the existing charge posting (InventoryCostOps.ChargeLine) takes
// purchase invoices / purchase debit notes only, and assigns to posted purchase receipts / invoices, not to this invoice's own lines.
// The draft keeps its own number (SID- / PID-); the posted invoice gets its own number from the posting.

public enum InvoiceDraftStatus { Open, Posted }

/// Invoice draft: party, date, due date (empty = per the party's payment terms), warehouse, currency, external document no., remarks and lines.
public class InvoiceDraft
{
    /// Version: new = 1, add 1 on every save (for the concurrent-change check).
    public int Version { get; set; } = 1;
    public int Id { get; set; }
    public string No { get; set; } = "";
    public OrderSide Side { get; set; }
    /// 0 = no party picked yet.
    public int ContactId { get; set; }
    public DateTime Date { get; set; }
    /// Document date (empty = posting date): the due date and payment discount date count from it.
    public DateTime? DocumentDate { get; set; }
    public DateTime? DueDate { get; set; }
    /// Exchange rate typed on the draft (foreign currency only; null = the rate table's on the posting date).
    public decimal? CurrencyRate { get; set; }
    /// Parallel currency rates typed on the draft: currency -> 1 local currency = ? of that currency (null / a currency not there = the rate table's on the translation date).
    public Dictionary<string, decimal>? ParallelRates { get; set; }
    /// Prices including tax: the unit price / amount on a line include tax, and the tax is worked back out at posting (false = excluding tax).
    public bool PricesIncludeTax { get; set; }
    /// Salesperson / purchaser code (empty = none).
    public string? Salesperson { get; set; }
    /// Address snapshot: ship-to address / invoice address (purchases: ship-to address / vendor address).
    public DocAddress? ShipTo { get; set; }
    public DocAddress? BillTo { get; set; }
    public int LocationId { get; set; }
    /// Currency: blank = LCY.
    public string Currency { get; set; } = "";
    public string ExtDocNo { get; set; } = "";
    public string Comment { get; set; } = "";
    /// Reason code, VAT date (empty = posting date), payment terms (empty = the party card's), department, project (used at posting by lines that did not fill them in).
    public string? ReasonCode { get; set; }
    public DateTime? VatDate { get; set; }
    public string? PaymentTerms { get; set; }
    public string? Dept { get; set; }
    public string? Project { get; set; }
    /// Four items that BC invoices have, recorded on the document only and not affecting posting: payment method, shipment method, shipping agent (code, empty = none), tracking number.
    public string? PaymentMethod { get; set; }
    public string? ShipmentMethod { get; set; }
    public string? ShippingAgent { get; set; }
    public string? PackageTrackingNo { get; set; }
    /// Invoice discount % (BC: Invoice Discount %; 0 = none): applied once more after the line discount, only for item lines and additional fee lines, not account lines (BC's default).
    /// At posting it is merged into each line's discount % (see PostRequest), posting itself is not changed.
    public decimal InvoiceDiscountPct { get; set; }
    /// Gen. business posting group and customer / vendor posting group changed only for this invoice (null = the party card's).
    public string? GenBus { get; set; }
    public string? PartyGroup { get; set; }
    public InvoiceDraftStatus Status { get; set; }
    /// The invoice number it posted (empty while unposted).
    public string PostedDocNo { get; set; } = "";
    /// Corrected from: the posted invoice / bill this draft corrects (its posting first reverses it); null = an ordinary draft.
    public string? CorrectsDocNo { get; set; }
    public List<InvoiceDraftLine> Lines { get; set; } = new();
}

/// One line of an invoice draft: an item line (item, quantity, unit price), an additional fee line (item charge, quantity, unit price, allocation method, the receipts / invoices allocated to)
/// or an account line (the account the accountant picked, amount, may be negative); the tax is picked on the line by the accountant (not picked = no tax).
public class InvoiceDraftLine
{
    public int LineNo { get; set; }
    /// "Item" / "Account" / "Charge"
    public string LineType { get; set; } = "Item";
    public int ItemId { get; set; }
    public int AccountId { get; set; }
    /// The item charge no. of an additional fee line (empty if not picked).
    public string? ChargeNo { get; set; }
    /// The posted purchase receipt / purchase invoice numbers (picked by the accountant) the additional fee line is allocated to.
    public List<string> AssignToDocs { get; set; } = new();
    /// The allocation method of an additional fee line (None = not picked).
    public ChargeAssignMethod AssignMethod { get; set; }
    public string Description { get; set; } = "";
    public decimal Qty { get; set; }
    public decimal UnitPrice { get; set; }
    /// Line discount % (item lines, additional fee lines; 0 = none): Amount = quantity x unit price x (1 - discount %).
    public decimal LineDiscountPct { get; set; }
    public decimal Amount { get; set; }
    public List<int> TaxIds { get; set; } = new();
    public string? LotNo { get; set; }
    public string? SerialNo { get; set; }
    public DateTime? Expiry { get; set; }
    public string? Dept { get; set; }
    public string? Project { get; set; }
    /// Tax base of a full-amount tax line (empty = not given separately).
    public decimal? VatBaseAmount { get; set; }
    /// Item lines brought in from a posted purchase receipt (purchase invoice) / sales shipment (sales invoice): the source document number and its line number (empty = not brought in).
    public string? SourceDocNo { get; set; }
    public int? SourceLineNo { get; set; }
    /// "Entry-by-entry allocation" of an additional fee line: how much quantity goes to each inbound item ledger entry.
    public List<AssignReq> Assignments { get; set; } = new();
    /// Deferral: the deferral template code the accountant picked on the line (empty = no deferral), and the start date and number of periods changed on the line (empty = per template). At posting the whole deferral schedule is posted in one go.
    public string? DeferralCode { get; set; }
    public DateTime? DeferralStart { get; set; }
    public int? DeferralPeriods { get; set; }
}

public partial class BcMaster
{
    [System.Text.Json.Serialization.JsonConverter(typeof(Ledgerline.Domain.Tables.RowTableJson))]
    public Ledgerline.Domain.Tables.IInvoiceDraftTable InvoiceDrafts { get; set; } = new Ledgerline.Domain.Tables.MemInvoiceDraftTable();
}

/// SourceDoc / SourceLine: which line of a posted receipt / shipment it was brought in from; VatBaseAmount: tax base of a full-amount tax line; Assignments: entry-by-entry allocation of an additional fee.
/// Deferral: deferral template code (empty = no deferral); DeferralStart / DeferralPeriods: the start date and number of periods changed on the line (empty = per template).
public record InvoiceDraftLineReq(string? LineType = null, string? Item = null, string? Account = null, string? Description = null,
    decimal? Qty = null, decimal? UnitPrice = null, decimal? Amount = null, List<string>? Taxes = null,
    string? Lot = null, string? Serial = null, DateTime? Expiry = null, string? Dept = null, string? Project = null,
    string? Charge = null, List<string>? AssignTo = null, ChargeAssignMethod AssignMethod = ChargeAssignMethod.None,
    decimal? VatBaseAmount = null, string? SourceDoc = null, int? SourceLine = null, List<AssignReq>? Assignments = null,
    decimal? LineDiscountPct = null, string? Deferral = null, DateTime? DeferralStart = null, int? DeferralPeriods = null);

/// Save an invoice draft: Side = sales / purchase; the party and lines may be left empty and are checked at posting. PaymentTermsCode empty = the payment terms on the party card.
public record InvoiceDraftReq(string Side, string? Contact = null, DateTime? Date = null, DateTime? DueDate = null, string? Location = null,
    string? CurrencyCode = null, string? ExternalDocNo = null, string? Comment = null, List<InvoiceDraftLineReq>? Lines = null,
    string? ReasonCode = null, DateTime? VatDate = null, string? PaymentTermsCode = null, string? Dept = null, string? Project = null,
    DateTime? DocumentDate = null, decimal? CurrencyRate = null, bool? PricesIncludeTax = null, string? Salesperson = null,
    DocAddress? ShipTo = null, DocAddress? BillTo = null, Dictionary<string, decimal>? ParallelRates = null,
    string? PaymentMethodCode = null, string? ShipmentMethodCode = null, string? ShippingAgentCode = null, string? PackageTrackingNo = null,
    decimal? InvoiceDiscountPct = null, string? GenBus = null, string? PartyGroup = null, int? Version = null);

public static class InvoiceDraftOps
{
    /// The discount % a line posts with: the invoice discount applied after the line discount (item lines, additional fee lines). Without an invoice discount it is the line discount itself.
    public static decimal EffectiveDiscPct(InvoiceDraft d, InvoiceDraftLine l) =>
        d.InvoiceDiscountPct == 0 || l.LineType == "Account" ? l.LineDiscountPct
        : 100 - (100 - l.LineDiscountPct) * (100 - d.InvoiceDiscountPct) / 100;

    /// The amount taken off by the invoice discount (document currency): the difference of each item line and additional fee line before and after the invoice discount.
    public static decimal InvoiceDiscountAmount(GlBook gl, InvoiceDraft d) =>
        d.InvoiceDiscountPct == 0 ? 0 : d.Lines.Where(l => l.LineType != "Account")
            .Sum(l => l.Amount - GlBook.LineAmount(l.Qty, l.UnitPrice, EffectiveDiscPct(d, l), gl.DecimalsOf(d.Currency)));

    public static string InvoiceText(OrderSide s) => s == OrderSide.Sales ? L.T("Sales invoice") : L.T("Purchase invoice");
    public static string DraftPrefix(OrderSide s) => s == OrderSide.Sales ? "SID" : "PID";
    public static string StatusText(this InvoiceDraftStatus s) => s == InvoiceDraftStatus.Open ? L.T("Not posted") : L.T("Posted");

    static string Table(OrderSide s) => InvoiceText(s);

    static int NextNo(BcMaster m, OrderSide side)
    {
        return m.InvoiceDrafts.NextSeq(DraftPrefix(side), true);
    }

    public static InvoiceDraft Draft(BcMaster m, string no) =>
        m.InvoiceDrafts.ByNo(no, true)
        ?? throw new Ledgerline.Domain.Platform.NotFoundDomainException(L.T("Invoice draft not found: {0}", no));

    static InvoiceDraft OpenDraft(BcMaster m, string no)
    {
        var d = Draft(m, no);
        if (d.Status != InvoiceDraftStatus.Open) throw new ArgumentException(L.T("{0} is already posted", d.No));
        return d;
    }

    /// Save a draft: no empty = create, otherwise change this unposted draft. The party, item, account, quantity, unit price and amount may all be empty at first (the page saves as it is filled in);
    /// what is filled in must be recognizable (the party is of this side, the item is not blocked, the additional fee, account and tax code exist). Quantity and unit price may not be negative; the amount of an account line may be negative
    /// (for example moving an expense already recorded into item cost), which is checked by posting. An item line without a unit price takes the default price from the price list (as for credit memos);
    /// the account, tax code, allocation method of additional fees and the documents allocated to are never defaulted.
    public static InvoiceDraft SaveDraft(GlBook gl, string? no, InvoiceDraftReq r)
    {
        var m = gl.M;
        var side = OrderText.ParseSide(r.Side);
        InvoiceDraft? d = null;
        if (!string.IsNullOrWhiteSpace(no))
        {
            d = OpenDraft(m, no);
            DraftVersion.Check(d.Version, r.Version);
            if (d.Side != side) throw new ArgumentException(L.T("{0} is {1}", d.No, Table(d.Side)));
        }
        m.CheckCurrency(r.CurrencyCode, Table(side));
        Contact? c = null;
        if (!string.IsNullOrWhiteSpace(r.Contact))
        {
            c = GlOps.NamedContact(m.Contacts, r.Contact.Trim(), side == OrderSide.Sales ? L.T("Customer") : L.T("Vendor"));
            if (side == OrderSide.Sales && !c.IsCustomer) throw new ArgumentException(L.T("{0} is not a customer", c.Name));
            if (side == OrderSide.Purchase && !c.IsVendor) throw new ArgumentException(L.T("{0} is not a vendor", c.Name));
        }
        var contactId = c?.Id ?? 0;
        var currency = r.CurrencyCode ?? c?.Currency ?? "";
        if (currency != "") gl.Cur(currency);
        var date = (r.Date ?? gl.Today()).Date;
        var locationId = string.IsNullOrWhiteSpace(r.Location) ? m.DefaultLocationForNew : m.RequireLocationId(r.Location, L.T("{0} saved", Table(side))).Value;
        var decimals = gl.DecimalsOf(currency);
        var reason = string.IsNullOrWhiteSpace(r.ReasonCode) ? null : r.ReasonCode.Trim();
        if (reason != null && m.ReasonCodes.All(x => x.Code != reason)) throw new ArgumentException(L.T("Reason code not found: {0}", reason));
        var terms = string.IsNullOrWhiteSpace(r.PaymentTermsCode) ? null : r.PaymentTermsCode.Trim();
        if (terms != null) gl.Terms(terms);
        // Payment method, shipment method, shipping agent: what is filled in must be a code that exists in setup.
        static string? Pick<T>(string? code, IEnumerable<T> list, Func<T, string> key, string what)
        {
            if (string.IsNullOrWhiteSpace(code)) return null;
            var v = code.Trim();
            return list.Any(x => key(x) == v) ? v : throw new ArgumentException(L.T("{0} not found: {1}", what, v));
        }
        var payMethod = Pick(r.PaymentMethodCode, m.PaymentMethods, x => x.Code, L.T("Payment method"));
        var shipMethod = Pick(r.ShipmentMethodCode, m.ShipmentMethods, x => x.Code, L.T("Shipment method"));
        var agent = Pick(r.ShippingAgentCode, m.ShippingAgents, x => x.Code, L.T("Carrier"));
        if (r.InvoiceDiscountPct is < 0 or > 100) throw new ArgumentException(L.T("Invoice discount % must be between 0 and 100"));

        var lines = new List<InvoiceDraftLine>();
        foreach (var (l, n) in (r.Lines ?? []).Select((l, i) => (l, i + 1)))
        {
            var type = LineType(l);
            if (type == "Charge" && side == OrderSide.Sales) throw new ArgumentException(L.T("Line {0}: sales invoices cannot have item charge lines", n));
            if (l.Qty is < 0) throw new ArgumentException(L.T("Line {0}: quantity cannot be less than 0", n));
            if (l.UnitPrice is < 0) throw new ArgumentException(L.T("Line {0}: unit price cannot be less than 0", n));
            var taxIds = new List<int>();
            foreach (var code in (l.Taxes ?? []).Where(x => !string.IsNullOrWhiteSpace(x)))
            {
                var t = m.TaxByCode(code.Trim());
                if (t.Blocked) throw new ArgumentException(L.T("Tax {0} is frozen", t.Code));
                if (!taxIds.Contains(t.Id)) taxIds.Add(t.Id);
            }
            var line = new InvoiceDraftLine
            {
                LineNo = n, LineType = type, TaxIds = taxIds, Description = l.Description?.Trim() ?? "",
                Dept = string.IsNullOrWhiteSpace(l.Dept) ? null : l.Dept.Trim(),
                Project = string.IsNullOrWhiteSpace(l.Project) ? null : l.Project.Trim(),
                VatBaseAmount = l.VatBaseAmount
            };
            // Deferral: the template must exist; whether it can be deferred (inventory items, additional fees and full-amount tax lines cannot) is only checked at posting.
            (line.DeferralCode, line.DeferralStart, line.DeferralPeriods) = DeferralOps.LineChoice(m, l.Deferral, l.DeferralStart, l.DeferralPeriods, n);
            if (type == "Account")
            {
                line.AccountId = string.IsNullOrWhiteSpace(l.Account) ? 0 : m.AccByCode(l.Account.Trim());
                line.Qty = 1;
                line.Amount = l.Amount is decimal a ? Money.Round(a, decimals) : 0;
                line.UnitPrice = line.Amount;
            }
            else if (type == "Charge")
            {
                line.ChargeNo = string.IsNullOrWhiteSpace(l.Charge) ? null : m.Charge(l.Charge.Trim()).No;
                line.Qty = l.Qty ?? 0;
                line.UnitPrice = l.UnitPrice ?? 0;
                line.LineDiscountPct = GlBook.DiscPct(l.LineDiscountPct);
                line.Amount = GlBook.LineAmount(line.Qty, line.UnitPrice, line.LineDiscountPct, decimals);
                line.AssignToDocs = (l.AssignTo ?? []).Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x.Trim()).Distinct().ToList();
                line.AssignMethod = l.AssignMethod;
                if (l.AssignMethod == ChargeAssignMethod.Manual)
                {
                    foreach (var a in l.Assignments ?? [])
                    {
                        if (gl.Iles.Find(a.Entry) == null) throw new ArgumentException(L.T("Line {0}: no item ledger entry {1}", n, a.Entry));
                        if (a.Qty < 0) throw new ArgumentException(L.T("Line {0}: assigned quantity cannot be less than 0", n));
                    }
                    line.Assignments = (l.Assignments ?? []).Where(a => a.Qty != 0).ToList();
                    line.AssignToDocs = [];
                }
            }
            else if (!string.IsNullOrWhiteSpace(l.SourceDoc))
            {
                // Brought in from a receipt / shipment: the item and lot / serial follow the source line, and quantity, unit price, tax, description, department and project can be changed; how much is still not invoiced is checked at posting.
                var (src, srcLine) = SourceLine(gl, side, l.SourceDoc.Trim(), l.SourceLine ?? 1);
                line.SourceDocNo = src.No;
                line.SourceLineNo = l.SourceLine ?? 1;
                line.ItemId = srcLine.ItemId.Value;
                line.Qty = l.Qty ?? 0;
                line.UnitPrice = l.UnitPrice ?? srcLine.Price;
                line.LineDiscountPct = l.LineDiscountPct != null || l.UnitPrice != null ? GlBook.DiscPct(l.LineDiscountPct) : srcLine.LineDiscountPct;
                line.Amount = GlBook.LineAmount(line.Qty, line.UnitPrice, line.LineDiscountPct, decimals);
                line.LotNo = srcLine.LotNo; line.SerialNo = srcLine.SerialNo; line.Expiry = srcLine.Expiry;
            }
            else
            {
                var item = string.IsNullOrWhiteSpace(l.Item) ? null : GlOps.FindItem(m, l.Item.Trim());
                var old = d?.Lines.FirstOrDefault(x => x.LineNo == n && x.LineType == "Item");
                if (item != null && item.Blocked && old?.ItemId != item.Id) throw new ArgumentException(L.T("Item {0} is blocked", item.Name));
                line.ItemId = item?.Id ?? 0;
                line.Qty = l.Qty ?? 0;
                line.UnitPrice = l.UnitPrice
                    ?? (old != null && old.ItemId == line.ItemId && old.UnitPrice != 0 ? old.UnitPrice : DefaultPrice(gl, side, item, contactId, currency, line.Qty, date, GlBook.EnteredRate(r.CurrencyRate, currency)));
                line.LineDiscountPct = GlBook.DiscPct(l.LineDiscountPct);
                line.Amount = GlBook.LineAmount(line.Qty, line.UnitPrice, line.LineDiscountPct, decimals);
                line.LotNo = string.IsNullOrWhiteSpace(l.Lot) ? null : l.Lot.Trim();
                line.SerialNo = string.IsNullOrWhiteSpace(l.Serial) ? null : l.Serial.Trim();
                line.Expiry = l.Expiry;
            }
            lines.Add(line);
        }

        // Posting group: the same as on the card = not recorded (follow the card); when no party is picked yet it is recorded as it is and checked at posting. The alternative groups are checked only when the customer / vendor posting group is changed
        // (one already recorded no longer blocks it, so as not to make everything else on this draft unsavable). All is checked first before the draft is touched.
        string? gBus, gParty;
        if (m.ContactById(contactId) is { } pc)
        {
            (gBus, gParty) = GlOps.DocGroups(m, pc, side == OrderSide.Sales, r.GenBus, r.PartyGroup);
            if (gParty != d?.PartyGroup) GlOps.RequireAlternative(m, pc, side == OrderSide.Sales, gParty);
        }
        else { gBus = string.IsNullOrWhiteSpace(r.GenBus) ? null : r.GenBus.Trim(); gParty = string.IsNullOrWhiteSpace(r.PartyGroup) ? null : r.PartyGroup.Trim(); }

        Dictionary<string, string?>? before = null;
        if (d == null)
        {
            d = new InvoiceDraft { Id = m.NextId(), No = $"{DraftPrefix(side)}-{NextNo(m, side):000}", Side = side, Status = InvoiceDraftStatus.Open };
            m.InvoiceDrafts.Add(d);
        }
        else before = DraftLog.Snap(m, d);
        d.ContactId = contactId; d.Date = date; d.DueDate = r.DueDate?.Date; d.LocationId = locationId; d.Currency = currency;
        d.DocumentDate = GlBook.DocDate(r.DocumentDate, date);
        d.CurrencyRate = GlBook.EnteredRate(r.CurrencyRate, currency);
        d.ParallelRates = GlBook.ParallelRatesOf(m, r.ParallelRates);
        d.PricesIncludeTax = r.PricesIncludeTax == true;
        d.Salesperson = GlBook.PersonCode(m, r.Salesperson);
        d.ShipTo = GlBook.AddressText(r.ShipTo); d.BillTo = GlBook.AddressText(r.BillTo);
        d.ExtDocNo = r.ExternalDocNo?.Trim() ?? ""; d.Comment = r.Comment?.Trim() ?? "";
        d.ReasonCode = reason; d.VatDate = r.VatDate?.Date; d.PaymentTerms = terms;
        d.Dept = string.IsNullOrWhiteSpace(r.Dept) ? null : r.Dept.Trim();
        d.Project = string.IsNullOrWhiteSpace(r.Project) ? null : r.Project.Trim();
        d.PaymentMethod = payMethod; d.ShipmentMethod = shipMethod; d.ShippingAgent = agent;
        d.PackageTrackingNo = string.IsNullOrWhiteSpace(r.PackageTrackingNo) ? null : r.PackageTrackingNo.Trim();
        d.InvoiceDiscountPct = r.InvoiceDiscountPct ?? 0;
        (d.GenBus, d.PartyGroup) = (gBus, gParty);
        d.Lines = lines;
        if (before == null) DraftLog.Created(m, Table(side), d.No);
        else { d.Version++; DraftLog.Changed(m, Table(side), d.No, before, d); }
        return d;
    }

    /// The posted purchase receipt (purchase invoice) or sales shipment (sales invoice) a line is brought in from, and its line
    /// (1-based, as GlOps.Post's ReceiptLine / ShipmentLine count it).
    static (GlDoc Doc, GlLine Line) SourceLine(GlBook gl, OrderSide side, string no, int lineNo)
    {
        var kind = side == OrderSide.Purchase ? GlKind.PurchaseReceipt : GlKind.SalesShipment;
        var doc = gl.Doc(no);
        if (doc == null || !doc.Posted || doc.Kind != kind)
            throw new ArgumentException(L.T("{0} is not a posted {1}", no, (side == OrderSide.Purchase ? L.T("Purchase receipt note") : L.T("Sales shipment note"))));
        var line = doc.Lines.ElementAtOrDefault(lineNo - 1) ?? throw new ArgumentException(L.T("{0} has no line {1}", doc.No, lineNo));
        return (doc, line);
    }

    /// Posted receipt lines not yet invoiced (purchases) / shipment lines (sales): this party's, by document and line number; how much of each line is left not invoiced, minus the quantity already brought in by other unposted invoice drafts.
    public static List<(GlDoc Doc, int LineNo, GlLine Line, decimal Open)> OpenSourceLines(GlBook gl, OrderSide side, int contactId, string? exceptDraftNo)
    {
        var kind = side == OrderSide.Purchase ? GlKind.PurchaseReceipt : GlKind.SalesShipment;
        var invoiced = gl.InvoicedQtys();
        var taken = gl.M.InvoiceDrafts.OpenOfSide(side).Where(x => x.No != exceptDraftNo)
            .SelectMany(x => x.Lines).Where(x => x.SourceDocNo != null)
            .GroupBy(x => (x.SourceDocNo!, x.SourceLineNo ?? 1)).ToDictionary(g => g.Key, g => g.Sum(x => x.Qty));
        var list = new List<(GlDoc, int, GlLine, decimal)>();
        foreach (var doc in gl.Docs.Posted().Where(x => x.Kind == kind && x.ContactId.Value == contactId).OrderBy(x => x.Date).ThenBy(x => x.Id))
            for (var i = 0; i < doc.Lines.Count; i++)
            {
                var l = doc.Lines[i];
                if (l.IleNo == 0 || l.ItemId.Value == 0) continue;
                var open = Math.Abs(gl.Iles.Get(l.IleNo).Qty) - Math.Abs(invoiced.GetValueOrDefault(l.IleNo)) - taken.GetValueOrDefault((doc.No, i + 1));
                if (open > 0) list.Add((doc, i + 1, l, open));
            }
        return list;
    }

    /// Which route this draft takes at posting: true = expense invoice / expense bill (only account lines, PostBill), false = item invoice (GlOps.Post).
    public static bool PostsAsBill(InvoiceDraft d) =>
        !d.Lines.Any(l => l.LineType is "Item" or "Charge") && !(d.Side == OrderSide.Purchase && d.Lines.Any(l => l.LineType == "Account" && l.Amount < 0));

    static string LineType(InvoiceDraftLineReq l)
    {
        if (!string.IsNullOrWhiteSpace(l.LineType))
            return L.Norm(l.LineType.Trim().ToLowerInvariant()) switch
            {
                "item" or "Item" => "Item",
                "account" or "gl" or "g/l" or ("Account" or "Account (alias)") or "G/L account" => "Account",
                "charge" or "itemcharge" or "item-charge" or ("Additional fee" or "Item charge") or "Item charges" => "Charge",
                _ => throw new ArgumentException(L.T("Unknown line type: {0} (Item / Account / Charge)", l.LineType))
            };
        if (!string.IsNullOrWhiteSpace(l.Charge) && string.IsNullOrWhiteSpace(l.Item)) return "Charge";
        return !string.IsNullOrWhiteSpace(l.Account) && string.IsNullOrWhiteSpace(l.Item) ? "Account" : "Item";
    }

    /// The price an item line starts with when none is typed: the price list, else (sales) the item's price or
    /// (purchase) the last direct cost / standard cost, as the credit memo draft does; 0 when there is no item yet.
    /// Card prices and costs are in LCY: a foreign-currency draft gets them at its rate; with no rate yet the price is 0
    /// (the draft still saves; posting asks for the rate).
    static decimal DefaultPrice(GlBook gl, OrderSide side, Item? item, int contactId, string currency, decimal qty, DateTime date, decimal? rate)
    {
        if (item == null) return 0;
        var q = qty > 0 ? qty : 1;
        if (gl.PriceFor(side, item, contactId, currency, q, date) is decimal p) return p;
        try { return side == OrderSide.Sales ? gl.EffectivePriceIn(item, currency, date, rate) : gl.CardCostIn(item, currency, date, rate); }
        catch (ArgumentException) { return 0; }
    }

    public static InvoiceDraft DeleteDraft(BcMaster m, string no)
    {
        var d = OpenDraft(m, no);
        m.InvoiceDrafts.Remove(d);
        DraftLog.Deleted(m, Table(d.Side), d.No);
        return d;
    }

    /// What is checked before posting (not when saving a draft), and then the request used for posting is worked out:
    ///   Sales invoice: item lines -> sales invoice (DocReq, handed to GlOps.Post); all account lines -> expense invoice (BillReq, handed to GlBook.PostBill);
    ///     account lines mixed with item lines cannot post (a sales invoice does not take account lines on GlBook.Post).
    ///   Purchase invoice: with item lines / additional fee lines, or a negative account line -> purchase invoice (DocReq, handed to GlOps.Post, account lines posted like the account lines of a purchase debit note);
    ///     all account lines and all positive -> expense bill (BillReq, handed to GlBook.PostBill, as before).
    /// The allocation method of additional fee lines and the documents allocated to are handed to GlOps.Post as they are, and it checks them. Used for the approval check before posting and for posting itself.
    /// The account used for posting an account line: the one the accountant picked. A full-amount tax line (the tax on the line is a full-amount tax) does not pick another account - the whole line amount is tax, and posting only records to the tax's own account,
    /// the account on the line is not posted - then the tax's own account (the sales / purchase one) is used, only so that the posting request has an account. If there is none = 0.
    static int LineAccountId(BcMaster m, InvoiceDraft d, InvoiceDraftLine l)
    {
        if (l.AccountId != 0) return l.AccountId;
        var full = l.TaxIds.Select(id => m.Tax(id)).FirstOrDefault(t => t?.AmountType == TaxAmountType.FullTax);
        return full == null ? 0 : d.Side == OrderSide.Sales ? full.SalesAccountId : full.PurchaseAccountId;
    }

    public static (DocReq? Doc, BillReq? Bill) PostRequest(BcMaster m, string no)
    {
        var d = OpenDraft(m, no);
        var who = d.Side == OrderSide.Sales ? L.T("Customer") : L.T("Vendor");
        var c = m.ContactById(d.ContactId) ?? throw new ArgumentException(L.T("{0}: select {1}", d.No, who));
        if (d.Lines.Count == 0) throw new ArgumentException(L.T("{0} has no lines", d.No));
        var purchase = d.Side == OrderSide.Purchase;
        var items = d.Lines.Where(l => l.LineType is "Item" or "Charge").ToList();
        var accounts = d.Lines.Where(l => l.LineType == "Account").ToList();
        if (!purchase && items.Count > 0 && accounts.Count > 0)
            throw new ArgumentException(L.T("{0} has both account lines and item lines: account lines of a sales invoice need an invoice of their own", d.No));
        var ext = d.ExtDocNo == "" ? null : d.ExtDocNo;
        if (items.Count > 0 || purchase && accounts.Any(l => l.Amount < 0))
        {
            var lines = new List<LineReq>();
            foreach (var l in d.Lines)
            {
                List<string> Taxes() => l.TaxIds.Select(id => m.Tax(id)?.Code ?? throw new ArgumentException(L.T("Line {0}: the tax type no longer exists", l.LineNo))).ToList();
                if (l.LineType == "Account")
                {
                    // An account line on a purchase invoice (only purchases come here): the account the accountant picked, amount (may be negative), tax, department / project, description.
                    var accId = LineAccountId(m, d, l);
                    if (accId == 0) throw new ArgumentException(L.T("Line {0}: select an account", l.LineNo));
                    var code = m.Code(accId) ?? throw new ArgumentException(L.T("Line {0}: the account no longer exists", l.LineNo));
                    if (l.Amount == 0) throw new ArgumentException(L.T("Line {0}: amount cannot be 0", l.LineNo));
                    lines.Add(new LineReq(null, 1, l.Amount, null, code, 0, 0, l.Description == "" ? null : l.Description,
                        Dept: l.Dept, Project: l.Project, Taxes: Taxes(), VatBaseAmount: l.VatBaseAmount));
                    continue;
                }
                if (l.LineType == "Charge")
                {
                    if (d.Side == OrderSide.Sales) throw new ArgumentException(L.T("Line {0}: sales invoices cannot have item charge lines", l.LineNo));
                    if (string.IsNullOrEmpty(l.ChargeNo)) throw new ArgumentException(L.T("Line {0}: select an item charge", l.LineNo));
                    var manual = l.AssignMethod == ChargeAssignMethod.Manual;
                    if (manual && l.Assignments.Count == 0) throw new ArgumentException(L.T("Line {0} is assigned entry by entry: give an assigned quantity for every inbound entry", l.LineNo));
                    lines.Add(new LineReq(null, l.Qty, l.UnitPrice, null, null, 0, 0, l.Description == "" ? null : l.Description,
                        Dept: l.Dept, Project: l.Project, Taxes: Taxes(),
                        Charge: l.ChargeNo, AssignMethod: manual ? ChargeAssignMethod.None : l.AssignMethod,
                        AssignTo: manual || l.AssignToDocs.Count == 0 ? null : l.AssignToDocs.ToList(),
                        Assignments: manual ? l.Assignments.ToList() : null, LineDiscountPct: EffectiveDiscPct(d, l)));
                    continue;
                }
                var item = m.ItemById(l.ItemId) ?? throw new ArgumentException(L.T("Line {0}: select an item", l.LineNo));
                if (l.Qty <= 0) throw new ArgumentException(L.T("Line {0}: quantity of {1} must be greater than 0", l.LineNo, item.Name));
                if (l.UnitPrice <= 0) throw new ArgumentException(L.T("Line {0}: unit price of {1} must be greater than 0", l.LineNo, item.Name));
                if (l.SourceDocNo != null)
                {
                    // Invoicing from receipt / shipment lines: GlOps.Post refers to the source line (no more stock in / out), and how much is still not invoiced is checked by it.
                    var purchase2 = d.Side == OrderSide.Purchase;
                    if (purchase2 && l.VatBaseAmount != null) throw new ArgumentException(L.T("Line {0} was brought in from a receipt: a tax base cannot be entered separately", l.LineNo));
                    lines.Add(new LineReq(item.Name, l.Qty, l.UnitPrice, null, null, 0, 0, l.Description == "" ? null : l.Description,
                        Dept: l.Dept, Project: l.Project, Taxes: Taxes(),
                        ReceiptNo: purchase2 ? l.SourceDocNo : null, ReceiptLine: purchase2 ? l.SourceLineNo ?? 1 : null,
                        ShipmentNo: purchase2 ? null : l.SourceDocNo, ShipmentLine: purchase2 ? null : l.SourceLineNo ?? 1,
                        VatBaseAmount: l.VatBaseAmount, LineDiscountPct: EffectiveDiscPct(d, l)));
                    continue;
                }
                lines.Add(new LineReq(item.Name, l.Qty, l.UnitPrice, null, null, 0, 0, l.Description == "" ? null : l.Description,
                    Dept: l.Dept, Project: l.Project, Lot: l.LotNo, Serial: l.SerialNo, Expiry: l.Expiry, Taxes: Taxes(), VatBaseAmount: l.VatBaseAmount,
                    LineDiscountPct: EffectiveDiscPct(d, l)));
            }
            return (new DocReq(d.Side == OrderSide.Sales ? "sale" : "purchase", d.Date, c.Name, d.LocationId == 0 ? null : m.LocName(d.LocationId), null, lines,
                Dept: d.Dept, Project: d.Project, ReasonCode: d.ReasonCode, VatDate: d.VatDate, PaymentTermsCode: d.PaymentTerms,
                CurrencyCode: d.Currency, DueDate: d.DueDate, ExternalDocNo: ext, Comment: d.Comment == "" ? null : d.Comment,
                DocumentDate: d.DocumentDate, CurrencyRate: d.CurrencyRate, PricesIncludeTax: d.PricesIncludeTax, Salesperson: d.Salesperson, ShipTo: d.ShipTo, BillTo: d.BillTo,
                ParallelRates: d.ParallelRates, GenBus: d.GenBus, PartyGroup: d.PartyGroup), null);
        }
        if (d.InvoiceDiscountPct != 0)
            throw new ArgumentException(L.T("{0} has only account lines: the invoice discount applies only to item lines and item charge lines; remove the invoice discount", d.No));
        // An invoice with only account lines posts as an expense invoice / expense bill: it uses the payment terms on the party card and carries no VAT date (PostBill does not take these two).
        if (d.PaymentTerms != null && d.PaymentTerms != c.PaymentTerms)
            throw new ArgumentException(L.T("{0} has only account lines: this kind of invoice is posted with the payment terms on the {1} card ({2}); other payment terms cannot be chosen; to change the term, enter a due date", d.No, who, (c.PaymentTerms == "" ? L.T("None") : c.PaymentTerms)));
        if (d.VatDate != null && d.VatDate != d.Date)
            throw new ArgumentException(L.T("{0} has only account lines: the VAT date of this kind of invoice is the posting date and cannot be entered separately", d.No));
        var bill = new List<BillLineReq>();
        foreach (var l in accounts)
        {
            var accId = LineAccountId(m, d, l);
            if (accId == 0) throw new ArgumentException(L.T("Line {0}: select an account", l.LineNo));
            var code = m.Code(accId) ?? throw new ArgumentException(L.T("Line {0}: the account no longer exists", l.LineNo));
            if (l.Amount <= 0) throw new ArgumentException(L.T("Line {0}: amount has to be greater than 0", l.LineNo));
            if (d.PricesIncludeTax) GlBook.CheckIncludedTaxes(l.TaxIds.Select(id => m.Tax(id) ?? throw new ArgumentException(L.T("Line {0}: the tax type no longer exists", l.LineNo))));
            bill.Add(new BillLineReq(code, l.Amount,
                l.TaxIds.Select(id => m.Tax(id)?.Code ?? throw new ArgumentException(L.T("Line {0}: the tax type no longer exists", l.LineNo))).ToList(),
                l.Description == "" ? null : l.Description, l.Dept, l.Project, l.VatBaseAmount));
        }
        return (null, new BillReq(d.Side == OrderSide.Sales ? "customer" : "vendor", c.Name, d.Date, bill, "invoice",
            CurrencyCode: d.Currency, DueDate: d.DueDate, ExternalDocNo: ext, Dept: d.Dept, Project: d.Project, ReasonCode: d.ReasonCode,
            DocumentDate: d.DocumentDate, CurrencyRate: d.CurrencyRate, AmountsIncludeTax: d.PricesIncludeTax, Salesperson: d.Salesperson, ShipTo: d.ShipTo, BillTo: d.BillTo,
            ParallelRates: d.ParallelRates, PartyGroup: d.PartyGroup));
    }

    /// Post: item invoices go through GlOps.Post, expense invoices / bills through GlBook.PostBill (neither changed). asBill = which route the caller prepared (approval, audit);
    /// if the draft was changed to the other kind between the two, it is refused and must be posted again.
    public static InvoiceDraft PostDraft(GlBook gl, string no, bool asBill)
    {
        var m = gl.M;
        var d = OpenDraft(m, no);
        if (d.CorrectsDocNo is { } fix && !gl.InCorrection) return PostedDocOps.PostCorrection(gl, fix, () => PostDraft(gl, no, asBill));
        var (doc, bill) = PostRequest(m, no);
        if ((bill != null) != asBill) throw new ArgumentException(L.T("{0} was just changed; post again", d.No));
        var posted = PostWithDeferrals(gl, d, doc, bill);
        if (doc != null) posted.Origin = $"{Table(d.Side)} {d.No}";
        else if (d.Comment != "" && posted.Comment == "") posted.Comment = d.Comment;
        d.PostedDocNo = posted.No;
        d.Status = InvoiceDraftStatus.Posted;
        return d;
    }

    /// Post by the posting request (neither GlOps.Post / GlBook.PostBill is changed), then post in one go the whole deferral schedule of the lines of this draft that picked a deferral (GlBook.PostDeferrals);
    /// they succeed together or none is posted. Posting and the preview before posting both go through here, so the deferral entries can be seen in the preview.
    public static GlDoc PostWithDeferrals(GlBook gl, InvoiceDraft d, DocReq? doc, BillReq? bill) => gl.Atomic(() =>
    {
        var posted = doc != null ? GlOps.Post(gl, doc) : gl.PostBill(bill!);
        gl.PostDeferrals(posted, Table(d.Side), d.No, DeferralOps.ForInvoice(gl, d, posted));
        return posted;
    });
}
