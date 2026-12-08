using Ledgerline.Application.Platform;
using Ledgerline.Application.Projects;
using Ledgerline.Domain.Platform;
using Ledgerline.Domain.Projects;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace Ledgerline.Api.Endpoints;

/// Minimal APIs for multi-book Projects (WBS Tasks, Usage/Invoice Ledger, 4 WIP Recognition Methods + G/L Bridge)
/// and Resources (Person/Machine Masters, Cost/Price Rates, Timesheet/Usage Ledger & Utilization).
public static class ProjectsAndResourcesApi
{
    public static void MapProjectsAndResourcesApi(this WebApplication app)
    {
        var resources = app.MapGroup("/api/books/{bookId:int}/resources");

        // ---------- Resources Master & Usage Ledger ----------

        resources.MapGet("", (HttpContext http, ProjectAndResourceService svc, AccessControlService access,
            int bookId, string? type, bool? blocked) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.GlRead);
                return svc.ListResources(bookId, type, blocked);
            }));

        resources.MapPost("", (HttpContext http, ProjectAndResourceService svc, int bookId, CreateResourceReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return svc.CreateResource(uid, bookId, req, PlatformHttp.ClientIp(http));
            }, StatusCodes.Status201Created));

        resources.MapGet("/{id:int}", (HttpContext http, ProjectAndResourceService svc, AccessControlService access,
            int bookId, int id) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.GlRead);
                return svc.GetResource(bookId, id);
            }));

        resources.MapPut("/{id:int}", (HttpContext http, ProjectAndResourceService svc,
            int bookId, int id, UpdateResourceReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return svc.UpdateResource(uid, bookId, id, req, PlatformHttp.ClientIp(http));
            }));

        resources.MapPut("/{id:int}/code", (HttpContext http, ProjectAndResourceService svc,
            int bookId, int id, RenameEntityCodeReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return svc.RenameResourceCode(uid, bookId, id, req.Code, PlatformHttp.ClientIp(http));
            }));

        resources.MapPost("/{id:int}/usage", (HttpContext http, ProjectAndResourceService svc,
            int bookId, int id, PostResourceUsageReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return svc.PostResourceUsage(uid, bookId, id, req, PlatformHttp.ClientIp(http));
            }));

        resources.MapGet("/ledger", (HttpContext http, ProjectAndResourceService svc, AccessControlService access,
            int bookId, int? resourceId, int? projectId, DateTime? from, DateTime? to) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.GlRead);
                return svc.ListResourceLedger(bookId, resourceId, projectId, from, to);
            }));

        resources.MapGet("/utilization", (HttpContext http, ProjectAndResourceService svc, AccessControlService access,
            int bookId, DateTime? from, DateTime? to) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.GlRead);
                return svc.GetResourceUtilization(bookId, from, to);
            }));

        // ---------- Projects, WBS Tasks, Usage, Invoicing & WIP ----------

        var projects = app.MapGroup("/api/books/{bookId:int}/projects");

        projects.MapGet("", (HttpContext http, ProjectAndResourceService svc, AccessControlService access,
            int bookId, string? status, string? customerCode) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.GlRead);
                return svc.ListProjects(bookId, status, customerCode);
            }));

        projects.MapPost("", (HttpContext http, ProjectAndResourceService svc, int bookId, CreateProjectReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return svc.CreateProject(uid, bookId, req, PlatformHttp.ClientIp(http));
            }, StatusCodes.Status201Created));

        projects.MapGet("/{id:int}", (HttpContext http, ProjectAndResourceService svc, AccessControlService access,
            int bookId, int id) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.GlRead);
                return svc.GetProject(bookId, id);
            }));

        projects.MapPut("/{id:int}", (HttpContext http, ProjectAndResourceService svc,
            int bookId, int id, UpdateProjectReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return svc.UpdateProject(uid, bookId, id, req, PlatformHttp.ClientIp(http));
            }));

        projects.MapPut("/{id:int}/code", (HttpContext http, ProjectAndResourceService svc,
            int bookId, int id, RenameEntityCodeReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return svc.RenameProjectCode(uid, bookId, id, req.Code, PlatformHttp.ClientIp(http));
            }));

        projects.MapPut("/{id:int}/tasks", (HttpContext http, ProjectAndResourceService svc,
            int bookId, int id, UpsertProjectTaskReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return svc.UpsertProjectTask(uid, bookId, id, req, PlatformHttp.ClientIp(http));
            }));

        projects.MapPost("/{id:int}/usage", (HttpContext http, ProjectAndResourceService svc,
            int bookId, int id, PostProjectUsageReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return svc.PostProjectUsage(uid, bookId, id, req, PlatformHttp.ClientIp(http));
            }));

        projects.MapPost("/{id:int}/invoice", (HttpContext http, ProjectAndResourceService svc,
            int bookId, int id, PostProjectInvoiceReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return svc.PostProjectInvoice(uid, bookId, id, req, PlatformHttp.ClientIp(http));
            }));

        projects.MapPost("/{id:int}/wip/calculate", (HttpContext http, ProjectAndResourceService svc, AccessControlService access,
            int bookId, int id, CalculateWipReq? req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.GlRead);
                var asOf = (req?.AsOfDate ?? DateTime.UtcNow).Date;
                WipMethod? method = string.IsNullOrWhiteSpace(req?.Method)
                    ? null
                    : ProjectAndResourceService.ParseWipMethod(req.Method);
                return svc.CalculateWip(bookId, id, asOf, method);
            }));

        projects.MapPost("/{id:int}/wip/post", (HttpContext http, ProjectAndResourceService svc,
            int bookId, int id, PostWipReq? req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                var asOf = (req?.AsOfDate ?? DateTime.UtcNow).Date;
                return svc.PostWipToGl(uid, bookId, id, asOf, req, PlatformHttp.ClientIp(http));
            }));

        projects.MapGet("/{id:int}/summary", (HttpContext http, ProjectAndResourceService svc, AccessControlService access,
            int bookId, int id, DateTime? asOfDate) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.GlRead);
                return svc.GetProjectSummary(bookId, id, asOfDate);
            }));

        projects.MapGet("/{id:int}/ledger", (HttpContext http, ProjectAndResourceService svc, AccessControlService access,
            int bookId, int id, string? taskCode, DateTime? asOfDate) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.GlRead);
                return svc.ListProjectLedger(bookId, id, taskCode, asOfDate);
            }));

        projects.MapGet("/{id:int}/wip", (HttpContext http, ProjectAndResourceService svc, AccessControlService access,
            int bookId, int id) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.GlRead);
                return svc.ListProjectWipEntries(bookId, id);
            }));
    }
}
