using Ledgerline.Application.Governance;
using Ledgerline.Application.Platform;
using Ledgerline.Domain.Approval;
using Ledgerline.Domain.Platform;
using Ledgerline.Domain.GeneralLedger;
using Ledgerline.Domain.Reporting;

namespace Ledgerline.Application.Trade;

/// 购销应用层：订单、价目表、预付款科目、费用单、单据更正。每个方法先经过 BookCommandExecutor
/// （权限、锁、要过账的先过审批），写操作再记审计；返回只读数据。
public sealed class TradeApp(BookCommandExecutor exec)
{
    static string D(DateTime d) => d.ToString("yyyy-MM-dd");
    static string? D(DateTime? d) => d?.ToString("yyyy-MM-dd");

    // ---------- 订单 ----------

    public IReadOnlyList<OrderView> Orders(Caller c, string? type) =>
        exec.Read(c, Permissions.TradeRead, gl =>
            gl.M.Orders.Where(o => type == null || o.Side == OrderText.ParseSide(type)).Select(o => TradeViews.Order(gl, o)).ToList());

    public OrderView Order(Caller c, string no) =>
        exec.Read(c, Permissions.TradeRead, gl => TradeViews.Order(gl, OrderOps.Order(gl.M, no)));

    public OrderView NewOrder(Caller c, OrderReq r) =>
        exec.Write(c, Permissions.TradeWrite, ApprovalRequirement.Exempt("订单草稿"), AuditAction.TradeOrderCreated,
            gl => TradeViews.Order(gl, OrderOps.NewOrder(gl, r)), v => v.No);

    public DocRefView Receive(Caller c, string no, OrderPostReq r) =>
        exec.Write(c, Permissions.TradeWrite, ApprovalRequirement.Check(gl => ReceiveApproval(gl, no, r)), AuditAction.TradeOrderReceived,
            gl => Ref(OrderOps.Receive(gl, no, r)), v => $"{no} → {v.No}");

    public DocRefView Ship(Caller c, string no, OrderPostReq r) =>
        exec.Write(c, Permissions.TradeWrite, ApprovalRequirement.Check(gl => ShipApproval(gl, no, r)), AuditAction.TradeOrderShipped,
            gl => Ref(OrderOps.ShipSales(gl, no, r)), v => $"{no} → {v.No}");

    public DocRefView InvoiceShipment(Caller c, string no, OrderPostReq r) =>
        exec.Write(c, Permissions.TradeWrite, ApprovalRequirement.Check(gl => InvoiceApproval(gl, no, r)), AuditAction.TradeOrderShipmentInvoiced,
            gl => Ref(OrderOps.InvoiceSales(gl, no, r)), v => $"{no} → {v.No}");

    public DocRefView Invoice(Caller c, string no, OrderPostReq r) =>
        exec.Write(c, Permissions.TradeWrite, ApprovalRequirement.Check(gl => InvoiceApproval(gl, no, r)), AuditAction.TradeOrderInvoiced,
            gl => Ref(OrderOps.Order(gl.M, no).Side == OrderSide.Sales ? OrderOps.ShipAndInvoice(gl, no, r) : OrderOps.InvoicePurchase(gl, no, r)),
            v => $"{no} → {v.No}");

    public DocRefView PrepaymentInvoice(Caller c, string no, PrepaymentInvoiceReq r) =>
        exec.Write(c, Permissions.TradeWrite, ApprovalRequirement.Check(gl => PrepaymentApproval(gl, no, r)), AuditAction.TradeOrderPrepaymentInvoiced,
            gl => Ref(gl.PostPrepaymentInvoice(no, r)), v => $"{no} → {v.No}");

    public DocRefView UndoReceipt(Caller c, string no, CancelReq? r) =>
        exec.Write(c, Permissions.TradeWrite, ApprovalRequirement.Exempt("凭证冲销"), AuditAction.TradeReceiptUndone,
            gl => Ref(OrderOps.UndoReceipt(gl, no, r)), v => $"{no} → {v.No}");

    public DocRefView UndoReceiptLines(Caller c, string no, UndoLinesReq? r) =>
        exec.Write(c, Permissions.TradeWrite, ApprovalRequirement.Exempt("凭证冲销"), AuditAction.TradeReceiptLinesUndone,
            gl => Ref(OrderOps.UndoReceiptLines(gl, no, r)), v => $"{no} → {v.No}");

    public DocRefView UndoShipment(Caller c, string no, UndoLinesReq? r) =>
        exec.Write(c, Permissions.TradeWrite, ApprovalRequirement.Exempt("凭证冲销"), AuditAction.TradeShipmentUndone,
            gl => Ref(OrderOps.UndoShipment(gl, no, r)), v => $"{no} → {v.No}");

    public DocRefView PartialReturn(Caller c, string no, PartialReturnReq r) =>
        exec.Write(c, Permissions.GlPost, ApprovalRequirement.Exempt("凭证冲销"), AuditAction.TradeDocumentPartiallyReturned,
            gl => Ref(GlOps.PartialCreditMemo(gl, no, r)), v => $"{no} → {v.No}");

    // ---------- 价目表 ----------

    public IReadOnlyList<PriceView> Prices(Caller c, string? type, string? item) =>
        exec.Read(c, Permissions.TradeRead, gl => gl.M.PriceLines
            .Where(p => (type == null || p.Side == OrderText.ParseSide(type)) && (item == null || p.ItemId == GlOps.FindItem(gl.M, item).Id))
            .Select(p => Price(gl, p)).ToList());

    /// 价格表页（界面只读）：价格行、往来方（按名称排）、币种、用到的商品（按系统号）。
    public PriceListPageData PriceListPage(Caller c) =>
        exec.Read(c, Permissions.TradeRead, gl => new PriceListPageData(gl.M.PriceLines.ToList(), gl.M.Contacts.OrderBy(x => x.Name).ToList(),
            gl.M.Currencies.ToList(), gl.M.Items.ToDictionary(i => (int)i.Id)));

    public PriceView AddPrice(Caller c, PriceLineReq r) =>
        exec.Write(c, Permissions.TradeWrite, ApprovalRequirement.Exempt("主数据维护"), AuditAction.TradePriceCreated,
            gl => Price(gl, OrderOps.AddPrice(gl.M, r)), v => $"#{v.Id} {v.Item}");

    public PriceView SetPrice(Caller c, int id, PriceLineReq r) =>
        exec.Write(c, Permissions.TradeWrite, ApprovalRequirement.Exempt("主数据维护"), AuditAction.TradePriceSaved,
            gl => Price(gl, OrderOps.SetPrice(gl.M, id, r)), v => $"#{v.Id} {v.Item}");

    public DeletedView<int> DeletePrice(Caller c, int id) =>
        exec.Write(c, Permissions.TradeWrite, ApprovalRequirement.Exempt("主数据维护"), AuditAction.TradePriceDeleted, gl =>
        {
            OrderOps.DeletePrice(gl.M, id);
            return new DeletedView<int>(id);
        }, v => $"#{v.Deleted}");

    // ---------- 预付款科目 ----------

    public PrepaymentSetupView PrepaymentAccounts(Caller c) => exec.Read(c, Permissions.SettingsRead, Prep);

    public PrepaymentSetupView SetPrepaymentAccounts(Caller c, PrepaymentSetupReq r) =>
        exec.Write(c, Permissions.SettingsManage, ApprovalRequirement.Exempt("设置变更"), AuditAction.TradePrepaymentAccountsChanged, gl =>
        {
            gl.SetPrepaymentAccounts(r);
            return Prep(gl);
        });

    // ---------- 费用单、取消、更正、更新单据 ----------

    public DocRefView PostBill(Caller c, BillReq r) =>
        exec.Write(c, IsCustomerSide(r.Side) ? Permissions.ArWrite : Permissions.ApWrite, ApprovalRequirement.Check(gl => BillApproval(gl, r)),
            AuditAction.TradeBillPosted, gl => Ref(gl.PostBill(r)), v => v.No);

    public DocRefView CancelBill(Caller c, string no, CancelReq? r) =>
        exec.Write(c, Permissions.GlReverse, ApprovalRequirement.Exempt("凭证冲销"), AuditAction.TradeBillCancelled,
            gl => Ref(gl.CancelBill(no, r)), v => $"{no} → {v.No}");

    public CorrectView Correct(Caller c, string no, CancelReq? r) =>
        exec.Write(c, Permissions.GlReverse, ApprovalRequirement.Exempt("凭证冲销"), AuditAction.TradeDocumentCorrected, gl =>
        {
            var (cm, draft) = BillOps.Correct(gl, no, r);
            return new CorrectView(Ref(cm), draft);
        }, v => $"{no} → {v.CreditMemo.No}");

    public DocRefView UpdateDocument(Caller c, string no, UpdateDocReq r) =>
        exec.Write(c, Permissions.GlPost, ApprovalRequirement.Exempt("单据元信息维护"), AuditAction.TradeDocumentUpdated,
            gl => Ref(gl.UpdateDocument(no, r)), v => v.No);

    // ---------- 审批金额（过账前算） ----------

    static bool IsCustomerSide(string? side) =>
        string.Equals(side, "customer", StringComparison.OrdinalIgnoreCase) || side == "客户";

    static decimal LinesAmount(TradeOrder o, List<OrderQtyReq>? given, Func<OrderLine, decimal> openQty)
    {
        if (given == null)
            return o.Lines.Sum(l => Math.Max(0m, openQty(l)) * l.Price);
        decimal total = 0m;
        foreach (var g in given)
        {
            if (g.Qty <= 0) continue;
            var l = o.Lines.FirstOrDefault(x => x.LineNo == g.LineNo);
            if (l != null) total += g.Qty * l.Price;
        }
        return total;
    }

    static string Currency(GlBook gl, TradeOrder o) => string.IsNullOrWhiteSpace(o.Currency) ? gl.M.Company.Currency : o.Currency;

    static PostingApprovalCheck ShipApproval(GlBook gl, string no, OrderPostReq r)
    {
        var o = OrderOps.Order(gl.M, no);
        return new PostingApprovalCheck(ApprovalDocType.SalesOrder, no, LinesAmount(o, r.Lines, l => l.Qty - l.QtyDelivered), Currency(gl, o));
    }

    static PostingApprovalCheck ReceiveApproval(GlBook gl, string no, OrderPostReq r)
    {
        var o = OrderOps.Order(gl.M, no);
        return new PostingApprovalCheck(ApprovalDocType.PurchaseOrder, no, LinesAmount(o, r.Lines, l => l.Qty - l.QtyDelivered), Currency(gl, o));
    }

    static PostingApprovalCheck InvoiceApproval(GlBook gl, string no, OrderPostReq r)
    {
        var o = OrderOps.Order(gl.M, no);
        var docType = o.Side == OrderSide.Sales ? ApprovalDocType.SalesInvoice : ApprovalDocType.PurchaseInvoice;
        var amount = o.Side == OrderSide.Sales
            ? LinesAmount(o, r.Lines, l => l.Qty - l.QtyInvoiced)
            : LinesAmount(o, r.Lines, l => l.QtyDelivered - l.QtyInvoiced);
        return new PostingApprovalCheck(docType, no, amount, Currency(gl, o));
    }

    static PostingApprovalCheck PrepaymentApproval(GlBook gl, string no, PrepaymentInvoiceReq r)
    {
        var o = OrderOps.Order(gl.M, no);
        var pct = r.Percent ?? o.PrepaymentPct;
        var amount = o.Lines.Sum(l => l.Qty * l.Price) * pct / 100m;
        var docType = o.Side == OrderSide.Sales ? ApprovalDocType.SalesInvoice : ApprovalDocType.PurchaseInvoice;
        return new PostingApprovalCheck(docType, r.ExternalDocNo ?? no, amount, Currency(gl, o));
    }

    static PostingApprovalCheck BillApproval(GlBook gl, BillReq r)
    {
        var side = CvText.ParseSide(r.Side);
        var docType = side == CvSide.Customer ? ApprovalDocType.SalesInvoice : ApprovalDocType.PurchaseInvoice;
        var amount = (r.Lines ?? []).Sum(l => l.Amount);
        var currency = string.IsNullOrWhiteSpace(r.CurrencyCode) ? gl.M.Company.Currency : r.CurrencyCode;
        return new PostingApprovalCheck(docType, r.ExternalDocNo ?? "", amount, currency);
    }

    // ---------- 抄数据（只在锁里调用） ----------

    internal static DocRefView Ref(GlDoc d) => new(d.No, d.Kind == GlKind.Journal && d.Origin != "" ? d.Origin : d.Kind.Text(), D(d.Date));

    static PriceView Price(GlBook gl, PriceLine p) => new(p.Id, p.Side == OrderSide.Sales ? "销售" : "采购", gl.M.ItemById(p.ItemId)!.Name,
        p.ContactId == 0 ? null : gl.M.ContactById(p.ContactId)?.Name, p.Currency == "" ? null : p.Currency, p.MinQty, p.UnitPrice, D(p.StartDate), D(p.EndDate));

    static PrepaymentSetupView Prep(GlBook gl) => new(
        gl.M.Prepayment.SalesPrepaymentAccountId == 0 ? null : gl.M.Code(gl.M.Prepayment.SalesPrepaymentAccountId),
        gl.M.Prepayment.PurchasePrepaymentAccountId == 0 ? null : gl.M.Code(gl.M.Prepayment.PurchasePrepaymentAccountId));
}
