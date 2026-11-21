using System.Text.Json;
using System.Text.Json.Serialization;

namespace Ledgerline.Prototypes.GeneralLedger;

// 采购和应付 phase 2 (docs/ui-skeleton.md §6): unposted purchase documents as saved drafts, BC style. A draft can be changed
// freely while its status is 未结 (Open); posting goes through the book's existing posting code (采购收货, 采购发票, 采购贷项, and
// the new 退货发货), so every ledger, expected cost, FIFO and item charges work as they do for documents posted through the API.
// Drafts are not ledgers: they change in place and are deleted once fully posted (as BC deletes a fully received and invoiced order).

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

    // ---------- 预付款 (Prepayments, orders) ----------

    /// 预付款 % on the header: the lines take it (BC asks; here always), except lines whose prepayment is invoiced already.
    public void SetPrepaymentPct(PurchDraft d, decimal pct)
    {
        if (pct is < 0 or > 100) throw new UiFieldException("prepaymentPercent", "预付款 % 要在 0 ~ 100");
        if (d.Type != PurchDocType.Order && pct != 0) throw new UiFieldException("prepaymentPercent", "只有采购订单有预付款");
        d.PrepaymentPct = pct;
        foreach (var l in d.Lines.Where(l => l.PrepmtAmtInv == 0 && PrepaysLine(l))) l.PrepaymentPct = pct;
    }

    /// Lines that can have a prepayment: item and item charge lines (the prototype's G/L accounts have no 一般产品过账组 to find a
    /// prepayments account by).
    static bool PrepaysLine(PurchDraftLine l) => l.Type != PurchLineType.GlAccount;

    public void SetLinePrepaymentPct(PurchDraft d, PurchDraftLine l, decimal pct)
    {
        if (pct is < 0 or > 100) throw new UiFieldException("prepaymentPercent", "预付款 % 要在 0 ~ 100");
        if (d.Type != PurchDocType.Order && pct != 0) throw new UiFieldException("prepaymentPercent", "只有采购订单有预付款");
        if (!PrepaysLine(l) && pct != 0) throw new UiFieldException("prepaymentPercent", "本原型的总账科目行没有预付款（原型的科目没有一般产品过账组，找不到采购预付款科目）");
        l.PrepaymentPct = pct;
    }

    /// 预付款行金额 (Prepmt. Line Amount, excl. VAT): the line amount × 预付款 %, in the document's currency.
    public decimal PrepmtLineAmount(PurchDraft d, PurchDraftLine l) =>
        l.PrepaymentPct == 0 ? 0 : Money.Round(LineAmount(d, l) * l.PrepaymentPct / 100, DecimalsOf(d.Currency));

    /// BC: a line whose prepayment is invoiced cannot go below it (quantity, cost, discount or prepayment % lowered).
    public void CheckPrepmt(PurchDraft d)
    {
        foreach (var l in d.Lines.Where(l => l.PrepmtAmtInv != 0))
            if (PrepmtLineAmount(d, l) < l.PrepmtAmtInv)
                throw new ArgumentException($"第 {l.LineNo} 行：预付款行金额（不含增值税）{PrepmtLineAmount(d, l):N2} 不能小于已开票预付款金额 {l.PrepmtAmtInv:N2}（BC：Prepmt. Line Amount Excl. VAT cannot be less than Prepmt. Amt. Inv.）");
    }

    /// 待预付 (Pending Prepayment): a released order whose prepayment is not invoiced in full or whose prepayment invoices are not
    /// paid yet (BC sets the status on release and a job queue releases the order when they are paid; here it is worked out).
    public bool PendingPrepayment(PurchDraft d)
    {
        if (d.Type != PurchDocType.Order || d.Status != PurchStatus.Released) return false;
        if (d.Lines.Any(l => PrepmtLineAmount(d, l) > l.PrepmtAmtInv)) return true;
        var docs = Docs.Where(x => x.Posted && x.PrepaymentOrderNo == d.No).Select(x => x.Id).ToHashSet();
        return docs.Count > 0 && CvOf(CvSide.Vendor).Any(e => docs.Contains(e.DocId) && e.Open && e.DocType == CvDocType.Invoice);
    }

    /// 采购预付款科目 and VAT setup of a line: general posting setup (pay-to vendor's business group × the line's product group).
    (int Acc, int Tax) PrepmtAccount(PurchDraftLine l, Contact payTo)
    {
        var prod = l.Type switch
        {
            PurchLineType.Item => GlOps.FindItem(M, l.No).GenProd,
            PurchLineType.ChargeItem => M.Charge(l.No).GenProd,
            _ => throw new ArgumentException($"第 {l.LineNo} 行：本原型的总账科目行没有预付款")
        };
        return (M.PurchPrepayments(payTo.GenBus, prod).Id, M.VatRow(payTo.VatBus, l.VatProd).Id);
    }

    /// 过账预付款发票 / 过账预付款贷项通知单 (Post Prepayment Invoice / Credit Memo), BC codeunit 444: a purchase invoice (credit
    /// memo) to the pay-to vendor with one 采购预付款科目 line per account and VAT group (compressed) or per order line; VAT as any
    /// line's. The invoice bills 预付款行金额 − 已开票; the credit memo credits 已开票 − 已扣除. The order is released.
    public PurchResult PostPrepayment(PurchDraft d, bool creditMemo)
    {
        if (d.Type != PurchDocType.Order) throw new ArgumentException("只有采购订单能过账预付款");
        if (d.Status == PurchStatus.PendingApproval) throw new ArgumentException($"{d.No} 正在等待审批，不能过账");
        if (d.Status == PurchStatus.Open && WorkflowEnabled(d.Type))
            throw new ArgumentException($"采购订单 {d.No} 要先审批通过并发布才能过账预付款：请「发送审批请求」");
        var buy = VendorOf(d);
        var pay = PayToOf(d);
        foreach (var c in new[] { buy, pay }.Distinct())
            if (c.Vend.Blocked == PartyBlocked.All) throw new ArgumentException($"供应商 {c.Name} 已冻结（{c.Vend.Blocked.Text()}）");
        if (!InRange(d.PostingDate))
            throw new UiFieldException("postingDate", $"过账日期 {d.PostingDate:yyyy-MM-dd} 不在允许过账期间 {AllowFrom:yyyy-MM-dd} ~ {AllowTo:yyyy-MM-dd}");
        var field = creditMemo ? "vendorCrMemoNo" : "vendorInvoiceNo";
        var ext = creditMemo ? d.VendorCrMemoNo : d.VendorInvoiceNo;
        if (ext == "") throw new UiFieldException(field, creditMemo ? "请填写供应商贷项通知单编号（预付款贷项通知单也要）" : "请填写供应商发票编号（预付款发票也要；BC：外部单据号必填）");
        var kind = creditMemo ? GlKind.PurchaseCreditMemo : GlKind.PurchaseInvoice;
        var parts = new List<(PurchDraftLine L, decimal Amount, int Acc, int Tax)>();
        foreach (var l in d.Lines)
        {
            var amt = creditMemo ? l.PrepmtAmtInv - l.PrepmtAmtDeducted : PrepmtLineAmount(d, l) - l.PrepmtAmtInv;
            if (amt <= 0) continue;
            var (acc, tax) = PrepmtAccount(l, pay);
            parts.Add((l, amt, acc, tax));
        }
        if (parts.Count == 0)
            throw new ArgumentException(creditMemo ? $"{d.No} 没有可以冲回的预付款（已开票的预付款都已扣除或冲回；BC：There is nothing to post.）"
                : $"{d.No} 没有要开票的预付款：行上的预付款 % 为 0，或预付款已经全部开票（BC：There is nothing to post.）");
        CheckExtDocNo(kind, pay, ext, field);
        d.Status = PurchStatus.Released;
        var g = NewDocFrom(d, kind);
        g.OrderNo = "";
        g.PrepaymentOrderNo = d.No;
        g.ExtDocNo = ext;
        g.PostingDescription = $"{(creditMemo ? "预付款贷项通知单" : "预付款发票")} {d.No}";
        if (!creditMemo)
        {
            g.PaymentTerms = d.PrepmtPaymentTerms ?? d.PaymentTerms;
            g.DueDate = d.PrepaymentDueDate ?? d.DocumentDate;
            if (Terms(g.PaymentTerms) is { DiscountPct: not 0 } t) { g.PmtDiscDate = DateFormula.Calc(t.DiscountDateCalc, d.DocumentDate); g.PmtDiscPct = t.DiscountPct; }
        }
        var compress = d.CompressPrepayment;
        var groups = new List<(GlLine Line, List<(PurchDraftLine L, decimal Amount, int Acc, int Tax)> Parts)>();
        foreach (var grp in parts.GroupBy(x => compress ? (x.Acc, x.Tax, 0) : (x.Acc, x.Tax, x.L.LineNo)))
        {
            var first = grp.First().L;
            g.Lines.Add(new GlLine
            {
                AccountId = grp.Key.Acc, TaxCodeId = grp.Key.Tax, Qty = 1, Price = grp.Sum(x => x.Amount),
                Dept = compress ? null : first.Dept, Project = compress ? null : first.Project,
                Memo = compress ? "" : first.Description,
                // A foreign-currency prepayment credit memo takes back what the prepayment invoices posted in LCY (BC: Prepmt. Amount Inv. (LCY)).
                LcyAmount = creditMemo && d.Currency != "" && grp.All(x => x.L.PrepmtAmtInvLcy != null) ? grp.Sum(x => x.L.PrepmtAmtInvLcy!.Value) : null
            });
            groups.Add((g.Lines[^1], grp.ToList()));
        }
        PostOrThrow(g);
        foreach (var (l, amt, _, _) in parts)
        {
            // Prepmt. Amount Inv. (LCY): kept from the first invoice of a line with nothing open; a credit memo takes it all back.
            if (creditMemo) l.PrepmtAmtInvLcy = l.PrepmtAmtInvLcy == null ? null : 0;
            else if (l.PrepmtAmtInv == l.PrepmtAmtDeducted) l.PrepmtAmtInvLcy ??= 0;
            l.PrepmtAmtInv += creditMemo ? -amt : amt;
        }
        if (!creditMemo)
            foreach (var (line, ps) in groups)
            {
                // The group's LCY (its net amount) split over its order lines by their amounts; the last takes what is left.
                var left = line.NetAmount;
                var total = ps.Sum(x => x.Amount);
                for (var i = 0; i < ps.Count; i++)
                {
                    var share = i == ps.Count - 1 ? left : Money.Round(line.NetAmount * ps[i].Amount / total);
                    left -= share;
                    if (ps[i].L.PrepmtAmtInvLcy != null) ps[i].L.PrepmtAmtInvLcy += share;
                }
            }
        return new($"已过账{(creditMemo ? "预付款贷项通知单" : "预付款发票")} {g.No}（{g.Lines.Count} 行，不含税 {parts.Sum(x => x.Amount):N2}{(d.Currency == "" ? "" : " " + d.Currency)}）", Open(d.Type, d.No));
    }

    /// The vendor's invoice / credit memo no. is used once per pay-to vendor (BC: the external document no. check is by vendor
    /// ledger entry, i.e. the pay-to vendor).
    void CheckExtDocNo(GlKind kind, Contact pay, string ext, string field)
    {
        if (Docs.FirstOrDefault(x => x.Posted && x.Kind == kind && x.ContactId == pay.Id && x.ExtDocNo == ext) is { } dup)
            throw new UiFieldException(field, $"供应商{(kind == GlKind.PurchaseCreditMemo ? "贷项通知单" : "发票")}编号 {ext} 已经用在 {pay.Name} 的 {dup.No} 上（BC 不允许同一（付款）供应商重复）");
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

    // ---------- 生成订单 (Make Order) ----------

    static object Open(PurchDocType t, string no) => new { page = t.Page(), @params = new Dictionary<string, string> { ["no"] = no } };
    static object OpenPage(string page, string no) => new { page, @params = new Dictionary<string, string> { ["no"] = no } };

    /// Quote → order (the quote is deleted, as BC does); blanket order → an order for each line's 待收货数量 (the blanket line keeps
    /// track of what is on orders and what they received / invoiced).
    public PurchResult MakeOrder(PurchDraft src)
    {
        if (src.Type is not (PurchDocType.Quote or PurchDocType.BlanketOrder)) throw new ArgumentException("只有采购报价和一揽子采购订单能生成订单");
        if (src.Status == PurchStatus.PendingApproval) throw new ArgumentException($"{src.No} 正在等待审批，不能生成订单");
        // BC (Purch.-Quote to Order, Blanket Purch. Order to Order): with an enabled approval workflow the document must be approved.
        if (src.Status == PurchStatus.Open && WorkflowEnabled(src.Type))
            throw new ArgumentException($"{src.Type.Text()} {src.No} 要先审批通过（已发布）才能生成订单：请「发送审批请求」（BC：... must be approved and released before you can perform this action.）");
        VendorOf(src);
        var quote = src.Type == PurchDocType.Quote;
        var lines = quote ? src.Lines.Where(l => l.No != "").ToList() : src.Lines.Where(l => l.QtyToReceive != 0).ToList();
        if (lines.Count == 0)
            throw new ArgumentException(quote ? $"{src.No} 没有行" : $"{src.No} 没有要下单的行：先在行上填「待收货数量」（这次要下单的数量）");
        var o = NewDraft(PurchDocType.Order);
        o.VendorId = src.VendorId; o.PayToId = src.PayToId; o.LocationId = src.LocationId; o.Currency = src.Currency; o.PaymentTerms = src.PaymentTerms;
        o.YourReference = src.YourReference; o.PrepaymentPct = PayToOf(src).Vend.PrepaymentPct;
        o.ExpectedReceiptDate = src.ExpectedReceiptDate; o.VendorOrderNo = src.VendorOrderNo; o.Dept = src.Dept; o.Project = src.Project;
        o.AssignedUser = src.AssignedUser;
        if (quote) { o.QuoteNo = src.No; o.OrderDate = src.OrderDate; }
        CalcDueDate(o);
        foreach (var l in lines)
        {
            if (!quote)
            {
                var max = l.Quantity - l.QtyReceived - QtyOnOrders(src, l);
                if (l.QtyToReceive > max) throw new ArgumentException($"{src.No} 第 {l.LineNo} 行：待收货数量 {l.QtyToReceive:0.#####} 大于还没下单的数量 {max:0.#####}");
            }
            var n = NewDraftLine(o);
            n.Type = l.Type; n.No = l.No; n.Description = l.Description; n.DirectUnitCost = l.DirectUnitCost; n.LineDiscountPct = l.LineDiscountPct;
            n.VatProd = l.VatProd; n.Dept = l.Dept; n.Project = l.Project; n.ExpectedReceiptDate = l.ExpectedReceiptDate;
            n.AssignTo = l.AssignTo; n.AssignMethod = l.AssignMethod; n.Uom = l.Uom; n.QtyPerUom = l.QtyPerUom;
            n.VariantCode = l.VariantCode; n.ItemRefNo = l.ItemRefNo; n.VendorItemNo = l.VendorItemNo; n.AllowInvDisc = l.AllowInvDisc;
            n.Quantity = quote ? l.Quantity : l.QtyToReceive;
            n.PrepaymentPct = PrepaysLine(n) ? o.PrepaymentPct : 0;
            if (!quote) { n.BlanketOrderNo = src.No; n.BlanketOrderLineNo = l.LineNo; }
            InitQtys(o, n);
        }
        var moved = 0;
        if (quote)
        {
            // BC moves the quote's approval entries along: they become posted approval entries of the order made from it.
            moved = PostApprovalEntries(src, PurchDocType.Order.Text(), o.No);
            PurchDrafts.Remove(src);
            DeleteApprovalEntries(src);
        }
        else foreach (var l in src.Lines) l.QtyToReceive = 0;
        return new(quote ? $"已从报价 {src.No} 生成采购订单 {o.No}，报价已删除" + (moved > 0 ? $"；它的 {moved} 条审批分录已移到已过账审批分录" : "") : $"已从一揽子订单 {src.No} 生成采购订单 {o.No}", Open(o.Type, o.No));
    }

    // ---------- 复制单据 (Copy Document) ----------

    /// Copy another draft or a posted purchase document into this one. With the header, the target's lines are replaced
    /// (BC: Include Header); without, the lines are added. Quantities posted on the source are not copied: the copy starts fresh.
    public PurchResult CopyDocument(PurchDraft d, string fromNo, bool includeHeader)
    {
        CheckOpen(d);
        var src = PurchDrafts.FirstOrDefault(x => x.No.Equals(fromNo, StringComparison.OrdinalIgnoreCase));
        var posted = src == null ? Doc(fromNo) : null;
        if (src == null && (posted == null || !posted.Posted || posted.Kind is not (GlKind.PurchaseReceipt or GlKind.PurchaseInvoice or GlKind.PurchaseCreditMemo or GlKind.ReturnShipment)))
            throw new UiFieldException("fromNo", $"找不到采购单据（草稿或已过账采购收货/发票/贷项/退货发货）：{fromNo}");
        if (src == d) throw new UiFieldException("fromNo", "不能把单据复制到它自己");
        var vendor = src?.VendorId ?? posted!.BuyFrom;
        var payTo = src?.PayToId ?? (posted!.BuyFromId != null ? posted.ContactId : 0);
        if (includeHeader)
        {
            if (d.Lines.Any(l => l.QtyReceived != 0 || l.QtyInvoiced != 0 || l.ReturnQtyShipped != 0)) throw new ArgumentException($"{d.No} 已有过账过的行，不能连单据头一起复制");
            d.Lines.Clear();
            d.VendorId = vendor; d.PayToId = payTo;
            if (src != null)
            {
                d.LocationId = src.LocationId; d.Currency = src.Currency; d.PaymentTerms = src.PaymentTerms; d.Dept = src.Dept; d.Project = src.Project;
                d.ExpectedReceiptDate = src.ExpectedReceiptDate; d.VendorOrderNo = src.VendorOrderNo;
            }
            else
            {
                d.LocationId = posted!.LocationId; d.Currency = posted.Currency; d.PaymentTerms = posted.PaymentTerms; d.Dept = posted.Dept; d.Project = posted.Project;
            }
            CalcDueDate(d);
        }
        else if (d.VendorId == 0) { d.VendorId = vendor; d.PayToId = payTo; }
        else if (d.VendorId != vendor) throw new UiFieldException("fromNo", $"{fromNo} 是别的供应商的单据（{M.ContactById(vendor)?.Name}）");
        var added = 0;
        if (src != null)
            foreach (var l in src.Lines)
            {
                var n = NewDraftLine(d);
                n.Type = l.Type; n.No = l.No; n.Description = l.Description; n.DirectUnitCost = l.DirectUnitCost; n.LineDiscountPct = l.LineDiscountPct;
                n.VatProd = l.VatProd; n.Dept = l.Dept; n.Project = l.Project; n.ExpectedReceiptDate = l.ExpectedReceiptDate;
                n.AssignTo = l.AssignTo; n.AssignMethod = l.AssignMethod; n.Quantity = l.Quantity; n.Uom = l.Uom; n.QtyPerUom = l.QtyPerUom;
                n.VariantCode = l.VariantCode; n.ItemRefNo = l.ItemRefNo; n.VendorItemNo = l.VendorItemNo; n.AllowInvDisc = l.AllowInvDisc;
                InitQtys(d, n);
                added++;
            }
        else
            foreach (var g in PostedLines(posted!))
            {
                var n = NewDraftLine(d);
                n.Type = g.Type; n.No = g.No; n.Description = g.Description; n.DirectUnitCost = g.Cost; n.VatProd = g.VatProd; n.Dept = g.Line.Dept; n.Project = g.Line.Project;
                n.Quantity = g.Qty; n.Uom = g.Uom; n.QtyPerUom = g.QtyPer; n.VariantCode = g.Line.VariantCode; n.ItemRefNo = g.Line.ItemRefNo;
                InitQtys(d, n);
                added++;
            }
        return new($"已从 {fromNo} 复制 {added} 行到 {d.No}", Open(d.Type, d.No));
    }

    /// The lines of a posted purchase document as a draft would have them: type, no., description, cost, VAT group, the entry
    /// it received / invoiced (for reversing) and the quantity.
    /// Qty and Cost are in the line's unit of measure (Uom "" = base, QtyPer 1).
    record PostedLine(GlLine Line, PurchLineType Type, string No, string Description, decimal Qty, decimal Cost, string VatProd, int Ile, string Uom = "", decimal QtyPer = 1);

    // Lines undone by 撤销收货 / 撤销退货发货 and their correction lines are left out (PurchTracking.cs).
    List<PostedLine> PostedLines(GlDoc p) => p.Lines.Where((l, i) => l.CorrectsLine == null && !p.Lines.Any(x => x.CorrectsLine == i + 1)).Select(l =>
    {
        var vatProd = M.Tax(l.TaxCodeId)?.VatProd ?? "";
        if (l.ChargeNo != null) return new PostedLine(l, PurchLineType.ChargeItem, l.ChargeNo, M.Charge(l.ChargeNo).Description, l.Qty, l.Price, vatProd, 0);
        if (l.ItemId == 0) return new PostedLine(l, PurchLineType.GlAccount, M.Code(l.AccountId) ?? "", M.Acc(l.AccountId)?.Name ?? "", l.Qty, l.Price, vatProd, 0);
        var item = M.ItemById(l.ItemId)!;
        if (p.Kind is GlKind.PurchaseReceipt or GlKind.ReturnShipment) vatProd = item.VatProd;
        return new PostedLine(l, PurchLineType.Item, item.No, item.Name, Math.Abs(l.PriceQty), l.Price, vatProd, l.ReceiptIleNo != 0 ? l.ReceiptIleNo : l.IleNo,
            l.Uom ?? item.Unit, l.QtyPerUom ?? 1);
    }).ToList();

    // ---------- 获取要冲销的已过账单据行 (Get Posted Document Lines to Reverse) ----------

    /// Lines of posted receipts / invoices into a credit memo or return order: each item line applied to the entry it received
    /// (应用到商品分录, so the return goes out at that entry's cost), with the quantity not returned yet; an invoice also
    /// becomes the document's 核销到单据编号 (Applies-to Doc. No.) when none is set.
    public PurchResult GetPostedLinesToReverse(PurchDraft d, IEnumerable<string> fromNos)
    {
        if (d.Type is not (PurchDocType.CreditMemo or PurchDocType.ReturnOrder)) throw new ArgumentException("只有采购贷项通知单和采购退货订单能获取要冲销的已过账单据行");
        CheckOpen(d);
        var added = 0;
        // What open credit memos / return orders already took from each entry.
        var onDrafts = PurchDrafts.SelectMany(x => x.Lines).Where(l => l.ApplToItemEntry != 0).GroupBy(l => l.ApplToItemEntry)
            .ToDictionary(g => g.Key, g => g.Sum(l => Uom.Base(l.Quantity - l.ReturnQtyShipped, l.QtyPerUom)));
        foreach (var no in fromNos.Where(s => s.Trim() != "").Select(s => s.Trim()))
        {
            var p = Doc(no) is { Posted: true } x && x.Kind is GlKind.PurchaseReceipt or GlKind.PurchaseInvoice ? x
                : throw new UiFieldException("from", $"找不到已过账的采购收货或采购发票：{no}");
            if (d.VendorId == 0) { d.VendorId = p.BuyFrom; d.PayToId = p.BuyFromId != null ? p.ContactId : 0; d.Currency = p.Currency; d.PaymentTerms = p.PaymentTerms; d.LocationId = p.LocationId; CalcDueDate(d); }
            else if (d.VendorId != p.BuyFrom) throw new UiFieldException("from", $"{no} 是 {M.ContactById(p.BuyFrom)?.Name} 的单据，和本单据的供应商不同");
            if (p.Currency != d.Currency) throw new UiFieldException("from", $"{no} 的币种和本单据不同");
            if (p.LocationId != d.LocationId) throw new UiFieldException("from", $"{no} 的位置是 {M.LocName(p.LocationId)}，本单据是 {M.LocName(d.LocationId)}：本原型一张单据只用一个位置");
            if (p.Kind == GlKind.PurchaseInvoice && d.AppliesToDocNo == "") d.AppliesToDocNo = p.No;
            foreach (var g in PostedLines(p))
            {
                if (g.Type == PurchLineType.ChargeItem) continue;   // item charges are not reversed line by line here
                var qty = g.Qty;
                if (g.Ile != 0)
                {
                    // What is left of the entry, in base units, back in the line's unit.
                    var full = Uom.Base(qty, g.QtyPer);
                    var left = Math.Min(full, ReturnableQty(g.Ile) - onDrafts.GetValueOrDefault(g.Ile));
                    if (left <= 0) continue;
                    if (left != full) qty = Uom.FromBase(left, g.QtyPer);
                    onDrafts[g.Ile] = onDrafts.GetValueOrDefault(g.Ile) + left;
                }
                var n = NewDraftLine(d);
                n.Type = g.Type; n.No = g.No; n.Description = $"{g.Description}（{p.No}）"; n.DirectUnitCost = g.Cost; n.VatProd = g.VatProd;
                n.Dept = g.Line.Dept; n.Project = g.Line.Project; n.ApplToItemEntry = g.Ile; n.Quantity = qty; n.Uom = g.Uom; n.QtyPerUom = g.QtyPer;
                n.VariantCode = g.Line.VariantCode; n.ItemRefNo = g.Line.ItemRefNo;
                InitQtys(d, n);
                // BC copies the item tracking of the entry being reversed (its lot / serial) onto the line.
                TrackFromEntry(n, g.Ile, Uom.Base(qty, g.QtyPer));
                added++;
            }
        }
        if (added == 0) throw new ArgumentException("没有可以冲销的行（这些单据的商品行都已经退完了）");
        return new($"已获取 {added} 行到 {d.No}", Open(d.Type, d.No));
    }

    void CheckOpen(PurchDraft d)
    {
        if (d.Status != PurchStatus.Open)
            throw new ArgumentException($"{d.Type.Text()} {d.No} 的状态是「{d.Status.Text()}」，必须是「未结」才能修改（BC：Status must be equal to 'Open'）：请先重新打开");
    }

    // ---------- 过账 (Post) ----------

    /// Post a draft. option: order = receive / invoice / receiveAndInvoice; return order = ship / invoice / shipAndInvoice;
    /// invoice and credit memo post in full. A fully received (shipped) and invoiced order / return order is deleted, as are
    /// posted invoices and credit memos; a partly posted order stays, released, with its quantities to handle reset.
    public PurchResult PostDraft(PurchDraft d, string? option)
    {
        if (d.Type is PurchDocType.Quote or PurchDocType.BlanketOrder) throw new ArgumentException($"{d.Type.Text()}不能过账：先「生成订单」");
        if (d.Status == PurchStatus.PendingApproval) throw new ArgumentException($"{d.No} 正在等待审批，不能过账");
        if (d.Status == PurchStatus.Open && WorkflowEnabled(d.Type))
            throw new ArgumentException($"{d.Type.Text()} {d.No} 要先审批通过并发布才能过账：请「发送审批请求」（BC：Purchase {d.Type} {d.No} must be approved and released before you can perform this action.）");
        // Posting groups, VAT and the vendor ledger entry are the pay-to vendor's; both must not be blocked (BC).
        var vendor = PayToOf(d);
        foreach (var c in new[] { VendorOf(d), vendor }.Distinct())
            if (c.Vend.Blocked == PartyBlocked.All) throw new ArgumentException($"供应商 {c.Name} 已冻结（{c.Vend.Blocked.Text()}）");
        foreach (var l in d.Lines.Where(l => l.Quantity != 0 && l.No == "")) throw new ArgumentException($"第 {l.LineNo} 行有数量但没有编号");
        var (receive, invoice) = (d.Type, option) switch
        {
            (PurchDocType.Order, null or "" or "receiveAndInvoice") or (PurchDocType.ReturnOrder, null or "" or "shipAndInvoice") => (true, true),
            (PurchDocType.Order, "receive") or (PurchDocType.ReturnOrder, "ship") => (true, false),
            (PurchDocType.Order or PurchDocType.ReturnOrder, "invoice") => (false, true),
            (PurchDocType.Invoice or PurchDocType.CreditMemo, null or "" or "invoice") => (false, true),
            _ => throw new UiFieldException("option", $"过账选项看不懂：{option}（订单：receive / invoice / receiveAndInvoice；退货订单：ship / invoice / shipAndInvoice）")
        };
        if (!InRange(d.PostingDate))
            throw new UiFieldException("postingDate", $"过账日期 {d.PostingDate:yyyy-MM-dd} 不在允许过账期间 {AllowFrom:yyyy-MM-dd} ~ {AllowTo:yyyy-MM-dd}");
        // 计算发票折扣 in the purchases setup: the invoice discount is worked out again before posting (PurchPricing.cs).
        AutoInvDisc(d);
        // BC releases a document when posting it.
        d.Status = PurchStatus.Released;
        var posted = new List<GlDoc>();
        var ret = d.Type is PurchDocType.ReturnOrder or PurchDocType.CreditMemo;
        // Lines without entries (G/L account, service items) count as received / shipped without a posted document.
        var handled = receive && d.Lines.Any(l => (d.Type == PurchDocType.ReturnOrder ? l.ReturnQtyToShip : l.QtyToReceive) != 0);
        if (receive && PostShipOrReceive(d, vendor) is { } moved) posted.Add(moved);
        if (invoice)
        {
            var lines = d.Type is PurchDocType.Invoice or PurchDocType.CreditMemo ? d.Lines.Where(l => l.Quantity != 0).ToList() : d.Lines.Where(l => l.QtyToInvoice != 0).ToList();
            if (lines.Count > 0)
            {
                var extNo = ret ? d.VendorCrMemoNo : d.VendorInvoiceNo;
                if (extNo == "") throw new UiFieldException(ret ? "vendorCrMemoNo" : "vendorInvoiceNo", ret ? "请填写供应商贷项通知单编号（BC：外部单据号必填）" : "请填写供应商发票编号（BC：外部单据号必填）");
                CheckExtDocNo(ret ? GlKind.PurchaseCreditMemo : GlKind.PurchaseInvoice, vendor, extNo, ret ? "vendorCrMemoNo" : "vendorInvoiceNo");
                var inv = PostInvoiceSide(d, vendor, lines);
                posted.Add(inv);
                // BC: the approval entries are copied to posted approval entries of the posted invoice / credit memo.
                PostApprovalEntries(d, inv.Kind == GlKind.PurchaseCreditMemo ? "已过账采购贷项通知单" : "已过账采购发票", inv.No);
            }
        }
        if (posted.Count == 0 && !handled) throw new ArgumentException($"没有要过账的内容（BC：There is nothing to post）：检查行上的{(d.Type == PurchDocType.ReturnOrder ? "待退货发货数量" : "待收货数量")}/待开票数量");

        // Fully handled: delete (an invoice / credit memo always; an order / return order once everything is received and invoiced).
        var done = d.Type is PurchDocType.Invoice or PurchDocType.CreditMemo
            || d.Lines.All(l => l.QtyInvoiced == l.Quantity && (d.Type == PurchDocType.ReturnOrder ? l.ReturnQtyShipped : l.QtyReceived) == l.Quantity);
        if (done) { PurchDrafts.Remove(d); DeleteApprovalEntries(d); }
        else foreach (var l in d.Lines) InitQtys(d, l);
        var last = posted.LastOrDefault();
        var msg = (posted.Count == 0 ? "已记为已收货（这些行没有分录）" : $"已过账：{string.Join("、", posted.Select(p => $"{p.Kind.Text()} {p.No}"))}") + (done && d.Type is PurchDocType.Order or PurchDocType.ReturnOrder ? $"；{d.Type.Text()} {d.No} 已全部收发并开票，已删除" : "");
        var page = last?.Kind switch
        {
            GlKind.PurchaseReceipt => "ap.posted-receipt", GlKind.PurchaseInvoice => "ap.posted-invoice",
            GlKind.PurchaseCreditMemo => "ap.posted-credit-memo", _ => "ap.posted-return-shipment"
        };
        return new(msg, done && last != null ? OpenPage(page, last.No) : Open(d.Type, d.No));
    }

    GlDoc NewDocFrom(PurchDraft d, GlKind kind)
    {
        var g = NewDoc(kind, d.PostingDate);
        // The pay-to vendor is the document's contact (ledger entry, posting groups); the buy-from vendor is kept beside it.
        g.ContactId = d.PayTo; g.BuyFromId = d.PayTo != d.VendorId ? d.VendorId : null;
        g.LocationId = d.LocationId; g.Currency = d.Currency; g.Dept = d.Dept; g.Project = d.Project;
        g.YourReference = d.YourReference is { Length: > 0 } yr ? yr : null;
        g.PostingDescription = d.PostingDescription is { Length: > 0 } pd ? pd : null;
        g.OrderNo = d.Type is PurchDocType.Order or PurchDocType.ReturnOrder ? d.No : "";
        return g;
    }

    void PostOrThrow(GlDoc g)
    {
        if (Post(g) is { } err) { Docs.Remove(g); throw new ArgumentException(err); }
    }

    Item DraftItem(PurchDraftLine l)
    {
        // Tracked items take their lots / serials from the line's 商品追踪行 (Item Tracking Lines, PurchTracking.cs).
        return GlOps.FindItem(M, l.No);
    }

    /// The receipt (order) or return shipment (return order) part: one posted document for the inventory lines; other lines
    /// only count as received / shipped (they have no entries until invoiced, as in BC).
    GlDoc? PostShipOrReceive(PurchDraft d, Contact vendor)
    {
        var ret = d.Type == PurchDocType.ReturnOrder;
        var todo = d.Lines.Where(l => (ret ? l.ReturnQtyToShip : l.QtyToReceive) != 0).ToList();
        if (todo.Count == 0) return null;
        var g = NewDocFrom(d, ret ? GlKind.ReturnShipment : GlKind.PurchaseReceipt);
        g.ExtDocNo = ret ? d.VendorAuthorizationNo : d.VendorShipmentNo;
        var map = new List<(PurchDraftLine Draft, GlLine Line)>();
        foreach (var l in todo)
        {
            var q = ret ? l.ReturnQtyToShip : l.QtyToReceive;
            if (l.Type != PurchLineType.Item) continue;
            var item = DraftItem(l);
            if (item.Type != ItemType.Inventory) continue;
            // The item ledger counts base units: 数量（基本）= the quantity × 每单位数量; the cost stays per the line's unit.
            var u = LineUom(l, item);
            var baseQ = Uom.Base(q, u.QtyPer);
            var proto = new GlLine { ItemId = item.Id, Qty = baseQ, Price = NetCost(l), Dept = l.Dept, Project = l.Project, ApplToIleNo = ret ? l.ApplToItemEntry : 0, BinCode = l.BinCode, LocationId = LineLoc(d, l), SrcLine = l.LineNo };
            // 变体, 商品参考 and the invoice discount's share of the expected cost (PurchPricing.cs; BC: Unit Cost is net of both discounts).
            proto.VariantCode = l.VariantCode; proto.ItemRefNo = l.ItemRefNo;
            var recDisc = l.InvDiscAmount != 0 && l.Quantity != 0 ? Money.Round(l.InvDiscAmount * q / l.Quantity, DecimalsOf(d.Currency)) : 0;
            if (recDisc != 0) proto.InvDiscAmount = recDisc;
            // A tracked item: one line (item ledger entry) per lot / serial of the tracking lines' 待处理数量 (PurchTracking.cs).
            if (item.Tracking != TrackingCode.None)
            {
                var first = g.Lines.Count;
                foreach (var part in TrackedLines(d, l, item, u, q, baseQ, proto, !ret, false)) { g.Lines.Add(part); map.Add((l, part)); }
                SplitInvDisc(g.Lines, first, recDisc, DecimalsOf(d.Currency));
                continue;
            }
            if (ret && l.ApplToItemEntry != 0) CheckApplTo(l, item, baseQ);
            var gl = Uom.Mark(proto, item, u, q);
            g.Lines.Add(gl);
            map.Add((l, gl));
        }
        if (g.Lines.Count > 0) PostOrThrow(g);
        foreach (var (dl, gl) in map) dl.Iles.Add(gl.IleNo);
        // Reservations against these order lines move onto the receipt's item ledger entries (Reservations.cs).
        if (!ret) foreach (var (dl, gl) in map) MoveReservationsToReceipt(d.No, dl.LineNo, Iles[gl.IleNo - 1]);
        foreach (var l in todo)
        {
            TrackHandled(l);
            if (ret) { l.ReturnQtyShipped += l.ReturnQtyToShip; continue; }
            l.QtyReceived += l.QtyToReceive;
            if (l.BlanketOrderNo != "" && PurchDrafts.FirstOrDefault(b => b.No == l.BlanketOrderNo)?.Lines.FirstOrDefault(b => b.LineNo == l.BlanketOrderLineNo) is { } bl)
                bl.QtyReceived += l.QtyToReceive;
        }
        if (g.Lines.Count == 0) { Docs.Remove(g); return null; }
        return g;
    }

    /// The line's unit as the item has it now (blank = base). A unit the item no longer has is refused on the line.
    static ItemUom LineUom(PurchDraftLine l, Item item)
    {
        var u = item.UomOf(l.Uom, "unitOfMeasureCode");
        if (u.QtyPer != l.QtyPerUom) throw new UiFieldException("unitOfMeasureCode", $"第 {l.LineNo} 行：商品 {item.Name} 的计量单位 {u.Code} 每单位数量已改成 {u.QtyPer:0.#####}，行上是 {l.QtyPerUom:0.#####}：请重新选单位代码");
        return u;
    }

    /// qty in base units.
    void CheckApplTo(PurchDraftLine l, Item item, decimal qty)
    {
        if (l.ApplToItemEntry < 1 || l.ApplToItemEntry > Iles.Count) throw new UiFieldException("applToItemEntry", $"第 {l.LineNo} 行：没有商品分类账分录 {l.ApplToItemEntry}");
        var e = Iles[l.ApplToItemEntry - 1];
        if (e.ItemId != item.Id || e.Qty <= 0) throw new UiFieldException("applToItemEntry", $"第 {l.LineNo} 行：商品分类账分录 {e.No} 不是 {item.Name} 的入库分录");
        var left = ReturnableQty(e.No);
        if (qty > left) throw new UiFieldException("applToItemEntry", $"第 {l.LineNo} 行：商品分类账分录 {e.No}（{e.DocNo}）只剩 {left:0.#####} 可以退");
    }

    /// The invoice (order, invoice) or credit memo (credit memo, return order) part.
    GlDoc PostInvoiceSide(PurchDraft d, Contact vendor, List<PurchDraftLine> lines)
    {
        var ret = d.Type is PurchDocType.ReturnOrder or PurchDocType.CreditMemo;
        var direct = d.Type is PurchDocType.Invoice or PurchDocType.CreditMemo;
        var g = NewDocFrom(d, ret ? GlKind.PurchaseCreditMemo : GlKind.PurchaseInvoice);
        g.ExtDocNo = ret ? d.VendorCrMemoNo : d.VendorInvoiceNo;
        g.PaymentTerms = d.PaymentTerms;
        if (!ret)
        {
            g.DueDate = d.DueDate;
            if (Terms(d.PaymentTerms) is { DiscountPct: not 0 } t) { g.PmtDiscDate = DateFormula.Calc(t.DiscountDateCalc, d.DocumentDate); g.PmtDiscPct = t.DiscountPct; }
        }
        if (d.AppliesToDocNo != "")
        {
            if (!ret) throw new ArgumentException("只有贷项通知单和退货订单能核销到单据");
            var inv = Doc(d.AppliesToDocNo) is { Posted: true, Kind: GlKind.PurchaseInvoice } x && x.ContactId == d.PayTo ? x
                : throw new UiFieldException("appliesToDocNo", $"核销到单据编号 {d.AppliesToDocNo} 不是这个供应商的已过账采购发票");
            g.AppliesToDocId = inv.Id;
        }
        var invoiced = InvoicedQtys();
        var tax = (PurchDraftLine l) => M.VatRow(vendor.VatBus, l.VatProd).Id;
        var charges = new List<(PurchDraftLine Draft, GlLine Line)>();
        var discs = new Dictionary<PurchDraftLine, decimal>();
        foreach (var l in lines)
        {
            var linesBefore = g.Lines.Count;
            var q = direct ? l.Quantity : l.QtyToInvoice;
            if (!direct)
            {
                var handled = ret ? l.ReturnQtyShipped : l.QtyReceived;
                if (q > handled - l.QtyInvoiced)
                    throw new UiFieldException("qtyToInvoice", $"第 {l.LineNo} 行（{l.Description}）：待开票数量 {q:0.#####} 大于已{(ret ? "退货发货" : "收货")}未开票数量 {handled - l.QtyInvoiced:0.#####}");
            }
            var gl = new GlLine { Qty = q, Price = NetCost(l), Dept = l.Dept, Project = l.Project, DirectUnitCost = l.LineDiscountPct == 0 ? null : l.DirectUnitCost, VatBase = l.VatBaseAmount, SrcLine = l.LineNo };
            // 发票折扣 (PurchPricing.cs): this posting's share of the line's invoice discount; 变体 and 商品参考 of an item line.
            var invDisc = InvDiscToPost(l, q, DecimalsOf(d.Currency));
            if (invDisc != 0) { gl.InvDiscAmount = invDisc; discs[l] = invDisc; }
            if (l.Type == PurchLineType.Item) { gl.VariantCode = l.VariantCode; gl.ItemRefNo = l.ItemRefNo; gl.LocationId = LineLoc(d, l); }
            switch (l.Type)
            {
                case PurchLineType.GlAccount:
                    gl.AccountId = GlOps.Acc(M, l.No);
                    gl.TaxCodeId = tax(l);
                    g.Lines.Add(gl);
                    break;
                case PurchLineType.ChargeItem:
                    if (ret) throw new ArgumentException($"第 {l.LineNo} 行：本原型的贷项通知单 / 退货订单不过账附加费行");
                    gl.ChargeNo = M.Charge(l.No).No;
                    gl.TaxCodeId = tax(l);
                    g.Lines.Add(gl);
                    charges.Add((l, gl));
                    break;
                default:
                    var item = DraftItem(l);
                    gl.ItemId = item.Id; gl.TaxCodeId = tax(l); gl.WhtProd = item.WhtProd == "" ? null : item.WhtProd;
                    var u = LineUom(l, item);
                    var baseQ = Uom.Base(q, u.QtyPer);
                    // A line from 获取收货行 / 获取退货发货行 (Get Receipt / Return Shipment Lines, PurchTracking.cs): invoices that posted line.
                    if (l.ReceiptNo != null || l.ReturnShipmentNo != null) { g.Lines.Add(LinkedLine(d, l, item, q, gl, invoiced)); break; }
                    if (direct && item.Type == ItemType.Inventory && item.Tracking != TrackingCode.None)
                    {
                        // Tracked: one line per lot / serial of the 商品追踪行 (all of them: an invoice / credit memo posts in full).
                        gl.BinCode = l.BinCode; gl.ApplToIleNo = ret ? l.ApplToItemEntry : 0;
                        g.Lines.AddRange(TrackedLines(d, l, item, u, q, baseQ, gl, !ret, true));
                        break;
                    }
                    if (item.Type != ItemType.Inventory || direct)
                    {
                        if (ret && item.Type == ItemType.Inventory && l.ApplToItemEntry != 0) { CheckApplTo(l, item, baseQ); gl.ApplToIleNo = l.ApplToItemEntry; }
                        if (item.Type == ItemType.Inventory) gl.BinCode = l.BinCode;
                        gl.Qty = baseQ;
                        g.Lines.Add(Uom.Mark(gl, item, u, q));
                        break;
                    }
                    // Order / return order: invoice what the receipts / return shipments of this line moved, oldest first, in base units
                    // (invoicing all that is left takes exactly what the entries still have open, whatever the rounding of the parts).
                    var opens = new List<(int Ile, decimal Open)>();
                    foreach (var ileNo in l.Iles)
                    {
                        var e = Iles[ileNo - 1];
                        var open = Math.Abs(e.Qty) - Math.Abs(invoiced.GetValueOrDefault(ileNo));
                        if (open > 0) opens.Add((ileNo, open));
                    }
                    // Tracked: the entries of the lots / serials the 商品追踪行 say to invoice (待开票数量（基本）).
                    var takes = item.Tracking != TrackingCode.None ? TrackedTakes(l, item, opens, baseQ) : new List<(int Ile, decimal Take)>();
                    if (item.Tracking == TrackingCode.None)
                    {
                        var handledNotInvoiced = (ret ? l.ReturnQtyShipped : l.QtyReceived) - l.QtyInvoiced;
                        var left = q == handledNotInvoiced ? opens.Sum(x => x.Open) : baseQ;
                        foreach (var (ileNo, open) in opens)
                        {
                            if (left == 0) break;
                            var take = Math.Min(open, left);
                            takes.Add((ileNo, take));
                            left -= take;
                        }
                        if (left != 0) throw new ArgumentException($"第 {l.LineNo} 行（{item.Name}）：找不到还没开票的{(ret ? "退货发货" : "收货")}数量 {left:0.#####}");
                    }
                    var uomQtys = Uom.Split(q, u.QtyPer, takes.Select(x => x.Take).ToList());
                    var discLeft = gl.InvDiscAmount ?? 0;
                    for (var k = 0; k < takes.Count; k++)
                    {
                        var (ileNo, take) = takes[k];
                        var part = gl.Copy();
                        part.Qty = take;
                        Uom.Mark(part, item, u, uomQtys[k]);
                        if (gl.InvDiscAmount is decimal disc)
                        {
                            // Each receipt part its share of the invoice discount, the last the rest.
                            part.InvDiscAmount = k == takes.Count - 1 ? discLeft : Money.Round(disc * uomQtys[k] / q, DecimalsOf(d.Currency));
                            discLeft -= part.InvDiscAmount.Value;
                        }
                        if (ret) part.ShipmentIleNo = ileNo; else part.ReceiptIleNo = ileNo;
                        g.Lines.Add(part);
                        invoiced[ileNo] = invoiced.GetValueOrDefault(ileNo) + (ret ? -take : take);
                    }
                    break;
            }
            // A line posted as several (lots / serials, receipts): each its share of the invoice discount (PurchPricing.cs).
            if (discs.TryGetValue(l, out var lineDisc)) SplitInvDisc(g.Lines, linesBefore, lineDisc, DecimalsOf(d.Currency));
        }
        // Item charges: assigned to the given receipts / invoices / entries, else to this document's own item lines.
        foreach (var (l, gl) in charges)
        {
            var method = l.AssignMethod == "" ? "equally" : l.AssignMethod;
            if (l.AssignTo != "")
            {
                var made = InventoryCostOps.ChargeLine(this, g, new LineReq(null, gl.Qty, gl.Price, null, null, 0, 0, null, Charge: l.No,
                    AssignMethod: l.AssignMethod == "" ? null : l.AssignMethod, AssignTo: l.AssignTo.Split(',', '，', ' ').Where(s => s != "").ToList(), VatProdPostingGroup: l.VatProd));
                gl.Assign = made.Assign; gl.AssignMethod = made.AssignMethod;
                continue;
            }
            List<Ile> targets;
            if (direct)
                // Not posted yet: a stand-in entry per inventory line of this invoice (-n = line n), weighed by its amount / quantity.
                targets = g.Lines.Select((x, i) => (x, i)).Where(t => t.x.ItemId != 0 && M.ItemById(t.x.ItemId)!.Type == ItemType.Inventory)
                    .Select(t => t.x.ReceiptIleNo != 0 ? Iles[t.x.ReceiptIleNo - 1]   // a line from 获取收货行: the receipt's entry
                        : new Ile { No = -(t.i + 1), ItemId = t.x.ItemId, Qty = t.x.Qty, FixedAmount = Money.Round(t.x.PriceQty * t.x.Price) }).ToList();
            else
                targets = d.Lines.Where(x => x.Type == PurchLineType.Item).SelectMany(x => x.Iles).Distinct().Select(n => Iles[n - 1]).ToList();
            if (targets.Count == 0) throw new UiFieldException("assignTo", $"第 {l.LineNo} 行（附加费 {l.No}）：本单据没有可分配的库存商品{(direct ? "行" : "收货")}，请在「分配到」填收货单号");
            gl.Assign = InventoryCostOps.Suggest(this, targets, gl.Qty, method);
            gl.AssignMethod = method;
        }
        // 预付款扣除 (BC: the final invoice deducts the prepayment): per order line, what is invoiced and not deducted yet, in
        // proportion to the quantity invoiced now (all of it with the last quantity); as negative lines on the 采购预付款科目 with
        // the line's VAT, so the prepayment account, the VAT and the vendor's entry come down by what was prepaid.
        // A foreign-currency order: the deduction is at the LCY the prepayment invoices posted (Prepmt. Amount Inv. (LCY), in proportion),
        // not at this invoice's rate, so the prepayment account ends at 0 LCY; the difference stays in the vendor entry's LCY (BC).
        var deducts = new List<(PurchDraftLine L, decimal Amount, decimal? Lcy)>();
        if (d.Type == PurchDocType.Order)
        {
            foreach (var l in lines.Where(l => l.PrepmtAmtInv != l.PrepmtAmtDeducted))
            {
                var open = l.PrepmtAmtInv - l.PrepmtAmtDeducted;
                var left = l.Quantity - l.QtyInvoiced;
                var amt = l.QtyToInvoice == left ? open : Money.Round(open * l.QtyToInvoice / left, DecimalsOf(d.Currency));
                decimal? lcy = d.Currency == "" || l.PrepmtAmtInvLcy is not { } inv ? null : amt == open ? inv : Money.Round(inv * amt / open);
                if (amt != 0) deducts.Add((l, amt, lcy));
            }
            var compress = d.CompressPrepayment;
            foreach (var grp in deducts.Select(x => (x.L, x.Amount, x.Lcy, Key: PrepmtAccount(x.L, vendor))).GroupBy(x => compress ? (x.Key.Acc, x.Key.Tax, 0) : (x.Key.Acc, x.Key.Tax, x.L.LineNo)))
                g.Lines.Add(new GlLine
                {
                    AccountId = grp.Key.Acc, TaxCodeId = grp.Key.Tax, Qty = 1, Price = -grp.Sum(x => x.Amount), Memo = "预付款扣除", PrepmtDeduction = true,
                    LcyAmount = grp.All(x => x.Lcy != null) ? -grp.Sum(x => x.Lcy!.Value) : null
                });
        }
        PostOrThrow(g);
        // 核销分录 (Apply Entries): vendor ledger entries marked with this document's 核销 ID are applied to it (PurchTracking.cs).
        ApplyMarkedEntries(d, g);
        foreach (var (l, amt, lcy) in deducts)
        {
            l.PrepmtAmtDeducted += amt;
            if (l.PrepmtAmtInvLcy != null) l.PrepmtAmtInvLcy -= lcy ?? l.PrepmtAmtInvLcy;
        }
        foreach (var (l, disc) in discs) l.InvDiscInvoiced += disc;
        foreach (var l in lines)
        {
            var q = direct ? l.Quantity : l.QtyToInvoice;
            l.QtyInvoiced += q;
            TrackInvoiced(l, direct);
            if (l.ReceiptNo != null || l.ReturnShipmentNo != null) UpdateLinkedOrder(l, q);
            if (direct) { if (ret) l.ReturnQtyShipped = l.Quantity; else l.QtyReceived = l.Quantity; }
            if (l.BlanketOrderNo != "" && PurchDrafts.FirstOrDefault(b => b.No == l.BlanketOrderNo)?.Lines.FirstOrDefault(b => b.LineNo == l.BlanketOrderLineNo) is { } bl)
                bl.QtyInvoiced += q;
        }
        return g;
    }

    // ---------- posting-engine parts (called from PostCore) ----------

    /// A G/L account line on a purchase document stands in as a service item without posting groups (VAT from the line's group).
    Item AccountItem(GlLine l) => new() { Id = 0, No = M.Code(l.AccountId) ?? "", Name = M.AccLabel(l.AccountId), Type = ItemType.Service };

    /// 总账科目 line: Dr (invoice) / Cr (credit memo) the account, net plus any non-deductible VAT; VAT per the line's VAT setup.
    void PostAccountLine(GlDoc d, GlLine l, Item pseudo, VatSetup? tax, TaxCalc? calc, decimal net, ref decimal gross)
    {
        if (d.Kind is not (GlKind.PurchaseInvoice or GlKind.PurchaseCreditMemo)) throw new ArgumentException("本原型只在采购发票和采购贷项上过账总账科目行");
        var sign = d.Kind == GlKind.PurchaseInvoice ? 1 : -1;
        var full = calc?.FullVat == true;
        var (vat, nd) = PostLineVat(d, l, pseudo, tax, calc, full ? 0 : l.AccountId);
        if (!full) Gl(d, d.Date, new Cell(l.AccountId, "单据行上的总账科目"), sign * (net + nd), $"{pseudo.Name}{(sign < 0 ? "（冲回）" : "")}", 0, 0, l);
        gross -= sign * (net + vat);
    }

    /// 退货发货 (Return Shipment): the goods go out applied to the entry they came in on (应用到商品分录), so they leave at its cost;
    /// the value is expected cost until the credit memo, like a receipt's.
    void ReturnShipmentEntry(GlDoc d, GlLine l, Item item, Contact contact, Ile ile)
    {
        var src = l.ApplToIleNo != 0 ? Iles[l.ApplToIleNo - 1] : null;
        ile.Qty = -l.Qty; ile.ApplyFromIle = src?.No ?? 0;
        if (src != null) ile.InvAccountId = src.InvAccountId;
        ile.OffsetAccountId = M.Cogs(item, contact).Id;
        ile.FromShipment = true;
        if (M.InvSetup.ExpectedCostPostingToGl)
        {
            ile.InterimAccountId = M.InventoryInterim(item, ile.LocationId).Id;
            ile.AccrualAccountId = M.InvtAccrualInterim(item, contact).Id;
        }
    }

    /// The return shipment's cost (from the replay) as expected cost; with 预期成本过账到总账: Dr 存货应计科目（暂估）/ Cr 存货科目（暂估）.
    void PostReturnShipmentValue(GlDoc d, Ile ile, IEnumerable<(int Acc, decimal Amount)> parts)
    {
        var item = M.ItemById(ile.ItemId)!;
        var line = d.Lines.FirstOrDefault(x => x.IleNo == ile.No);
        var first = true;
        foreach (var (acc, amount) in parts)
        {
            var ve = AddValue(d, ile, d.Date, acc, ile.AccrualAccountId, amount, false);
            ve.ExpectedAmount = amount; ve.ExpectedCost = true;
            if (first) { ve.IleQty = ile.Qty; first = false; }
            if (ile.InterimAccountId == 0) continue;
            ve.ExpectedPostedToGl = amount;
            Gl(d, d.Date, new Cell(ile.InterimAccountId, "存货过账设置 · 存货科目（暂估）"), amount, $"{item.Name} 退货发货（预期成本）", ile.LocationId, item.Id, line);
            Gl(d, d.Date, new Cell(ile.AccrualAccountId, "一般过账设置 · 存货应计科目（暂估）"), -amount, $"{item.Name} 退货未开贷项（预期成本）", ile.LocationId, item.Id, line);
        }
    }

    /// Crediting a return shipment: the expected cost of the quantity credited becomes actual (the interim accounts are reversed
    /// and the inventory account is credited); the price / cost difference goes to COGS with the credit memo's 退货成本差额.
    void InvoiceReturnShipment(GlDoc d, GlLine l)
    {
        var ile = Iles[l.ShipmentIleNo - 1];
        var item = M.ItemById(ile.ItemId)!;
        var vs = Values.Where(v => v.IleNo == ile.No).ToList();
        var open = -ile.Qty + vs.Sum(v => v.InvoicedQty);
        if (l.Qty > open) throw new ArgumentException($"{ile.DocNo} 的 {item.Name} 只剩 {open:0.###} 没开贷项，不能开 {l.Qty:0.###}");
        decimal expOpen = vs.Sum(v => v.ExpectedAmount), glOpen = vs.Sum(v => v.ExpectedPostedToGl);
        var rev = l.Qty == open ? expOpen : Money.Round(expOpen * l.Qty / open);
        var revGl = l.Qty == open ? glOpen : Money.Round(glOpen * l.Qty / open);
        var acc = vs.FirstOrDefault()?.InvAccountId ?? ile.InvAccountId;
        var dca = DeferredDca(d, item);
        var ve = AddValue(d, ile, d.Date, acc, dca?.Id ?? 0, 0, false);
        ve.ExpectedAmount = -rev; ve.ExpectedPostedToGl = -revGl; ve.InvoicedQty = -l.Qty;
        if (revGl != 0)
        {
            Gl(d, d.Date, new Cell(ile.AccrualAccountId, "退货发货时的存货应计科目（暂估）"), revGl, $"{item.Name} 冲回预期成本（{ile.DocNo}）", ile.LocationId, item.Id, l);
            Gl(d, d.Date, new Cell(ile.InterimAccountId, "退货发货时的存货科目（暂估）"), -revGl, $"{item.Name} 冲回预期成本（{ile.DocNo}）", ile.LocationId, item.Id, l);
        }
        Gl(d, d.Date, new Cell(acc, InvSource(item, ile, acc)), rev, $"{item.Name} 存货（实际成本，{ile.DocNo}）", ile.LocationId, item.Id, l);
        if (dca != null) DeferredPurchase(d, item, dca, rev, ile.LocationId, l);
    }
}

// ---------- purchase documents entered in code (demo seeds, bulk loaders) ----------

public partial class PurchDraftLine
{
    /// 增值税基数 of a full-VAT line (the line amount is all VAT; the base is only reported on the VAT entry, e.g. customs' value + duty).
    public decimal? VatBaseAmount { get; set; }
}

/// A purchase document as code enters it: the header (buy-from vendor, date, location; null location = blank) and its lines.
/// Lines use LineReq: Item (with Unit, Lot / Serial / Expiry or Tracking for item tracking), Charge (+ AssignMethod, AssignTo) or
/// Account; Qty, Price (direct unit cost), VatProdPostingGroup, VatBaseAmount, Dept / Project, Variant, Bin.
public record PurchEntryReq(PurchDocType Type, string Vendor, DateTime Date, List<LineReq> Lines, string? Location = null,
    string? VendorInvoiceNo = null, string? VendorShipmentNo = null, string? VendorCrMemoNo = null, string? AppliesToDocNo = null,
    string? Dept = null, string? Project = null);

public partial class GlBook
{
    /// A new draft filled the way a user fills it: vendor (its card fills currency, payment terms, due date), dates, lines, tracking lines.
    public PurchDraft EnterDraft(PurchEntryReq r)
    {
        var d = NewDraft(r.Type);
        SetVendor(d, r.Vendor);
        d.LocationId = r.Location == null ? 0
            : (M.Locations.FirstOrDefault(x => x.Name == r.Location) ?? throw new ArgumentException($"找不到仓库：{r.Location}")).Id;
        d.OrderDate = d.DocumentDate = d.PostingDate = r.Date;
        d.ExpectedReceiptDate = r.Date;
        d.Dept = r.Dept; d.Project = r.Project;
        d.VendorInvoiceNo = r.VendorInvoiceNo ?? ""; d.VendorShipmentNo = r.VendorShipmentNo ?? ""; d.VendorCrMemoNo = r.VendorCrMemoNo ?? "";
        d.AppliesToDocNo = r.AppliesToDocNo ?? "";
        CalcDueDate(d);
        foreach (var x in r.Lines)
        {
            var l = NewDraftLine(d);
            l.Type = x.Charge != null ? PurchLineType.ChargeItem : x.Item != null ? PurchLineType.Item
                : x.Account != null ? PurchLineType.GlAccount : throw new ArgumentException("行要有商品、附加费或总账科目");
            SetLineNo(d, l, x.Charge ?? x.Item ?? x.Account!);
            if (l.Type == PurchLineType.Item && (x.Unit ?? x.Uom) is { } uom) SetLineUom(d, l, uom);
            if (x.VatProdPostingGroup != null) l.VatProd = x.VatProdPostingGroup;
            SetQuantity(d, l, x.Qty);
            l.DirectUnitCost = x.Price;
            l.Dept = x.Dept; l.Project = x.Project;
            l.VatBaseAmount = x.VatBaseAmount;
            if (!string.IsNullOrEmpty(x.Bin)) l.BinCode = x.Bin;
            if (l.Type == PurchLineType.ChargeItem)
            {
                l.AssignTo = x.AssignTo is { Count: > 0 } to ? string.Join(",", to) : "";
                l.AssignMethod = x.AssignMethod ?? "";
                continue;
            }
            if (l.Type != PurchLineType.Item) continue;
            var item = GlOps.FindItem(M, l.No);
            if (!string.IsNullOrEmpty(x.Variant)) l.VariantCode = CheckVariant(item, x.Variant, "variant");
            if (item.Tracking == TrackingCode.None || item.Type != ItemType.Inventory) continue;
            // 商品追踪行: one per lot / serial given (quantities in base units, as in BC).
            var given = x.Tracking ?? (x.Lot != null || x.Serial != null ? [new TrackReq(x.Lot, x.Serial, x.Expiry, Uom.Base(x.Qty, l.QtyPerUom))] : null);
            foreach (var g in given ?? [])
            {
                var t = NewTrackLine(d, l);
                if (g.Serial != null) SetTrackField(d, l, t, "serialNo", g.Serial, null, null);
                if (g.Lot != null) SetTrackField(d, l, t, "lotNo", g.Lot, null, null);
                if (g.Expiry != null && item.Tracking == TrackingCode.LotExpiry) SetTrackField(d, l, t, "expirationDate", null, null, g.Expiry);
                SetTrackField(d, l, t, "quantityBase", null, g.Serial != null ? 1 : g.Qty, null);
            }
        }
        return d;
    }

    /// Release the draft: with the type's approval workflow enabled, the sender sends the approval request and each approver in the
    /// chain approves (the last approval releases it, BC); otherwise 发布. The approval entries are dated on the document date.
    public void ReleaseOrApprove(PurchDraft d, string sender = "BUYER")
    {
        if (d.Status == PurchStatus.Released) return;
        if (!WorkflowEnabled(d.Type)) { Release(d); return; }
        SendApprovalRequest(d, sender, null);
        while (d.Status == PurchStatus.PendingApproval)
        {
            var e = CurrentRequest(d).First(x => x.Status == ApprovalStatus.Open);
            Approve(e.EntryNo, null, e.ApproverId, null);
        }
        var at = d.DocumentDate.AddHours(10);
        foreach (var e in CurrentRequest(d))
        {
            e.SentAt = at; e.LastModifiedAt = at.AddMinutes(30 * e.SequenceNo); e.DueDate = d.DocumentDate.AddDays(2);
        }
    }

    /// Post the draft on a date (posting and document date, due date again): option as PostDraft; extNo is the vendor's invoice /
    /// credit memo no. when invoicing (blank: one made up, unique for the vendor) or its shipment no. when only receiving.
    /// Returns the posted documents (receipt, invoice, ...).
    public List<GlDoc> PostDraftOn(PurchDraft d, DateTime date, string? option = null, string? extNo = null)
    {
        d.PostingDate = d.DocumentDate = date;
        CalcDueDate(d);
        var invoicing = d.Type is PurchDocType.Invoice or PurchDocType.CreditMemo || option is null or "" or "invoice" or "receiveAndInvoice" or "shipAndInvoice";
        var credit = d.Type is PurchDocType.CreditMemo or PurchDocType.ReturnOrder;
        if (!invoicing) { if (extNo != null) d.VendorShipmentNo = extNo; }
        else if (credit) d.VendorCrMemoNo = extNo ?? (d.VendorCrMemoNo != "" ? d.VendorCrMemoNo : MadeUpExtNo(d, GlKind.PurchaseCreditMemo, "CM"));
        else d.VendorInvoiceNo = extNo ?? (d.VendorInvoiceNo != "" ? d.VendorInvoiceNo : MadeUpExtNo(d, GlKind.PurchaseInvoice, "INV"));
        var before = Docs.Count;
        PostDraft(d, option);
        var posted = Docs.Skip(before).Where(x => x.Posted && x.Kind is GlKind.PurchaseReceipt or GlKind.PurchaseInvoice or GlKind.PurchaseCreditMemo or GlKind.ReturnShipment).ToList();
        foreach (var p in Appr.Posted.Where(p => posted.Any(x => x.No == p.PostedDocNo))) p.PostedAt = date.AddHours(16);
        return posted;
    }

    string MadeUpExtNo(PurchDraft d, GlKind kind, string prefix)
    {
        var pay = PayToOf(d);
        for (var n = 1; ; n++)
        {
            var no = $"{prefix}-{d.DocumentDate:yyyyMMdd}{(n == 1 ? "" : $"-{n}")}";
            if (!Docs.Any(x => x.Posted && x.Kind == kind && x.ContactId == pay.Id && x.ExtDocNo == no)) return no;
        }
    }

    /// An invoice or credit memo entered, released (approved) and posted in one go; returns the posted invoice / credit memo.
    /// If it cannot be posted, the draft is deleted again (nothing of it posted) and the error is thrown.
    public GlDoc PostPurchase(PurchEntryReq r, string? extNo = null)
    {
        if (r.Type is not (PurchDocType.Invoice or PurchDocType.CreditMemo)) throw new ArgumentException("PostPurchase 只过账采购发票和采购贷项通知单；订单用 EnterDraft / PostDraftOn");
        PurchDraft? d = null;
        try
        {
            d = EnterDraft(r);
            ReleaseOrApprove(d);
            return PostDraftOn(d, r.Date, null, extNo ?? (r.Type == PurchDocType.Invoice ? r.VendorInvoiceNo : r.VendorCrMemoNo)).Last();
        }
        catch (ArgumentException)
        {
            if (d != null && PurchDrafts.Contains(d)) { PurchDrafts.Remove(d); DeleteApprovalEntries(d); }
            throw;
        }
    }
}
