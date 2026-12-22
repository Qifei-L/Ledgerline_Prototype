using Ledgerline.Core.Persistence;
using Ledgerline.Core.Primitives;
using Ledgerline.Core.Security;
using Ledgerline.Modules.Bank;
using Ledgerline.Modules.Foundation;
using Ledgerline.Modules.Gl;
using Ledgerline.Modules.Inventory;
using Ledgerline.Modules.Purchases;
using Ledgerline.Modules.Sales;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Ledgerline.Modules;

public sealed record PostingGroupReadinessResult(
    bool HasCoa,
    int BankPostingGroupCount,
    int CustomerPostingGroupCount,
    int VendorPostingGroupCount,
    int InventoryPostingGroupCount,
    int InventoryPostingSetupCount,
    bool HasWildcardInventorySetup,
    string? DefaultBankPostingGroup,
    string? DefaultCustomerPostingGroup,
    string? DefaultVendorPostingGroup,
    string? DefaultInventoryPostingGroup,
    IReadOnlyList<string> MissingItems);

public sealed record PostingGroupBootstrapResult(
    bool CreatedBankGroup,
    bool CreatedCustomerGroup,
    bool CreatedVendorGroup,
    bool CreatedInventoryGroup,
    bool CreatedWildcardInventorySetup,
    bool CreatedDefaultLocation,
    string DefaultBankPostingGroup,
    string DefaultCustomerPostingGroup,
    string DefaultVendorPostingGroup,
    string DefaultInventoryPostingGroup,
    string DefaultLocationCode);

/// <summary>
/// Cross-module one-click Posting Group readiness check & default bootstrapper.
/// Eliminates cold-start friction across Bank, Customer, Vendor, and Inventory posting groups
/// while keeping the underlying BC-style Posting Group tables strictly intact in PostgreSQL.
/// </summary>
public sealed class PostingGroupBootstrapService(IBookContextFactory factory)
{
    public Task<PostingGroupReadinessResult> GetReadinessAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, async db =>
        {
            var hasCoa = await db.GlAccounts.AsNoTracking().AnyAsync(x => x.AccountType == AccountType.Posting, ct);
            var bankGroups = await db.BankPostingGroups.AsNoTracking().OrderBy(x => x.Code).Select(x => x.Code).ToListAsync(ct);
            var custGroups = await db.CustomerPostingGroups.AsNoTracking().OrderBy(x => x.Code).Select(x => x.Code).ToListAsync(ct);
            var vendGroups = await db.VendorPostingGroups.AsNoTracking().OrderBy(x => x.Code).Select(x => x.Code).ToListAsync(ct);
            var invGroups = await db.InventoryPostingGroups.AsNoTracking().OrderBy(x => x.Code).Select(x => x.Code).ToListAsync(ct);
            var invSetups = await db.InventoryPostingSetups.AsNoTracking().ToListAsync(ct);
            var hasWildcard = invSetups.Any(x => x.LocationCode == "*");

            var missing = new List<string>();
            if (!hasCoa) missing.Add("Chart of Accounts (no posting G/L accounts)");
            if (bankGroups.Count == 0) missing.Add("Bank Posting Group");
            if (custGroups.Count == 0) missing.Add("Customer Posting Group");
            if (vendGroups.Count == 0) missing.Add("Vendor Posting Group");
            if (invGroups.Count == 0) missing.Add("Inventory Posting Group");
            if (invSetups.Count == 0) missing.Add("Inventory Posting Setup (matrix)");

            return new PostingGroupReadinessResult(
                hasCoa,
                bankGroups.Count,
                custGroups.Count,
                vendGroups.Count,
                invGroups.Count,
                invSetups.Count,
                hasWildcard,
                bankGroups.FirstOrDefault(c => c == "BANK-POOL") ?? bankGroups.FirstOrDefault(),
                custGroups.FirstOrDefault(c => c == "DOMESTIC") ?? custGroups.FirstOrDefault(),
                vendGroups.FirstOrDefault(c => c == "DOMESTIC") ?? vendGroups.FirstOrDefault(),
                invGroups.FirstOrDefault(c => c == "STD") ?? invGroups.FirstOrDefault(),
                missing);
        }, ct);

    public Task<PostingGroupBootstrapResult> BootstrapDefaultsAsync(CallerContext caller, CancellationToken ct = default)
    {
        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var postingAccts = await db.GlAccounts.AsNoTracking()
                .Where(x => x.AccountType == AccountType.Posting && !x.Blocked)
                .OrderBy(x => x.Code)
                .ToListAsync(ct);

            if (postingAccts.Count == 0)
                throw new ValidationDomainException("No posting G/L accounts found. Seed the Chart of Accounts before bootstrapping default posting groups.");

            GlAccount Pick(string[] preferredCodes, AccountCategory fallbackCategory) =>
                preferredCodes
                    .Select(code => postingAccts.FirstOrDefault(a => a.Code == code))
                    .FirstOrDefault(a => a != null)
                ?? postingAccts.FirstOrDefault(a => a.Category == fallbackCategory)
                ?? postingAccts[0];

            var bankAcct = Pick(["1010", "1000", "1020"], AccountCategory.Assets);
            var arAcct = Pick(["1200", "1100"], AccountCategory.Assets);
            var invAcct = Pick(["1300", "1400"], AccountCategory.Assets);
            var apAcct = Pick(["2000", "2100"], AccountCategory.Liabilities);
            var revAcct = Pick(["4000", "4100"], AccountCategory.Income);
            var cogsAcct = Pick(["5000", "5100"], AccountCategory.CostOfGoodsSold);
            var expAcct = Pick(["6000", "6100", "5000"], AccountCategory.Expense);

            bool createdBank = false, createdCust = false, createdVend = false, createdInvGrp = false, createdWildcard = false, createdMainLoc = false;

            // 1. Bank Pooled Default Posting Group
            const string bankCode = "BANK-POOL";
            if (!await db.BankPostingGroups.AnyAsync(x => x.Code == bankCode, ct))
            {
                db.BankPostingGroups.Add(new BankPostingGroup
                {
                    Code = bankCode,
                    Description = "Pooled Bank Control Account",
                    GlAccountId = bankAcct.Id,
                    Version = 1
                });
                createdBank = true;
            }

            // 2. Customer Default Posting Group
            const string custCode = "DOMESTIC";
            if (!await db.CustomerPostingGroups.AnyAsync(x => x.Code == custCode, ct))
            {
                db.CustomerPostingGroups.Add(new CustomerPostingGroup
                {
                    Code = custCode,
                    Description = "Domestic Customers (Default)",
                    ReceivablesAccountId = arAcct.Id,
                    SalesRevenueAccountId = revAcct.Id,
                    Version = 1
                });
                createdCust = true;
            }

            // 3. Vendor Default Posting Group
            const string vendCode = "DOMESTIC";
            if (!await db.VendorPostingGroups.AnyAsync(x => x.Code == vendCode, ct))
            {
                db.VendorPostingGroups.Add(new VendorPostingGroup
                {
                    Code = vendCode,
                    Description = "Domestic Vendors (Default)",
                    PayablesAccountId = apAcct.Id,
                    DefaultExpenseAccountId = expAcct.Id,
                    Version = 1
                });
                createdVend = true;
            }

            // 4. Inventory Locations ("*" wildcard + "MAIN") + Posting Group ("STD") + Wildcard Matrix ("*", "STD")
            if (!await db.Locations.AnyAsync(x => x.Code == "*", ct))
            {
                db.Locations.Add(new Location { Code = "*", Name = "All Locations (Default)", Version = 1 });
            }
            const string mainLoc = "MAIN";
            if (!await db.Locations.AnyAsync(x => x.Code == mainLoc, ct))
            {
                db.Locations.Add(new Location { Code = mainLoc, Name = "Main Warehouse", Version = 1 });
                createdMainLoc = true;
            }

            const string invCode = "STD";
            if (!await db.InventoryPostingGroups.AnyAsync(x => x.Code == invCode, ct))
            {
                db.InventoryPostingGroups.Add(new InventoryPostingGroup
                {
                    Code = invCode,
                    Description = "Standard Inventory (Default)",
                    Version = 1
                });
                createdInvGrp = true;
            }

            await db.SaveChangesAsync(ct);

            if (!await db.InventoryPostingSetups.AnyAsync(x => x.LocationCode == "*" && x.InventoryPostingGroupCode == invCode, ct))
            {
                db.InventoryPostingSetups.Add(new InventoryPostingSetup
                {
                    LocationCode = "*",
                    InventoryPostingGroupCode = invCode,
                    InventoryAccountId = invAcct.Id,
                    CogsAccountId = cogsAcct.Id,
                    AdjustmentAccountId = cogsAcct.Id,
                    VarianceAccountId = cogsAcct.Id,
                    ExpectedCostAccountId = invAcct.Id,
                    ExpectedCostInterimAccountId = apAcct.Id,
                    Version = 1
                });
                createdWildcard = true;
            }

            var invModSetup = await db.InventoryModuleSetups.FirstOrDefaultAsync(x => x.Id == 1, ct);
            if (invModSetup != null && string.IsNullOrWhiteSpace(invModSetup.DefaultLocationCode))
            {
                invModSetup.DefaultLocationCode = mainLoc;
                invModSetup.Version++;
            }

            await db.SaveChangesAsync(ct);

            return new PostingGroupBootstrapResult(
                createdBank,
                createdCust,
                createdVend,
                createdInvGrp,
                createdWildcard,
                createdMainLoc,
                bankCode,
                custCode,
                vendCode,
                invCode,
                mainLoc);
        }, ct);
    }
}

public static class PostingGroupBootstrapEndpoints
{
    public static RouteGroupBuilder MapPostingGroupBootstrapEndpoints(this RouteGroupBuilder bookGroup, BookCallerResolver resolveCaller)
    {
        var grp = bookGroup.MapGroup("/setup/posting-groups").WithTags("Setup");

        grp.MapGet("/readiness", async (HttpContext ctx, string bookSlug, PostingGroupBootstrapService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetReadinessAsync(await resolveCaller(ctx, bookSlug, ct), ct)));

        grp.MapPost("/bootstrap", async (HttpContext ctx, string bookSlug, PostingGroupBootstrapService svc, CancellationToken ct) =>
            Results.Ok(await svc.BootstrapDefaultsAsync(await resolveCaller(ctx, bookSlug, ct), ct)));

        return bookGroup;
    }
}
