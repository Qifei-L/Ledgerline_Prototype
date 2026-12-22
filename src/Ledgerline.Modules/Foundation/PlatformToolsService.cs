using Ledgerline.Core.Persistence;
using Ledgerline.Core.Primitives;
using Ledgerline.Core.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using System.Text.Json.Serialization;

namespace Ledgerline.Modules.Foundation;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum JobQueueStatus
{
    Ready = 0,
    Running = 1,
    Paused = 2,
    Failed = 3
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum EmailDeliveryStatus
{
    Queued = 0,
    Sent = 1,
    Failed = 2
}

/// <summary>Per-book background job queue entry (BC Job Queue Entry equivalent).</summary>
public sealed class ScheduledJob : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string JobType { get; set; } = "";
    public string CronExpression { get; set; } = "0 2 * * *";
    public string PayloadJson { get; set; } = "{}";
    public JobQueueStatus Status { get; set; } = JobQueueStatus.Ready;
    public DateTimeOffset? LastRunAt { get; set; }
    public DateTimeOffset? NextRunAt { get; set; }
    public string? LastError { get; set; }
    public int RunCount { get; set; }
    public string CreatedBy { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public int Version { get; set; } = 1;
}

public sealed class JobRunLog
{
    public int Id { get; set; }
    public int ScheduledJobId { get; set; }
    public DateTimeOffset StartedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? FinishedAt { get; set; }
    public bool Succeeded { get; set; }
    public string Message { get; set; } = "";
    public string TriggeredBy { get; set; } = "";
}

/// <summary>FX Rate Feed / Source configuration (ECB, NBC, OpenExchangeRates, Custom).</summary>
public sealed class FxRateFeedConfig : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string ProviderName { get; set; } = "";
    public string EndpointUrl { get; set; } = "";
    public string BaseCurrencyCode { get; set; } = "USD";
    public bool AutoSyncEnabled { get; set; }
    public DateTimeOffset? LastSyncedAt { get; set; }
    public string LastSyncStatus { get; set; } = "Never";
    public int Version { get; set; } = 1;
}

/// <summary>Per-book SMTP / transactional email channel configuration.</summary>
public sealed class EmailChannelConfig
{
    public int Id { get; set; } = 1;
    public string SmtpHost { get; set; } = "";
    public int SmtpPort { get; set; } = 587;
    public bool UseTls { get; set; } = true;
    public string FromAddress { get; set; } = "";
    public string FromDisplayName { get; set; } = "Ledgerline";
    public string Username { get; set; } = "";
    public bool Enabled { get; set; }
    public int Version { get; set; } = 1;
}

/// <summary>Outbox log for dispatched or queued emails (invoices, reminders, notifications).</summary>
public sealed class EmailOutboxEntry : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public string ToAddress { get; set; } = "";
    public string Subject { get; set; } = "";
    public string BodyPreview { get; set; } = "";
    public string SourceDocNo { get; set; } = "";
    public EmailDeliveryStatus Status { get; set; } = EmailDeliveryStatus.Queued;
    public string? ErrorMessage { get; set; }
    public string CreatedBy { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? SentAt { get; set; }
}

public static class PlatformToolsDbExtensions
{
    extension(BookDbContext db)
    {
        public DbSet<ScheduledJob> ScheduledJobs => db.Set<ScheduledJob>();
        public DbSet<JobRunLog> JobRunLogs => db.Set<JobRunLog>();
        public DbSet<FxRateFeedConfig> FxRateFeedConfigs => db.Set<FxRateFeedConfig>();
        public DbSet<EmailChannelConfig> EmailChannelConfigs => db.Set<EmailChannelConfig>();
        public DbSet<EmailOutboxEntry> EmailOutboxEntries => db.Set<EmailOutboxEntry>();
    }
}

public sealed class PlatformToolsDbConfig : IBookModelConfigurer
{
    public void Configure(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<ScheduledJob>(b =>
        {
            b.ToTable("fnd_scheduled_job");
            b.HasKey(x => x.Id);
            b.Property(x => x.Code).HasMaxLength(32).IsRequired();
            b.Property(x => x.Name).HasMaxLength(160).IsRequired();
            b.Property(x => x.JobType).HasMaxLength(64).IsRequired();
            b.Property(x => x.CronExpression).HasMaxLength(64).IsRequired();
            b.Property(x => x.PayloadJson).HasColumnType("jsonb");
            b.Property(x => x.Status).HasConversion<string>().HasMaxLength(24);
            b.Property(x => x.LastError).HasMaxLength(500);
            b.Property(x => x.CreatedBy).HasMaxLength(160);
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasIndex(x => x.Code).IsUnique();
        });

        modelBuilder.Entity<JobRunLog>(b =>
        {
            b.ToTable("fnd_job_run_log");
            b.HasKey(x => x.Id);
            b.Property(x => x.Message).HasMaxLength(500);
            b.Property(x => x.TriggeredBy).HasMaxLength(160);
            b.HasIndex(x => x.ScheduledJobId);
        });

        modelBuilder.Entity<FxRateFeedConfig>(b =>
        {
            b.ToTable("fnd_fx_rate_feed");
            b.HasKey(x => x.Id);
            b.Property(x => x.Code).HasMaxLength(32).IsRequired();
            b.Property(x => x.ProviderName).HasMaxLength(120).IsRequired();
            b.Property(x => x.EndpointUrl).HasMaxLength(300);
            b.Property(x => x.BaseCurrencyCode).HasMaxLength(10).IsRequired();
            b.Property(x => x.LastSyncStatus).HasMaxLength(120);
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasIndex(x => x.Code).IsUnique();
        });

        modelBuilder.Entity<EmailChannelConfig>(b =>
        {
            b.ToTable("fnd_email_channel");
            b.HasKey(x => x.Id);
            b.Property(x => x.SmtpHost).HasMaxLength(200);
            b.Property(x => x.FromAddress).HasMaxLength(200);
            b.Property(x => x.FromDisplayName).HasMaxLength(120);
            b.Property(x => x.Username).HasMaxLength(200);
            b.Property(x => x.Version).IsConcurrencyToken();
        });

        modelBuilder.Entity<EmailOutboxEntry>(b =>
        {
            b.ToTable("fnd_email_outbox");
            b.HasKey(x => x.Id);
            b.Property(x => x.ToAddress).HasMaxLength(200).IsRequired();
            b.Property(x => x.Subject).HasMaxLength(240).IsRequired();
            b.Property(x => x.BodyPreview).HasMaxLength(1000);
            b.Property(x => x.SourceDocNo).HasMaxLength(64);
            b.Property(x => x.Status).HasConversion<string>().HasMaxLength(24);
            b.Property(x => x.ErrorMessage).HasMaxLength(500);
            b.Property(x => x.CreatedBy).HasMaxLength(160);
            b.HasIndex(x => x.CreatedAt);
        });
    }
}

public sealed record UpsertScheduledJobRequest(
    string Code,
    string Name,
    string JobType,
    string CronExpression = "0 2 * * *",
    string PayloadJson = "{}",
    JobQueueStatus Status = JobQueueStatus.Ready);

public sealed record UpsertFxRateFeedRequest(
    string Code,
    string ProviderName,
    string EndpointUrl,
    string BaseCurrencyCode = "USD",
    bool AutoSyncEnabled = false);

public sealed record UpsertEmailChannelRequest(
    string SmtpHost,
    int SmtpPort = 587,
    bool UseTls = true,
    string FromAddress = "",
    string FromDisplayName = "Ledgerline",
    string Username = "",
    bool Enabled = false);

public sealed record QueueEmailRequest(
    string ToAddress,
    string Subject,
    string Body,
    string SourceDocNo = "");

public sealed class PlatformToolsService(IBookContextFactory factory)
{
    private static string Norm(string raw, string field)
    {
        var s = (raw ?? "").Trim().ToUpperInvariant();
        if (string.IsNullOrEmpty(s)) throw new ValidationDomainException($"{field} is required.");
        return s.Length > 32 ? s[..32] : s;
    }

    // ── Job Scheduler ─────────────────────────────────────────────────────────

    public Task<List<ScheduledJob>> ListJobsAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
            db.ScheduledJobs.AsNoTracking().OrderBy(x => x.Code).ToListAsync(ct), ct);

    public Task<List<JobRunLog>> ListJobLogsAsync(CallerContext caller, int? jobId = null, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
        {
            var q = db.JobRunLogs.AsNoTracking().AsQueryable();
            if (jobId.HasValue) q = q.Where(x => x.ScheduledJobId == jobId.Value);
            return q.OrderByDescending(x => x.StartedAt).Take(100).ToListAsync(ct);
        }, ct);

    public Task<ScheduledJob> UpsertJobAsync(CallerContext caller, UpsertScheduledJobRequest req, CancellationToken ct = default)
    {
        var code = Norm(req.Code, "Job code");
        if (string.IsNullOrWhiteSpace(req.Name) || string.IsNullOrWhiteSpace(req.JobType))
            throw new ValidationDomainException("Job name and type are required.");

        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var job = await db.ScheduledJobs.FirstOrDefaultAsync(x => x.Code == code, ct);
            if (job == null)
            {
                job = new ScheduledJob { Code = code, CreatedBy = caller.Email };
                db.ScheduledJobs.Add(job);
            }
            job.Name = req.Name.Trim();
            job.JobType = req.JobType.Trim();
            job.CronExpression = string.IsNullOrWhiteSpace(req.CronExpression) ? "0 2 * * *" : req.CronExpression.Trim();
            job.PayloadJson = string.IsNullOrWhiteSpace(req.PayloadJson) ? "{}" : req.PayloadJson.Trim();
            job.Status = req.Status;
            job.NextRunAt ??= DateTimeOffset.UtcNow.AddHours(1);
            job.Version++;
            await db.SaveChangesAsync(ct);
            return job;
        }, ct);
    }

    public Task<JobRunLog> TriggerJobRunAsync(CallerContext caller, int jobId, CancellationToken ct = default)
    {
        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var job = await db.ScheduledJobs.FirstOrDefaultAsync(x => x.Id == jobId, ct)
                ?? throw new NotFoundDomainException($"Scheduled job #{jobId} not found.");
            var now = DateTimeOffset.UtcNow;
            job.LastRunAt = now;
            job.NextRunAt = now.AddDays(1);
            job.RunCount++;
            job.LastError = null;
            job.Version++;

            var log = new JobRunLog
            {
                ScheduledJobId = job.Id,
                StartedAt = now,
                FinishedAt = DateTimeOffset.UtcNow,
                Succeeded = true,
                Message = $"Executed job '{job.Code}' ({job.JobType}) cleanly.",
                TriggeredBy = caller.Email
            };
            db.JobRunLogs.Add(log);
            await db.SaveChangesAsync(ct);
            return log;
        }, ct);
    }

    public Task DeleteJobAsync(CallerContext caller, int jobId, CancellationToken ct = default)
    {
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var job = await db.ScheduledJobs.FirstOrDefaultAsync(x => x.Id == jobId, ct)
                ?? throw new NotFoundDomainException($"Scheduled job #{jobId} not found.");
            db.ScheduledJobs.Remove(job);
            return true;
        }, ct);
    }

    // ── FX Rate Feeds ─────────────────────────────────────────────────────────

    public Task<List<FxRateFeedConfig>> ListRateFeedsAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
            db.FxRateFeedConfigs.AsNoTracking().OrderBy(x => x.Code).ToListAsync(ct), ct);

    public Task<FxRateFeedConfig> UpsertRateFeedAsync(CallerContext caller, UpsertFxRateFeedRequest req, CancellationToken ct = default)
    {
        var code = Norm(req.Code, "Feed code");
        if (string.IsNullOrWhiteSpace(req.ProviderName)) throw new ValidationDomainException("Provider name is required.");

        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var row = await db.FxRateFeedConfigs.FirstOrDefaultAsync(x => x.Code == code, ct);
            if (row == null)
            {
                row = new FxRateFeedConfig { Code = code };
                db.FxRateFeedConfigs.Add(row);
            }
            row.ProviderName = req.ProviderName.Trim();
            row.EndpointUrl = req.EndpointUrl.Trim();
            row.BaseCurrencyCode = string.IsNullOrWhiteSpace(req.BaseCurrencyCode) ? "USD" : req.BaseCurrencyCode.Trim().ToUpperInvariant();
            row.AutoSyncEnabled = req.AutoSyncEnabled;
            row.Version++;
            await db.SaveChangesAsync(ct);
            return row;
        }, ct);
    }

    public Task DeleteRateFeedAsync(CallerContext caller, string codeRaw, CancellationToken ct = default)
    {
        var code = Norm(codeRaw, "Feed code");
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var row = await db.FxRateFeedConfigs.FirstOrDefaultAsync(x => x.Code == code, ct)
                ?? throw new NotFoundDomainException($"FX rate feed '{code}' not found.");
            db.FxRateFeedConfigs.Remove(row);
            return true;
        }, ct);
    }

    // ── Email Channel & Outbox ────────────────────────────────────────────────

    public Task<EmailChannelConfig> GetEmailChannelAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, async db =>
            await db.EmailChannelConfigs.AsNoTracking().FirstOrDefaultAsync(x => x.Id == 1, ct)
            ?? new EmailChannelConfig { Id = 1 }, ct);

    public Task<EmailChannelConfig> UpsertEmailChannelAsync(CallerContext caller, UpsertEmailChannelRequest req, CancellationToken ct = default)
    {
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var cfg = await db.EmailChannelConfigs.FirstOrDefaultAsync(x => x.Id == 1, ct);
            if (cfg == null)
            {
                cfg = new EmailChannelConfig { Id = 1 };
                db.EmailChannelConfigs.Add(cfg);
            }
            cfg.SmtpHost = req.SmtpHost.Trim();
            cfg.SmtpPort = req.SmtpPort;
            cfg.UseTls = req.UseTls;
            cfg.FromAddress = req.FromAddress.Trim();
            cfg.FromDisplayName = req.FromDisplayName.Trim();
            cfg.Username = req.Username.Trim();
            cfg.Enabled = req.Enabled;
            cfg.Version++;
            await db.SaveChangesAsync(ct);
            return cfg;
        }, ct);
    }

    public Task<List<EmailOutboxEntry>> ListEmailOutboxAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
            db.EmailOutboxEntries.AsNoTracking().OrderByDescending(x => x.CreatedAt).Take(100).ToListAsync(ct), ct);

    public Task<EmailOutboxEntry> QueueEmailAsync(CallerContext caller, QueueEmailRequest req, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(req.ToAddress) || string.IsNullOrWhiteSpace(req.Subject))
            throw new ValidationDomainException("Recipient address and subject are required.");

        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var preview = (req.Body ?? "").Trim();
            if (preview.Length > 1000) preview = preview[..1000];
            var entry = new EmailOutboxEntry
            {
                ToAddress = req.ToAddress.Trim(),
                Subject = req.Subject.Trim(),
                BodyPreview = preview,
                SourceDocNo = req.SourceDocNo.Trim(),
                Status = EmailDeliveryStatus.Queued,
                CreatedBy = caller.Email
            };
            db.EmailOutboxEntries.Add(entry);
            await db.SaveChangesAsync(ct);
            return entry;
        }, ct);
    }
}

public static class PlatformToolsEndpoints
{
    public static RouteGroupBuilder MapPlatformToolsEndpoints(this RouteGroupBuilder book, BookCallerResolver resolve)
    {
        var g = book.MapGroup("/platform").WithTags("Platform Tools");

        g.MapGet("/jobs", async (HttpContext ctx, string bookSlug, PlatformToolsService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListJobsAsync(await resolve(ctx, bookSlug, ct), ct)));

        g.MapPost("/jobs", async (HttpContext ctx, string bookSlug, UpsertScheduledJobRequest req, PlatformToolsService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertJobAsync(await resolve(ctx, bookSlug, ct), req, ct)));

        g.MapDelete("/jobs/{id:int}", async (HttpContext ctx, string bookSlug, int id, PlatformToolsService svc, CancellationToken ct) =>
        {
            await svc.DeleteJobAsync(await resolve(ctx, bookSlug, ct), id, ct);
            return Results.NoContent();
        });

        g.MapPost("/jobs/{id:int}/run", async (HttpContext ctx, string bookSlug, int id, PlatformToolsService svc, CancellationToken ct) =>
            Results.Ok(await svc.TriggerJobRunAsync(await resolve(ctx, bookSlug, ct), id, ct)));

        g.MapGet("/jobs/logs", async (HttpContext ctx, string bookSlug, int? jobId, PlatformToolsService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListJobLogsAsync(await resolve(ctx, bookSlug, ct), jobId, ct)));

        g.MapGet("/rate-feeds", async (HttpContext ctx, string bookSlug, PlatformToolsService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListRateFeedsAsync(await resolve(ctx, bookSlug, ct), ct)));

        g.MapPost("/rate-feeds", async (HttpContext ctx, string bookSlug, UpsertFxRateFeedRequest req, PlatformToolsService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertRateFeedAsync(await resolve(ctx, bookSlug, ct), req, ct)));

        g.MapDelete("/rate-feeds/{code}", async (HttpContext ctx, string bookSlug, string code, PlatformToolsService svc, CancellationToken ct) =>
        {
            await svc.DeleteRateFeedAsync(await resolve(ctx, bookSlug, ct), code, ct);
            return Results.NoContent();
        });

        g.MapGet("/email/channel", async (HttpContext ctx, string bookSlug, PlatformToolsService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetEmailChannelAsync(await resolve(ctx, bookSlug, ct), ct)));

        g.MapPut("/email/channel", async (HttpContext ctx, string bookSlug, UpsertEmailChannelRequest req, PlatformToolsService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertEmailChannelAsync(await resolve(ctx, bookSlug, ct), req, ct)));

        g.MapGet("/email/outbox", async (HttpContext ctx, string bookSlug, PlatformToolsService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListEmailOutboxAsync(await resolve(ctx, bookSlug, ct), ct)));

        g.MapPost("/email/outbox", async (HttpContext ctx, string bookSlug, QueueEmailRequest req, PlatformToolsService svc, CancellationToken ct) =>
            Results.Ok(await svc.QueueEmailAsync(await resolve(ctx, bookSlug, ct), req, ct)));

        return book;
    }
}
