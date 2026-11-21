using System.Text.Json;
using System.Text.Json.Serialization;

namespace Ledgerline.Prototypes.GeneralLedger;

// 采购和应付: unposted purchase documents as saved drafts, BC style. A draft can be changed
// freely while its status is 未结 (Open); posting goes through the book's existing posting code (采购收货, 采购发票, 采购贷项,
// 退货发货), so every ledger, expected cost, FIFO and item charges work as for every posted document.
// Drafts are not ledgers: they change in place and are deleted once fully posted (as BC deletes a fully received and invoiced order).
// Prepayments: PurchasePrepayments.cs; Make Order / Copy Document / Get Posted Lines: PurchaseDocFunctions.cs; posting: PurchasePosting.cs.

/// BC: Purchase Header."Document Type".
public enum PurchDocType { Quote, BlanketOrder, Order, Invoice, CreditMemo, ReturnOrder }

/// BC: Purchase Header.Status (待审批: an approval request is out, Approvals.cs).
public enum PurchStatus { Open, Released, PendingApproval }

/// BC: Purchase Line.Type (the ones the prototype posts).
public enum PurchLineType { Item, GlAccount, ChargeItem, Comment }

public static class PurchText
{
    public static string Text(this PurchDocType t) => t switch
    {
        PurchDocType.Quote => "采购报价", PurchDocType.BlanketOrder => "一揽子采购订单", PurchDocType.Order => "采购订单",
        PurchDocType.Invoice => "采购发票", PurchDocType.CreditMemo => "采购贷项通知单", _ => "采购退货订单"
    };

    /// Number series per document type (BC: Purchases & Payables Setup → No. Series).
    public static string Prefix(this PurchDocType t) => t switch
    {
        PurchDocType.Quote => "PQ", PurchDocType.BlanketOrder => "PBO", PurchDocType.Order => "PO",
        PurchDocType.Invoice => "PDI", PurchDocType.CreditMemo => "PDC", _ => "PRO"
    };

    public static string Key(this PurchDocType t) => t switch
    {
        PurchDocType.Quote => "quote", PurchDocType.BlanketOrder => "blanketOrder", PurchDocType.Order => "order",
        PurchDocType.Invoice => "invoice", PurchDocType.CreditMemo => "creditMemo", _ => "returnOrder"
    };

    /// The desktop page that shows a draft of this type.
    public static string Page(this PurchDocType t) => t switch
    {
        PurchDocType.Quote => "ap.quote", PurchDocType.BlanketOrder => "ap.blanket-order", PurchDocType.Order => "ap.order",
        PurchDocType.Invoice => "ap.invoice", PurchDocType.CreditMemo => "ap.credit-memo", _ => "ap.return-order"
    };

    public static PurchDocType ParseType(string? s) => s switch
    {
        "quote" or "报价" or "采购报价" => PurchDocType.Quote,
        "blanketOrder" or "blanket-order" or "一揽子订单" or "一揽子采购订单" => PurchDocType.BlanketOrder,
        "order" or "订单" or "采购订单" => PurchDocType.Order,
        "invoice" or "发票" or "采购发票" => PurchDocType.Invoice,
        "creditMemo" or "credit-memo" or "贷项通知单" or "采购贷项通知单" => PurchDocType.CreditMemo,
        "returnOrder" or "return-order" or "退货订单" or "采购退货订单" => PurchDocType.ReturnOrder,
        _ => throw new UiFieldException("type", $"单据类型看不懂：{s}（quote / blanketOrder / order / invoice / creditMemo / returnOrder）")
    };

    public static string Text(this PurchStatus s) => s switch { PurchStatus.Open => "未结", PurchStatus.Released => "已发布", _ => "待审批" };
    public static string Key(this PurchStatus s) => s switch { PurchStatus.Open => "open", PurchStatus.Released => "released", _ => "pendingApproval" };

    public static string Text(this PurchLineType t) => t switch { PurchLineType.Item => "商品", PurchLineType.GlAccount => "总账科目", PurchLineType.Comment => "", _ => "附加费（商品）" };
    public static string Key(this PurchLineType t) => t switch { PurchLineType.Item => "item", PurchLineType.GlAccount => "glAccount", PurchLineType.Comment => "comment", _ => "chargeItem" };

    public static PurchLineType ParseLineType(string? s) => s switch
    {
        null or "" or "item" or "商品" => PurchLineType.Item,
        "glAccount" or "gl" or "总账科目" or "科目" => PurchLineType.GlAccount,
        "chargeItem" or "charge" or "附加费（商品）" or "附加费" => PurchLineType.ChargeItem,
        // BC's blank type: a text-only line (e.g. the 「收货 RCPT-001：」 line Get Receipt Lines puts above the lines it takes).
        "comment" or "备注" => PurchLineType.Comment,
        _ => throw new UiFieldException("type", $"行类型看不懂：{s}（item / glAccount / chargeItem）")
    };
}

/// An unposted purchase document (BC: Purchase Header + its Purchase Lines).
public class PurchDraft
{
    public string No { get; set; } = "";
    public PurchDocType Type { get; set; }
    public int VendorId { get; set; }
    public DateTime OrderDate { get; set; }
    public DateTime DocumentDate { get; set; }
    public DateTime PostingDate { get; set; }
    public DateTime? DueDate { get; set; }
    public DateTime? ExpectedReceiptDate { get; set; }
    public int LocationId { get; set; }
    public string Currency { get; set; } = "";
    public string PaymentTerms { get; set; } = "";
    public string VendorInvoiceNo { get; set; } = "";
    public string VendorCrMemoNo { get; set; } = "";
    public string VendorOrderNo { get; set; } = "";
    public string VendorShipmentNo { get; set; } = "";
    public string VendorAuthorizationNo { get; set; } = "";
    public PurchStatus Status { get; set; }
    public string AssignedUser { get; set; } = "";
    /// 报价编号 (Quote No.): the quote this order was made from.
    public string QuoteNo { get; set; } = "";
    /// 核销到单据编号 (Applies-to Doc. No.): the posted invoice a credit memo / return order is applied to.
    public string AppliesToDocNo { get; set; } = "";
    public string? Dept { get; set; }
    public string? Project { get; set; }
    /// 来源单据编号: what 复制单据 / 获取要冲销的已过账单据行 take lines from (BC asks on a request page; the desktop has a field).
    public string SourceDocNo { get; set; } = "";
    public List<PurchDraftLine> Lines { get; set; } = new();
    /// 付款供应商 (Pay-to Vendor No.): who is paid and posted to (vendor ledger entry, payables, posting groups, VAT, currency,
    /// payment terms); 0 = the buy-from vendor. Defaults from the buy-from vendor card's 付款供应商编号.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int PayToId { get; set; }
    /// 您的参考 (Your Reference) and 过账说明 (Posting Description: the vendor ledger entry's description; BC defaults it to
    /// "<document type> <no.>"). Blank: the entry reads "<posted kind> <posted no.>".
    public string? YourReference { get; set; }
    public string? PostingDescription { get; set; }
    /// 预付款 (Prepayment, orders): 预付款 % (from the pay-to vendor), 压缩预付款 (one prepayment invoice line per account and VAT
    /// group; yes by default, as BC), 预付款付款条件代码 and 预付款到期日 (the prepayment invoice's due date).
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal PrepaymentPct { get; set; }
    public bool CompressPrepayment { get; set; } = true;
    public string? PrepmtPaymentTerms { get; set; }
    public DateTime? PrepaymentDueDate { get; set; }
    [JsonIgnore]
    public int PayTo => PayToId != 0 ? PayToId : VendorId;
    /// 发票折扣计算 / 发票折扣值 (Invoice Discount Calculation / Value, PurchPricing.cs): % (计算发票折扣) or an amount entered;
    /// 无 = none. The lines carry the amounts.
    public InvDiscCalc InvDiscCalc { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal InvDiscValue { get; set; }
}

/// BC: Purchase Line.
public partial class PurchDraftLine
{
    public int LineNo { get; set; }
    public PurchLineType Type { get; set; }
    /// Item no., G/L account code or item charge no.
    public string No { get; set; } = "";
    public string Description { get; set; } = "";
    public decimal Quantity { get; set; }
    /// 单位代码 / 每单位数量 (Unit of Measure Code, Qty. per Unit of Measure) of an item line ("" = the item's base unit, 1):
    /// 数量, the quantities to handle / handled and 直接单位成本 are in this unit (BC); posting converts to base units (ItemUoms.cs).
    public string Uom { get; set; } = "";
    public decimal QtyPerUom { get; set; } = 1;
    public decimal DirectUnitCost { get; set; }
    public decimal LineDiscountPct { get; set; }
    public decimal QtyToReceive { get; set; }
    public decimal QtyReceived { get; set; }
    public decimal QtyToInvoice { get; set; }
    public decimal QtyInvoiced { get; set; }
    public decimal ReturnQtyToShip { get; set; }
    public decimal ReturnQtyShipped { get; set; }
    public DateTime? ExpectedReceiptDate { get; set; }
    public string VatProd { get; set; } = "";
    public string? Dept { get; set; }
    public string? Project { get; set; }
    /// 应用到商品分录 (Appl.-to Item Entry): credit memo / return order item lines take the cost of this inbound entry.
    public int ApplToItemEntry { get; set; }
    /// Charge (Item) lines: 分配到 (blank = this document's item lines; else posted receipt / invoice nos. or #entry nos.) and the method.
    public string AssignTo { get; set; } = "";
    public string AssignMethod { get; set; } = "";
    /// 一揽子订单编号 / 行号 (Blanket Order No. / Line No.) on an order line made from a blanket order.
    public string BlanketOrderNo { get; set; } = "";
    public int BlanketOrderLineNo { get; set; }
    /// Item ledger entries this line's receipts (order) or return shipments (return order) posted: what invoicing takes from.
    public List<int> Iles { get; set; } = new();
    /// 库位代码 (Bin Code, Warehouse.cs): an item line's bin at a bin-mandatory location (receipt into / return from); blank = default bin.
    public string? BinCode { get; set; }
    /// 预付款 % (Prepayment %) of the line (defaults from the header), 已开票预付款金额 (Prepmt. Amt. Inv., excl. VAT, document
    /// currency) and 已扣除预付款金额 (Prepmt Amt Deducted): what the prepayment invoices billed and what invoices took back off.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal PrepaymentPct { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal PrepmtAmtInv { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal PrepmtAmtDeducted { get; set; }
    /// 已开票预付款金额（本位币）(Prepmt. Amount Inv. (LCY)): the LCY the prepayment invoices posted for what is still invoiced and not
    /// deducted (or credited). The final invoice takes the prepayment back at this amount, not at its own rate, so 采购预付款科目 ends
    /// at 0 in LCY (BC); the rate difference stays on the vendor entry and is realized when it is paid. Blank on lines whose prepayment
    /// was invoiced before it was kept (they deduct at the invoice's rate, as before).
    public decimal? PrepmtAmtInvLcy { get; set; }
    /// 变体代码, 商品参考编号, 供应商商品编号 (PurchPricing.cs) of an item line; blank = none.
    public string? VariantCode { get; set; }
    public string? ItemRefNo { get; set; }
    public string? VendorItemNo { get; set; }
    /// 发票折扣金额 (Inv. Discount Amount) of the line and what invoices took of it so far; 允许发票折扣 (Allow Invoice Disc., yes by default);
    /// 系统创建 (System-Created Entry): the service charge line 计算发票折扣 adds.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal InvDiscAmount { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal InvDiscInvoiced { get; set; }
    public bool AllowInvDisc { get; set; } = true;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool SystemCreated { get; set; }
}

/// What a draft-changing action did: message and the page to open.
public record PurchResult(string Message, object? Open = null);

public partial class GlBook
{
    public List<PurchDraft> PurchDrafts { get; } = new();
    /// Last number used per series (PQ, PBO, PO, PDI, PDC, PRO).
    public Dictionary<string, int> PurchSeq { get; } = new();

    public PurchDraft Draft(string? no) => PurchDrafts.FirstOrDefault(d => d.No.Equals(no ?? "", StringComparison.OrdinalIgnoreCase))
        ?? throw new UiFieldException("no", $"找不到采购单据：{no}");

    // ---------- one unit of work: all or nothing, drafts included ----------

    record DraftState(List<PurchDraft> Drafts, Dictionary<string, int> Seq, ApprovalData Approvals);

    /// Remember the drafts (and their approval entries) as they are; a rollback (failed write, preview) puts them back.
    void DraftsUndo()
    {
        if (_depth == 0) return;
        var json = JsonSerializer.Serialize(new DraftState(PurchDrafts, PurchSeq, Appr));
        OnUndo(() =>
        {
            var s = JsonSerializer.Deserialize<DraftState>(json)!;
            PurchDrafts.Clear(); PurchDrafts.AddRange(s.Drafts);
            PurchSeq.Clear(); foreach (var (k, v) in s.Seq) PurchSeq[k] = v;
            M.Approvals = s.Approvals;
        });
    }

    /// Run a draft change or a posting as one unit: if it throws, the ledgers, number series and drafts are as before.
    public T PurchUnit<T>(Func<T> f)
    {
        var mark = MarkNow();
        _depth++;
        try { DraftsUndo(); return f(); }
        catch (ArgumentException) { Rollback(mark, true); throw; }
        finally { _depth--; if (_depth == 0) _undo.Clear(); }
    }

    // ---------- header ----------

    public PurchDraft NewDraft(PurchDocType type)
    {
        var prefix = type.Prefix();
        string no;
        do { PurchSeq[prefix] = PurchSeq.GetValueOrDefault(prefix) + 1; no = $"{prefix}-{PurchSeq[prefix]:000}"; }
        while (PurchDrafts.Any(d => d.No == no));
        var date = WorkDate;
        var d = new PurchDraft
        {
            No = no, Type = type, OrderDate = date, DocumentDate = date, PostingDate = date,
            LocationId = M.Locations.FirstOrDefault()?.Id ?? 0,
            // BC: 过账说明 defaults to "<Document Type> <No.>" (what the vendor ledger entry's description will say).
            PostingDescription = $"{type.Text()} {no}"
        };
        PurchDrafts.Add(d);
        return d;
    }

    public Contact VendorOf(PurchDraft d) => M.ContactById(d.VendorId) ?? throw new UiFieldException("buyFromVendorNo", $"{d.No} 还没有填购货供应商");

    // Blocked vendors (BC): 冻结 = 全部 (All) refuses documents and payments; 冻结 = 付款 (Payment) only refuses payments
    // (payment journal lines, 建议供应商付款), so purchase documents of such a vendor are entered and posted as usual.

    /// 购货供应商编号: the vendor card fills the location, and its 付款供应商编号 (Pay-to Vendor No.) the pay-to vendor (itself when
    /// blank), which fills currency, payment terms (and due date) and prepayment %, as BC does.
    public void SetVendor(PurchDraft d, string no)
    {
        var c = FindVendor(no, "buyFromVendorNo");
        if (c.Id == d.VendorId) return;
        if (d.Lines.Count > 0) throw new UiFieldException("buyFromVendorNo", "单据已经有行，不能再改供应商（BC 会重建行；原型请先删掉行）");
        if (c.Vend.Blocked == PartyBlocked.All) throw new UiFieldException("buyFromVendorNo", $"供应商 {c.Name} 已冻结（{c.Vend.Blocked.Text()}）");
        d.VendorId = c.Id;
        if (c.Vend.LocationCode != "" && M.Locations.FirstOrDefault(l => l.Name == c.Vend.LocationCode) is { } loc) d.LocationId = loc.Id;
        var payTo = c.Vend.BillPayToNo != "" ? M.Contacts.FirstOrDefault(x => x.IsVendor && x.Vend.No == c.Vend.BillPayToNo) : null;
        if (payTo != null && payTo.Vend.Blocked == PartyBlocked.All)
            throw new UiFieldException("buyFromVendorNo", $"供应商 {c.Name} 的付款供应商 {payTo.Name} 已冻结（{payTo.Vend.Blocked.Text()}）");
        ApplyPayTo(d, payTo ?? c);
    }

    Contact FindVendor(string no, string field) =>
        M.Contacts.FirstOrDefault(x => x.IsVendor && (x.Vend.No == no || x.Name == no))
            ?? M.Contacts.FirstOrDefault(x => x.IsVendor && x.Name.Contains(no))
            ?? throw new UiFieldException(field, $"找不到供应商：{no}");

    /// The pay-to vendor's defaults (BC: validating Pay-to Vendor No. fills Currency Code, Payment Terms Code, Prepayment %,
    /// Prepmt. Payment Terms Code and, through the vendor, the posting groups the document posts with).
    void ApplyPayTo(PurchDraft d, Contact p)
    {
        d.PayToId = p.Id == d.VendorId ? 0 : p.Id;
        d.Currency = p.Currency;
        d.PaymentTerms = p.PaymentTerms;
        if (d.Type == PurchDocType.Order)
        {
            d.PrepmtPaymentTerms = null;
            SetPrepaymentPct(d, p.Vend.PrepaymentPct);
        }
        CalcDueDate(d);
    }

    /// 付款供应商编号 on a draft (blank = the buy-from vendor). Not once something of the document posted: the entries are the
    /// pay-to vendor's. A different currency with lines on the document is refused (BC recalculates the lines; here delete them first).
    public void SetPayTo(PurchDraft d, string no)
    {
        VendorOf(d);
        var p = no == "" ? VendorOf(d) : FindVendor(no, "payToVendorNo");
        if (p.Id == d.PayTo) return;
        if (d.Lines.Any(l => l.QtyReceived != 0 || l.QtyInvoiced != 0 || l.ReturnQtyShipped != 0 || l.PrepmtAmtInv != 0))
            throw new UiFieldException("payToVendorNo", "单据已经过账过（收货 / 开票 / 预付款），不能再改付款供应商");
        if (p.Vend.Blocked == PartyBlocked.All) throw new UiFieldException("payToVendorNo", $"供应商 {p.Name} 已冻结（{p.Vend.Blocked.Text()}）");
        if (d.Lines.Count > 0 && p.Currency != d.Currency)
            throw new UiFieldException("payToVendorNo", $"付款供应商 {p.Name} 的币种（{(p.Currency == "" ? "本位币" : p.Currency)}）和单据不同，单据已经有行：先删掉行（BC 会按新币种重算行）");
        ApplyPayTo(d, p);
    }

    public Contact PayToOf(PurchDraft d) => M.ContactById(d.PayTo) ?? VendorOf(d);

    /// 到期日 = 单据日期 + the payment terms' due date formula (BC recalculates it when either changes); on an order also
    /// 预付款到期日 (Prepayment Due Date) from the prepayment payment terms (blank = the document's).
    public void CalcDueDate(PurchDraft d)
    {
        d.DueDate = Terms(d.PaymentTerms) is { } t ? DateFormula.Calc(t.DueDateCalc, d.DocumentDate) : d.DocumentDate;
        if (d.Type == PurchDocType.Order)
            d.PrepaymentDueDate = Terms(d.PrepmtPaymentTerms ?? d.PaymentTerms) is { } pt ? DateFormula.Calc(pt.DueDateCalc, d.DocumentDate) : d.DocumentDate;
    }

    // ---------- lines ----------

    /// A new line at the end, or before an existing line (BC's line numbers: steps of 10000, halves in between).
    public PurchDraftLine NewDraftLine(PurchDraft d, int? before = null)
    {
        var l = new PurchDraftLine { ExpectedReceiptDate = d.ExpectedReceiptDate };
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

    public PurchDraftLine DraftLine(PurchDraft d, int lineNo) => d.Lines.FirstOrDefault(l => l.LineNo == lineNo)
        ?? throw new UiFieldException("lineNo", $"{d.No} 没有第 {lineNo} 行");

    /// 编号 on a line: fills description, VAT product posting group and (items) the direct unit cost from the item's unit cost.
    public void SetLineNo(PurchDraft d, PurchDraftLine l, string no)
    {
        if (l.QtyReceived != 0 || l.QtyInvoiced != 0 || l.ReturnQtyShipped != 0 || l.PrepmtAmtInv != 0) throw new UiFieldException("no", "这一行已经过账过，不能改编号");
        switch (l.Type)
        {
            case PurchLineType.Item:
                var item = GlOps.FindItem(M, no);
                if (item.Blocked || item.PurchaseBlocked) throw new UiFieldException("no", $"商品 {item.Name} 已冻结{(item.Blocked ? "" : "采购")}");
                l.No = item.No; l.Description = item.Name; l.VatProd = item.VatProd;
                // BC: the line takes the item's 采购计量单位, and the cost per that unit.
                var u = item.PurchUomOf();
                l.Uom = u.Code; l.QtyPerUom = u.QtyPer;
                l.DirectUnitCost = DocCost(d, ItemCostPer(item, u.QtyPer));
                l.BinCode = item.Type == ItemType.Inventory ? DefaultBin(item.Id, LineLoc(d, l)) : null;
                l.PrepaymentPct = d.PrepaymentPct;
                break;
            case PurchLineType.GlAccount:
                var acc = M.Accounts.FirstOrDefault(a => a.Code == no) ?? throw new UiFieldException("no", $"找不到总账科目：{no}");
                if (InfoOf(acc.Id).Type != AccType.Posting) throw new UiFieldException("no", $"{acc.Code} 不是过账科目");
                l.No = acc.Code; l.Description = acc.Name; l.Uom = ""; l.QtyPerUom = 1;
                l.PrepaymentPct = 0;
                break;
            default:
                var ch = M.Charge(no);
                l.No = ch.No; l.Description = ch.Description; l.VatProd = ch.VatProd; l.Uom = ""; l.QtyPerUom = 1;
                l.PrepaymentPct = d.PrepaymentPct;
                break;
        }
    }

    /// An LCY unit cost in the document's currency at the posting date's rate (BC: Unit Cost (LCY) × Currency Factor), to 5 decimals
    /// (unit-amount rounding); an LCY document keeps it.
    decimal DocCost(PurchDraft d, decimal lcy)
    {
        if (d.Currency == "" || lcy == 0) return lcy;
        try { return Math.Round(lcy / RateAt(d.Currency, d.PostingDate), 5, MidpointRounding.AwayFromZero); }
        catch (ArgumentException) { return 0; }
    }

    /// The item's current average cost per base unit (stock value ÷ quantity), times 每单位数量: a line's default 直接单位成本 (LCY).
    decimal ItemCostPer(Item item, decimal qtyPer)
    {
        var q = ItemQty(item.Id);
        return q > 0 ? Money.Round(ItemValue(item.Id) / q * qtyPer) : 0;
    }

    /// 单位代码 on an item line: one of the item's units (商品计量单位); 每单位数量 follows and 直接单位成本 is recalculated for the unit
    /// (BC). Not once the line has posted anything: its received / invoiced quantities are counted in its unit.
    public void SetLineUom(PurchDraft d, PurchDraftLine l, string code)
    {
        if (l.Type != PurchLineType.Item || l.No == "") throw new UiFieldException("unitOfMeasureCode", "只有商品行有单位代码（先填编号）");
        if (l.QtyReceived != 0 || l.QtyInvoiced != 0 || l.ReturnQtyShipped != 0) throw new UiFieldException("unitOfMeasureCode", "这一行已经过账过，不能改单位代码");
        if (d.Type == PurchDocType.BlanketOrder && QtyOnOrders(d, l) != 0) throw new UiFieldException("unitOfMeasureCode", "这一行已经生成了订单，不能改单位代码");
        if (l.BlanketOrderNo != "") throw new UiFieldException("unitOfMeasureCode", $"这一行来自一揽子订单 {l.BlanketOrderNo}，单位代码跟着一揽子订单行");
        var item = GlOps.FindItem(M, l.No);
        var u = item.UomOf(code, "unitOfMeasureCode");
        if (u.Code == l.Uom && u.QtyPer == l.QtyPerUom) return;
        l.Uom = u.Code; l.QtyPerUom = u.QtyPer;
        l.DirectUnitCost = DocCost(d, ItemCostPer(item, u.QtyPer));
    }

    /// 数量 changed: the quantities to handle default to what is still outstanding (BC: InitOutstanding / InitQtyToReceive / InitQtyToInvoice).
    public void SetQuantity(PurchDraft d, PurchDraftLine l, decimal qty)
    {
        if (qty < 0) throw new UiFieldException("quantity", "数量不能是负数（退货请用贷项通知单或退货订单）");
        var done = Math.Max(l.QtyReceived, Math.Max(l.QtyInvoiced, l.ReturnQtyShipped));
        if (qty < done) throw new UiFieldException("quantity", $"数量不能小于已经过账的数量 {done:0.#####}");
        if (d.Type == PurchDocType.BlanketOrder && qty < l.QtyReceived + QtyOnOrders(d, l))
            throw new UiFieldException("quantity", $"数量不能小于已下单数量 {l.QtyReceived + QtyOnOrders(d, l):0.#####}");
        l.Quantity = qty;
        InitQtys(d, l);
    }

    void InitQtys(PurchDraft d, PurchDraftLine l)
    {
        switch (d.Type)
        {
            case PurchDocType.BlanketOrder: l.QtyToReceive = Math.Max(0, l.Quantity - l.QtyReceived - QtyOnOrders(d, l)); break;
            case PurchDocType.Order: l.QtyToReceive = l.Quantity - l.QtyReceived; l.QtyToInvoice = l.Quantity - l.QtyInvoiced; break;
            case PurchDocType.ReturnOrder: l.ReturnQtyToShip = l.Quantity - l.ReturnQtyShipped; l.QtyToInvoice = l.Quantity - l.QtyInvoiced; break;
            default: l.QtyToInvoice = l.Quantity; break;
        }
    }

    /// A blanket order line's quantity on orders made from it and not received yet.
    public decimal QtyOnOrders(PurchDraft blanket, PurchDraftLine bl) => PurchDrafts.Where(o => o.Type == PurchDocType.Order)
        .SelectMany(o => o.Lines).Where(x => x.BlanketOrderNo == blanket.No && x.BlanketOrderLineNo == bl.LineNo).Sum(x => x.Quantity - x.QtyReceived);

    public void SetQtyToReceive(PurchDraft d, PurchDraftLine l, decimal q)
    {
        var max = d.Type == PurchDocType.BlanketOrder ? l.Quantity - l.QtyReceived - QtyOnOrders(d, l) : l.Quantity - l.QtyReceived;
        if (q < 0 || q > max) throw new UiFieldException("qtyToReceive", $"待收货数量要在 0 ~ {max:0.#####}（数量减去已收货{(d.Type == PurchDocType.BlanketOrder ? "和已下单" : "")}）");
        l.QtyToReceive = q;
    }

    public void SetQtyToInvoice(PurchDraft d, PurchDraftLine l, decimal q)
    {
        var max = l.Quantity - l.QtyInvoiced;
        if (q < 0 || q > max) throw new UiFieldException("qtyToInvoice", $"待开票数量要在 0 ~ {max:0.#####}（数量减去已开票）");
        l.QtyToInvoice = q;
    }

    public void SetReturnQtyToShip(PurchDraftLine l, decimal q)
    {
        var max = l.Quantity - l.ReturnQtyShipped;
        if (q < 0 || q > max) throw new UiFieldException("returnQtyToShip", $"待退货发货数量要在 0 ~ {max:0.#####}");
        l.ReturnQtyToShip = q;
    }

    /// 行金额 = 数量 × 直接单位成本 × (1 − 行折扣 %), in the document's currency.
    public decimal LineAmount(PurchDraft d, PurchDraftLine l, decimal? qty = null) =>
        Money.Round((qty ?? l.Quantity) * NetCost(l), DecimalsOf(d.Currency));

    static decimal NetCost(PurchDraftLine l) => l.LineDiscountPct == 0 ? l.DirectUnitCost : l.DirectUnitCost * (100 - l.LineDiscountPct) / 100;

    /// Remaining quantity of an inbound item ledger entry for returns: its quantity less what returns / credit memos already took from it.
    /// A return undone (撤销退货发货, PurchTracking.cs) gives its quantity back.
    public decimal ReturnableQty(int ileNo) =>
        Iles[ileNo - 1].Qty + Iles.Where(x => x.ApplyFromIle == ileNo && x.Qty < 0).Sum(x => x.Qty + Iles.Where(y => y.ApplyFromIle == x.No && y.Qty > 0).Sum(y => y.Qty));

    // ---------- status ----------

    public PurchResult Release(PurchDraft d)
    {
        if (d.Status == PurchStatus.PendingApproval) throw new ArgumentException($"{d.No} 正在等待审批，不能手工发布");
        if (d.Status == PurchStatus.Released) return new($"{d.No} 已经是已发布");
        if (WorkflowEnabled(d.Type))
            throw new ArgumentException($"{d.Type.Text()}启用了审批工作流：{d.No} 要审批通过后才发布，请「发送审批请求」（BC：This document can only be released when the approval process is complete.）");
        VendorOf(d);
        if (!d.Lines.Any(l => l.Quantity != 0)) throw new ArgumentException($"{d.Type.Text()} {d.No} 没有可发布的内容：至少要有一行数量不为 0");
        foreach (var l in d.Lines.Where(l => l.Quantity != 0 && l.No == ""))
            throw new ArgumentException($"第 {l.LineNo} 行有数量但没有编号");
        AutoInvDisc(d);
        d.Status = PurchStatus.Released;
        return new($"{d.No} 已发布");
    }

    public PurchResult Reopen(PurchDraft d)
    {
        if (d.Status == PurchStatus.PendingApproval) throw new ArgumentException($"{d.No} 正在等待审批，不能重新打开：请先取消审批请求");
        d.Status = PurchStatus.Open;
        return new($"{d.No} 已重新打开");
    }

    public void DeleteDraft(PurchDraft d)
    {
        if (d.Lines.Any(l => l.QtyReceived != l.QtyInvoiced || l.ReturnQtyShipped != l.QtyInvoiced && d.Type == PurchDocType.ReturnOrder))
            throw new ArgumentException($"{d.No} 有已收货（或已退货发货）但还没开票的行，不能删除：先开票");
        if (d.Lines.Any(l => l.PrepmtAmtInv != l.PrepmtAmtDeducted))
            throw new ArgumentException($"{d.No} 有已开票、还没扣除的预付款，不能删除：先「过账预付款贷项通知单」（BC：... because the prepayment invoice has been posted）");
        PurchDrafts.Remove(d);
        DeleteApprovalEntries(d);
    }
}

public partial class PurchDraftLine
{
    /// 增值税基数 of a full-VAT line (the line amount is all VAT; the base is only reported on the VAT entry, e.g. customs' value + duty).
    public decimal? VatBaseAmount { get; set; }
}
