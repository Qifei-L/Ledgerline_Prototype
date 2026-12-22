using System.Text.RegularExpressions;
using Ledgerline.Core.Persistence;
using Ledgerline.Core.Primitives;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Ledgerline.Modules.Foundation;

public sealed class RecordNote : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public string EntityType { get; set; } = "";
    public Guid RecordSystemId { get; set; }
    public string Body { get; set; } = "";
    public bool Pinned { get; set; }
    public string CreatedBy { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class RecordLink : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public string EntityType { get; set; } = "";
    public Guid RecordSystemId { get; set; }
    public string Title { get; set; } = "";
    public string Url { get; set; } = "";
    public string CreatedBy { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class RecordTag : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public string EntityType { get; set; } = "";
    public Guid RecordSystemId { get; set; }
    public string Tag { get; set; } = "";
    public string Color { get; set; } = "#5B4BDB";
    public string CreatedBy { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class UserNotification : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public string RecipientEmail { get; set; } = "";
    public string Category { get; set; } = "SYSTEM";
    public string Title { get; set; } = "";
    public string Message { get; set; } = "";
    public string? LinkPath { get; set; }
    public bool IsRead { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? ReadAt { get; set; }
}

public sealed class RegionConfig : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string CountryCode { get; set; } = "";
    public string DefaultCurrencyCode { get; set; } = "USD";
    public string TaxRegime { get; set; } = "STANDARD";
    public bool Active { get; set; } = true;
}

public sealed class UserFavorite : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public string UserEmail { get; set; } = "";
    public string EntityType { get; set; } = "";
    public string Label { get; set; } = "";
    public string TargetPath { get; set; } = "";
    public int SortOrder { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class PlatformCollaborationDbConfig : IBookModelConfigurer
{
    public void Configure(ModelBuilder mb)
    {
        mb.Entity<RecordNote>(b =>
        {
            b.ToTable("fnd_record_note");
            b.HasKey(x => x.Id);
            b.HasIndex(x => x.SystemId).IsUnique();
            b.HasIndex(x => new { x.EntityType, x.RecordSystemId });
            b.Property(x => x.EntityType).HasMaxLength(64).IsRequired();
            b.Property(x => x.Body).HasMaxLength(4000).IsRequired();
            b.Property(x => x.CreatedBy).HasMaxLength(160);
        });

        mb.Entity<RecordLink>(b =>
        {
            b.ToTable("fnd_record_link");
            b.HasKey(x => x.Id);
            b.HasIndex(x => x.SystemId).IsUnique();
            b.HasIndex(x => new { x.EntityType, x.RecordSystemId });
            b.Property(x => x.EntityType).HasMaxLength(64).IsRequired();
            b.Property(x => x.Title).HasMaxLength(200).IsRequired();
            b.Property(x => x.Url).HasMaxLength(1000).IsRequired();
            b.Property(x => x.CreatedBy).HasMaxLength(160);
        });

        mb.Entity<RecordTag>(b =>
        {
            b.ToTable("fnd_record_tag");
            b.HasKey(x => x.Id);
            b.HasIndex(x => x.SystemId).IsUnique();
            b.HasIndex(x => new { x.RecordSystemId, x.Tag }).IsUnique();
            b.HasIndex(x => new { x.EntityType, x.RecordSystemId });
            b.Property(x => x.EntityType).HasMaxLength(64).IsRequired();
            b.Property(x => x.Tag).HasMaxLength(64).IsRequired();
            b.Property(x => x.Color).HasMaxLength(24).IsRequired();
            b.Property(x => x.CreatedBy).HasMaxLength(160);
        });

        mb.Entity<UserNotification>(b =>
        {
            b.ToTable("fnd_user_notification");
            b.HasKey(x => x.Id);
            b.HasIndex(x => x.SystemId).IsUnique();
            b.HasIndex(x => new { x.RecipientEmail, x.IsRead });
            b.Property(x => x.RecipientEmail).HasMaxLength(160).IsRequired();
            b.Property(x => x.Category).HasMaxLength(40).IsRequired();
            b.Property(x => x.Title).HasMaxLength(200).IsRequired();
            b.Property(x => x.Message).HasMaxLength(2000).IsRequired();
            b.Property(x => x.LinkPath).HasMaxLength(300);
        });

        mb.Entity<RegionConfig>(b =>
        {
            b.ToTable("fnd_region_config");
            b.HasKey(x => x.Id);
            b.HasIndex(x => x.SystemId).IsUnique();
            b.HasIndex(x => x.Code).IsUnique();
            b.Property(x => x.Code).HasMaxLength(32).IsRequired();
            b.Property(x => x.Name).HasMaxLength(160).IsRequired();
            b.Property(x => x.CountryCode).HasMaxLength(8).IsRequired();
            b.Property(x => x.DefaultCurrencyCode).HasMaxLength(8).IsRequired();
            b.Property(x => x.TaxRegime).HasMaxLength(40).IsRequired();
        });

        mb.Entity<UserFavorite>(b =>
        {
            b.ToTable("fnd_user_favorite");
            b.HasKey(x => x.Id);
            b.HasIndex(x => x.SystemId).IsUnique();
            b.HasIndex(x => new { x.UserEmail, x.SortOrder });
            b.Property(x => x.UserEmail).HasMaxLength(160).IsRequired();
            b.Property(x => x.EntityType).HasMaxLength(64).IsRequired();
            b.Property(x => x.Label).HasMaxLength(160).IsRequired();
            b.Property(x => x.TargetPath).HasMaxLength(300).IsRequired();
        });
    }
}

public static class PlatformCollaborationDbExtensions
{
    public static DbSet<RecordNote> RecordNotes(this BookDbContext db) => db.Set<RecordNote>();
    public static DbSet<RecordLink> RecordLinks(this BookDbContext db) => db.Set<RecordLink>();
    public static DbSet<RecordTag> RecordTags(this BookDbContext db) => db.Set<RecordTag>();
    public static DbSet<UserNotification> UserNotifications(this BookDbContext db) => db.Set<UserNotification>();
    public static DbSet<RegionConfig> RegionConfigs(this BookDbContext db) => db.Set<RegionConfig>();
    public static DbSet<UserFavorite> UserFavorites(this BookDbContext db) => db.Set<UserFavorite>();
}

public sealed record CreateRecordNoteRequest(string EntityType, Guid RecordSystemId, string Body, bool Pinned = false, string? LinkPath = null);
public sealed record CreateRecordLinkRequest(string EntityType, Guid RecordSystemId, string Title, string Url);
public sealed record CreateRecordTagRequest(string EntityType, Guid RecordSystemId, string Tag, string Color = "#5B4BDB");
public sealed record CreateNotificationRequest(string RecipientEmail, string Category, string Title, string Message, string? LinkPath = null);
public sealed record UpsertRegionConfigRequest(string Code, string Name, string CountryCode, string DefaultCurrencyCode = "USD", string TaxRegime = "STANDARD", bool Active = true);
public sealed record AddFavoriteRequest(string EntityType, string Label, string TargetPath, int SortOrder = 0);

public sealed partial class PlatformCollaborationService(IBookContextFactory factory)
{
    [GeneratedRegex(@"@([A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,})", RegexOptions.Compiled)]
    private static partial Regex MentionEmailRegex();

    public Task<List<RecordNote>> ListNotesAsync(CallerContext caller, string? entityType = null, Guid? recordSystemId = null, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, async db =>
        {
            var q = db.RecordNotes().AsNoTracking().AsQueryable();
            if (!string.IsNullOrWhiteSpace(entityType))
            {
                var et = entityType.Trim().ToUpperInvariant();
                q = q.Where(x => x.EntityType == et);
            }
            if (recordSystemId.HasValue)
                q = q.Where(x => x.RecordSystemId == recordSystemId.Value);
            return await q.OrderByDescending(x => x.Pinned).ThenByDescending(x => x.CreatedAt).Take(200).ToListAsync(ct);
        }, ct);

    public Task<RecordNote> AddNoteAsync(CallerContext caller, CreateRecordNoteRequest req, CancellationToken ct = default) =>
        factory.WriteBookAsync(caller, false, async db =>
        {
            if (string.IsNullOrWhiteSpace(req.EntityType) || string.IsNullOrWhiteSpace(req.Body))
                throw new ValidationDomainException("EntityType and Body are required.");
            var body = req.Body.Trim();
            var et = req.EntityType.Trim().ToUpperInvariant();
            var note = new RecordNote
            {
                EntityType = et,
                RecordSystemId = req.RecordSystemId,
                Body = body,
                Pinned = req.Pinned,
                CreatedBy = caller.Email
            };
            db.RecordNotes().Add(note);

            // Auto-notify any @email mentions in the note body
            var mentioned = MentionEmailRegex().Matches(body)
                .Select(m => m.Groups[1].Value.Trim().ToLowerInvariant())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            foreach (var targetEmail in mentioned)
            {
                db.UserNotifications().Add(new UserNotification
                {
                    RecipientEmail = targetEmail,
                    Category = "MENTION",
                    Title = $"{caller.Email} mentioned you on {et}",
                    Message = body.Length > 240 ? body[..240] + "..." : body,
                    LinkPath = req.LinkPath?.Trim()
                });
            }

            await db.SaveChangesAsync(ct);
            return note;
        }, ct);

    public Task DeleteNoteAsync(CallerContext caller, int id, CancellationToken ct = default) =>
        factory.WriteBookAsync(caller, false, async db =>
        {
            var n = await db.RecordNotes().FirstOrDefaultAsync(x => x.Id == id, ct)
                ?? throw new NotFoundDomainException($"Note {id} not found.");
            db.RecordNotes().Remove(n);
            await db.SaveChangesAsync(ct);
            return true;
        }, ct);

    public Task<List<RecordLink>> ListLinksAsync(CallerContext caller, string? entityType = null, Guid? recordSystemId = null, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, async db =>
        {
            var q = db.RecordLinks().AsNoTracking().AsQueryable();
            if (!string.IsNullOrWhiteSpace(entityType))
            {
                var et = entityType.Trim().ToUpperInvariant();
                q = q.Where(x => x.EntityType == et);
            }
            if (recordSystemId.HasValue)
                q = q.Where(x => x.RecordSystemId == recordSystemId.Value);
            return await q.OrderByDescending(x => x.CreatedAt).Take(100).ToListAsync(ct);
        }, ct);

    public Task<RecordLink> AddLinkAsync(CallerContext caller, CreateRecordLinkRequest req, CancellationToken ct = default) =>
        factory.WriteBookAsync(caller, false, async db =>
        {
            if (req.RecordSystemId == Guid.Empty)
                throw new ValidationDomainException("RecordSystemId is required.");
            var url = req.Url?.Trim() ?? "";
            if (string.IsNullOrWhiteSpace(url))
                throw new ValidationDomainException("URL is required.");
            if (!url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                && !url.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                && !url.StartsWith("/", StringComparison.Ordinal))
                throw new ValidationDomainException("URL must start with https://, http://, or /.");

            var title = string.IsNullOrWhiteSpace(req.Title) ? url : req.Title.Trim();
            var link = new RecordLink
            {
                EntityType = string.IsNullOrWhiteSpace(req.EntityType) ? "RECORD" : req.EntityType.Trim().ToUpperInvariant(),
                RecordSystemId = req.RecordSystemId,
                Title = title.Length > 200 ? title[..200] : title,
                Url = url,
                CreatedBy = caller.Email
            };
            db.RecordLinks().Add(link);
            await db.SaveChangesAsync(ct);
            return link;
        }, ct);

    public Task DeleteLinkAsync(CallerContext caller, int id, CancellationToken ct = default) =>
        factory.WriteBookAsync(caller, false, async db =>
        {
            var row = await db.RecordLinks().FirstOrDefaultAsync(x => x.Id == id, ct)
                ?? throw new NotFoundDomainException($"Link {id} not found.");
            db.RecordLinks().Remove(row);
            await db.SaveChangesAsync(ct);
            return true;
        }, ct);

    public Task<List<RecordTag>> ListTagsAsync(CallerContext caller, string? entityType = null, Guid? recordSystemId = null, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, async db =>
        {
            var q = db.RecordTags().AsNoTracking().AsQueryable();
            if (!string.IsNullOrWhiteSpace(entityType))
            {
                var et = entityType.Trim().ToUpperInvariant();
                q = q.Where(x => x.EntityType == et);
            }
            if (recordSystemId.HasValue)
                q = q.Where(x => x.RecordSystemId == recordSystemId.Value);
            return await q.OrderBy(x => x.Tag).Take(100).ToListAsync(ct);
        }, ct);

    public Task<RecordTag> AddTagAsync(CallerContext caller, CreateRecordTagRequest req, CancellationToken ct = default) =>
        factory.WriteBookAsync(caller, false, async db =>
        {
            if (req.RecordSystemId == Guid.Empty)
                throw new ValidationDomainException("RecordSystemId is required.");
            var tagText = req.Tag?.Trim() ?? "";
            if (string.IsNullOrWhiteSpace(tagText))
                throw new ValidationDomainException("Tag is required.");
            var et = string.IsNullOrWhiteSpace(req.EntityType) ? "RECORD" : req.EntityType.Trim().ToUpperInvariant();
            var existing = await db.RecordTags().FirstOrDefaultAsync(x => x.RecordSystemId == req.RecordSystemId && x.Tag == tagText, ct);
            if (existing != null) return existing;

            var tag = new RecordTag
            {
                EntityType = et,
                RecordSystemId = req.RecordSystemId,
                Tag = tagText.Length > 64 ? tagText[..64] : tagText,
                Color = string.IsNullOrWhiteSpace(req.Color) ? "#5B4BDB" : req.Color.Trim(),
                CreatedBy = caller.Email
            };
            db.RecordTags().Add(tag);
            await db.SaveChangesAsync(ct);
            return tag;
        }, ct);

    public Task DeleteTagAsync(CallerContext caller, int id, CancellationToken ct = default) =>
        factory.WriteBookAsync(caller, false, async db =>
        {
            var row = await db.RecordTags().FirstOrDefaultAsync(x => x.Id == id, ct)
                ?? throw new NotFoundDomainException($"Tag {id} not found.");
            db.RecordTags().Remove(row);
            await db.SaveChangesAsync(ct);
            return true;
        }, ct);

    public Task<List<UserNotification>> ListNotificationsAsync(CallerContext caller, bool unreadOnly = false, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, async db =>
        {
            var email = caller.Email.Trim().ToLowerInvariant();
            var q = db.UserNotifications().AsNoTracking()
                .Where(x => x.RecipientEmail == email || x.RecipientEmail == "*");
            if (unreadOnly) q = q.Where(x => !x.IsRead);
            return await q.OrderByDescending(x => x.CreatedAt).Take(100).ToListAsync(ct);
        }, ct);

    public Task<UserNotification> CreateNotificationAsync(CallerContext caller, CreateNotificationRequest req, CancellationToken ct = default) =>
        factory.WriteBookAsync(caller, false, async db =>
        {
            if (string.IsNullOrWhiteSpace(req.Title) || string.IsNullOrWhiteSpace(req.Message))
                throw new ValidationDomainException("Title and Message are required.");
            var rec = string.IsNullOrWhiteSpace(req.RecipientEmail) ? caller.Email.Trim().ToLowerInvariant() : req.RecipientEmail.Trim().ToLowerInvariant();
            var n = new UserNotification
            {
                RecipientEmail = rec,
                Category = string.IsNullOrWhiteSpace(req.Category) ? "SYSTEM" : req.Category.Trim().ToUpperInvariant(),
                Title = req.Title.Trim(),
                Message = req.Message.Trim(),
                LinkPath = req.LinkPath?.Trim()
            };
            db.UserNotifications().Add(n);
            await db.SaveChangesAsync(ct);
            return n;
        }, ct);

    public Task<UserNotification> MarkNotificationReadAsync(CallerContext caller, int id, CancellationToken ct = default) =>
        factory.WriteBookAsync(caller, false, async db =>
        {
            var n = await db.UserNotifications().FirstOrDefaultAsync(x => x.Id == id, ct)
                ?? throw new NotFoundDomainException($"Notification {id} not found.");
            n.IsRead = true;
            n.ReadAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(ct);
            return n;
        }, ct);

    public Task<int> MarkAllNotificationsReadAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.WriteBookAsync(caller, false, async db =>
        {
            var email = caller.Email.Trim().ToLowerInvariant();
            var unread = await db.UserNotifications()
                .Where(x => (x.RecipientEmail == email || x.RecipientEmail == "*") && !x.IsRead)
                .ToListAsync(ct);
            var now = DateTimeOffset.UtcNow;
            foreach (var n in unread)
            {
                n.IsRead = true;
                n.ReadAt = now;
            }
            await db.SaveChangesAsync(ct);
            return unread.Count;
        }, ct);

    public Task DeleteNotificationAsync(CallerContext caller, int id, CancellationToken ct = default) =>
        factory.WriteBookAsync(caller, false, async db =>
        {
            var n = await db.UserNotifications().FirstOrDefaultAsync(x => x.Id == id, ct)
                ?? throw new NotFoundDomainException($"Notification {id} not found.");
            db.UserNotifications().Remove(n);
            await db.SaveChangesAsync(ct);
            return true;
        }, ct);

    public Task<List<RegionConfig>> ListRegionsAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
            db.RegionConfigs().AsNoTracking().OrderBy(x => x.Code).ToListAsync(ct), ct);

    public Task<RegionConfig> UpsertRegionAsync(CallerContext caller, UpsertRegionConfigRequest req, CancellationToken ct = default) =>
        factory.WriteBookAsync(caller, false, async db =>
        {
            if (caller.ReadOnly) throw new ValidationDomainException("Read-only role cannot modify region configuration.");
            var code = req.Code.Trim().ToUpperInvariant();
            if (string.IsNullOrWhiteSpace(code) || string.IsNullOrWhiteSpace(req.Name))
                throw new ValidationDomainException("Region Code and Name are required.");
            var row = await db.RegionConfigs().FirstOrDefaultAsync(x => x.Code == code, ct);
            if (row is null)
            {
                row = new RegionConfig { Code = code };
                db.RegionConfigs().Add(row);
            }
            row.Name = req.Name.Trim();
            row.CountryCode = req.CountryCode.Trim().ToUpperInvariant();
            row.DefaultCurrencyCode = req.DefaultCurrencyCode.Trim().ToUpperInvariant();
            row.TaxRegime = req.TaxRegime.Trim().ToUpperInvariant();
            row.Active = req.Active;
            await db.SaveChangesAsync(ct);
            return row;
        }, ct);

    public Task DeleteRegionAsync(CallerContext caller, string code, CancellationToken ct = default) =>
        factory.WriteBookAsync(caller, false, async db =>
        {
            if (caller.ReadOnly) throw new ValidationDomainException("Read-only role cannot modify region configuration.");
            var key = code.Trim().ToUpperInvariant();
            var row = await db.RegionConfigs().FirstOrDefaultAsync(x => x.Code == key, ct)
                ?? throw new NotFoundDomainException($"Region '{key}' not found.");
            db.RegionConfigs().Remove(row);
            await db.SaveChangesAsync(ct);
            return true;
        }, ct);

    public Task<List<UserFavorite>> ListFavoritesAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
        {
            var email = caller.Email.Trim().ToLowerInvariant();
            return db.UserFavorites().AsNoTracking()
                .Where(x => x.UserEmail == email)
                .OrderBy(x => x.SortOrder).ThenBy(x => x.Label)
                .ToListAsync(ct);
        }, ct);

    public Task<UserFavorite> AddFavoriteAsync(CallerContext caller, AddFavoriteRequest req, CancellationToken ct = default) =>
        factory.WriteBookAsync(caller, false, async db =>
        {
            if (string.IsNullOrWhiteSpace(req.Label) || string.IsNullOrWhiteSpace(req.TargetPath))
                throw new ValidationDomainException("Label and TargetPath are required.");
            var fav = new UserFavorite
            {
                UserEmail = caller.Email.Trim().ToLowerInvariant(),
                EntityType = string.IsNullOrWhiteSpace(req.EntityType) ? "PAGE" : req.EntityType.Trim().ToUpperInvariant(),
                Label = req.Label.Trim(),
                TargetPath = req.TargetPath.Trim(),
                SortOrder = req.SortOrder
            };
            db.UserFavorites().Add(fav);
            await db.SaveChangesAsync(ct);
            return fav;
        }, ct);

    public Task DeleteFavoriteAsync(CallerContext caller, int id, CancellationToken ct = default) =>
        factory.WriteBookAsync(caller, false, async db =>
        {
            var email = caller.Email.Trim().ToLowerInvariant();
            var fav = await db.UserFavorites().FirstOrDefaultAsync(x => x.Id == id && x.UserEmail == email, ct)
                ?? throw new NotFoundDomainException($"Favorite {id} not found.");
            db.UserFavorites().Remove(fav);
            await db.SaveChangesAsync(ct);
            return true;
        }, ct);
}

public static class PlatformCollaborationEndpoints
{
    public static RouteGroupBuilder MapPlatformCollaborationEndpoints(this RouteGroupBuilder bookGroup, BookCallerResolver resolveCaller)
    {
        var g = bookGroup.MapGroup("/foundation").WithTags("Foundation");

        g.MapGet("/notes", async (HttpContext ctx, string bookSlug, string? entityType, Guid? recordSystemId, PlatformCollaborationService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListNotesAsync(await resolveCaller(ctx, bookSlug, ct), entityType, recordSystemId, ct)));
        g.MapPost("/notes", async (HttpContext ctx, string bookSlug, CreateRecordNoteRequest req, PlatformCollaborationService svc, CancellationToken ct) =>
            Results.Ok(await svc.AddNoteAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));
        g.MapDelete("/notes/{id:int}", async (HttpContext ctx, string bookSlug, int id, PlatformCollaborationService svc, CancellationToken ct) =>
        {
            await svc.DeleteNoteAsync(await resolveCaller(ctx, bookSlug, ct), id, ct);
            return Results.NoContent();
        });

        g.MapGet("/links", async (HttpContext ctx, string bookSlug, string? entityType, Guid? recordSystemId, PlatformCollaborationService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListLinksAsync(await resolveCaller(ctx, bookSlug, ct), entityType, recordSystemId, ct)));
        g.MapPost("/links", async (HttpContext ctx, string bookSlug, CreateRecordLinkRequest req, PlatformCollaborationService svc, CancellationToken ct) =>
            Results.Ok(await svc.AddLinkAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));
        g.MapDelete("/links/{id:int}", async (HttpContext ctx, string bookSlug, int id, PlatformCollaborationService svc, CancellationToken ct) =>
        {
            await svc.DeleteLinkAsync(await resolveCaller(ctx, bookSlug, ct), id, ct);
            return Results.NoContent();
        });

        g.MapGet("/tags", async (HttpContext ctx, string bookSlug, string? entityType, Guid? recordSystemId, PlatformCollaborationService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListTagsAsync(await resolveCaller(ctx, bookSlug, ct), entityType, recordSystemId, ct)));
        g.MapPost("/tags", async (HttpContext ctx, string bookSlug, CreateRecordTagRequest req, PlatformCollaborationService svc, CancellationToken ct) =>
            Results.Ok(await svc.AddTagAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));
        g.MapDelete("/tags/{id:int}", async (HttpContext ctx, string bookSlug, int id, PlatformCollaborationService svc, CancellationToken ct) =>
        {
            await svc.DeleteTagAsync(await resolveCaller(ctx, bookSlug, ct), id, ct);
            return Results.NoContent();
        });

        g.MapGet("/notifications", async (HttpContext ctx, string bookSlug, bool? unreadOnly, PlatformCollaborationService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListNotificationsAsync(await resolveCaller(ctx, bookSlug, ct), unreadOnly ?? false, ct)));
        g.MapPost("/notifications", async (HttpContext ctx, string bookSlug, CreateNotificationRequest req, PlatformCollaborationService svc, CancellationToken ct) =>
            Results.Ok(await svc.CreateNotificationAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));
        g.MapPost("/notifications/{id:int}/read", async (HttpContext ctx, string bookSlug, int id, PlatformCollaborationService svc, CancellationToken ct) =>
            Results.Ok(await svc.MarkNotificationReadAsync(await resolveCaller(ctx, bookSlug, ct), id, ct)));
        g.MapPost("/notifications/read-all", async (HttpContext ctx, string bookSlug, PlatformCollaborationService svc, CancellationToken ct) =>
            Results.Ok(new { markedRead = await svc.MarkAllNotificationsReadAsync(await resolveCaller(ctx, bookSlug, ct), ct) }));
        g.MapDelete("/notifications/{id:int}", async (HttpContext ctx, string bookSlug, int id, PlatformCollaborationService svc, CancellationToken ct) =>
        {
            await svc.DeleteNotificationAsync(await resolveCaller(ctx, bookSlug, ct), id, ct);
            return Results.NoContent();
        });

        g.MapGet("/regions", async (HttpContext ctx, string bookSlug, PlatformCollaborationService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListRegionsAsync(await resolveCaller(ctx, bookSlug, ct), ct)));
        g.MapPost("/regions", async (HttpContext ctx, string bookSlug, UpsertRegionConfigRequest req, PlatformCollaborationService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertRegionAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));
        g.MapDelete("/regions/{code}", async (HttpContext ctx, string bookSlug, string code, PlatformCollaborationService svc, CancellationToken ct) =>
        {
            await svc.DeleteRegionAsync(await resolveCaller(ctx, bookSlug, ct), code, ct);
            return Results.NoContent();
        });

        g.MapGet("/favorites", async (HttpContext ctx, string bookSlug, PlatformCollaborationService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListFavoritesAsync(await resolveCaller(ctx, bookSlug, ct), ct)));
        g.MapPost("/favorites", async (HttpContext ctx, string bookSlug, AddFavoriteRequest req, PlatformCollaborationService svc, CancellationToken ct) =>
            Results.Ok(await svc.AddFavoriteAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));
        g.MapDelete("/favorites/{id:int}", async (HttpContext ctx, string bookSlug, int id, PlatformCollaborationService svc, CancellationToken ct) =>
        {
            await svc.DeleteFavoriteAsync(await resolveCaller(ctx, bookSlug, ct), id, ct);
            return Results.NoContent();
        });

        return bookGroup;
    }
}
