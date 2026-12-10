using System.Text.Json;
using System.Text.Json.Serialization;
using Ledgerline.Domain.Platform;
using Ledgerline.Domain.Reporting;

namespace Ledgerline.Domain.GeneralLedger;

// Credit Memos (Sales & Purchase), strictly symmetric Debit Notes (Sales & Purchase),
// and Sales & Purchase Return Orders (SRO -> SRR -> SCM, PRO -> PRS -> PCM) with full/partial Undo.
// Every posting flows through GlBook.Post (Atomic + VerifyRegisterBalanced + TaxEngine + CvLedger).

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum NoteDocKind
{
    SalesCreditMemo,
    PurchaseCreditMemo,
    SalesDebitNote,
    PurchaseDebitNote
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum NoteStatus
{
    Draft,
    Posted,
    Cancelled
}

public static class NoteText
{
    public static string Text(this NoteDocKind k) => k switch
    {
        NoteDocKind.SalesCreditMemo => L.T("Sales credit memo"),
        NoteDocKind.PurchaseCreditMemo => L.T("Purchase credit memo"),
        NoteDocKind.SalesDebitNote => L.T("Sales debit memo"),
        NoteDocKind.PurchaseDebitNote => L.T("Purchase debit memo"),
        _ => "?"
    };

    public static string DraftPrefix(this NoteDocKind k) => k switch
    {
        NoteDocKind.SalesCreditMemo => "SCMD",
        NoteDocKind.PurchaseCreditMemo => "PCMD",
        NoteDocKind.SalesDebitNote => "SDND",
        NoteDocKind.PurchaseDebitNote => "PDND",
        _ => "ND"
    };

    public static GlKind ToGlKind(this NoteDocKind k) => k switch
    {
        NoteDocKind.SalesCreditMemo => GlKind.SalesCreditMemo,
        NoteDocKind.PurchaseCreditMemo => GlKind.PurchaseCreditMemo,
        NoteDocKind.SalesDebitNote => GlKind.SalesDebitNote,
        NoteDocKind.PurchaseDebitNote => GlKind.PurchaseDebitNote,
        _ => throw new ArgumentOutOfRangeException(nameof(k), k, null)
    };

    public static bool IsSales(this NoteDocKind k) => k is NoteDocKind.SalesCreditMemo or NoteDocKind.SalesDebitNote;
    public static bool IsDebitNote(this NoteDocKind k) => k is NoteDocKind.SalesDebitNote or NoteDocKind.PurchaseDebitNote;

    public static string Text(this NoteStatus s) => s switch
    {
        NoteStatus.Draft => L.T("Draft"),
        NoteStatus.Posted => L.T("Posted"),
        NoteStatus.Cancelled => L.T("Cancelled"),
        _ => "?"
    };

    public static NoteDocKind ParseCreditSide(string? s) => L.Norm(s?.Trim().ToLowerInvariant()) switch
    {
        "sales" or "sale" or "customer" or "Sales" => NoteDocKind.SalesCreditMemo,
        "purchase" or "vendor" or "Purchases" => NoteDocKind.PurchaseCreditMemo,
        _ => throw new ValidationDomainException(L.T("Unknown credit memo direction: {0} (sales / purchase)", s))
    };

    public static NoteDocKind ParseDebitSide(string? s) => L.Norm(s?.Trim().ToLowerInvariant()) switch
    {
        "sales" or "sale" or "customer" or "Sales" => NoteDocKind.SalesDebitNote,
        "purchase" or "vendor" or "Purchases" => NoteDocKind.PurchaseDebitNote,
        _ => throw new ValidationDomainException(L.T("Unknown debit memo direction: {0} (sales / purchase)", s))
    };
}

public class NoteDraft
{
    /// Version: new = 1, add 1 on every save (for the concurrent-change check).
    public int Version { get; set; } = 1;
    public int Id { get; set; }
    public string No { get; set; } = "";
    public NoteDocKind Kind { get; set; }
    public ContactId ContactId { get; set; }
    public DateTime Date { get; set; }
    /// Document date (empty = posting date): the due date of a debit memo counts from it.
    public DateTime? DocumentDate { get; set; }
    public LocationId LocationId { get; set; }
    public string Currency { get; set; } = "";
    /// Exchange rate (foreign currency only; empty = the rate table's on the posting date).
    public decimal? CurrencyRate { get; set; }
    /// Parallel currency rates: currency -> 1 local currency = ? of that currency (null / a currency not there = the rate table's on the translation date).
    public Dictionary<string, decimal>? ParallelRates { get; set; }
    /// Prices including tax (the tax is worked back out at posting; false = excluding tax).
    public bool PricesIncludeTax { get; set; }
    /// Salesperson / purchaser code (empty = none).
    public string? Salesperson { get; set; }
    /// Address snapshot: ship-to address / invoice address (purchases: ship-to address / vendor address).
    public DocAddress? ShipTo { get; set; }
    public DocAddress? BillTo { get; set; }
    public string ExtDocNo { get; set; } = "";
    public string AppliesToDocNo { get; set; } = "";
    public string ReasonCode { get; set; } = "";
    public bool ExactCostReversing { get; set; } = true;
    /// Department / project on the document (overriding the default), VAT date (empty = posting date), remarks: carried onto the documents at posting.
    public string? Dept { get; set; }
    public string? Project { get; set; }
    public DateTime? VatDate { get; set; }
    public string Comment { get; set; } = "";
    /// Due date (only for debit memos; empty = worked out from the party's payment terms).
    public DateTime? DueDate { get; set; }
    public NoteStatus Status { get; set; } = NoteStatus.Draft;
    public string PostedDocNo { get; set; } = "";
    /// Corrected from: the posted note this draft corrects (posting it reverses that note first, in the same write).
    public string? CorrectsDocNo { get; set; }
    public List<NoteDraftLine> Lines { get; set; } = new();
}

public class NoteDraftLine
{
    public int LineNo { get; set; }
    /// "Item" / "Account" / "Charge"
    public string LineType { get; set; } = "Item";
    public int ItemId { get; set; }
    public int AccountId { get; set; }
    public string? ChargeNo { get; set; }
    public string Description { get; set; } = "";
    public decimal Qty { get; set; } = 1m;
    public decimal UnitPrice { get; set; }
    /// Line discount % (item lines, additional fee lines; 0 = none).
    public decimal LineDiscountPct { get; set; }
    public decimal Amount { get; set; }
    public List<int> TaxIds { get; set; } = new();
    public string? LotNo { get; set; }
    public string? SerialNo { get; set; }
    public DateTime? Expiry { get; set; }
    public string? UnitOfMeasure { get; set; }
    public string? VariantCode { get; set; }
    public List<string> AssignToDocs { get; set; } = new();
    public ChargeAssignMethod AssignMethod { get; set; }
    public int OrigLine { get; set; } = -1;
    public int OrigIleNo { get; set; }
    public string? Dept { get; set; }
    public string? Project { get; set; }
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ReturnOrderSide
{
    SalesReturn,
    PurchaseReturn
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ReturnOrderStatus
{
    Open,
    Completed
}

public static class ReturnOrderText
{
    public static string Text(this ReturnOrderSide s) => s == ReturnOrderSide.SalesReturn ? L.T("Sales return order") : L.T("Purchase return order");
    public static string Prefix(this ReturnOrderSide s) => s == ReturnOrderSide.SalesReturn ? "SRO" : "PRO";
    public static string Text(this ReturnOrderStatus s) => s == ReturnOrderStatus.Open ? L.T("Incomplete") : L.T("Completed");

    public static ReturnOrderSide ParseSide(string? s) => L.Norm(s?.Trim().ToLowerInvariant()) switch
    {
        "sales" or "sale" or "sales-return" or "salesreturn" or "Sales" or "Sales return" => ReturnOrderSide.SalesReturn,
        "purchase" or "purchase-return" or "purchasereturn" or "Purchases" or "Purchase return" => ReturnOrderSide.PurchaseReturn,
        _ => throw new ValidationDomainException(L.T("Unknown return order direction: {0} (sales / purchase)", s))
    };
}

public class ReturnFulfillmentRef
{
    public string DocNo { get; set; } = "";
    /// 1-based line number on the SRR / PRS document.
    public int LineNo { get; set; }
    public int IleNo { get; set; }
    public decimal Qty { get; set; }
    public decimal QtyCredited { get; set; }
    public decimal QtyUndone { get; set; }
    [JsonIgnore] public decimal OpenToCredit => Qty - QtyUndone - QtyCredited;
    [JsonIgnore] public decimal OpenToUndo => Qty - QtyUndone - QtyCredited;
}

public class ReturnOrderLine
{
    public int LineNo { get; set; }
    public int ItemId { get; set; }
    public decimal Qty { get; set; }
    public decimal UnitPrice { get; set; }
    /// Line discount % (0 = none).
    public decimal LineDiscountPct { get; set; }
    public List<int> TaxIds { get; set; } = new();
    public decimal QtyReturned { get; set; }
    public decimal QtyCredited { get; set; }
    public int OrigIleNo { get; set; }
    public int OrigLine { get; set; } = -1;
    public string? LotNo { get; set; }
    public string? SerialNo { get; set; }
    public DateTime? Expiry { get; set; }
    public string? UnitOfMeasure { get; set; }
    public string? VariantCode { get; set; }
    public List<ReturnFulfillmentRef> ReceiptsOrShipments { get; set; } = new();
    [JsonIgnore] public decimal OutstandingToReturn => Qty - QtyReturned;
    [JsonIgnore] public decimal OutstandingToCredit => QtyReturned - QtyCredited;
}

public class ReturnOrder
{
    /// Version: new = 1, add 1 on every save (for the concurrent-change check).
    public int Version { get; set; } = 1;
    public int Id { get; set; }
    public string No { get; set; } = "";
    public ReturnOrderSide Side { get; set; }
    public ContactId ContactId { get; set; }
    public DateTime Date { get; set; }
    /// Document date (empty = posting date): carried by the documents posted by receipt / shipment / credit memo.
    public DateTime? DocumentDate { get; set; }
    public LocationId LocationId { get; set; }
    public string Currency { get; set; } = "";
    /// Exchange rate (foreign currency only; empty = the rate table's on each posting date).
    public decimal? CurrencyRate { get; set; }
    /// Prices including tax (the tax is worked back out when the credit memo posts; false = excluding tax).
    public bool PricesIncludeTax { get; set; }
    /// Salesperson / purchaser code (empty = none): the documents of the receipt / shipment / credit memo all carry it.
    public string? Salesperson { get; set; }
    /// Address snapshot: ship-to address / invoice address (purchases: ship-to address / vendor address); the documents of the receipt / shipment / credit memo all carry it.
    public DocAddress? ShipTo { get; set; }
    public DocAddress? BillTo { get; set; }
    public string ExtDocNo { get; set; } = "";
    public string OrigInvoiceNo { get; set; } = "";
    public string ReasonCode { get; set; } = "";
    public bool ExactCostReversing { get; set; } = true;
    /// Department / project, VAT date (only for the credit memo issued), remarks on the document: carried onto the documents when posting receipt / shipment / credit memo.
    public string? Dept { get; set; }
    public string? Project { get; set; }
    public DateTime? VatDate { get; set; }
    public string Comment { get; set; } = "";
    public ReturnOrderStatus Status { get; set; } = ReturnOrderStatus.Open;
    public List<ReturnOrderLine> Lines { get; set; } = new();
    public List<string> PostedDocs { get; set; } = new();
    /// Not yet received / shipped / credit-memoed: it can still be changed and deleted.
    [JsonIgnore] public bool Editable => PostedDocs.Count == 0 && Lines.All(l => l.QtyReturned == 0m && l.QtyCredited == 0m);
}

public partial class BcMaster
{
    [System.Text.Json.Serialization.JsonConverter(typeof(Ledgerline.Domain.Tables.RowTableJson))]
    public Ledgerline.Domain.Tables.INoteDraftTable NoteDrafts { get; set; } = new Ledgerline.Domain.Tables.MemNoteDraftTable();
    [System.Text.Json.Serialization.JsonConverter(typeof(Ledgerline.Domain.Tables.RowTableJson))]
    public Ledgerline.Domain.Tables.IReturnOrderTable ReturnOrders { get; set; } = new Ledgerline.Domain.Tables.MemReturnOrderTable();
}

// ---------- Request DTOs ----------

public record NoteDraftLineReq(
    string? LineType = null,
    string? Item = null,
    string? Account = null,
    string? Charge = null,
    string? Description = null,
    decimal? Qty = null,
    decimal? UnitPrice = null,
    decimal? Amount = null,
    List<string>? Taxes = null,
    string? Lot = null,
    string? Serial = null,
    DateTime? Expiry = null,
    string? UnitOfMeasure = null,
    string? VariantCode = null,
    List<string>? AssignTo = null,
    ChargeAssignMethod AssignMethod = ChargeAssignMethod.None,
    int? OrigLine = null,
    int? OrigIleNo = null,
    string? Dept = null,
    string? Project = null,
    decimal? LineDiscountPct = null);

public record NoteDraftReq(
    string Side,
    string Contact,
    DateTime? Date = null,
    string? Location = null,
    string? CurrencyCode = null,
    string? ExternalDocNo = null,
    string? AppliesToDocNo = null,
    string? ReasonCode = null,
    bool ExactCostReversing = true,
    List<NoteDraftLineReq>? Lines = null,
    bool PostImmediately = false,
    string? Dept = null,
    string? Project = null,
    DateTime? VatDate = null,
    string? Comment = null,
    DateTime? DueDate = null,
    DateTime? DocumentDate = null,
    decimal? CurrencyRate = null,
    bool? PricesIncludeTax = null,
    string? Salesperson = null,
    DocAddress? ShipTo = null,
    DocAddress? BillTo = null,
    Dictionary<string, decimal>? ParallelRates = null, int? Version = null);

public record CopyFromInvoiceReq(
    string InvoiceNo,
    DateTime? Date = null,
    string? ReasonCode = null,
    string? ExternalDocNo = null,
    bool ExactCostReversing = true,
    List<GlBook.ReturnLineReq>? Lines = null,
    bool PostImmediately = false);

public record PostNoteReq(
    DateTime? Date = null,
    string? ReasonCode = null,
    string? ExternalDocNo = null);

public record ApplyCreditMemoTargetReq(
    string? DocNo = null,
    int? EntryNo = null,
    decimal? Amount = null);

public record ApplyCreditMemoReq(
    List<ApplyCreditMemoTargetReq> Targets,
    DateTime? Date = null);

public record ReturnOrderLineReq(
    string Item,
    decimal Qty,
    decimal? UnitPrice = null,
    List<string>? Taxes = null,
    int? OrigIleNo = null,
    string? Lot = null,
    string? Serial = null,
    DateTime? Expiry = null,
    string? UnitOfMeasure = null,
    string? VariantCode = null,
    int? OrigLine = null,
    decimal? LineDiscountPct = null);

public record ReturnOrderReq(
    string Side,
    string? Contact = null,
    DateTime? Date = null,
    string? Location = null,
    string? CurrencyCode = null,
    string? ExternalDocNo = null,
    string? OrigInvoiceNo = null,
    string? ReasonCode = null,
    bool ExactCostReversing = true,
    List<ReturnOrderLineReq>? Lines = null,
    string? Dept = null,
    string? Project = null,
    DateTime? VatDate = null,
    string? Comment = null,
    DateTime? DocumentDate = null,
    decimal? CurrencyRate = null,
    bool? PricesIncludeTax = null,
    string? Salesperson = null,
    DocAddress? ShipTo = null,
    DocAddress? BillTo = null, int? Version = null);

public record ReturnActionLineReq(
    int LineNo,
    decimal Qty,
    string? Lot = null,
    string? Serial = null,
    DateTime? Expiry = null);

public record ReturnActionReq(
    DateTime? Date = null,
    List<ReturnActionLineReq>? Lines = null,
    string? ExternalDocNo = null,
    string? ReasonCode = null);

// ---------- Credit Memo & Debit Note Operations ----------

public static class NoteOps
{
    static int NextDraftNo(BcMaster m, NoteDocKind kind)
    {
        return m.NoteDrafts.NextSeq(kind.DraftPrefix(), true);
    }

    /// Correction of a posted note: a new draft copied from the draft it was posted from (same kind, party, date, invoice and lines).
    public static NoteDraft CopyForCorrection(BcMaster m, NoteDraft src, string correctsNo)
    {
        var x = JsonSerializer.Deserialize<NoteDraft>(JsonSerializer.Serialize(src))!;
        x.Id = m.NextId();
        x.No = $"{src.Kind.DraftPrefix()}-{NextDraftNo(m, src.Kind):000}";
        x.Status = NoteStatus.Draft;
        x.PostedDocNo = "";
        x.CorrectsDocNo = correctsNo;
        m.NoteDrafts.Add(x);
        DraftLog.Created(m, x.Kind.Text(), x.No);
        return x;
    }

    public static NoteDraft Draft(BcMaster m, string no) =>
        m.NoteDrafts.ByNo(no, true)
        ?? throw new NotFoundDomainException(L.T("Document draft not found: {0}", no));

    /// The reason code must be one that exists in the book (empty = not filled in), as with other documents.
    internal static void RequireReason(BcMaster m, string? code)
    {
        if (!string.IsNullOrWhiteSpace(code) && m.ReasonCodes.All(x => x.Code != code.Trim()))
            throw new ArgumentException(L.T("Reason code not found: {0}", code.Trim()));
    }

    static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    /// Save a draft (the page saves as it is filled in): no empty = create, otherwise change this unposted draft. The party, the item / account / additional fee on a line, quantity, unit price and amount
    /// may all be empty at first and are only checked at posting (CheckForPost); what is filled in must be recognizable (the party is of this side, the original invoice, reason code, warehouse, currency, account, tax code and additional fee exist).
    /// Quantity, unit price and amount may not be negative. An item line without a unit price takes the default price from the price list; when tax is not given (null) the default tax of the item / additional fee is used (as in BuildLines),
    /// and an empty list means no tax.
    public static NoteDraft SaveNoteDraft(GlBook gl, NoteDocKind kind, string? no, NoteDraftReq r)
    {
        var m = gl.M;
        NoteDraft? draft = null;
        if (!string.IsNullOrWhiteSpace(no))
        {
            draft = Draft(m, no);
            DraftVersion.Check(draft.Version, r.Version);
            if (draft.Status != NoteStatus.Draft)
                throw new ValidationDomainException(L.T("{0} is {1}; only drafts can be changed", draft.No, draft.Status.Text()));
            if (draft.Kind != kind) throw new ValidationDomainException(L.T("{0} is {1}", draft.No, draft.Kind.Text()));
        }
        var isSales = kind.IsSales();
        var contact = string.IsNullOrWhiteSpace(r.Contact) ? null : ResolveContact(m, r.Contact.Trim(), isSales);
        var date = (r.Date ?? draft?.Date ?? gl.Today()).Date;
        var currency = r.CurrencyCode ?? contact?.Currency ?? "";
        if (currency != "") gl.Cur(currency);
        if (!string.IsNullOrWhiteSpace(r.AppliesToDocNo)) ValidateReferenceInvoice(gl, kind, r.AppliesToDocNo.Trim());
        RequireReason(m, r.ReasonCode);
        var locId = string.IsNullOrWhiteSpace(r.Location)
            ? (m.DefaultLocationForNew != 0 ? LocationId.From(m.DefaultLocationForNew) : LocationId.None)
            : m.RequireLocationId(r.Location, L.T("{0} saved", kind.Text()));
        var lines = DraftLines(gl, kind, contact, date, currency, r.Lines ?? [], draft);

        Dictionary<string, string?>? before = null;
        if (draft == null)
        {
            draft = new NoteDraft { Id = m.NextId(), No = $"{kind.DraftPrefix()}-{NextDraftNo(m, kind):000}", Kind = kind, Status = NoteStatus.Draft };
            m.NoteDrafts.Add(draft);
        }
        else before = DraftLog.Snap(m, draft);
        draft.ContactId = contact == null ? ContactId.None : ContactId.From(contact.Id);
        draft.Date = date;
        draft.DocumentDate = GlBook.DocDate(r.DocumentDate, date);
        draft.LocationId = locId;
        draft.Currency = currency;
        draft.CurrencyRate = GlBook.EnteredRate(r.CurrencyRate, currency);
        draft.ParallelRates = GlBook.ParallelRatesOf(m, r.ParallelRates);
        draft.PricesIncludeTax = r.PricesIncludeTax == true;
        draft.Salesperson = GlBook.PersonCode(m, r.Salesperson);
        draft.ShipTo = GlBook.AddressText(r.ShipTo); draft.BillTo = GlBook.AddressText(r.BillTo);
        draft.ExtDocNo = r.ExternalDocNo?.Trim() ?? "";
        draft.AppliesToDocNo = r.AppliesToDocNo?.Trim() ?? "";
        draft.ReasonCode = r.ReasonCode?.Trim() ?? "";
        draft.ExactCostReversing = r.ExactCostReversing;
        draft.Dept = Blank(r.Dept);
        draft.Project = Blank(r.Project);
        draft.VatDate = r.VatDate?.Date;
        draft.Comment = r.Comment?.Trim() ?? "";
        draft.DueDate = kind.IsDebitNote() ? r.DueDate?.Date : null;
        draft.Lines = lines;
        if (before == null) DraftLog.Created(m, kind.Text(), draft.No);
        else { draft.Version++; DraftLog.Changed(m, kind.Text(), draft.No, before, draft); }
        return draft;
    }

    /// Draft lines (lenient): an unpicked item / account / additional fee is recorded as 0 / empty and checked at posting.
    static List<NoteDraftLine> DraftLines(GlBook gl, NoteDocKind kind, Contact? contact, DateTime date, string currency, List<NoteDraftLineReq> reqLines, NoteDraft? old)
    {
        var m = gl.M;
        var isSales = kind.IsSales();
        var use = isSales ? TaxUse.Sale : TaxUse.Purchase;
        var decimals = gl.DecimalsOf(currency);
        var built = new List<NoteDraftLine>();
        foreach (var l in reqLines)
        {
            var n = built.Count + 1;
            var type = InferLineType(l);
            if (type == "Charge" && !kind.IsDebitNote())
                throw new ValidationDomainException(L.T("Line {0}: item charge lines can only be used on debit memos", n));
            if (l.Qty is < 0) throw new ValidationDomainException(L.T("Line {0}: quantity cannot be less than 0", n));
            if (l.UnitPrice is < 0) throw new ValidationDomainException(L.T("Line {0}: unit price cannot be less than 0", n));
            if (l.Amount is < 0) throw new ValidationDomainException(L.T("Line {0}: amount cannot be less than 0", n));
            var given = l.Taxes != null ? ResolveExplicitTaxes(m, l.Taxes) : null;
            var line = new NoteDraftLine
            {
                LineNo = n, LineType = type, Description = l.Description?.Trim() ?? "",
                Dept = Blank(l.Dept), Project = Blank(l.Project)
            };
            if (type == "Account")
            {
                line.AccountId = string.IsNullOrWhiteSpace(l.Account) ? 0 : m.AccByCode(l.Account.Trim());
                line.Qty = 1m;
                line.Amount = Money.Round(l.Amount ?? 0m, decimals);
                line.UnitPrice = line.Amount;
                line.TaxIds = given ?? new List<int>();
            }
            else if (type == "Charge")
            {
                var ch = string.IsNullOrWhiteSpace(l.Charge) ? null : m.Charge(l.Charge.Trim());
                line.ChargeNo = ch?.No;
                line.Qty = l.Qty ?? 0m;
                line.UnitPrice = l.UnitPrice ?? 0m;
                line.LineDiscountPct = GlBook.DiscPct(l.LineDiscountPct);
                line.Amount = GlBook.LineAmount(line.Qty, line.UnitPrice, line.LineDiscountPct, decimals);
                line.TaxIds = given ?? (ch == null ? new List<int>() : m.ResolveTaxes(ch.TaxIds, contact, use).Select(t => t.Id).ToList());
                line.AssignToDocs = (l.AssignTo ?? []).Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x.Trim()).Distinct().ToList();
                line.AssignMethod = l.AssignMethod;
            }
            else
            {
                var item = string.IsNullOrWhiteSpace(l.Item) ? null : GlOps.FindItem(m, l.Item.Trim());
                var was = old?.Lines.FirstOrDefault(x => x.LineNo == n && x.LineType == "Item");
                line.ItemId = item?.Id ?? 0;
                line.Qty = l.Qty ?? 0m;
                line.UnitPrice = l.UnitPrice
                    ?? (was != null && was.ItemId == line.ItemId && was.UnitPrice != 0m ? was.UnitPrice : DefaultPrice(gl, isSales, item, contact, currency, line.Qty, date));
                line.LineDiscountPct = GlBook.DiscPct(l.LineDiscountPct);
                line.Amount = GlBook.LineAmount(line.Qty, line.UnitPrice, line.LineDiscountPct, decimals);
                line.TaxIds = given ?? (item == null ? new List<int>()
                    : m.ResolveTaxes(isSales ? item.SalesTaxIds : item.PurchaseTaxIds, contact, use).Select(t => t.Id).ToList());
                line.LotNo = Blank(l.Lot);
                line.SerialNo = Blank(l.Serial);
                line.Expiry = l.Expiry;
                line.UnitOfMeasure = Blank(l.UnitOfMeasure) ?? item?.Unit;
                line.VariantCode = Blank(l.VariantCode);
                line.OrigLine = item == null ? -1 : l.OrigLine ?? -1;
                line.OrigIleNo = item == null ? 0 : l.OrigIleNo ?? 0;
            }
            built.Add(line);
        }
        return built;
    }

    /// The default price of an item line without a unit price: the price list, otherwise (sales) the item price, (purchases) the last direct cost / standard cost, as in BuildLines; 0 when no item is picked.
    /// The item price and cost are in local currency: a foreign-currency document converts them to the document currency at the rate table's rate of that day; 0 when the rate table has no rate for that day (the draft is saved anyway and the rate is asked for at posting).
    static decimal DefaultPrice(GlBook gl, bool isSales, Item? item, Contact? contact, string currency, decimal qty, DateTime date)
    {
        if (item == null) return 0m;
        var q = qty > 0m ? qty : 1m;
        var cid = contact?.Id ?? 0;
        if (gl.PriceFor(isSales ? OrderSide.Sales : OrderSide.Purchase, item, cid, currency, q, date) is decimal p) return p;
        try { return isSales ? gl.EffectivePriceIn(item, currency, date) : gl.CardCostIn(item, currency, date); }
        catch (ArgumentException) { return 0m; }
    }

    /// What is checked before posting (not when saving a draft): the party, at least one line, each line has an item / account / additional fee picked and quantity and amount above 0, the account is a posting account,
    /// the reason code exists, and a credit memo with inventory items has a warehouse.
    static void CheckForPost(GlBook gl, NoteDraft d, string? reasonOverride)
    {
        var m = gl.M;
        var who = d.Kind.IsSales() ? L.T("Customer") : L.T("Vendor");
        if (d.ContactId.IsNone || m.ContactById(d.ContactId) == null) throw new ValidationDomainException(L.T("{0}: select {1}", d.No, who));
        if (d.Lines.Count == 0) throw new ValidationDomainException(L.T("{0} has no detail lines and cannot be posted", d.No));
        foreach (var l in d.Lines)
        {
            var n = l.LineNo;
            if (l.LineType == "Account")
            {
                if (l.AccountId == 0) throw new ValidationDomainException(L.T("Line {0}: select an account", n));
                if (gl.InfoOf(l.AccountId).Type != AccType.Posting) throw new ValidationDomainException(L.T("Line {0}: the account {1} is not a posting account", n, m.AccLabel(l.AccountId)));
                if (l.Amount <= 0m) throw new ValidationDomainException(L.T("Line {0}: amount must be greater than 0", n));
            }
            else if (l.LineType == "Charge")
            {
                if (!d.Kind.IsDebitNote()) throw new ValidationDomainException(L.T("Line {0}: item charge lines can only be used on debit memos", n));
                if (string.IsNullOrEmpty(l.ChargeNo)) throw new ValidationDomainException(L.T("Line {0}: select an item charge", n));
                if (l.Qty <= 0m) throw new ValidationDomainException(L.T("Line {0}: quantity must be greater than 0", n));
                if (l.Amount <= 0m) throw new ValidationDomainException(L.T("Line {0}: item charge amount must be greater than 0", n));
            }
            else
            {
                var item = m.ItemById(l.ItemId) ?? throw new ValidationDomainException(L.T("Line {0}: select an item", n));
                if (l.Qty <= 0m) throw new ValidationDomainException(L.T("Line {0}: quantity of item {1} must be greater than 0", n, item.Name));
                if (l.Amount <= 0m) throw new ValidationDomainException(L.T("Line {0}: amount of item {1} must be greater than 0", n, item.Name));
            }
        }
        RequireReason(m, string.IsNullOrWhiteSpace(reasonOverride) ? d.ReasonCode : reasonOverride);
        if (!d.Kind.IsDebitNote() && d.LocationId.IsNone
            && d.Lines.Any(l => l.LineType == "Item" && m.ItemById(l.ItemId)?.Type == ItemType.Inventory))
            throw new ValidationDomainException(L.T("{0} has inventory item lines: select a warehouse", d.No));
    }

    static Contact ResolveContact(BcMaster m, string key, bool isSales)
    {
        var c = m.Contacts.ByNameOrCodeIgnoreCase(key)
                ?? GlOps.NamedContact(m.Contacts, key, isSales ? L.T("Customer") : L.T("Vendor"));
        if (isSales && !c.IsCustomer) throw new ValidationDomainException(L.T("{0} is not a customer", c.Name));
        if (!isSales && !c.IsVendor) throw new ValidationDomainException(L.T("{0} is not a vendor", c.Name));
        return c;
    }

    static string InferLineType(NoteDraftLineReq l)
    {
        if (!string.IsNullOrWhiteSpace(l.LineType))
        {
            return L.Norm(l.LineType.Trim().ToLowerInvariant()) switch
            {
                "item" or "Item" => "Item",
                "account" or "gl" or "g/l" or ("Account" or "Account (alias)") or "G/L account" => "Account",
                "charge" or "itemcharge" or "item-charge" or ("Additional fee" or "Item charge") or "Item charges" => "Charge",
                _ => throw new ValidationDomainException(L.T("Unknown line type: {0} (Item / Account / Charge)", l.LineType))
            };
        }
        if (!string.IsNullOrWhiteSpace(l.Charge)) return "Charge";
        if (!string.IsNullOrWhiteSpace(l.Account) && string.IsNullOrWhiteSpace(l.Item)) return "Account";
        return "Item";
    }

    static List<int> ResolveExplicitTaxes(BcMaster m, List<string> codes)
    {
        var ids = new List<int>();
        foreach (var raw in codes.Where(x => !string.IsNullOrWhiteSpace(x)))
        {
            var t = m.TaxByCode(raw.Trim());
            if (t.Blocked) throw new ValidationDomainException(L.T("Tax {0} is frozen", t.Code));
            if (!ids.Contains(t.Id)) ids.Add(t.Id);
        }
        return ids;
    }

    static List<NoteDraftLine> BuildLines(GlBook gl, NoteDocKind kind, Contact contact, DateTime date, string currency, List<NoteDraftLineReq> reqLines)
    {
        var m = gl.M;
        var isSales = kind.IsSales();
        var use = isSales ? TaxUse.Sale : TaxUse.Purchase;
        var decimals = gl.DecimalsOf(currency);
        var built = new List<NoteDraftLine>();

        foreach (var l in reqLines)
        {
            var lineType = InferLineType(l);
            var lineNo = built.Count + 1;

            if (lineType == "Account")
            {
                if (string.IsNullOrWhiteSpace(l.Account))
                    throw new ValidationDomainException(L.T("Line {0} is an account line: an account code (account) must be given", lineNo));
                var accId = m.AccByCode(l.Account.Trim());
                if (gl.InfoOf(accId).Type != AccType.Posting)
                    throw new ValidationDomainException(L.T("Account {0} is not a posting account", l.Account));

                var (qty, unitPrice, amount) = ResolveAmounts(l, decimals, null);
                if (amount <= 0m) throw new ValidationDomainException(L.T("Line {0}: amount must be greater than 0", lineNo));
                var taxIds = l.Taxes != null ? ResolveExplicitTaxes(m, l.Taxes) : new List<int>();

                built.Add(new NoteDraftLine
                {
                    LineNo = lineNo,
                    LineType = "Account",
                    AccountId = accId,
                    Description = l.Description?.Trim() ?? m.AccLabel(accId),
                    Qty = qty,
                    UnitPrice = unitPrice,
                    Amount = amount,
                    TaxIds = taxIds,
                    Dept = l.Dept,
                    Project = l.Project
                });
                continue;
            }

            if (lineType == "Charge")
            {
                if (!kind.IsDebitNote())
                    throw new ValidationDomainException(L.T("Line {0}: item charge lines can only be used on debit memos (PDN / SDN)", lineNo));
                if (string.IsNullOrWhiteSpace(l.Charge))
                    throw new ValidationDomainException(L.T("Line {0} is an item charge line: an item charge no. (charge) must be given", lineNo));
                var ch = m.Charge(l.Charge.Trim());
                var (qty, unitPrice, amount) = ResolveAmounts(l, decimals, null);
                if (amount <= 0m) throw new ValidationDomainException(L.T("Line {0}: item charge amount must be greater than 0", lineNo));
                var taxIds = l.Taxes != null
                    ? ResolveExplicitTaxes(m, l.Taxes)
                    : m.ResolveTaxes(ch.TaxIds, contact, use).Select(t => t.Id).ToList();

                built.Add(new NoteDraftLine
                {
                    LineNo = lineNo,
                    LineType = "Charge",
                    ChargeNo = ch.No,
                    Description = l.Description?.Trim() ?? $"{ch.No} {ch.Description}".Trim(),
                    Qty = qty,
                    UnitPrice = unitPrice,
                    Amount = amount,
                    TaxIds = taxIds,
                    AssignToDocs = l.AssignTo?.Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x.Trim()).ToList() ?? new(),
                    AssignMethod = l.AssignMethod,
                    Dept = l.Dept,
                    Project = l.Project
                });
                continue;
            }

            // Item line
            if (string.IsNullOrWhiteSpace(l.Item))
                throw new ValidationDomainException(L.T("Line {0} is an item line: an item (item) must be given", lineNo));
            var item = GlOps.FindItem(m, l.Item.Trim());
            var defaultQty = l.Qty ?? 1m;
            if (defaultQty <= 0m) throw new ValidationDomainException(L.T("Line {0}: quantity of item {1} must be greater than 0", lineNo, item.Name));
            var fallbackPrice = l.UnitPrice ?? (l.Amount is null
                ? (isSales
                    ? gl.PriceFor(OrderSide.Sales, item, contact.Id, currency, defaultQty, date) ?? gl.EffectivePriceIn(item, currency, date)
                    : gl.PriceFor(OrderSide.Purchase, item, contact.Id, currency, defaultQty, date) ?? gl.CardCostIn(item, currency, date))
                : (decimal?)null);
            var (iQty, iPrice, iAmount) = ResolveAmounts(l, decimals, fallbackPrice);
            if (iAmount <= 0m) throw new ValidationDomainException(L.T("Line {0}: amount of item {1} must be greater than 0", lineNo, item.Name));
            var defaultTaxIds = isSales ? item.SalesTaxIds : item.PurchaseTaxIds;
            var iTaxIds = l.Taxes != null
                ? ResolveExplicitTaxes(m, l.Taxes)
                : m.ResolveTaxes(defaultTaxIds, contact, use).Select(t => t.Id).ToList();

            built.Add(new NoteDraftLine
            {
                LineNo = lineNo,
                LineType = "Item",
                ItemId = item.Id,
                Description = l.Description?.Trim() ?? item.Name,
                Qty = iQty,
                UnitPrice = iPrice,
                Amount = iAmount,
                TaxIds = iTaxIds,
                LotNo = l.Lot,
                SerialNo = l.Serial,
                Expiry = l.Expiry,
                UnitOfMeasure = l.UnitOfMeasure ?? item.Unit,
                VariantCode = l.VariantCode,
                OrigLine = l.OrigLine ?? -1,
                OrigIleNo = l.OrigIleNo ?? 0,
                Dept = l.Dept,
                Project = l.Project
            });
        }

        return built;
    }

    static (decimal Qty, decimal UnitPrice, decimal Amount) ResolveAmounts(NoteDraftLineReq l, int decimals, decimal? fallbackPrice)
    {
        var qty = l.Qty is > 0m ? l.Qty.Value : 1m;
        if (l.UnitPrice is > 0m)
        {
            var up = l.UnitPrice.Value;
            return (qty, up, Money.Round(qty * up, decimals));
        }
        if (l.Amount is > 0m)
        {
            var amt = Money.Round(l.Amount.Value, decimals);
            var up = qty == 1m ? amt : Math.Round(amt / qty, 6, MidpointRounding.AwayFromZero);
            return (qty, up, amt);
        }
        if (fallbackPrice is > 0m)
        {
            var up = fallbackPrice.Value;
            return (qty, up, Money.Round(qty * up, decimals));
        }
        return (qty, 0m, 0m);
    }

    static LocationId ResolveNoteLocation(BcMaster m, NoteDocKind kind, string? locationName, List<NoteDraftLine> lines)
    {
        var needsInventoryLoc = !kind.IsDebitNote()
            && lines.Any(l => l.LineType == "Item" && m.ItemById(l.ItemId)?.Type == ItemType.Inventory);
        if (!string.IsNullOrWhiteSpace(locationName) || needsInventoryLoc)
            return m.RequireLocationId(locationName, L.T("{0} created", kind.Text()));
        return m.DefaultLocationForNew != 0 ? LocationId.From(m.DefaultLocationForNew) : LocationId.None;
    }

    public static NoteDraft NewNoteDraft(GlBook gl, NoteDocKind kind, NoteDraftReq r)
    {
        var m = gl.M;
        var isSales = kind.IsSales();
        var contact = ResolveContact(m, r.Contact, isSales);
        var date = (r.Date ?? gl.Today()).Date;
        var currency = r.CurrencyCode ?? contact.Currency;
        if (currency != "") gl.Cur(currency);

        var reqLines = r.Lines ?? new List<NoteDraftLineReq>();
        if (reqLines.Count == 0) throw new ValidationDomainException(L.T("{0} needs at least one detail line", kind.Text()));

        if (!string.IsNullOrWhiteSpace(r.AppliesToDocNo))
            ValidateReferenceInvoice(gl, kind, r.AppliesToDocNo.Trim());
        RequireReason(m, r.ReasonCode);

        var lines = BuildLines(gl, kind, contact, date, currency, reqLines);
        var locId = ResolveNoteLocation(m, kind, r.Location, lines);

        var draft = new NoteDraft
        {
            Id = m.NextId(),
            No = $"{kind.DraftPrefix()}-{NextDraftNo(m, kind):000}",
            Kind = kind,
            ContactId = ContactId.From(contact.Id),
            Date = date,
            DocumentDate = GlBook.DocDate(r.DocumentDate, date),
            LocationId = locId,
            Currency = currency,
            CurrencyRate = GlBook.EnteredRate(r.CurrencyRate, currency),
            ParallelRates = GlBook.ParallelRatesOf(m, r.ParallelRates),
            PricesIncludeTax = r.PricesIncludeTax == true,
            Salesperson = GlBook.PersonCode(m, r.Salesperson),
            ShipTo = GlBook.AddressText(r.ShipTo), BillTo = GlBook.AddressText(r.BillTo),
            ExtDocNo = r.ExternalDocNo?.Trim() ?? "",
            AppliesToDocNo = r.AppliesToDocNo?.Trim() ?? "",
            ReasonCode = r.ReasonCode?.Trim() ?? "",
            ExactCostReversing = r.ExactCostReversing,
            Dept = Blank(r.Dept),
            Project = Blank(r.Project),
            VatDate = r.VatDate?.Date,
            Comment = r.Comment?.Trim() ?? "",
            DueDate = kind.IsDebitNote() ? r.DueDate?.Date : null,
            Status = NoteStatus.Draft,
            Lines = lines
        };
        m.NoteDrafts.Add(draft);
        DraftLog.Created(m, draft.Kind.Text(), draft.No);
        return draft;
    }

    static GlDoc ValidateReferenceInvoice(GlBook gl, NoteDocKind kind, string docNo)
    {
        var orig = gl.Doc(docNo) ?? throw new NotFoundDomainException(L.T("Original document not found: {0}", docNo));
        if (!orig.Posted) throw new ValidationDomainException(L.T("Original document {0} is not posted yet", orig.No));
        var expected = kind.IsSales() ? GlKind.SalesInvoice : GlKind.PurchaseInvoice;
        if (orig.Kind != expected)
            throw new ValidationDomainException(L.T("{0} can only refer to a posted {1} ({2} is {3})", kind.Text(), expected.Text(), orig.No, orig.Kind.Text()));
        return orig;
    }

    public static NoteDraft CopyFromInvoice(GlBook gl, NoteDocKind kind, CopyFromInvoiceReq r)
    {
        var m = gl.M;
        var orig = ValidateReferenceInvoice(gl, kind, r.InvoiceNo.Trim());
        RequireReason(m, r.ReasonCode);
        var date = (r.Date ?? gl.Today()).Date;
        var decimals = gl.DecimalsOf(orig.Currency);
        var returned = kind.IsDebitNote() ? new Dictionary<int, decimal>() : gl.ReturnedQtys(orig);

        var picks = new List<(int Idx, GlLine Orig, decimal Qty)>();
        if (r.Lines == null || r.Lines.Count == 0)
        {
            for (var i = 0; i < orig.Lines.Count; i++)
            {
                var ol = orig.Lines[i];
                if (ol.ChargeNo != null || ol.ItemId == 0) continue;
                var rem = kind.IsDebitNote() ? Math.Abs(ol.Qty) : Math.Abs(ol.Qty) - returned.GetValueOrDefault(i);
                if (rem > 0m) picks.Add((i, ol, rem));
            }
            if (picks.Count == 0)
                throw new ValidationDomainException(L.T("{0} has no detail lines to copy", orig.No));
        }
        else
        {
            var seen = new HashSet<int>();
            foreach (var rl in r.Lines)
            {
                var idx = rl.LineNo - 1;
                if (idx < 0 || idx >= orig.Lines.Count)
                    throw new ValidationDomainException(L.T("{0} does not have line {1}", orig.No, rl.LineNo));
                if (!seen.Add(idx))
                    throw new ValidationDomainException(L.T("Line {0} is duplicated in the request", rl.LineNo));
                var ol = orig.Lines[idx];
                if (ol.ChargeNo != null || ol.ItemId == 0)
                    throw new ValidationDomainException(L.T("Line {1} of {0} is not an item line", orig.No, rl.LineNo));
                if (rl.Qty <= 0m)
                    throw new ValidationDomainException(L.T("Line {0}: quantity must be greater than 0", rl.LineNo));
                if (!kind.IsDebitNote())
                {
                    var rem = Math.Abs(ol.Qty) - returned.GetValueOrDefault(idx);
                    if (rl.Qty > rem)
                        throw new ValidationDomainException(L.T("Line {0}: at most {1:0.####} can still be credited, not {2:0.####}", rl.LineNo, rem, rl.Qty));
                }
                picks.Add((idx, ol, rl.Qty));
            }
        }

        var draft = new NoteDraft
        {
            Id = m.NextId(),
            No = $"{kind.DraftPrefix()}-{NextDraftNo(m, kind):000}",
            Kind = kind,
            ContactId = ContactId.From(orig.ContactId),
            Date = date,
            LocationId = LocationId.From(orig.LocationId),
            Currency = orig.Currency,
            PricesIncludeTax = orig.PricesIncludeTax,
            Salesperson = orig.Salesperson,
            ShipTo = orig.ShipTo, BillTo = orig.BillTo,
            ExtDocNo = r.ExternalDocNo?.Trim() ?? orig.ExtDocNo,
            AppliesToDocNo = orig.No,
            ReasonCode = r.ReasonCode?.Trim() ?? "",
            ExactCostReversing = r.ExactCostReversing,
            Status = NoteStatus.Draft,
            Lines = picks.Select((p, idx) =>
            {
                var item = m.ItemById(p.Orig.ItemId)!;
                var origIle = p.Orig.ShipmentIleNo != 0 ? p.Orig.ShipmentIleNo
                    : p.Orig.ReceiptIleNo != 0 ? p.Orig.ReceiptIleNo
                    : p.Orig.IleNo;
                return new NoteDraftLine
                {
                    LineNo = idx + 1,
                    LineType = "Item",
                    ItemId = item.Id,
                    Description = item.Name,
                    Qty = p.Qty,
                    UnitPrice = p.Orig.Price,
                    LineDiscountPct = p.Orig.LineDiscountPct,
                    Amount = GlBook.LineAmount(p.Qty, p.Orig.Price, p.Orig.LineDiscountPct, decimals),
                    TaxIds = p.Orig.TaxIds.ToList(),
                    LotNo = p.Orig.LotNo,
                    SerialNo = p.Orig.SerialNo,
                    Expiry = p.Orig.Expiry,
                    UnitOfMeasure = p.Orig.UnitOfMeasure ?? item.Unit,
                    VariantCode = p.Orig.VariantCode,
                    OrigLine = p.Idx,
                    OrigIleNo = origIle,
                    Dept = p.Orig.Dept,
                    Project = p.Orig.Project
                };
            }).ToList()
        };
        m.NoteDrafts.Add(draft);
        DraftLog.Created(m, draft.Kind.Text(), draft.No);
        return draft;
    }

    public static NoteDraft UpdateNoteDraft(GlBook gl, string no, NoteDraftReq r)
    {
        var m = gl.M;
        var draft = Draft(m, no);
            DraftVersion.Check(draft.Version, r.Version);
        if (draft.Status != NoteStatus.Draft)
            throw new ValidationDomainException(L.T("{0} is {1}; only drafts can be changed", draft.No, draft.Status.Text()));

        var isSales = draft.Kind.IsSales();
        var contact = ResolveContact(m, r.Contact, isSales);
        var date = (r.Date ?? draft.Date).Date;
        var currency = r.CurrencyCode ?? contact.Currency;
        if (currency != "") gl.Cur(currency);

        var reqLines = r.Lines ?? new List<NoteDraftLineReq>();
        if (reqLines.Count == 0) throw new ValidationDomainException(L.T("{0} needs at least one detail line", draft.Kind.Text()));
        if (!string.IsNullOrWhiteSpace(r.AppliesToDocNo))
            ValidateReferenceInvoice(gl, draft.Kind, r.AppliesToDocNo.Trim());
        RequireReason(m, r.ReasonCode);

        var lines = BuildLines(gl, draft.Kind, contact, date, currency, reqLines);
        var locId = ResolveNoteLocation(m, draft.Kind, r.Location, lines);

        var before = DraftLog.Snap(m, draft);
        draft.ContactId = ContactId.From(contact.Id);
        draft.Date = date;
        draft.DocumentDate = GlBook.DocDate(r.DocumentDate, date);
        draft.LocationId = locId;
        draft.Currency = currency;
        draft.CurrencyRate = GlBook.EnteredRate(r.CurrencyRate, currency);
        draft.ParallelRates = GlBook.ParallelRatesOf(m, r.ParallelRates);
        draft.PricesIncludeTax = r.PricesIncludeTax == true;
        draft.Salesperson = GlBook.PersonCode(m, r.Salesperson);
        draft.ShipTo = GlBook.AddressText(r.ShipTo); draft.BillTo = GlBook.AddressText(r.BillTo);
        draft.ExtDocNo = r.ExternalDocNo?.Trim() ?? "";
        draft.AppliesToDocNo = r.AppliesToDocNo?.Trim() ?? "";
        draft.ReasonCode = r.ReasonCode?.Trim() ?? "";
        draft.ExactCostReversing = r.ExactCostReversing;
        draft.Dept = Blank(r.Dept);
        draft.Project = Blank(r.Project);
        draft.VatDate = r.VatDate?.Date;
        draft.Comment = r.Comment?.Trim() ?? "";
        draft.DueDate = draft.Kind.IsDebitNote() ? r.DueDate?.Date : null;
        draft.Lines = lines;
        draft.Version++;
        DraftLog.Changed(m, draft.Kind.Text(), draft.No, before, draft);
        return draft;
    }

    public static void DeleteNoteDraft(GlBook gl, string no)
    {
        var draft = Draft(gl.M, no);
        if (draft.Status != NoteStatus.Draft)
            throw new ValidationDomainException(L.T("{0} is {1}; only drafts can be deleted", draft.No, draft.Status.Text()));
        gl.M.NoteDrafts.Remove(draft);
        DraftLog.Deleted(gl.M, draft.Kind.Text(), draft.No);
    }

    public static (NoteDraft Draft, GlDoc Doc) PostNoteDraft(GlBook gl, string no, PostNoteReq? r = null)
    {
        var m = gl.M;
        var draft = Draft(m, no);
        if (draft.Status != NoteStatus.Draft)
            throw new ValidationDomainException(L.T("{0} is {1} and cannot be posted again", draft.No, draft.Status.Text()));
        CheckForPost(gl, draft, r?.ReasonCode);
        if (draft.CorrectsDocNo is { } fix && !gl.InCorrection) return PostedDocOps.PostCorrection(gl, fix, () => PostNoteDraft(gl, no, r));

        var before = JsonSerializer.Serialize(draft);
        try
        {
            return gl.Atomic(() =>
            {
                var d = PostDoc(gl, draft, r);
                draft.Status = NoteStatus.Posted;
                draft.PostedDocNo = d.No;
                draft.Date = d.Date;
                return (draft, d);
            });
        }
        catch
        {
            var back = JsonSerializer.Deserialize<NoteDraft>(before)!;
            draft.Status = back.Status;
            draft.PostedDocNo = back.PostedDocNo;
            draft.Date = back.Date;
            throw;
        }
    }

    /// Trial posting once (not saved): a correction draft is tried together with reversing the original first; works out the tax amount, total including tax and local-currency amounts for the page, through the same path as posting.
    public static PostingPreview PreviewNoteDraft(GlBook gl, string no)
    {
        var draft = Draft(gl.M, no);
        if (draft.Status != NoteStatus.Draft)
            throw new ValidationDomainException(L.T("{0} has status {1}", draft.No, draft.Status.Text()));
        return gl.DryRun($"{draft.Kind.Text()} {draft.No}", () =>
        {
            CheckForPost(gl, draft, null);
            return draft.CorrectsDocNo is { } fix
                ? PostedDocOps.PostCorrection(gl, fix, () => PostDoc(gl, draft, null))
                : PostDoc(gl, draft, null);
        });
    }

    /// Generate and post the note from the draft (GlBook.Post), without touching the draft itself.
    static GlDoc PostDoc(GlBook gl, NoteDraft draft, PostNoteReq? r)
    {
                var m = gl.M;
                var glKind = draft.Kind.ToGlKind();
                var postDate = (r?.Date ?? draft.Date).Date;
                var d = gl.NewDoc(glKind, postDate);
                d.ContactId = draft.ContactId;
                d.LocationId = draft.LocationId;
                d.Currency = draft.Currency;
                d.EnteredRate = GlBook.EnteredRate(draft.CurrencyRate, draft.Currency);
                d.ParallelRates = GlBook.ParallelRatesOf(m, draft.ParallelRates);
                d.PricesIncludeTax = draft.PricesIncludeTax;
                d.Salesperson = draft.Salesperson;
                d.ShipTo = draft.ShipTo; d.BillTo = draft.BillTo;
                d.ExtDocNo = string.IsNullOrWhiteSpace(r?.ExternalDocNo) ? draft.ExtDocNo : r.ExternalDocNo.Trim();
                var reason = string.IsNullOrWhiteSpace(r?.ReasonCode) ? draft.ReasonCode : r.ReasonCode.Trim();
                d.ReasonCode = reason == "" ? null : reason;
                d.OriginalDocNo = draft.AppliesToDocNo;
                d.Origin = $"{draft.Kind.Text()} {draft.No}";
                d.Dept = draft.Dept;
                d.Project = draft.Project;
                d.VatDate = draft.VatDate;
                d.Comment = draft.Comment;
                d.DocumentDate = GlBook.DocDate(draft.DocumentDate, postDate);
                if (draft.Kind.IsDebitNote() && draft.DueDate != null) d.DueDate = draft.DueDate;

                GlDoc? orig = null;
                if (!string.IsNullOrWhiteSpace(draft.AppliesToDocNo))
                {
                    orig = ValidateReferenceInvoice(gl, draft.Kind, draft.AppliesToDocNo);
                    // Only Credit Memos link AppliesToDocId (so PartyEntry auto-applies to open invoice; Debit Notes NEVER cancel/apply to orig).
                    if (!draft.Kind.IsDebitNote())
                        d.AppliesToDocId = DocId.From(orig.Id);
                    // The posting groups changed on the original invoice follow along: the credit / debit memo is recorded to the same income and receivable accounts as the original invoice.
                    d.GenBus = orig.GenBus; d.PartyGroup = orig.PartyGroup;
                }

                var contact = m.ContactById(d.ContactId) ?? throw new NotFoundDomainException(L.T("Customer/vendor #{0} not found", d.ContactId));
                foreach (var l in draft.Lines)
                {
                    if (l.LineType == "Account")
                    {
                        var qty = l.Qty > 0m ? l.Qty : 1m;
                        var price = l.Qty > 0m && l.UnitPrice > 0m ? l.UnitPrice : l.Amount;
                        d.Lines.Add(new GlLine
                        {
                            AccountId = AccountId.From(l.AccountId),
                            Qty = qty,
                            Price = price,
                            TaxIds = l.TaxIds.ToList(),
                            Memo = l.Description,
                            Dept = l.Dept,
                            Project = l.Project
                        });
                        continue;
                    }

                    if (l.LineType == "Charge")
                    {
                        var ch = m.Charge(l.ChargeNo!);
                        if (glKind == GlKind.PurchaseDebitNote)
                        {
                            var assignTo = l.AssignToDocs.Count > 0
                                ? l.AssignToDocs
                                : (!string.IsNullOrWhiteSpace(draft.AppliesToDocNo) ? new List<string> { draft.AppliesToDocNo } : null);
                            var chargeLine = InventoryCostOps.ChargeLine(gl, d, new LineReq(
                                Item: null, Qty: l.Qty, Price: l.UnitPrice, Tax: null, Account: null, Debit: 0, Credit: 0,
                                Memo: l.Description, Dept: l.Dept, Project: l.Project,
                                Taxes: l.TaxIds.Select(id => m.Tax(id)!.Code).ToList(),
                                Charge: ch.No, AssignMethod: l.AssignMethod, AssignTo: assignTo, LineDiscountPct: l.LineDiscountPct));
                            chargeLine.Memo = l.Description;
                            d.Lines.Add(chargeLine);
                        }
                        else
                        {
                            d.Lines.Add(new GlLine
                            {
                                ChargeId = ch.Id,
                                ChargeNo = ch.No,
                                Qty = l.Qty,
                                Price = l.UnitPrice,
                                LineDiscountPct = l.LineDiscountPct,
                                TaxIds = l.TaxIds.ToList(),
                                Memo = l.Description,
                                Dept = l.Dept,
                                Project = l.Project
                            });
                        }
                        continue;
                    }

                    // Item line
                    var item = m.ItemById(l.ItemId) ?? throw new NotFoundDomainException(L.T("Item #{0} not found", l.ItemId));
                    var validOrigLine = !draft.Kind.IsDebitNote() && orig != null && l.OrigLine >= 0 && l.OrigLine < orig.Lines.Count
                        ? l.OrigLine
                        : -1;
                    var applyIle = !draft.Kind.IsDebitNote() && draft.ExactCostReversing ? l.OrigIleNo : 0;

                    if (!draft.Kind.IsDebitNote() && item.Type == ItemType.Inventory && validOrigLine < 0)
                    {
                        var inbound = glKind == GlKind.SalesCreditMemo;
                        var given = l.LotNo != null || l.SerialNo != null
                            ? new List<TrackReq> { new(l.LotNo, l.SerialNo, l.Expiry, Math.Abs(l.Qty)) }
                            : null;
                        var parts = gl.TrackingParts(item, l.Qty, inbound, d.LocationId, given);
                        foreach (var part in parts)
                        {
                            d.Lines.Add(new GlLine
                            {
                                ItemId = ItemId.From(item.Id),
                                Qty = part.Qty,
                                Price = l.UnitPrice,
                                LineDiscountPct = l.LineDiscountPct,
                                TaxIds = l.TaxIds.ToList(),
                                Memo = l.Description,
                                LotNo = part.Lot,
                                SerialNo = part.Serial,
                                Expiry = part.Expiry,
                                UnitOfMeasure = l.UnitOfMeasure,
                                VariantCode = l.VariantCode,
                                ApplyFromIleNo = applyIle,
                                Dept = l.Dept,
                                Project = l.Project
                            });
                        }
                    }
                    else
                    {
                        d.Lines.Add(new GlLine
                        {
                            ItemId = ItemId.From(item.Id),
                            Qty = l.Qty,
                            Price = l.UnitPrice,
                            LineDiscountPct = l.LineDiscountPct,
                            TaxIds = l.TaxIds.ToList(),
                            Memo = l.Description,
                            LotNo = l.LotNo,
                            SerialNo = l.SerialNo,
                            Expiry = l.Expiry,
                            UnitOfMeasure = l.UnitOfMeasure,
                            VariantCode = l.VariantCode,
                            OrigLine = validOrigLine,
                            ApplyFromIleNo = applyIle,
                            Dept = l.Dept,
                            Project = l.Project
                        });
                    }
                }

                if (gl.Post(d) is { } err)
                {
                    gl.Docs.Remove(d);
                    throw new ValidationDomainException(err);
                }
                return d;
    }

    public static (int ApplicationNo, CvEntry CreditMemoEntry) ApplyCreditMemo(GlBook gl, string docNo, ApplyCreditMemoReq r)
    {
        if (r.Targets == null || r.Targets.Count == 0)
            throw new ValidationDomainException(L.T("At least one invoice or ledger entry to apply must be given"));

        // Allow passing either the posted SCM/PCM number or the draft SCMD/PCMD number once posted.
        var resolvedNo = docNo.Trim();
        var maybeDraft = gl.M.NoteDrafts.ByNo(resolvedNo, true);
        if (maybeDraft != null)
        {
            if (maybeDraft.Status != NoteStatus.Posted || string.IsNullOrWhiteSpace(maybeDraft.PostedDocNo))
                throw new ValidationDomainException(L.T("{0} is not posted yet and cannot be applied", maybeDraft.No));
            resolvedNo = maybeDraft.PostedDocNo;
        }

        var cmDoc = gl.Doc(resolvedNo) ?? throw new NotFoundDomainException(L.T("Posted credit memo not found: {0}", resolvedNo));
        if (!cmDoc.Posted || cmDoc.Kind is not (GlKind.SalesCreditMemo or GlKind.PurchaseCreditMemo))
            throw new ValidationDomainException(L.T("{0} is not a posted sales or purchase credit memo", cmDoc.No));

        var side = cmDoc.Kind == GlKind.SalesCreditMemo ? CvSide.Customer : CvSide.Vendor;
        var cmEntry = gl.CvEntries.OfDoc(cmDoc.Id, cmDoc.No, side).FirstOrDefault()
            ?? throw new NotFoundDomainException(L.T("No {1} ledger entry found for {0}", cmDoc.No, side.Text()));
        if (!cmEntry.Open || cmEntry.Remaining == 0m)
            throw new ValidationDomainException(L.T("{0} has been fully applied and settled", cmDoc.No));

        var entries = new List<ApplyEntryReq>();
        foreach (var t in r.Targets)
        {
            CvEntry targetEntry;
            if (t.EntryNo is int eno && eno > 0)
            {
                targetEntry = gl.Cv(side, eno);
            }
            else if (!string.IsNullOrWhiteSpace(t.DocNo))
            {
                var targetDocNo = t.DocNo.Trim();
                targetEntry = gl.CvEntries.OfSide(side).FirstOrDefault(e => e.DocNo.Equals(targetDocNo, StringComparison.OrdinalIgnoreCase) && e.Open)
                    ?? throw new NotFoundDomainException(L.T("No open {0} document entry found: {1}", side.Text(), targetDocNo));
            }
            else
            {
                throw new ValidationDomainException(L.T("Every application target must give docNo or entryNo"));
            }
            entries.Add(new ApplyEntryReq(targetEntry.No, t.Amount));
        }

        var appNo = gl.PostApplication(new ApplyReq(side == CvSide.Customer ? "customer" : "vendor", cmEntry.No, entries, r.Date));
        return (appNo, cmEntry);
    }

    public static decimal EstimateDraftAmount(NoteDraft draft) =>
        draft.Lines.Sum(l => Math.Abs(l.Amount > 0m ? l.Amount : l.Qty * l.UnitPrice));

    public static decimal EstimateReqAmount(NoteDraftReq r) =>
        (r.Lines ?? []).Sum(l =>
        {
            if (l.Amount is > 0m) return l.Amount.Value;
            var qty = l.Qty is > 0m ? l.Qty.Value : 1m;
            return Math.Abs(qty * (l.UnitPrice ?? 0m) * (100m - (l.LineDiscountPct ?? 0m)) / 100m);
        });
}

// ---------- Return Order Operations (SRO / PRO) ----------

public static class ReturnOrderOps
{
    static int NextNo(BcMaster m, ReturnOrderSide side)
    {
        return m.ReturnOrders.NextSeq(side.Prefix(), true);
    }

    public static ReturnOrder Order(BcMaster m, string no) =>
        m.ReturnOrders.ByNo(no, true)
        ?? throw new NotFoundDomainException(L.T("Return order not found: {0}", no));

    static ReturnOrder OpenOrder(BcMaster m, string no, ReturnOrderSide? expectedSide = null)
    {
        var o = Order(m, no);
        if (expectedSide is { } es && o.Side != es)
            throw new ValidationDomainException(L.T("{0} is {1} and cannot be {2}", o.No, o.Side.Text(), es.Text()));
        if (o.Status != ReturnOrderStatus.Open)
            throw new ValidationDomainException(L.T("{0} is already completed", o.No));
        return o;
    }

    static GlDoc Guarded(GlBook gl, ReturnOrder o, Func<GlDoc> post)
    {
        var before = JsonSerializer.Serialize(o);
        try { return gl.Atomic(post); }
        catch
        {
            var back = JsonSerializer.Deserialize<ReturnOrder>(before)!;
            o.Lines = back.Lines;
            o.PostedDocs = back.PostedDocs;
            o.Status = back.Status;
            throw;
        }
    }

    static List<(ReturnOrderLine Line, decimal Qty, ReturnActionLineReq? Req)> Pick(
        ReturnOrder o, List<ReturnActionLineReq>? given, Func<ReturnOrderLine, decimal> open, string what)
    {
        if (given == null || given.Count == 0)
            return o.Lines.Where(l => open(l) > 0m).Select(l => (l, open(l), (ReturnActionLineReq?)null)).ToList();

        var picked = new List<(ReturnOrderLine, decimal, ReturnActionLineReq?)>();
        foreach (var g in given.Where(x => x.Qty != 0m))
        {
            var l = o.Lines.FirstOrDefault(x => x.LineNo == g.LineNo)
                ?? throw new ValidationDomainException(L.T("{0} has no line {1}", o.No, g.LineNo));
            if (g.Qty < 0m) throw new ValidationDomainException(L.T("Line {0}: {1} quantity cannot be less than 0", g.LineNo, what));
            if (g.Qty > open(l)) throw new ValidationDomainException(L.T("Line {0}: at most {1} {2:0.####} more", g.LineNo, what, open(l)));
            picked.Add((l, g.Qty, g));
        }
        return picked;
    }

    public static ReturnOrder NewReturnOrder(GlBook gl, ReturnOrderReq r)
    {
        var m = gl.M;
        m.RequireTradeFeature(TradeFeature.ReturnOrders, L.T("Issue credit memo directly"));
        var side = ReturnOrderText.ParseSide(r.Side);
        var isSales = side == ReturnOrderSide.SalesReturn;
        var use = isSales ? TaxUse.Sale : TaxUse.Purchase;
        var date = (r.Date ?? gl.Today()).Date;
        NoteOps.RequireReason(m, r.ReasonCode);

        GlDoc? orig = null;
        if (!string.IsNullOrWhiteSpace(r.OrigInvoiceNo))
        {
            orig = gl.Doc(r.OrigInvoiceNo.Trim()) ?? throw new NotFoundDomainException(L.T("Original invoice not found: {0}", r.OrigInvoiceNo));
            if (!orig.Posted) throw new ValidationDomainException(L.T("Original invoice {0} is not posted yet", orig.No));
            var expectedKind = isSales ? GlKind.SalesInvoice : GlKind.PurchaseInvoice;
            if (orig.Kind != expectedKind)
                throw new ValidationDomainException(L.T("{0} can only refer to {1} ({2} is {3})", side.Text(), expectedKind.Text(), orig.No, orig.Kind.Text()));
        }

        Contact contact;
        if (!string.IsNullOrWhiteSpace(r.Contact))
        {
            var key = r.Contact.Trim();
            contact = m.Contacts.ByNameOrCodeIgnoreCase(key)
                      ?? GlOps.NamedContact(m.Contacts, key, isSales ? L.T("Customer") : L.T("Vendor"));
        }
        else if (orig != null)
        {
            contact = m.ContactById(orig.ContactId) ?? throw new NotFoundDomainException(L.T("Customer/vendor #{0} of the original invoice not found", orig.ContactId));
        }
        else
        {
            throw new ValidationDomainException(L.T("A customer/vendor (contact) or an original invoice no. (origInvoiceNo) must be given"));
        }

        if (isSales && !contact.IsCustomer) throw new ValidationDomainException(L.T("{0} is not a customer", contact.Name));
        if (!isSales && !contact.IsVendor) throw new ValidationDomainException(L.T("{0} is not a vendor", contact.Name));

        var currency = r.CurrencyCode ?? orig?.Currency ?? contact.Currency;
        if (currency != "") gl.Cur(currency);

        var locId = !string.IsNullOrWhiteSpace(r.Location)
            ? m.RequireLocationId(r.Location, L.T("{0} created", side.Text()))
            : orig != null && orig.LocationId != 0
                ? LocationId.From(orig.LocationId)
                : m.RequireLocationId(null, L.T("{0} created", side.Text()));

        var orderLines = new List<ReturnOrderLine>();
        if (r.Lines == null || r.Lines.Count == 0)
        {
            if (orig == null) throw new ValidationDomainException(L.T("{0} needs at least one item detail line", side.Text()));
            var returned = gl.ReturnedQtys(orig);
            for (var i = 0; i < orig.Lines.Count; i++)
            {
                var ol = orig.Lines[i];
                if (ol.ChargeNo != null || ol.ItemId == 0) continue;
                var item = m.ItemById(ol.ItemId)!;
                if (item.Type != ItemType.Inventory) continue;
                var rem = Math.Abs(ol.Qty) - returned.GetValueOrDefault(i);
                if (rem <= 0m) continue;
                var origIleNo = ol.ShipmentIleNo != 0 ? ol.ShipmentIleNo
                    : ol.ReceiptIleNo != 0 ? ol.ReceiptIleNo
                    : ol.IleNo;
                orderLines.Add(new ReturnOrderLine
                {
                    LineNo = orderLines.Count + 1,
                    ItemId = item.Id,
                    Qty = rem,
                    UnitPrice = ol.Price,
                    LineDiscountPct = ol.LineDiscountPct,
                    TaxIds = ol.TaxIds.ToList(),
                    OrigIleNo = origIleNo,
                    OrigLine = i,
                    LotNo = ol.LotNo,
                    SerialNo = ol.SerialNo,
                    Expiry = ol.Expiry,
                    UnitOfMeasure = ol.UnitOfMeasure ?? item.Unit,
                    VariantCode = ol.VariantCode
                });
            }
            if (orderLines.Count == 0)
                throw new ValidationDomainException(L.T("Original invoice {0} has no returnable inventory item lines", orig.No));
        }
        else
        {
            foreach (var rl in r.Lines)
            {
                var item = GlOps.FindItem(m, rl.Item.Trim());
                if (item.Type != ItemType.Inventory)
                    throw new ValidationDomainException(L.T("{0} is not an inventory item: return orders only handle returns of inventory items (use a credit memo for non-inventory allowances)", item.Name));
                if (rl.Qty <= 0m) throw new ValidationDomainException(L.T("The return quantity of {0} must be greater than 0", item.Name));
                if (item.Blocked) throw new ValidationDomainException(L.T("Item {0} is blocked", item.Name));

                // Match original invoice line automatically when OrigInvoiceNo is provided
                int matchedIdx = -1;
                GlLine? matchedOl = null;
                if (orig != null)
                {
                    for (var i = 0; i < orig.Lines.Count; i++)
                    {
                        var ol = orig.Lines[i];
                        if (ol.ItemId != item.Id || ol.ChargeNo != null) continue;
                        if (rl.Serial != null && !string.Equals(ol.SerialNo, rl.Serial, StringComparison.OrdinalIgnoreCase)) continue;
                        if (rl.Lot != null && !string.Equals(ol.LotNo, rl.Lot, StringComparison.OrdinalIgnoreCase)) continue;
                        matchedIdx = i;
                        matchedOl = ol;
                        break;
                    }
                }

                var origIleNo = rl.OrigIleNo ?? (matchedOl != null
                    ? (matchedOl.ShipmentIleNo != 0 ? matchedOl.ShipmentIleNo
                        : matchedOl.ReceiptIleNo != 0 ? matchedOl.ReceiptIleNo
                        : matchedOl.IleNo)
                    : 0);

                var price = rl.UnitPrice ?? matchedOl?.Price ?? (isSales
                    ? gl.PriceFor(OrderSide.Sales, item, contact.Id, currency, rl.Qty, date) ?? gl.EffectivePriceIn(item, currency, date)
                    : gl.ResolvePurchasePrice(item, contact.Id, currency, rl.Qty, date));

                var taxIds = rl.Taxes != null
                    ? rl.Taxes.Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => m.TaxByCode(x.Trim()).Id).Distinct().ToList()
                    : matchedOl != null
                        ? matchedOl.TaxIds.ToList()
                        : m.ResolveTaxes(isSales ? item.SalesTaxIds : item.PurchaseTaxIds, contact, use).Select(t => t.Id).ToList();

                orderLines.Add(new ReturnOrderLine
                {
                    LineNo = orderLines.Count + 1,
                    ItemId = item.Id,
                    Qty = rl.Qty,
                    UnitPrice = price,
                    LineDiscountPct = rl.LineDiscountPct != null || rl.UnitPrice != null ? GlBook.DiscPct(rl.LineDiscountPct) : matchedOl?.LineDiscountPct ?? 0,
                    TaxIds = taxIds,
                    OrigIleNo = origIleNo,
                    OrigLine = matchedIdx,
                    LotNo = rl.Lot ?? matchedOl?.LotNo,
                    SerialNo = rl.Serial ?? matchedOl?.SerialNo,
                    Expiry = rl.Expiry ?? matchedOl?.Expiry,
                    UnitOfMeasure = rl.UnitOfMeasure ?? matchedOl?.UnitOfMeasure ?? item.Unit,
                    VariantCode = rl.VariantCode ?? matchedOl?.VariantCode
                });
            }
        }

        var order = new ReturnOrder
        {
            Id = m.NextId(),
            No = $"{side.Prefix()}-{NextNo(m, side):000}",
            Side = side,
            ContactId = ContactId.From(contact.Id),
            Date = date,
            DocumentDate = r.DocumentDate?.Date,
            LocationId = locId,
            Currency = currency,
            CurrencyRate = GlBook.EnteredRate(r.CurrencyRate, currency),
            PricesIncludeTax = r.PricesIncludeTax ?? orig?.PricesIncludeTax ?? false,
            Salesperson = r.Salesperson != null ? GlBook.PersonCode(m, r.Salesperson) : orig?.Salesperson,
            ShipTo = r.ShipTo != null ? GlBook.AddressText(r.ShipTo) : orig?.ShipTo,
            BillTo = r.BillTo != null ? GlBook.AddressText(r.BillTo) : orig?.BillTo,
            ExtDocNo = r.ExternalDocNo?.Trim() ?? orig?.ExtDocNo ?? "",
            OrigInvoiceNo = orig?.No ?? "",
            ReasonCode = r.ReasonCode?.Trim() ?? "",
            ExactCostReversing = r.ExactCostReversing,
            Dept = string.IsNullOrWhiteSpace(r.Dept) ? null : r.Dept.Trim(),
            Project = string.IsNullOrWhiteSpace(r.Project) ? null : r.Project.Trim(),
            VatDate = r.VatDate?.Date,
            Comment = r.Comment?.Trim() ?? "",
            Status = ReturnOrderStatus.Open,
            Lines = orderLines
        };
        m.ReturnOrders.Add(order);
        DraftLog.Created(m, L.T("Return order"), order.No);
        return order;
    }

    /// Save a return order (the page saves as it is filled in): no empty = create, otherwise change this return order that has not been received / shipped / credit-memoed. The party, item and quantity may be empty at first,
    /// and are only checked at receipt / shipment / credit memo (CheckForAction); what is filled in must be recognizable (the original invoice is a posted invoice of this side, the party, warehouse, currency, reason code,
    /// inventory item, tax code). When a line gives the original invoice line (OrigLine, from 0) the original item entry number, unit price and tax are taken from that line; when not given it is the same as NewReturnOrder:
    /// the first line on the original invoice by item. Unit price not filled in: the original invoice line's unit price, otherwise the price list / default price; tax not given (null): the original invoice line's tax, otherwise the item's default tax.
    public static ReturnOrder SaveReturnOrder(GlBook gl, string? no, ReturnOrderReq r)
    {
        var m = gl.M;
        var side = ReturnOrderText.ParseSide(r.Side);
        ReturnOrder? o = null;
        if (!string.IsNullOrWhiteSpace(no))
        {
            o = Order(m, no);
            DraftVersion.Check(o.Version, r.Version);
            if (o.Side != side) throw new ValidationDomainException(L.T("{0} is {1}", o.No, o.Side.Text()));
            if (!o.Editable) throw new ValidationDomainException(L.T("{0} has been received / shipped or credited and can no longer be changed", o.No));
        }
        else m.RequireTradeFeature(TradeFeature.ReturnOrders, L.T("Issue credit memo directly"));
        var isSales = side == ReturnOrderSide.SalesReturn;
        var use = isSales ? TaxUse.Sale : TaxUse.Purchase;
        var date = (r.Date ?? o?.Date ?? gl.Today()).Date;
        NoteOps.RequireReason(m, r.ReasonCode);

        GlDoc? orig = null;
        if (!string.IsNullOrWhiteSpace(r.OrigInvoiceNo))
        {
            orig = gl.Doc(r.OrigInvoiceNo.Trim()) ?? throw new NotFoundDomainException(L.T("Original invoice not found: {0}", r.OrigInvoiceNo));
            if (!orig.Posted) throw new ValidationDomainException(L.T("Original invoice {0} is not posted yet", orig.No));
            var expectedKind = isSales ? GlKind.SalesInvoice : GlKind.PurchaseInvoice;
            if (orig.Kind != expectedKind)
                throw new ValidationDomainException(L.T("{0} can only refer to {1} ({2} is {3})", side.Text(), expectedKind.Text(), orig.No, orig.Kind.Text()));
        }

        Contact? contact = null;
        if (!string.IsNullOrWhiteSpace(r.Contact))
        {
            var key = r.Contact.Trim();
            contact = m.Contacts.ByNameOrCodeIgnoreCase(key)
                      ?? GlOps.NamedContact(m.Contacts, key, isSales ? L.T("Customer") : L.T("Vendor"));
            if (isSales && !contact.IsCustomer) throw new ValidationDomainException(L.T("{0} is not a customer", contact.Name));
            if (!isSales && !contact.IsVendor) throw new ValidationDomainException(L.T("{0} is not a vendor", contact.Name));
        }

        var currency = r.CurrencyCode ?? orig?.Currency ?? contact?.Currency ?? "";
        if (currency != "") gl.Cur(currency);
        var locId = !string.IsNullOrWhiteSpace(r.Location)
            ? m.RequireLocationId(r.Location, L.T("{0} saved", side.Text()))
            : m.DefaultLocationForNew != 0 ? LocationId.From(m.DefaultLocationForNew) : LocationId.None;

        var lines = new List<ReturnOrderLine>();
        foreach (var rl in r.Lines ?? [])
        {
            var n = lines.Count + 1;
            if (rl.Qty < 0m) throw new ValidationDomainException(L.T("Line {0}: return quantity cannot be less than 0", n));
            if (rl.UnitPrice is < 0m) throw new ValidationDomainException(L.T("Line {0}: unit price cannot be less than 0", n));
            var item = string.IsNullOrWhiteSpace(rl.Item) ? null : GlOps.FindItem(m, rl.Item.Trim());
            if (item != null && item.Type != ItemType.Inventory)
                throw new ValidationDomainException(L.T("{0} is not an inventory item: return orders only handle returns of inventory items (use a credit memo for non-inventory allowances)", item.Name));
            var was = o?.Lines.FirstOrDefault(x => x.LineNo == n);

            var matchedIdx = -1;
            GlLine? matchedOl = null;
            if (orig != null && item != null)
            {
                if (rl.OrigLine is int oi && oi >= 0 && oi < orig.Lines.Count && orig.Lines[oi].ItemId == item.Id && orig.Lines[oi].ChargeNo == null)
                {
                    matchedIdx = oi;
                    matchedOl = orig.Lines[oi];
                }
                else if (rl.OrigLine == null)
                {
                    for (var i = 0; i < orig.Lines.Count; i++)
                    {
                        var ol = orig.Lines[i];
                        if (ol.ItemId != item.Id || ol.ChargeNo != null) continue;
                        if (rl.Serial != null && !string.Equals(ol.SerialNo, rl.Serial, StringComparison.OrdinalIgnoreCase)) continue;
                        if (rl.Lot != null && !string.Equals(ol.LotNo, rl.Lot, StringComparison.OrdinalIgnoreCase)) continue;
                        matchedIdx = i;
                        matchedOl = ol;
                        break;
                    }
                }
            }

            var origIleNo = item == null ? 0 : rl.OrigIleNo ?? (matchedOl != null
                ? (matchedOl.ShipmentIleNo != 0 ? matchedOl.ShipmentIleNo
                    : matchedOl.ReceiptIleNo != 0 ? matchedOl.ReceiptIleNo
                    : matchedOl.IleNo)
                : 0);
            var qtyForPrice = rl.Qty > 0m ? rl.Qty : 1m;
            var price = item == null ? 0m
                : rl.UnitPrice
                  ?? (was != null && was.ItemId == item.Id && was.UnitPrice != 0m ? was.UnitPrice : (decimal?)null)
                  ?? matchedOl?.Price
                  ?? (isSales
                      ? gl.PriceFor(OrderSide.Sales, item, contact?.Id ?? 0, currency, qtyForPrice, date) ?? gl.EffectivePriceIn(item, currency, date)
                      : gl.ResolvePurchasePrice(item, contact?.Id ?? 0, currency, qtyForPrice, date));
            var taxIds = rl.Taxes != null
                ? rl.Taxes.Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => m.TaxByCode(x.Trim()).Id).Distinct().ToList()
                : item == null ? new List<int>()
                : matchedOl != null ? matchedOl.TaxIds.ToList()
                : m.ResolveTaxes(isSales ? item.SalesTaxIds : item.PurchaseTaxIds, contact, use).Select(t => t.Id).ToList();

            lines.Add(new ReturnOrderLine
            {
                LineNo = n,
                ItemId = item?.Id ?? 0,
                Qty = rl.Qty,
                UnitPrice = price,
                LineDiscountPct = rl.LineDiscountPct != null || rl.UnitPrice != null ? GlBook.DiscPct(rl.LineDiscountPct) : matchedOl?.LineDiscountPct ?? 0,
                TaxIds = taxIds,
                OrigIleNo = origIleNo,
                OrigLine = matchedIdx,
                LotNo = string.IsNullOrWhiteSpace(rl.Lot) ? null : rl.Lot.Trim(),
                SerialNo = string.IsNullOrWhiteSpace(rl.Serial) ? null : rl.Serial.Trim(),
                Expiry = rl.Expiry,
                UnitOfMeasure = string.IsNullOrWhiteSpace(rl.UnitOfMeasure) ? item?.Unit : rl.UnitOfMeasure.Trim(),
                VariantCode = string.IsNullOrWhiteSpace(rl.VariantCode) ? null : rl.VariantCode.Trim()
            });
        }

        Dictionary<string, string?>? before = null;
        if (o == null)
        {
            o = new ReturnOrder { Id = m.NextId(), No = $"{side.Prefix()}-{NextNo(m, side):000}", Side = side, Status = ReturnOrderStatus.Open };
            m.ReturnOrders.Add(o);
        }
        else before = DraftLog.Snap(m, o);
        o.ContactId = contact == null ? ContactId.None : ContactId.From(contact.Id);
        o.Date = date;
        o.DocumentDate = r.DocumentDate?.Date;
        o.LocationId = locId;
        o.Currency = currency;
        o.CurrencyRate = GlBook.EnteredRate(r.CurrencyRate, currency);
        o.PricesIncludeTax = r.PricesIncludeTax == true;
        o.Salesperson = GlBook.PersonCode(m, r.Salesperson);
        o.ShipTo = GlBook.AddressText(r.ShipTo); o.BillTo = GlBook.AddressText(r.BillTo);
        o.ExtDocNo = r.ExternalDocNo?.Trim() ?? "";
        o.OrigInvoiceNo = orig?.No ?? "";
        o.ReasonCode = r.ReasonCode?.Trim() ?? "";
        o.ExactCostReversing = r.ExactCostReversing;
        o.Dept = string.IsNullOrWhiteSpace(r.Dept) ? null : r.Dept.Trim();
        o.Project = string.IsNullOrWhiteSpace(r.Project) ? null : r.Project.Trim();
        o.VatDate = r.VatDate?.Date;
        o.Comment = r.Comment?.Trim() ?? "";
        o.Lines = lines;
        if (before == null) DraftLog.Created(m, L.T("Return order"), o.No);
        else { o.Version++; DraftLog.Changed(m, L.T("Return order"), o.No, before, o); }
        return o;
    }

    /// Delete a return order: only one not yet received / shipped / credit-memoed.
    public static ReturnOrder DeleteReturnOrder(BcMaster m, string no)
    {
        var o = Order(m, no);
        if (!o.Editable) throw new ValidationDomainException(L.T("{0} has been received / shipped or credited and cannot be deleted", o.No));
        m.ReturnOrders.Remove(o);
        DraftLog.Deleted(m, L.T("Return order"), o.No);
        return o;
    }

    /// What is checked before receipt / shipment / credit memo (not when saving): the party, warehouse, at least one line, each line has an item picked and quantity above 0, unit price not below 0, the reason code exists.
    static void CheckForAction(GlBook gl, ReturnOrder o, string? reasonOverride)
    {
        var m = gl.M;
        if (o.ContactId.IsNone || m.ContactById(o.ContactId) == null)
            throw new ValidationDomainException(L.T("{0}: select {1}", o.No, (o.Side == ReturnOrderSide.SalesReturn ? L.T("Customer") : L.T("Vendor"))));
        if (o.LocationId.IsNone) throw new ValidationDomainException(L.T("{0}: select a warehouse", o.No));
        if (o.Lines.Count == 0) throw new ValidationDomainException(L.T("{0} has no return lines", o.No));
        foreach (var l in o.Lines)
        {
            var item = m.ItemById(l.ItemId) ?? throw new ValidationDomainException(L.T("Line {0}: select an item", l.LineNo));
            if (l.Qty <= 0m) throw new ValidationDomainException(L.T("Line {0}: the return quantity of {1} must be greater than 0", l.LineNo, item.Name));
        }
        NoteOps.RequireReason(m, string.IsNullOrWhiteSpace(reasonOverride) ? o.ReasonCode : reasonOverride);
    }

    /// Sales Return Order -> posts Sales Return Receipt (SRR-xxx): inbound inventory + expected cost (DR 1409 / CR 1406).
    public static GlDoc ReceiveSalesReturn(GlBook gl, string no, ReturnActionReq? r = null)
    {
        var m = gl.M;
        var o = OpenOrder(m, no, ReturnOrderSide.SalesReturn);
        CheckForAction(gl, o, r?.ReasonCode);
        var picks = Pick(o, r?.Lines, l => l.Qty - l.QtyReturned, L.T("Return receipt"));
        if (picks.Count == 0) throw new ValidationDomainException(L.T("{0} has no return lines waiting to be received", o.No));

        return Guarded(gl, o, () =>
        {
            var postDate = (r?.Date ?? gl.Today()).Date;
            var d = gl.NewDoc(GlKind.SalesReturnReceipt, postDate);
            d.DocumentDate = GlBook.DocDate(o.DocumentDate, postDate);
            d.ContactId = o.ContactId;
            d.LocationId = o.LocationId;
            d.Currency = o.Currency;
            d.EnteredRate = GlBook.EnteredRate(o.CurrencyRate, o.Currency);
            d.Salesperson = o.Salesperson;
            d.ShipTo = o.ShipTo; d.BillTo = o.BillTo;
            d.Dept = o.Dept;
            d.Project = o.Project;
            d.Comment = o.Comment;
            d.ExtDocNo = string.IsNullOrWhiteSpace(r?.ExternalDocNo) ? o.ExtDocNo : r.ExternalDocNo.Trim();
            var reason = string.IsNullOrWhiteSpace(r?.ReasonCode) ? o.ReasonCode : r.ReasonCode.Trim();
            d.ReasonCode = reason == "" ? null : reason;
            d.OriginalDocNo = o.OrigInvoiceNo;
            d.Origin = $"{o.Side.Text()} {o.No}";

            foreach (var (line, qty, rq) in picks)
            {
                var item = m.ItemById(line.ItemId)!;
                var lot = rq?.Lot ?? line.LotNo;
                var serial = rq?.Serial ?? line.SerialNo;
                var expiry = rq?.Expiry ?? line.Expiry;
                var given = lot != null || serial != null
                    ? new List<TrackReq> { new(lot, serial, expiry, Math.Abs(qty)) }
                    : null;
                var parts = gl.TrackingParts(item, qty, inbound: true, d.LocationId, given);
                foreach (var part in parts)
                {
                    d.Lines.Add(new GlLine
                    {
                        ItemId = ItemId.From(item.Id),
                        Qty = part.Qty,
                        Price = line.UnitPrice, LineDiscountPct = line.LineDiscountPct,
                        Memo = L.T("{0} line {1}", o.No, line.LineNo),
                        LotNo = part.Lot,
                        SerialNo = part.Serial,
                        Expiry = part.Expiry,
                        UnitOfMeasure = line.UnitOfMeasure,
                        VariantCode = line.VariantCode,
                        ApplyFromIleNo = o.ExactCostReversing ? line.OrigIleNo : 0
                    });
                }
            }

            if (gl.Post(d) is { } err) { gl.Docs.Remove(d); throw new ValidationDomainException(err); }

            var idx = 0;
            foreach (var (line, qty, _) in picks)
            {
                var left = qty;
                while (left > 0m && idx < d.Lines.Count)
                {
                    var dl = d.Lines[idx];
                    line.ReceiptsOrShipments.Add(new ReturnFulfillmentRef
                    {
                        DocNo = d.No,
                        LineNo = idx + 1,
                        IleNo = dl.IleNo,
                        Qty = dl.Qty
                    });
                    left -= dl.Qty;
                    idx++;
                }
                line.QtyReturned += qty;
            }
            o.PostedDocs.Add(d.No);
            return d;
        });
    }

    /// Purchase Return Order -> posts Purchase Return Shipment (PRS-xxx): outbound inventory + expected cost (CR 1409 / DR 220202).
    public static GlDoc ShipPurchaseReturn(GlBook gl, string no, ReturnActionReq? r = null)
    {
        var m = gl.M;
        var o = OpenOrder(m, no, ReturnOrderSide.PurchaseReturn);
        CheckForAction(gl, o, r?.ReasonCode);
        var picks = Pick(o, r?.Lines, l => l.Qty - l.QtyReturned, L.T("Return shipment"));
        if (picks.Count == 0) throw new ValidationDomainException(L.T("{0} has no return lines waiting to be shipped", o.No));

        return Guarded(gl, o, () =>
        {
            var postDate = (r?.Date ?? gl.Today()).Date;
            var d = gl.NewDoc(GlKind.PurchaseReturnShipment, postDate);
            d.DocumentDate = GlBook.DocDate(o.DocumentDate, postDate);
            d.ContactId = o.ContactId;
            d.LocationId = o.LocationId;
            d.Currency = o.Currency;
            d.EnteredRate = GlBook.EnteredRate(o.CurrencyRate, o.Currency);
            d.Salesperson = o.Salesperson;
            d.ShipTo = o.ShipTo; d.BillTo = o.BillTo;
            d.Dept = o.Dept;
            d.Project = o.Project;
            d.Comment = o.Comment;
            d.ExtDocNo = string.IsNullOrWhiteSpace(r?.ExternalDocNo) ? o.ExtDocNo : r.ExternalDocNo.Trim();
            var reason = string.IsNullOrWhiteSpace(r?.ReasonCode) ? o.ReasonCode : r.ReasonCode.Trim();
            d.ReasonCode = reason == "" ? null : reason;
            d.OriginalDocNo = o.OrigInvoiceNo;
            d.Origin = $"{o.Side.Text()} {o.No}";

            foreach (var (line, qty, rq) in picks)
            {
                var item = m.ItemById(line.ItemId)!;
                var lot = rq?.Lot ?? line.LotNo;
                var serial = rq?.Serial ?? line.SerialNo;
                var expiry = rq?.Expiry ?? line.Expiry;
                var given = lot != null || serial != null
                    ? new List<TrackReq> { new(lot, serial, expiry, Math.Abs(qty)) }
                    : null;
                var parts = gl.TrackingParts(item, qty, inbound: false, d.LocationId, given);
                foreach (var part in parts)
                {
                    d.Lines.Add(new GlLine
                    {
                        ItemId = ItemId.From(item.Id),
                        Qty = part.Qty,
                        Price = line.UnitPrice, LineDiscountPct = line.LineDiscountPct,
                        Memo = L.T("{0} line {1}", o.No, line.LineNo),
                        LotNo = part.Lot,
                        SerialNo = part.Serial,
                        Expiry = part.Expiry,
                        UnitOfMeasure = line.UnitOfMeasure,
                        VariantCode = line.VariantCode,
                        ApplyFromIleNo = o.ExactCostReversing ? line.OrigIleNo : 0
                    });
                }
            }

            if (gl.Post(d) is { } err) { gl.Docs.Remove(d); throw new ValidationDomainException(err); }

            var idx = 0;
            foreach (var (line, qty, _) in picks)
            {
                var left = qty;
                while (left > 0m && idx < d.Lines.Count)
                {
                    var dl = d.Lines[idx];
                    line.ReceiptsOrShipments.Add(new ReturnFulfillmentRef
                    {
                        DocNo = d.No,
                        LineNo = idx + 1,
                        IleNo = dl.IleNo,
                        Qty = dl.Qty
                    });
                    left -= dl.Qty;
                    idx++;
                }
                line.QtyReturned += qty;
            }
            o.PostedDocs.Add(d.No);
            return d;
        });
    }

    /// Undo Sales Return Receipt (whole or partial): reverses expected cost (CR 1409 / DR 1406) with zero 1901 pollution and updates SRO QtyReturned.
    public static GlDoc UndoReturnReceipt(GlBook gl, string receiptNo, UndoLinesReq? r = null)
    {
        var srr = gl.Doc(receiptNo) ?? throw new NotFoundDomainException(L.T("Sales return receipt not found: {0}", receiptNo));
        if (srr.Kind != GlKind.SalesReturnReceipt || !srr.Posted)
            throw new ValidationDomainException(L.T("{0} is not a posted sales return receipt", receiptNo));
        if (srr.AppliesToDocId != 0)
            throw new ValidationDomainException(L.T("{0} is itself an undo document and cannot be undone again", receiptNo));

        var partialLines = r?.Lines is { Count: > 0 } ? r.Lines : null;
        var orders = gl.M.ReturnOrders.OfFulfilmentDoc(srr.No).ToList();
        var before = orders.Select(o => JsonSerializer.Serialize(o)).ToList();
        try
        {
            return gl.Atomic(() =>
            {
                var undoByLine = partialLines != null
                    ? partialLines.ToDictionary(x => x.LineNo, x => x.Qty)
                    : Enumerable.Range(1, srr.Lines.Count).ToDictionary(i => i, i =>
                    {
                        var ile = gl.Iles.Get(srr.Lines[i - 1].IleNo);
                        return ile.Qty - gl.Values.OfIle(ile.No).Sum(v => v.InvoicedQty);
                    });

                var effectivePartial = partialLines ?? undoByLine.Where(kv => kv.Value > 0m)
                    .Select(kv => new GlBook.ReturnLineReq(kv.Key, kv.Value)).ToList();
                if (effectivePartial.Count == 0)
                    throw new ValidationDomainException(L.T("{0} has no uncredited return receipt lines that can be undone", srr.No));

                var d = gl.Correction(srr, (r?.Date ?? srr.Date).Date, effectivePartial);
                d.Correction = gl.CorrectionDefault;
                d.ReasonCode = r?.ReasonCode;
                d.Origin = partialLines == null ? L.T("Undo sales return receipt {0}", srr.No) : L.T("Partially undo sales return receipt {0}", srr.No);
                if (gl.Post(d) is { } err) { gl.Docs.Remove(d); throw new ValidationDomainException(err); }

                foreach (var line in orders.SelectMany(o => o.Lines))
                {
                    foreach (var rf in line.ReceiptsOrShipments.Where(x => x.DocNo.Equals(srr.No, StringComparison.OrdinalIgnoreCase)))
                    {
                        if (!undoByLine.TryGetValue(rf.LineNo, out var uQty) || uQty <= 0m) continue;
                        rf.QtyUndone += uQty;
                        line.QtyReturned -= uQty;
                    }
                }
                foreach (var o in orders)
                {
                    o.PostedDocs.Add(d.No);
                    if (o.Status == ReturnOrderStatus.Completed && o.Lines.Any(l => l.QtyCredited < l.Qty))
                        o.Status = ReturnOrderStatus.Open;
                }
                return d;
            });
        }
        catch
        {
            for (var i = 0; i < orders.Count; i++)
            {
                var back = JsonSerializer.Deserialize<ReturnOrder>(before[i])!;
                orders[i].Lines = back.Lines;
                orders[i].PostedDocs = back.PostedDocs;
                orders[i].Status = back.Status;
            }
            throw;
        }
    }

    /// Undo Purchase Return Shipment (whole or partial): reverses expected cost (DR 1409 / CR 220202) with zero 1901 pollution and updates PRO QtyReturned.
    public static GlDoc UndoReturnShipment(GlBook gl, string shipmentNo, UndoLinesReq? r = null)
    {
        var prs = gl.Doc(shipmentNo) ?? throw new NotFoundDomainException(L.T("Purchase return shipment not found: {0}", shipmentNo));
        if (prs.Kind != GlKind.PurchaseReturnShipment || !prs.Posted)
            throw new ValidationDomainException(L.T("{0} is not a posted purchase return shipment", shipmentNo));
        if (prs.AppliesToDocId != 0)
            throw new ValidationDomainException(L.T("{0} is itself an undo document and cannot be undone again", shipmentNo));

        var partialLines = r?.Lines is { Count: > 0 } ? r.Lines : null;
        var orders = gl.M.ReturnOrders.OfFulfilmentDoc(prs.No).ToList();
        var before = orders.Select(o => JsonSerializer.Serialize(o)).ToList();
        try
        {
            return gl.Atomic(() =>
            {
                var undoByLine = partialLines != null
                    ? partialLines.ToDictionary(x => x.LineNo, x => x.Qty)
                    : Enumerable.Range(1, prs.Lines.Count).ToDictionary(i => i, i =>
                    {
                        var ile = gl.Iles.Get(prs.Lines[i - 1].IleNo);
                        return Math.Abs(ile.Qty) - Math.Abs(gl.Values.OfIle(ile.No).Sum(v => v.InvoicedQty));
                    });

                var effectivePartial = partialLines ?? undoByLine.Where(kv => kv.Value > 0m)
                    .Select(kv => new GlBook.ReturnLineReq(kv.Key, kv.Value)).ToList();
                if (effectivePartial.Count == 0)
                    throw new ValidationDomainException(L.T("{0} has no uncredited return shipment lines that can be undone", prs.No));

                var d = gl.Correction(prs, (r?.Date ?? prs.Date).Date, effectivePartial);
                d.Correction = gl.CorrectionDefault;
                d.ReasonCode = r?.ReasonCode;
                d.Origin = partialLines == null ? L.T("Undo purchase return shipment {0}", prs.No) : L.T("Partially undo purchase return shipment {0}", prs.No);
                if (gl.Post(d) is { } err) { gl.Docs.Remove(d); throw new ValidationDomainException(err); }

                foreach (var line in orders.SelectMany(o => o.Lines))
                {
                    foreach (var rf in line.ReceiptsOrShipments.Where(x => x.DocNo.Equals(prs.No, StringComparison.OrdinalIgnoreCase)))
                    {
                        if (!undoByLine.TryGetValue(rf.LineNo, out var uQty) || uQty <= 0m) continue;
                        rf.QtyUndone += uQty;
                        line.QtyReturned -= uQty;
                    }
                }
                foreach (var o in orders)
                {
                    o.PostedDocs.Add(d.No);
                    if (o.Status == ReturnOrderStatus.Completed && o.Lines.Any(l => l.QtyCredited < l.Qty))
                        o.Status = ReturnOrderStatus.Open;
                }
                return d;
            });
        }
        catch
        {
            for (var i = 0; i < orders.Count; i++)
            {
                var back = JsonSerializer.Deserialize<ReturnOrder>(before[i])!;
                orders[i].Lines = back.Lines;
                orders[i].PostedDocs = back.PostedDocs;
                orders[i].Status = back.Status;
            }
            throw;
        }
    }

    /// Credit a Return Order (full or partial) from its received (SRR) or shipped (PRS) return lines -> posts SCM-xxx or PCM-xxx.
    public static GlDoc CreditReturnOrder(GlBook gl, string no, ReturnActionReq? r = null)
    {
        var m = gl.M;
        var o = OpenOrder(m, no);
        CheckForAction(gl, o, r?.ReasonCode);
        var picks = Pick(o, r?.Lines, l => l.QtyReturned - l.QtyCredited, L.T("Issue credit"));
        if (picks.Count == 0)
            throw new ValidationDomainException(L.T("{0} has no returned quantity still waiting to be credited", o.No));

        return Guarded(gl, o, () =>
        {
            var isSales = o.Side == ReturnOrderSide.SalesReturn;
            var postDate = (r?.Date ?? gl.Today()).Date;
            var d = gl.NewDoc(isSales ? GlKind.SalesCreditMemo : GlKind.PurchaseCreditMemo, postDate);
            d.DocumentDate = GlBook.DocDate(o.DocumentDate, postDate);
            d.ContactId = o.ContactId;
            d.LocationId = o.LocationId;
            d.Currency = o.Currency;
            d.EnteredRate = GlBook.EnteredRate(o.CurrencyRate, o.Currency);
            d.Salesperson = o.Salesperson;
            d.ShipTo = o.ShipTo; d.BillTo = o.BillTo;
            d.PricesIncludeTax = o.PricesIncludeTax;
            d.Dept = o.Dept;
            d.Project = o.Project;
            d.VatDate = o.VatDate;
            d.Comment = o.Comment;
            d.ExtDocNo = string.IsNullOrWhiteSpace(r?.ExternalDocNo) ? o.ExtDocNo : r.ExternalDocNo.Trim();
            var reason = string.IsNullOrWhiteSpace(r?.ReasonCode) ? o.ReasonCode : r.ReasonCode.Trim();
            d.ReasonCode = reason == "" ? null : reason;
            d.OriginalDocNo = o.OrigInvoiceNo;
            d.Origin = $"{o.Side.Text()} {o.No}";

            if (!string.IsNullOrWhiteSpace(o.OrigInvoiceNo) && gl.Doc(o.OrigInvoiceNo) is { Posted: true } origInv)
                d.AppliesToDocId = DocId.From(origInv.Id);

            var plan = new List<(ReturnFulfillmentRef Ref, decimal Qty)>();
            foreach (var (line, qty, _) in picks)
            {
                var left = qty;
                foreach (var rf in line.ReceiptsOrShipments.Where(x => x.OpenToCredit > 0m))
                {
                    if (left <= 0m) break;
                    var take = Math.Min(left, rf.OpenToCredit);
                    var glLine = new GlLine
                    {
                        ItemId = ItemId.From(line.ItemId),
                        Qty = take,
                        Price = line.UnitPrice, LineDiscountPct = line.LineDiscountPct,
                        TaxIds = line.TaxIds.ToList(),
                        Memo = L.T("{0} line {1}", o.No, line.LineNo),
                        OrigLine = d.AppliesToDocId != 0 ? line.OrigLine : -1,
                        LotNo = line.LotNo,
                        SerialNo = line.SerialNo,
                        Expiry = line.Expiry,
                        UnitOfMeasure = line.UnitOfMeasure,
                        VariantCode = line.VariantCode,
                        ReturnReceiptIleNo = isSales ? rf.IleNo : 0,
                        ReturnShipmentIleNo = isSales ? 0 : rf.IleNo
                    };
                    d.Lines.Add(glLine);
                    plan.Add((rf, take));
                    left -= take;
                }
                if (left > 0m)
                    throw new ValidationDomainException(L.T("Line {1} of {0}: the returned quantity available to credit is not enough (short by {2:0.####})", o.No, line.LineNo, left));
            }

            if (gl.Post(d) is { } err) { gl.Docs.Remove(d); throw new ValidationDomainException(err); }

            foreach (var (rf, take) in plan) rf.QtyCredited += take;
            foreach (var (line, qty, _) in picks) line.QtyCredited += qty;
            o.PostedDocs.Add(d.No);
            if (o.Lines.All(l => l.QtyCredited >= l.Qty))
                o.Status = ReturnOrderStatus.Completed;
            return d;
        });
    }

    public static decimal EstimateActionAmount(ReturnOrder o, ReturnActionReq? r, Func<ReturnOrderLine, decimal> openQty)
    {
        if (r?.Lines == null || r.Lines.Count == 0)
            return o.Lines.Sum(l => Math.Max(0m, openQty(l)) * l.UnitPrice * (100m - l.LineDiscountPct) / 100m);
        decimal total = 0m;
        foreach (var g in r.Lines)
        {
            if (g.Qty <= 0m) continue;
            var l = o.Lines.FirstOrDefault(x => x.LineNo == g.LineNo);
            if (l != null) total += g.Qty * l.UnitPrice * (100m - l.LineDiscountPct) / 100m;
        }
        return total;
    }
}
