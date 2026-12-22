using Ledgerline.Core.Persistence;
using Ledgerline.Core.Primitives;
using Ledgerline.Core.Security;
using Ledgerline.Modules.Foundation;
using Ledgerline.Modules.Gl;
using Ledgerline.Modules.Inventory;
using Ledgerline.Modules.Purchases;
using Ledgerline.Modules.Sales;
using Ledgerline.Modules.Tax;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using System.Globalization;
using System.Text;

namespace Ledgerline.Modules;

public sealed record BulkImportRequest(string CsvContent, bool DryRun = true);

public sealed record BulkImportRowError(int RowNumber, string Key, string Error);

public sealed record BulkImportResult(
    string EntityType,
    bool DryRun,
    int TotalRows,
    int InsertedCount,
    int UpdatedCount,
    int ErrorCount,
    IReadOnlyList<BulkImportRowError> Errors);

public sealed record ConfigPackageSnapshot(
    string PackageVersion,
    DateTimeOffset ExportedAt,
    string BookSchema,
    IReadOnlyList<NoSeries> NumberSeries,
    IReadOnlyList<Currency> Currencies,
    IReadOnlyList<Dimension> Dimensions,
    IReadOnlyList<GlAccount> GlAccounts,
    IReadOnlyList<VatBusGroup> VatBusinessGroups,
    IReadOnlyList<VatProdGroup> VatProductGroups,
    IReadOnlyList<Location> Locations,
    IReadOnlyList<CustomerPostingGroup> CustomerPostingGroups,
    IReadOnlyList<VendorPostingGroup> VendorPostingGroups);

public sealed record ConfigPackageImportResult(
    bool DryRun,
    int AccountsUpserted,
    int CurrenciesUpserted,
    int LocationsUpserted,
    int NoSeriesUpserted);

/// <summary>
/// Cross-module Bulk CSV/TSV Importer and BC Configuration Package Export/Import service (L5 Reporting).
/// Respects SystemId vs human-readable NoSeries/Code separation.
/// </summary>
public sealed class BulkAndConfigService(IBookContextFactory factory)
{
    public Task<BulkImportResult> ImportCsvAsync(
        CallerContext caller,
        string entityType,
        BulkImportRequest req,
        CancellationToken ct = default)
    {
        if (!req.DryRun) FoundationService.EnsureWritable(caller);
        var kind = (entityType ?? "").Trim().ToLowerInvariant();
        var rows = ParseCsv(req.CsvContent ?? "");
        if (rows.Count < 2)
            throw new ValidationDomainException("CSV must include a header row and at least one data row.");

        var headers = rows[0].Select(h => h.Trim().ToLowerInvariant()).ToList();
        var dataRows = rows.Skip(1).ToList();

        return kind switch
        {
            "gl-accounts" or "accounts" => ImportGlAccountsAsync(caller, headers, dataRows, req.DryRun, ct),
            "customers" => ImportCustomersAsync(caller, headers, dataRows, req.DryRun, ct),
            "vendors" => ImportVendorsAsync(caller, headers, dataRows, req.DryRun, ct),
            "items" => ImportItemsAsync(caller, headers, dataRows, req.DryRun, ct),
            _ => throw new ValidationDomainException($"Unsupported import entity type '{entityType}'. Supported: gl-accounts, customers, vendors, items.")
        };
    }

    private Task<BulkImportResult> ImportGlAccountsAsync(CallerContext caller, List<string> headers, List<List<string>> dataRows, bool dryRun, CancellationToken ct) =>
        factory.WriteBookAsync(caller, lockBook: !dryRun, async db =>
        {
            var existing = await db.GlAccounts.ToDictionaryAsync(x => x.Code, StringComparer.OrdinalIgnoreCase, ct);
            int ins = 0, upd = 0;
            var errors = new List<BulkImportRowError>();

            for (int i = 0; i < dataRows.Count; i++)
            {
                var r = dataRows[i];
                var accNo = GetCol(headers, r, "accountno", "account_no", "no", "code");
                var name = GetCol(headers, r, "name", "description");
                if (string.IsNullOrWhiteSpace(accNo) || string.IsNullOrWhiteSpace(name))
                {
                    errors.Add(new BulkImportRowError(i + 2, accNo, "AccountNo and Name are required."));
                    continue;
                }

                var catStr = GetCol(headers, r, "category", "accountcategory");
                var cat = Enum.TryParse<AccountCategory>(catStr, true, out var parsedCat) ? parsedCat : AccountCategory.Assets;
                var typeStr = GetCol(headers, r, "accounttype", "type");
                var accType = Enum.TryParse<AccountType>(typeStr, true, out var parsedType) ? parsedType : AccountType.Posting;
                var ib = cat is AccountCategory.Income or AccountCategory.CostOfGoodsSold or AccountCategory.Expense
                    ? IncomeBalance.IncomeStatement : IncomeBalance.BalanceSheet;

                if (existing.TryGetValue(accNo, out var row))
                {
                    upd++;
                    if (!dryRun)
                    {
                        row.Name = name.Trim();
                        row.Category = cat;
                        row.AccountType = accType;
                        row.IncomeBalance = ib;
                        row.Version++;
                    }
                }
                else
                {
                    ins++;
                    if (!dryRun)
                    {
                        var added = new GlAccount
                        {
                            Code = accNo.Trim().ToUpperInvariant(),
                            Name = name.Trim(),
                            Category = cat,
                            AccountType = accType,
                            IncomeBalance = ib,
                            DirectPosting = accType == AccountType.Posting
                        };
                        db.GlAccounts.Add(added);
                        existing[added.Code] = added;
                    }
                }
            }

            if (!dryRun && errors.Count == 0) await db.SaveChangesAsync(ct);
            return new BulkImportResult("gl-accounts", dryRun, dataRows.Count, ins, upd, errors.Count, errors);
        }, ct);

    private Task<BulkImportResult> ImportCustomersAsync(CallerContext caller, List<string> headers, List<List<string>> dataRows, bool dryRun, CancellationToken ct) =>
        factory.WriteBookAsync(caller, lockBook: !dryRun, async db =>
        {
            var existing = await db.Customers.ToDictionaryAsync(x => x.CustomerNo, StringComparer.OrdinalIgnoreCase, ct);
            var defaultGrp = await db.CustomerPostingGroups.AsNoTracking().Select(x => x.Code).FirstOrDefaultAsync(ct) ?? "DOMESTIC";
            int ins = 0, upd = 0;
            var errors = new List<BulkImportRowError>();

            for (int i = 0; i < dataRows.Count; i++)
            {
                var r = dataRows[i];
                var no = GetCol(headers, r, "customerno", "customer_no", "no", "code");
                var name = GetCol(headers, r, "name", "customername");
                if (string.IsNullOrWhiteSpace(no) || string.IsNullOrWhiteSpace(name))
                {
                    errors.Add(new BulkImportRowError(i + 2, no, "CustomerNo and Name are required."));
                    continue;
                }

                var grp = GetCol(headers, r, "postinggroupcode", "posting_group");
                if (string.IsNullOrWhiteSpace(grp)) grp = defaultGrp;
                var email = GetCol(headers, r, "email");
                var phone = GetCol(headers, r, "phone");
                var taxId = GetCol(headers, r, "taxid", "tax_id", "tin");

                if (existing.TryGetValue(no, out var row))
                {
                    upd++;
                    if (!dryRun)
                    {
                        row.Name = name.Trim();
                        row.Email = email;
                        row.Phone = phone;
                        row.TaxId = taxId;
                        row.Version++;
                    }
                }
                else
                {
                    ins++;
                    if (!dryRun)
                    {
                        var added = new Customer
                        {
                            CustomerNo = no.Trim().ToUpperInvariant(),
                            Name = name.Trim(),
                            PostingGroupCode = grp.Trim().ToUpperInvariant(),
                            Email = email,
                            Phone = phone,
                            TaxId = taxId
                        };
                        db.Customers.Add(added);
                        existing[added.CustomerNo] = added;
                    }
                }
            }

            if (!dryRun && errors.Count == 0) await db.SaveChangesAsync(ct);
            return new BulkImportResult("customers", dryRun, dataRows.Count, ins, upd, errors.Count, errors);
        }, ct);

    private Task<BulkImportResult> ImportVendorsAsync(CallerContext caller, List<string> headers, List<List<string>> dataRows, bool dryRun, CancellationToken ct) =>
        factory.WriteBookAsync(caller, lockBook: !dryRun, async db =>
        {
            var existing = await db.Vendors.ToDictionaryAsync(x => x.VendorNo, StringComparer.OrdinalIgnoreCase, ct);
            var defaultGrp = await db.VendorPostingGroups.AsNoTracking().Select(x => x.Code).FirstOrDefaultAsync(ct) ?? "DOMESTIC";
            int ins = 0, upd = 0;
            var errors = new List<BulkImportRowError>();

            for (int i = 0; i < dataRows.Count; i++)
            {
                var r = dataRows[i];
                var no = GetCol(headers, r, "vendorno", "vendor_no", "no", "code");
                var name = GetCol(headers, r, "name", "vendorname");
                if (string.IsNullOrWhiteSpace(no) || string.IsNullOrWhiteSpace(name))
                {
                    errors.Add(new BulkImportRowError(i + 2, no, "VendorNo and Name are required."));
                    continue;
                }

                var grp = GetCol(headers, r, "postinggroupcode", "posting_group");
                if (string.IsNullOrWhiteSpace(grp)) grp = defaultGrp;
                var email = GetCol(headers, r, "email");
                var phone = GetCol(headers, r, "phone");
                var taxId = GetCol(headers, r, "taxid", "tax_id", "tin");

                if (existing.TryGetValue(no, out var row))
                {
                    upd++;
                    if (!dryRun)
                    {
                        row.Name = name.Trim();
                        row.Email = email;
                        row.Phone = phone;
                        row.TaxId = taxId;
                        row.Version++;
                    }
                }
                else
                {
                    ins++;
                    if (!dryRun)
                    {
                        var added = new Vendor
                        {
                            VendorNo = no.Trim().ToUpperInvariant(),
                            Name = name.Trim(),
                            PostingGroupCode = grp.Trim().ToUpperInvariant(),
                            Email = email,
                            Phone = phone,
                            TaxId = taxId
                        };
                        db.Vendors.Add(added);
                        existing[added.VendorNo] = added;
                    }
                }
            }

            if (!dryRun && errors.Count == 0) await db.SaveChangesAsync(ct);
            return new BulkImportResult("vendors", dryRun, dataRows.Count, ins, upd, errors.Count, errors);
        }, ct);

    private Task<BulkImportResult> ImportItemsAsync(CallerContext caller, List<string> headers, List<List<string>> dataRows, bool dryRun, CancellationToken ct) =>
        factory.WriteBookAsync(caller, lockBook: !dryRun, async db =>
        {
            var existing = await db.Items.ToDictionaryAsync(x => x.ItemNo, StringComparer.OrdinalIgnoreCase, ct);
            int ins = 0, upd = 0;
            var errors = new List<BulkImportRowError>();

            for (int i = 0; i < dataRows.Count; i++)
            {
                var r = dataRows[i];
                var no = GetCol(headers, r, "itemno", "item_no", "sku", "no", "code");
                var desc = GetCol(headers, r, "description", "name");
                if (string.IsNullOrWhiteSpace(no) || string.IsNullOrWhiteSpace(desc))
                {
                    errors.Add(new BulkImportRowError(i + 2, no, "ItemNo and Description are required."));
                    continue;
                }

                decimal.TryParse(GetCol(headers, r, "standardcost", "unitcost", "cost"), NumberStyles.Any, CultureInfo.InvariantCulture, out var cost);
                decimal.TryParse(GetCol(headers, r, "unitprice", "price"), NumberStyles.Any, CultureInfo.InvariantCulture, out var price);
                var uom = GetCol(headers, r, "uom", "baseunitofmeasure");
                if (string.IsNullOrWhiteSpace(uom)) uom = "PCS";

                if (existing.TryGetValue(no, out var row))
                {
                    upd++;
                    if (!dryRun)
                    {
                        row.Description = desc.Trim();
                        row.StandardCost = cost;
                        row.UnitPrice = price;
                        row.BaseUnitOfMeasure = uom.Trim().ToUpperInvariant();
                        row.Version++;
                    }
                }
                else
                {
                    ins++;
                    if (!dryRun)
                    {
                        var added = new Item
                        {
                            ItemNo = no.Trim().ToUpperInvariant(),
                            Description = desc.Trim(),
                            BaseUnitOfMeasure = uom.Trim().ToUpperInvariant(),
                            StandardCost = cost,
                            UnitPrice = price,
                            CreatedBy = caller.Email
                        };
                        db.Items.Add(added);
                        existing[added.ItemNo] = added;
                    }
                }
            }

            if (!dryRun && errors.Count == 0) await db.SaveChangesAsync(ct);
            return new BulkImportResult("items", dryRun, dataRows.Count, ins, upd, errors.Count, errors);
        }, ct);

    // ── Configuration Package Export / Import ─────────────────────────────────

    public Task<ConfigPackageSnapshot> ExportConfigPackageAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, async db => new ConfigPackageSnapshot(
            PackageVersion: "1.0",
            ExportedAt: DateTimeOffset.UtcNow,
            BookSchema: caller.BookSchema,
            NumberSeries: await db.NoSeries.AsNoTracking().OrderBy(x => x.Code).ToListAsync(ct),
            Currencies: await db.Currencies.AsNoTracking().OrderBy(x => x.Code).ToListAsync(ct),
            Dimensions: await db.Dimensions.AsNoTracking().OrderBy(x => x.Code).ToListAsync(ct),
            GlAccounts: await db.GlAccounts.AsNoTracking().OrderBy(x => x.Code).ToListAsync(ct),
            VatBusinessGroups: await db.VatBusGroups.AsNoTracking().OrderBy(x => x.Code).ToListAsync(ct),
            VatProductGroups: await db.VatProdGroups.AsNoTracking().OrderBy(x => x.Code).ToListAsync(ct),
            Locations: await db.Locations.AsNoTracking().OrderBy(x => x.Code).ToListAsync(ct),
            CustomerPostingGroups: await db.CustomerPostingGroups.AsNoTracking().OrderBy(x => x.Code).ToListAsync(ct),
            VendorPostingGroups: await db.VendorPostingGroups.AsNoTracking().OrderBy(x => x.Code).ToListAsync(ct)), ct);

    public Task<ConfigPackageImportResult> ImportConfigPackageAsync(
        CallerContext caller,
        ConfigPackageSnapshot pkg,
        bool dryRun = true,
        CancellationToken ct = default)
    {
        if (!dryRun) FoundationService.EnsureWritable(caller);

        return factory.WriteBookAsync(caller, lockBook: !dryRun, async db =>
        {
            int accs = 0, currs = 0, locs = 0, series = 0;

            var existingNoSeries = await db.NoSeries.ToDictionaryAsync(x => x.Code, StringComparer.OrdinalIgnoreCase, ct);
            foreach (var ns in pkg.NumberSeries ?? [])
            {
                if (string.IsNullOrWhiteSpace(ns.Code)) continue;
                series++;
                if (!dryRun && !existingNoSeries.ContainsKey(ns.Code))
                {
                    db.NoSeries.Add(new NoSeries
                    {
                        Code = ns.Code.Trim().ToUpperInvariant(),
                        Description = ns.Description,
                        Prefix = ns.Prefix,
                        PadLength = ns.PadLength,
                        IncrementBy = ns.IncrementBy
                    });
                }
            }

            var existingCurrs = await db.Currencies.ToDictionaryAsync(x => x.Code, StringComparer.OrdinalIgnoreCase, ct);
            foreach (var c in pkg.Currencies ?? [])
            {
                if (string.IsNullOrWhiteSpace(c.Code)) continue;
                currs++;
                if (!dryRun && !existingCurrs.ContainsKey(c.Code))
                {
                    db.Currencies.Add(new Currency
                    {
                        Code = c.Code.Trim().ToUpperInvariant(),
                        Name = c.Name,
                        Symbol = c.Symbol,
                        AmountRoundingPrecision = c.AmountRoundingPrecision
                    });
                }
            }

            var existingLocs = await db.Locations.ToDictionaryAsync(x => x.Code, StringComparer.OrdinalIgnoreCase, ct);
            foreach (var l in pkg.Locations ?? [])
            {
                if (string.IsNullOrWhiteSpace(l.Code)) continue;
                locs++;
                if (!dryRun && !existingLocs.ContainsKey(l.Code))
                {
                    db.Locations.Add(new Location
                    {
                        Code = l.Code.Trim().ToUpperInvariant(),
                        Name = l.Name,
                        Address = l.Address,
                        Blocked = l.Blocked
                    });
                }
            }

            var existingAccs = await db.GlAccounts.ToDictionaryAsync(x => x.Code, StringComparer.OrdinalIgnoreCase, ct);
            foreach (var a in pkg.GlAccounts ?? [])
            {
                if (string.IsNullOrWhiteSpace(a.Code)) continue;
                accs++;
                if (!dryRun && !existingAccs.ContainsKey(a.Code))
                {
                    db.GlAccounts.Add(new GlAccount
                    {
                        Code = a.Code.Trim().ToUpperInvariant(),
                        Name = a.Name,
                        AccountType = a.AccountType,
                        IncomeBalance = a.IncomeBalance,
                        Category = a.Category,
                        DirectPosting = a.DirectPosting
                    });
                }
            }

            if (!dryRun) await db.SaveChangesAsync(ct);
            return new ConfigPackageImportResult(dryRun, accs, currs, locs, series);
        }, ct);
    }

    private static string GetCol(List<string> headers, List<string> row, params string[] names)
    {
        foreach (var n in names)
        {
            var idx = headers.IndexOf(n);
            if (idx >= 0 && idx < row.Count) return row[idx].Trim();
        }
        return "";
    }

    /// <summary>Minimal RFC-4180 CSV parser supporting quoted fields and escaped quotes.</summary>
    private static List<List<string>> ParseCsv(string content)
    {
        var result = new List<List<string>>();
        var row = new List<string>();
        var field = new StringBuilder();
        bool inQuotes = false;

        for (int i = 0; i < content.Length; i++)
        {
            var ch = content[i];
            if (inQuotes)
            {
                if (ch == '"')
                {
                    if (i + 1 < content.Length && content[i + 1] == '"') { field.Append('"'); i++; }
                    else inQuotes = false;
                }
                else field.Append(ch);
            }
            else
            {
                if (ch == '"') inQuotes = true;
                else if (ch == ',' || ch == '\t') { row.Add(field.ToString()); field.Clear(); }
                else if (ch == '\r') { /* ignore */ }
                else if (ch == '\n')
                {
                    row.Add(field.ToString()); field.Clear();
                    if (row.Any(c => !string.IsNullOrWhiteSpace(c))) result.Add(row);
                    row = [];
                }
                else field.Append(ch);
            }
        }
        if (field.Length > 0 || row.Count > 0)
        {
            row.Add(field.ToString());
            if (row.Any(c => !string.IsNullOrWhiteSpace(c))) result.Add(row);
        }
        return result;
    }
}

public static class BulkAndConfigEndpoints
{
    public static RouteGroupBuilder MapBulkAndConfigEndpoints(this RouteGroupBuilder book, BookCallerResolver resolve)
    {
        var g = book.MapGroup("/tools").WithTags("Bulk & Config Tools");

        g.MapPost("/import/{entityType}", async (HttpContext ctx, string bookSlug, string entityType, BulkImportRequest req, BulkAndConfigService svc, CancellationToken ct) =>
            Results.Ok(await svc.ImportCsvAsync(await resolve(ctx, bookSlug, ct), entityType, req, ct)));

        g.MapGet("/config-package/export", async (HttpContext ctx, string bookSlug, BulkAndConfigService svc, CancellationToken ct) =>
            Results.Ok(await svc.ExportConfigPackageAsync(await resolve(ctx, bookSlug, ct), ct)));

        g.MapPost("/config-package/import", async (HttpContext ctx, string bookSlug, bool? dryRun, ConfigPackageSnapshot pkg, BulkAndConfigService svc, CancellationToken ct) =>
            Results.Ok(await svc.ImportConfigPackageAsync(await resolve(ctx, bookSlug, ct), pkg, dryRun ?? true, ct)));

        return book;
    }
}
