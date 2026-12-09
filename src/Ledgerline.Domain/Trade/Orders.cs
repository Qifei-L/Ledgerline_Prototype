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
    /// 备注 (BC: Comments), copied to the order's invoices when 订单备注带到发票 is on.
    public string Comment { get; set; } = "";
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
    public List<TradeOrder> Orders { get; set; } = new();
    public List<PriceLine> PriceLines { get; set; } = new();
}

public record OrderReq(string Type, string Contact, DateTime Date, string? Location, List<OrderLineReq> Lines,
    string? CurrencyCode = null, string? ExternalDocNo = null, decimal PrepaymentPercent = 0, string? Comment = null);
public record OrderLineReq(string Item, decimal Qty, decimal? Price = null, List<string>? Taxes = null);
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
        m.RequireTradeFeature(TradeFeature.Orders, "直接开发票");
        if (r.PrepaymentPercent != 0) m.RequireTradeFeature(TradeFeature.Prepayment, "订单不能设预付款 %");
        m.CheckCurrency(r.CurrencyCode, "订单");
        var side = OrderText.ParseSide(r.Type);
        var c = GlOps.Named(m.Contacts, x => x.Name, r.Contact, side == OrderSide.Sales ? "客户" : "供应商");
        if (side == OrderSide.Sales && !c.IsCustomer) throw new ArgumentException($"{c.Name} 不是客户");
        if (side == OrderSide.Purchase && !c.IsVendor) throw new ArgumentException($"{c.Name} 不是供应商");
        if (r.Lines.Count == 0) throw new ArgumentException("订单没有行");
        if (r.PrepaymentPercent < 0 || r.PrepaymentPercent > 100) throw new ArgumentException("预付款百分比要在 0 到 100 之间");
        var currency = r.CurrencyCode ?? c.Currency;
        if (currency != "") gl.Cur(currency);
        var hasInventory = r.Lines.Any(l => GlOps.FindItem(m, l.Item).Type == ItemType.Inventory);
        var locationId = r.Location != null || hasInventory
            ? m.RequireLocationId(r.Location, $"{side.Text()}创建").Value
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
            if (l.Qty <= 0) throw new ArgumentException($"{item.Name} 的数量要大于 0");
            if (item.Blocked) throw new ArgumentException($"商品 {item.Name} 已冻结");
            var price = l.Price ?? gl.PriceFor(side, item, c.Id, currency, l.Qty, r.Date)
                ?? (side == OrderSide.Sales ? gl.EffectivePrice(item) : gl.ResolvePurchasePrice(item, c.Id, currency, l.Qty, r.Date));
            o.Lines.Add(new OrderLine
            {
                LineNo = o.Lines.Count + 1, ItemId = item.Id, Qty = l.Qty, Price = price,
                TaxIds = l.Taxes?.Select(t => m.TaxByCode(t).Id).Distinct().ToList()
            });
        }
        m.Orders.Add(o);
        DraftLog.Created(m, "订单", o.No);
        return o;
    }

    /// Quantity per line for a posting: the given ones, or everything still open.
    static List<(OrderLine Line, decimal Qty)> Pick(TradeOrder o, List<OrderQtyReq>? given, Func<OrderLine, decimal> open, string what,
        string? blankRule = null)
    {
        // 默认发货 / 收货数量 = 空白 (销售 / 采购设置): nothing is taken by default; every line says how much.
        if (given == null && blankRule != null) throw new ArgumentException($"{blankRule}：{o.No} 要写明每行的{what}数量");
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

    /// 默认发货 / 收货数量 = 空白: the rule's text for Pick, or null when the order's remaining quantity is the default.
    static string? BlankRule(BcMaster m, OrderSide side) => side == OrderSide.Sales
        ? m.SalesSetup.DefaultQtyToShip == DefaultQtyMode.Blank ? "销售设置的「默认发货数量」是空白" : null
        : m.PurchaseSetup.DefaultQtyToReceive == DefaultQtyMode.Blank ? "采购设置的「默认收货数量」是空白" : null;

    /// 过账时检查预付款 (销售 / 采购设置): an order with a prepayment % can't ship, receive or be invoiced until its prepayment
    /// invoice is posted and fully paid.
    static void CheckPrepayment(GlBook gl, TradeOrder o)
    {
        var m = gl.M;
        var on = o.Side == OrderSide.Sales ? m.SalesSetup.CheckPrepmtWhenPosting : m.PurchaseSetup.CheckPrepmtWhenPosting;
        if (!on || o.PrepaymentPct <= 0) return;
        var setup = o.Side == OrderSide.Sales ? "销售设置" : "采购设置";
        var tag = $"（预付款 {o.No}）";
        var prep = gl.Docs.Where(d => d.Posted && o.PostedDocs.Contains(d.No) && d.Origin.EndsWith(tag)).Select(d => d.Id).ToHashSet();
        if (prep.Count == 0)
            throw new ArgumentException($"{setup}开了「过账时检查预付款」：{o.No} 的预付款（{o.PrepaymentPct:0.##}%）还没开预付款发票");
        var unpaid = gl.CvEntries.Where(e => prep.Contains(e.DocId) && e.Open).Sum(e => e.Remaining);
        if (unpaid != 0)
            throw new ArgumentException($"{setup}开了「过账时检查预付款」：{o.No} 的预付款还有 {Math.Abs(unpaid):N2}{(o.Currency == "" ? "" : " " + o.Currency)} 没付清");
    }

    /// 订单备注带到发票 (销售 / 采购设置): the order's 备注 onto its invoice.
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
        var picks = Pick(o, r.Lines, l => l.Qty - l.QtyDelivered, "收货", BlankRule(m, o.Side));
        if (picks.Count == 0) throw new ArgumentException($"{o.No} 没有要收的货");
        CheckPrepayment(gl, o);
        var reqByLine = (r.Lines ?? []).ToDictionary(x => x.LineNo);
        return Guarded(gl, o, () => {
        var d = GlOps.Post(gl, new DocReq("receipt", r.Date, m.ContactById(o.ContactId)!.Name, m.LocName(o.LocationId), null,
            picks.Select(p =>
            {
                reqByLine.TryGetValue(p.Line.LineNo, out var rq);
                return new LineReq(m.ItemById(p.Line.ItemId)!.Name, p.Qty, p.Line.Price, null, null, 0, 0, $"{o.No} 第 {p.Line.LineNo} 行",
                    Lot: rq?.Lot, Serial: rq?.Serial, Expiry: rq?.Expiry);
            }).ToList(),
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

    /// 撤销收货 (BC: Undo Receipt): reverses whole receipt OR specific line quantities that are still uninvoiced;
    /// proportionally reverses expected cost (1409 / 220202) and restores order QtyDelivered / OrderReceipt accurately.
    public static GlDoc UndoReceipt(GlBook gl, string no, CancelReq? r) =>
        UndoReceiptLines(gl, no, new UndoLinesReq(r?.Date, null, r?.ReasonCode));

    public static GlDoc UndoReceiptLines(GlBook gl, string no, UndoLinesReq? r)
    {
        var rc = gl.Doc(no) ?? throw new ArgumentException($"找不到单据：{no}");
        if (rc.Kind != GlKind.PurchaseReceipt || !rc.Posted) throw new ArgumentException($"{no} 不是已过账的采购收货");
        var partialLines = r?.Lines is { Count: > 0 } ? r.Lines : null;
        var orders = gl.M.Orders.Where(o => o.Lines.Any(l => l.Receipts.Any(x => x.DocNo == no))).ToList();
        var before = orders.Select(o => System.Text.Json.JsonSerializer.Serialize(o)).ToList();
        try
        {
            return gl.Atomic(() =>
            {
                var undoByLine = partialLines != null
                    ? partialLines.ToDictionary(x => x.LineNo, x => x.Qty)
                    : Enumerable.Range(1, rc.Lines.Count).ToDictionary(i => i, i =>
                    {
                        var ile = gl.Iles[rc.Lines[i - 1].IleNo - 1];
                        return ile.Qty - gl.Values.Where(v => v.IleNo == ile.No).Sum(v => v.InvoicedQty);
                    });

                var effectivePartial = partialLines ?? undoByLine.Where(kv => kv.Value > 0)
                    .Select(kv => new GlBook.ReturnLineReq(kv.Key, kv.Value)).ToList();
                if (effectivePartial.Count == 0)
                    throw new ArgumentException($"{no} 没有可撤销的未开票收货行");

                var d = GlOps.Reverse(gl, no, new ReverseReq(r?.Date ?? rc.Date, null, r?.ReasonCode), effectivePartial);
                d.Origin = partialLines == null ? $"撤销收货 {no}" : $"部分撤销收货 {no}";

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
        var picks = Pick(o, r.Lines, l => l.QtyDelivered - l.QtyInvoiced, "开票");
        if (picks.Count == 0) throw new ArgumentException($"{o.No} 没有已收货、还没开票的数量");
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
        CopyComment(m, o, d);
        foreach (var (rc, take) in plan) rc.QtyInvoiced += take;
        foreach (var (line, qty) in picks) line.QtyInvoiced += qty;
        o.PostedDocs.Add(d.No);
        gl.AfterOrderInvoice(o, d, picks);
        Done(o);
        return d;
        });
    }

    /// Sales order: post a Sales Shipment (BC: Ship). Posts outbound stock & expected COGS (发出商品) without recognizing revenue/AR yet.
    public static GlDoc ShipSales(GlBook gl, string no, OrderPostReq r)
    {
        var m = gl.M;
        var o = OpenOrder(m, no, OrderSide.Sales);
        var picks = Pick(o, r.Lines, l => l.Qty - l.QtyDelivered, "发货", BlankRule(m, o.Side));
        if (picks.Count == 0) throw new ArgumentException($"{o.No} 没有要发的货");
        CheckPrepayment(gl, o);
        var reqByLine = (r.Lines ?? []).ToDictionary(x => x.LineNo);
        return Guarded(gl, o, () =>
        {
            var d = GlOps.Post(gl, new DocReq("shipment", r.Date, m.ContactById(o.ContactId)!.Name, m.LocName(o.LocationId), null,
                picks.Select(p =>
                {
                    reqByLine.TryGetValue(p.Line.LineNo, out var rq);
                    return new LineReq(m.ItemById(p.Line.ItemId)!.Name, p.Qty, p.Line.Price, null, null, 0, 0, $"{o.No} 第 {p.Line.LineNo} 行",
                        Lot: rq?.Lot, Serial: rq?.Serial, Expiry: rq?.Expiry);
                }).ToList(),
                CurrencyCode: o.Currency, ExternalDocNo: r.ExternalDocNo));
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

    /// 撤销销售发货 (BC: Undo Shipment): reverses whole shipment OR specific uninvoiced line quantities,
    /// restores stock & reverses expected COGS (发出商品/暂估), and restores order QtyDelivered / OrderShipment.
    public static GlDoc UndoShipment(GlBook gl, string no, UndoLinesReq? r = null)
    {
        var shp = gl.Doc(no) ?? throw new ArgumentException($"找不到单据：{no}");
        if (shp.Kind != GlKind.SalesShipment || !shp.Posted) throw new ArgumentException($"{no} 不是已过账的销售发货单");
        var partialLines = r?.Lines is { Count: > 0 } ? r.Lines : null;
        var orders = gl.M.Orders.Where(o => o.Lines.Any(l => l.Shipments.Any(x => x.DocNo == no))).ToList();
        var before = orders.Select(o => System.Text.Json.JsonSerializer.Serialize(o)).ToList();
        try
        {
            return gl.Atomic(() =>
            {
                var undoByLine = partialLines != null
                    ? partialLines.ToDictionary(x => x.LineNo, x => x.Qty)
                    : Enumerable.Range(1, shp.Lines.Count).ToDictionary(i => i, i =>
                    {
                        var ile = gl.Iles[shp.Lines[i - 1].IleNo - 1];
                        return Math.Abs(ile.Qty) - Math.Abs(gl.Values.Where(v => v.IleNo == ile.No).Sum(v => v.InvoicedQty));
                    });

                var effectivePartial = partialLines ?? undoByLine.Where(kv => kv.Value > 0)
                    .Select(kv => new GlBook.ReturnLineReq(kv.Key, kv.Value)).ToList();
                if (effectivePartial.Count == 0)
                    throw new ArgumentException($"{no} 没有可撤销的未开票发货行");

                var d = GlOps.Reverse(gl, no, new ReverseReq(r?.Date ?? shp.Date, null, r?.ReasonCode), effectivePartial);
                d.Origin = partialLines == null ? $"撤销发货 {no}" : $"部分撤销发货 {no}";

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
        var picks = Pick(o, r.Lines, l => l.QtyDelivered - l.QtyInvoiced, "开票");
        if (picks.Count == 0) throw new ArgumentException($"{o.No} 没有已发货、还没开票的数量");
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
                lines.Add(new LineReq(null, take, line.Price, null, null, 0, 0, $"{o.No} 第 {line.LineNo} 行",
                    Taxes: TaxCodes(m, line), ShipmentNo: sh.DocNo, ShipmentLine: sh.LineNo));
                plan.Add((sh, take));
                left -= take;
            }
        }
        return Guarded(gl, o, () =>
        {
            var d = GlOps.Post(gl, new DocReq("sale", r.Date, m.ContactById(o.ContactId)!.Name, m.LocName(o.LocationId), null, lines,
                CurrencyCode: o.Currency, ExternalDocNo: r.ExternalDocNo ?? (o.ExtDocNo == "" ? null : o.ExtDocNo)));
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
        var picks = Pick(o, r.Lines, l => l.Qty - l.QtyInvoiced, "发货开票", BlankRule(m, o.Side));
        if (picks.Count == 0) throw new ArgumentException($"{o.No} 没有要发的货");
        CheckPrepayment(gl, o);
        return Guarded(gl, o, () => {
        var d = GlOps.Post(gl, new DocReq("sale", r.Date, m.ContactById(o.ContactId)!.Name, m.LocName(o.LocationId), null,
            picks.Select(p => new LineReq(m.ItemById(p.Line.ItemId)!.Name, p.Qty, p.Line.Price, null, null, 0, 0, $"{o.No} 第 {p.Line.LineNo} 行",
                Taxes: TaxCodes(m, p.Line))).ToList(),
            CurrencyCode: o.Currency, ExternalDocNo: r.ExternalDocNo ?? (o.ExtDocNo == "" ? null : o.ExtDocNo)));
        d.Origin = $"{o.Side.Text()} {o.No}";
        CopyComment(m, o, d);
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
        m.RequireTradeFeature(TradeFeature.PriceLists);
        var p = new PriceLine();
        FillPrice(m, p, r);
        p.Id = m.NextId();
        m.PriceLines.Add(p);
        return p;
    }

    /// 修改价格行: the same checks as a new line; every field is replaced by the request.
    public static PriceLine SetPrice(BcMaster m, int id, PriceLineReq r)
    {
        var p = m.PriceLines.FirstOrDefault(x => x.Id == id) ?? throw new ArgumentException($"找不到价格行 #{id}");
        FillPrice(m, p, r);
        return p;
    }

    /// Checks the request first, then writes it to the line (nothing changes when a check fails).
    static void FillPrice(BcMaster m, PriceLine p, PriceLineReq r)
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
        p.Side = side; p.ItemId = item.Id; p.ContactId = contact; p.Currency = r.CurrencyCode ?? "";
        p.MinQty = r.MinQty; p.UnitPrice = r.UnitPrice; p.StartDate = r.StartDate; p.EndDate = r.EndDate;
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

    /// Strict purchase price resolution (no silent 0!):
    /// PriceList -> vendor's most recent purchase price -> global LastDirectCost -> StandardCost -> explicit ValidationDomainException.
    public decimal ResolvePurchasePrice(Item item, int vendorId, string currency, decimal qty, DateTime date)
    {
        if (PriceFor(OrderSide.Purchase, item, vendorId, currency, qty, date) is decimal pl && pl > 0m)
            return pl;

        // Vendor-specific most recent posted purchase price (converting currency if needed)
        if (vendorId != 0)
        {
            var vendorDoc = Docs
                .Where(d => d.Posted && d.ContactId == vendorId && d.Kind is GlKind.PurchaseInvoice or GlKind.PurchaseReceipt)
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
            $"商品 {item.Name} 未填写采购单价，且采购价目表、历史采购记录与标准成本均无可用价格，请明确填写单价");
    }
}
