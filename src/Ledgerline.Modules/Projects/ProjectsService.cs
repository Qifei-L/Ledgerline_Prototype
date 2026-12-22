using Ledgerline.Core.Persistence;
using Ledgerline.Core.Primitives;
using Ledgerline.Core.Security;
using Ledgerline.Modules.Foundation;
using Ledgerline.Modules.Gl;
using Ledgerline.Modules.Inventory;
using Ledgerline.Modules.Resources;
using Microsoft.EntityFrameworkCore;

namespace Ledgerline.Modules.Projects;

public sealed record ProjectTaskInput(
    string TaskCode,
    string Name,
    string? ParentTaskCode = null,
    decimal BudgetCost = 0m,
    decimal BudgetBillable = 0m,
    string Status = "Open");

public sealed record UpsertProjectRequest(
    string? ProjectNo,
    string Name,
    int? CustomerId = null,
    ProjectStatus Status = ProjectStatus.Open,
    WipMethod WipMethod = WipMethod.PercentageOfCompletion,
    DateOnly? StartingDate = null,
    DateOnly? EndingDate = null,
    int? WipAssetAccountId = null,
    int? WipCostAccountId = null,
    int? WipSalesAccountId = null,
    int? RevenueAccountId = null,
    IReadOnlyList<ProjectTaskInput>? Tasks = null);

public sealed record PostProjectUsageRequest(
    int ProjectId,
    string TaskCode,
    DateOnly PostingDate,
    ProjectSourceKind SourceKind,
    int? SourceId,
    string? SourceCode,
    decimal Quantity,
    decimal? UnitCostOverride = null,
    decimal? UnitPriceOverride = null,
    bool Billable = true,
    string? LocationCode = null,
    string Description = "");

public sealed record BillProjectRequest(
    DateOnly PostingDate,
    IReadOnlyList<int>? LedgerEntryIds = null,
    string Description = "");

public sealed class ProjectsService(IBookContextFactory factory, InventoryService inventory)
{
    public Task<List<Project>> ListProjectsAsync(CallerContext caller, ProjectStatus? status = null, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
        {
            var q = db.Projects.AsNoTracking().Include(x => x.Tasks.OrderBy(t => t.TaskCode)).AsQueryable();
            if (status.HasValue) q = q.Where(x => x.Status == status.Value);
            return q.OrderBy(x => x.ProjectNo).ToListAsync(ct);
        }, ct);

    public Task<Project> GetProjectAsync(CallerContext caller, int id, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, async db =>
            await db.Projects.AsNoTracking().Include(x => x.Tasks.OrderBy(t => t.TaskCode)).FirstOrDefaultAsync(x => x.Id == id, ct)
            ?? throw new NotFoundDomainException($"Project #{id} not found."), ct);

    public Task<Project> UpsertProjectAsync(CallerContext caller, int? id, UpsertProjectRequest req, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(req.Name)) throw new ValidationDomainException("Project name is required.");

        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            Project prj;
            if (id.HasValue)
            {
                prj = await db.Projects.Include(x => x.Tasks).FirstOrDefaultAsync(x => x.Id == id.Value, ct)
                    ?? throw new NotFoundDomainException($"Project #{id.Value} not found.");
            }
            else
            {
                var no = string.IsNullOrWhiteSpace(req.ProjectNo)
                    ? await FoundationService.AllocateNextNoAsync(db, "PRJ", DateOnly.FromDateTime(DateTime.UtcNow), ct)
                    : req.ProjectNo.Trim().ToUpperInvariant();
                if (await db.Projects.AnyAsync(x => x.ProjectNo == no, ct))
                    throw new ConflictDomainException($"Project '{no}' already exists.");
                prj = new Project { ProjectNo = no, CreatedBy = caller.Email };
                db.Projects.Add(prj);
            }

            prj.Name = req.Name.Trim();
            prj.CustomerId = req.CustomerId;
            prj.Status = req.Status;
            prj.WipMethod = req.WipMethod;
            prj.StartingDate = req.StartingDate;
            prj.EndingDate = req.EndingDate;
            prj.WipAssetAccountId = req.WipAssetAccountId;
            prj.WipCostAccountId = req.WipCostAccountId;
            prj.WipSalesAccountId = req.WipSalesAccountId;
            prj.RevenueAccountId = req.RevenueAccountId;
            prj.Version++;

            if (req.Tasks != null)
            {
                prj.Tasks.Clear();
                foreach (var t in req.Tasks)
                {
                    var code = (t.TaskCode ?? "").Trim().ToUpperInvariant();
                    if (string.IsNullOrEmpty(code)) throw new ValidationDomainException("Task code is required.");
                    prj.Tasks.Add(new ProjectTask
                    {
                        TaskCode = code,
                        ParentTaskCode = string.IsNullOrWhiteSpace(t.ParentTaskCode) ? null : t.ParentTaskCode.Trim().ToUpperInvariant(),
                        Name = t.Name.Trim(),
                        BudgetCost = t.BudgetCost,
                        BudgetBillable = t.BudgetBillable,
                        Status = string.IsNullOrWhiteSpace(t.Status) ? "Open" : t.Status.Trim()
                    });
                }
            }

            await db.SaveChangesAsync(ct);
            return prj;
        }, ct);
    }

    public Task<List<ProjectLedgerEntry>> ListLedgerEntriesAsync(CallerContext caller, int projectId, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
            db.ProjectLedgerEntries.AsNoTracking()
                .Where(x => x.ProjectId == projectId)
                .OrderByDescending(x => x.PostingDate).ThenByDescending(x => x.EntryNo)
                .ToListAsync(ct), ct);

    public async Task<ProjectLedgerEntry> PostUsageAsync(CallerContext caller, PostProjectUsageRequest req, CancellationToken ct = default)
    {
        if (req.Quantity <= 0m) throw new ValidationDomainException("Usage quantity must be positive.");
        var taskCode = (req.TaskCode ?? "").Trim().ToUpperInvariant();
        if (string.IsNullOrEmpty(taskCode)) throw new ValidationDomainException("Task code is required.");

        if (req.SourceKind == ProjectSourceKind.Item && req.SourceId.HasValue && !string.IsNullOrWhiteSpace(req.LocationCode))
        {
            await inventory.PostAdjustmentAsync(caller, new PostInventoryAdjustmentRequest(
                req.SourceId.Value, req.LocationCode, req.PostingDate, -req.Quantity,
                Description: string.IsNullOrWhiteSpace(req.Description) ? $"Project #{req.ProjectId} usage ({taskCode})" : req.Description.Trim()), ct);
        }

        return await factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var prj = await db.Projects.Include(x => x.Tasks).FirstOrDefaultAsync(x => x.Id == req.ProjectId, ct)
                ?? throw new NotFoundDomainException($"Project #{req.ProjectId} not found.");
            if (prj.Status == ProjectStatus.Completed)
                throw new ConflictDomainException($"Project '{prj.ProjectNo}' is Completed.");

            var docNo = await FoundationService.AllocateNextNoAsync(db, "PRJ-JNL", req.PostingDate, ct);
            var entryNo = await GlPostingEngine.NextSequenceAsync(db, "prj_ledger_entry", 1, ct);

            decimal unitCost = req.UnitCostOverride ?? 0m;
            decimal unitPrice = req.UnitPriceOverride ?? 0m;
            string sourceCode = (req.SourceCode ?? "").Trim().ToUpperInvariant();
            string? glDocNo = null;

            if (req.SourceKind == ProjectSourceKind.Resource && req.SourceId.HasValue)
            {
                var resEntry = await ResourcesService.PostEntryInTxAsync(db, caller, new PostResourceEntryRequest(
                    ResourceId: req.SourceId.Value,
                    PostingDate: req.PostingDate,
                    EntryType: ResourceEntryType.Usage,
                    Quantity: req.Quantity,
                    UnitCostOverride: req.UnitCostOverride,
                    UnitPriceOverride: req.UnitPriceOverride,
                    ProjectId: prj.Id,
                    TaskCode: taskCode,
                    DocumentNo: docNo,
                    Description: req.Description,
                    PostToGl: true), ct);
                unitCost = resEntry.UnitCost;
                unitPrice = resEntry.UnitPrice;
                glDocNo = resEntry.GlDocNo;
                if (string.IsNullOrEmpty(sourceCode))
                {
                    var res = await db.Resources.AsNoTracking().FirstAsync(x => x.Id == req.SourceId.Value, ct);
                    sourceCode = res.ResourceNo;
                }
            }
            else if (req.SourceKind == ProjectSourceKind.Item && req.SourceId.HasValue)
            {
                var item = await db.Items.AsNoTracking().FirstOrDefaultAsync(x => x.Id == req.SourceId.Value, ct)
                    ?? throw new NotFoundDomainException($"Item #{req.SourceId.Value} not found.");
                unitCost = req.UnitCostOverride ?? item.StandardCost;
                unitPrice = req.UnitPriceOverride ?? item.UnitPrice;
                if (string.IsNullOrEmpty(sourceCode)) sourceCode = item.ItemNo;
            }

            var totalCost = Math.Round(req.Quantity * unitCost, 2, MidpointRounding.ToEven);
            var totalPrice = Math.Round(req.Quantity * unitPrice, 2, MidpointRounding.ToEven);

            var entry = new ProjectLedgerEntry
            {
                EntryNo = entryNo,
                ProjectId = prj.Id,
                TaskCode = taskCode,
                PostingDate = req.PostingDate,
                EntryType = ProjectEntryType.Usage,
                SourceKind = req.SourceKind,
                SourceId = req.SourceId,
                SourceCode = sourceCode,
                Quantity = req.Quantity,
                UnitCost = unitCost,
                TotalCost = totalCost,
                UnitPrice = unitPrice,
                TotalPrice = totalPrice,
                Billable = req.Billable,
                DocumentNo = docNo,
                Description = req.Description.Trim(),
                GlDocNo = glDocNo,
                CreatedBy = caller.Email
            };
            db.ProjectLedgerEntries.Add(entry);
            await db.SaveChangesAsync(ct);
            return entry;
        }, ct);
    }

    public Task<ProjectLedgerEntry> BillUsageAsync(CallerContext caller, int projectId, BillProjectRequest req, CancellationToken ct = default)
    {
        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var prj = await db.Projects.FirstOrDefaultAsync(x => x.Id == projectId, ct)
                ?? throw new NotFoundDomainException($"Project #{projectId} not found.");

            var q = db.ProjectLedgerEntries.Where(x => x.ProjectId == projectId && x.EntryType == ProjectEntryType.Usage && x.Billable && !x.Invoiced);
            if (req.LedgerEntryIds is { Count: > 0 })
                q = q.Where(x => req.LedgerEntryIds.Contains(x.Id));

            var unbilled = await q.ToListAsync(ct);
            if (unbilled.Count == 0)
                throw new ValidationDomainException("No unbilled billable project usage entries found.");

            var totalSales = Math.Round(unbilled.Sum(x => x.TotalPrice), 2, MidpointRounding.ToEven);
            foreach (var u in unbilled) u.Invoiced = true;

            var docNo = await FoundationService.AllocateNextNoAsync(db, "PRJ-INV", req.PostingDate, ct);
            var entryNo = await GlPostingEngine.NextSequenceAsync(db, "prj_ledger_entry", 1, ct);

            var saleEntry = new ProjectLedgerEntry
            {
                EntryNo = entryNo,
                ProjectId = prj.Id,
                TaskCode = unbilled[0].TaskCode,
                PostingDate = req.PostingDate,
                EntryType = ProjectEntryType.Sale,
                SourceKind = ProjectSourceKind.GlAccount,
                SourceCode = prj.ProjectNo,
                Quantity = 1m,
                UnitCost = 0m,
                TotalCost = 0m,
                UnitPrice = totalSales,
                TotalPrice = totalSales,
                Billable = true,
                Invoiced = true,
                DocumentNo = docNo,
                Description = string.IsNullOrWhiteSpace(req.Description) ? $"Project billing ({unbilled.Count} entries)" : req.Description.Trim(),
                CreatedBy = caller.Email
            };
            db.ProjectLedgerEntries.Add(saleEntry);
            await db.SaveChangesAsync(ct);
            return saleEntry;
        }, ct);
    }

    public Task<List<ProjectWipEntry>> ListWipEntriesAsync(CallerContext caller, int projectId, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
            db.ProjectWipEntries.AsNoTracking()
                .Where(x => x.ProjectId == projectId)
                .OrderByDescending(x => x.AsOfDate).ThenByDescending(x => x.Id)
                .ToListAsync(ct), ct);

    public Task<ProjectWipEntry> CalculateWipAsync(CallerContext caller, int projectId, DateOnly asOfDate, bool postToGl = false, CancellationToken ct = default)
    {
        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var prj = await db.Projects.Include(x => x.Tasks).FirstOrDefaultAsync(x => x.Id == projectId, ct)
                ?? throw new NotFoundDomainException($"Project #{projectId} not found.");

            var entries = await db.ProjectLedgerEntries.AsNoTracking()
                .Where(x => x.ProjectId == projectId && x.PostingDate <= asOfDate)
                .ToListAsync(ct);

            var actualCost = Math.Round(entries.Where(x => x.EntryType == ProjectEntryType.Usage).Sum(x => x.TotalCost), 2, MidpointRounding.ToEven);
            var invoicedSales = Math.Round(entries.Where(x => x.EntryType == ProjectEntryType.Sale).Sum(x => x.TotalPrice), 2, MidpointRounding.ToEven);
            var budgetCost = prj.Tasks.Sum(t => t.BudgetCost);
            var contractBillable = prj.Tasks.Sum(t => t.BudgetBillable);
            if (contractBillable <= 0m)
                contractBillable = Math.Round(entries.Where(x => x.EntryType == ProjectEntryType.Usage && x.Billable).Sum(x => x.TotalPrice), 2, MidpointRounding.ToEven);

            decimal recognizedCost;
            decimal recognizedSales;
            switch (prj.WipMethod)
            {
                case WipMethod.CostValue:
                    recognizedSales = invoicedSales;
                    recognizedCost = contractBillable > 0m
                        ? Math.Round(actualCost * Math.Min(1m, invoicedSales / contractBillable), 2, MidpointRounding.ToEven)
                        : 0m;
                    break;
                case WipMethod.SalesValue:
                    recognizedCost = actualCost;
                    recognizedSales = budgetCost > 0m
                        ? Math.Round(contractBillable * Math.Min(1m, actualCost / budgetCost), 2, MidpointRounding.ToEven)
                        : invoicedSales;
                    break;
                case WipMethod.PercentageOfCompletion:
                    var pct = budgetCost > 0m ? Math.Min(1m, actualCost / budgetCost) : (prj.Status == ProjectStatus.Completed ? 1m : 0m);
                    recognizedCost = actualCost;
                    recognizedSales = Math.Round(contractBillable * pct, 2, MidpointRounding.ToEven);
                    break;
                case WipMethod.CompletedContract:
                default:
                    if (prj.Status == ProjectStatus.Completed)
                    {
                        recognizedCost = actualCost;
                        recognizedSales = invoicedSales;
                    }
                    else
                    {
                        recognizedCost = 0m;
                        recognizedSales = 0m;
                    }
                    break;
            }

            var wipBalance = Math.Round((actualCost - recognizedCost) + (recognizedSales - invoicedSales), 2, MidpointRounding.ToEven);

            string? glDocNo = null;
            bool posted = false;
            if (postToGl)
            {
                if (!prj.WipAssetAccountId.HasValue || !prj.WipCostAccountId.HasValue)
                    throw new ValidationDomainException("Project WIP Asset and WIP Cost accounts must be configured to post WIP to G/L.");

                var lastPosted = await db.ProjectWipEntries.AsNoTracking()
                    .Where(x => x.ProjectId == projectId && x.PostedToGl)
                    .OrderByDescending(x => x.Id)
                    .FirstOrDefaultAsync(ct);

                var delta = Math.Round(wipBalance - (lastPosted?.WipBalance ?? 0m), 2, MidpointRounding.ToEven);
                if (delta != 0m)
                {
                    var docNo = await FoundationService.AllocateNextNoAsync(db, "PRJ-WIP", asOfDate, ct);
                    var desc = $"Project WIP recognition ({prj.ProjectNo}) as of {asOfDate:yyyy-MM-dd}";
                    await GlPostingEngine.PostEntriesAsync(db, caller,
                    [
                        new PostingLineInput(10, prj.WipAssetAccountId.Value, asOfDate, asOfDate, docNo, delta, desc, SourceCode: "PRJWIP"),
                        new PostingLineInput(20, prj.WipCostAccountId.Value, asOfDate, asOfDate, docNo, -delta, desc, SourceCode: "PRJWIP")
                    ], ct);
                    glDocNo = docNo;
                    posted = true;
                }
            }

            var wip = new ProjectWipEntry
            {
                ProjectId = prj.Id,
                AsOfDate = asOfDate,
                Method = prj.WipMethod,
                ActualCost = actualCost,
                ContractBillable = contractBillable,
                InvoicedSales = invoicedSales,
                RecognizedCost = recognizedCost,
                RecognizedSales = recognizedSales,
                WipBalance = wipBalance,
                GlDocNo = glDocNo,
                PostedToGl = posted,
                CreatedBy = caller.Email
            };
            db.ProjectWipEntries.Add(wip);
            await db.SaveChangesAsync(ct);
            return wip;
        }, ct);
    }
}
