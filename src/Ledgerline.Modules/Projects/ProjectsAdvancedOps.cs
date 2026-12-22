using Ledgerline.Core.Persistence;
using Ledgerline.Core.Primitives;
using Ledgerline.Core.Security;
using Ledgerline.Modules.Foundation;
using Ledgerline.Modules.Gl;
using Ledgerline.Modules.Sales;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Ledgerline.Modules.Projects;

public sealed record ProjectTaskVarianceRow(
    string TaskCode,
    string TaskName,
    string Status,
    decimal BudgetCost,
    decimal ActualCost,
    decimal CostVariance,
    decimal BudgetBillable,
    decimal ActualBillable,
    decimal InvoicedSales,
    decimal UnbilledBillable,
    decimal GrossMargin,
    decimal GrossMarginPct);

public sealed record ProjectVarianceReport(
    int ProjectId,
    string ProjectNo,
    string ProjectName,
    decimal TotalBudgetCost,
    decimal TotalActualCost,
    decimal TotalCostVariance,
    decimal TotalBudgetBillable,
    decimal TotalActualBillable,
    decimal TotalInvoicedSales,
    decimal TotalUnbilledBillable,
    IReadOnlyList<ProjectTaskVarianceRow> Tasks);

public sealed record CreateProjectSalesInvoiceRequest(
    DateOnly PostingDate,
    int? RevenueAccountIdOverride = null,
    IReadOnlyList<int>? LedgerEntryIds = null,
    string Description = "");

public sealed record ProjectSalesInvoiceResult(
    SalesDocument DraftInvoice,
    ProjectLedgerEntry SaleEntry,
    int BilledEntryCount);

public sealed class ProjectsAnalyticsAndBillingService(IBookContextFactory factory, SalesService sales)
{
    /// <summary>Computes task-level budget vs actual cost, billable value, unbilled backlog, and gross margin.</summary>
    public Task<ProjectVarianceReport> GetTaskBudgetVarianceAsync(CallerContext caller, int projectId, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, async db =>
        {
            var prj = await db.Projects.AsNoTracking()
                .Include(x => x.Tasks.OrderBy(t => t.TaskCode))
                .FirstOrDefaultAsync(x => x.Id == projectId, ct)
                ?? throw new NotFoundDomainException($"Project #{projectId} not found.");

            var entries = await db.ProjectLedgerEntries.AsNoTracking()
                .Where(x => x.ProjectId == projectId)
                .ToListAsync(ct);

            var taskRows = new List<ProjectTaskVarianceRow>();
            var knownTaskCodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var t in prj.Tasks)
            {
                knownTaskCodes.Add(t.TaskCode);
                taskRows.Add(BuildTaskRow(t.TaskCode, t.Name, t.Status, t.BudgetCost, t.BudgetBillable,
                    entries.Where(e => string.Equals(e.TaskCode, t.TaskCode, StringComparison.OrdinalIgnoreCase))));
            }

            // Include any ad-hoc task codes that have ledger entries but weren't pre-defined in Tasks
            foreach (var g in entries.Where(e => !knownTaskCodes.Contains(e.TaskCode)).GroupBy(e => e.TaskCode, StringComparer.OrdinalIgnoreCase))
            {
                taskRows.Add(BuildTaskRow(g.Key, g.Key, "AdHoc", 0m, 0m, g));
            }

            var totalBudgetCost = Math.Round(taskRows.Sum(r => r.BudgetCost), 2, MidpointRounding.ToEven);
            var totalActualCost = Math.Round(taskRows.Sum(r => r.ActualCost), 2, MidpointRounding.ToEven);
            var totalBudgetBill = Math.Round(taskRows.Sum(r => r.BudgetBillable), 2, MidpointRounding.ToEven);
            var totalActualBill = Math.Round(taskRows.Sum(r => r.ActualBillable), 2, MidpointRounding.ToEven);
            var totalInvoiced = Math.Round(taskRows.Sum(r => r.InvoicedSales), 2, MidpointRounding.ToEven);
            var totalUnbilled = Math.Round(taskRows.Sum(r => r.UnbilledBillable), 2, MidpointRounding.ToEven);

            return new ProjectVarianceReport(
                ProjectId: prj.Id,
                ProjectNo: prj.ProjectNo,
                ProjectName: prj.Name,
                TotalBudgetCost: totalBudgetCost,
                TotalActualCost: totalActualCost,
                TotalCostVariance: Math.Round(totalBudgetCost - totalActualCost, 2, MidpointRounding.ToEven),
                TotalBudgetBillable: totalBudgetBill,
                TotalActualBillable: totalActualBill,
                TotalInvoicedSales: totalInvoiced,
                TotalUnbilledBillable: totalUnbilled,
                Tasks: taskRows);
        }, ct);

    private static ProjectTaskVarianceRow BuildTaskRow(
        string code, string name, string status, decimal budgetCost, decimal budgetBillable,
        IEnumerable<ProjectLedgerEntry> taskEntries)
    {
        var list = taskEntries.ToList();
        var actualCost = Math.Round(list.Where(e => e.EntryType == ProjectEntryType.Usage).Sum(e => e.TotalCost), 2, MidpointRounding.ToEven);
        var actualBillable = Math.Round(list.Where(e => e.EntryType == ProjectEntryType.Usage && e.Billable).Sum(e => e.TotalPrice), 2, MidpointRounding.ToEven);
        var invoiced = Math.Round(list.Where(e => e.EntryType == ProjectEntryType.Sale).Sum(e => e.TotalPrice), 2, MidpointRounding.ToEven);
        var unbilled = Math.Round(list.Where(e => e.EntryType == ProjectEntryType.Usage && e.Billable && !e.Invoiced).Sum(e => e.TotalPrice), 2, MidpointRounding.ToEven);
        var margin = Math.Round(actualBillable - actualCost, 2, MidpointRounding.ToEven);
        var marginPct = actualBillable > 0m ? Math.Round(margin / actualBillable * 100m, 2, MidpointRounding.ToEven) : 0m;

        return new ProjectTaskVarianceRow(
            TaskCode: code,
            TaskName: name,
            Status: status,
            BudgetCost: budgetCost,
            ActualCost: actualCost,
            CostVariance: Math.Round(budgetCost - actualCost, 2, MidpointRounding.ToEven),
            BudgetBillable: budgetBillable,
            ActualBillable: actualBillable,
            InvoicedSales: invoiced,
            UnbilledBillable: unbilled,
            GrossMargin: margin,
            GrossMarginPct: marginPct);
    }

    /// <summary>
    /// Converts unbilled billable project usage entries directly into a draft Sales Invoice and records the linked Project Sale entry.
    /// </summary>
    public async Task<ProjectSalesInvoiceResult> CreateSalesInvoiceFromProjectAsync(
        CallerContext caller,
        int projectId,
        CreateProjectSalesInvoiceRequest req,
        CancellationToken ct = default)
    {
        FoundationService.EnsureWritable(caller);

        var (prj, unbilled, revAccountId) = await factory.ReadBookAsync(caller.BookSchema, async db =>
        {
            var p = await db.Projects.AsNoTracking().FirstOrDefaultAsync(x => x.Id == projectId, ct)
                ?? throw new NotFoundDomainException($"Project #{projectId} not found.");
            if (!p.CustomerId.HasValue)
                throw new ValidationDomainException($"Project '{p.ProjectNo}' has no Customer assigned.");

            var q = db.ProjectLedgerEntries.AsNoTracking()
                .Where(x => x.ProjectId == projectId && x.EntryType == ProjectEntryType.Usage && x.Billable && !x.Invoiced);
            if (req.LedgerEntryIds is { Count: > 0 })
                q = q.Where(x => req.LedgerEntryIds.Contains(x.Id));

            var rows = await q.OrderBy(x => x.TaskCode).ThenBy(x => x.EntryNo).ToListAsync(ct);
            if (rows.Count == 0)
                throw new ValidationDomainException("No unbilled billable usage entries found for this project.");

            var revId = req.RevenueAccountIdOverride ?? p.RevenueAccountId;
            if (!revId.HasValue)
            {
                var cust = await db.Customers.AsNoTracking().FirstOrDefaultAsync(x => x.Id == p.CustomerId.Value, ct);
                if (cust != null)
                {
                    var grp = await db.CustomerPostingGroups.AsNoTracking().FirstOrDefaultAsync(x => x.Code == cust.PostingGroupCode, ct);
                    revId = grp?.SalesRevenueAccountId;
                }
            }
            if (!revId.HasValue)
                throw new ValidationDomainException("Project RevenueAccountId (or Customer Posting Group SalesRevenueAccountId) is required.");

            return (p, rows, revId.Value);
        }, ct);

        // Group unbilled usage by TaskCode for clean invoice lines
        var lines = unbilled
            .GroupBy(x => x.TaskCode, StringComparer.OrdinalIgnoreCase)
            .Select(g =>
            {
                var amt = Math.Round(g.Sum(x => x.TotalPrice), 2, MidpointRounding.ToEven);
                return new SalesLineInput(
                    LineType: SalesLineType.GlAccount,
                    Quantity: 1m,
                    UnitPrice: amt,
                    GlAccountId: revAccountId,
                    Description: $"{prj.ProjectNo} / Task {g.Key} ({g.Count()} entries)");
            })
            .Where(l => l.UnitPrice > 0m)
            .ToList();

        if (lines.Count == 0)
            throw new ValidationDomainException("Selected unbilled project entries have zero total billable amount.");

        var draftInv = await sales.CreateDocumentAsync(caller, new CreateSalesDocumentRequest(
            DocumentType: SalesDocType.Invoice,
            CustomerId: prj.CustomerId!.Value,
            PostingDate: req.PostingDate,
            Lines: lines,
            Description: string.IsNullOrWhiteSpace(req.Description) ? $"Project billing: {prj.ProjectNo} - {prj.Name}" : req.Description.Trim(),
            ExternalDocumentNo: prj.ProjectNo), ct);

        var entryIds = unbilled.Select(x => x.Id).ToHashSet();
        var saleEntry = await factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var tracked = await db.ProjectLedgerEntries.Where(x => entryIds.Contains(x.Id)).ToListAsync(ct);
            foreach (var u in tracked) u.Invoiced = true;

            var totalSales = Math.Round(tracked.Sum(x => x.TotalPrice), 2, MidpointRounding.ToEven);
            var entryNo = await GlPostingEngine.NextSequenceAsync(db, "prj_ledger_entry", 1, ct);
            var sale = new ProjectLedgerEntry
            {
                EntryNo = entryNo,
                ProjectId = prj.Id,
                TaskCode = unbilled[0].TaskCode,
                PostingDate = req.PostingDate,
                EntryType = ProjectEntryType.Sale,
                SourceKind = ProjectSourceKind.GlAccount,
                SourceCode = draftInv.DocumentNo,
                Quantity = 1m,
                UnitCost = 0m,
                TotalCost = 0m,
                UnitPrice = totalSales,
                TotalPrice = totalSales,
                Billable = true,
                Invoiced = true,
                DocumentNo = draftInv.DocumentNo,
                Description = $"Linked Sales Invoice {draftInv.DocumentNo} ({tracked.Count} entries)",
                CreatedBy = caller.Email
            };
            db.ProjectLedgerEntries.Add(sale);
            await db.SaveChangesAsync(ct);
            return sale;
        }, ct);

        return new ProjectSalesInvoiceResult(draftInv, saleEntry, unbilled.Count);
    }
}

public static class ProjectsAdvancedEndpoints
{
    public static RouteGroupBuilder MapProjectsAdvancedEndpoints(this RouteGroupBuilder book, BookCallerResolver resolve)
    {
        var g = book.MapGroup("/projects").WithTags("Projects");

        g.MapGet("/{id:int}/variance", async (HttpContext ctx, string bookSlug, int id, ProjectsAnalyticsAndBillingService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetTaskBudgetVarianceAsync(await resolve(ctx, bookSlug, ct), id, ct)));

        g.MapPost("/{id:int}/create-sales-invoice", async (HttpContext ctx, string bookSlug, int id, CreateProjectSalesInvoiceRequest req, ProjectsAnalyticsAndBillingService svc, CancellationToken ct) =>
            Results.Ok(await svc.CreateSalesInvoiceFromProjectAsync(await resolve(ctx, bookSlug, ct), id, req, ct)));

        return book;
    }
}
