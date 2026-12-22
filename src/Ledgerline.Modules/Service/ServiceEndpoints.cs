using Ledgerline.Modules.Foundation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Ledgerline.Modules.Service;

public static class ServiceEndpoints
{
    public static RouteGroupBuilder MapServiceEndpoints(this RouteGroupBuilder bookGroup, BookCallerResolver resolveCaller)
    {
        var grp = bookGroup.MapGroup("/service").WithTags("Service Management");

        grp.MapGet("/items", async (HttpContext ctx, string bookSlug, int? customerId, ServiceManagementService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListServiceItemsAsync(await resolveCaller(ctx, bookSlug, ct), customerId, ct)));

        grp.MapPost("/items", async (HttpContext ctx, string bookSlug, UpsertServiceItemRequest req, ServiceManagementService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertServiceItemAsync(await resolveCaller(ctx, bookSlug, ct), null, req, ct)));

        grp.MapPut("/items/{id:int}", async (HttpContext ctx, string bookSlug, int id, UpsertServiceItemRequest req, ServiceManagementService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertServiceItemAsync(await resolveCaller(ctx, bookSlug, ct), id, req, ct)));

        grp.MapGet("/loaners", async (HttpContext ctx, string bookSlug, ServiceManagementService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListLoanersAsync(await resolveCaller(ctx, bookSlug, ct), ct)));

        grp.MapPost("/loaners", async (HttpContext ctx, string bookSlug, UpsertLoanerRequest req, ServiceManagementService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertLoanerAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        grp.MapGet("/contracts", async (HttpContext ctx, string bookSlug, ServiceContractStatus? status, ServiceManagementService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListContractsAsync(await resolveCaller(ctx, bookSlug, ct), status, ct)));

        grp.MapGet("/contracts/{id:int}", async (HttpContext ctx, string bookSlug, int id, ServiceManagementService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetContractAsync(await resolveCaller(ctx, bookSlug, ct), id, ct)));

        grp.MapPost("/contracts", async (HttpContext ctx, string bookSlug, CreateServiceContractRequest req, ServiceManagementService svc, CancellationToken ct) =>
            Results.Ok(await svc.CreateContractAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        grp.MapPost("/contracts/{id:int}/sign", async (HttpContext ctx, string bookSlug, int id, ServiceManagementService svc, CancellationToken ct) =>
            Results.Ok(await svc.SignContractAsync(await resolveCaller(ctx, bookSlug, ct), id, ct)));

        grp.MapPost("/contracts/recognize-deferrals", async (HttpContext ctx, string bookSlug, DateOnly throughDate, ServiceManagementService svc, CancellationToken ct) =>
            Results.Ok(new { recognized = await svc.RecognizeDueDeferralsAsync(await resolveCaller(ctx, bookSlug, ct), throughDate, ct) }));

        grp.MapGet("/orders", async (HttpContext ctx, string bookSlug, ServiceOrderStatus? status, ServiceManagementService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListOrdersAsync(await resolveCaller(ctx, bookSlug, ct), status, ct)));

        grp.MapGet("/orders/{id:int}", async (HttpContext ctx, string bookSlug, int id, ServiceManagementService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetOrderAsync(await resolveCaller(ctx, bookSlug, ct), id, ct)));

        grp.MapPost("/orders", async (HttpContext ctx, string bookSlug, CreateServiceOrderRequest req, ServiceManagementService svc, CancellationToken ct) =>
            Results.Ok(await svc.CreateOrderAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        grp.MapPost("/orders/{id:int}/cancel", async (HttpContext ctx, string bookSlug, int id, ServiceManagementService svc, CancellationToken ct) =>
            Results.Ok(await svc.CancelOrderAsync(await resolveCaller(ctx, bookSlug, ct), id, ct)));

        grp.MapPost("/orders/{id:int}/dispatch", async (HttpContext ctx, string bookSlug, int id, string technician, int? loanerItemId, ServiceManagementService svc, CancellationToken ct) =>
            Results.Ok(await svc.DispatchOrderAsync(await resolveCaller(ctx, bookSlug, ct), id, technician, loanerItemId, ct)));

        grp.MapPost("/orders/{id:int}/resolve", async (HttpContext ctx, string bookSlug, int id, ServiceManagementService svc, CancellationToken ct) =>
            Results.Ok(await svc.ResolveOrderAsync(await resolveCaller(ctx, bookSlug, ct), id, ct)));

        grp.MapPost("/orders/{id:int}/invoice", async (HttpContext ctx, string bookSlug, int id, InvoiceServiceOrderRequest req, ServiceManagementService svc, CancellationToken ct) =>
            Results.Ok(await svc.InvoiceOrderAsync(await resolveCaller(ctx, bookSlug, ct), id, req, ct)));

        return bookGroup;
    }
}
