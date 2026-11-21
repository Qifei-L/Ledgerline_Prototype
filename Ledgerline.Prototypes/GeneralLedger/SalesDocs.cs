using System.Text.Json;
using System.Text.Json.Serialization;

namespace Ledgerline.Prototypes.GeneralLedger;

// 销售和应收：未过账销售单据 (BC: Sales Header / Sales Line), mirroring PurchaseDocs.cs. A draft changes freely while 未结 (Open);
// posting goes through the book's posting code: 销售发货 (Posted Sales Shipment: the item ledger entries, cost as expected cost),
// 销售发票 (revenue, VAT, the customer ledger entry; invoicing a shipment turns its expected cost into actual cost and COGS) and
// 销售贷项 (the goods come back applied to the entry they left on, at its cost). Drafts are kept with the company's master data
// (BcMaster.SalesDrafts, so the book file keeps them without a format change) and deleted once fully posted, as BC does.
// 销售报价 (Sales Quote: 生成订单) and 销售退货订单 (Sales Return Order: 收货 → 已过账退货收货, 开票 → 已过账销售贷项通知单) and
// 撤销发货 / 撤销退货收货 are in SalesReturns.cs.
// Not here: blanket orders, G/L account / resource lines, prepayments, approvals (Approvals.cs is purchase-only).

/// BC: Sales Header."Document Type" (the ones the prototype has).
public enum SalesDocType { Order, Invoice, CreditMemo, Quote, ReturnOrder }

/// BC: Sales Header.Status.
public enum SalesStatus { Open, Released }

/// BC: Sales Line.Type (商品; blank = a text line).
public enum SalesLineType { Item, Comment }

public static class SalesText
{
    public static string Text(this SalesDocType t) => t switch
    {
        SalesDocType.Order => "销售订单", SalesDocType.Invoice => "销售发票", SalesDocType.Quote => "销售报价", SalesDocType.ReturnOrder => "销售退货订单", _ => "销售贷项通知单"
    };

    /// Number series of the drafts (BC: Sales & Receivables Setup → No. Series); posted ones are SHPT / SI / SCM (GlKind).
    public static string Prefix(this SalesDocType t) => t switch
    {
        SalesDocType.Order => "SO", SalesDocType.Invoice => "SDI", SalesDocType.Quote => "SQ", SalesDocType.ReturnOrder => "SRO", _ => "SDC"
    };

    public static string Key(this SalesDocType t) => t switch
    {
        SalesDocType.Order => "order", SalesDocType.Invoice => "invoice", SalesDocType.Quote => "quote", SalesDocType.ReturnOrder => "returnOrder", _ => "creditMemo"
    };

    public static string Page(this SalesDocType t) => t switch
    {
        SalesDocType.Order => "ar.sales-order", SalesDocType.Invoice => "ar.sales-invoice", SalesDocType.Quote => "ar.sales-quote",
        SalesDocType.ReturnOrder => "ar.sales-return-order", _ => "ar.sales-credit-memo"
    };

    /// The goods come back into stock (credit memo, return order): item tracking and appl.-from entries are inbound.
    public static bool Inbound(this SalesDocType t) => t is SalesDocType.CreditMemo or SalesDocType.ReturnOrder;

    public static SalesDocType ParseSalesType(string? s) => s switch
    {
        "order" or "订单" or "销售订单" => SalesDocType.Order,
        "invoice" or "发票" or "销售发票" => SalesDocType.Invoice,
        "creditMemo" or "credit-memo" or "贷项通知单" or "销售贷项通知单" => SalesDocType.CreditMemo,
        "quote" or "报价" or "销售报价" => SalesDocType.Quote,
        "returnOrder" or "return-order" or "退货订单" or "销售退货订单" => SalesDocType.ReturnOrder,
        _ => throw new UiFieldException("type", $"销售单据类型看不懂：{s}（quote / order / invoice / creditMemo / returnOrder）")
    };

    public static string Text(this SalesStatus s) => s == SalesStatus.Open ? "未结" : "已发布";
    public static string Key(this SalesStatus s) => s == SalesStatus.Open ? "open" : "released";

    public static string Text(this SalesLineType t) => t == SalesLineType.Item ? "商品" : "";
    public static string Key(this SalesLineType t) => t == SalesLineType.Item ? "item" : "comment";

    public static SalesLineType ParseSalesLineType(string? s) => s switch
    {
        null or "" or "item" or "商品" => SalesLineType.Item,
        "comment" or "备注" => SalesLineType.Comment,
        _ => throw new UiFieldException("type", $"行类型看不懂：{s}（原型的销售行只有 item 商品 / comment 备注）")
    };
}

/// An unposted sales document (BC: Sales Header + its Sales Lines).
public class SalesDraft
{
    public string No { get; set; } = "";
    public SalesDocType Type { get; set; }
    /// 销售客户 (Sell-to Customer) and 收单客户 (Bill-to Customer, 0 = the sell-to customer): the bill-to customer is posted to
    /// (customer ledger entry, receivables, posting groups, VAT, currency, payment terms, prices incl. VAT).
    public int CustomerId { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int BillToId { get; set; }
    [JsonIgnore] public int BillTo => BillToId != 0 ? BillToId : CustomerId;
    public DateTime OrderDate { get; set; }
    public DateTime DocumentDate { get; set; }
    public DateTime PostingDate { get; set; }
    public DateTime? DueDate { get; set; }
    public DateTime? ShipmentDate { get; set; }
    public int LocationId { get; set; }
    public string Currency { get; set; } = "";
    public string PaymentTerms { get; set; } = "";
    /// 价格含增值税 (Prices Including VAT): the lines' unit prices include VAT (from the bill-to customer's card).
    public bool PricesInclVat { get; set; }
    /// 外部单据编号 (External Document No.): the customer's order no.
    public string ExternalDocNo { get; set; } = "";
    public string? YourReference { get; set; }
    public string? PostingDescription { get; set; }
    public SalesStatus Status { get; set; }
    public string AssignedUser { get; set; } = "";
    /// 核销到单据编号 (Applies-to Doc. No.): the posted sales invoice a credit memo / return order is applied to.
    public string AppliesToDocNo { get; set; } = "";
    /// 报价编号 (Quote No.): the sales quote an order was made from (生成订单, SalesReturns.cs).
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public string? QuoteNo { get; set; }
    /// 报价有效期至 (Quote Valid Until Date) of a quote.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public DateTime? QuoteValidUntil { get; set; }
    /// 销售联系人 (Sell-to Contact): a quote may be for a contact (a prospect) who is not a customer yet; on a customer's document,
    /// the contact person (blank = the card's primary contact). 生成订单 needs a customer.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public string? ContactName { get; set; }
    public string? Dept { get; set; }
    public string? Project { get; set; }
    /// 来源单据编号: what 复制单据 / 获取要冲销的已过账单据行 take lines from (BC asks on a request page; the desktop has a field).
    public string SourceDocNo { get; set; } = "";
    public List<SalesDraftLine> Lines { get; set; } = new();
}

/// BC: Sales Line.
public class SalesDraftLine
{
    public int LineNo { get; set; }
    public SalesLineType Type { get; set; }
    public string No { get; set; } = "";
    public string Description { get; set; } = "";
    public decimal Quantity { get; set; }
    /// 单位代码 / 每单位数量 ("" = base unit): quantities and the unit price are per this unit; posting converts to base units.
    public string Uom { get; set; } = "";
    public decimal QtyPerUom { get; set; } = 1;
    /// 单价 (Unit Price, excl. or incl. VAT per the header), in the document's currency, per the line's unit.
    public decimal UnitPrice { get; set; }
    public decimal LineDiscountPct { get; set; }
    /// 单位成本（本位币）(Unit Cost (LCY)): shown on the line; a credit memo line without 应用自商品分录 brings the goods back at it.
    public decimal UnitCostLcy { get; set; }
    public decimal QtyToShip { get; set; }
    public decimal QtyShipped { get; set; }
    public decimal QtyToInvoice { get; set; }
    public decimal QtyInvoiced { get; set; }
    /// 待收货退货数量 / 已收货退货数量 (Return Qty. to Receive / Return Qty. Received) of a return order line.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal ReturnQtyToReceive { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal ReturnQtyReceived { get; set; }
    public DateTime? ShipmentDate { get; set; }
    public string VatProd { get; set; } = "";
    public string? Dept { get; set; }
    public string? Project { get; set; }
    public string? VariantCode { get; set; }
    public string? BinCode { get; set; }
    /// 应用到商品分录 (Appl.-to Item Entry, orders / invoices): the inbound entry the goods leave from (0 = by costing method).
    /// 应用自商品分录 (Appl.-from Item Entry, credit memos): the outbound sale entry whose cost comes back.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int ApplToItemEntry { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int ApplFromItemEntry { get; set; }
    /// Item ledger entries this order line's shipments (a return order line's return receipts) posted: what invoicing takes from.
    public List<int> Iles { get; set; } = new();
    /// 商品追踪行 (SalesTracking.cs): base units; QtyToHandle = to ship, ApplToItemEntry = the tracking line's appl.-to / appl.-from entry.
    public List<PurchTrackLine> Tracking { get; set; } = new();
}

public partial class BcMaster
{
    /// Unposted sales documents (SalesDocs.cs) and the last number used per series (SO, SDI, SDC).
    public List<SalesDraft> SalesDrafts { get; set; } = new();
    public Dictionary<string, int> SalesSeq { get; set; } = new();
}

public partial class GlLine
{
    /// 销售发票行开票的已过账销售发货行 (Shipment No. / Line No. in BC): the shipment's item ledger entry this invoice line invoices.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int SalesShipmentIleNo { get; set; }
    /// 销售贷项通知单行开票的已过账退货收货行 (Return Receipt No. / Line No. in BC): the return receipt's item ledger entry it credits.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int ReturnReceiptIleNo { get; set; }
}

public partial class GlBook
{
    public List<SalesDraft> SalesDrafts => M.SalesDrafts;

    public SalesDraft SalesDraft(string? no) => SalesDrafts.FirstOrDefault(d => d.No.Equals(no ?? "", StringComparison.OrdinalIgnoreCase))
        ?? throw new UiFieldException("no", $"找不到销售单据：{no}");

    // ---------- one unit of work: all or nothing, drafts included ----------

    record SalesState(List<SalesDraft> Drafts, Dictionary<string, int> Seq);

    /// Run a sales draft change or posting as one unit: if it throws (or is only a preview), the ledgers and drafts are as before.
    public T SalesUnit<T>(Func<T> f)
    {
        var mark = MarkNow();
        _depth++;
        try
        {
            var json = JsonSerializer.Serialize(new SalesState(M.SalesDrafts, M.SalesSeq));
            OnUndo(() =>
            {
                var s = JsonSerializer.Deserialize<SalesState>(json)!;
                M.SalesDrafts.Clear(); M.SalesDrafts.AddRange(s.Drafts);
                M.SalesSeq.Clear(); foreach (var (k, v) in s.Seq) M.SalesSeq[k] = v;
            });
            return f();
        }
        catch (ArgumentException) { Rollback(mark, true); throw; }
        finally { _depth--; if (_depth == 0) _undo.Clear(); }
    }

    // ---------- header ----------

    public SalesDraft NewSalesDraft(SalesDocType type)
    {
        var prefix = type.Prefix();
        string no;
        do { M.SalesSeq[prefix] = M.SalesSeq.GetValueOrDefault(prefix) + 1; no = $"{prefix}-{M.SalesSeq[prefix]:000}"; }
        while (SalesDrafts.Any(d => d.No == no));
        var date = WorkDate;
        var d = new SalesDraft
        {
            No = no, Type = type, OrderDate = date, DocumentDate = date, PostingDate = date, ShipmentDate = date,
            LocationId = M.Locations.FirstOrDefault()?.Id ?? 0, PostingDescription = $"{type.Text()} {no}"
        };
        SalesDrafts.Add(d);
        return d;
    }

    public Contact CustomerOf(SalesDraft d) => M.ContactById(d.CustomerId) ?? throw new UiFieldException("sellToCustomerNo", $"{d.No} 还没有填销售客户");
    public Contact BillToOf(SalesDraft d) => M.ContactById(d.BillTo) ?? CustomerOf(d);

    Contact FindCustomer(string no, string field) =>
        M.Contacts.FirstOrDefault(x => x.IsCustomer && (x.Cust.No == no || x.Name == no))
            ?? M.Contacts.FirstOrDefault(x => x.IsCustomer && x.Name.Contains(no))
            ?? throw new UiFieldException(field, $"找不到客户：{no}");

    /// 销售客户编号: the card fills the location, and its 收单客户编号 (Bill-to Customer No.) the bill-to customer (itself when blank),
    /// which fills currency, payment terms (due date) and prices incl. VAT, as BC does. Blocked 全部 refuses the document.
    public void SetCustomer(SalesDraft d, string no)
    {
        var c = FindCustomer(no, "sellToCustomerNo");
        if (c.Id == d.CustomerId) return;
        // A quote for a contact (no customer yet) takes its customer later with its lines (BC: the contact becomes a customer).
        var prospect = d.Type == SalesDocType.Quote && d.CustomerId == 0;
        if (d.Lines.Count > 0 && !prospect) throw new UiFieldException("sellToCustomerNo", "单据已经有行，不能再改客户（BC 会重建行；原型请先删掉行）");
        if (c.Cust.Blocked == PartyBlocked.All) throw new UiFieldException("sellToCustomerNo", $"客户 {c.Name} 已冻结（{c.Cust.Blocked.Text()}）");
        d.CustomerId = c.Id;
        if (c.Cust.LocationCode != "" && M.Locations.FirstOrDefault(l => l.Name == c.Cust.LocationCode) is { } loc) d.LocationId = loc.Id;
        var bill = c.Cust.BillPayToNo != "" ? M.Contacts.FirstOrDefault(x => x.IsCustomer && x.Cust.No == c.Cust.BillPayToNo) : null;
        if (bill is { Cust.Blocked: PartyBlocked.All }) throw new UiFieldException("sellToCustomerNo", $"客户 {c.Name} 的收单客户 {bill.Name} 已冻结");
        if (d.Lines.Count > 0 && ((bill ?? c).Currency != d.Currency || (bill ?? c).Cust.PricesIncludingVat != d.PricesInclVat))
            throw new UiFieldException("sellToCustomerNo", $"客户 {c.Name} 的币种或「价格含增值税」和报价不同，报价已经有行：先删掉行");
        ApplyBillTo(d, bill ?? c);
    }

    void ApplyBillTo(SalesDraft d, Contact b)
    {
        d.BillToId = b.Id == d.CustomerId ? 0 : b.Id;
        d.Currency = b.Currency;
        d.PaymentTerms = b.PaymentTerms;
        d.PricesInclVat = b.Cust.PricesIncludingVat;
        CalcSalesDueDate(d);
    }

    /// 收单客户编号 (blank = the sell-to customer). Not once something of the document posted.
    public void SetBillTo(SalesDraft d, string no)
    {
        CustomerOf(d);
        var b = no == "" ? CustomerOf(d) : FindCustomer(no, "billToCustomerNo");
        if (b.Id == d.BillTo) return;
        if (d.Lines.Any(Posted)) throw new UiFieldException("billToCustomerNo", "单据已经过账过（发货 / 开票），不能再改收单客户");
        if (b.Cust.Blocked == PartyBlocked.All) throw new UiFieldException("billToCustomerNo", $"客户 {b.Name} 已冻结");
        if (d.Lines.Count > 0 && (b.Currency != d.Currency || b.Cust.PricesIncludingVat != d.PricesInclVat))
            throw new UiFieldException("billToCustomerNo", $"收单客户 {b.Name} 的币种或「价格含增值税」和单据不同，单据已经有行：先删掉行（BC 会按新设置重算行）");
        ApplyBillTo(d, b);
    }

    public void CalcSalesDueDate(SalesDraft d) =>
        d.DueDate = Terms(d.PaymentTerms) is { } t ? DateFormula.Calc(t.DueDateCalc, d.DocumentDate) : d.DocumentDate;

    /// 价格含增值税 on the header: the lines' unit prices are turned to the other basis (BC asks; here always).
    public void SetPricesInclVat(SalesDraft d, bool incl)
    {
        if (incl == d.PricesInclVat) return;
        if (d.Lines.Any(Posted)) throw new UiFieldException("pricesIncludingVat", "单据已经过账过，不能改「价格含增值税」");
        foreach (var l in d.Lines.Where(l => l.Type == SalesLineType.Item && l.No != ""))
        {
            var r = VatRateOf(d, l);
            l.UnitPrice = Math.Round(incl ? l.UnitPrice * (1 + r) : l.UnitPrice / (1 + r), 5, MidpointRounding.AwayFromZero);
        }
        d.PricesInclVat = incl;
    }

    /// The VAT rate a line's price includes or not (normal VAT only; 0 when the setup is missing or is not normal VAT).
    decimal VatRateOf(SalesDraft d, SalesDraftLine l)
    {
        if (d.CustomerId == 0 || l.VatProd == "") return 0;
        try { var t = M.VatRow(BillToOf(d).VatBus, l.VatProd); return t.CalcType == VatCalcType.Normal && !t.PriceIncluded ? t.Rate : 0; }
        catch (ArgumentException) { return 0; }
    }

    // ---------- lines ----------

    public SalesDraftLine NewSalesLine(SalesDraft d, int? before = null)
    {
        var l = new SalesDraftLine { ShipmentDate = d.ShipmentDate };
        var at = before is int b ? d.Lines.FindIndex(x => x.LineNo == b) : -1;
        if (at < 0)
        {
            l.LineNo = (d.Lines.Select(x => x.LineNo).DefaultIfEmpty(0).Max() / 10000 + 1) * 10000;
            d.Lines.Add(l);
            return l;
        }
        var prev = at == 0 ? 0 : d.Lines[at - 1].LineNo;
        l.LineNo = (prev + d.Lines[at].LineNo) / 2;
        if (l.LineNo == prev) throw new ArgumentException("这两行之间放不下新行了");
        d.Lines.Insert(at, l);
        return l;
    }

    public SalesDraftLine SalesLine(SalesDraft d, int lineNo) => d.Lines.FirstOrDefault(l => l.LineNo == lineNo)
        ?? throw new UiFieldException("lineNo", $"{d.No} 没有第 {lineNo} 行");

    static bool Posted(SalesDraftLine l) => l.QtyShipped != 0 || l.QtyInvoiced != 0 || l.ReturnQtyReceived != 0;

    /// 编号 on an item line (BC: Sales Line.No. validation): description, VAT product posting group, the item's 销售计量单位, unit
    /// price (the item's price for sales, per that unit, in the document's currency, incl. VAT when the header says so), unit cost.
    public void SetSalesLineNo(SalesDraft d, SalesDraftLine l, string no)
    {
        if (Posted(l)) throw new UiFieldException("no", "这一行已经过账过，不能改编号");
        if (l.Type != SalesLineType.Item) throw new UiFieldException("no", "说明行没有编号");
        var item = GlOps.FindItem(M, no);
        if (item.Blocked || item.SalesBlocked) throw new UiFieldException("no", $"商品 {item.Name} 已冻结{(item.Blocked ? "" : "销售")}");
        l.No = item.No; l.Description = item.Name; l.VatProd = item.VatProd; l.VariantCode = null;
        var u = item.SalesUomOf();
        l.Uom = u.Code; l.QtyPerUom = u.QtyPer;
        l.BinCode = item.Type == ItemType.Inventory ? DefaultBin(item.Id, d.LocationId) : null;
        l.Tracking.Clear(); l.ApplToItemEntry = 0; l.ApplFromItemEntry = 0;
        PriceLine(d, l, item);
    }

    void PriceLine(SalesDraft d, SalesDraftLine l, Item item)
    {
        var lcy = EffectivePrice(item) * l.QtyPerUom;
        decimal price;
        try { price = d.Currency == "" ? lcy : lcy / RateAt(d.Currency, d.PostingDate); }
        catch (ArgumentException) { price = 0; }
        if (d.PricesInclVat) price *= 1 + VatRateOf(d, l);
        l.UnitPrice = Math.Round(price, 5, MidpointRounding.AwayFromZero);
        var q = ItemQty(item.Id);
        l.UnitCostLcy = q > 0 ? Money.Round(ItemValue(item.Id) / q * l.QtyPerUom) : Money.Round(item.StandardCost * l.QtyPerUom);
    }

    public void SetSalesLineUom(SalesDraft d, SalesDraftLine l, string code)
    {
        if (l.Type != SalesLineType.Item || l.No == "") throw new UiFieldException("unitOfMeasureCode", "只有商品行有单位代码（先填编号）");
        if (Posted(l)) throw new UiFieldException("unitOfMeasureCode", "这一行已经过账过，不能改单位代码");
        var item = GlOps.FindItem(M, l.No);
        var u = item.UomOf(code, "unitOfMeasureCode");
        if (u.Code == l.Uom && u.QtyPer == l.QtyPerUom) return;
        l.Uom = u.Code; l.QtyPerUom = u.QtyPer;
        PriceLine(d, l, item);
    }

    /// 数量: the quantities to ship / invoice default to what is outstanding (BC: InitOutstanding, InitQtyToShip, InitQtyToInvoice).
    public void SetSalesQuantity(SalesDraft d, SalesDraftLine l, decimal qty)
    {
        if (qty < 0) throw new UiFieldException("quantity", "数量不能是负数（退货请用销售退货订单或销售贷项通知单）");
        var done = Math.Max(Math.Max(l.QtyShipped, l.QtyInvoiced), l.ReturnQtyReceived);
        if (qty < done) throw new UiFieldException("quantity", $"数量不能小于已经过账的数量 {done:0.#####}");
        l.Quantity = qty;
        InitSalesQtys(d, l);
    }

    public static void InitSalesQtys(SalesDraft d, SalesDraftLine l)
    {
        if (d.Type == SalesDocType.Order) { l.QtyToShip = l.Quantity - l.QtyShipped; l.QtyToInvoice = l.Quantity - l.QtyInvoiced; }
        else if (d.Type == SalesDocType.ReturnOrder) { l.ReturnQtyToReceive = l.Quantity - l.ReturnQtyReceived; l.QtyToInvoice = l.Quantity - l.QtyInvoiced; }
        else if (d.Type == SalesDocType.Quote) l.QtyToInvoice = 0;
        else l.QtyToInvoice = l.Quantity;
    }

    public void SetQtyToShip(SalesDraft d, SalesDraftLine l, decimal q)
    {
        if (d.Type != SalesDocType.Order) throw new UiFieldException("qtyToShip", "只有销售订单有待发货数量");
        var max = l.Quantity - l.QtyShipped;
        if (q < 0 || q > max) throw new UiFieldException("qtyToShip", $"待发货数量要在 0 ~ {max:0.#####}（数量减去已发货）");
        l.QtyToShip = q;
        // BC: Qty. to Invoice follows (what is shipped and not invoiced plus what ships now).
        l.QtyToInvoice = Math.Min(l.Quantity - l.QtyInvoiced, l.QtyShipped - l.QtyInvoiced + q);
    }

    public void SetSalesQtyToInvoice(SalesDraft d, SalesDraftLine l, decimal q)
    {
        if (d.Type is not (SalesDocType.Order or SalesDocType.ReturnOrder)) throw new UiFieldException("qtyToInvoice", "只有销售订单和销售退货订单有待开票数量");
        var max = l.Quantity - l.QtyInvoiced;
        if (q < 0 || q > max) throw new UiFieldException("qtyToInvoice", $"待开票数量要在 0 ~ {max:0.#####}（数量减去已开票）");
        l.QtyToInvoice = q;
    }

    /// 行金额 = 数量 × 单价 × (1 − 行折扣 %), in the document's currency (incl. VAT when the header says so).
    public decimal SalesLineAmount(SalesDraft d, SalesDraftLine l, decimal? qty = null) =>
        Money.Round((qty ?? l.Quantity) * NetUnitPrice(l), DecimalsOf(d.Currency));

    static decimal NetUnitPrice(SalesDraftLine l) => l.LineDiscountPct == 0 ? l.UnitPrice : l.UnitPrice * (100 - l.LineDiscountPct) / 100;

    /// The unit price a posted line carries: after the line discount, excl. VAT (a price incl. VAT is divided by 1 + the line's rate).
    decimal PostedUnitPrice(SalesDraft d, SalesDraftLine l)
    {
        var p = NetUnitPrice(l);
        return d.PricesInclVat ? p / (1 + VatRateOf(d, l)) : p;
    }

    // ---------- status ----------

    public PurchResult ReleaseSales(SalesDraft d)
    {
        if (d.Status == SalesStatus.Released) return new($"{d.No} 已经是已发布");
        // A quote may be for a contact who is not a customer yet (BC: Sell-to Contact No.).
        if (!(d.Type == SalesDocType.Quote && d.CustomerId == 0 && d.ContactName is { Length: > 0 })) CustomerOf(d);
        if (!d.Lines.Any(l => l.Quantity != 0)) throw new ArgumentException($"{d.Type.Text()} {d.No} 没有可发布的内容：至少要有一行数量不为 0");
        foreach (var l in d.Lines.Where(l => l.Quantity != 0 && l.No == "")) throw new ArgumentException($"第 {l.LineNo} 行有数量但没有编号");
        d.Status = SalesStatus.Released;
        return new($"{d.No} 已发布");
    }

    public PurchResult ReopenSales(SalesDraft d)
    {
        d.Status = SalesStatus.Open;
        return new($"{d.No} 已重新打开");
    }

    void CheckSalesOpen(SalesDraft d)
    {
        if (d.Status != SalesStatus.Open)
            throw new ArgumentException($"{d.Type.Text()} {d.No} 的状态是「{d.Status.Text()}」，必须是「未结」才能修改（BC：Status must be equal to 'Open'）：请先重新打开");
    }

    public void DeleteSalesDraft(SalesDraft d)
    {
        if (d.Lines.Any(l => l.QtyShipped != l.QtyInvoiced))
            throw new ArgumentException($"{d.No} 有已发货但还没开票的行，不能删除：先开票（BC：... has been shipped but not invoiced）");
        if (d.Type == SalesDocType.ReturnOrder && d.Lines.Any(l => l.ReturnQtyReceived != l.QtyInvoiced))
            throw new ArgumentException($"{d.No} 有已收货但还没开贷项通知单的行，不能删除：先开票（BC：... has been received but not invoiced）");
        SalesDrafts.Remove(d);
    }

    static object OpenSales(SalesDocType t, string no) => new { page = t.Page(), @params = new Dictionary<string, string> { ["no"] = no } };
    static object OpenSalesPage(string page, string no) => new { page, @params = new Dictionary<string, string> { ["no"] = no } };

    /// The desktop page of a posted sales document.
    public static string SalesPostedPage(GlKind k) => k switch
    {
        GlKind.SalesShipment => "ar.posted-shipment", GlKind.SalesCreditMemo => "ar.posted-sales-credit-memo",
        GlKind.SalesReturnReceipt => "ar.posted-return-receipt", _ => "ar.posted-sales-invoice"
    };

    // ---------- 复制单据 (Copy Document) ----------

    /// Copy another sales draft or a posted sales shipment / invoice / credit memo into this one. With the header the lines are
    /// replaced; quantities posted on the source are not copied.
    public PurchResult CopySalesDocument(SalesDraft d, string fromNo, bool includeHeader)
    {
        CheckSalesOpen(d);
        var src = SalesDrafts.FirstOrDefault(x => x.No.Equals(fromNo, StringComparison.OrdinalIgnoreCase));
        var posted = src == null ? Doc(fromNo) : null;
        if (src == null && posted is not { Posted: true, Kind: GlKind.SalesShipment or GlKind.SalesInvoice or GlKind.SalesCreditMemo or GlKind.SalesReturnReceipt })
            throw new UiFieldException("fromNo", $"找不到销售单据（草稿或已过账销售发货 / 发票 / 贷项 / 退货收货）：{fromNo}");
        if (src == d) throw new UiFieldException("fromNo", "不能把单据复制到它自己");
        var cust = src?.CustomerId ?? posted!.BuyFrom;
        var bill = src?.BillToId ?? (posted!.BuyFromId != null ? posted.ContactId : 0);
        if (includeHeader)
        {
            if (d.Lines.Any(Posted)) throw new ArgumentException($"{d.No} 已有过账过的行，不能连单据头一起复制");
            d.Lines.Clear();
            d.CustomerId = cust; d.BillToId = bill;
            var b = BillToOf(d);
            d.PricesInclVat = src?.PricesInclVat ?? b.Cust.PricesIncludingVat;
            d.LocationId = src?.LocationId ?? posted!.LocationId; d.Currency = src?.Currency ?? posted!.Currency;
            d.PaymentTerms = src?.PaymentTerms ?? posted!.PaymentTerms; d.Dept = src?.Dept ?? posted!.Dept; d.Project = src?.Project ?? posted!.Project;
            CalcSalesDueDate(d);
        }
        else if (d.CustomerId == 0) { d.CustomerId = cust; d.BillToId = bill; ApplyBillTo(d, BillToOf(d)); }
        else if (d.CustomerId != cust) throw new UiFieldException("fromNo", $"{fromNo} 是别的客户的单据（{M.ContactById(cust)?.Name}）");
        var added = 0;
        if (src != null)
            foreach (var l in src.Lines)
            {
                var n = NewSalesLine(d);
                n.Type = l.Type; n.No = l.No; n.Description = l.Description; n.UnitPrice = l.UnitPrice; n.LineDiscountPct = l.LineDiscountPct;
                n.VatProd = l.VatProd; n.Dept = l.Dept; n.Project = l.Project; n.Uom = l.Uom; n.QtyPerUom = l.QtyPerUom; n.VariantCode = l.VariantCode;
                n.UnitCostLcy = l.UnitCostLcy; n.BinCode = l.BinCode; n.Quantity = l.Quantity;
                InitSalesQtys(d, n);
                added++;
            }
        else
            foreach (var g in PostedSalesLines(posted!))
            {
                var n = NewSalesLine(d);
                n.Type = SalesLineType.Item; n.No = g.Item.No; n.Description = g.Item.Name; n.VatProd = g.VatProd;
                n.UnitPrice = d.PricesInclVat ? Math.Round(g.Price * (1 + g.Rate), 5, MidpointRounding.AwayFromZero) : g.Price;
                n.Dept = g.Line.Dept; n.Project = g.Line.Project; n.Uom = g.Line.Uom ?? ""; n.QtyPerUom = g.Line.QtyPerUom ?? 1; n.VariantCode = g.Line.VariantCode;
                n.Quantity = g.Line.PriceQty; n.UnitCostLcy = g.UnitCost;
                InitSalesQtys(d, n);
                added++;
            }
        return new($"已从 {fromNo} 复制 {added} 行到 {d.No}", OpenSales(d.Type, d.No));
    }

    /// The item lines of a posted sales document with what a draft needs: item, VAT group and rate, unit price excl. VAT (per the
    /// line's unit), the outbound entry (shipped or invoiced; for reversing) and the unit cost per the line's unit.
    record PostedSalesLine(GlLine Line, Item Item, string VatProd, decimal Rate, decimal Price, int OutIle, decimal UnitCost);

    // Lines undone by 撤销发货 / 撤销退货收货 and their correction lines are left out (SalesReturns.cs).
    List<PostedSalesLine> PostedSalesLines(GlDoc p) => p.Lines.Where((l, i) => l.ItemId != 0 && l.CorrectsLine == null && !p.Lines.Any(x => x.CorrectsLine == i + 1)).Select(l =>
    {
        var item = M.ItemById(l.ItemId)!;
        var tax = M.Tax(l.TaxCodeId);
        var outIle = l.SalesShipmentIleNo != 0 ? l.SalesShipmentIleNo : l.IleNo;
        var cost = outIle != 0 && Iles[outIle - 1].Qty != 0 ? Money.Round(Values.Where(v => v.IleNo == outIle).Sum(v => v.Amount) / Iles[outIle - 1].Qty * (l.QtyPerUom ?? 1)) : 0;
        return new PostedSalesLine(l, item, tax?.VatProd ?? item.VatProd, tax is { CalcType: VatCalcType.Normal, PriceIncluded: false } ? tax.Rate : 0, l.Price,
            p.Kind is GlKind.SalesCreditMemo or GlKind.SalesReturnReceipt ? 0 : outIle, cost);
    }).ToList();

    // ---------- 获取要冲销的已过账单据行 (Get Posted Document Lines to Reverse) ----------

    /// What of an outbound sale entry has not come back yet: its quantity less the return entries applied to it (a return receipt
    /// undone by 撤销退货收货 counts as not returned: its correction entry is applied to it on the same document).
    public decimal SalesReturnableQty(int ileNo) => -Iles[ileNo - 1].Qty - Iles.Where(x => x.ApplyFromIle == ileNo && x.Qty > 0)
        .Sum(x => x.Qty + Iles.Where(y => y.ApplyFromIle == x.No && y.Qty < 0 && y.DocId == x.DocId).Sum(y => y.Qty));

    /// Lines of posted sales invoices / shipments into a credit memo: each item line applied from the entry it left on (应用自商品分录,
    /// so the goods come back at that cost) with its lot / serial, for what has not come back yet; an invoice also becomes the credit
    /// memo's 核销到单据编号 when none is set.
    public PurchResult GetSalesLinesToReverse(SalesDraft d, IEnumerable<string> fromNos)
    {
        if (!d.Type.Inbound()) throw new ArgumentException("只有销售贷项通知单和销售退货订单能获取要冲销的已过账单据行");
        CheckSalesOpen(d);
        // What open credit memos / return orders already took from each entry and did not bring back yet.
        var onDrafts = SalesDrafts.Where(x => x.Type.Inbound()).SelectMany(x => x.Lines.Select(l => (x.Type, l)))
            .SelectMany(xl => xl.l.Tracking.Count > 0 ? xl.l.Tracking.Where(t => t.ApplToItemEntry != 0).Select(t => (Ile: t.ApplToItemEntry, Q: t.Qty - t.QtyHandled))
                : xl.l.ApplFromItemEntry != 0 ? [(Ile: xl.l.ApplFromItemEntry, Q: Uom.Base(xl.l.Quantity - (xl.Type == SalesDocType.ReturnOrder ? xl.l.ReturnQtyReceived : xl.l.QtyInvoiced), xl.l.QtyPerUom))] : [])
            .GroupBy(x => x.Ile).ToDictionary(g => g.Key, g => g.Sum(x => x.Q));
        var added = 0;
        foreach (var no in fromNos.Where(s => s.Trim() != "").Select(s => s.Trim()))
        {
            var p = Doc(no) is { Posted: true, Kind: GlKind.SalesInvoice or GlKind.SalesShipment } x ? x
                : throw new UiFieldException("from", $"找不到已过账的销售发票或销售发货：{no}");
            if (d.CustomerId == 0) { d.CustomerId = p.BuyFrom; d.BillToId = p.BuyFromId != null ? p.ContactId : 0; ApplyBillTo(d, BillToOf(d)); d.Currency = p.Currency; d.LocationId = p.LocationId; }
            else if (d.CustomerId != p.BuyFrom) throw new UiFieldException("from", $"{no} 是 {M.ContactById(p.BuyFrom)?.Name} 的单据，和本单据的客户不同");
            if (p.Currency != d.Currency) throw new UiFieldException("from", $"{no} 的币种和本单据不同");
            // No lines yet: the goods come back to where they left from (BC copies the location onto the lines).
            if (d.Lines.Count == 0 && p.LocationId != d.LocationId) d.LocationId = p.LocationId;
            if (p.LocationId != d.LocationId) throw new UiFieldException("from", $"{no} 的位置是 {M.LocName(p.LocationId)}，本单据是 {M.LocName(d.LocationId)}：本原型一张单据只用一个位置");
            if (p.Kind == GlKind.SalesInvoice && d.AppliesToDocNo == "") d.AppliesToDocNo = p.No;
            foreach (var g in PostedSalesLines(p))
            {
                var per = g.Line.QtyPerUom ?? 1;
                var full = g.Line.Qty;
                if (g.OutIle != 0 && g.Item.Type == ItemType.Inventory)
                {
                    var left = Math.Min(full, SalesReturnableQty(g.OutIle) - onDrafts.GetValueOrDefault(g.OutIle));
                    if (left <= 0) continue;
                    full = left;
                    onDrafts[g.OutIle] = onDrafts.GetValueOrDefault(g.OutIle) + left;
                }
                var n = NewSalesLine(d);
                n.Type = SalesLineType.Item; n.No = g.Item.No; n.Description = $"{g.Item.Name}（{p.No}）"; n.VatProd = g.VatProd;
                n.UnitPrice = d.PricesInclVat ? Math.Round(g.Price * (1 + g.Rate), 5, MidpointRounding.AwayFromZero) : g.Price;
                n.Dept = g.Line.Dept; n.Project = g.Line.Project; n.Uom = g.Line.Uom ?? ""; n.QtyPerUom = per; n.VariantCode = g.Line.VariantCode;
                n.Quantity = Uom.FromBase(full, per); n.UnitCostLcy = g.UnitCost;
                InitSalesQtys(d, n);
                if (g.OutIle == 0) { added++; continue; }
                var e = Iles[g.OutIle - 1];
                if (e.SerialNo != null || e.LotNo != null)
                    n.Tracking.Add(new PurchTrackLine { EntryNo = 1, SerialNo = e.SerialNo, LotNo = e.LotNo, ExpirationDate = e.Expiry, Qty = full, QtyToHandle = full, QtyToInvoice = full, ApplToItemEntry = e.No });
                else n.ApplFromItemEntry = e.No;
                added++;
            }
        }
        if (added == 0) throw new ArgumentException("没有可以冲销的行（这些单据的商品行都已经退完了）");
        return new($"已获取 {added} 行到 {d.No}", OpenSales(d.Type, d.No));
    }

    // ---------- 过账 (Post) ----------

    /// Post a draft. option: order = ship / invoice / shipAndInvoice; return order = receive / invoice / receiveAndInvoice; invoice
    /// and credit memo post in full. A fully shipped (received) and invoiced order / return order is deleted, as are posted invoices
    /// and credit memos; a partly posted one stays, released. A quote does not post (生成订单).
    public PurchResult PostSalesDraft(SalesDraft d, string? option)
    {
        if (d.Type == SalesDocType.Quote) throw new ArgumentException("销售报价不能过账：先「生成订单」");
        var retOrder = d.Type == SalesDocType.ReturnOrder;
        var (ship, invoice) = (d.Type, option) switch
        {
            (SalesDocType.Order, null or "" or "shipAndInvoice") or (SalesDocType.ReturnOrder, null or "" or "receiveAndInvoice") => (true, true),
            (SalesDocType.Order, "ship") or (SalesDocType.ReturnOrder, "receive") => (true, false),
            (SalesDocType.Order or SalesDocType.ReturnOrder, "invoice") => (false, true),
            (SalesDocType.Invoice or SalesDocType.CreditMemo, null or "" or "invoice") => (false, true),
            _ => throw new UiFieldException("option", $"过账选项看不懂：{option}（订单：ship / invoice / shipAndInvoice；退货订单：receive / invoice / receiveAndInvoice；发票、贷项通知单：invoice）")
        };
        var bill = BillToOf(d);
        var sell = CustomerOf(d);
        foreach (var c in new[] { sell, bill }.Distinct())
        {
            if (c.Cust.Blocked == PartyBlocked.All) throw new ArgumentException($"客户 {c.Name} 已冻结（{c.Cust.Blocked.Text()}）");
            if (ship && !retOrder && c.Cust.Blocked == PartyBlocked.Ship) throw new ArgumentException($"客户 {c.Name} 已冻结发货（{c.Cust.Blocked.Text()}）");
            if (invoice && c.Cust.Blocked == PartyBlocked.Invoice) throw new ArgumentException($"客户 {c.Name} 已冻结开票（{c.Cust.Blocked.Text()}）");
        }
        foreach (var l in d.Lines.Where(l => l.Quantity != 0 && l.No == "" && l.Type == SalesLineType.Item)) throw new ArgumentException($"第 {l.LineNo} 行有数量但没有编号");
        if (!InRange(d.PostingDate))
            throw new UiFieldException("postingDate", $"过账日期 {d.PostingDate:yyyy-MM-dd} 不在允许过账期间 {AllowFrom:yyyy-MM-dd} ~ {AllowTo:yyyy-MM-dd}");
        d.Status = SalesStatus.Released;
        var posted = new List<GlDoc>();
        var handled = ship && d.Lines.Any(l => (retOrder ? l.ReturnQtyToReceive : l.QtyToShip) != 0);
        if (ship && (retOrder ? PostSalesReturnReceipt(d, bill) : PostSalesShipment(d, bill)) is { } s) posted.Add(s);
        if (invoice)
        {
            // BC (Sales-Post): invoicing an order (return order) without shipping (receiving) takes at most what is shipped (received)
            // and not invoiced.
            var qtys = new Dictionary<SalesDraftLine, decimal>();
            foreach (var l in d.Lines.Where(l => l.Type == SalesLineType.Item && l.No != ""))
            {
                var q = d.Type switch
                {
                    SalesDocType.Order => Math.Min(l.QtyToInvoice, l.QtyShipped - l.QtyInvoiced),
                    SalesDocType.ReturnOrder => Math.Min(l.QtyToInvoice, l.ReturnQtyReceived - l.QtyInvoiced),
                    _ => l.Quantity
                };
                if (q > 0) qtys[l] = q;
            }
            if (qtys.Count > 0) posted.Add(PostSalesInvoiceSide(d, bill, qtys));
        }
        if (posted.Count == 0 && !handled)
            throw new ArgumentException($"没有要过账的内容（BC：There is nothing to post）：检查行上的{d.Type switch
            {
                SalesDocType.Order => "待发货数量 / 待开票数量（只开票时：已发货未开票的数量）",
                SalesDocType.ReturnOrder => "待收货退货数量 / 待开票数量（只开票时：已收货未开票的数量）",
                _ => "数量"
            }}");
        var done = d.Type switch
        {
            SalesDocType.Order => d.Lines.All(l => l.QtyInvoiced == l.Quantity && l.QtyShipped == l.Quantity),
            SalesDocType.ReturnOrder => d.Lines.All(l => l.QtyInvoiced == l.Quantity && l.ReturnQtyReceived == l.Quantity),
            _ => true
        };
        if (done) SalesDrafts.Remove(d);
        else foreach (var l in d.Lines) InitSalesQtys(d, l);
        var last = posted.LastOrDefault();
        var msg = (posted.Count == 0 ? $"已记为已{(retOrder ? "收货" : "发货")}（这些行没有分录）" : $"已过账：{string.Join("、", posted.Select(p => $"{(p.Kind == GlKind.SalesShipment ? "销售发货" : p.Kind.Text())} {p.No}"))}")
            + (done && d.Type == SalesDocType.Order ? $"；销售订单 {d.No} 已全部发货并开票，已删除" : "")
            + (done && retOrder ? $"；销售退货订单 {d.No} 已全部收货并开票，已删除" : "");
        return new(msg, done && last != null ? OpenSalesPage(SalesPostedPage(last.Kind), last.No) : OpenSales(d.Type, d.No));
    }

    GlDoc NewSalesDoc(SalesDraft d, GlKind kind)
    {
        var g = NewDoc(kind, d.PostingDate);
        // The bill-to customer is the document's contact (ledger entry, posting groups); the sell-to customer is kept beside it.
        g.ContactId = d.BillTo; g.BuyFromId = d.BillTo != d.CustomerId ? d.CustomerId : null;
        g.LocationId = d.LocationId; g.Currency = d.Currency; g.Dept = d.Dept; g.Project = d.Project;
        g.YourReference = d.YourReference is { Length: > 0 } yr ? yr : null;
        g.PostingDescription = d.PostingDescription is { Length: > 0 } pd ? pd : null;
        g.OrderNo = d.Type is SalesDocType.Order or SalesDocType.ReturnOrder ? d.No : "";
        g.ExtDocNo = d.ExternalDocNo;
        return g;
    }

    void PostSalesOrThrow(GlDoc g)
    {
        if (Post(g) is { } err) { Docs.Remove(g); throw new ArgumentException(err); }
    }

    static ItemUom SalesLineUom(SalesDraftLine l, Item item)
    {
        var u = item.UomOf(l.Uom, "unitOfMeasureCode");
        if (u.QtyPer != l.QtyPerUom) throw new UiFieldException("unitOfMeasureCode", $"第 {l.LineNo} 行：商品 {item.Name} 的计量单位 {u.Code} 每单位数量已改成 {u.QtyPer:0.#####}，行上是 {l.QtyPerUom:0.#####}：请重新选单位代码");
        return u;
    }

    /// 发货 (Ship): one posted sales shipment for the inventory lines' 待发货数量: item ledger entries out of stock at expected cost
    /// (one per lot / serial of the tracking lines' 待处理数量). Service / non-inventory lines only count as shipped.
    GlDoc? PostSalesShipment(SalesDraft d, Contact bill)
    {
        var todo = d.Lines.Where(l => l.Type == SalesLineType.Item && l.QtyToShip != 0).ToList();
        if (todo.Count == 0) return null;
        var g = NewSalesDoc(d, GlKind.SalesShipment);
        var map = new List<(SalesDraftLine Draft, GlLine Line)>();
        foreach (var l in todo)
        {
            var item = GlOps.FindItem(M, l.No);
            if (item.Type != ItemType.Inventory) continue;
            var u = SalesLineUom(l, item);
            var baseQ = Uom.Base(l.QtyToShip, u.QtyPer);
            var proto = new GlLine
            {
                ItemId = item.Id, Qty = baseQ, Price = PostedUnitPrice(d, l), Dept = l.Dept, Project = l.Project, BinCode = l.BinCode,
                VariantCode = l.VariantCode, ApplToIleNo = l.ApplToItemEntry, TaxCodeId = M.VatRow(bill.VatBus, l.VatProd).Id
            };
            if (item.Tracking != TrackingCode.None)
            {
                foreach (var part in SalesTrackedLines(d, l, item, u, l.QtyToShip, baseQ, proto, false, false)) { g.Lines.Add(part); map.Add((l, part)); }
                continue;
            }
            if (l.ApplToItemEntry != 0) CheckSalesApplTo(d, l, item, baseQ);
            var gl = Uom.Mark(proto, item, u, l.QtyToShip);
            g.Lines.Add(gl);
            map.Add((l, gl));
        }
        if (g.Lines.Count > 0) PostSalesOrThrow(g);
        foreach (var (dl, gl) in map) dl.Iles.Add(gl.IleNo);
        foreach (var l in todo)
        {
            SalesTrackHandled(l);
            l.QtyShipped += l.QtyToShip;
        }
        if (g.Lines.Count == 0) { Docs.Remove(g); return null; }
        return g;
    }

    void CheckSalesApplTo(SalesDraft d, SalesDraftLine l, Item item, decimal qty)
    {
        if (l.ApplToItemEntry < 1 || l.ApplToItemEntry > Iles.Count) throw new UiFieldException("applToItemEntry", $"第 {l.LineNo} 行：没有商品分类账分录 {l.ApplToItemEntry}");
        var e = Iles[l.ApplToItemEntry - 1];
        if (e.ItemId != item.Id || e.Qty <= 0) throw new UiFieldException("applToItemEntry", $"第 {l.LineNo} 行：商品分类账分录 {e.No} 不是 {item.Name} 的入库分录");
        if (e.LocationId != d.LocationId) throw new UiFieldException("applToItemEntry", $"第 {l.LineNo} 行：商品分类账分录 {e.No} 在 {M.LocName(e.LocationId)}，单据在 {M.LocName(d.LocationId)}");
        var left = ReturnableQty(e.No);
        if (qty > left) throw new UiFieldException("applToItemEntry", $"第 {l.LineNo} 行：商品分类账分录 {e.No}（{e.DocNo}）只剩 {left:0.#####}");
    }

    /// 开票 (Invoice) of an order, or the whole invoice / credit memo: revenue, VAT and the customer ledger entry. An order's
    /// inventory lines invoice their shipments' entries (oldest first; tracked: the lots / serials whose 待开票数量 say so); an invoice's
    /// inventory lines ship and invoice at once; a credit memo's come back applied from the entry they left on.
    GlDoc PostSalesInvoiceSide(SalesDraft d, Contact bill, Dictionary<SalesDraftLine, decimal> qtys)
    {
        var ret = d.Type.Inbound();
        var direct = d.Type is SalesDocType.Invoice or SalesDocType.CreditMemo;
        var g = NewSalesDoc(d, ret ? GlKind.SalesCreditMemo : GlKind.SalesInvoice);
        g.PaymentTerms = d.PaymentTerms;
        if (!ret)
        {
            g.DueDate = d.DueDate;
            if (Terms(d.PaymentTerms) is { DiscountPct: not 0 } t) { g.PmtDiscDate = DateFormula.Calc(t.DiscountDateCalc, d.DocumentDate); g.PmtDiscPct = t.DiscountPct; }
        }
        GlDoc? applyTo = null;
        if (d.AppliesToDocNo != "")
        {
            if (!ret) throw new ArgumentException("只有销售贷项通知单和销售退货订单能核销到单据");
            applyTo = Doc(d.AppliesToDocNo) is { Posted: true, Kind: GlKind.SalesInvoice } x && x.ContactId == d.BillTo ? x
                : throw new UiFieldException("appliesToDocNo", $"核销到单据编号 {d.AppliesToDocNo} 不是这个客户的已过账销售发票");
        }
        foreach (var (l, q) in qtys)
        {
            var item = GlOps.FindItem(M, l.No);
            var u = SalesLineUom(l, item);
            var baseQ = Uom.Base(q, u.QtyPer);
            var gl = new GlLine
            {
                ItemId = item.Id, Price = PostedUnitPrice(d, l), TaxCodeId = M.VatRow(bill.VatBus, l.VatProd).Id, Dept = l.Dept, Project = l.Project,
                VariantCode = l.VariantCode, WhtProd = item.WhtProd == "" ? null : item.WhtProd
            };
            var inv = item.Type == ItemType.Inventory;
            if (inv) gl.BinCode = l.BinCode;
            if (ret && inv) { gl.UnitCost = l.UnitCostLcy; gl.ApplToIleNo = l.ApplFromItemEntry; }
            else if (inv && direct) gl.ApplToIleNo = l.ApplToItemEntry;
            if (!inv || direct)
            {
                if (inv && item.Tracking != TrackingCode.None) { g.Lines.AddRange(SalesTrackedLines(d, l, item, u, q, baseQ, gl, ret, true)); continue; }
                if (inv && ret && l.ApplFromItemEntry != 0) CheckSalesApplFrom(l, item, l.ApplFromItemEntry, baseQ);
                if (inv && !ret && l.ApplToItemEntry != 0) CheckSalesApplTo(d, l, item, baseQ);
                gl.Qty = baseQ;
                g.Lines.Add(Uom.Mark(gl, item, u, q));
                continue;
            }
            // Order (return order): the shipments' (return receipts') entries of this line not invoiced yet.
            var invoiced = InvoicedQtys();
            var opens = l.Iles.Select(n => (Ile: n, Open: Math.Abs(Iles[n - 1].Qty) - Math.Abs(invoiced.GetValueOrDefault(n)))).Where(x => x.Open > 0).ToList();
            var takes = new List<(int Ile, decimal Take)>();
            if (item.Tracking != TrackingCode.None) takes = SalesTrackedTakes(l, item, opens, baseQ);
            else
            {
                var left = q == (ret ? l.ReturnQtyReceived : l.QtyShipped) - l.QtyInvoiced ? opens.Sum(x => x.Open) : baseQ;
                foreach (var (n, open) in opens)
                {
                    if (left == 0) break;
                    var take = Math.Min(open, left);
                    takes.Add((n, take)); left -= take;
                }
                if (left != 0) throw new ArgumentException($"第 {l.LineNo} 行（{item.Name}）：找不到还没开票的{(ret ? "退货收货" : "发货")}数量 {left:0.#####}");
            }
            var uomQtys = Uom.Split(q, u.QtyPer, takes.Select(x => x.Take).ToList());
            for (var k = 0; k < takes.Count; k++)
            {
                var part = gl.Copy();
                var e = Iles[takes[k].Ile - 1];
                part.Qty = takes[k].Take; part.LotNo = e.LotNo; part.SerialNo = e.SerialNo; part.Expiry = e.Expiry;
                if (ret) part.ReturnReceiptIleNo = e.No; else part.SalesShipmentIleNo = e.No;
                g.Lines.Add(Uom.Mark(part, item, u, uomQtys[k]));
            }
        }
        // 核销到单据编号: the credit memo's customer ledger entry is applied to the invoice's in the same posting (BC: Applies-to Doc. No.).
        if (applyTo != null)
            _hook = doc =>
            {
                var me = CvOf(CvSide.Customer).FirstOrDefault(e => e.DocId == doc.Id && e.Open);
                var target = CvOf(CvSide.Customer).FirstOrDefault(e => e.DocId == applyTo.Id && e.DocNo == applyTo.No && e.Open);
                if (me != null && target != null && me.Remaining != 0) ApplySet(doc, me, [new ApplyTarget(target)], doc.Date, NextApplicationNo());
            };
        PostSalesOrThrow(g);
        foreach (var (l, q) in qtys)
        {
            l.QtyInvoiced += q;
            SalesTrackInvoiced(l, direct, q);
            if (direct) l.QtyShipped = l.Quantity;
        }
        return g;
    }

    void CheckSalesApplFrom(SalesDraftLine l, Item item, int ileNo, decimal qty)
    {
        if (ileNo < 1 || ileNo > Iles.Count) throw new UiFieldException("applFromItemEntry", $"第 {l.LineNo} 行：没有商品分类账分录 {ileNo}");
        var e = Iles[ileNo - 1];
        if (e.ItemId != item.Id || e.Qty >= 0) throw new UiFieldException("applFromItemEntry", $"第 {l.LineNo} 行：商品分类账分录 {e.No} 不是 {item.Name} 的出库（销售）分录");
        var left = SalesReturnableQty(e.No);
        if (qty > left) throw new UiFieldException("applFromItemEntry", $"第 {l.LineNo} 行：商品分类账分录 {e.No}（{e.DocNo}）只剩 {left:0.#####} 可以退回");
    }

    // ---------- posting-engine parts (called from GlBook.PostCore) ----------

    /// 销售发货 (Sales Shipment): the goods leave stock (applied to 应用到商品分录 when given); the cost is expected cost (成本金额（预期）)
    /// until the invoice and goes to COGS then. With 预期成本过账到总账 the expected cost goes to the G/L at once, as BC posts it:
    /// Dr 销售成本科目（暂估）(COGS Account (Interim), general posting setup) / Cr 存货科目（暂估）(Inventory Account (Interim)); the
    /// entry keeps both (InterimAccountId = inventory interim, AccrualAccountId = COGS interim) so invoicing reverses them.
    void SalesShipmentEntry(GlDoc d, GlLine l, Item item, Contact contact, Ile ile)
    {
        var c = M.Cogs(item, contact);
        l.CogsAccountId = c.Id; l.CogsSource = c.Source;
        ile.Qty = -l.Qty; ile.ApplyFromIle = l.ApplToIleNo;
        ile.OffsetAccountId = c.Id;
        ile.FromShipment = true;
        SalesInterim(item, contact, ile);
    }

    void SalesInterim(Item item, Contact contact, Ile ile)
    {
        if (!M.InvSetup.ExpectedCostPostingToGl) return;
        ile.InterimAccountId = M.InventoryInterim(item, ile.LocationId).Id;
        ile.AccrualAccountId = M.CogsInterim(item, contact).Id;
    }

    /// The shipment's (return receipt's) cost from the replay as expected cost (成本金额（预期）); with 预期成本过账到总账 also to the G/L:
    /// a shipment Dr 销售成本科目（暂估）/ Cr 存货科目（暂估）, a return receipt the other way round.
    void PostSalesShipmentValue(GlDoc d, Ile ile, IEnumerable<(int Acc, decimal Amount)> parts)
    {
        var item = M.ItemById(ile.ItemId)!;
        var line = d.Lines.FirstOrDefault(x => x.IleNo == ile.No);
        var back = d.Kind == GlKind.SalesReturnReceipt;
        var first = true;
        foreach (var (acc, amount) in parts)
        {
            var ve = AddValue(d, ile, d.Date, acc, ile.OffsetAccountId, amount, false);
            ve.ExpectedAmount = amount; ve.ExpectedCost = true;
            if (first) { ve.IleQty = ile.Qty; first = false; }
            if (ile.InterimAccountId == 0) continue;
            ve.ExpectedPostedToGl = amount;
            Gl(d, d.Date, new Cell(ile.InterimAccountId, "存货过账设置 · 存货科目（暂估）"), amount, $"{item.Name} {(back ? "退货收货" : "销售发货")}（预期成本）", ile.LocationId, item.Id, line);
            Gl(d, d.Date, new Cell(ile.AccrualAccountId, "一般过账设置 · 销售成本科目（暂估）"), -amount, $"{item.Name} {(back ? "已退货收货未开贷项" : "已发货未开票")}（预期成本）", ile.LocationId, item.Id, line);
        }
    }

    /// An invoice line invoicing a posted shipment's entry (a credit memo line crediting a return receipt's): revenue and VAT (the cost
    /// follows in InvoiceSalesShipment). Returns the receivable it adds (takes off).
    decimal PostShippedSalesLine(GlDoc d, GlLine l, Item item, Contact contact, VatSetup? tax, TaxCalc? calc, decimal net)
    {
        var back = l.ReturnReceiptIleNo != 0;
        if (d.Kind != (back ? GlKind.SalesCreditMemo : GlKind.SalesInvoice)) throw new ArgumentException(back ? "只有销售贷项通知单能给退货收货开票" : "只有销售发票能给销售发货开票");
        var s = M.Sales(item, contact); var c = M.Cogs(item, contact);
        l.SalesAccountId = s.Id; l.SalesSource = s.Source; l.CogsAccountId = c.Id; l.CogsSource = c.Source;
        // The line's entry is the shipment's / return receipt's (查找分录 and the value entries' 销售金额).
        l.IleNo = back ? l.ReturnReceiptIleNo : l.SalesShipmentIleNo;
        Gl(d, d.Date, s, back ? net : -net, $"{item.Name} {(back ? "冲收入" : "收入")}", 0, item.Id, l);
        var (vat, _) = PostLineVat(d, l, item, tax, calc, s.Id);
        return back ? -(net + vat) : net + vat;
    }

    /// Invoicing a shipment (crediting a return receipt): the expected cost of the quantity invoiced becomes actual (the interim
    /// entries are reversed), Cr 存货 / Dr 销售成本 (a return receipt: Dr 存货 / Cr 销售成本); the entry's 已开票数量 follows.
    void InvoiceSalesShipment(GlDoc d, GlLine l)
    {
        var back = l.ReturnReceiptIleNo != 0;
        var ile = Iles[(back ? l.ReturnReceiptIleNo : l.SalesShipmentIleNo) - 1];
        var item = M.ItemById(ile.ItemId)!;
        if (Doc(ile.DocId) is not { Kind: GlKind.SalesShipment or GlKind.SalesReturnReceipt } src || (src.Kind == GlKind.SalesReturnReceipt) != back)
            throw new ArgumentException($"商品分类账分录 {ile.No} 不是{(back ? "退货收货" : "销售发货")}的分录");
        var vs = Values.Where(v => v.IleNo == ile.No).ToList();
        var sign = Math.Sign(ile.Qty);
        var open = Math.Abs(ile.Qty) - Math.Abs(vs.Sum(v => v.InvoicedQty));
        if (l.Qty > open) throw new ArgumentException($"{ile.DocNo} 的 {item.Name}{((ile.SerialNo ?? ile.LotNo) is { } tr ? " " + tr : "")} 只剩 {open:0.#####} 没开票，不能开 {l.Qty:0.#####}");
        var first = true;
        foreach (var grp in vs.GroupBy(v => v.InvAccountId))
        {
            decimal exp = grp.Sum(v => v.ExpectedAmount), expGl = grp.Sum(v => v.ExpectedPostedToGl);
            if (exp == 0 && expGl == 0 && !first) continue;
            var rev = l.Qty == open ? exp : Money.Round(exp * l.Qty / open);
            var revGl = l.Qty == open ? expGl : Money.Round(expGl * l.Qty / open);
            var ve = AddValue(d, ile, d.Date, grp.Key, ile.OffsetAccountId, 0, false);
            ve.ExpectedAmount = -rev; ve.ExpectedPostedToGl = -revGl;
            if (first) { ve.InvoicedQty = sign * l.Qty; first = false; }
            var memo = $"{item.Name}{((ile.SerialNo ?? ile.LotNo) is { } t ? " " + t : "")} 销售成本（{ile.DocNo}）";
            if (revGl != 0)
            {
                Gl(d, d.Date, new Cell(ile.InterimAccountId, "发货时的存货科目（暂估）"), -revGl, $"{item.Name} 冲回预期成本（{ile.DocNo}）", ile.LocationId, item.Id, l);
                Gl(d, d.Date, new Cell(ile.AccrualAccountId, "发货时的销售成本科目（暂估）"), revGl, $"{item.Name} 冲回预期成本（{ile.DocNo}）", ile.LocationId, item.Id, l);
            }
            Gl(d, d.Date, new Cell(grp.Key, InvSource(item, ile, grp.Key)), rev, $"{item.Name} 存货（实际成本，{ile.DocNo}）", ile.LocationId, item.Id, l);
            Gl(d, d.Date, new Cell(ile.OffsetAccountId, l.CogsSource), -rev, memo, ile.LocationId, item.Id, l);
        }
    }

    /// A sales credit memo line without an original invoice line (BC: a credit memo from the draft): revenue and VAT back on the
    /// posting setup's accounts, the goods into stock applied from 应用自商品分录 (at the cost they left at) or, without one, at the
    /// line's unit cost. Returns the receivable it takes off (negative).
    decimal SalesReturnEntry(GlDoc d, GlLine l, Item item, Contact contact, VatSetup? tax, TaxCalc? calc, decimal net, Ile ile)
    {
        var s = M.Sales(item, contact); var c = M.Cogs(item, contact);
        l.SalesAccountId = s.Id; l.SalesSource = s.Source; l.CogsAccountId = c.Id; l.CogsSource = c.Source;
        ile.Qty = l.Qty; ile.ApplyFromIle = l.ApplToIleNo; ile.OffsetAccountId = c.Id;
        if (l.ApplToIleNo == 0 && l.UnitCost is decimal uc) ile.FixedAmount = Money.Round(l.PriceQty * uc);
        Gl(d, d.Date, s, net, $"{item.Name} 冲收入", 0, item.Id, l);
        var (vat, _) = PostLineVat(d, l, item, tax, calc, s.Id);
        return -(net + vat);
    }
}

// ---------- sales documents entered in code (demo seeds, checks) ----------

/// A sales document as code enters it. Lines use LineReq: Item, Qty, Price (0 = the item's price), Serial / Lot / Tracking.
public record SalesEntryReq(SalesDocType Type, string Customer, DateTime Date, List<LineReq> Lines, string? Location = null, string? ExternalDocNo = null, string? AppliesToDocNo = null);

public partial class GlBook
{
    public SalesDraft EnterSalesDraft(SalesEntryReq r)
    {
        var d = NewSalesDraft(r.Type);
        SetCustomer(d, r.Customer);
        if (r.Location != null) d.LocationId = (M.Locations.FirstOrDefault(x => x.Name == r.Location) ?? throw new ArgumentException($"找不到仓库：{r.Location}")).Id;
        d.OrderDate = d.DocumentDate = d.PostingDate = r.Date; d.ShipmentDate = r.Date;
        d.ExternalDocNo = r.ExternalDocNo ?? ""; d.AppliesToDocNo = r.AppliesToDocNo ?? "";
        CalcSalesDueDate(d);
        foreach (var x in r.Lines)
        {
            var l = NewSalesLine(d);
            SetSalesLineNo(d, l, x.Item ?? throw new ArgumentException("销售行要有商品"));
            if ((x.Unit ?? x.Uom) is { } uom) SetSalesLineUom(d, l, uom);
            SetSalesQuantity(d, l, x.Qty);
            if (x.Price != 0) l.UnitPrice = x.Price;
            var item = GlOps.FindItem(M, l.No);
            if (item.Tracking == TrackingCode.None || item.Type != ItemType.Inventory) continue;
            foreach (var g in x.Tracking ?? (x.Lot != null || x.Serial != null ? [new TrackReq(x.Lot, x.Serial, x.Expiry, Uom.Base(x.Qty, l.QtyPerUom))] : []))
                SelectSalesTrackEntry(d, l, g.Lot, g.Serial, g.Serial != null ? 1 : g.Qty);
        }
        return d;
    }
}
