using Ledgerline.Core.Persistence;
using Ledgerline.Core.Primitives;
using Ledgerline.Core.Security;
using Ledgerline.Modules.Foundation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Ledgerline.Modules.Sales;

public sealed class CustomerShipToAddress : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public int CustomerId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string Address { get; set; } = "";
    public string Address2 { get; set; } = "";
    public string City { get; set; } = "";
    public string CountryCode { get; set; } = "";
    public string PostalCode { get; set; } = "";
    public string Contact { get; set; } = "";
    public string Phone { get; set; } = "";
    public string Email { get; set; } = "";
    public string LocationCode { get; set; } = "";
    public string ShipmentMethodCode { get; set; } = "";
    public bool IsDefault { get; set; }
}

public sealed class CustomerAltPostingGroup
{
    public string PrimaryCode { get; set; } = "";
    public string AlternativeCode { get; set; } = "";
}

public sealed record UpsertAltPostingGroupRequest(string PrimaryCode, string AlternativeCode);

internal static class SalesMasterExtDbExtensions
{
    extension(BookDbContext db)
    {
        internal DbSet<CustomerShipToAddress> CustomerShipToAddresses => db.Set<CustomerShipToAddress>();
        internal DbSet<CustomerAltPostingGroup> CustomerAltPostingGroups => db.Set<CustomerAltPostingGroup>();
    }
}

public sealed class SalesMasterExtDbConfig : IBookModelConfigurer
{
    public void Configure(ModelBuilder mb)
    {
        mb.Entity<CustomerShipToAddress>(e =>
        {
            e.ToTable("sales_customer_ship_to_address");
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.CustomerId, x.Code }).IsUnique();
            e.Property(x => x.Code).HasMaxLength(32).IsRequired();
            e.Property(x => x.Name).HasMaxLength(160).IsRequired();
            e.Property(x => x.Address).HasMaxLength(300);
            e.Property(x => x.Address2).HasMaxLength(300);
            e.Property(x => x.City).HasMaxLength(100);
            e.Property(x => x.CountryCode).HasMaxLength(10);
            e.Property(x => x.PostalCode).HasMaxLength(32);
            e.Property(x => x.Contact).HasMaxLength(120);
            e.Property(x => x.Phone).HasMaxLength(40);
            e.Property(x => x.Email).HasMaxLength(160);
            e.Property(x => x.LocationCode).HasMaxLength(32);
            e.Property(x => x.ShipmentMethodCode).HasMaxLength(32);
        });

        mb.Entity<CustomerAltPostingGroup>(e =>
        {
            e.ToTable("sales_alt_posting_group");
            e.HasKey(x => new { x.PrimaryCode, x.AlternativeCode });
            e.Property(x => x.PrimaryCode).HasMaxLength(32).IsRequired();
            e.Property(x => x.AlternativeCode).HasMaxLength(32).IsRequired();
        });
    }
}

public sealed record UpsertShipToAddressRequest(
    string Code,
    string Name,
    string Address = "",
    string Address2 = "",
    string City = "",
    string CountryCode = "",
    string PostalCode = "",
    string Contact = "",
    string Phone = "",
    string Email = "",
    string LocationCode = "",
    string ShipmentMethodCode = "",
    bool IsDefault = false);

public sealed class SalesMasterExtService(IBookContextFactory factory)
{
    public Task<List<CustomerShipToAddress>> ListShipToAddressesAsync(CallerContext caller, int customerId, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
            db.CustomerShipToAddresses.AsNoTracking().Where(x => x.CustomerId == customerId).OrderBy(x => x.Code).ToListAsync(ct), ct);

    public Task<CustomerShipToAddress> UpsertShipToAddressAsync(CallerContext caller, int customerId, UpsertShipToAddressRequest req, CancellationToken ct = default)
    {
        var code = CodeNormalizer.NormalizeCode(req.Code, "ship_to_code");
        return factory.WriteBookAsync(caller, false, async db =>
        {
            if (!await db.Customers.AnyAsync(c => c.Id == customerId, ct))
                throw new NotFoundDomainException($"Customer #{customerId} not found.");
            var row = await db.CustomerShipToAddresses.FirstOrDefaultAsync(x => x.CustomerId == customerId && x.Code == code, ct);
            if (row == null) { row = new CustomerShipToAddress { CustomerId = customerId, Code = code }; db.CustomerShipToAddresses.Add(row); }
            row.Name = req.Name.Trim();
            row.Address = req.Address.Trim();
            row.Address2 = req.Address2.Trim();
            row.City = req.City.Trim();
            row.CountryCode = req.CountryCode.Trim().ToUpperInvariant();
            row.PostalCode = req.PostalCode.Trim();
            row.Contact = req.Contact.Trim();
            row.Phone = req.Phone.Trim();
            row.Email = req.Email.Trim();
            row.LocationCode = req.LocationCode.Trim().ToUpperInvariant();
            row.ShipmentMethodCode = req.ShipmentMethodCode.Trim().ToUpperInvariant();
            row.IsDefault = req.IsDefault;
            await db.SaveChangesAsync(ct);
            return row;
        }, ct);
    }

    public Task DeleteShipToAddressAsync(CallerContext caller, int customerId, string code, CancellationToken ct = default)
    {
        var norm = CodeNormalizer.NormalizeCode(code, "ship_to_code");
        return factory.WriteBookAsync(caller, false, async db =>
        {
            var row = await db.CustomerShipToAddresses.FirstOrDefaultAsync(x => x.CustomerId == customerId && x.Code == norm, ct)
                ?? throw new NotFoundDomainException($"Ship-to address '{norm}' not found.");
            db.CustomerShipToAddresses.Remove(row);
            await db.SaveChangesAsync(ct);
            return true;
        }, ct);
    }

    public Task<List<CustomerAltPostingGroup>> ListAltPostingGroupsAsync(CallerContext caller, string? primaryCode = null, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
        {
            var q = db.CustomerAltPostingGroups.AsNoTracking().AsQueryable();
            if (!string.IsNullOrWhiteSpace(primaryCode))
            {
                var norm = primaryCode.Trim().ToUpperInvariant();
                q = q.Where(x => x.PrimaryCode == norm);
            }
            return q.OrderBy(x => x.PrimaryCode).ThenBy(x => x.AlternativeCode).ToListAsync(ct);
        }, ct);

    public Task<CustomerAltPostingGroup> AddAltPostingGroupAsync(CallerContext caller, UpsertAltPostingGroupRequest req, CancellationToken ct = default)
    {
        var p = CodeNormalizer.NormalizeCode(req.PrimaryCode, "primary_code");
        var a = CodeNormalizer.NormalizeCode(req.AlternativeCode, "alternative_code");
        if (p == a) throw new ValidationDomainException("Alternative posting group cannot equal primary posting group.");
        return factory.WriteBookAsync(caller, false, async db =>
        {
            var existing = await db.CustomerAltPostingGroups.FirstOrDefaultAsync(x => x.PrimaryCode == p && x.AlternativeCode == a, ct);
            if (existing is not null) return existing;
            var row = new CustomerAltPostingGroup { PrimaryCode = p, AlternativeCode = a };
            db.CustomerAltPostingGroups.Add(row);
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
            var row = await db.CustomerAltPostingGroups.FirstOrDefaultAsync(x => x.PrimaryCode == p && x.AlternativeCode == a, ct)
                ?? throw new NotFoundDomainException($"Alternative posting group link '{p}->{a}' not found.");
            db.CustomerAltPostingGroups.Remove(row);
            await db.SaveChangesAsync(ct);
            return true;
        }, ct);
    }
}

public static class SalesMasterExtEndpoints
{
    public static RouteGroupBuilder MapSalesMasterExtEndpoints(this RouteGroupBuilder bookGroup, BookCallerResolver resolveCaller)
    {
        var g = bookGroup.MapGroup("/sales/customers/{customerId:int}/ship-to-addresses").WithTags("Customer Ship-To Addresses");

        g.MapGet("", async (HttpContext ctx, string bookSlug, int customerId, SalesMasterExtService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListShipToAddressesAsync(await resolveCaller(ctx, bookSlug, ct), customerId, ct)));
        g.MapPost("", async (HttpContext ctx, string bookSlug, int customerId, UpsertShipToAddressRequest req, SalesMasterExtService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertShipToAddressAsync(await resolveCaller(ctx, bookSlug, ct), customerId, req, ct)));
        g.MapDelete("/{code}", async (HttpContext ctx, string bookSlug, int customerId, string code, SalesMasterExtService svc, CancellationToken ct) =>
        {
            await svc.DeleteShipToAddressAsync(await resolveCaller(ctx, bookSlug, ct), customerId, code, ct);
            return Results.NoContent();
        });

        var alt = bookGroup.MapGroup("/sales/alt-posting-groups").WithTags("Customer Alt Posting Groups");
        alt.MapGet("", async (HttpContext ctx, string bookSlug, string? primaryCode, SalesMasterExtService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListAltPostingGroupsAsync(await resolveCaller(ctx, bookSlug, ct), primaryCode, ct)));
        alt.MapPost("", async (HttpContext ctx, string bookSlug, UpsertAltPostingGroupRequest req, SalesMasterExtService svc, CancellationToken ct) =>
            Results.Ok(await svc.AddAltPostingGroupAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));
        alt.MapDelete("/{primaryCode}/{alternativeCode}", async (HttpContext ctx, string bookSlug, string primaryCode, string alternativeCode, SalesMasterExtService svc, CancellationToken ct) =>
        {
            await svc.DeleteAltPostingGroupAsync(await resolveCaller(ctx, bookSlug, ct), primaryCode, alternativeCode, ct);
            return Results.NoContent();
        });

        return bookGroup;
    }
}
