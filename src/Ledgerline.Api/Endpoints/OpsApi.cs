using Ledgerline.Api;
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

    public record PhysCountOut(int Id, string No, string Date, string Location, string Status, string? PostedDocument, List<PhysCountLineOut> Lines);
    public record PhysCountLineOut(int LineNo, string Item, string? Lot, string? Serial, decimal QtyCalculated, decimal QtyCounted, decimal Difference);
    public record BomOut(int Id, string Item, List<BomLineOut> Lines);
    public record BomLineOut(string Item, decimal QtyPer);
    public record AssemblyOut(int Id, string No, string Date, string Item, decimal Qty, string Location, string ConsumptionDocument, string OutputDocument, decimal Cost);
    public record PlanningOut(string Item, string Policy, decimal ReorderPoint, decimal ReorderQty, decimal MaxInventory, string? Vendor);
    public record SuggestionOut(string Item, string? Vendor, decimal OnHand, decimal OnPurchaseOrder, decimal OnSalesOrder,
        decimal ProjectedAvailable, decimal ReorderPoint, decimal SuggestedQty);
    public record OrderOut(int Id, string No, string Type, string Contact, string Date, string Location, string? Currency, string? ExternalDocumentNo,
        decimal PrepaymentPercent, string Status, List<OrderLineOut> Lines, List<string> PostedDocuments, string? Comment = null);
    public record OrderLineOut(int LineNo, string Item, decimal Qty, decimal Price, List<string>? Taxes, decimal QtyDelivered, decimal QtyInvoiced,
        decimal PrepaidGross, decimal PrepaidDeducted);
    public record PriceOut(int Id, string Type, string Item, string? Contact, string? Currency, decimal MinQty, decimal UnitPrice, string? StartDate, string? EndDate);
    public record DocRefOut(string No, string Type, string Date);
    public record CorrectOut(DocRefOut CreditMemo, DocReq NewInvoice);
    public record PrepaymentSetupOut(string? SalesAccount, string? PurchaseAccount);

    static PhysCountOut Out(GlBook gl, PhysCount c) => new(c.Id, c.No, D(c.Date), gl.M.LocName(c.LocationId),
        c.Status == PhysCountStatus.Open ? "未过账" : "已过账", c.PostedDocNo == "" ? null : c.PostedDocNo,
        c.Lines.Select(l => new PhysCountLineOut(l.LineNo, gl.M.ItemById(l.ItemId)!.Name, l.LotNo, l.SerialNo, l.QtyCalculated, l.QtyCounted, l.Difference)).ToList());

    static BomOut Out(GlBook gl, Bom b) => new(b.Id, gl.M.ItemById(b.ParentItemId)!.Name,
        b.Lines.Select(l => new BomLineOut(gl.M.ItemById(l.ItemId)!.Name, l.QtyPer)).ToList());

    static AssemblyOut Out(GlBook gl, AssemblyRecord a) => new(a.Id, a.No, D(a.Date), gl.M.ItemById(a.ItemId)!.Name, a.Qty,
        gl.M.LocName(a.LocationId), a.ConsumptionDocNo, a.OutputDocNo, a.Cost);

    static string PolicyText(ReorderPolicy p) => p == ReorderPolicy.FixedReorderQty ? "固定再订货数量" : "最大数量";

    static PlanningOut Out(GlBook gl, ItemPlanning p) => new(gl.M.ItemById(p.ItemId)!.Name, PolicyText(p.Policy), p.ReorderPoint, p.ReorderQty,
        p.MaxInventory, p.VendorId == 0 ? null : gl.M.ContactById(p.VendorId)?.Name);

    static SuggestionOut Out(GlBook gl, PlanningSuggestion s) => new(gl.M.ItemById(s.ItemId)!.Name, s.VendorId == 0 ? null : gl.M.ContactById(s.VendorId)?.Name,
        s.OnHand, s.OnPurchaseOrder, s.OnSalesOrder, s.ProjectedAvailable, s.ReorderPoint, s.SuggestedQty);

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
        api.MapGet("/phys-counts", (HttpContext http) => Do(http, Permissions.InventoryRead, gl => gl.M.PhysCounts.Select(c => Out(gl, c)).ToList()));
        api.MapGet("/phys-counts/{no}", (HttpContext http, string no) => Do(http, Permissions.InventoryRead, gl =>
            Out(gl, gl.M.PhysCounts.FirstOrDefault(c => c.No == no) ?? throw new ArgumentException($"找不到盘点单：{no}"))));
        api.MapPost("/phys-counts", (HttpContext http, PhysCountReq r) => WExempt(http, Permissions.InventoryWrite, "库存盘点", gl => Out(gl, WarehouseOps.NewCount(gl, r))));
        api.MapPut("/phys-counts/{no}/lines", (HttpContext http, string no, List<PhysCountLineReq> r) => WExempt(http, Permissions.InventoryWrite, "库存盘点", gl => Out(gl, WarehouseOps.SetCounted(gl, no, r))));
        api.MapPost("/phys-counts/{no}/post", (HttpContext http, string no) => WExempt(http, Permissions.InventoryWrite, "库存盘点", gl => Out(gl, WarehouseOps.PostCount(gl, no))));

        // 组装
        api.MapGet("/boms", (HttpContext http) => Do(http, Permissions.InventoryRead, gl => gl.M.Boms.Select(b => Out(gl, b)).ToList()));
        api.MapPut("/boms", (HttpContext http, BomReq r) => WExempt(http, Permissions.InventoryWrite, "主数据维护", gl => Out(gl, WarehouseOps.PutBom(gl.M, r))));
        api.MapGet("/assemblies", (HttpContext http) => Do(http, Permissions.InventoryRead, gl => gl.M.Assemblies.Select(a => Out(gl, a)).ToList()));
        api.MapPost("/assemblies", (HttpContext http, AssemblyReq r) => WExempt(http, Permissions.InventoryWrite, "库存组装", gl => Out(gl, WarehouseOps.Assemble(gl, r))));

        // 补货
        api.MapGet("/planning", (HttpContext http) => Do(http, Permissions.InventoryRead, gl => gl.M.Plannings.Select(p => Out(gl, p)).ToList()));
        api.MapPut("/planning", (HttpContext http, PlanningReq r) => WExempt(http, Permissions.InventoryWrite, "设置变更", gl => Out(gl, WarehouseOps.PutPlanning(gl.M, r))));
        api.MapGet("/planning/suggestions", (HttpContext http) => Do(http, Permissions.InventoryRead, gl => WarehouseOps.Suggest(gl).Select(s => Out(gl, s)).ToList()));
        api.MapPost("/planning/carry-out", (HttpContext http, DateTime date, string? location) => WExempt(http, Permissions.InventoryWrite, "补货计划", gl =>
            WarehouseOps.CarryOut(gl, date, location).Select(o => Out(gl, o)).ToList()));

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
