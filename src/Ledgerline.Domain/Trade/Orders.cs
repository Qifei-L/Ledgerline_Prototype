using Ledgerline.Domain.BcConfig;
using Ledgerline.Domain.Reporting;

namespace Ledgerline.Domain.GeneralLedger;

// Sales and purchase orders (BC: Sales Order / Purchase Order) and price lists (BC: Sales / Purchase Price Lists).
// An order posts nothing itself: receiving and invoicing post ordinary receipts and invoices through GlOps.Post,
// and the order keeps how much of each line has been received / shipped and invoiced.

public enum OrderSide { Sales, Purchase }
public enum OrderStatus { Open, Completed }

public static class OrderText
{
    public static string Text(this OrderSide s) => s == OrderSide.Sales ? L.T("Sales order") : L.T("Purchase order");
    public static string Prefix(this OrderSide s) => s == OrderSide.Sales ? "SO" : "PO";
    public static string Text(this OrderStatus s) => s == OrderStatus.Open ? L.T("Incomplete") : L.T("Completed");

    public static OrderSide ParseSide(string s) => L.Norm(s) switch
    {
        "sales" or "sale" or "Sales" or "Sales" => OrderSide.Sales,
        "purchase" or "Purchase" or "Purchases" => OrderSide.Purchase,
        _ => throw new ArgumentException(L.T("Unknown order type: {0} (sales / purchase)", s))
    };
}

public class TradeOrder
{
    /// Version: new = 1, add 1 on every save (for the concurrent-change check).
    public int Version { get; set; } = 1;
    public int Id { get; set; }
    public string No { get; set; } = "";
    public OrderSide Side { get; set; }
    public int ContactId { get; set; }
    public DateTime Date { get; set; }
    /// Document date (empty = posting date): carried by all documents the order posts, and the due date counts from it.
    public DateTime? DocumentDate { get; set; }
    public int LocationId { get; set; }
    /// Currency: blank = LCY. Copied from the customer / vendor card unless given.
    public string Currency { get; set; } = "";
    /// Exchange rate typed on the order (foreign currency only; null = the rate table's on each posting date): every document it posts takes it.
    public decimal? CurrencyRate { get; set; }
    /// Prices including tax (the tax is worked back out when invoicing; receipts / shipments carry no tax).
    public bool PricesIncludeTax { get; set; }
    /// Salesperson / purchaser code (empty = none): the documents of receipt / shipment / invoicing all carry it.
    public string? Salesperson { get; set; }
    /// Address snapshot: ship-to address / invoice address (purchases: ship-to address / vendor address); the documents of receipt / shipment / invoicing all carry it.
    public DocAddress? ShipTo { get; set; }
    public DocAddress? BillTo { get; set; }
    public string ExtDocNo { get; set; } = "";
    /// Prepayment %: the share of the order invoiced in advance.
    public decimal PrepaymentPct { get; set; }
    /// Remarks (BC: Comments), copied to the order's invoices when copy order comments to the invoice is on.
    public string Comment { get; set; } = "";
    /// Reason code, payment terms, due date, VAT date, department, project: stored on the order, and carried by every receipt / shipment / invoice the order posts (empty = the default at posting).
    public string? ReasonCode { get; set; }
    public string? PaymentTerms { get; set; }
    public DateTime? DueDate { get; set; }
    public DateTime? VatDate { get; set; }
    public string? Dept { get; set; }
    public string? Project { get; set; }
    public OrderStatus Status { get; set; }
    public List<OrderLine> Lines { get; set; } = new();
    /// Every document posted from this order, in posting order (receipts, invoices, prepayment invoices and deductions).
    public List<string> PostedDocs { get; set; } = new();
}

public class OrderLine
{
    public int LineNo { get; set; }
    public int ItemId { get; set; }
    public decimal Qty { get; set; }
    public decimal Price { get; set; }
    /// Line discount % (0 = none): the lines of receipt / shipment / invoicing all carry it.
    public decimal LineDiscountPct { get; set; }
    /// Taxes stated on the order line; null = the item's default taxes through the contact's fiscal position, at invoicing.
    public List<int>? TaxIds { get; set; }
    /// Department and project on the line (empty = per the order header, then the party / item / account default).
    public string? Dept { get; set; }
    public string? Project { get; set; }
    /// Quantity received (purchase) / quantity shipped (sales).
    public decimal QtyDelivered { get; set; }
    public decimal QtyInvoiced { get; set; }
    /// Purchase: the receipt lines this order line was received on, for invoicing from them (BC: Get Receipt Lines).
    public List<OrderReceipt> Receipts { get; set; } = new();
    /// Sales: the shipment lines this order line was shipped on, for invoicing from them (BC: Get Shipment Lines).
    public List<OrderShipment> Shipments { get; set; } = new();
    /// Prepayment invoiced on this line (gross, incl. VAT, in order currency) and how much of it later invoices have deducted.
    public decimal PrepaidGross { get; set; }
    public decimal PrepaidDeducted { get; set; }
    public List<int> PrepaidTaxIds { get; set; } = new();
    public decimal OutstandingQty => Qty - QtyDelivered;
}

public class OrderReceipt
{
    public string DocNo { get; set; } = "";
    /// 1-based line on the receipt document.
    public int LineNo { get; set; }
    public decimal Qty { get; set; }
    public decimal QtyInvoiced { get; set; }
}

public class OrderShipment
{
    public string DocNo { get; set; } = "";
    /// 1-based line on the shipment document.
    public int LineNo { get; set; }
    public decimal Qty { get; set; }
    public decimal QtyInvoiced { get; set; }
}

/// One price list line (BC: Price List Line). ContactId 0 = all customers / vendors; dates null = open-ended.
public class PriceLine
{
    public int Id { get; set; }
    public OrderSide Side { get; set; }
    public int ItemId { get; set; }
    public int ContactId { get; set; }
    public string Currency { get; set; } = "";
    public decimal MinQty { get; set; }
    public decimal UnitPrice { get; set; }
    public DateTime? StartDate { get; set; }
    public DateTime? EndDate { get; set; }
}

public partial class BcMaster
{
    [System.Text.Json.Serialization.JsonConverter(typeof(Ledgerline.Domain.Tables.RowTableJson))]
    public Ledgerline.Domain.Tables.IOrderTable Orders { get; set; } = new Ledgerline.Domain.Tables.MemOrderTable();
    [System.Text.Json.Serialization.JsonConverter(typeof(Ledgerline.Domain.Tables.RowTableJson))]
    public Ledgerline.Domain.Tables.IPriceLineTable PriceLines { get; set; } = new Ledgerline.Domain.Tables.MemPriceLineTable();
}

public record OrderReq(string Type, string Contact, DateTime Date, string? Location, List<OrderLineReq> Lines,
    string? CurrencyCode = null, string? ExternalDocNo = null, decimal PrepaymentPercent = 0, string? Comment = null);
public record OrderLineReq(string Item, decimal Qty, decimal? Price = null, List<string>? Taxes = null);
/// Saving an order draft (OrderOps.SaveOrder): the party and item may be empty at first, and the quantity may be 0. LineNo in Lines is the line number of an existing line (empty for a new line);
/// Price empty = a new line takes the default price from the price list etc., an existing line is unchanged; Taxes empty = at invoicing the item's default tax (through the party's tax mapping).
public record OrderDraftReq(string Type, string? Contact, DateTime Date, string? Location = null, string? CurrencyCode = null,
    string? ExternalDocNo = null, decimal PrepaymentPercent = 0, string? Comment = null, List<OrderDraftLineReq>? Lines = null,
    string? ReasonCode = null, string? PaymentTermsCode = null, DateTime? DueDate = null, DateTime? VatDate = null, string? Dept = null, string? Project = null,
    DateTime? DocumentDate = null, decimal? CurrencyRate = null, bool? PricesIncludeTax = null, string? Salesperson = null,
    DocAddress? ShipTo = null, DocAddress? BillTo = null, int? Version = null);
public record OrderDraftLineReq(int? LineNo = null, string? Item = null, decimal Qty = 0, decimal? Price = null, List<string>? Taxes = null,
    string? Dept = null, string? Project = null, decimal? LineDiscountPct = null);
/// Quantities to receive / ship / invoice per order line; null = everything still open on every line.
public record OrderPostReq(DateTime Date, List<OrderQtyReq>? Lines = null, string? ExternalDocNo = null);
public record OrderQtyReq(int LineNo, decimal Qty, string? Lot = null, string? Serial = null, DateTime? Expiry = null);
public record UndoLinesReq(DateTime? Date = null, List<GlBook.ReturnLineReq>? Lines = null, string? ReasonCode = null);
public record PriceLineReq(string Type, string Item, decimal UnitPrice, string? Contact = null, string? CurrencyCode = null,
    decimal MinQty = 0, DateTime? StartDate = null, DateTime? EndDate = null);

public static class OrderOps
{
    static int NextNo(BcMaster m, OrderSide side)
    {
        return m.Orders.NextSeq(side.Prefix());
    }

    public static TradeOrder Order(BcMaster m, string no) =>
        m.Orders.ByNo(no, true) ?? throw new ArgumentException(L.T("Order not found: {0}", no));

    static TradeOrder OpenOrder(BcMaster m, string no, OrderSide side)
    {
        var o = Order(m, no);
        if (o.Side != side) throw new ArgumentException(L.T("{0} is {1}", no, o.Side.Text()));
        if (o.Status != OrderStatus.Open) throw new ArgumentException(L.T("{0} is already completed", no));
        CheckComplete(m, o);
        return o;
    }

    /// What is checked before receipt / shipment / invoicing (not when saving the draft): the checks NewOrder already made when creating the order - the party, at least one line, each line has an item and quantity above 0,
    /// a warehouse when there are inventory items. Orders built by NewOrder always satisfy it, so nothing changes for them.
    public static void CheckComplete(BcMaster m, TradeOrder o)
    {
        var who = o.Side == OrderSide.Sales ? L.T("Customer") : L.T("Vendor");
        var c = m.ContactById(o.ContactId) ?? throw new ArgumentException(L.T("{0}: select {1}", o.No, who));
        if (o.Side == OrderSide.Sales && !c.IsCustomer) throw new ArgumentException(L.T("{0} is not a customer", c.Name));
        if (o.Side == OrderSide.Purchase && !c.IsVendor) throw new ArgumentException(L.T("{0} is not a vendor", c.Name));
        if (o.Lines.Count == 0) throw new ArgumentException(L.T("{0} has no lines", o.No));
        foreach (var l in o.Lines)
        {
            var item = m.ItemById(l.ItemId) ?? throw new ArgumentException(L.T("{0} line {1}: select an item", o.No, l.LineNo));
            if (l.Qty <= 0) throw new ArgumentException(L.T("{0} line {1}: quantity of {2} must be greater than 0", o.No, l.LineNo, item.Name));
        }
        if (o.LocationId == 0 && o.Lines.Any(l => m.ItemById(l.ItemId)!.Type == ItemType.Inventory))
            throw new ArgumentException(L.T("{0} has inventory items: select a warehouse", o.No));
    }

    /// Anything posted from the order: a receipt / shipment, an invoice, a prepayment invoice or any posted document.
    public static bool HasPostings(TradeOrder o) => o.PostedDocs.Count > 0 || o.Lines.Any(LinePosted);

    /// A line something was posted against: received / shipped, invoiced or prepaid.
    public static bool LinePosted(OrderLine l) =>
        l.QtyDelivered != 0 || l.QtyInvoiced != 0 || l.PrepaidGross != 0 || l.Receipts.Count > 0 || l.Shipments.Count > 0;

    /// Saving an order draft (the page saves as it is filled in): no empty = create (the same switches, currency, party and blocked-item checks as NewOrder, but the party and items may be left unpicked and the quantity 0 at first
    /// - these are checked by CheckComplete at receipt / shipment / invoicing); otherwise change this order that is not complete.
    /// Changing an order follows BC's rules: when nothing has posted the whole order can be changed; once there is a receipt / shipment / invoice / prepayment, the party, currency and warehouse cannot be changed, posted lines cannot be deleted or have their item changed,
    /// the quantity cannot be less than the quantity received / shipped / invoiced, lines that have been invoiced or had a prepayment cannot change unit price and tax; after a prepayment the prepayment % cannot be changed.
    public static TradeOrder SaveOrder(GlBook gl, string? no, OrderDraftReq r)
    {
        var m = gl.M;
        m.RequireTradeFeature(TradeFeature.Orders, L.T("Invoice directly"));
        var side = OrderText.ParseSide(r.Type);
        TradeOrder? o = null;
        if (!string.IsNullOrWhiteSpace(no))
        {
            o = Order(m, no);
            DraftVersion.Check(o.Version, r.Version);
            if (o.Side != side) throw new ArgumentException(L.T("{0} is {1}", o.No, o.Side.Text()));
            if (o.Status != OrderStatus.Open) throw new ArgumentException(L.T("{0} is completed and can no longer be changed", o.No));
        }
        if (r.PrepaymentPercent != 0 && r.PrepaymentPercent != (o?.PrepaymentPct ?? 0))
            m.RequireTradeFeature(TradeFeature.Prepayment, L.T("Orders cannot have a prepayment %"));
        if (r.PrepaymentPercent < 0 || r.PrepaymentPercent > 100) throw new ArgumentException(L.T("Prepayment percentage must be between 0 and 100"));
        m.CheckCurrency(r.CurrencyCode, L.T("Orders"));
        var reason = string.IsNullOrWhiteSpace(r.ReasonCode) ? null : r.ReasonCode.Trim();
        if (reason != null && m.ReasonCodes.All(x => x.Code != reason)) throw new ArgumentException(L.T("Reason code not found: {0}", reason));
        var terms = string.IsNullOrWhiteSpace(r.PaymentTermsCode) ? null : r.PaymentTermsCode.Trim();
        if (terms != null) gl.Terms(terms);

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
        var locationId = string.IsNullOrWhiteSpace(r.Location) ? m.DefaultLocationForNew : m.RequireLocationId(r.Location, L.T("{0} saved", side.Text())).Value;

        var posted = o != null && HasPostings(o);
        if (posted)
        {
            if (contactId != o!.ContactId) throw new ArgumentException(L.T("{0} already has receipts/shipments or invoices; {1} cannot be changed", o.No, (side == OrderSide.Sales ? L.T("Customer") : L.T("Vendor"))));
            if (currency != o.Currency) throw new ArgumentException(L.T("{0} already has receipts/shipments or invoices; the currency cannot be changed", o.No));
            if (locationId != o.LocationId) throw new ArgumentException(L.T("{0} already has receipts/shipments or invoices; the warehouse cannot be changed", o.No));
        }
        if (o != null && r.PrepaymentPercent != o.PrepaymentPct && o.Lines.Any(l => l.PrepaidGross != 0))
            throw new ArgumentException(L.T("{0} already has a prepayment invoice; the prepayment percentage cannot be changed", o.No));

        var date = r.Date.Date;
        var oldByNo = o?.Lines.ToDictionary(l => l.LineNo) ?? new Dictionary<int, OrderLine>();
        var nextNo = oldByNo.Count == 0 ? 1 : oldByNo.Keys.Max() + 1;
        var seen = new HashSet<int>();
        var lines = new List<OrderLine>();
        foreach (var (l, n) in (r.Lines ?? []).Select((l, i) => (l, i + 1)))
        {
            var old = l.LineNo is int ln && oldByNo.TryGetValue(ln, out var x) ? x : null;
            if (old != null && !seen.Add(old.LineNo)) throw new ArgumentException(L.T("Line {0} is duplicated", old.LineNo));
            var item = string.IsNullOrWhiteSpace(l.Item) ? null : GlOps.FindItem(m, l.Item.Trim());
            var itemId = item?.Id ?? 0;
            if (l.Qty < 0) throw new ArgumentException(L.T("Line {0}: quantity cannot be less than 0", n));
            if (l.Price is < 0) throw new ArgumentException(L.T("Line {0}: unit price cannot be less than 0", n));
            if (item != null && item.Blocked && old?.ItemId != itemId) throw new ArgumentException(L.T("Item {0} is blocked", item.Name));
            var taxIds = l.Taxes?.Where(t => !string.IsNullOrWhiteSpace(t)).Select(t => m.TaxByCode(t.Trim()).Id).Distinct().ToList();
            var price = l.Price ?? (old != null && old.ItemId == itemId ? old.Price : DefaultPrice(gl, side, item, contactId, currency, l.Qty, date));
            var disc = GlBook.DiscPct(l.LineDiscountPct);
            if (old != null && LinePosted(old))
            {
                var what = side == OrderSide.Sales ? L.T("Shipping") : L.T("Goods receipt");
                if (itemId != old.ItemId) throw new ArgumentException(L.T("Line {0} already has {1} or invoicing; the item cannot be changed", old.LineNo, what));
                var floor = Math.Max(old.QtyDelivered, old.QtyInvoiced);
                if (l.Qty < floor) throw new ArgumentException(L.T("Line {0} has already been {1} or invoiced ({2:0.###}); the quantity cannot be less than that", old.LineNo, what, floor));
                if (old.QtyInvoiced != 0 || old.PrepaidGross != 0)
                {
                    var sameTaxes = (taxIds == null) == (old.TaxIds == null)
                        && (taxIds == null || taxIds.OrderBy(t => t).SequenceEqual(old.TaxIds!.OrderBy(t => t)));
                    if (price != old.Price || disc != old.LineDiscountPct || !sameTaxes)
                        throw new ArgumentException(L.T("Line {0} has already been invoiced or has a prepayment invoice; unit price, discount and tax cannot be changed", old.LineNo));
                }
            }
            lines.Add(new OrderLine
            {
                LineNo = posted ? old?.LineNo ?? nextNo++ : lines.Count + 1,
                ItemId = itemId, Qty = l.Qty, Price = price, LineDiscountPct = disc, TaxIds = taxIds,
                Dept = string.IsNullOrWhiteSpace(l.Dept) ? null : l.Dept.Trim(), Project = string.IsNullOrWhiteSpace(l.Project) ? null : l.Project.Trim(),
                QtyDelivered = old?.QtyDelivered ?? 0, QtyInvoiced = old?.QtyInvoiced ?? 0,
                Receipts = old?.Receipts ?? new(), Shipments = old?.Shipments ?? new(),
                PrepaidGross = old?.PrepaidGross ?? 0, PrepaidDeducted = old?.PrepaidDeducted ?? 0, PrepaidTaxIds = old?.PrepaidTaxIds ?? new()
            });
        }
        foreach (var gone in oldByNo.Values.Where(l => !seen.Contains(l.LineNo) && LinePosted(l)))
            throw new ArgumentException(L.T("Line {0} already has {1} or invoicing and cannot be deleted", gone.LineNo, (side == OrderSide.Sales ? L.T("Shipping") : L.T("Goods receipt"))));

        Dictionary<string, string?>? before = null;
        if (o == null)
        {
            o = new TradeOrder { Id = m.NextId(), No = $"{side.Prefix()}-{NextNo(m, side):000}", Side = side, Status = OrderStatus.Open };
            m.Orders.Add(o);
        }
        else before = DraftLog.Snap(m, o);
        o.ContactId = contactId; o.Date = date; o.LocationId = locationId; o.Currency = currency;
        o.DocumentDate = r.DocumentDate?.Date;
        o.CurrencyRate = GlBook.EnteredRate(r.CurrencyRate, currency);
        o.PricesIncludeTax = r.PricesIncludeTax == true;
        o.Salesperson = GlBook.PersonCode(m, r.Salesperson);
        o.ShipTo = GlBook.AddressText(r.ShipTo); o.BillTo = GlBook.AddressText(r.BillTo);
        o.ExtDocNo = r.ExternalDocNo?.Trim() ?? ""; o.PrepaymentPct = r.PrepaymentPercent; o.Comment = r.Comment?.Trim() ?? "";
        o.ReasonCode = reason; o.PaymentTerms = terms; o.DueDate = r.DueDate?.Date; o.VatDate = r.VatDate?.Date;
        o.Dept = string.IsNullOrWhiteSpace(r.Dept) ? null : r.Dept.Trim(); o.Project = string.IsNullOrWhiteSpace(r.Project) ? null : r.Project.Trim();
        o.Lines = lines;
        if (before == null) DraftLog.Created(m, L.T("Orders"), o.No);
        else { o.Version++; DraftLog.Changed(m, L.T("Orders"), o.No, before, o); }
        return o;
    }

    /// The price a new order line starts with when none is typed: as NewOrder (price list, else the item's sales price /
    /// the purchase price lookup); 0 when there is no item yet or no price can be found (the accountant types it).
    static decimal DefaultPrice(GlBook gl, OrderSide side, Item? item, int contactId, string currency, decimal qty, DateTime date)
    {
        if (item == null) return 0;
        var q = qty > 0 ? qty : 1;
        if (gl.PriceFor(side, item, contactId, currency, q, date) is decimal p) return p;
        try { return side == OrderSide.Sales ? gl.EffectivePriceIn(item, currency, date) : gl.ResolvePurchasePrice(item, contactId, currency, q, date); }
        catch (Exception e) when (e is ArgumentException or Ledgerline.Domain.Platform.ValidationDomainException) { return 0; }
    }

    /// Delete an order: only an incomplete order that has posted nothing yet (no receipt / shipment, no invoice, no prepayment).
    public static TradeOrder DeleteOrder(BcMaster m, string no)
    {
        var o = Order(m, no);
        if (o.Status != OrderStatus.Open) throw new ArgumentException(L.T("{0} is completed and cannot be deleted", o.No));
        if (HasPostings(o)) throw new ArgumentException(L.T("{0} already has receipts/shipments, invoices or prepayments and cannot be deleted", o.No));
        m.Orders.Remove(o);
        DraftLog.Deleted(m, L.T("Orders"), o.No);
        return o;
    }

    /// Quantity still to come in (purchase) or go out (sales) on open orders, for planning.
    public static decimal Outstanding(BcMaster m, OrderSide side, int itemId) =>
        m.Orders.OpenOfSide(side)
            .SelectMany(o => o.Lines).Where(l => l.ItemId == itemId).Sum(l => l.OutstandingQty);

    public static TradeOrder NewOrder(GlBook gl, OrderReq r)
    {
        var m = gl.M;
        m.RequireTradeFeature(TradeFeature.Orders, L.T("Invoice directly"));
        if (r.PrepaymentPercent != 0) m.RequireTradeFeature(TradeFeature.Prepayment, L.T("Orders cannot have a prepayment %"));
        m.CheckCurrency(r.CurrencyCode, L.T("Orders"));
        var side = OrderText.ParseSide(r.Type);
        var c = GlOps.NamedContact(m.Contacts, r.Contact, side == OrderSide.Sales ? L.T("Customer") : L.T("Vendor"));
        if (side == OrderSide.Sales && !c.IsCustomer) throw new ArgumentException(L.T("{0} is not a customer", c.Name));
        if (side == OrderSide.Purchase && !c.IsVendor) throw new ArgumentException(L.T("{0} is not a vendor", c.Name));
        if (r.Lines.Count == 0) throw new ArgumentException(L.T("The order has no lines"));
        if (r.PrepaymentPercent < 0 || r.PrepaymentPercent > 100) throw new ArgumentException(L.T("Prepayment percentage must be between 0 and 100"));
        var currency = r.CurrencyCode ?? c.Currency;
        if (currency != "") gl.Cur(currency);
        var hasInventory = r.Lines.Any(l => GlOps.FindItem(m, l.Item).Type == ItemType.Inventory);
        var locationId = r.Location != null || hasInventory
            ? m.RequireLocationId(r.Location, L.T("{0} created", side.Text())).Value
            : m.DefaultLocationForNew;
        var o = new TradeOrder
        {
            Id = m.NextId(), No = $"{side.Prefix()}-{NextNo(m, side):000}", Side = side, ContactId = c.Id, Date = r.Date,
            LocationId = locationId,
            Currency = currency, ExtDocNo = r.ExternalDocNo ?? "", PrepaymentPct = r.PrepaymentPercent, Comment = r.Comment ?? ""
        };
        foreach (var l in r.Lines)
        {
            var item = GlOps.FindItem(m, l.Item);
            if (l.Qty <= 0) throw new ArgumentException(L.T("The quantity of {0} must be greater than 0", item.Name));
            if (item.Blocked) throw new ArgumentException(L.T("Item {0} is blocked", item.Name));
            var price = l.Price ?? gl.PriceFor(side, item, c.Id, currency, l.Qty, r.Date)
                ?? (side == OrderSide.Sales ? gl.EffectivePriceIn(item, currency, r.Date) : gl.ResolvePurchasePrice(item, c.Id, currency, l.Qty, r.Date));
            o.Lines.Add(new OrderLine
            {
                LineNo = o.Lines.Count + 1, ItemId = item.Id, Qty = l.Qty, Price = price,
                TaxIds = l.Taxes?.Select(t => m.TaxByCode(t).Id).Distinct().ToList()
            });
        }
        m.Orders.Add(o);
        DraftLog.Created(m, L.T("Orders"), o.No);
        return o;
    }

    /// Quantity per line for a posting: the given ones, or everything still open.
    static List<(OrderLine Line, decimal Qty)> Pick(TradeOrder o, List<OrderQtyReq>? given, Func<OrderLine, decimal> open, string what,
        string? blankRule = null)
    {
        // Default quantity to ship / receive = blank (Sales / Purchases setup): nothing is taken by default; every line says how much.
        if (given == null && blankRule != null) throw new ArgumentException(L.T("{0}: {1} must give the {2} quantity of every line", blankRule, o.No, what));
        if (given == null) return o.Lines.Where(l => open(l) > 0).Select(l => (l, open(l))).ToList();
        var picked = new List<(OrderLine, decimal)>();
        foreach (var g in given.Where(x => x.Qty != 0))
        {
            var l = o.Lines.FirstOrDefault(x => x.LineNo == g.LineNo) ?? throw new ArgumentException(L.T("{0} has no line {1}", o.No, g.LineNo));
            if (g.Qty < 0) throw new ArgumentException(L.T("Line {0}: {1} quantity cannot be less than 0", g.LineNo, what));
            if (g.Qty > open(l)) throw new ArgumentException(L.T("Line {0}: at most {1} {2:0.###} more", g.LineNo, what, open(l)));
            picked.Add((l, g.Qty));
        }
        return picked;
    }

    static void Done(TradeOrder o)
    {
        if (o.Lines.All(l => l.QtyInvoiced >= l.Qty)) o.Status = OrderStatus.Completed;
    }

    static List<string>? TaxCodes(BcMaster m, OrderLine l) => l.TaxIds?.Select(id => m.Tax(id)!.Code).ToList();

    /// For order totals: the posting request for the whole order (the full quantity of every line) invoiced as one invoice - only for trial posting (GlBook.DryRun) to work out the tax amount and total including tax, not really posted.
    public static DocReq TotalsRequest(GlBook gl, TradeOrder o)
    {
        var m = gl.M;
        CheckComplete(m, o);
        return new DocReq(o.Side == OrderSide.Sales ? "sale" : "purchase", o.Date, m.ContactById(o.ContactId)!.Name, m.LocName(o.LocationId), null,
            o.Lines.Select(l => new LineReq(m.ItemById(l.ItemId)!.Name, l.Qty, l.Price, null, null, 0, 0, L.T("{0} line {1}", o.No, l.LineNo),
                Dept: l.Dept, Project: l.Project, Taxes: TaxCodes(m, l), LineDiscountPct: l.LineDiscountPct)).ToList(),
            CurrencyCode: o.Currency, Dept: o.Dept, Project: o.Project, ReasonCode: o.ReasonCode, VatDate: o.VatDate,
            PaymentTermsCode: o.PaymentTerms, DueDate: o.DueDate, DocumentDate: o.DocumentDate, CurrencyRate: o.CurrencyRate, PricesIncludeTax: o.PricesIncludeTax, Salesperson: o.Salesperson, ShipTo: o.ShipTo, BillTo: o.BillTo);
    }

    /// The tax used at invoicing when no tax is picked on a line: the item's default output / input tax, through the party's tax mapping (the same as when GlOps posts).
    public static List<string> DefaultTaxCodes(BcMaster m, TradeOrder o, OrderLine l)
    {
        if (m.ItemById(l.ItemId) is not { } item) return [];
        var use = o.Side == OrderSide.Sales ? TaxUse.Sale : TaxUse.Purchase;
        return m.ResolveTaxes(use == TaxUse.Sale ? item.SalesTaxIds : item.PurchaseTaxIds, m.ContactById(o.ContactId), use).Select(t => t.Code).ToList();
    }

    /// Default quantity to ship / receive = blank: the rule's text for Pick, or null when the order's remaining quantity is the default.
    static string? BlankRule(BcMaster m, OrderSide side) => side == OrderSide.Sales
        ? m.SalesSetup.DefaultQtyToShip == DefaultQtyMode.Blank ? L.T("The \"default shipment quantity\" in sales setup is blank") : null
        : m.PurchaseSetup.DefaultQtyToReceive == DefaultQtyMode.Blank ? L.T("The \"default receipt quantity\" in purchase setup is blank") : null;

    /// Check prepayment when posting (Sales / Purchases setup): an order with a prepayment % can't ship, receive or be invoiced until its prepayment
    /// invoice is posted and fully paid.
    static void CheckPrepayment(GlBook gl, TradeOrder o)
    {
        var m = gl.M;
        var on = o.Side == OrderSide.Sales ? m.SalesSetup.CheckPrepmtWhenPosting : m.PurchaseSetup.CheckPrepmtWhenPosting;
        if (!on || o.PrepaymentPct <= 0) return;
        var setup = o.Side == OrderSide.Sales ? L.T("Sales setup") : L.T("Purchase setup");
                var prep = gl.Docs.Posted().Where(d => o.PostedDocs.Contains(d.No) && L.EndsWithFormat(d.Origin, "(prepayment {0})", o.No)).Select(d => d.Id).ToHashSet();
        if (prep.Count == 0)
            throw new ArgumentException(L.T("{0} has \"Check prepayment when posting\" on: the prepayment ({2:0.##}%) of {1} has not been invoiced yet", setup, o.No, o.PrepaymentPct));
        var unpaid = gl.CvEntries.OpenRemainingOfDocs(prep.Select(i => (int)i).ToList());
        if (unpaid != 0)
            throw new ArgumentException(L.T("{0} has \"Check prepayment when posting\" on: {2:N2}{3} of the prepayment of {1} is still unpaid", setup, o.No, Math.Abs(unpaid), (o.Currency == "" ? "" : " " + o.Currency)));
    }

    /// Copy order comments to the invoice (Sales / Purchases setup): the order's remarks onto its invoice.
    static void CopyComment(BcMaster m, TradeOrder o, GlDoc d)
    {
        var on = o.Side == OrderSide.Sales ? m.SalesSetup.CopyCommentsToInvoice : m.PurchaseSetup.CopyCommentsToInvoice;
        if (on && o.Comment != "" && d.Comment == "") d.Comment = o.Comment;
    }

    /// Post from an order as one unit: if any document fails, the book rolls back and the order's quantities go back too.
    static GlDoc Guarded(GlBook gl, TradeOrder o, Func<GlDoc> post)
    {
        var before = System.Text.Json.JsonSerializer.Serialize(o);
        try { return gl.Atomic(post); }
        catch
        {
            var back = System.Text.Json.JsonSerializer.Deserialize<TradeOrder>(before)!;
            o.Lines = back.Lines; o.PostedDocs = back.PostedDocs; o.Status = back.Status;
            throw;
        }
    }

    /// Purchase order: post a receipt for the quantities (BC: Receive). Expected cost until invoiced.
    public static GlDoc Receive(GlBook gl, string no, OrderPostReq r)
    {
        var m = gl.M;
        var o = OpenOrder(m, no, OrderSide.Purchase);
        var picks = Pick(o, r.Lines, l => l.Qty - l.QtyDelivered, L.T("Goods receipt"), BlankRule(m, o.Side));
        if (picks.Count == 0) throw new ArgumentException(L.T("{0} has nothing to receive", o.No));
        CheckPrepayment(gl, o);
        var reqByLine = (r.Lines ?? []).ToDictionary(x => x.LineNo);
        return Guarded(gl, o, () => {
        var d = GlOps.Post(gl, new DocReq("receipt", r.Date, m.ContactById(o.ContactId)!.Name, m.LocName(o.LocationId), null,
            picks.Select(p =>
            {
                reqByLine.TryGetValue(p.Line.LineNo, out var rq);
                return new LineReq(m.ItemById(p.Line.ItemId)!.Name, p.Qty, p.Line.Price, null, null, 0, 0, L.T("{0} line {1}", o.No, p.Line.LineNo),
                    Dept: p.Line.Dept, Project: p.Line.Project, Lot: rq?.Lot, Serial: rq?.Serial, Expiry: rq?.Expiry, LineDiscountPct: p.Line.LineDiscountPct);
            }).ToList(),
            CurrencyCode: o.Currency, ExternalDocNo: r.ExternalDocNo, Dept: o.Dept, Project: o.Project, ReasonCode: o.ReasonCode,
            DocumentDate: o.DocumentDate, CurrencyRate: o.CurrencyRate, PricesIncludeTax: o.PricesIncludeTax, Salesperson: o.Salesperson, ShipTo: o.ShipTo, BillTo: o.BillTo));
        d.Origin = $"{o.Side.Text()} {o.No}";
        // A tracked item is split into one receipt line per lot / serial; walk the receipt lines in order to map them back.
        var i = 0;
        foreach (var (line, qty) in picks)
        {
            var left = qty;
            while (left > 0 && i < d.Lines.Count)
            {
                var rl = d.Lines[i];
                line.Receipts.Add(new OrderReceipt { DocNo = d.No, LineNo = i + 1, Qty = rl.Qty });
                left -= rl.Qty;
                i++;
            }
            line.QtyDelivered += qty;
        }
        o.PostedDocs.Add(d.No);
        return d;
        });
    }

    /// Undo Receipt (BC: Undo Receipt): reverses whole receipt OR specific line quantities that are still uninvoiced;
    /// proportionally reverses expected cost (1409 / 220202) and restores order QtyDelivered / OrderReceipt accurately.
    public static GlDoc UndoReceipt(GlBook gl, string no, CancelReq? r) =>
        UndoReceiptLines(gl, no, new UndoLinesReq(r?.Date, null, r?.ReasonCode));

    public static GlDoc UndoReceiptLines(GlBook gl, string no, UndoLinesReq? r)
    {
        var rc = gl.Doc(no) ?? throw new ArgumentException(L.T("Document not found: {0}", no));
        if (rc.Kind != GlKind.PurchaseReceipt || !rc.Posted) throw new ArgumentException(L.T("{0} is not a posted purchase receipt", no));
        var partialLines = r?.Lines is { Count: > 0 } ? r.Lines : null;
        var orders = gl.M.Orders.OfReceiptDoc(no).ToList();
        var before = orders.Select(o => System.Text.Json.JsonSerializer.Serialize(o)).ToList();
        try
        {
            return gl.Atomic(() =>
            {
                var undoByLine = partialLines != null
                    ? partialLines.ToDictionary(x => x.LineNo, x => x.Qty)
                    : Enumerable.Range(1, rc.Lines.Count).ToDictionary(i => i, i =>
                    {
                        var ile = gl.Iles.Get(rc.Lines[i - 1].IleNo);
                        return ile.Qty - gl.Values.OfIle(ile.No).Sum(v => v.InvoicedQty);
                    });

                var effectivePartial = partialLines ?? undoByLine.Where(kv => kv.Value > 0)
                    .Select(kv => new GlBook.ReturnLineReq(kv.Key, kv.Value)).ToList();
                if (effectivePartial.Count == 0)
                    throw new ArgumentException(L.T("{0} has no uninvoiced receipt lines that can be undone", no));

                var d = GlOps.Reverse(gl, no, new ReverseReq(r?.Date ?? rc.Date, null, r?.ReasonCode), effectivePartial);
                d.Origin = partialLines == null ? L.T("Undo receipt {0}", no) : L.T("Partially undo receipt {0}", no);

                foreach (var line in orders.SelectMany(o => o.Lines))
                {
                    for (var i = line.Receipts.Count - 1; i >= 0; i--)
                    {
                        var x = line.Receipts[i];
                        if (!x.DocNo.Equals(no, StringComparison.OrdinalIgnoreCase)) continue;
                        if (!undoByLine.TryGetValue(x.LineNo, out var uQty) || uQty <= 0) continue;
                        x.Qty -= uQty;
                        line.QtyDelivered -= uQty;
                        if (x.Qty <= 0m) line.Receipts.RemoveAt(i);
                    }
                }
                foreach (var o in orders)
                {
                    o.PostedDocs.Add(d.No);
                    if (o.Status == OrderStatus.Completed && o.Lines.Any(l => l.QtyInvoiced < l.Qty))
                        o.Status = OrderStatus.Open;
                }
                return d;
            });
        }
        catch
        {
            for (var i = 0; i < orders.Count; i++)
            {
                var back = System.Text.Json.JsonSerializer.Deserialize<TradeOrder>(before[i])!;
                orders[i].Lines = back.Lines; orders[i].PostedDocs = back.PostedDocs; orders[i].Status = back.Status;
            }
            throw;
        }
    }

    /// Purchase order: invoice received quantities from their receipt lines (BC: Invoice). Expected cost becomes actual cost.
    public static GlDoc InvoicePurchase(GlBook gl, string no, OrderPostReq r)
    {
        var m = gl.M;
        var o = OpenOrder(m, no, OrderSide.Purchase);
        var picks = Pick(o, r.Lines, l => l.QtyDelivered - l.QtyInvoiced, L.T("Invoicing"));
        if (picks.Count == 0) throw new ArgumentException(L.T("{0} has no received quantity that is not yet invoiced", o.No));
        CheckPrepayment(gl, o);
        var lines = new List<LineReq>();
        var plan = new List<(OrderReceipt Receipt, decimal Qty)>();
        foreach (var (line, qty) in picks)
        {
            var left = qty;
            foreach (var rc in line.Receipts.Where(x => x.Qty > x.QtyInvoiced))
            {
                if (left == 0) break;
                var take = Math.Min(left, rc.Qty - rc.QtyInvoiced);
                lines.Add(new LineReq(null, take, line.Price, null, null, 0, 0, L.T("{0} line {1}", o.No, line.LineNo), Dept: line.Dept, Project: line.Project,
                    Taxes: TaxCodes(m, line), ReceiptNo: rc.DocNo, ReceiptLine: rc.LineNo, LineDiscountPct: line.LineDiscountPct));
                plan.Add((rc, take));
                left -= take;
            }
        }
        return Guarded(gl, o, () => {
        var d = GlOps.Post(gl, new DocReq("purchase", r.Date, m.ContactById(o.ContactId)!.Name, m.LocName(o.LocationId), null, lines,
            CurrencyCode: o.Currency, ExternalDocNo: r.ExternalDocNo ?? (o.ExtDocNo == "" ? null : o.ExtDocNo),
            Dept: o.Dept, Project: o.Project, ReasonCode: o.ReasonCode, VatDate: o.VatDate, PaymentTermsCode: o.PaymentTerms, DueDate: o.DueDate,
            DocumentDate: o.DocumentDate, CurrencyRate: o.CurrencyRate, PricesIncludeTax: o.PricesIncludeTax, Salesperson: o.Salesperson, ShipTo: o.ShipTo, BillTo: o.BillTo));
        d.Origin = $"{o.Side.Text()} {o.No}";
        CopyComment(m, o, d);
        foreach (var (rc, take) in plan) rc.QtyInvoiced += take;
        foreach (var (line, qty) in picks) line.QtyInvoiced += qty;
        o.PostedDocs.Add(d.No);
        gl.AfterOrderInvoice(o, d, picks);
        Done(o);
        return d;
        });
    }

    /// Sales order: post a Sales Shipment (BC: Ship). Posts outbound stock & expected COGS (goods shipped) without recognizing revenue/AR yet.
    public static GlDoc ShipSales(GlBook gl, string no, OrderPostReq r)
    {
        var m = gl.M;
        var o = OpenOrder(m, no, OrderSide.Sales);
        var picks = Pick(o, r.Lines, l => l.Qty - l.QtyDelivered, L.T("Shipping"), BlankRule(m, o.Side));
        if (picks.Count == 0) throw new ArgumentException(L.T("{0} has nothing to ship", o.No));
        CheckPrepayment(gl, o);
        var reqByLine = (r.Lines ?? []).ToDictionary(x => x.LineNo);
        return Guarded(gl, o, () =>
        {
            var d = GlOps.Post(gl, new DocReq("shipment", r.Date, m.ContactById(o.ContactId)!.Name, m.LocName(o.LocationId), null,
                picks.Select(p =>
                {
                    reqByLine.TryGetValue(p.Line.LineNo, out var rq);
                    return new LineReq(m.ItemById(p.Line.ItemId)!.Name, p.Qty, p.Line.Price, null, null, 0, 0, L.T("{0} line {1}", o.No, p.Line.LineNo),
                        Dept: p.Line.Dept, Project: p.Line.Project, Lot: rq?.Lot, Serial: rq?.Serial, Expiry: rq?.Expiry, LineDiscountPct: p.Line.LineDiscountPct);
                }).ToList(),
                CurrencyCode: o.Currency, ExternalDocNo: r.ExternalDocNo, Dept: o.Dept, Project: o.Project, ReasonCode: o.ReasonCode,
                DocumentDate: o.DocumentDate, CurrencyRate: o.CurrencyRate, PricesIncludeTax: o.PricesIncludeTax, Salesperson: o.Salesperson, ShipTo: o.ShipTo, BillTo: o.BillTo));
            d.Origin = $"{o.Side.Text()} {o.No}";
            var i = 0;
            foreach (var (line, qty) in picks)
            {
                var left = qty;
                while (left > 0 && i < d.Lines.Count)
                {
                    var sl = d.Lines[i];
                    line.Shipments.Add(new OrderShipment { DocNo = d.No, LineNo = i + 1, Qty = sl.Qty });
                    left -= sl.Qty;
                    i++;
                }
                line.QtyDelivered += qty;
            }
            o.PostedDocs.Add(d.No);
            return d;
        });
    }

    /// Undo Shipment (BC: Undo Shipment): reverses whole shipment OR specific uninvoiced line quantities,
    /// restores stock & reverses expected COGS (goods shipped / provisional), and restores order QtyDelivered / OrderShipment.
    public static GlDoc UndoShipment(GlBook gl, string no, UndoLinesReq? r = null)
    {
        var shp = gl.Doc(no) ?? throw new ArgumentException(L.T("Document not found: {0}", no));
        if (shp.Kind != GlKind.SalesShipment || !shp.Posted) throw new ArgumentException(L.T("{0} is not a posted sales shipment", no));
        var partialLines = r?.Lines is { Count: > 0 } ? r.Lines : null;
        var orders = gl.M.Orders.OfShipmentDoc(no).ToList();
        var before = orders.Select(o => System.Text.Json.JsonSerializer.Serialize(o)).ToList();
        try
        {
            return gl.Atomic(() =>
            {
                var undoByLine = partialLines != null
                    ? partialLines.ToDictionary(x => x.LineNo, x => x.Qty)
                    : Enumerable.Range(1, shp.Lines.Count).ToDictionary(i => i, i =>
                    {
                        var ile = gl.Iles.Get(shp.Lines[i - 1].IleNo);
                        return Math.Abs(ile.Qty) - Math.Abs(gl.Values.OfIle(ile.No).Sum(v => v.InvoicedQty));
                    });

                var effectivePartial = partialLines ?? undoByLine.Where(kv => kv.Value > 0)
                    .Select(kv => new GlBook.ReturnLineReq(kv.Key, kv.Value)).ToList();
                if (effectivePartial.Count == 0)
                    throw new ArgumentException(L.T("{0} has no uninvoiced shipment lines that can be undone", no));

                var d = GlOps.Reverse(gl, no, new ReverseReq(r?.Date ?? shp.Date, null, r?.ReasonCode), effectivePartial);
                d.Origin = partialLines == null ? L.T("Undo shipment {0}", no) : L.T("Partially undo shipment {0}", no);

                foreach (var line in orders.SelectMany(o => o.Lines))
                {
                    for (var i = line.Shipments.Count - 1; i >= 0; i--)
                    {
                        var x = line.Shipments[i];
                        if (!x.DocNo.Equals(no, StringComparison.OrdinalIgnoreCase)) continue;
                        if (!undoByLine.TryGetValue(x.LineNo, out var uQty) || uQty <= 0) continue;
                        x.Qty -= uQty;
                        line.QtyDelivered -= uQty;
                        if (x.Qty <= 0m) line.Shipments.RemoveAt(i);
                    }
                }
                foreach (var o in orders)
                {
                    o.PostedDocs.Add(d.No);
                    if (o.Status == OrderStatus.Completed && o.Lines.Any(l => l.QtyInvoiced < l.Qty))
                        o.Status = OrderStatus.Open;
                }
                return d;
            });
        }
        catch
        {
            for (var i = 0; i < orders.Count; i++)
            {
                var back = System.Text.Json.JsonSerializer.Deserialize<TradeOrder>(before[i])!;
                orders[i].Lines = back.Lines; orders[i].PostedDocs = back.PostedDocs; orders[i].Status = back.Status;
            }
            throw;
        }
    }

    /// Sales order: invoice shipped quantities from posted shipment lines (BC: Invoice after Ship / Get Shipment Lines).
    /// Settles expected COGS to actual COGS, recognizes revenue/tax/AR, and proportionally deducts prepayments.
    public static GlDoc InvoiceSales(GlBook gl, string no, OrderPostReq r)
    {
        var m = gl.M;
        var o = OpenOrder(m, no, OrderSide.Sales);
        var picks = Pick(o, r.Lines, l => l.QtyDelivered - l.QtyInvoiced, L.T("Invoicing"));
        if (picks.Count == 0) throw new ArgumentException(L.T("{0} has no shipped quantity that is not yet invoiced", o.No));
        CheckPrepayment(gl, o);
        var lines = new List<LineReq>();
        var plan = new List<(OrderShipment Shipment, decimal Qty)>();
        foreach (var (line, qty) in picks)
        {
            var left = qty;
            foreach (var sh in line.Shipments.Where(x => x.Qty > x.QtyInvoiced))
            {
                if (left == 0) break;
                var take = Math.Min(left, sh.Qty - sh.QtyInvoiced);
                lines.Add(new LineReq(null, take, line.Price, null, null, 0, 0, L.T("{0} line {1}", o.No, line.LineNo), Dept: line.Dept, Project: line.Project,
                    Taxes: TaxCodes(m, line), ShipmentNo: sh.DocNo, ShipmentLine: sh.LineNo, LineDiscountPct: line.LineDiscountPct));
                plan.Add((sh, take));
                left -= take;
            }
        }
        return Guarded(gl, o, () =>
        {
            var d = GlOps.Post(gl, new DocReq("sale", r.Date, m.ContactById(o.ContactId)!.Name, m.LocName(o.LocationId), null, lines,
                CurrencyCode: o.Currency, ExternalDocNo: r.ExternalDocNo ?? (o.ExtDocNo == "" ? null : o.ExtDocNo),
                Dept: o.Dept, Project: o.Project, ReasonCode: o.ReasonCode, VatDate: o.VatDate, PaymentTermsCode: o.PaymentTerms, DueDate: o.DueDate,
                DocumentDate: o.DocumentDate, CurrencyRate: o.CurrencyRate, PricesIncludeTax: o.PricesIncludeTax, Salesperson: o.Salesperson, ShipTo: o.ShipTo, BillTo: o.BillTo));
            d.Origin = $"{o.Side.Text()} {o.No}";
            CopyComment(m, o, d);
            foreach (var (sh, take) in plan) sh.QtyInvoiced += take;
            foreach (var (line, qty) in picks) line.QtyInvoiced += qty;
            o.PostedDocs.Add(d.No);
            gl.AfterOrderInvoice(o, d, picks);
            Done(o);
            return d;
        });
    }

    /// Sales order: ship and invoice in one go (BC: Post → Ship and Invoice), or invoice already-shipped lines if ShipSales was called first.
    public static GlDoc ShipAndInvoice(GlBook gl, string no, OrderPostReq r)
    {
        var m = gl.M;
        var o = OpenOrder(m, no, OrderSide.Sales);
        // If there are already-shipped uninvoiced lines and no unshipped lines left (or lines match shipped), invoice from shipments
        if (o.Lines.Any(l => l.QtyDelivered > l.QtyInvoiced))
            return InvoiceSales(gl, no, r);
        var picks = Pick(o, r.Lines, l => l.Qty - l.QtyInvoiced, L.T("Invoice shipment"), BlankRule(m, o.Side));
        if (picks.Count == 0) throw new ArgumentException(L.T("{0} has nothing to ship", o.No));
        CheckPrepayment(gl, o);
        return Guarded(gl, o, () => {
        var d = GlOps.Post(gl, new DocReq("sale", r.Date, m.ContactById(o.ContactId)!.Name, m.LocName(o.LocationId), null,
            picks.Select(p => new LineReq(m.ItemById(p.Line.ItemId)!.Name, p.Qty, p.Line.Price, null, null, 0, 0, L.T("{0} line {1}", o.No, p.Line.LineNo),
                Dept: p.Line.Dept, Project: p.Line.Project, Taxes: TaxCodes(m, p.Line), LineDiscountPct: p.Line.LineDiscountPct)).ToList(),
            CurrencyCode: o.Currency, ExternalDocNo: r.ExternalDocNo ?? (o.ExtDocNo == "" ? null : o.ExtDocNo),
            Dept: o.Dept, Project: o.Project, ReasonCode: o.ReasonCode, VatDate: o.VatDate, PaymentTermsCode: o.PaymentTerms, DueDate: o.DueDate,
            DocumentDate: o.DocumentDate, CurrencyRate: o.CurrencyRate, PricesIncludeTax: o.PricesIncludeTax, Salesperson: o.Salesperson, ShipTo: o.ShipTo, BillTo: o.BillTo));
        d.Origin = $"{o.Side.Text()} {o.No}";
        CopyComment(m, o, d);
        foreach (var (line, qty) in picks) { line.QtyDelivered += qty; line.QtyInvoiced += qty; }
        o.PostedDocs.Add(d.No);
        gl.AfterOrderInvoice(o, d, picks);
        Done(o);
        return d;
        });
    }

    /// The order line a document line was posted for ("{order} line n", as Receive / ShipAndInvoice / the prepayment bills write it).
    static OrderLine? LineOf(TradeOrder o, string memo, string format = "{0} line {1}")
    {
        var m = L.FormatRegex(format, System.Text.RegularExpressions.Regex.Escape(o.No), @"(\d+)").Match(memo);
        return m.Success ? o.Lines.FirstOrDefault(l => l.LineNo == int.Parse(m.Groups[1].Value)) : null;
    }

    /// The amount of a bill line in the bill's currency (prepayment bills post gross, tax included, on each line).
    static decimal BillLineAmount(GlDoc b, GlLine l) => b.Currency == "" ? Math.Abs(l.Debit - l.Credit) : Math.Abs(l.AmountFcy ?? 0);

    /// The prepayment deductions (prepayment deduction credit bills) an order invoice made.
    public static List<GlDoc> DeductionsOf(GlBook gl, TradeOrder o, GlDoc inv) =>
        o.PostedDocs.Select(n => gl.Doc(n)).OfType<GlDoc>()
            .Where(b => GlBook.IsBill(b) && L.EndsWithFormat(b.Origin, "(prepayment deducted {0})", o.No) && b.Lines.Any(l => L.EqualsFormat(l.Memo, "Deduct prepayment {0} → {1}", o.No, inv.No)))
            .ToList();

    /// Undo invoicing (BC: Cancel of an invoice posted from an order, or from posted receipt / shipment lines): the credit memo
    /// (GlBook.UninvoiceMemo) applied to the invoice. Lines invoiced from receipts / shipments go back to received / shipped and
    /// not invoiced; lines shipped and invoiced in one go (ship and invoice) come back into stock at their exact cost. The order gets its
    /// invoiced quantities back (and, for ship and invoice, its shipped ones) and opens again. The prepayment the invoice deducted is
    /// reversed first (UndoPrepaymentDeduction, a step of the same reversal).
    public static GlDoc UndoInvoice(GlBook gl, string no, CancelReq? r)
    {
        var inv = gl.Doc(no) ?? throw new ArgumentException(L.T("Document not found: {0}", no));
        if (inv.Kind is not (GlKind.SalesInvoice or GlKind.PurchaseInvoice) || !inv.Posted) throw new ArgumentException(L.T("{0} is not a posted sales or purchase invoice", no));
        if (gl.CorrectedBy(inv) is { } by) throw new ArgumentException(L.T("{0} was already reversed by {1}", no, by.No));
        var orders = gl.M.Orders.OfPostedDocNo(no).ToList();
        foreach (var o in orders)
            if (DeductionsOf(gl, o, inv).FirstOrDefault(b => gl.Entries.OfDoc(b.Id).Any(e => e.ReversalOfNo == 0 && !e.Reversed)) is { } open)
                throw new ArgumentException(L.T("{0} has been deducted from the prepayment of {1} ({2}): reverse this prepayment-deduction credit memo first", no, o.No, open.No));
        var before = orders.Select(o => System.Text.Json.JsonSerializer.Serialize(o)).ToList();
        try
        {
            return gl.Atomic(() =>
            {
                var d = gl.UninvoiceMemo(inv, r?.Date ?? inv.Date);
                d.Correction = gl.CorrectionDefault;
                d.ReasonCode = r?.ReasonCode;
                if (gl.Post(d) is { } err) { gl.Docs.Remove(d); throw new ArgumentException(err); }
                d.Origin = L.T("Undo invoicing {0}", no);

                foreach (var o in orders)
                {
                    foreach (var l in d.Lines.Where(l => l.OrigLine >= 0))
                    {
                        var ol = inv.Lines[l.OrigLine];
                        if (ol.ReceiptIleNo != 0 || ol.ShipmentIleNo != 0)
                        {
                            // Invoiced from a receipt / shipment line: that receipt / shipment of the order line is open again.
                            var ileNo = ol.ReceiptIleNo != 0 ? ol.ReceiptIleNo : ol.ShipmentIleNo;
                            bool Is(string docNo, int lineNo) => gl.Doc(docNo) is { } x && lineNo >= 1 && lineNo <= x.Lines.Count && x.Lines[lineNo - 1].IleNo == ileNo;
                            foreach (var line in o.Lines)
                            {
                                if (ol.ReceiptIleNo != 0 && line.Receipts.FirstOrDefault(x => Is(x.DocNo, x.LineNo)) is { } rc)
                                { rc.QtyInvoiced -= l.Qty; line.QtyInvoiced -= l.Qty; }
                                else if (ol.ShipmentIleNo != 0 && line.Shipments.FirstOrDefault(x => Is(x.DocNo, x.LineNo)) is { } sh)
                                { sh.QtyInvoiced -= l.Qty; line.QtyInvoiced -= l.Qty; }
                            }
                        }
                        else if (ol.ItemId != 0 && ol.ChargeNo == null)
                        {
                            // Shipped and invoiced in one go: the goods came back in, so both quantities go back.
                            var line = LineOf(o, ol.Memo) ?? throw new ArgumentException(L.T("Line {1} of {0}: the matching order line on {2} was not found", no, l.OrigLine + 1, o.No));
                            line.QtyDelivered -= l.Qty;
                            line.QtyInvoiced -= l.Qty;
                        }
                    }
                    o.PostedDocs.Add(d.No);
                    if (o.Status == OrderStatus.Completed && o.Lines.Any(l => l.QtyInvoiced < l.Qty))
                        o.Status = OrderStatus.Open;
                }
                return d;
            });
        }
        catch
        {
            for (var i = 0; i < orders.Count; i++)
            {
                var back = System.Text.Json.JsonSerializer.Deserialize<TradeOrder>(before[i])!;
                orders[i].Lines = back.Lines; orders[i].PostedDocs = back.PostedDocs; orders[i].Status = back.Status;
            }
            throw;
        }
    }

    /// Reversal of a prepayment deduction (prepayment deduction credit bill an order invoice posted): its transaction reversed entry for entry
    /// (G/L, tax and the vendor / customer entry, on their own dates), and the order lines' deducted prepayment back.
    public static GlRegister UndoPrepaymentDeduction(GlBook gl, string no, string? reasonCode)
    {
        var b = gl.Doc(no) ?? throw new ArgumentException(L.T("Document not found: {0}", no));
        var o = gl.M.Orders.OfPostedDocNo(no).FirstOrDefault(x => GlBook.IsBill(b) && L.EndsWithFormat(b.Origin, "(prepayment deducted {0})", x.No))
            ?? throw new ArgumentException(L.T("{0} is not a prepayment-deduction credit memo of an order", no));
        var back = new List<(OrderLine Line, decimal Amount)>();
        foreach (var l in b.Lines.Where(l => l.AccType == LineAccountType.GL))
            back.Add((LineOf(o, l.Memo, "{0} line {1}: prepayment deducted proportionally") ?? throw new ArgumentException(L.T("The \"{1}\" of {0}: the matching order line on {2} was not found", no, l.Memo, o.No)), BillLineAmount(b, l)));
        var before = System.Text.Json.JsonSerializer.Serialize(o);
        try
        {
            return gl.Atomic(() =>
            {
                var reg = gl.ReverseTransaction(gl.Entries.OfDoc(b.Id).First(e => e.ReversalOfNo == 0).No, null, reasonCode);
                foreach (var (line, amount) in back) line.PrepaidDeducted -= amount;
                return reg;
            });
        }
        catch
        {
            var x = System.Text.Json.JsonSerializer.Deserialize<TradeOrder>(before)!;
            o.Lines = x.Lines; o.PostedDocs = x.PostedDocs; o.Status = x.Status;
            throw;
        }
    }

    /// Reversal of a prepayment invoice: cancel expense document (CancelBill), and the order lines' prepaid amounts back. Refused while
    /// the order has deducted more prepayment on a line than would be left.
    public static GlDoc CancelPrepayment(GlBook gl, string no, CancelReq? r)
    {
        var b = gl.Doc(no) ?? throw new ArgumentException(L.T("Document not found: {0}", no));
        var o = gl.M.Orders.OfPostedDocNo(no).FirstOrDefault(x => GlBook.IsBill(b) && L.EndsWithFormat(b.Origin, "(prepayment {0})", x.No))
            ?? throw new ArgumentException(L.T("{0} is not a prepayment invoice of an order", no));
        var back = new List<(OrderLine Line, decimal Amount)>();
        foreach (var l in b.Lines.Where(l => l.AccType == LineAccountType.GL))
            back.Add((LineOf(o, l.Memo, "{0} line {1} prepayment") ?? throw new ArgumentException(L.T("The \"{1}\" of {0}: the matching order line on {2} was not found", no, l.Memo, o.No)), BillLineAmount(b, l)));
        foreach (var g in back.GroupBy(x => x.Line))
            if (g.Key.PrepaidGross - g.Sum(x => x.Amount) < g.Key.PrepaidDeducted)
                throw new ArgumentException(L.T("Line {1} of {0} has already had {2:N2} deducted from the prepayment: reverse the invoice that deducted the prepayment first", o.No, g.Key.LineNo, g.Key.PrepaidDeducted));
        var before = System.Text.Json.JsonSerializer.Serialize(o);
        try
        {
            return gl.Atomic(() =>
            {
                var cm = gl.CancelBill(no, r);
                foreach (var (line, amount) in back) line.PrepaidGross -= amount;
                o.PostedDocs.Add(cm.No);
                return cm;
            });
        }
        catch
        {
            var x = System.Text.Json.JsonSerializer.Deserialize<TradeOrder>(before)!;
            o.Lines = x.Lines; o.PostedDocs = x.PostedDocs; o.Status = x.Status;
            throw;
        }
    }

    // ---------- price lists ----------

    public static PriceLine AddPrice(BcMaster m, PriceLineReq r)
    {
        m.RequireTradeFeature(TradeFeature.PriceLists);
        var p = new PriceLine();
        FillPrice(m, p, r);
        p.Id = m.NextId();
        m.PriceLines.Add(p);
        return p;
    }

    /// Change a price line: the same checks as a new line; every field is replaced by the request.
    public static PriceLine SetPrice(BcMaster m, int id, PriceLineReq r)
    {
        var p = m.PriceLines.ById(id) ?? throw new ArgumentException(L.T("Price line #{0} not found", id));
        FillPrice(m, p, r);
        return p;
    }

    /// Checks the request first, then writes it to the line (nothing changes when a check fails).
    static void FillPrice(BcMaster m, PriceLine p, PriceLineReq r)
    {
        var side = OrderText.ParseSide(r.Type);
        var item = GlOps.FindItem(m, r.Item);
        if (r.UnitPrice < 0) throw new ArgumentException(L.T("Unit price cannot be less than 0"));
        if (r.MinQty < 0) throw new ArgumentException(L.T("Minimum quantity cannot be less than 0"));
        if (r.StartDate is { } s && r.EndDate is { } e && e < s) throw new ArgumentException(L.T("End date is before the start date"));
        var contact = 0;
        if (r.Contact != null)
        {
            var c = GlOps.NamedContact(m.Contacts, r.Contact, L.T("Customer/vendor"));
            if (side == OrderSide.Sales && !c.IsCustomer) throw new ArgumentException(L.T("{0} is not a customer", c.Name));
            if (side == OrderSide.Purchase && !c.IsVendor) throw new ArgumentException(L.T("{0} is not a vendor", c.Name));
            contact = c.Id;
        }
        p.Side = side; p.ItemId = item.Id; p.ContactId = contact; p.Currency = r.CurrencyCode ?? "";
        p.MinQty = r.MinQty; p.UnitPrice = r.UnitPrice; p.StartDate = r.StartDate; p.EndDate = r.EndDate;
    }

    public static void DeletePrice(BcMaster m, int id)
    {
        var line = m.PriceLines.ById(id) ?? throw new ArgumentException(L.T("Price line #{0} not found", id));
        m.PriceLines.Remove(line);
    }
}

public partial class GlBook
{
    /// Best price from the price lists (BC: the lowest of the lines that apply): same side and item, the contact's own lines
    /// or all-contacts lines, same currency, minimum quantity reached, date inside the line's dates. Null = no line applies.
    public decimal? PriceFor(OrderSide side, Item item, int contactId, string currency, decimal qty, DateTime date) =>
        M.PriceLines.BestPrice(side, item.Id, contactId, currency, qty, date);

    /// Strict purchase price resolution (no silent 0!):
    /// PriceList -> vendor's most recent purchase price -> global LastDirectCost -> StandardCost -> explicit ValidationDomainException.
    public decimal ResolvePurchasePrice(Item item, int vendorId, string currency, decimal qty, DateTime date)
    {
        if (PriceFor(OrderSide.Purchase, item, vendorId, currency, qty, date) is decimal pl && pl > 0m)
            return pl;

        // Vendor-specific most recent posted purchase price (converting currency if needed)
        if (vendorId != 0)
        {
            var vendorDoc = Docs.Posted()
                .Where(d => d.ContactId == vendorId && d.Kind is GlKind.PurchaseInvoice or GlKind.PurchaseReceipt)
                .OrderByDescending(d => d.Date).ThenByDescending(d => d.Id)
                .Select(d => new { Doc = d, Line = d.Lines.FirstOrDefault(l => l.ItemId == item.Id && l.Price > 0) })
                .FirstOrDefault(x => x.Line != null);
            if (vendorDoc?.Line != null)
            {
                if (vendorDoc.Doc.Currency == currency) return vendorDoc.Line.Price;
                var lcyPrice = vendorDoc.Doc.Currency == "" ? vendorDoc.Line.Price : ToLcy(vendorDoc.Line.Price, vendorDoc.Doc.Rate);
                return currency == "" ? lcyPrice : RoundIn(currency, lcyPrice / RateAt(currency, date));
            }
        }

        // Global most recent purchase cost (LCY) converted to document currency
        var lastLcy = LastDirectCost(item);
        if (lastLcy > 0m)
            return currency == "" ? lastLcy : RoundIn(currency, lastLcy / RateAt(currency, date));

        // Standard cost fallback
        if (item.StandardCost > 0m)
            return currency == "" ? item.StandardCost : RoundIn(currency, item.StandardCost / RateAt(currency, date));

        throw new Ledgerline.Domain.Platform.ValidationDomainException(
            L.T("Item {0} has no purchase unit price, and the purchase price list, purchase history and standard cost give no usable price; enter the unit price explicitly", item.Name));
    }
}
