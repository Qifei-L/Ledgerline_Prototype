using Ledgerline.Core.Persistence;
using Ledgerline.Core.Primitives;
using Ledgerline.Core.Security;
using Ledgerline.Modules.Foundation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Ledgerline.Modules.Purchases;

public sealed class VendorBankAccount : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public int VendorId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string BankName { get; set; } = "";
    public string BankBranchNo { get; set; } = "";
    public string BankAccountNo { get; set; } = "";
    public string Iban { get; set; } = "";
    public string SwiftCode { get; set; } = "";
    public string CurrencyCode { get; set; } = "";
    public bool IsDefault { get; set; }
}

public sealed class VendorAltPostingGroup
{
    public string PrimaryCode { get; set; } = "";
    public string AlternativeCode { get; set; } = "";
}

public sealed record UpsertVendorAltPostingGroupRequest(string PrimaryCode, string AlternativeCode);

internal static class PurchasesMasterExtDbExtensions
{
    extension(BookDbContext db)
    {
        internal DbSet<VendorBankAccount> VendorBankAccounts => db.Set<VendorBankAccount>();
        internal DbSet<VendorAltPostingGroup> VendorAltPostingGroups => db.Set<VendorAltPostingGroup>();
    }
}

public sealed class PurchasesMasterExtDbConfig : IBookModelConfigurer
{
    public void Configure(ModelBuilder mb)
    {
        mb.Entity<VendorBankAccount>(e =>
        {
            e.ToTable("purch_vendor_bank_account");
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.VendorId, x.Code }).IsUnique();
            e.Property(x => x.Code).HasMaxLength(32).IsRequired();
            e.Property(x => x.Name).HasMaxLength(160).IsRequired();
            e.Property(x => x.BankName).HasMaxLength(160);
            e.Property(x => x.BankBranchNo).HasMaxLength(64);
            e.Property(x => x.BankAccountNo).HasMaxLength(80);
            e.Property(x => x.Iban).HasMaxLength(64);
            e.Property(x => x.SwiftCode).HasMaxLength(32);
            e.Property(x => x.CurrencyCode).HasMaxLength(10);
        });

        mb.Entity<VendorAltPostingGroup>(e =>
        {
            e.ToTable("purch_alt_posting_group");
            e.HasKey(x => new { x.PrimaryCode, x.AlternativeCode });
            e.Property(x => x.PrimaryCode).HasMaxLength(32).IsRequired();
            e.Property(x => x.AlternativeCode).HasMaxLength(32).IsRequired();
        });
    }
}

public sealed record UpsertVendorBankAccountRequest(
    string Code,
    string Name,
    string BankName = "",
    string BankBranchNo = "",
    string BankAccountNo = "",
    string Iban = "",
    string SwiftCode = "",
    string CurrencyCode = "",
    bool IsDefault = false);

public sealed class PurchasesMasterExtService(IBookContextFactory factory)
{
    public Task<List<VendorBankAccount>> ListBankAccountsAsync(CallerContext caller, int vendorId, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
            db.VendorBankAccounts.AsNoTracking().Where(x => x.VendorId == vendorId).OrderBy(x => x.Code).ToListAsync(ct), ct);

    public Task<VendorBankAccount> UpsertBankAccountAsync(CallerContext caller, int vendorId, UpsertVendorBankAccountRequest req, CancellationToken ct = default)
    {
        var code = CodeNormalizer.NormalizeCode(req.Code, "vendor_bank_code");
        return factory.WriteBookAsync(caller, false, async db =>
        {
            if (!await db.Vendors.AnyAsync(v => v.Id == vendorId, ct))
                throw new NotFoundDomainException($"Vendor #{vendorId} not found.");
            var row = await db.VendorBankAccounts.FirstOrDefaultAsync(x => x.VendorId == vendorId && x.Code == code, ct);
            if (row == null) { row = new VendorBankAccount { VendorId = vendorId, Code = code }; db.VendorBankAccounts.Add(row); }
            row.Name = req.Name.Trim();
            row.BankName = req.BankName.Trim();
            row.BankBranchNo = req.BankBranchNo.Trim();
            row.BankAccountNo = req.BankAccountNo.Trim();
            row.Iban = req.Iban.Trim();
            row.SwiftCode = req.SwiftCode.Trim();
            row.CurrencyCode = req.CurrencyCode.Trim().ToUpperInvariant();
            row.IsDefault = req.IsDefault;
            await db.SaveChangesAsync(ct);
            return row;
        }, ct);
    }

    public Task DeleteBankAccountAsync(CallerContext caller, int vendorId, string code, CancellationToken ct = default)
    {
        var norm = CodeNormalizer.NormalizeCode(code, "vendor_bank_code");
        return factory.WriteBookAsync(caller, false, async db =>
        {
            var row = await db.VendorBankAccounts.FirstOrDefaultAsync(x => x.VendorId == vendorId && x.Code == norm, ct)
                ?? throw new NotFoundDomainException($"Vendor bank account '{norm}' not found.");
            db.VendorBankAccounts.Remove(row);
            await db.SaveChangesAsync(ct);
            return true;
        }, ct);
    }

    public Task<List<VendorAltPostingGroup>> ListAltPostingGroupsAsync(CallerContext caller, string? primaryCode = null, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
        {
            var q = db.VendorAltPostingGroups.AsNoTracking().AsQueryable();
            if (!string.IsNullOrWhiteSpace(primaryCode))
            {
                var norm = primaryCode.Trim().ToUpperInvariant();
                q = q.Where(x => x.PrimaryCode == norm);
            }
            return q.OrderBy(x => x.PrimaryCode).ThenBy(x => x.AlternativeCode).ToListAsync(ct);
        }, ct);

    public Task<VendorAltPostingGroup> AddAltPostingGroupAsync(CallerContext caller, UpsertVendorAltPostingGroupRequest req, CancellationToken ct = default)
    {
        var p = CodeNormalizer.NormalizeCode(req.PrimaryCode, "primary_code");
        var a = CodeNormalizer.NormalizeCode(req.AlternativeCode, "alternative_code");
        if (p == a) throw new ValidationDomainException("Alternative posting group cannot equal primary posting group.");
        return factory.WriteBookAsync(caller, false, async db =>
        {
            var existing = await db.VendorAltPostingGroups.FirstOrDefaultAsync(x => x.PrimaryCode == p && x.AlternativeCode == a, ct);
            if (existing is not null) return existing;
            var row = new VendorAltPostingGroup { PrimaryCode = p, AlternativeCode = a };
            db.VendorAltPostingGroups.Add(row);
            await db.SaveChangesAsync(ct);
            return row;
        }, ct);
    }

    public Task DeleteAltPostingGroupAsync(CallerContext caller, string primaryCode, string alternativeCode, CancellationToken ct = default)
    {
        var p = CodeNormalizer.NormalizeCode(primaryCode, "primary_code");
        var a = CodeNormalizer.NormalizeCode(alternativeCode, "alternative_code");
        return factory.WriteBookAsync(caller, false, async db =>
        {
            var row = await db.VendorAltPostingGroups.FirstOrDefaultAsync(x => x.PrimaryCode == p && x.AlternativeCode == a, ct)
                ?? throw new NotFoundDomainException($"Alternative posting group link '{p}->{a}' not found.");
            db.VendorAltPostingGroups.Remove(row);
            await db.SaveChangesAsync(ct);
            return true;
        }, ct);
    }
}

public static class PurchasesMasterExtEndpoints
{
    public static RouteGroupBuilder MapPurchasesMasterExtEndpoints(this RouteGroupBuilder bookGroup, BookCallerResolver resolveCaller)
    {
        var g = bookGroup.MapGroup("/purchases/vendors/{vendorId:int}/bank-accounts").WithTags("Vendor Bank Accounts");

        g.MapGet("", async (HttpContext ctx, string bookSlug, int vendorId, PurchasesMasterExtService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListBankAccountsAsync(await resolveCaller(ctx, bookSlug, ct), vendorId, ct)));
        g.MapPost("", async (HttpContext ctx, string bookSlug, int vendorId, UpsertVendorBankAccountRequest req, PurchasesMasterExtService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertBankAccountAsync(await resolveCaller(ctx, bookSlug, ct), vendorId, req, ct)));
        g.MapDelete("/{code}", async (HttpContext ctx, string bookSlug, int vendorId, string code, PurchasesMasterExtService svc, CancellationToken ct) =>
        {
            await svc.DeleteBankAccountAsync(await resolveCaller(ctx, bookSlug, ct), vendorId, code, ct);
            return Results.NoContent();
        });

        var alt = bookGroup.MapGroup("/purchases/alt-posting-groups").WithTags("Vendor Alt Posting Groups");
        alt.MapGet("", async (HttpContext ctx, string bookSlug, string? primaryCode, PurchasesMasterExtService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListAltPostingGroupsAsync(await resolveCaller(ctx, bookSlug, ct), primaryCode, ct)));
        alt.MapPost("", async (HttpContext ctx, string bookSlug, UpsertVendorAltPostingGroupRequest req, PurchasesMasterExtService svc, CancellationToken ct) =>
            Results.Ok(await svc.AddAltPostingGroupAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));
        alt.MapDelete("/{primaryCode}/{alternativeCode}", async (HttpContext ctx, string bookSlug, string primaryCode, string alternativeCode, PurchasesMasterExtService svc, CancellationToken ct) =>
        {
            await svc.DeleteAltPostingGroupAsync(await resolveCaller(ctx, bookSlug, ct), primaryCode, alternativeCode, ct);
            return Results.NoContent();
        });

        return bookGroup;
    }
}
