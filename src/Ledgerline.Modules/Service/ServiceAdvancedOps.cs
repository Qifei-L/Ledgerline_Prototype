using Ledgerline.Core.Persistence;
using Ledgerline.Core.Primitives;
using Ledgerline.Core.Security;
using Ledgerline.Modules.Foundation;
using Ledgerline.Modules.Inventory;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Ledgerline.Modules.Service;

public sealed record ServiceSparePartInput(
    int ItemId,
    string LocationCode,
    decimal Qty,
    decimal? UnitPriceOverride = null,
    bool? CoveredByWarrantyOverride = null,
    string? Description = null);

public sealed record IssueServicePartsRequest(
    DateOnly PostingDate,
    IReadOnlyList<ServiceSparePartInput> Parts);

public sealed record ServiceSlaPriorityBreakdown(
    ServicePriority Priority,
    int TotalOrders,
    int ResponseMet,
    int ResponseBreached,
    int ResolveMet,
    int ResolveBreached);

public sealed record ServiceSlaComplianceReport(
    int TotalOrders,
    int RespondedOrders,
    int ResolvedOrders,
    int ResponseSlaMet,
    int ResponseSlaBreached,
    decimal ResponseSlaCompliancePct,
    int ResolveSlaMet,
    int ResolveSlaBreached,
    decimal ResolveSlaCompliancePct,
    decimal AvgResponseHours,
    decimal AvgResolveHours,
    IReadOnlyList<ServiceSlaPriorityBreakdown> ByPriority);

public sealed class ServiceOperationsExtService(IBookContextFactory factory, InventoryService inventory)
{
    /// <summary>
    /// Deducts spare parts from Inventory via negative adjustment and appends Part lines (with warranty evaluation) to the Service Order.
    /// </summary>
    public async Task<ServiceOrder> IssueSparePartsAsync(
        CallerContext caller,
        int orderId,
        IssueServicePartsRequest req,
        CancellationToken ct = default)
    {
        FoundationService.EnsureWritable(caller);
        if (req.Parts.Count == 0) throw new ValidationDomainException("At least one spare part line is required.");

        var (order, srvItem, itemLookup) = await factory.ReadBookAsync(caller.BookSchema, async db =>
        {
            var o = await db.ServiceOrders.AsNoTracking().Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == orderId, ct)
                ?? throw new NotFoundDomainException($"Service order #{orderId} not found.");
            if (o.Status is ServiceOrderStatus.Invoiced or ServiceOrderStatus.Cancelled)
                throw new ConflictDomainException($"Cannot issue spare parts to service order '{o.OrderNo}' in status {o.Status}.");

            ServiceItem? si = null;
            if (o.ServiceItemId.HasValue)
                si = await db.ServiceItems.AsNoTracking().FirstOrDefaultAsync(x => x.Id == o.ServiceItemId.Value, ct);

            var ids = req.Parts.Select(p => p.ItemId).Distinct().ToList();
            var items = await db.Items.AsNoTracking().Where(x => ids.Contains(x.Id)).ToDictionaryAsync(x => x.Id, ct);
            return (o, si, items);
        }, ct);

        foreach (var p in req.Parts)
        {
            if (p.Qty <= 0m) throw new ValidationDomainException("Spare part quantity must be positive.");
            if (!itemLookup.TryGetValue(p.ItemId, out var it))
                throw new NotFoundDomainException($"Spare part item #{p.ItemId} not found.");

            await inventory.PostAdjustmentAsync(caller, new PostInventoryAdjustmentRequest(
                ItemId: p.ItemId,
                LocationCode: p.LocationCode,
                PostingDate: req.PostingDate,
                -p.Qty,
                DocumentNo: $"{order.OrderNo}-PART",
                Description: string.IsNullOrWhiteSpace(p.Description) ? $"Service part issue ({order.OrderNo}): {it.ItemNo}" : p.Description.Trim()), ct);
        }

        return await factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var tracked = await db.ServiceOrders.Include(x => x.Lines.OrderBy(l => l.LineNo)).FirstAsync(x => x.Id == orderId, ct);
            var nextLineNo = tracked.Lines.Count == 0 ? 10 : tracked.Lines.Max(l => l.LineNo) + 10;

            foreach (var p in req.Parts)
            {
                var it = itemLookup[p.ItemId];
                var underWarranty = p.CoveredByWarrantyOverride ?? (srvItem != null && srvItem.WarrantyPartsUntil.HasValue && req.PostingDate <= srvItem.WarrantyPartsUntil.Value);
                tracked.Lines.Add(new ServiceOrderLine
                {
                    LineNo = nextLineNo,
                    Kind = ServiceOrderLineKind.Part,
                    Description = string.IsNullOrWhiteSpace(p.Description) ? $"{it.ItemNo} - {it.Description}" : p.Description.Trim(),
                    Qty = p.Qty,
                    UnitPrice = p.UnitPriceOverride ?? it.UnitPrice,
                    CoveredByWarranty = underWarranty
                });
                nextLineNo += 10;
            }

            if (tracked.Status == ServiceOrderStatus.Dispatched)
                tracked.Status = ServiceOrderStatus.InProgress;
            tracked.Version++;
            await db.SaveChangesAsync(ct);
            return tracked;
        }, ct);
    }

    /// <summary>Computes SLA response and resolution compliance metrics across field service orders.</summary>
    public Task<ServiceSlaComplianceReport> GetSlaComplianceReportAsync(
        CallerContext caller,
        DateOnly? fromDate = null,
        DateOnly? toDate = null,
        CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, async db =>
        {
            var orders = await db.ServiceOrders.AsNoTracking()
                .Where(x => x.Status != ServiceOrderStatus.Cancelled)
                .ToListAsync(ct);

            if (fromDate.HasValue)
                orders = orders.Where(o => DateOnly.FromDateTime(o.CreatedAt.UtcDateTime) >= fromDate.Value).ToList();
            if (toDate.HasValue)
                orders = orders.Where(o => DateOnly.FromDateTime(o.CreatedAt.UtcDateTime) <= toDate.Value).ToList();

            var now = DateTimeOffset.UtcNow;
            int respMet = 0, respBreach = 0, resMet = 0, resBreach = 0;
            var respHours = new List<decimal>();
            var resHours = new List<decimal>();
            var byPrio = new Dictionary<ServicePriority, (int total, int rMet, int rBr, int sMet, int sBr)>();

            foreach (var o in orders)
            {
                var cur = byPrio.GetValueOrDefault(o.Priority);
                cur.total++;

                var respEnd = o.RespondedAt ?? now;
                var respElapsed = (decimal)(respEnd - o.CreatedAt).TotalHours;
                if (o.RespondedAt.HasValue) respHours.Add(Math.Max(0m, respElapsed));
                if (respElapsed <= o.SlaResponseHours) { respMet++; cur.rMet++; }
                else { respBreach++; cur.rBr++; }

                var resEnd = o.ResolvedAt ?? now;
                var resElapsed = (decimal)(resEnd - o.CreatedAt).TotalHours;
                if (o.ResolvedAt.HasValue) resHours.Add(Math.Max(0m, resElapsed));
                if (resElapsed <= o.SlaResolveHours) { resMet++; cur.sMet++; }
                else { resBreach++; cur.sBr++; }

                byPrio[o.Priority] = cur;
            }

            var total = orders.Count;
            var respPct = total > 0 ? Math.Round((decimal)respMet / total * 100m, 2, MidpointRounding.ToEven) : 100m;
            var resPct = total > 0 ? Math.Round((decimal)resMet / total * 100m, 2, MidpointRounding.ToEven) : 100m;

            return new ServiceSlaComplianceReport(
                TotalOrders: total,
                RespondedOrders: orders.Count(o => o.RespondedAt.HasValue),
                ResolvedOrders: orders.Count(o => o.ResolvedAt.HasValue),
                ResponseSlaMet: respMet,
                ResponseSlaBreached: respBreach,
                ResponseSlaCompliancePct: respPct,
                ResolveSlaMet: resMet,
                ResolveSlaBreached: resBreach,
                ResolveSlaCompliancePct: resPct,
                AvgResponseHours: respHours.Count > 0 ? Math.Round(respHours.Average(), 2, MidpointRounding.ToEven) : 0m,
                AvgResolveHours: resHours.Count > 0 ? Math.Round(resHours.Average(), 2, MidpointRounding.ToEven) : 0m,
                ByPriority: byPrio.OrderBy(kv => kv.Key)
                    .Select(kv => new ServiceSlaPriorityBreakdown(kv.Key, kv.Value.total, kv.Value.rMet, kv.Value.rBr, kv.Value.sMet, kv.Value.sBr))
                    .ToList());
        }, ct);
}

public static class ServiceAdvancedEndpoints
{
    public static RouteGroupBuilder MapServiceAdvancedEndpoints(this RouteGroupBuilder book, BookCallerResolver resolve)
    {
        var g = book.MapGroup("/service").WithTags("Service Management");

        g.MapPost("/orders/{id:int}/issue-parts", async (HttpContext ctx, string bookSlug, int id, IssueServicePartsRequest req, ServiceOperationsExtService svc, CancellationToken ct) =>
            Results.Ok(await svc.IssueSparePartsAsync(await resolve(ctx, bookSlug, ct), id, req, ct)));

        g.MapGet("/sla-compliance", async (HttpContext ctx, string bookSlug, DateOnly? fromDate, DateOnly? toDate, ServiceOperationsExtService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetSlaComplianceReportAsync(await resolve(ctx, bookSlug, ct), fromDate, toDate, ct)));

        return book;
    }
}
