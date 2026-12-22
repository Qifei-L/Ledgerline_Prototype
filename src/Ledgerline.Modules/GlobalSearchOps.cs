using Ledgerline.Core.Persistence;
using Ledgerline.Core.Primitives;
using Ledgerline.Modules.Approval;
using Ledgerline.Modules.Assets;
using Ledgerline.Modules.Bank;
using Ledgerline.Modules.Foundation;
using Ledgerline.Modules.Gl;
using Ledgerline.Modules.Inventory;
using Ledgerline.Modules.Projects;
using Ledgerline.Modules.Purchases;
using Ledgerline.Modules.Sales;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Ledgerline.Modules;

public sealed record GlobalSearchHit(string EntityType, int Id, Guid SystemId, string Code, string Title, string? Subtitle);

public sealed record BookOperationalSummary(
    int GlAccountCount,
    int CustomerCount,
    int VendorCount,
    int ItemCount,
    int FixedAssetCount,
    int BankAccountCount,
    int OpenSalesDocumentCount,
    int OpenPurchaseDocumentCount,
    int PendingApprovalCount,
    int UnreadNotificationCount);

/// <summary>
/// Cross-module global search and book operational summary placed at module-host root
/// so L1 Foundation remains strictly zero-dependency in the 5-layer DAG.
/// </summary>
public sealed class GlobalSearchService(IBookContextFactory factory)
{
    public Task<List<GlobalSearchHit>> SearchAsync(CallerContext caller, string query, int limit = 25, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, async db =>
        {
            var q = (query ?? "").Trim();
            if (string.IsNullOrWhiteSpace(q)) return new List<GlobalSearchHit>();
            var cap = Math.Clamp(limit, 1, 100);
            var perBucket = Math.Max(5, cap / 4);
            var pattern = $"%{q}%";

            var hits = new List<GlobalSearchHit>();

            var accounts = await db.Set<GlAccount>().AsNoTracking()
                .Where(x => EF.Functions.ILike(x.Code, pattern) || EF.Functions.ILike(x.Name, pattern))
                .OrderBy(x => x.Code).Take(perBucket).ToListAsync(ct);
            hits.AddRange(accounts.Select(x => new GlobalSearchHit("GL_ACCOUNT", x.Id, x.SystemId, x.Code, x.Name, x.Category.ToString())));

            var customers = await db.Set<Customer>().AsNoTracking()
                .Where(x => EF.Functions.ILike(x.CustomerNo, pattern) || EF.Functions.ILike(x.Name, pattern))
                .OrderBy(x => x.CustomerNo).Take(perBucket).ToListAsync(ct);
            hits.AddRange(customers.Select(x => new GlobalSearchHit("CUSTOMER", x.Id, x.SystemId, x.CustomerNo, x.Name, x.CurrencyCode)));

            var vendors = await db.Set<Vendor>().AsNoTracking()
                .Where(x => EF.Functions.ILike(x.VendorNo, pattern) || EF.Functions.ILike(x.Name, pattern))
                .OrderBy(x => x.VendorNo).Take(perBucket).ToListAsync(ct);
            hits.AddRange(vendors.Select(x => new GlobalSearchHit("VENDOR", x.Id, x.SystemId, x.VendorNo, x.Name, x.CurrencyCode)));

            var items = await db.Set<Item>().AsNoTracking()
                .Where(x => EF.Functions.ILike(x.ItemNo, pattern) || EF.Functions.ILike(x.Description, pattern))
                .OrderBy(x => x.ItemNo).Take(perBucket).ToListAsync(ct);
            hits.AddRange(items.Select(x => new GlobalSearchHit("ITEM", x.Id, x.SystemId, x.ItemNo, x.Description, x.BaseUnitOfMeasure)));

            var assets = await db.Set<FixedAsset>().AsNoTracking()
                .Where(x => EF.Functions.ILike(x.AssetNo, pattern) || EF.Functions.ILike(x.Description, pattern))
                .OrderBy(x => x.AssetNo).Take(perBucket).ToListAsync(ct);
            hits.AddRange(assets.Select(x => new GlobalSearchHit("FIXED_ASSET", x.Id, x.SystemId, x.AssetNo, x.Description, x.Status.ToString())));

            var projects = await db.Set<Project>().AsNoTracking()
                .Where(x => EF.Functions.ILike(x.ProjectNo, pattern) || EF.Functions.ILike(x.Name, pattern))
                .OrderBy(x => x.ProjectNo).Take(perBucket).ToListAsync(ct);
            hits.AddRange(projects.Select(x => new GlobalSearchHit("PROJECT", x.Id, x.SystemId, x.ProjectNo, x.Name, x.Status.ToString())));

            var banks = await db.Set<BankAccount>().AsNoTracking()
                .Where(x => EF.Functions.ILike(x.Code, pattern) || EF.Functions.ILike(x.Name, pattern))
                .OrderBy(x => x.Code).Take(perBucket).ToListAsync(ct);
            hits.AddRange(banks.Select(x => new GlobalSearchHit("BANK_ACCOUNT", x.Id, x.SystemId, x.Code, x.Name, x.CurrencyCode)));

            var salesDocs = await db.Set<SalesDocument>().AsNoTracking()
                .Where(x => EF.Functions.ILike(x.DocumentNo, pattern))
                .OrderByDescending(x => x.PostingDate).Take(perBucket).ToListAsync(ct);
            hits.AddRange(salesDocs.Select(x => new GlobalSearchHit("SALES_DOCUMENT", x.Id, x.SystemId, x.DocumentNo, x.DocumentType.ToString(), x.Status.ToString())));

            var purchDocs = await db.Set<PurchaseDocument>().AsNoTracking()
                .Where(x => EF.Functions.ILike(x.DocumentNo, pattern))
                .OrderByDescending(x => x.PostingDate).Take(perBucket).ToListAsync(ct);
            hits.AddRange(purchDocs.Select(x => new GlobalSearchHit("PURCHASE_DOCUMENT", x.Id, x.SystemId, x.DocumentNo, x.DocumentType.ToString(), x.Status.ToString())));

            return hits.Take(cap).ToList();
        }, ct);

    public Task<BookOperationalSummary> GetOperationalSummaryAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, async db =>
        {
            var email = caller.Email.Trim().ToLowerInvariant();
            return new BookOperationalSummary(
                GlAccountCount: await db.Set<GlAccount>().AsNoTracking().CountAsync(ct),
                CustomerCount: await db.Set<Customer>().AsNoTracking().CountAsync(ct),
                VendorCount: await db.Set<Vendor>().AsNoTracking().CountAsync(ct),
                ItemCount: await db.Set<Item>().AsNoTracking().CountAsync(ct),
                FixedAssetCount: await db.Set<FixedAsset>().AsNoTracking().CountAsync(ct),
                BankAccountCount: await db.Set<BankAccount>().AsNoTracking().CountAsync(ct),
                OpenSalesDocumentCount: await db.Set<SalesDocument>().AsNoTracking().CountAsync(x => x.Status == SalesDocStatus.Draft, ct),
                OpenPurchaseDocumentCount: await db.Set<PurchaseDocument>().AsNoTracking().CountAsync(x => x.Status == PurchaseDocStatus.Draft, ct),
                PendingApprovalCount: await db.Set<ApprovalRequest>().AsNoTracking().CountAsync(x => x.Status == ApprovalStatus.Pending, ct),
                UnreadNotificationCount: await db.Set<UserNotification>().AsNoTracking().CountAsync(x => (x.RecipientEmail == email || x.RecipientEmail == "*") && !x.IsRead, ct));
        }, ct);
}

public static class GlobalSearchEndpoints
{
    public static RouteGroupBuilder MapGlobalSearchEndpoints(this RouteGroupBuilder bookGroup, BookCallerResolver resolveCaller)
    {
        bookGroup.MapGet("/search", async (HttpContext ctx, string bookSlug, string q, int? limit, GlobalSearchService svc, CancellationToken ct) =>
            Results.Ok(await svc.SearchAsync(await resolveCaller(ctx, bookSlug, ct), q, limit ?? 25, ct)))
            .WithTags("Platform");

        bookGroup.MapGet("/system/summary", async (HttpContext ctx, string bookSlug, GlobalSearchService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetOperationalSummaryAsync(await resolveCaller(ctx, bookSlug, ct), ct)))
            .WithTags("Platform");

        return bookGroup;
    }
}
