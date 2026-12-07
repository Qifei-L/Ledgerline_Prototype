using Ledgerline.Api;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
namespace Ledgerline.Prototypes.GeneralLedger;

/// Warehouse (physical count, assembly, replenishment), orders, price lists, prepayments, bills and Update Document.
public static class OpsApi
{
    static IResult Do(GlBook gl, Func<object> f) => ApiExecutor.Read(gl, f);
    static IResult W(GlBook gl, Func<object> f) => ApiExecutor.Write(gl, f);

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
        decimal PrepaymentPercent, string Status, List<OrderLineOut> Lines, List<string> PostedDocuments);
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
        o.PostedDocs);

    static PriceOut Out(GlBook gl, PriceLine p) => new(p.Id, p.Side == OrderSide.Sales ? "销售" : "采购", gl.M.ItemById(p.ItemId)!.Name,
        p.ContactId == 0 ? null : gl.M.ContactById(p.ContactId)?.Name, p.Currency == "" ? null : p.Currency, p.MinQty, p.UnitPrice, D(p.StartDate), D(p.EndDate));

    static DocRefOut Ref(GlDoc d) => new(d.No, d.Kind == GlKind.Journal && d.Origin != "" ? d.Origin : d.Kind.Text(), D(d.Date));

    public static void MapOpsApi(this WebApplication app)
    {
        var api = app.MapGroup("/api");

        // 实物盘点
        api.MapGet("/phys-counts", (GlBook gl) => Do(gl, () => gl.M.PhysCounts.Select(c => Out(gl, c)).ToList()));
        api.MapGet("/phys-counts/{no}", (GlBook gl, string no) => Do(gl, () =>
            Out(gl, gl.M.PhysCounts.FirstOrDefault(c => c.No == no) ?? throw new ArgumentException($"找不到盘点单：{no}"))));
        api.MapPost("/phys-counts", (GlBook gl, PhysCountReq r) => W(gl, () => Out(gl, WarehouseOps.NewCount(gl, r))));
        api.MapPut("/phys-counts/{no}/lines", (GlBook gl, string no, List<PhysCountLineReq> r) => W(gl, () => Out(gl, WarehouseOps.SetCounted(gl, no, r))));
        api.MapPost("/phys-counts/{no}/post", (GlBook gl, string no) => W(gl, () => Out(gl, WarehouseOps.PostCount(gl, no))));

        // 组装
        api.MapGet("/boms", (GlBook gl) => Do(gl, () => gl.M.Boms.Select(b => Out(gl, b)).ToList()));
        api.MapPut("/boms", (GlBook gl, BomReq r) => W(gl, () => Out(gl, WarehouseOps.PutBom(gl.M, r))));
        api.MapGet("/assemblies", (GlBook gl) => Do(gl, () => gl.M.Assemblies.Select(a => Out(gl, a)).ToList()));
        api.MapPost("/assemblies", (GlBook gl, AssemblyReq r) => W(gl, () => Out(gl, WarehouseOps.Assemble(gl, r))));

        // 补货
        api.MapGet("/planning", (GlBook gl) => Do(gl, () => gl.M.Plannings.Select(p => Out(gl, p)).ToList()));
        api.MapPut("/planning", (GlBook gl, PlanningReq r) => W(gl, () => Out(gl, WarehouseOps.PutPlanning(gl.M, r))));
        api.MapGet("/planning/suggestions", (GlBook gl) => Do(gl, () => WarehouseOps.Suggest(gl).Select(s => Out(gl, s)).ToList()));
        api.MapPost("/planning/carry-out", (GlBook gl, DateTime date, string? location) => W(gl, () =>
            WarehouseOps.CarryOut(gl, date, location).Select(o => Out(gl, o)).ToList()));

        // 订单
        api.MapGet("/orders", (GlBook gl, string? type) => Do(gl, () =>
            gl.M.Orders.Where(o => type == null || o.Side == OrderText.ParseSide(type)).Select(o => Out(gl, o)).ToList()));
        api.MapGet("/orders/{no}", (GlBook gl, string no) => Do(gl, () => Out(gl, OrderOps.Order(gl.M, no))));
        api.MapPost("/orders", (GlBook gl, OrderReq r) => W(gl, () => Out(gl, OrderOps.NewOrder(gl, r))));
        api.MapPost("/orders/{no}/receive", (GlBook gl, string no, OrderPostReq r) => W(gl, () => Ref(OrderOps.Receive(gl, no, r))));
        api.MapPost("/orders/{no}/invoice", (GlBook gl, string no, OrderPostReq r) => W(gl, () =>
            Ref(OrderOps.Order(gl.M, no).Side == OrderSide.Sales ? OrderOps.ShipAndInvoice(gl, no, r) : OrderOps.InvoicePurchase(gl, no, r))));
        api.MapPost("/orders/{no}/prepayment-invoice", (GlBook gl, string no, PrepaymentInvoiceReq r) => W(gl, () => Ref(gl.PostPrepaymentInvoice(no, r))));

        // 价目表
        api.MapGet("/price-lines", (GlBook gl, string? type, string? item) => Do(gl, () => gl.M.PriceLines
            .Where(p => (type == null || p.Side == OrderText.ParseSide(type)) && (item == null || p.ItemId == GlOps.FindItem(gl.M, item).Id))
            .Select(p => Out(gl, p)).ToList()));
        api.MapPost("/price-lines", (GlBook gl, PriceLineReq r) => W(gl, () => Out(gl, OrderOps.AddPrice(gl.M, r))));
        api.MapDelete("/price-lines/{id:int}", (GlBook gl, int id) => W(gl, () => { OrderOps.DeletePrice(gl.M, id); return new { deleted = id }; }));

        // 预付款科目
        api.MapGet("/setup/prepayment-accounts", (GlBook gl) => Do(gl, () => PrepOut(gl)));
        api.MapPut("/setup/prepayment-accounts", (GlBook gl, PrepaymentSetupReq r) => W(gl, () => { gl.SetPrepaymentAccounts(r); return PrepOut(gl); }));

        // 费用单、取消、更正、更新单据
        api.MapPost("/bills", (GlBook gl, BillReq r) => W(gl, () => Ref(gl.PostBill(r))));
        api.MapPost("/bills/{no}/cancel", (GlBook gl, string no, CancelReq? r) => W(gl, () => Ref(gl.CancelBill(no, r))));
        api.MapPost("/documents/{no}/correct", (GlBook gl, string no, CancelReq? r) => W(gl, () =>
        {
            var (cm, draft) = BillOps.Correct(gl, no, r);
            return new CorrectOut(Ref(cm), draft);
        }));
        api.MapPut("/documents/{no}/update", (GlBook gl, string no, UpdateDocReq r) => W(gl, () => Ref(gl.UpdateDocument(no, r))));
    }

    static PrepaymentSetupOut PrepOut(GlBook gl) => new(
        gl.M.Prepayment.SalesPrepaymentAccountId == 0 ? null : gl.M.Code(gl.M.Prepayment.SalesPrepaymentAccountId),
        gl.M.Prepayment.PurchasePrepaymentAccountId == 0 ? null : gl.M.Code(gl.M.Prepayment.PurchasePrepaymentAccountId));
}
