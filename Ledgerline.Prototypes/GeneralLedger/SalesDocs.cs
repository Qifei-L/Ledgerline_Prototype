using System.Text.Json;
using System.Text.Json.Serialization;

namespace Ledgerline.Prototypes.GeneralLedger;

// 销售和应收：未过账销售单据 (BC: Sales Header / Sales Line), mirroring PurchaseDocs.cs. A draft changes freely while 未结 (Open);
// posting goes through the book's posting code: 销售发货 (Posted Sales Shipment: the item ledger entries, cost as expected cost),
// 销售发票 (revenue, VAT, the customer ledger entry; invoicing a shipment turns its expected cost into actual cost and COGS) and
// 销售贷项 (the goods come back applied to the entry they left on, at its cost). Drafts are kept with the company's master data
// (BcMaster.SalesDrafts, so the book file keeps them without a format change) and deleted once fully posted, as BC does.
// 销售报价 (Sales Quote: 生成订单) and 销售退货订单 (Sales Return Order: 收货 → 已过账退货收货, 开票 → 已过账销售贷项通知单) and
// 撤销发货 / 撤销退货收货 are in SalesReturns.cs; Copy Document / Get Posted Lines: SalesDocFunctions.cs; posting: SalesPosting.cs.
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
    /// Unposted sales documents (SalesDocs.cs).
    public List<SalesDraft> SalesDrafts { get; set; } = new();
    /// Books saved before number series: the last number used per prefix (SO, SDI, SDC), read once on load (NoSeriesStarter).
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public Dictionary<string, int>? SalesSeq { get; set; }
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

    record SalesState(List<SalesDraft> Drafts);

    /// Run a sales draft change or posting as one unit: if it throws (or is only a preview), the ledgers and drafts are as before.
    public T SalesUnit<T>(Func<T> f)
    {
        var mark = MarkNow();
        _depth++;
        try
        {
            var json = JsonSerializer.Serialize(new SalesState(M.SalesDrafts));
            OnUndo(() =>
            {
                var s = JsonSerializer.Deserialize<SalesState>(json)!;
                M.SalesDrafts.Clear(); M.SalesDrafts.AddRange(s.Drafts);
            });
            return f();
        }
        catch (ArgumentException) { Rollback(mark, true); throw; }
        finally { _depth--; if (_depth == 0) _undo.Clear(); }
    }

    // ---------- header ----------

    /// A new document numbered from the setup's series for its type (BC InitSeries); `typed` = a number entered by hand (手工编号).
    public SalesDraft NewSalesDraft(SalesDocType type, string? typed = null)
    {
        var date = WorkDate;
        var no = M.NewNo(type.SeriesKey(), date, typed, n => SalesDrafts.Any(d => d.No.Equals(n, StringComparison.OrdinalIgnoreCase)), l => Touch(l));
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
}
