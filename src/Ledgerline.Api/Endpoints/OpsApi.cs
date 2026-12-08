using Ledgerline.Api;
using Ledgerline.Application.Inventory;
using Ledgerline.Application.Platform;
using Ledgerline.Domain.Approval;
using Ledgerline.Domain.Platform;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
namespace Ledgerline.Prototypes.GeneralLedger;

/// Warehouse (physical count, assembly, replenishment), orders, price lists, prepayments, bills and Update Document.
public static class OpsApi
{
    static IResult Do(HttpContext http, string perm, Func<GlBook, object?> f) => ApiExecutor.Read(http, perm, f);
    static IResult W(HttpContext http, string perm, Func<GlBook, PostingApprovalCheck?> approval, Func<GlBook, object?> f) =>
        ApiExecutor.Write(http, perm, ApprovalRequirement.Check(approval), f);
    static IResult WExempt(HttpContext http, string perm, string reason, Func<GlBook, object?> f) =>
        ApiExecutor.Write(http, perm, ApprovalRequirement.Exempt(reason), f);

    static bool IsCustomerSide(string? side) =>
        string.Equals(side, "customer", StringComparison.OrdinalIgnoreCase) || side == "客户";

    static decimal OrderLinesAmount(TradeOrder o, List<OrderQtyReq>? given, Func<OrderLine, decimal> openQty)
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

    static PostingApprovalCheck OrderShipApproval(GlBook gl, string no, OrderPostReq r)
    {
        var o = OrderOps.Order(gl.M, no);
        var amount = OrderLinesAmount(o, r.Lines, l => l.Qty - l.QtyDelivered);
        var currency = string.IsNullOrWhiteSpace(o.Currency) ? gl.M.Company.Currency : o.Currency;
        return new PostingApprovalCheck(ApprovalDocType.SalesOrder, no, amount, currency);
    }

    static PostingApprovalCheck OrderPrepaymentApproval(GlBook gl, string no, PrepaymentInvoiceReq r)
    {
        var o = OrderOps.Order(gl.M, no);
        var pct = r.Percent ?? o.PrepaymentPct;
        var amount = o.Lines.Sum(l => l.Qty * l.Price) * pct / 100m;
        var docType = o.Side == OrderSide.Sales ? ApprovalDocType.SalesInvoice : ApprovalDocType.PurchaseInvoice;
        var currency = string.IsNullOrWhiteSpace(o.Currency) ? gl.M.Company.Currency : o.Currency;
        return new PostingApprovalCheck(docType, r.ExternalDocNo ?? no, amount, currency);
    }

    static PostingApprovalCheck OrderReceiveApproval(GlBook gl, string no, OrderPostReq r)
    {
        var o = OrderOps.Order(gl.M, no);
        var amount = OrderLinesAmount(o, r.Lines, l => l.Qty - l.QtyDelivered);
        var currency = string.IsNullOrWhiteSpace(o.Currency) ? gl.M.Company.Currency : o.Currency;
        return new PostingApprovalCheck(ApprovalDocType.PurchaseOrder, no, amount, currency);
    }

    static PostingApprovalCheck OrderInvoiceApproval(GlBook gl, string no, OrderPostReq r)
    {
        var o = OrderOps.Order(gl.M, no);
        var docType = o.Side == OrderSide.Sales ? ApprovalDocType.SalesInvoice : ApprovalDocType.PurchaseInvoice;
        var amount = o.Side == OrderSide.Sales
            ? OrderLinesAmount(o, r.Lines, l => l.Qty - l.QtyInvoiced)
            : OrderLinesAmount(o, r.Lines, l => l.QtyDelivered - l.QtyInvoiced);
        var currency = string.IsNullOrWhiteSpace(o.Currency) ? gl.M.Company.Currency : o.Currency;
        return new PostingApprovalCheck(docType, no, amount, currency);
    }

    static PostingApprovalCheck BillApproval(GlBook gl, BillReq r)
    {
        var side = CvText.ParseSide(r.Side);
        var docType = side == CvSide.Customer ? ApprovalDocType.SalesInvoice : ApprovalDocType.PurchaseInvoice;
        var amount = (r.Lines ?? []).Sum(l => l.Amount);
        var currency = string.IsNullOrWhiteSpace(r.CurrencyCode) ? gl.M.Company.Currency : r.CurrencyCode;
        return new PostingApprovalCheck(docType, r.ExternalDocNo ?? "", amount, currency);
    }

    static string D(DateTime d) => d.ToString("yyyy-MM-dd");
    static string? D(DateTime? d) => d?.ToString("yyyy-MM-dd");

    public record OrderOut(int Id, string No, string Type, string Contact, string Date, string Location, string? Currency, string? ExternalDocumentNo,
        decimal PrepaymentPercent, string Status, List<OrderLineOut> Lines, List<string> PostedDocuments, string? Comment = null);
    public record OrderLineOut(int LineNo, string Item, decimal Qty, decimal Price, List<string>? Taxes, decimal QtyDelivered, decimal QtyInvoiced,
        decimal PrepaidGross, decimal PrepaidDeducted);
    public record PriceOut(int Id, string Type, string Item, string? Contact, string? Currency, decimal MinQty, decimal UnitPrice, string? StartDate, string? EndDate);
    public record DocRefOut(string No, string Type, string Date);
    public record CorrectOut(DocRefOut CreditMemo, DocReq NewInvoice);
    public record PrepaymentSetupOut(string? SalesAccount, string? PurchaseAccount);

    static OrderOut Out(GlBook gl, TradeOrder o) => new(o.Id, o.No, o.Side.Text(), gl.M.ContactById(o.ContactId)!.Name, D(o.Date), gl.M.LocName(o.LocationId),
        o.Currency == "" ? null : o.Currency, o.ExtDocNo == "" ? null : o.ExtDocNo, o.PrepaymentPct, o.Status.Text(),
        o.Lines.Select(l => new OrderLineOut(l.LineNo, gl.M.ItemById(l.ItemId)!.Name, l.Qty, l.Price,
            l.TaxIds?.Select(id => gl.M.Tax(id)!.Code).ToList(), l.QtyDelivered, l.QtyInvoiced, l.PrepaidGross, l.PrepaidDeducted)).ToList(),
        o.PostedDocs, o.Comment == "" ? null : o.Comment);

    static PriceOut Out(GlBook gl, PriceLine p) => new(p.Id, p.Side == OrderSide.Sales ? "销售" : "采购", gl.M.ItemById(p.ItemId)!.Name,
        p.ContactId == 0 ? null : gl.M.ContactById(p.ContactId)?.Name, p.Currency == "" ? null : p.Currency, p.MinQty, p.UnitPrice, D(p.StartDate), D(p.EndDate));

    static DocRefOut Ref(GlDoc d) => new(d.No, d.Kind == GlKind.Journal && d.Origin != "" ? d.Origin : d.Kind.Text(), D(d.Date));

    public static void MapOpsApi(this WebApplication app)
    {
        var api = app.MapGroup("/api");

        // 实物盘点
        api.MapGet("/phys-counts", (HttpContext http, InventoryApp inv) => ApiExecutor.App(http, c => inv.PhysCounts(c)));
        api.MapGet("/phys-counts/{no}", (HttpContext http, string no, InventoryApp inv) => ApiExecutor.App(http, c => inv.PhysCount(c, no)));
        api.MapPost("/phys-counts", (HttpContext http, PhysCountReq r, InventoryApp inv) => ApiExecutor.App(http, c => inv.NewPhysCount(c, r)));
        api.MapPut("/phys-counts/{no}/lines", (HttpContext http, string no, List<PhysCountLineReq> r, InventoryApp inv) => ApiExecutor.App(http, c => inv.SetPhysCountLines(c, no, r)));
        api.MapDelete("/phys-counts/{no}", (HttpContext http, string no, InventoryApp inv) => ApiExecutor.App(http, c => inv.DeletePhysCount(c, no)));
        api.MapPost("/phys-counts/{no}/post", (HttpContext http, string no, InventoryApp inv) => ApiExecutor.App(http, c => inv.PostPhysCount(c, no)));

        // 组装
        api.MapGet("/boms", (HttpContext http, InventoryApp inv) => ApiExecutor.App(http, c => inv.Boms(c)));
        api.MapPut("/boms", (HttpContext http, BomReq r, InventoryApp inv) => ApiExecutor.App(http, c => inv.PutBom(c, r)));
        api.MapDelete("/boms/{id:int}", (HttpContext http, int id, InventoryApp inv) => ApiExecutor.App(http, c => inv.DeleteBom(c, id)));
        api.MapGet("/assemblies", (HttpContext http, InventoryApp inv) => ApiExecutor.App(http, c => inv.Assemblies(c)));
        api.MapPost("/assemblies", (HttpContext http, AssemblyReq r, InventoryApp inv) => ApiExecutor.App(http, c => inv.Assemble(c, r)));

        // 补货
        api.MapGet("/planning", (HttpContext http, InventoryApp inv) => ApiExecutor.App(http, c => inv.Plannings(c)));
        api.MapPut("/planning", (HttpContext http, PlanningReq r, InventoryApp inv) => ApiExecutor.App(http, c => inv.PutPlanning(c, r)));
        api.MapDelete("/planning/{item}", (HttpContext http, string item, InventoryApp inv) => ApiExecutor.App(http, c => inv.DeletePlanning(c, item)));
        api.MapGet("/planning/suggestions", (HttpContext http, InventoryApp inv) => ApiExecutor.App(http, c => inv.PlanningSuggestions(c)));
        api.MapPost("/planning/carry-out", (HttpContext http, DateTime date, string? location, InventoryApp inv) => ApiExecutor.App(http, c => inv.CarryOutPlanning(c, date, location)));

        // 订单
        api.MapGet("/orders", (HttpContext http, string? type) => Do(http, Permissions.TradeRead, gl =>
            gl.M.Orders.Where(o => type == null || o.Side == OrderText.ParseSide(type)).Select(o => Out(gl, o)).ToList()));
        api.MapGet("/orders/{no}", (HttpContext http, string no) => Do(http, Permissions.TradeRead, gl => Out(gl, OrderOps.Order(gl.M, no))));
        api.MapPost("/orders", (HttpContext http, OrderReq r) => WExempt(http, Permissions.TradeWrite, "订单草稿", gl => Out(gl, OrderOps.NewOrder(gl, r))));
        api.MapPost("/orders/{no}/receive", (HttpContext http, string no, OrderPostReq r) => W(http, Permissions.TradeWrite,
            gl => OrderReceiveApproval(gl, no, r),
            gl => Ref(OrderOps.Receive(gl, no, r))));
        api.MapPost("/orders/{no}/ship", (HttpContext http, string no, OrderPostReq r) => W(http, Permissions.TradeWrite,
            gl => OrderShipApproval(gl, no, r),
            gl => Ref(OrderOps.ShipSales(gl, no, r))));
        api.MapPost("/orders/{no}/invoice-shipment", (HttpContext http, string no, OrderPostReq r) => W(http, Permissions.TradeWrite,
            gl => OrderInvoiceApproval(gl, no, r),
            gl => Ref(OrderOps.InvoiceSales(gl, no, r))));
        api.MapPost("/receipts/{no}/undo", (HttpContext http, string no, CancelReq? r) => WExempt(http, Permissions.TradeWrite, "凭证冲销", gl => Ref(OrderOps.UndoReceipt(gl, no, r))));
        api.MapPost("/receipts/{no}/undo-lines", (HttpContext http, string no, UndoLinesReq? r) => WExempt(http, Permissions.TradeWrite, "凭证冲销", gl => Ref(OrderOps.UndoReceiptLines(gl, no, r))));
        api.MapPost("/shipments/{no}/undo", (HttpContext http, string no, UndoLinesReq? r) => WExempt(http, Permissions.TradeWrite, "凭证冲销", gl => Ref(OrderOps.UndoShipment(gl, no, r))));
        api.MapPost("/orders/{no}/invoice", (HttpContext http, string no, OrderPostReq r) => W(http, Permissions.TradeWrite,
            gl => OrderInvoiceApproval(gl, no, r),
            gl => Ref(OrderOps.Order(gl.M, no).Side == OrderSide.Sales ? OrderOps.ShipAndInvoice(gl, no, r) : OrderOps.InvoicePurchase(gl, no, r))));
        api.MapPost("/orders/{no}/prepayment-invoice", (HttpContext http, string no, PrepaymentInvoiceReq r) => W(http, Permissions.TradeWrite,
            gl => OrderPrepaymentApproval(gl, no, r),
            gl => Ref(gl.PostPrepaymentInvoice(no, r))));
        api.MapPost("/documents/{no}/partial-return", (HttpContext http, string no, PartialReturnReq r) => WExempt(http, Permissions.GlPost, "凭证冲销", gl => Ref(GlOps.PartialCreditMemo(gl, no, r))));

        // 价目表
        api.MapGet("/price-lines", (HttpContext http, string? type, string? item) => Do(http, Permissions.TradeRead, gl => gl.M.PriceLines
            .Where(p => (type == null || p.Side == OrderText.ParseSide(type)) && (item == null || p.ItemId == GlOps.FindItem(gl.M, item).Id))
            .Select(p => Out(gl, p)).ToList()));
        api.MapPost("/price-lines", (HttpContext http, PriceLineReq r) => WExempt(http, Permissions.TradeWrite, "主数据维护", gl => Out(gl, OrderOps.AddPrice(gl.M, r))));
        api.MapPut("/price-lines/{id:int}", (HttpContext http, int id, PriceLineReq r) => WExempt(http, Permissions.TradeWrite, "主数据维护", gl => Out(gl, OrderOps.SetPrice(gl.M, id, r))));
        api.MapDelete("/price-lines/{id:int}", (HttpContext http, int id) => WExempt(http, Permissions.TradeWrite, "主数据维护", gl => { OrderOps.DeletePrice(gl.M, id); return new { deleted = id }; }));

        // 预付款科目
        api.MapGet("/setup/prepayment-accounts", (HttpContext http) => Do(http, Permissions.SettingsRead, gl => PrepOut(gl)));
        api.MapPut("/setup/prepayment-accounts", (HttpContext http, PrepaymentSetupReq r) => WExempt(http, Permissions.SettingsManage, "设置变更", gl => { gl.SetPrepaymentAccounts(r); return PrepOut(gl); }));

        // 费用单、取消、更正、更新单据
        api.MapPost("/bills", (HttpContext http, BillReq r) => W(http, IsCustomerSide(r.Side) ? Permissions.ArWrite : Permissions.ApWrite,
            gl => BillApproval(gl, r),
            gl => Ref(gl.PostBill(r))));
        api.MapPost("/bills/{no}/cancel", (HttpContext http, string no, CancelReq? r) => WExempt(http, Permissions.GlReverse, "凭证冲销", gl => Ref(gl.CancelBill(no, r))));
        api.MapPost("/documents/{no}/correct", (HttpContext http, string no, CancelReq? r) => WExempt(http, Permissions.GlReverse, "凭证冲销", gl =>
        {
            var (cm, draft) = BillOps.Correct(gl, no, r);
            return new CorrectOut(Ref(cm), draft);
        }));
        api.MapPut("/documents/{no}/update", (HttpContext http, string no, UpdateDocReq r) => WExempt(http, Permissions.GlPost, "单据元信息维护", gl => Ref(gl.UpdateDocument(no, r))));
    }

    static PrepaymentSetupOut PrepOut(GlBook gl) => new(
        gl.M.Prepayment.SalesPrepaymentAccountId == 0 ? null : gl.M.Code(gl.M.Prepayment.SalesPrepaymentAccountId),
        gl.M.Prepayment.PurchasePrepaymentAccountId == 0 ? null : gl.M.Code(gl.M.Prepayment.PurchasePrepaymentAccountId));
}
