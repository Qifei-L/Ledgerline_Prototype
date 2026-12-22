using Ledgerline.Core.Persistence;
using Ledgerline.Core.Primitives;
using Ledgerline.Core.Security;
using Ledgerline.Modules.Foundation;
using Ledgerline.Modules.Gl;
using Microsoft.EntityFrameworkCore;

namespace Ledgerline.Modules.Resources;

public sealed record UpsertResourceRequest(
    string? ResourceNo,
    string Name,
    ResourceType Type = ResourceType.Person,
    string BaseUom = "HR",
    decimal DirectUnitCost = 0m,
    decimal IndirectCostPct = 0m,
    decimal UnitPrice = 0m,
    int? CostAccountId = null,
    int? OffsetAccountId = null,
    bool Blocked = false);

public sealed record PostResourceEntryRequest(
    int ResourceId,
    DateOnly PostingDate,
    ResourceEntryType EntryType,
    decimal Quantity,
    decimal? UnitCostOverride = null,
    decimal? UnitPriceOverride = null,
    int? ProjectId = null,
    string? TaskCode = null,
    string? DocumentNo = null,
    string Description = "",
    bool PostToGl = false);

public sealed class ResourcesService(IBookContextFactory factory)
{
    public Task<List<Resource>> ListResourcesAsync(CallerContext caller, ResourceType? type = null, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
        {
            var q = db.Resources.AsNoTracking().AsQueryable();
            if (type.HasValue) q = q.Where(x => x.Type == type.Value);
            return q.OrderBy(x => x.ResourceNo).ToListAsync(ct);
        }, ct);

    public Task<Resource> GetResourceAsync(CallerContext caller, int id, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, async db =>
            await db.Resources.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct)
            ?? throw new NotFoundDomainException($"Resource #{id} not found."), ct);

    public Task<Resource> UpsertResourceAsync(CallerContext caller, int? id, UpsertResourceRequest req, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(req.Name)) throw new ValidationDomainException("Resource name is required.");
        if (req.DirectUnitCost < 0m || req.IndirectCostPct < 0m || req.UnitPrice < 0m)
            throw new ValidationDomainException("Resource costs and prices cannot be negative.");

        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            Resource row;
            if (id.HasValue)
            {
                row = await db.Resources.FirstOrDefaultAsync(x => x.Id == id.Value, ct)
                    ?? throw new NotFoundDomainException($"Resource #{id.Value} not found.");
            }
            else
            {
                var no = string.IsNullOrWhiteSpace(req.ResourceNo)
                    ? await FoundationService.AllocateNextNoAsync(db, "RES", DateOnly.FromDateTime(DateTime.UtcNow), ct)
                    : req.ResourceNo.Trim().ToUpperInvariant();
                if (await db.Resources.AnyAsync(x => x.ResourceNo == no, ct))
                    throw new ConflictDomainException($"Resource '{no}' already exists.");
                row = new Resource { ResourceNo = no, CreatedBy = caller.Email };
                db.Resources.Add(row);
            }

            row.Name = req.Name.Trim();
            row.Type = req.Type;
            row.BaseUom = string.IsNullOrWhiteSpace(req.BaseUom) ? "HR" : req.BaseUom.Trim().ToUpperInvariant();
            row.DirectUnitCost = req.DirectUnitCost;
            row.IndirectCostPct = req.IndirectCostPct;
            row.UnitCost = Math.Round(req.DirectUnitCost * (1m + req.IndirectCostPct / 100m), 6, MidpointRounding.ToEven);
            row.UnitPrice = req.UnitPrice;
            row.CostAccountId = req.CostAccountId;
            row.OffsetAccountId = req.OffsetAccountId;
            row.Blocked = req.Blocked;
            row.Version++;
            await db.SaveChangesAsync(ct);
            return row;
        }, ct);
    }

    public Task<List<ResourceLedgerEntry>> ListLedgerEntriesAsync(CallerContext caller, int? resourceId = null, int? projectId = null, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
        {
            var q = db.ResourceLedgerEntries.AsNoTracking().AsQueryable();
            if (resourceId.HasValue) q = q.Where(x => x.ResourceId == resourceId.Value);
            if (projectId.HasValue) q = q.Where(x => x.ProjectId == projectId.Value);
            return q.OrderByDescending(x => x.PostingDate).ThenByDescending(x => x.EntryNo).ToListAsync(ct);
        }, ct);

    public Task<ResourceLedgerEntry> PostEntryAsync(CallerContext caller, PostResourceEntryRequest req, CancellationToken ct = default)
    {
        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var entry = await PostEntryInTxAsync(db, caller, req, ct);
            await db.SaveChangesAsync(ct);
            return entry;
        }, ct);
    }

    internal static async Task<ResourceLedgerEntry> PostEntryInTxAsync(BookDbContext db, CallerContext caller, PostResourceEntryRequest req, CancellationToken ct = default)
    {
        if (req.Quantity <= 0m) throw new ValidationDomainException("Resource quantity must be positive.");
        var res = await db.Resources.AsNoTracking().FirstOrDefaultAsync(x => x.Id == req.ResourceId, ct)
            ?? throw new NotFoundDomainException($"Resource #{req.ResourceId} not found.");
        if (res.Blocked) throw new ConflictDomainException($"Resource '{res.ResourceNo}' is blocked.");

        var unitCost = req.UnitCostOverride ?? res.UnitCost;
        var unitPrice = req.UnitPriceOverride ?? res.UnitPrice;
        var totalCost = Math.Round(req.Quantity * unitCost, 2, MidpointRounding.ToEven);
        var totalPrice = Math.Round(req.Quantity * unitPrice, 2, MidpointRounding.ToEven);

        var entryNo = await GlPostingEngine.NextSequenceAsync(db, "res_ledger_entry", 1, ct);
        var docNo = string.IsNullOrWhiteSpace(req.DocumentNo)
            ? await FoundationService.AllocateNextNoAsync(db, "RES-JNL", req.PostingDate, ct)
            : req.DocumentNo.Trim();

        string? glDocNo = null;
        if (req.PostToGl && totalCost != 0m && res.CostAccountId.HasValue && res.OffsetAccountId.HasValue)
        {
            var desc = string.IsNullOrWhiteSpace(req.Description) ? $"Resource {req.EntryType}: {res.ResourceNo}" : req.Description.Trim();
            await GlPostingEngine.PostEntriesAsync(db, caller,
            [
                new PostingLineInput(10, res.CostAccountId.Value, req.PostingDate, req.PostingDate, docNo, totalCost, desc, SourceCode: "RESJNL"),
                new PostingLineInput(20, res.OffsetAccountId.Value, req.PostingDate, req.PostingDate, docNo, -totalCost, desc, SourceCode: "RESJNL")
            ], ct);
            glDocNo = docNo;
        }

        var entry = new ResourceLedgerEntry
        {
            EntryNo = entryNo,
            ResourceId = res.Id,
            PostingDate = req.PostingDate,
            EntryType = req.EntryType,
            Quantity = req.Quantity,
            UnitCost = unitCost,
            TotalCost = totalCost,
            UnitPrice = unitPrice,
            TotalPrice = totalPrice,
            ProjectId = req.ProjectId,
            TaskCode = string.IsNullOrWhiteSpace(req.TaskCode) ? null : req.TaskCode.Trim().ToUpperInvariant(),
            DocumentNo = docNo,
            Description = req.Description.Trim(),
            GlDocNo = glDocNo,
            CreatedBy = caller.Email
        };
        db.ResourceLedgerEntries.Add(entry);
        return entry;
    }
}
