using Ledgerline.Core.Persistence;
using Ledgerline.Core.Primitives;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Ledgerline.Modules.Foundation;

public sealed class ShippingAgent : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string TrackingUrlTemplate { get; set; } = "";
    public bool Active { get; set; } = true;
    public int Version { get; set; } = 1;
}

public sealed class ShippingAgentService : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public string AgentCode { get; set; } = "";
    public string Code { get; set; } = "";
    public string Description { get; set; } = "";
    public int TransitDays { get; set; } = 1;
    public int Version { get; set; } = 1;
}

public sealed class ShipmentMethod : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string Description { get; set; } = "";
    public string IncotermCode { get; set; } = "";
    public int Version { get; set; } = 1;
}

public sealed class ReturnReason : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string Description { get; set; } = "";
    public string DefaultLocationCode { get; set; } = "";
    public bool InventoryValueZero { get; set; }
    public int Version { get; set; } = 1;
}

public sealed class SalespersonPurchaser : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string Email { get; set; } = "";
    public string Phone { get; set; } = "";
    public decimal CommissionPct { get; set; }
    public bool Active { get; set; } = true;
    public int Version { get; set; } = 1;
}

public static class TradeSetupDbExtensions
{
    extension(BookDbContext db)
    {
        public DbSet<ShippingAgent> ShippingAgents => db.Set<ShippingAgent>();
        public DbSet<ShippingAgentService> ShippingAgentServices => db.Set<ShippingAgentService>();
        public DbSet<ShipmentMethod> ShipmentMethods => db.Set<ShipmentMethod>();
        public DbSet<ReturnReason> ReturnReasons => db.Set<ReturnReason>();
        public DbSet<SalespersonPurchaser> Salespeople => db.Set<SalespersonPurchaser>();
    }
}

public sealed class TradeSetupDbConfig : IBookModelConfigurer
{
    public void Configure(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<ShippingAgent>(b =>
        {
            b.ToTable("fnd_shipping_agent");
            b.HasKey(x => x.Id);
            b.Property(x => x.Code).HasMaxLength(32).IsRequired();
            b.Property(x => x.Name).HasMaxLength(160).IsRequired();
            b.Property(x => x.TrackingUrlTemplate).HasMaxLength(300);
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasIndex(x => x.Code).IsUnique();
        });

        modelBuilder.Entity<ShippingAgentService>(b =>
        {
            b.ToTable("fnd_shipping_agent_service");
            b.HasKey(x => x.Id);
            b.Property(x => x.AgentCode).HasMaxLength(32).IsRequired();
            b.Property(x => x.Code).HasMaxLength(32).IsRequired();
            b.Property(x => x.Description).HasMaxLength(200);
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasIndex(x => new { x.AgentCode, x.Code }).IsUnique();
        });

        modelBuilder.Entity<ShipmentMethod>(b =>
        {
            b.ToTable("fnd_shipment_method");
            b.HasKey(x => x.Id);
            b.Property(x => x.Code).HasMaxLength(32).IsRequired();
            b.Property(x => x.Description).HasMaxLength(200);
            b.Property(x => x.IncotermCode).HasMaxLength(16);
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasIndex(x => x.Code).IsUnique();
        });

        modelBuilder.Entity<ReturnReason>(b =>
        {
            b.ToTable("fnd_return_reason");
            b.HasKey(x => x.Id);
            b.Property(x => x.Code).HasMaxLength(32).IsRequired();
            b.Property(x => x.Description).HasMaxLength(200);
            b.Property(x => x.DefaultLocationCode).HasMaxLength(32);
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasIndex(x => x.Code).IsUnique();
        });

        modelBuilder.Entity<SalespersonPurchaser>(b =>
        {
            b.ToTable("fnd_salesperson_purchaser");
            b.HasKey(x => x.Id);
            b.Property(x => x.Code).HasMaxLength(32).IsRequired();
            b.Property(x => x.Name).HasMaxLength(160).IsRequired();
            b.Property(x => x.Email).HasMaxLength(160);
            b.Property(x => x.Phone).HasMaxLength(64);
            b.Property(x => x.CommissionPct).HasPrecision(9, 4);
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasIndex(x => x.Code).IsUnique();
        });
    }
}

public sealed record UpsertShippingAgentRequest(string Code, string Name, string TrackingUrlTemplate = "", bool Active = true);
public sealed record UpsertShippingAgentServiceRequest(string Code, string Description, int TransitDays = 1);
public sealed record UpsertShipmentMethodRequest(string Code, string Description, string IncotermCode = "");
public sealed record UpsertReturnReasonRequest(string Code, string Description, string DefaultLocationCode = "", bool InventoryValueZero = false);
public sealed record UpsertSalespersonRequest(string Code, string Name, string Email = "", string Phone = "", decimal CommissionPct = 0m, bool Active = true);

public sealed class TradeSetupService(IBookContextFactory factory)
{
    public Task<List<ShippingAgent>> ListShippingAgentsAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db => db.ShippingAgents.AsNoTracking().OrderBy(x => x.Code).ToListAsync(ct), ct);

    public Task<ShippingAgent> UpsertShippingAgentAsync(CallerContext caller, UpsertShippingAgentRequest req, CancellationToken ct = default)
    {
        var code = CodeNormalizer.NormalizeCode(req.Code, "shipping_agent_code");
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var row = await db.ShippingAgents.FirstOrDefaultAsync(x => x.Code == code, ct);
            if (row == null) { row = new ShippingAgent { Code = code }; db.ShippingAgents.Add(row); }
            row.Name = req.Name.Trim();
            row.TrackingUrlTemplate = req.TrackingUrlTemplate.Trim();
            row.Active = req.Active;
            row.Version++;
            await db.SaveChangesAsync(ct);
            return row;
        }, ct);
    }

    public Task DeleteShippingAgentAsync(CallerContext caller, string codeRaw, CancellationToken ct = default)
    {
        var code = CodeNormalizer.NormalizeCode(codeRaw, "shipping_agent_code");
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var row = await db.ShippingAgents.FirstOrDefaultAsync(x => x.Code == code, ct)
                ?? throw new NotFoundDomainException($"Shipping agent '{code}' not found.");
            db.ShippingAgents.Remove(row);
            return true;
        }, ct);
    }

    public Task<List<ShippingAgentService>> ListShippingAgentServicesAsync(CallerContext caller, string agentCode, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
        {
            var ac = CodeNormalizer.NormalizeCode(agentCode, "shipping_agent_code");
            return db.ShippingAgentServices.AsNoTracking().Where(x => x.AgentCode == ac).OrderBy(x => x.Code).ToListAsync(ct);
        }, ct);

    public Task<ShippingAgentService> UpsertShippingAgentServiceAsync(CallerContext caller, string agentCode, UpsertShippingAgentServiceRequest req, CancellationToken ct = default)
    {
        var ac = CodeNormalizer.NormalizeCode(agentCode, "shipping_agent_code");
        var code = CodeNormalizer.NormalizeCode(req.Code, "service_code");
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var row = await db.ShippingAgentServices.FirstOrDefaultAsync(x => x.AgentCode == ac && x.Code == code, ct);
            if (row == null) { row = new ShippingAgentService { AgentCode = ac, Code = code }; db.ShippingAgentServices.Add(row); }
            row.Description = req.Description.Trim();
            row.TransitDays = Math.Max(0, req.TransitDays);
            row.Version++;
            await db.SaveChangesAsync(ct);
            return row;
        }, ct);
    }

    public Task DeleteShippingAgentServiceAsync(CallerContext caller, string agentCode, string codeRaw, CancellationToken ct = default)
    {
        var ac = CodeNormalizer.NormalizeCode(agentCode, "shipping_agent_code");
        var code = CodeNormalizer.NormalizeCode(codeRaw, "service_code");
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var row = await db.ShippingAgentServices.FirstOrDefaultAsync(x => x.AgentCode == ac && x.Code == code, ct)
                ?? throw new NotFoundDomainException($"Shipping service '{ac}/{code}' not found.");
            db.ShippingAgentServices.Remove(row);
            return true;
        }, ct);
    }

    public Task<List<ShipmentMethod>> ListShipmentMethodsAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db => db.ShipmentMethods.AsNoTracking().OrderBy(x => x.Code).ToListAsync(ct), ct);

    public Task<ShipmentMethod> UpsertShipmentMethodAsync(CallerContext caller, UpsertShipmentMethodRequest req, CancellationToken ct = default)
    {
        var code = CodeNormalizer.NormalizeCode(req.Code, "shipment_method_code");
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var row = await db.ShipmentMethods.FirstOrDefaultAsync(x => x.Code == code, ct);
            if (row == null) { row = new ShipmentMethod { Code = code }; db.ShipmentMethods.Add(row); }
            row.Description = req.Description.Trim();
            row.IncotermCode = req.IncotermCode.Trim().ToUpperInvariant();
            row.Version++;
            await db.SaveChangesAsync(ct);
            return row;
        }, ct);
    }

    public Task DeleteShipmentMethodAsync(CallerContext caller, string codeRaw, CancellationToken ct = default)
    {
        var code = CodeNormalizer.NormalizeCode(codeRaw, "shipment_method_code");
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var row = await db.ShipmentMethods.FirstOrDefaultAsync(x => x.Code == code, ct)
                ?? throw new NotFoundDomainException($"Shipment method '{code}' not found.");
            db.ShipmentMethods.Remove(row);
            return true;
        }, ct);
    }

    public Task<List<ReturnReason>> ListReturnReasonsAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db => db.ReturnReasons.AsNoTracking().OrderBy(x => x.Code).ToListAsync(ct), ct);

    public Task<ReturnReason> UpsertReturnReasonAsync(CallerContext caller, UpsertReturnReasonRequest req, CancellationToken ct = default)
    {
        var code = CodeNormalizer.NormalizeCode(req.Code, "return_reason_code");
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var row = await db.ReturnReasons.FirstOrDefaultAsync(x => x.Code == code, ct);
            if (row == null) { row = new ReturnReason { Code = code }; db.ReturnReasons.Add(row); }
            row.Description = req.Description.Trim();
            row.DefaultLocationCode = req.DefaultLocationCode.Trim().ToUpperInvariant();
            row.InventoryValueZero = req.InventoryValueZero;
            row.Version++;
            await db.SaveChangesAsync(ct);
            return row;
        }, ct);
    }

    public Task DeleteReturnReasonAsync(CallerContext caller, string codeRaw, CancellationToken ct = default)
    {
        var code = CodeNormalizer.NormalizeCode(codeRaw, "return_reason_code");
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var row = await db.ReturnReasons.FirstOrDefaultAsync(x => x.Code == code, ct)
                ?? throw new NotFoundDomainException($"Return reason '{code}' not found.");
            db.ReturnReasons.Remove(row);
            return true;
        }, ct);
    }

    public Task<List<SalespersonPurchaser>> ListSalespeopleAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db => db.Salespeople.AsNoTracking().OrderBy(x => x.Code).ToListAsync(ct), ct);

    public Task<SalespersonPurchaser> UpsertSalespersonAsync(CallerContext caller, UpsertSalespersonRequest req, CancellationToken ct = default)
    {
        var code = CodeNormalizer.NormalizeCode(req.Code, "salesperson_code");
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var row = await db.Salespeople.FirstOrDefaultAsync(x => x.Code == code, ct);
            if (row == null) { row = new SalespersonPurchaser { Code = code }; db.Salespeople.Add(row); }
            row.Name = req.Name.Trim();
            row.Email = req.Email.Trim();
            row.Phone = req.Phone.Trim();
            row.CommissionPct = req.CommissionPct;
            row.Active = req.Active;
            row.Version++;
            await db.SaveChangesAsync(ct);
            return row;
        }, ct);
    }

    public Task DeleteSalespersonAsync(CallerContext caller, string codeRaw, CancellationToken ct = default)
    {
        var code = CodeNormalizer.NormalizeCode(codeRaw, "salesperson_code");
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var row = await db.Salespeople.FirstOrDefaultAsync(x => x.Code == code, ct)
                ?? throw new NotFoundDomainException($"Salesperson/purchaser '{code}' not found.");
            db.Salespeople.Remove(row);
            return true;
        }, ct);
    }
}

public static class TradeSetupEndpoints
{
    public static RouteGroupBuilder MapTradeSetupEndpoints(this RouteGroupBuilder bookGroup, BookCallerResolver resolveCaller)
    {
        var grp = bookGroup.MapGroup("/trade").WithTags("Trade Setup");

        grp.MapGet("/shipping/agents", async (HttpContext ctx, string bookSlug, TradeSetupService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListShippingAgentsAsync(await resolveCaller(ctx, bookSlug, ct), ct)));
        grp.MapPost("/shipping/agents", async (HttpContext ctx, string bookSlug, UpsertShippingAgentRequest req, TradeSetupService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertShippingAgentAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));
        grp.MapDelete("/shipping/agents/{code}", async (HttpContext ctx, string bookSlug, string code, TradeSetupService svc, CancellationToken ct) =>
        {
            await svc.DeleteShippingAgentAsync(await resolveCaller(ctx, bookSlug, ct), code, ct);
            return Results.NoContent();
        });

        grp.MapGet("/shipping/agents/{agentCode}/services", async (HttpContext ctx, string bookSlug, string agentCode, TradeSetupService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListShippingAgentServicesAsync(await resolveCaller(ctx, bookSlug, ct), agentCode, ct)));
        grp.MapPost("/shipping/agents/{agentCode}/services", async (HttpContext ctx, string bookSlug, string agentCode, UpsertShippingAgentServiceRequest req, TradeSetupService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertShippingAgentServiceAsync(await resolveCaller(ctx, bookSlug, ct), agentCode, req, ct)));
        grp.MapDelete("/shipping/agents/{agentCode}/services/{code}", async (HttpContext ctx, string bookSlug, string agentCode, string code, TradeSetupService svc, CancellationToken ct) =>
        {
            await svc.DeleteShippingAgentServiceAsync(await resolveCaller(ctx, bookSlug, ct), agentCode, code, ct);
            return Results.NoContent();
        });

        grp.MapGet("/shipment-methods", async (HttpContext ctx, string bookSlug, TradeSetupService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListShipmentMethodsAsync(await resolveCaller(ctx, bookSlug, ct), ct)));
        grp.MapPost("/shipment-methods", async (HttpContext ctx, string bookSlug, UpsertShipmentMethodRequest req, TradeSetupService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertShipmentMethodAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));
        grp.MapDelete("/shipment-methods/{code}", async (HttpContext ctx, string bookSlug, string code, TradeSetupService svc, CancellationToken ct) =>
        {
            await svc.DeleteShipmentMethodAsync(await resolveCaller(ctx, bookSlug, ct), code, ct);
            return Results.NoContent();
        });

        grp.MapGet("/return-reasons", async (HttpContext ctx, string bookSlug, TradeSetupService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListReturnReasonsAsync(await resolveCaller(ctx, bookSlug, ct), ct)));
        grp.MapPost("/return-reasons", async (HttpContext ctx, string bookSlug, UpsertReturnReasonRequest req, TradeSetupService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertReturnReasonAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));
        grp.MapDelete("/return-reasons/{code}", async (HttpContext ctx, string bookSlug, string code, TradeSetupService svc, CancellationToken ct) =>
        {
            await svc.DeleteReturnReasonAsync(await resolveCaller(ctx, bookSlug, ct), code, ct);
            return Results.NoContent();
        });

        grp.MapGet("/salespeople", async (HttpContext ctx, string bookSlug, TradeSetupService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListSalespeopleAsync(await resolveCaller(ctx, bookSlug, ct), ct)));
        grp.MapPost("/salespeople", async (HttpContext ctx, string bookSlug, UpsertSalespersonRequest req, TradeSetupService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertSalespersonAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));
        grp.MapDelete("/salespeople/{code}", async (HttpContext ctx, string bookSlug, string code, TradeSetupService svc, CancellationToken ct) =>
        {
            await svc.DeleteSalespersonAsync(await resolveCaller(ctx, bookSlug, ct), code, ct);
            return Results.NoContent();
        });

        return bookGroup;
    }
}
