using Ledgerline.Core.Persistence;
using Ledgerline.Core.Primitives;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Ledgerline.Modules.Approval;

public sealed class ApprovalUserGroup : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public int Version { get; set; } = 1;
    public List<ApprovalUserGroupMember> Members { get; set; } = [];
}

public sealed class ApprovalUserGroupMember
{
    public int Id { get; set; }
    public int GroupId { get; set; }
    public int UserId { get; set; }
    public int Sequence { get; set; } = 1;
    public ApprovalUserGroup? Group { get; set; }
}

public sealed class ApprovalComment : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public int ApprovalRequestId { get; set; }
    public int AuthorUserId { get; set; }
    public string AuthorEmail { get; set; } = "";
    public string Body { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public static class ApprovalExtendedDbExtensions
{
    extension(BookDbContext db)
    {
        public DbSet<ApprovalUserGroup> ApprovalUserGroups => db.Set<ApprovalUserGroup>();
        public DbSet<ApprovalUserGroupMember> ApprovalUserGroupMembers => db.Set<ApprovalUserGroupMember>();
        public DbSet<ApprovalComment> ApprovalComments => db.Set<ApprovalComment>();
    }
}

public sealed class ApprovalExtendedDbConfig : IBookModelConfigurer
{
    public void Configure(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<ApprovalUserGroup>(b =>
        {
            b.ToTable("approval_user_group");
            b.HasKey(x => x.Id);
            b.Property(x => x.Code).HasMaxLength(32).IsRequired();
            b.Property(x => x.Name).HasMaxLength(160).IsRequired();
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasIndex(x => x.Code).IsUnique();
            b.HasMany(x => x.Members).WithOne(m => m.Group).HasForeignKey(m => m.GroupId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ApprovalUserGroupMember>(b =>
        {
            b.ToTable("approval_user_group_member");
            b.HasKey(x => x.Id);
            b.HasIndex(x => new { x.GroupId, x.UserId }).IsUnique();
        });

        modelBuilder.Entity<ApprovalComment>(b =>
        {
            b.ToTable("approval_comment");
            b.HasKey(x => x.Id);
            b.Property(x => x.AuthorEmail).HasMaxLength(160);
            b.Property(x => x.Body).HasMaxLength(1000).IsRequired();
            b.HasIndex(x => x.ApprovalRequestId);
        });
    }
}

public sealed record UpsertApprovalUserGroupRequest(string Code, string Name);
public sealed record AddApprovalGroupMemberRequest(int UserId, int Sequence = 1);
public sealed record AddApprovalCommentRequest(string Body);
public sealed record ApprovalCuesSummary(int PendingForMe, int OverdueForMe, int SubmittedByMePending, int ApprovedLast7Days);

public sealed class ApprovalExtendedService(IBookContextFactory factory)
{
    private static void EnsureWritable(CallerContext caller)
    {
        if (caller.ReadOnly)
            throw new PermissionDeniedDomainException("Read-only users cannot modify approval workflows.");
    }

    public Task<List<ApprovalUserGroup>> ListUserGroupsAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
            db.ApprovalUserGroups.AsNoTracking().Include(x => x.Members.OrderBy(m => m.Sequence)).OrderBy(x => x.Code).ToListAsync(ct), ct);

    public Task<ApprovalUserGroup> UpsertUserGroupAsync(CallerContext caller, UpsertApprovalUserGroupRequest req, CancellationToken ct = default)
    {
        var code = CodeNormalizer.NormalizeCode(req.Code, "approval_group_code");
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var row = await db.ApprovalUserGroups.Include(x => x.Members).FirstOrDefaultAsync(x => x.Code == code, ct);
            if (row == null) { row = new ApprovalUserGroup { Code = code }; db.ApprovalUserGroups.Add(row); }
            row.Name = req.Name.Trim();
            row.Version++;
            await db.SaveChangesAsync(ct);
            return row;
        }, ct);
    }

    public Task DeleteUserGroupAsync(CallerContext caller, int id, CancellationToken ct = default)
    {
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var row = await db.ApprovalUserGroups.FirstOrDefaultAsync(x => x.Id == id, ct)
                ?? throw new NotFoundDomainException($"Approval user group #{id} not found.");
            db.ApprovalUserGroups.Remove(row);
            return true;
        }, ct);
    }

    public Task<ApprovalUserGroupMember> AddGroupMemberAsync(CallerContext caller, int groupId, AddApprovalGroupMemberRequest req, CancellationToken ct = default)
    {
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            if (!await db.ApprovalUserGroups.AnyAsync(g => g.Id == groupId, ct))
                throw new NotFoundDomainException($"Approval user group #{groupId} not found.");
            var existing = await db.ApprovalUserGroupMembers.FirstOrDefaultAsync(m => m.GroupId == groupId && m.UserId == req.UserId, ct);
            if (existing != null)
            {
                existing.Sequence = req.Sequence;
                await db.SaveChangesAsync(ct);
                return existing;
            }
            var mem = new ApprovalUserGroupMember { GroupId = groupId, UserId = req.UserId, Sequence = req.Sequence };
            db.ApprovalUserGroupMembers.Add(mem);
            await db.SaveChangesAsync(ct);
            return mem;
        }, ct);
    }

    public Task RemoveGroupMemberAsync(CallerContext caller, int groupId, int userId, CancellationToken ct = default)
    {
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var mem = await db.ApprovalUserGroupMembers.FirstOrDefaultAsync(m => m.GroupId == groupId && m.UserId == userId, ct)
                ?? throw new NotFoundDomainException($"Member user #{userId} not found in group #{groupId}.");
            db.ApprovalUserGroupMembers.Remove(mem);
            return true;
        }, ct);
    }

    public Task<List<ApprovalComment>> ListCommentsAsync(CallerContext caller, int requestId, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
            db.ApprovalComments.AsNoTracking().Where(c => c.ApprovalRequestId == requestId).OrderBy(c => c.CreatedAt).ToListAsync(ct), ct);

    public Task<ApprovalComment> AddCommentAsync(CallerContext caller, int requestId, AddApprovalCommentRequest req, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(req.Body)) throw new ValidationDomainException("Comment body is required.");
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            if (!await db.ApprovalRequests.AnyAsync(r => r.Id == requestId, ct))
                throw new NotFoundDomainException($"Approval request #{requestId} not found.");
            var c = new ApprovalComment
            {
                ApprovalRequestId = requestId,
                AuthorUserId = caller.UserId,
                AuthorEmail = caller.Email,
                Body = req.Body.Trim()
            };
            db.ApprovalComments.Add(c);
            await db.SaveChangesAsync(ct);
            return c;
        }, ct);
    }

    public Task<List<ApprovalRequest>> ListOverdueRequestsAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
        {
            var now = DateTime.UtcNow;
            return db.ApprovalRequests.AsNoTracking()
                .Include(r => r.Entries.OrderBy(e => e.Step))
                .Where(r => r.Status == ApprovalStatus.Pending && r.Entries.Any(e => e.Status == ApprovalStatus.Pending && e.DueAtUtc != null && e.DueAtUtc < now))
                .OrderBy(r => r.Id)
                .ToListAsync(ct);
        }, ct);

    public Task<ApprovalCuesSummary> GetCuesAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, async db =>
        {
            var now = DateTime.UtcNow;
            var sevenDaysAgo = now.AddDays(-7);
            var pendingForMe = await db.ApprovalEntries.AsNoTracking()
                .CountAsync(e => e.Status == ApprovalStatus.Pending && e.EffectiveApproverUserId == caller.UserId, ct);
            var overdueForMe = await db.ApprovalEntries.AsNoTracking()
                .CountAsync(e => e.Status == ApprovalStatus.Pending && e.EffectiveApproverUserId == caller.UserId && e.DueAtUtc != null && e.DueAtUtc < now, ct);
            var submittedByMe = await db.ApprovalRequests.AsNoTracking()
                .CountAsync(r => r.Status == ApprovalStatus.Pending && r.RequesterUserId == caller.UserId, ct);
            var approvedLast7 = await db.ApprovalRequests.AsNoTracking()
                .CountAsync(r => r.Status == ApprovalStatus.Approved && r.CompletedAtUtc != null && r.CompletedAtUtc >= sevenDaysAgo, ct);
            return new ApprovalCuesSummary(pendingForMe, overdueForMe, submittedByMe, approvedLast7);
        }, ct);
}

public static class ApprovalExtendedEndpoints
{
    public static RouteGroupBuilder MapApprovalExtendedEndpoints(
        this RouteGroupBuilder bookGroup,
        Func<HttpContext, string, CancellationToken, Task<CallerContext>> resolveCaller)
    {
        var grp = bookGroup.MapGroup("/approval").WithTags("Approval");

        grp.MapGet("/user-groups", async (HttpContext ctx, string bookSlug, ApprovalExtendedService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListUserGroupsAsync(await resolveCaller(ctx, bookSlug, ct), ct)));
        grp.MapPost("/user-groups", async (HttpContext ctx, string bookSlug, UpsertApprovalUserGroupRequest req, ApprovalExtendedService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertUserGroupAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));
        grp.MapDelete("/user-groups/{id:int}", async (HttpContext ctx, string bookSlug, int id, ApprovalExtendedService svc, CancellationToken ct) =>
        {
            await svc.DeleteUserGroupAsync(await resolveCaller(ctx, bookSlug, ct), id, ct);
            return Results.NoContent();
        });
        grp.MapPost("/user-groups/{id:int}/members", async (HttpContext ctx, string bookSlug, int id, AddApprovalGroupMemberRequest req, ApprovalExtendedService svc, CancellationToken ct) =>
            Results.Ok(await svc.AddGroupMemberAsync(await resolveCaller(ctx, bookSlug, ct), id, req, ct)));
        grp.MapDelete("/user-groups/{id:int}/members/{userId:int}", async (HttpContext ctx, string bookSlug, int id, int userId, ApprovalExtendedService svc, CancellationToken ct) =>
        {
            await svc.RemoveGroupMemberAsync(await resolveCaller(ctx, bookSlug, ct), id, userId, ct);
            return Results.NoContent();
        });

        grp.MapGet("/requests/{requestId:int}/comments", async (HttpContext ctx, string bookSlug, int requestId, ApprovalExtendedService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListCommentsAsync(await resolveCaller(ctx, bookSlug, ct), requestId, ct)));
        grp.MapPost("/requests/{requestId:int}/comments", async (HttpContext ctx, string bookSlug, int requestId, AddApprovalCommentRequest req, ApprovalExtendedService svc, CancellationToken ct) =>
            Results.Ok(await svc.AddCommentAsync(await resolveCaller(ctx, bookSlug, ct), requestId, req, ct)));

        grp.MapGet("/overdue", async (HttpContext ctx, string bookSlug, ApprovalExtendedService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListOverdueRequestsAsync(await resolveCaller(ctx, bookSlug, ct), ct)));
        grp.MapGet("/cues", async (HttpContext ctx, string bookSlug, ApprovalExtendedService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetCuesAsync(await resolveCaller(ctx, bookSlug, ct), ct)));

        return bookGroup;
    }
}
