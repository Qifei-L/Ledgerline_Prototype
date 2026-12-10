using Ledgerline.Application.Projects;
using Ledgerline.Domain.Projects;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace Ledgerline.Api.Endpoints;

/// Minimal APIs for multi-book Projects (WBS Tasks, Usage/Invoice Ledger, 4 WIP Recognition Methods + G/L Bridge)
/// and Resources (Person/Machine Masters, Cost/Price Rates, Timesheet/Usage Ledger & Utilization).
/// Only forwards: permissions, lock, saving and audit are all done in the service through the unified entry.
public static class ProjectsAndResourcesApi
{
    public static void MapProjectsAndResourcesApi(this WebApplication app)
    {
        var resources = app.MapGroup("/api/books/{bookId:int}/resources");

        // ---------- Resources Master & Usage Ledger ----------

        resources.MapGet("", (HttpContext http, ProjectAndResourceService svc, string? type, bool? blocked) =>
            ApiExecutor.App(http, c => svc.ListResources(c, type, blocked)));

        resources.MapPost("", (HttpContext http, ProjectAndResourceService svc, CreateResourceReq req) =>
            ApiExecutor.App(http, c => svc.CreateResource(c, req), StatusCodes.Status201Created));

        resources.MapGet("/{id:int}", (HttpContext http, ProjectAndResourceService svc, int id) =>
            ApiExecutor.App(http, c => svc.GetResource(c, id)));

        resources.MapPut("/{id:int}", (HttpContext http, ProjectAndResourceService svc, int id, UpdateResourceReq req) =>
            ApiExecutor.App(http, c => svc.UpdateResource(c, id, req)));

        resources.MapPut("/{id:int}/code", (HttpContext http, ProjectAndResourceService svc, int id, RenameEntityCodeReq req) =>
            ApiExecutor.App(http, c => svc.RenameResourceCode(c, id, req.Code)));

        resources.MapPost("/{id:int}/usage", (HttpContext http, ProjectAndResourceService svc, int id, PostResourceUsageReq req) =>
            ApiExecutor.App(http, c => svc.PostResourceUsage(c, id, req)));

        resources.MapGet("/ledger", (HttpContext http, ProjectAndResourceService svc,
            int? resourceId, int? projectId, DateTime? from, DateTime? to) =>
            ApiExecutor.App(http, c => svc.ListResourceLedger(c, resourceId, projectId, from, to)));

        resources.MapGet("/utilization", (HttpContext http, ProjectAndResourceService svc, DateTime? from, DateTime? to) =>
            ApiExecutor.App(http, c => svc.GetResourceUtilization(c, from, to)));

        // ---------- Projects, WBS Tasks, Usage, Invoicing, WIP ----------

        var projects = app.MapGroup("/api/books/{bookId:int}/projects");

        projects.MapGet("", (HttpContext http, ProjectAndResourceService svc, string? status, string? customerCode) =>
            ApiExecutor.App(http, c => svc.ListProjects(c, status, customerCode)));

        projects.MapPost("", (HttpContext http, ProjectAndResourceService svc, CreateProjectReq req) =>
            ApiExecutor.App(http, c => svc.CreateProject(c, req), StatusCodes.Status201Created));

        projects.MapGet("/{id:int}", (HttpContext http, ProjectAndResourceService svc, int id) =>
            ApiExecutor.App(http, c => svc.GetProject(c, id)));

        projects.MapPut("/{id:int}", (HttpContext http, ProjectAndResourceService svc, int id, UpdateProjectReq req) =>
            ApiExecutor.App(http, c => svc.UpdateProject(c, id, req)));

        projects.MapPut("/{id:int}/code", (HttpContext http, ProjectAndResourceService svc, int id, RenameEntityCodeReq req) =>
            ApiExecutor.App(http, c => svc.RenameProjectCode(c, id, req.Code)));

        projects.MapPut("/{id:int}/tasks", (HttpContext http, ProjectAndResourceService svc, int id, UpsertProjectTaskReq req) =>
            ApiExecutor.App(http, c => svc.UpsertProjectTask(c, id, req)));

        projects.MapPost("/{id:int}/usage", (HttpContext http, ProjectAndResourceService svc, int id, PostProjectUsageReq req) =>
            ApiExecutor.App(http, c => svc.PostProjectUsage(c, id, req)));

        projects.MapPost("/{id:int}/invoice", (HttpContext http, ProjectAndResourceService svc, int id, PostProjectInvoiceReq req) =>
            ApiExecutor.App(http, c => svc.PostProjectInvoice(c, id, req)));

        projects.MapPost("/{id:int}/wip/calculate", (HttpContext http, ProjectAndResourceService svc, int id, CalculateWipReq? req) =>
            ApiExecutor.App(http, c => svc.CalculateWip(c, id, (req?.AsOfDate ?? DateTime.UtcNow).Date,
                string.IsNullOrWhiteSpace(req?.Method) ? null : ProjectAndResourceService.ParseWipMethod(req.Method))));

        projects.MapPost("/{id:int}/wip/post", (HttpContext http, ProjectAndResourceService svc, int id, PostWipReq? req) =>
            ApiExecutor.App(http, c => svc.PostWipToGl(c, id, (req?.AsOfDate ?? DateTime.UtcNow).Date, req)));

        projects.MapGet("/{id:int}/summary", (HttpContext http, ProjectAndResourceService svc, int id, DateTime? asOfDate) =>
            ApiExecutor.App(http, c => svc.GetProjectSummary(c, id, asOfDate)));

        projects.MapGet("/{id:int}/ledger", (HttpContext http, ProjectAndResourceService svc, int id, string? taskCode, DateTime? asOfDate) =>
            ApiExecutor.App(http, c => svc.ListProjectLedger(c, id, taskCode, asOfDate)));

        projects.MapGet("/{id:int}/wip", (HttpContext http, ProjectAndResourceService svc, int id) =>
            ApiExecutor.App(http, c => svc.ListProjectWipEntries(c, id)));
    }
}
