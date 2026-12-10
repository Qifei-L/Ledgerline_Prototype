using Ledgerline.Application.Manufacturing;
using Ledgerline.Application.Service;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace Ledgerline.Api.Endpoints;

/// Minimal APIs for Manufacturing (BOMs, Work Centers, Routings, Standard Cost Rollup, MRP,
/// Production Orders, Shopfloor Reporting, Subcontracting) and After-Sales Service Management
/// (Service Items & Warranty, Loaners, Service Contracts & Deferrals, Service Orders & SLA).
/// Only forwards: permissions, lock, saving and audit are all done in the service through the unified entry.
public static class MfgAndServiceApi
{
    public static void MapMfgAndServiceApi(this WebApplication app)
    {
        // ============================================================
        // 1. Manufacturing (/api/books/{bookId:int}/mfg)
        // ============================================================
        var mfg = app.MapGroup("/api/books/{bookId:int}/mfg");

        // ---------- Production BOMs ----------

        mfg.MapGet("/boms", (HttpContext http, ManufacturingService svc, string? code, string? parentItemCode) =>
            ApiExecutor.App(http, c => svc.ListBoms(c, code, parentItemCode)));

        mfg.MapPost("/boms", (HttpContext http, ManufacturingService svc, CreateBomReq req) =>
            ApiExecutor.App(http, c => svc.CreateBom(c, req), StatusCodes.Status201Created));

        mfg.MapPut("/boms/{id:int}", (HttpContext http, ManufacturingService svc, int id, UpdateBomReq req) =>
            ApiExecutor.App(http, c => svc.UpdateBom(c, id, req)));

        mfg.MapPost("/boms/{id:int}/certify", (HttpContext http, ManufacturingService svc, int id) =>
            ApiExecutor.App(http, c => svc.CertifyBom(c, id)));

        mfg.MapPost("/boms/{id:int}/close", (HttpContext http, ManufacturingService svc, int id) =>
            ApiExecutor.App(http, c => svc.CloseBom(c, id)));

        // ---------- Work Centers ----------

        mfg.MapGet("/work-centers", (HttpContext http, ManufacturingService svc) =>
            ApiExecutor.App(http, c => svc.ListWorkCenters(c)));

        mfg.MapPost("/work-centers", (HttpContext http, ManufacturingService svc, CreateWorkCenterReq req) =>
            ApiExecutor.App(http, c => svc.CreateWorkCenter(c, req), StatusCodes.Status201Created));

        mfg.MapPut("/work-centers/{id:int}", (HttpContext http, ManufacturingService svc, int id, UpdateWorkCenterReq req) =>
            ApiExecutor.App(http, c => svc.UpdateWorkCenter(c, id, req)));

        // ---------- Routings ----------

        mfg.MapGet("/routings", (HttpContext http, ManufacturingService svc, string? code) =>
            ApiExecutor.App(http, c => svc.ListRoutings(c, code)));

        mfg.MapPost("/routings", (HttpContext http, ManufacturingService svc, CreateRoutingReq req) =>
            ApiExecutor.App(http, c => svc.CreateRouting(c, req), StatusCodes.Status201Created));

        mfg.MapPut("/routings/{id:int}", (HttpContext http, ManufacturingService svc, int id, UpdateRoutingReq req) =>
            ApiExecutor.App(http, c => svc.UpdateRouting(c, id, req)));

        mfg.MapPost("/routings/{id:int}/certify", (HttpContext http, ManufacturingService svc, int id) =>
            ApiExecutor.App(http, c => svc.CertifyRouting(c, id)));

        // ---------- Standard Cost Rollup & MRP ----------

        mfg.MapGet("/std-cost", (HttpContext http, ManufacturingService svc,
            string bomCode, string? routingCode, decimal? lotSize, DateTime? asOfDate) =>
            ApiExecutor.App(http, c => svc.CalculateStandardCost(c, bomCode, routingCode, lotSize ?? 1m, asOfDate)));

        mfg.MapPost("/std-cost", (HttpContext http, ManufacturingService svc, CalculateStdCostReq req) =>
            ApiExecutor.App(http, c => svc.CalculateStandardCost(c, req.BomCode, req.RoutingCode, req.LotSize, req.AsOfDate)));

        mfg.MapPost("/mrp/run", (HttpContext http, ManufacturingService svc, RunMrpReq? req) =>
            ApiExecutor.App(http, c => svc.RunMrp(c, req?.Demands, req?.IncludeSystemOrders ?? true)));

        // ---------- Production Orders & Shopfloor ----------

        mfg.MapGet("/orders", (HttpContext http, ManufacturingService svc, string? status) =>
            ApiExecutor.App(http, c => svc.ListOrders(c, status)));

        mfg.MapGet("/orders/{id:int}", (HttpContext http, ManufacturingService svc, int id) =>
            ApiExecutor.App(http, c => svc.GetOrder(c, id)));

        mfg.MapPost("/orders", (HttpContext http, ManufacturingService svc, CreateProductionOrderReq req) =>
            ApiExecutor.App(http, c => svc.CreateOrder(c, req), StatusCodes.Status201Created));

        mfg.MapPost("/orders/{id:int}/release", (HttpContext http, ManufacturingService svc, int id) =>
            ApiExecutor.App(http, c => svc.ReleaseOrder(c, id)));

        mfg.MapPost("/orders/{id:int}/report", (HttpContext http, ManufacturingService svc, int id, ReportShopfloorReq req) =>
            ApiExecutor.App(http, c => svc.ReportShopfloor(c, id, req)));

        mfg.MapPost("/orders/{id:int}/finish", (HttpContext http, ManufacturingService svc, int id, FinishProductionOrderReq? req) =>
            ApiExecutor.App(http, c => svc.FinishOrder(c, id, req)));

        // ---------- Subcontracting ----------

        mfg.MapGet("/subcontracts", (HttpContext http, ManufacturingService svc, int? productionOrderId) =>
            ApiExecutor.App(http, c => svc.ListSubcontracts(c, productionOrderId)));

        mfg.MapPost("/subcontracts", (HttpContext http, ManufacturingService svc, CreateSubcontractReq req) =>
            ApiExecutor.App(http, c => svc.CreateSubcontract(c, req), StatusCodes.Status201Created));

        mfg.MapPost("/subcontracts/{id:int}/settle", (HttpContext http, ManufacturingService svc, int id, SettleSubcontractReq? req) =>
            ApiExecutor.App(http, c => svc.ReceiveAndSettleSubcontract(c, id, req)));

        // ============================================================
        // 2. After-Sales Service (/api/books/{bookId:int}/service)
        // ============================================================
        var svcGroup = app.MapGroup("/api/books/{bookId:int}/service");

        // ---------- Service Items & Warranty ----------

        svcGroup.MapGet("/items", (HttpContext http, ServiceManagementService svc, string? customerCode) =>
            ApiExecutor.App(http, c => svc.ListServiceItems(c, customerCode)));

        svcGroup.MapGet("/items/{id:int}", (HttpContext http, ServiceManagementService svc, int id) =>
            ApiExecutor.App(http, c => svc.GetServiceItem(c, id)));

        svcGroup.MapPost("/items", (HttpContext http, ServiceManagementService svc, CreateServiceItemReq req) =>
            ApiExecutor.App(http, c => svc.CreateServiceItem(c, req), StatusCodes.Status201Created));

        svcGroup.MapPut("/items/{id:int}", (HttpContext http, ServiceManagementService svc, int id, UpdateServiceItemReq req) =>
            ApiExecutor.App(http, c => svc.UpdateServiceItem(c, id, req)));

        svcGroup.MapGet("/items/{id:int}/warranty", (HttpContext http, ServiceManagementService svc, int id, DateTime? asOfDate) =>
            ApiExecutor.App(http, c => svc.CheckWarranty(c, id, asOfDate)));

        // ---------- Loaners ----------

        svcGroup.MapGet("/loaners", (HttpContext http, ServiceManagementService svc) =>
            ApiExecutor.App(http, c => svc.ListLoaners(c)));

        svcGroup.MapPost("/loaners", (HttpContext http, ServiceManagementService svc, CreateLoanerReq req) =>
            ApiExecutor.App(http, c => svc.CreateLoaner(c, req), StatusCodes.Status201Created));

        svcGroup.MapPut("/loaners/{id:int}", (HttpContext http, ServiceManagementService svc, int id, UpdateLoanerReq req) =>
            ApiExecutor.App(http, c => svc.UpdateLoaner(c, id, req)));

        svcGroup.MapPost("/loaners/{id:int}/lend", (HttpContext http, ServiceManagementService svc, int id, LendLoanerReq req) =>
            ApiExecutor.App(http, c => svc.LendLoaner(c, id, req)));

        svcGroup.MapPost("/loaners/{id:int}/return", (HttpContext http, ServiceManagementService svc, int id) =>
            ApiExecutor.App(http, c => svc.ReturnLoaner(c, id)));

        // ---------- Service Contracts & Revenue Deferrals ----------

        svcGroup.MapGet("/contracts", (HttpContext http, ServiceManagementService svc, string? customerCode, string? status) =>
            ApiExecutor.App(http, c => svc.ListContracts(c, customerCode, status)));

        svcGroup.MapGet("/contracts/{id:int}", (HttpContext http, ServiceManagementService svc, int id) =>
            ApiExecutor.App(http, c => svc.GetContract(c, id)));

        svcGroup.MapPost("/contracts", (HttpContext http, ServiceManagementService svc, CreateServiceContractReq req) =>
            ApiExecutor.App(http, c => svc.CreateContract(c, req), StatusCodes.Status201Created));

        svcGroup.MapPost("/contracts/{id:int}/sign", (HttpContext http, ServiceManagementService svc, int id, SignServiceContractReq? req) =>
            ApiExecutor.App(http, c => svc.SignContract(c, id, req)));

        svcGroup.MapPost("/contracts/{id:int}/recognize-deferral", (HttpContext http, ServiceManagementService svc, int id,
            DateTime? upToDate, RecognizeDeferralReq? req) =>
            ApiExecutor.App(http, c => svc.RecognizeDeferral(c, id, req?.UpToDate ?? upToDate, req)));

        // ---------- Service Orders, Dispatch, SLA & Invoicing ----------

        svcGroup.MapGet("/orders", (HttpContext http, ServiceManagementService svc, string? customerCode, string? status) =>
            ApiExecutor.App(http, c => svc.ListOrders(c, customerCode, status)));

        svcGroup.MapGet("/orders/{id:int}", (HttpContext http, ServiceManagementService svc, int id) =>
            ApiExecutor.App(http, c => svc.GetOrder(c, id)));

        svcGroup.MapPost("/orders", (HttpContext http, ServiceManagementService svc, CreateServiceOrderReq req) =>
            ApiExecutor.App(http, c => svc.CreateOrder(c, req), StatusCodes.Status201Created));

        svcGroup.MapPost("/orders/{id:int}/dispatch", (HttpContext http, ServiceManagementService svc, int id, DispatchServiceOrderReq req) =>
            ApiExecutor.App(http, c => svc.DispatchOrder(c, id, req)));

        svcGroup.MapPost("/orders/{id:int}/resolve", (HttpContext http, ServiceManagementService svc, int id, ResolveServiceOrderReq? req) =>
            ApiExecutor.App(http, c => svc.ResolveOrder(c, id, req)));

        svcGroup.MapPost("/orders/{id:int}/invoice", (HttpContext http, ServiceManagementService svc, int id, InvoiceServiceOrderReq? req) =>
            ApiExecutor.App(http, c => svc.InvoiceOrder(c, id, req)));
    }
}
