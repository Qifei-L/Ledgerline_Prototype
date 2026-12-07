namespace Ledgerline.Prototypes.GeneralLedger;

// Sales and purchase orders (BC: Sales Order / Purchase Order) and price lists (BC: Sales / Purchase Price Lists).
// An order posts nothing itself: receiving and invoicing post ordinary receipts and invoices through GlOps.Post,
// and the order keeps how much of each line has been received / shipped and invoiced.

public enum OrderSide { Sales, Purchase }
public enum OrderStatus { Open, Completed }

public static class OrderText
{
    public static string Text(this OrderSide s) => s == OrderSide.Sales ? "销售订单" : "采购订单";
    public static string Prefix(this OrderSide s) => s == OrderSide.Sales ? "SO" : "PO";
    public static string Text(this OrderStatus s) => s == OrderStatus.Open ? "未完成" : "已完成";

    public static OrderSide ParseSide(string s) => s switch
    {
        "sales" or "sale" or "Sales" or "销售" => OrderSide.Sales,
        "purchase" or "Purchase" or "采购" => OrderSide.Purchase,
        _ => throw new ArgumentException($"订单类型看不懂：{s}（sales / purchase）")
    };
}

public class TradeOrder
{
    public int Id { get; set; }
    public string No { get; set; } = "";
    public OrderSide Side { get; set; }
    public int ContactId { get; set; }
    public DateTime Date { get; set; }
    public int LocationId { get; set; }
    /// 币种: blank = LCY. Copied from the customer / vendor card unless given.
    public string Currency { get; set; } = "";
    public string ExtDocNo { get; set; } = "";
    /// 预付款百分比 (Prepayment %): the share of the order invoiced in advance.
    public decimal PrepaymentPct { get; set; }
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
    /// Taxes stated on the order line; null = the item's default taxes through the contact's fiscal position, at invoicing.
    public List<int>? TaxIds { get; set; }
    /// 已收货数量 (purchase) / 已发货数量 (sales).
    public decimal QtyDelivered { get; set; }
    public decimal QtyInvoiced { get; set; }
    /// Purchase: the receipt lines this order line was received on, for invoicing from them (BC: Get Receipt Lines).
    public List<OrderReceipt> Receipts { get; set; } = new();
    /// Prepayment invoiced on this line (gross, incl. VAT) and how much of it later invoices have deducted.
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
    public List<TradeOrder> Orders { get; set; } = new();
    public List<PriceLine> PriceLines { get; set; } = new();
}

public record OrderReq(string Type, string Contact, DateTime Date, string? Location, List<OrderLineReq> Lines,
    string? CurrencyCode = null, string? ExternalDocNo = null, decimal PrepaymentPercent = 0);
public record OrderLineReq(string Item, decimal Qty, decimal? Price = null, List<string>? Taxes = null);
/// Quantities to receive / ship / invoice per order line; null = everything still open on every line.
public record OrderPostReq(DateTime Date, List<OrderQtyReq>? Lines = null, string? ExternalDocNo = null);
public record OrderQtyReq(int LineNo, decimal Qty);
public record PriceLineReq(string Type, string Item, decimal UnitPrice, string? Contact = null, string? CurrencyCode = null,
    decimal MinQty = 0, DateTime? StartDate = null, DateTime? EndDate = null);

public static class OrderOps
{
    static int NextNo(BcMaster m, OrderSide side)
    {
        var prefix = side.Prefix() + "-";
        return m.Orders.Where(o => o.No.StartsWith(prefix))
            .Select(o => int.TryParse(o.No[prefix.Length..], out var n) ? n : 0).DefaultIfEmpty(0).Max() + 1;
    }

    public static TradeOrder Order(BcMaster m, string no) =>
        m.Orders.FirstOrDefault(o => o.No.Equals(no, StringComparison.OrdinalIgnoreCase)) ?? throw new ArgumentException($"找不到订单：{no}");

    static TradeOrder OpenOrder(BcMaster m, string no, OrderSide side)
    {
        var o = Order(m, no);
        if (o.Side != side) throw new ArgumentException($"{no} 是{o.Side.Text()}");
        if (o.Status != OrderStatus.Open) throw new ArgumentException($"{no} 已完成");
        return o;
    }

    /// Quantity still to come in (purchase) or go out (sales) on open orders, for planning.
    public static decimal Outstanding(BcMaster m, OrderSide side, int itemId) =>
        m.Orders.Where(o => o.Side == side && o.Status == OrderStatus.Open)
            .SelectMany(o => o.Lines).Where(l => l.ItemId == itemId).Sum(l => l.OutstandingQty);

    public static TradeOrder NewOrder(GlBook gl, OrderReq r)
    {
        var m = gl.M;
        var side = OrderText.ParseSide(r.Type);
        var c = GlOps.Named(m.Contacts, x => x.Name, r.Contact, side == OrderSide.Sales ? "客户" : "供应商");
        if (side == OrderSide.Sales && !c.IsCustomer) throw new ArgumentException($"{c.Name} 不是客户");
        if (side == OrderSide.Purchase && !c.IsVendor) throw new ArgumentException($"{c.Name} 不是供应商");
        if (r.Lines.Count == 0) throw new ArgumentException("订单没有行");
        if (r.PrepaymentPercent < 0 || r.PrepaymentPercent > 100) throw new ArgumentException("预付款百分比要在 0 到 100 之间");
        var currency = r.CurrencyCode ?? c.Currency;
        if (currency != "") gl.Cur(currency);
        var o = new TradeOrder
        {
            Id = m.NextId(), No = $"{side.Prefix()}-{NextNo(m, side):000}", Side = side, ContactId = c.Id, Date = r.Date,
            LocationId = r.Location != null ? GlOps.Named(m.Locations, l => l.Name, r.Location, "仓库").Id : m.Locations.FirstOrDefault()?.Id ?? 0,
            Currency = currency, ExtDocNo = r.ExternalDocNo ?? "", PrepaymentPct = r.PrepaymentPercent
        };
        foreach (var l in r.Lines)
        {
            var item = GlOps.FindItem(m, l.Item);
            if (l.Qty <= 0) throw new ArgumentException($"{item.Name} 的数量要大于 0");
            if (item.Blocked) throw new ArgumentException($"商品 {item.Name} 已冻结");
            var price = l.Price ?? gl.PriceFor(side, item, c.Id, currency, l.Qty, r.Date)
                ?? (side == OrderSide.Sales ? gl.EffectivePrice(item) : 0);
            o.Lines.Add(new OrderLine
            {
                LineNo = o.Lines.Count + 1, ItemId = item.Id, Qty = l.Qty, Price = price,
                TaxIds = l.Taxes?.Select(t => m.TaxByCode(t).Id).Distinct().ToList()
            });
        }
        m.Orders.Add(o);
        return o;
    }

    /// Quantity per line for a posting: the given ones, or everything still open.
    static List<(OrderLine Line, decimal Qty)> Pick(TradeOrder o, List<OrderQtyReq>? given, Func<OrderLine, decimal> open, string what)
    {
        if (given == null) return o.Lines.Where(l => open(l) > 0).Select(l => (l, open(l))).ToList();
        var picked = new List<(OrderLine, decimal)>();
        foreach (var g in given.Where(x => x.Qty != 0))
        {
            var l = o.Lines.FirstOrDefault(x => x.LineNo == g.LineNo) ?? throw new ArgumentException($"{o.No} 没有第 {g.LineNo} 行");
            if (g.Qty < 0) throw new ArgumentException($"第 {g.LineNo} 行的{what}数量不能小于 0");
            if (g.Qty > open(l)) throw new ArgumentException($"第 {g.LineNo} 行最多还能{what} {open(l):0.###}");
            picked.Add((l, g.Qty));
        }
        return picked;
    }

    static void Done(TradeOrder o)
    {
        if (o.Lines.All(l => l.QtyInvoiced >= l.Qty)) o.Status = OrderStatus.Completed;
    }

    static List<string>? TaxCodes(BcMaster m, OrderLine l) => l.TaxIds?.Select(id => m.Tax(id)!.Code).ToList();

    /// Post from an order as one unit: if any document fails, the book rolls back and the order's quantities go back too.
    static GlDoc Guarded(GlBook gl, TradeOrder o, Func<GlDoc> post)
    {
        var before = System.Text.Json.JsonSerializer.Serialize(o);
        try { return gl.Atomic(post); }
        catch (ArgumentException)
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
        var picks = Pick(o, r.Lines, l => l.Qty - l.QtyDelivered, "收货");
        if (picks.Count == 0) throw new ArgumentException($"{o.No} 没有要收的货");
        return Guarded(gl, o, () => {
        var d = GlOps.Post(gl, new DocReq("receipt", r.Date, m.ContactById(o.ContactId)!.Name, m.LocName(o.LocationId), null,
            picks.Select(p => new LineReq(m.ItemById(p.Line.ItemId)!.Name, p.Qty, p.Line.Price, null, null, 0, 0, $"{o.No} 第 {p.Line.LineNo} 行")).ToList(),
            CurrencyCode: o.Currency, ExternalDocNo: r.ExternalDocNo));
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

    /// Purchase order: invoice received quantities from their receipt lines (BC: Invoice). Expected cost becomes actual cost.
    public static GlDoc InvoicePurchase(GlBook gl, string no, OrderPostReq r)
    {
        var m = gl.M;
        var o = OpenOrder(m, no, OrderSide.Purchase);
        var picks = Pick(o, r.Lines, l => l.QtyDelivered - l.QtyInvoiced, "开票");
        if (picks.Count == 0) throw new ArgumentException($"{o.No} 没有已收货、还没开票的数量");
        var lines = new List<LineReq>();
        var plan = new List<(OrderReceipt Receipt, decimal Qty)>();
        foreach (var (line, qty) in picks)
        {
            var left = qty;
            foreach (var rc in line.Receipts.Where(x => x.Qty > x.QtyInvoiced))
            {
                if (left == 0) break;
                var take = Math.Min(left, rc.Qty - rc.QtyInvoiced);
                lines.Add(new LineReq(null, take, line.Price, null, null, 0, 0, $"{o.No} 第 {line.LineNo} 行",
                    Taxes: TaxCodes(m, line), ReceiptNo: rc.DocNo, ReceiptLine: rc.LineNo));
                plan.Add((rc, take));
                left -= take;
            }
        }
        return Guarded(gl, o, () => {
        var d = GlOps.Post(gl, new DocReq("purchase", r.Date, m.ContactById(o.ContactId)!.Name, m.LocName(o.LocationId), null, lines,
            CurrencyCode: o.Currency, ExternalDocNo: r.ExternalDocNo ?? (o.ExtDocNo == "" ? null : o.ExtDocNo)));
        d.Origin = $"{o.Side.Text()} {o.No}";
        foreach (var (rc, take) in plan) rc.QtyInvoiced += take;
        foreach (var (line, qty) in picks) line.QtyInvoiced += qty;
        o.PostedDocs.Add(d.No);
        gl.AfterOrderInvoice(o, d, picks);
        Done(o);
        return d;
        });
    }

    /// Sales order: ship and invoice the quantities in one go (BC: Post → Ship and Invoice). This prototype has no separate
    /// sales shipment document, so shipped = invoiced.
    public static GlDoc ShipAndInvoice(GlBook gl, string no, OrderPostReq r)
    {
        var m = gl.M;
        var o = OpenOrder(m, no, OrderSide.Sales);
        var picks = Pick(o, r.Lines, l => l.Qty - l.QtyInvoiced, "发货开票");
        if (picks.Count == 0) throw new ArgumentException($"{o.No} 没有要发的货");
        return Guarded(gl, o, () => {
        var d = GlOps.Post(gl, new DocReq("sale", r.Date, m.ContactById(o.ContactId)!.Name, m.LocName(o.LocationId), null,
            picks.Select(p => new LineReq(m.ItemById(p.Line.ItemId)!.Name, p.Qty, p.Line.Price, null, null, 0, 0, $"{o.No} 第 {p.Line.LineNo} 行",
                Taxes: TaxCodes(m, p.Line))).ToList(),
            CurrencyCode: o.Currency, ExternalDocNo: r.ExternalDocNo ?? (o.ExtDocNo == "" ? null : o.ExtDocNo)));
        d.Origin = $"{o.Side.Text()} {o.No}";
        foreach (var (line, qty) in picks) { line.QtyDelivered += qty; line.QtyInvoiced += qty; }
        o.PostedDocs.Add(d.No);
        gl.AfterOrderInvoice(o, d, picks);
        Done(o);
        return d;
        });
    }

    // ---------- price lists ----------

    public static PriceLine AddPrice(BcMaster m, PriceLineReq r)
    {
        var side = OrderText.ParseSide(r.Type);
        var item = GlOps.FindItem(m, r.Item);
        if (r.UnitPrice < 0) throw new ArgumentException("单价不能小于 0");
        if (r.MinQty < 0) throw new ArgumentException("最小数量不能小于 0");
        if (r.StartDate is { } s && r.EndDate is { } e && e < s) throw new ArgumentException("结束日期早于开始日期");
        var contact = 0;
        if (r.Contact != null)
        {
            var c = GlOps.Named(m.Contacts, x => x.Name, r.Contact, "往来方");
            if (side == OrderSide.Sales && !c.IsCustomer) throw new ArgumentException($"{c.Name} 不是客户");
            if (side == OrderSide.Purchase && !c.IsVendor) throw new ArgumentException($"{c.Name} 不是供应商");
            contact = c.Id;
        }
        var p = new PriceLine
        {
            Id = m.NextId(), Side = side, ItemId = item.Id, ContactId = contact, Currency = r.CurrencyCode ?? "",
            MinQty = r.MinQty, UnitPrice = r.UnitPrice, StartDate = r.StartDate, EndDate = r.EndDate
        };
        m.PriceLines.Add(p);
        return p;
    }

    public static void DeletePrice(BcMaster m, int id)
    {
        if (m.PriceLines.RemoveAll(p => p.Id == id) == 0) throw new ArgumentException($"找不到价格行 #{id}");
    }
}

public partial class GlBook
{
    /// Best price from the price lists (BC: the lowest of the lines that apply): same side and item, the contact's own lines
    /// or all-contacts lines, same currency, minimum quantity reached, date inside the line's dates. Null = no line applies.
    public decimal? PriceFor(OrderSide side, Item item, int contactId, string currency, decimal qty, DateTime date) =>
        M.PriceLines.Where(p => p.Side == side && p.ItemId == item.Id && (p.ContactId == 0 || p.ContactId == contactId)
                && p.Currency == currency && qty >= p.MinQty
                && (p.StartDate == null || date >= p.StartDate) && (p.EndDate == null || date <= p.EndDate))
            .Select(p => (decimal?)p.UnitPrice).Min();
}
