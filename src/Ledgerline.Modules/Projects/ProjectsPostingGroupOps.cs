using Ledgerline.Core.Persistence;
using Ledgerline.Core.Primitives;
using Ledgerline.Core.Security;
using Ledgerline.Modules.Foundation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Ledgerline.Modules.Projects;

public sealed class ProjectPostingGroup : IHasSystemId
{
    public int Id { get; set; }
    public Guid SystemId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public int? WipCostsAccountId { get; set; }
    public int? WipAccruedCostsAccountId { get; set; }
    public int? WipSalesAccountId { get; set; }
    public int? WipAccruedSalesAccountId { get; set; }
    public int? ItemCostsAppliedAccountId { get; set; }
    public int? ResourceCostsAppliedAccountId { get; set; }
    public int? GlCostsAppliedAccountId { get; set; }
    public int? GlExpenseAccContractId { get; set; }
    public int? CostsAdjustmentAccountId { get; set; }
    public int? SalesAdjustmentAccountId { get; set; }
    public bool Active { get; set; } = true;
    public int Version { get; set; } = 1;
}

public static class ProjectsPostingGroupDbExtensions
{
    extension(BookDbContext db)
    {
        public DbSet<ProjectPostingGroup> ProjectPostingGroups => db.Set<ProjectPostingGroup>();
    }
}

public sealed class ProjectsPostingGroupDbConfig : IBookModelConfigurer
{
    public void Configure(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<ProjectPostingGroup>(b =>
        {
            b.ToTable("prj_posting_group");
            b.HasKey(x => x.Id);
            b.Property(x => x.Code).HasMaxLength(32).IsRequired();
            b.Property(x => x.Description).HasMaxLength(200);
            b.HasIndex(x => x.Code).IsUnique();
            b.Property(x => x.Version).IsConcurrencyToken();
        });
    }
}

public sealed record UpsertProjectPostingGroupRequest(
    string Code,
    string Description,
    int? WipCostsAccountId,
    int? WipAccruedCostsAccountId,
    int? WipSalesAccountId,
    int? WipAccruedSalesAccountId,
    int? ItemCostsAppliedAccountId,
    int? ResourceCostsAppliedAccountId,
    int? GlCostsAppliedAccountId,
    int? GlExpenseAccContractId,
    int? CostsAdjustmentAccountId,
    int? SalesAdjustmentAccountId,
    bool Active = true);

public sealed class ProjectsPostingGroupService(IBookContextFactory factory)
{
    public Task<List<ProjectPostingGroup>> ListAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
            db.ProjectPostingGroups.AsNoTracking().OrderBy(x => x.Code).ToListAsync(ct), ct);

    public Task<ProjectPostingGroup> UpsertAsync(CallerContext caller, UpsertProjectPostingGroupRequest req, CancellationToken ct = default)
    {
        var code = req.Code.Trim().ToUpperInvariant();
        if (string.IsNullOrWhiteSpace(code)) throw new ValidationDomainException("ProjectPostingGroup Code is required.");

        return factory.WriteBookAsync(caller, false, async db =>
        {
            var row = await db.ProjectPostingGroups.FirstOrDefaultAsync(x => x.Code == code, ct);
            if (row is null)
            {
                row = new ProjectPostingGroup { Code = code };
                db.ProjectPostingGroups.Add(row);
            }
            row.Description = req.Description.Trim();
            row.WipCostsAccountId = req.WipCostsAccountId;
            row.WipAccruedCostsAccountId = req.WipAccruedCostsAccountId;
            row.WipSalesAccountId = req.WipSalesAccountId;
            row.WipAccruedSalesAccountId = req.WipAccruedSalesAccountId;
            row.ItemCostsAppliedAccountId = req.ItemCostsAppliedAccountId;
            row.ResourceCostsAppliedAccountId = req.ResourceCostsAppliedAccountId;
            row.GlCostsAppliedAccountId = req.GlCostsAppliedAccountId;
            row.GlExpenseAccContractId = req.GlExpenseAccContractId;
            row.CostsAdjustmentAccountId = req.CostsAdjustmentAccountId;
            row.SalesAdjustmentAccountId = req.SalesAdjustmentAccountId;
            row.Active = req.Active;
            row.Version++;
            await db.SaveChangesAsync(ct);
            return row;
        }, ct);
    }
}

public static class ProjectsPostingGroupEndpoints
{
    public static RouteGroupBuilder MapProjectsPostingGroupEndpoints(this RouteGroupBuilder bookGroup, BookCallerResolver resolveCaller)
    {
        var g = bookGroup.MapGroup("/projects/posting-groups").WithTags("Projects Posting Groups");
        g.MapGet("/", async (HttpContext ctx, string bookSlug, ProjectsPostingGroupService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListAsync(await resolveCaller(ctx, bookSlug, ct), ct)));
        g.MapPost("/", async (HttpContext ctx, string bookSlug, UpsertProjectPostingGroupRequest req, ProjectsPostingGroupService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));
        return bookGroup;
    }
}
