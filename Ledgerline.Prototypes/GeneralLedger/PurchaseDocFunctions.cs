namespace Ledgerline.Prototypes.GeneralLedger;

// The document functions of a purchase draft (PurchaseDocs.cs): 生成订单 (Make Order), 复制单据 (Copy Document) and 获取要冲销的已过账
// 单据行 (Get Posted Document Lines to Reverse).

public partial class GlBook
{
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
}
