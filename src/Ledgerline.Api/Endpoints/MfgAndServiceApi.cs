using Ledgerline.Application.Manufacturing;
using Ledgerline.Application.Platform;
using Ledgerline.Application.Service;
using Ledgerline.Domain.Abstractions;
using Ledgerline.Domain.Platform;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace Ledgerline.Api.Endpoints;

/// Minimal APIs for Manufacturing (BOMs, Work Centers, Routings, Standard Cost Rollup, MRP,
/// Production Orders, Shopfloor Reporting, Subcontracting) and After-Sales Service Management
/// (Service Items & Warranty, Loaners, Service Contracts & Deferrals, Service Orders & SLA).
public static class MfgAndServiceApi
{
    public static void MapMfgAndServiceApi(this WebApplication app)
    {
        // ============================================================
        // 1. Manufacturing (/api/books/{bookId:int}/mfg)
        // ============================================================
        var mfg = app.MapGroup("/api/books/{bookId:int}/mfg");

        // ---------- Production BOMs ----------

        mfg.MapGet("/boms", (HttpContext http, ManufacturingService svc, AccessControlService access,
            int bookId, string? code, string? parentItemCode) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.GlRead);
                return svc.ListBoms(bookId, code, parentItemCode);
            }));

        mfg.MapPost("/boms", (HttpContext http, ManufacturingService svc, int bookId, CreateBomReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return svc.CreateBom(uid, bookId, req, PlatformHttp.ClientIp(http));
            }, StatusCodes.Status201Created));

        mfg.MapPut("/boms/{id:int}", (HttpContext http, ManufacturingService svc, int bookId, int id, UpdateBomReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return svc.UpdateBom(uid, bookId, id, req, PlatformHttp.ClientIp(http));
            }));

        mfg.MapPost("/boms/{id:int}/certify", (HttpContext http, ManufacturingService svc, int bookId, int id) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return svc.CertifyBom(uid, bookId, id, PlatformHttp.ClientIp(http));
            }));

        mfg.MapPost("/boms/{id:int}/close", (HttpContext http, ManufacturingService svc, int bookId, int id) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return svc.CloseBom(uid, bookId, id, PlatformHttp.ClientIp(http));
            }));

        // ---------- Work Centers ----------

        mfg.MapGet("/work-centers", (HttpContext http, ManufacturingService svc, AccessControlService access, int bookId) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.GlRead);
                return svc.ListWorkCenters(bookId);
            }));

        mfg.MapPost("/work-centers", (HttpContext http, ManufacturingService svc, int bookId, CreateWorkCenterReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return svc.CreateWorkCenter(uid, bookId, req, PlatformHttp.ClientIp(http));
            }, StatusCodes.Status201Created));

        mfg.MapPut("/work-centers/{id:int}", (HttpContext http, ManufacturingService svc, int bookId, int id, UpdateWorkCenterReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return svc.UpdateWorkCenter(uid, bookId, id, req, PlatformHttp.ClientIp(http));
            }));

        // ---------- Routings ----------

        mfg.MapGet("/routings", (HttpContext http, ManufacturingService svc, AccessControlService access, int bookId, string? code) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.GlRead);
                return svc.ListRoutings(bookId, code);
            }));

        mfg.MapPost("/routings", (HttpContext http, ManufacturingService svc, int bookId, CreateRoutingReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return svc.CreateRouting(uid, bookId, req, PlatformHttp.ClientIp(http));
            }, StatusCodes.Status201Created));

        mfg.MapPut("/routings/{id:int}", (HttpContext http, ManufacturingService svc, int bookId, int id, UpdateRoutingReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return svc.UpdateRouting(uid, bookId, id, req, PlatformHttp.ClientIp(http));
            }));

        mfg.MapPost("/routings/{id:int}/certify", (HttpContext http, ManufacturingService svc, int bookId, int id) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return svc.CertifyRouting(uid, bookId, id, PlatformHttp.ClientIp(http));
            }));

        // ---------- Standard Cost Rollup & MRP ----------

        mfg.MapGet("/std-cost", (HttpContext http, ManufacturingService svc, AccessControlService access,
            int bookId, string bomCode, string? routingCode, decimal? lotSize, DateTime? asOfDate) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.GlRead);
                return svc.CalculateStandardCost(bookId, bomCode, routingCode, lotSize ?? 1m, asOfDate);
            }));

        mfg.MapPost("/std-cost", (HttpContext http, ManufacturingService svc, AccessControlService access,
            int bookId, CalculateStdCostReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.GlRead);
                return svc.CalculateStandardCost(bookId, req.BomCode, req.RoutingCode, req.LotSize, req.AsOfDate);
            }));

        mfg.MapPost("/mrp/run", (HttpContext http, ManufacturingService svc, AccessControlService access,
            int bookId, RunMrpReq? req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.GlRead);
                return svc.RunMrp(bookId, req?.Demands, req?.IncludeSystemOrders ?? true);
            }));

        // ---------- Production Orders & Shopfloor ----------

        mfg.MapGet("/orders", (HttpContext http, ManufacturingService svc, AccessControlService access, int bookId, string? status) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.GlRead);
                return svc.ListOrders(bookId, status);
            }));

        mfg.MapGet("/orders/{id:int}", (HttpContext http, ManufacturingService svc, AccessControlService access, int bookId, int id) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.GlRead);
                return svc.GetOrder(bookId, id);
            }));

        mfg.MapPost("/orders", (HttpContext http, ManufacturingService svc, int bookId, CreateProductionOrderReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return svc.CreateOrder(uid, bookId, req, PlatformHttp.ClientIp(http));
            }, StatusCodes.Status201Created));

        mfg.MapPost("/orders/{id:int}/release", (HttpContext http, ManufacturingService svc, int bookId, int id) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return svc.ReleaseOrder(uid, bookId, id, PlatformHttp.ClientIp(http));
            }));

        mfg.MapPost("/orders/{id:int}/report", (HttpContext http, ManufacturingService svc, int bookId, int id, ReportShopfloorReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return svc.ReportShopfloor(uid, bookId, id, req, PlatformHttp.ClientIp(http));
            }));

        mfg.MapPost("/orders/{id:int}/finish", (HttpContext http, ManufacturingService svc, int bookId, int id, FinishProductionOrderReq? req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return svc.FinishOrder(uid, bookId, id, req, PlatformHttp.ClientIp(http));
            }));

        // ---------- Subcontracting ----------

        mfg.MapGet("/subcontracts", (HttpContext http, ManufacturingService svc, AccessControlService access,
            int bookId, int? productionOrderId) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.GlRead);
                return svc.ListSubcontracts(bookId, productionOrderId);
            }));

        mfg.MapPost("/subcontracts", (HttpContext http, ManufacturingService svc, int bookId, CreateSubcontractReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return svc.CreateSubcontract(uid, bookId, req, PlatformHttp.ClientIp(http));
            }, StatusCodes.Status201Created));

        mfg.MapPost("/subcontracts/{id:int}/settle", (HttpContext http, ManufacturingService svc, int bookId, int id, SettleSubcontractReq? req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return svc.ReceiveAndSettleSubcontract(uid, bookId, id, req, PlatformHttp.ClientIp(http));
            }));

        // ============================================================
        // 2. After-Sales Service (/api/books/{bookId:int}/service)
        // ============================================================
        var svcGroup = app.MapGroup("/api/books/{bookId:int}/service");

        // ---------- Service Items & Warranty ----------

        svcGroup.MapGet("/items", (HttpContext http, ServiceManagementService svc, AccessControlService access,
            int bookId, string? customerCode) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.GlRead);
                return svc.ListServiceItems(bookId, customerCode);
            }));

        svcGroup.MapGet("/items/{id:int}", (HttpContext http, ServiceManagementService svc, AccessControlService access, int bookId, int id) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.GlRead);
                return svc.GetServiceItem(bookId, id);
            }));

        svcGroup.MapPost("/items", (HttpContext http, ServiceManagementService svc, int bookId, CreateServiceItemReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return svc.CreateServiceItem(uid, bookId, req, PlatformHttp.ClientIp(http));
            }, StatusCodes.Status201Created));

        svcGroup.MapPut("/items/{id:int}", (HttpContext http, ServiceManagementService svc, int bookId, int id, UpdateServiceItemReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return svc.UpdateServiceItem(uid, bookId, id, req, PlatformHttp.ClientIp(http));
            }));

        svcGroup.MapGet("/items/{id:int}/warranty", (HttpContext http, ServiceManagementService svc, AccessControlService access,
            int bookId, int id, DateTime? asOfDate) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.GlRead);
                return svc.CheckWarranty(bookId, id, asOfDate);
            }));

        // ---------- Loaners ----------

        svcGroup.MapGet("/loaners", (HttpContext http, ServiceManagementService svc, AccessControlService access, int bookId) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.GlRead);
                return svc.ListLoaners(bookId);
            }));

        svcGroup.MapPost("/loaners", (HttpContext http, ServiceManagementService svc, int bookId, CreateLoanerReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return svc.CreateLoaner(uid, bookId, req, PlatformHttp.ClientIp(http));
            }, StatusCodes.Status201Created));

        svcGroup.MapPut("/loaners/{id:int}", (HttpContext http, ServiceManagementService svc, int bookId, int id, UpdateLoanerReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return svc.UpdateLoaner(uid, bookId, id, req, PlatformHttp.ClientIp(http));
            }));

        svcGroup.MapPost("/loaners/{id:int}/lend", (HttpContext http, ServiceManagementService svc, int bookId, int id, LendLoanerReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return svc.LendLoaner(uid, bookId, id, req, PlatformHttp.ClientIp(http));
            }));

        svcGroup.MapPost("/loaners/{id:int}/return", (HttpContext http, ServiceManagementService svc, int bookId, int id) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return svc.ReturnLoaner(uid, bookId, id, PlatformHttp.ClientIp(http));
            }));

        // ---------- Service Contracts & Revenue Deferral ----------

        svcGroup.MapGet("/contracts", (HttpContext http, ServiceManagementService svc, AccessControlService access,
            int bookId, string? customerCode, string? status) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.GlRead);
                return svc.ListContracts(bookId, customerCode, status);
            }));

        svcGroup.MapGet("/contracts/{id:int}", (HttpContext http, ServiceManagementService svc, AccessControlService access, int bookId, int id) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.GlRead);
                return svc.GetContract(bookId, id);
            }));

        svcGroup.MapPost("/contracts", (HttpContext http, ServiceManagementService svc, int bookId, CreateServiceContractReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return svc.CreateContract(uid, bookId, req, PlatformHttp.ClientIp(http));
            }, StatusCodes.Status201Created));

        svcGroup.MapPost("/contracts/{id:int}/sign", (HttpContext http, ServiceManagementService svc, int bookId, int id, SignServiceContractReq? req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return svc.SignContract(uid, bookId, id, req, PlatformHttp.ClientIp(http));
            }));

        svcGroup.MapPost("/contracts/{id:int}/recognize-deferral", (HttpContext http, ServiceManagementService svc, IBookClock clock, int bookId, int id,
            DateTime? upToDate, RecognizeDeferralReq? req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                var cutoff = req?.UpToDate ?? upToDate ?? clock.TodayInBook(bookId);
                return svc.RecognizeDeferral(uid, bookId, id, cutoff, req, PlatformHttp.ClientIp(http));
            }));

        // ---------- Service Orders, Dispatch, SLA & Invoicing ----------

        svcGroup.MapGet("/orders", (HttpContext http, ServiceManagementService svc, AccessControlService access,
            int bookId, string? customerCode, string? status) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.GlRead);
                return svc.ListOrders(bookId, customerCode, status);
            }));

        svcGroup.MapGet("/orders/{id:int}", (HttpContext http, ServiceManagementService svc, AccessControlService access, int bookId, int id) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.GlRead);
                return svc.GetOrder(bookId, id);
            }));

        svcGroup.MapPost("/orders", (HttpContext http, ServiceManagementService svc, int bookId, CreateServiceOrderReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return svc.CreateOrder(uid, bookId, req, PlatformHttp.ClientIp(http));
            }, StatusCodes.Status201Created));

        svcGroup.MapPost("/orders/{id:int}/dispatch", (HttpContext http, ServiceManagementService svc, int bookId, int id, DispatchServiceOrderReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return svc.DispatchOrder(uid, bookId, id, req, PlatformHttp.ClientIp(http));
            }));

        svcGroup.MapPost("/orders/{id:int}/resolve", (HttpContext http, ServiceManagementService svc, int bookId, int id, ResolveServiceOrderReq? req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return svc.ResolveOrder(uid, bookId, id, req, PlatformHttp.ClientIp(http));
            }));

        svcGroup.MapPost("/orders/{id:int}/invoice", (HttpContext http, ServiceManagementService svc, int bookId, int id, InvoiceServiceOrderReq? req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return svc.InvoiceOrder(uid, bookId, id, req, PlatformHttp.ClientIp(http));
            }));
    }
}
