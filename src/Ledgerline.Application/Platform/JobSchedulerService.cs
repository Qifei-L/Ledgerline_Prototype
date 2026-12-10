using System.Collections.Concurrent;
using System.Text.Json;
using Ledgerline.Application.FixedAssets;
using Ledgerline.Application.Governance;
using Ledgerline.Domain.Abstractions;
using Ledgerline.Domain.Platform;
using Ledgerline.Domain.Abstractions.ManagementStore;
using Ledgerline.Domain.GeneralLedger;

namespace Ledgerline.Application.Platform;

// ---------- DTOs ----------

public sealed record EnqueueJobReq(
    string JobType,
    int? BookId = null,
    string? PayloadJson = null,
    DateTime? RunAfterUtc = null,
    int MaxAttempts = 3,
    string? CronExpression = null);

/// Application service managing background jobs: enqueueing, listing, cancelling, retrying,
/// and executing built-in ERP tasks (FX adjustment preview, inventory adjust-cost, approval overdue scan,
/// fixed-asset depreciation preview, event digest, and custom jobs) with exponential backoff retry and dead-letter handling.
public sealed class JobSchedulerService(
    IJobQueueStore store,
    IBookRegistryStore bookRegistry,
    MultiBookManager books,
    ApprovalService approvals,
    FixedAssetService fixedAssets,
    IDomainEventBus eventBus,
    AccessControlService access,
    BookCommandExecutor exec) : IJobRunner
{
    public const string JobFxAdjustPreview = "fx-adjust-preview";
    public const string JobAdjustCost = "adjust-cost";
    public const string JobApprovalOverdueScan = "approval-overdue-scan";
    public const string JobFaDepreciationPreview = "fa-depreciation-preview";
    public const string JobEventDigest = "event-digest";
    public const string JobCustom = "custom";

    public static readonly IReadOnlySet<string> SupportedJobTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        JobFxAdjustPreview,
        JobAdjustCost,
        JobApprovalOverdueScan,
        JobFaDepreciationPreview,
        JobEventDigest,
        JobCustom
    };

    static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    readonly ConcurrentDictionary<long, byte> _inFlight = new();

    // ============================================================
    // 1. Enqueue, List, Cancel, Retry
    // ============================================================

    public BackgroundJob Enqueue(int actorUserId, EnqueueJobReq req, string? ip = null)
    {
        var actor = access.RequireActiveUser(actorUserId);
        var jobType = NormalizeJobType(req.JobType);

        if (req.BookId is int bid)
        {
            if (bookRegistry.FindById(bid) == null)
                throw new NotFoundDomainException(L.T("Book does not exist: #{0}", bid));

            var requiredPerm = jobType == JobAdjustCost ? Permissions.InventoryCost : Permissions.BooksRead;
            access.RequirePermission(actorUserId, bid, requiredPerm);
        }
        else if (jobType == JobAdjustCost)
        {
            access.RequirePermission(actorUserId, null, Permissions.InventoryCost);
        }

        var payloadJson = NormalizePayloadJson(req.PayloadJson);
        string? cron = null;
        if (!string.IsNullOrWhiteSpace(req.CronExpression))
        {
            cron = req.CronExpression.Trim();
            // Validate cron syntax eagerly so bad expressions fail immediately on enqueue
            _ = CalculateNextCronUtc(cron, DateTime.UtcNow);
        }

        var now = DateTime.UtcNow;
        var maxAttempts = Math.Clamp(req.MaxAttempts <= 0 ? 3 : req.MaxAttempts, 1, 10);

        var created = store.Add(new BackgroundJob
        {
            BookId = req.BookId,
            JobType = jobType,
            PayloadJson = payloadJson,
            Status = JobStatus.Queued,
            Attempts = 0,
            MaxAttempts = maxAttempts,
            RunAfterUtc = req.RunAfterUtc?.ToUniversalTime() ?? now,
            CreatedAtUtc = now,
            CronExpression = cron,
            CreatedByUserId = actorUserId
        });

        access.Log(actor, created.BookId, AuditAction.JobEnqueued, $"{created.JobType}#{created.Id}",
            L.T("Queued background job #{0} (type {1}, max attempts {2}, scheduled {3:O})", created.Id, created.JobType, created.MaxAttempts, created.RunAfterUtc), true, ip);
        PublishJobEvent("job.enqueued", created, actorUserId);

        return created;
    }

    public IReadOnlyList<BackgroundJob> ListJobs(int? bookId = null, JobStatus? status = null, int limit = 100) =>
        store.List(bookId, status, Math.Clamp(limit, 1, 500));

    public IReadOnlyList<BackgroundJob> ListJobs(int actorUserId, int? bookId = null, JobStatus? status = null, int limit = 100)
    {
        var actor = access.RequireActiveUser(actorUserId);
        if (bookId is int bid)
            access.RequirePermission(actorUserId, bid, Permissions.BooksRead);

        var raw = store.List(bookId, status, Math.Clamp(limit, 1, 500));
        if (actor.IsSuperAdmin || bookId.HasValue)
            return raw;

        return raw
            .Where(j => j.BookId == null || j.CreatedByUserId == actorUserId || access.CanAccessBook(actorUserId, j.BookId.Value))
            .ToList();
    }

    public BackgroundJob CancelJob(int actorUserId, long jobId, string? ip = null)
    {
        var actor = access.RequireActiveUser(actorUserId);
        var job = RequireManageableJob(actor, jobId);

        if (job.Status == JobStatus.Running || _inFlight.ContainsKey(jobId))
            throw new ConflictDomainException(L.T("Job #{0} is running and cannot be cancelled", jobId));
        if (job.Status is JobStatus.Succeeded or JobStatus.Cancelled)
            throw new ConflictDomainException(L.T("Job #{0} has status {1}; there is nothing to cancel", jobId, job.Status));

        job.Status = JobStatus.Cancelled;
        job.CompletedAtUtc = DateTime.UtcNow;
        var updated = store.Update(job);

        access.Log(actor, updated.BookId, AuditAction.JobCancelled, $"{updated.JobType}#{updated.Id}", L.T("Cancelled background job #{0}", updated.Id), true, ip);
        PublishJobEvent("job.cancelled", updated, actorUserId);

        return updated;
    }

    public BackgroundJob RetryJob(int actorUserId, long jobId, string? ip = null)
    {
        var actor = access.RequireActiveUser(actorUserId);
        var job = RequireManageableJob(actor, jobId);

        if (job.Status == JobStatus.Running || _inFlight.ContainsKey(jobId))
            throw new ConflictDomainException(L.T("Job #{0} is running and cannot be retried", jobId));
        if (job.Status is JobStatus.Queued or JobStatus.Succeeded)
            throw new ConflictDomainException(L.T("Job #{0} has status {1}; only Failed / DeadLetter / Cancelled jobs can be queued again", jobId, job.Status));

        job.Status = JobStatus.Queued;
        job.Attempts = 0;
        job.LastError = null;
        job.StartedAtUtc = null;
        job.CompletedAtUtc = null;
        job.RunAfterUtc = DateTime.UtcNow;
        var updated = store.Update(job);

        access.Log(actor, updated.BookId, AuditAction.JobRetried, $"{updated.JobType}#{updated.Id}", L.T("Queued background job #{0} again", updated.Id), true, ip);
        PublishJobEvent("job.retried", updated, actorUserId);

        return updated;
    }

    /// Validates that an authenticated user is allowed to manually trigger execution of `jobId`.
    public BackgroundJob EnsureCanRunJob(int actorUserId, long jobId)
    {
        var actor = access.RequireActiveUser(actorUserId);
        return RequireManageableJob(actor, jobId);
    }

    /// A user runs it immediately by hand: first check whether this task can be managed, then run it.
    public Task<BackgroundJob> RunJobNow(int actorUserId, long jobId, CancellationToken ct = default)
    {
        EnsureCanRunJob(actorUserId, jobId);
        return ExecuteJobNow(jobId, ct);
    }

    // ============================================================
    // 2. Execution Engine (with Backoff Retry & DeadLetter)
    // ============================================================

    public Task<BackgroundJob> ExecuteJobNow(long jobId, CancellationToken ct = default)
    {
        var existing = store.FindById(jobId) ?? throw new NotFoundDomainException(L.T("Background job does not exist: #{0}", jobId));
        if (existing.Status == JobStatus.Cancelled)
            throw new ConflictDomainException(L.T("Background job #{0} was cancelled and cannot run", jobId));

        if (!_inFlight.TryAdd(jobId, 0))
            throw new ConflictDomainException(L.T("Background job #{0} is running", jobId));

        try
        {
            ct.ThrowIfCancellationRequested();

            var now = DateTime.UtcNow;
            existing.Status = JobStatus.Running;
            existing.StartedAtUtc = now;
            existing.CompletedAtUtc = null;
            existing.LastError = null;
            existing.Attempts += 1;
            var running = store.Update(existing);

            try
            {
                var resultObj = ExecuteBuiltInJob(running, ct);
                running.ResultJson = JsonSerializer.Serialize(resultObj, JsonOpts);
                running.LastError = null;
                running.CompletedAtUtc = DateTime.UtcNow;
                running.Status = JobStatus.Succeeded;
                var succeeded = store.Update(running);

                PublishJobEvent("job.succeeded", succeeded, succeeded.CreatedByUserId);

                // Recurring cron job: enqueue the next occurrence automatically
                if (!string.IsNullOrWhiteSpace(succeeded.CronExpression))
                {
                    var nextRun = CalculateNextCronUtc(succeeded.CronExpression, DateTime.UtcNow);
                    var nextJob = store.Add(new BackgroundJob
                    {
                        BookId = succeeded.BookId,
                        JobType = succeeded.JobType,
                        PayloadJson = succeeded.PayloadJson,
                        Status = JobStatus.Queued,
                        Attempts = 0,
                        MaxAttempts = succeeded.MaxAttempts,
                        RunAfterUtc = nextRun,
                        CreatedAtUtc = DateTime.UtcNow,
                        CronExpression = succeeded.CronExpression,
                        CreatedByUserId = succeeded.CreatedByUserId
                    });
                    PublishJobEvent("job.rescheduled", nextJob, nextJob.CreatedByUserId);
                }

                return Task.FromResult(succeeded);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                // Host shutdown interrupted the run: put it back in Queued without consuming the retry permanently
                running.Status = JobStatus.Queued;
                running.LastError = L.T("The job was interrupted by a service stop and put back in the queue");
                running.RunAfterUtc = DateTime.UtcNow.AddSeconds(5);
                var requeued = store.Update(running);
                return Task.FromResult(requeued);
            }
            catch (Exception ex)
            {
                var errMsg = ex.Message.Length > 2048 ? ex.Message[..2048] : ex.Message;
                running.LastError = errMsg;

                if (running.Attempts < running.MaxAttempts)
                {
                    // Exponential backoff: 10s, 20s, 40s, ... capped at 3600s
                    var delaySeconds = Math.Min(3600, (int)Math.Pow(2, running.Attempts) * 5);
                    running.Status = JobStatus.Queued;
                    running.RunAfterUtc = DateTime.UtcNow.AddSeconds(delaySeconds);
                    var retrying = store.Update(running);
                    PublishJobEvent("job.retry_scheduled", retrying, retrying.CreatedByUserId);
                    return Task.FromResult(retrying);
                }

                running.Status = JobStatus.DeadLetter;
                running.CompletedAtUtc = DateTime.UtcNow;
                var dead = store.Update(running);
                PublishJobEvent("job.dead_letter", dead, dead.CreatedByUserId);
                return Task.FromResult(dead);
            }
        }
        finally
        {
            _inFlight.TryRemove(jobId, out _);
        }
    }

    object ExecuteBuiltInJob(BackgroundJob job, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        using var payloadDoc = JsonDocument.Parse(string.IsNullOrWhiteSpace(job.PayloadJson) ? "{}" : job.PayloadJson);
        var root = payloadDoc.RootElement;

        return job.JobType switch
        {
            JobFxAdjustPreview => RunFxAdjustPreview(job, root),
            JobAdjustCost => RunAdjustCost(job, root),
            JobApprovalOverdueScan => RunApprovalOverdueScan(job, root),
            JobFaDepreciationPreview => RunFaDepreciationPreview(job, root),
            JobEventDigest => RunEventDigest(job, root),
            JobCustom => RunCustomJob(job, root),
            _ => throw new ArgumentException(L.T("Unsupported background job type: {0}", job.JobType))
        };
    }

    object RunFxAdjustPreview(BackgroundJob job, JsonElement payload)
    {
        var rec = books.ResolveRecord(job.BookId, null);
        var endDate = ReadDate(payload, "endDate") ?? DateTime.UtcNow.Date;
        var currencies = ReadStringList(payload, "currencies");
        var customers = ReadBool(payload, "customers") ?? true;
        var vendors = ReadBool(payload, "vendors") ?? true;
        var banks = ReadBool(payload, "banks") ?? true;

        // Like depreciation preview: read the book through the unified entry with the identity of the person who queued it (what was checked at queuing is book read permission).
        var lines = exec.Read(JobCaller(job, rec.Id, L.T("Exchange rate adjustment preview")), Permissions.BooksRead, g => g.ExchAdjLines(new ExchAdjReq(
            EndDate: endDate,
            Currencies: currencies,
            Customers: customers,
            Vendors: vendors,
            Banks: banks)));

        var adjusted = lines.Where(l => l.Diff != 0).ToList();
        return new
        {
            bookId = rec.Id,
            bookCode = rec.Code,
            endDate = endDate.ToString("yyyy-MM-dd"),
            totalLines = lines.Count,
            adjustedLines = adjusted.Count,
            totalDiff = adjusted.Sum(l => l.Diff),
            currencies = adjusted.Select(l => l.Currency).Distinct().OrderBy(c => c).ToList(),
            preview = adjusted.Take(50).Select(l => new
            {
                l.AccountType,
                l.Group,
                l.Name,
                l.Currency,
                l.DocNo,
                l.Remaining,
                l.RemainingLcy,
                l.Rate,
                l.NewLcy,
                l.Diff
            }).ToList()
        };
    }

    object RunAdjustCost(BackgroundJob job, JsonElement payload)
    {
        var rec = books.ResolveRecord(job.BookId, null);
        var itemFilters = ReadStringList(payload, "items");

        // Write the book through the unified entry with the identity of the person who queued it: permissions, posting period, pre-posting checks and audit are the same as "Adjust cost" on the page.
        var (adjustedCount, valueCount, glCount) = exec.Write(JobCaller(job, rec.Id, L.T("Cost adjustment")), Permissions.InventoryCost,
            ApprovalRequirement.Exempt(L.T("Cost adjustment")), AuditAction.InventoryCostAdjusted, gl =>
            {
                HashSet<int>? itemIds = null;
                if (itemFilters is { Count: > 0 })
                {
                    itemIds = itemFilters.Select(key => GlOps.FindItem(gl.M, key).Id).ToHashSet();
                }

                var n = gl.AdjustCost(itemIds);
                return (n, gl.Values.Count, gl.Entries.Count);
            }, v => $"job#{job.Id} {v.n}");

        return new
        {
            bookId = rec.Id,
            bookCode = rec.Code,
            adjustedEntries = adjustedCount,
            totalValueEntries = valueCount,
            totalGlEntries = glCount
        };
    }

    object RunApprovalOverdueScan(BackgroundJob job, JsonElement payload)
    {
        var asOfUtc = ReadDateTime(payload, "asOfUtc") ?? DateTime.UtcNow;
        var targetBookIds = job.BookId is int singleBookId
            ? new List<int> { singleBookId }
            : bookRegistry.List(includeArchived: false).Select(b => b.Id).ToList();

        var allOverdue = new List<object>();
        foreach (var targetBookId in targetBookIds)
        {
            var overdue = approvals.ListOverdue(targetBookId, asOfUtc);
            foreach (var item in overdue)
            {
                allOverdue.Add(new
                {
                    item.RequestId,
                    item.BookId,
                    docType = item.DocType.ToString(),
                    item.DocNo,
                    item.Amount,
                    item.Currency,
                    item.Step,
                    item.ApproverUserId,
                    item.EffectiveApproverUserId,
                    item.DueAtUtc,
                    item.HoursOverdue
                });

                eventBus.Publish(new DomainEvent
                {
                    EventType = "approval.overdue",
                    BookId = item.BookId,
                    EntityType = "ApprovalRequest",
                    EntityId = item.RequestId.ToString(),
                    PayloadJson = JsonSerializer.Serialize(new
                    {
                        item.RequestId,
                        item.DocNo,
                        docType = item.DocType.ToString(),
                        item.Step,
                        item.EffectiveApproverUserId,
                        item.HoursOverdue
                    }, JsonOpts),
                    ActorUserId = job.CreatedByUserId,
                    OccurredAtUtc = DateTime.UtcNow
                });
            }
        }

        return new
        {
            asOfUtc,
            booksScanned = targetBookIds.Count,
            overdueCount = allOverdue.Count,
            items = allOverdue.Take(100).ToList()
        };
    }

    object RunFaDepreciationPreview(BackgroundJob job, JsonElement payload)
    {
        var rec = books.ResolveRecord(job.BookId, null);
        var postingDate = ReadDate(payload, "postingDate") ?? DateTime.UtcNow.Date;
        var depBookCode = ReadString(payload, "bookCode") ?? FixedAssetService.DefaultCompanyBookCode;
        var assetId = ReadInt(payload, "assetId");

        var actorUserId = job.CreatedByUserId
            ?? throw new InvalidOperationException(L.T("The depreciation preview job has no queuing user, so fixed assets cannot be read with that user's permissions"));
        var calc = fixedAssets.CalculateDepreciationForJob(actorUserId, rec.Id, new FaDepCalcReq(
            PostingDate: postingDate,
            BookCode: depBookCode,
            AssetId: assetId));

        return new
        {
            bookId = rec.Id,
            bookCode = rec.Code,
            depBookCode = calc.BookCode,
            glIntegrated = calc.GlIntegrated,
            postingDate = calc.PostingDate.ToString("yyyy-MM-dd"),
            totalDepreciation = calc.TotalDepreciation,
            assetCount = calc.Lines.Count,
            skippedCount = calc.Skipped.Count,
            lines = calc.Lines.Take(50).ToList(),
            skipped = calc.Skipped.Take(50).ToList()
        };
    }

    object RunEventDigest(BackgroundJob job, JsonElement payload)
    {
        var prefix = ReadString(payload, "eventTypePrefix") ?? ReadString(payload, "prefix");
        var limit = Math.Clamp(ReadInt(payload, "limit") ?? 100, 1, 1000);
        var recent = eventBus.QueryRecent(job.BookId, prefix, limit);

        var byType = recent
            .GroupBy(e => e.EventType, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(g => g.Count())
            .ToDictionary(g => g.Key, g => g.Count());

        return new
        {
            bookId = job.BookId,
            eventTypePrefix = prefix,
            eventCount = recent.Count,
            byType,
            latestOccurredAtUtc = recent.FirstOrDefault()?.OccurredAtUtc
        };
    }

    static object RunCustomJob(BackgroundJob job, JsonElement payload)
    {
        if (ReadBool(payload, "simulateError") == true)
        {
            var msg = ReadString(payload, "errorMessage") ?? "Simulated custom job execution error";
            throw new InvalidOperationException(msg);
        }

        return new
        {
            ok = true,
            jobId = job.Id,
            jobType = job.JobType,
            bookId = job.BookId,
            attempt = job.Attempts,
            executedAtUtc = DateTime.UtcNow,
            echo = payload.Clone()
        };
    }

    // ============================================================
    // 3. Cron Next-Run Calculation
    // ============================================================

    /// Computes the next UTC run time for a 5-field cron expression (`min hour dom month dow`)
    /// or shorthand (`@hourly`, `@daily`, `@weekly`, `@monthly`, `@every <n>s|m|h`).
    public static DateTime CalculateNextCronUtc(string cronExpression, DateTime fromUtc)
    {
        var expr = cronExpression.Trim();
        var utc = DateTime.SpecifyKind(fromUtc, DateTimeKind.Utc);

        if (expr.Equals("@hourly", StringComparison.OrdinalIgnoreCase))
            return new DateTime(utc.Year, utc.Month, utc.Day, utc.Hour, 0, 0, DateTimeKind.Utc).AddHours(1);
        if (expr.Equals("@daily", StringComparison.OrdinalIgnoreCase))
            return new DateTime(utc.Year, utc.Month, utc.Day, 0, 0, 0, DateTimeKind.Utc).AddDays(1);
        if (expr.Equals("@weekly", StringComparison.OrdinalIgnoreCase))
            return new DateTime(utc.Year, utc.Month, utc.Day, 0, 0, 0, DateTimeKind.Utc).AddDays(7);
        if (expr.Equals("@monthly", StringComparison.OrdinalIgnoreCase))
            return new DateTime(utc.Year, utc.Month, 1, 0, 0, 0, DateTimeKind.Utc).AddMonths(1);

        if (expr.StartsWith("@every ", StringComparison.OrdinalIgnoreCase))
        {
            var spanText = expr[7..].Trim().ToLowerInvariant();
            if (spanText.Length >= 2 && int.TryParse(spanText[..^1], out var n) && n > 0)
            {
                return spanText[^1] switch
                {
                    's' => utc.AddSeconds(n),
                    'm' => utc.AddMinutes(n),
                    'h' => utc.AddHours(n),
                    'd' => utc.AddDays(n),
                    _ => throw new ArgumentException(L.T("Invalid @every period unit: {0} (supported: s / m / h / d)", cronExpression))
                };
            }
            throw new ArgumentException(L.T("Invalid @every expression: {0}", cronExpression));
        }

        var parts = expr.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 5)
            throw new ArgumentException(L.T("Invalid cron expression: {0} (needs 5 fields `minute hour day month weekday` or @hourly/@daily/@every 5m)", cronExpression));

        var minutes = ParseCronField(parts[0], 0, 59, L.T("minute"));
        var hours = ParseCronField(parts[1], 0, 23, L.T("hour"));
        var days = ParseCronField(parts[2], 1, 31, L.T("Date"));
        var months = ParseCronField(parts[3], 1, 12, L.T("month"));
        var dows = ParseCronField(parts[4], 0, 7, L.T("weekday"));
        if (dows.Contains(7)) dows.Add(0);

        // Search minute-by-minute up to 366 days ahead
        var candidate = new DateTime(utc.Year, utc.Month, utc.Day, utc.Hour, utc.Minute, 0, DateTimeKind.Utc).AddMinutes(1);
        var limit = candidate.AddDays(366);
        while (candidate <= limit)
        {
            if (!months.Contains(candidate.Month))
            {
                candidate = new DateTime(candidate.Year, candidate.Month, 1, 0, 0, 0, DateTimeKind.Utc).AddMonths(1);
                continue;
            }
            if (!days.Contains(candidate.Day) || !dows.Contains((int)candidate.DayOfWeek))
            {
                candidate = candidate.Date.AddDays(1);
                continue;
            }
            if (!hours.Contains(candidate.Hour))
            {
                candidate = new DateTime(candidate.Year, candidate.Month, candidate.Day, candidate.Hour, 0, 0, DateTimeKind.Utc).AddHours(1);
                continue;
            }
            if (minutes.Contains(candidate.Minute))
                return candidate;

            candidate = candidate.AddMinutes(1);
        }

        throw new ArgumentException(L.T("The cron expression has no trigger time in the next 366 days: {0}", cronExpression));
    }

    static HashSet<int> ParseCronField(string field, int min, int max, string label)
    {
        var values = new HashSet<int>();
        foreach (var part in field.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            var step = 1;
            var rangePart = part;
            var slashIdx = part.IndexOf('/');
            if (slashIdx >= 0)
            {
                rangePart = part[..slashIdx];
                if (!int.TryParse(part[(slashIdx + 1)..], out step) || step <= 0)
                    throw new ArgumentException(L.T("Invalid step of cron {0}: {1}", label, part));
            }

            int start, end;
            if (rangePart == "*")
            {
                start = min;
                end = max;
            }
            else if (rangePart.Contains('-'))
            {
                var bounds = rangePart.Split('-');
                if (bounds.Length != 2 || !int.TryParse(bounds[0], out start) || !int.TryParse(bounds[1], out end))
                    throw new ArgumentException(L.T("Invalid range of cron {0}: {1}", label, part));
            }
            else
            {
                if (!int.TryParse(rangePart, out start))
                    throw new ArgumentException(L.T("Invalid value of cron {0}: {1}", label, part));
                end = slashIdx >= 0 ? max : start;
            }

            if (start < min || end > max || start > end)
                throw new ArgumentException(L.T("Cron {0} is outside the valid range [{1}..{2}]: {3}", label, min, max, part));

            for (var v = start; v <= end; v += step)
                values.Add(v);
        }

        if (values.Count == 0)
            throw new ArgumentException(L.T("The cron {0} field cannot be empty", label));
        return values;
    }

    // ============================================================
    // Helpers
    // ============================================================

    /// A background task has no signed-in user; it enters the unified entry with the identity of the person who queued it.
    static Caller JobCaller(BackgroundJob job, int bookId, string what)
    {
        var userId = job.CreatedByUserId
            ?? throw new InvalidOperationException(L.T("The {0} job has no queuing user, so the book cannot be read or written with that user's permissions", what));
        return new Caller(userId, bookId, ActorChannel.Job, JobName: what);
    }

    BackgroundJob RequireManageableJob(UserAccount actor, long jobId)
    {
        var job = store.FindById(jobId) ?? throw new NotFoundDomainException(L.T("Background job does not exist: #{0}", jobId));
        if (actor.IsSuperAdmin || job.CreatedByUserId == actor.Id)
            return job;

        if (job.BookId is int bid && access.HasPermission(actor.Id, bid, Permissions.SettingsManage))
            return job;
        if (access.HasPermission(actor.Id, null, Permissions.BooksManage))
            return job;

        throw new ForbiddenDomainException(L.T("No permission to operate on background job #{0}", jobId));
    }

    void PublishJobEvent(string eventType, BackgroundJob job, int? actorUserId)
    {
        eventBus.Publish(new DomainEvent
        {
            EventType = eventType,
            BookId = job.BookId,
            EntityType = "BackgroundJob",
            EntityId = job.Id.ToString(),
            PayloadJson = JsonSerializer.Serialize(new
            {
                job.Id,
                job.JobType,
                status = job.Status.ToString(),
                job.Attempts,
                job.MaxAttempts,
                job.RunAfterUtc,
                job.LastError
            }, JsonOpts),
            ActorUserId = actorUserId,
            OccurredAtUtc = DateTime.UtcNow
        });
    }

    static string NormalizeJobType(string? raw)
    {
        var type = AccessControlService.NormalizeRequired(raw, L.T("Job type (JobType)")).ToLowerInvariant();
        if (!SupportedJobTypes.Contains(type))
            throw new ArgumentException(L.T("Unsupported job type: {0} (supported: {1})", type, string.Join(", ", SupportedJobTypes)));
        return type;
    }

    static string NormalizePayloadJson(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "{}";
        try
        {
            using var _ = JsonDocument.Parse(raw);
            return raw.Trim();
        }
        catch (JsonException ex)
        {
            throw new ArgumentException(L.T("The job PayloadJson is not valid JSON: {0}", ex.Message));
        }
    }

    static string? ReadString(JsonElement obj, string prop)
    {
        if (obj.ValueKind != JsonValueKind.Object) return null;
        foreach (var p in obj.EnumerateObject())
        {
            if (p.Name.Equals(prop, StringComparison.OrdinalIgnoreCase) && p.Value.ValueKind == JsonValueKind.String)
                return p.Value.GetString();
        }
        return null;
    }

    static bool? ReadBool(JsonElement obj, string prop)
    {
        if (obj.ValueKind != JsonValueKind.Object) return null;
        foreach (var p in obj.EnumerateObject())
        {
            if (p.Name.Equals(prop, StringComparison.OrdinalIgnoreCase))
            {
                if (p.Value.ValueKind == JsonValueKind.True) return true;
                if (p.Value.ValueKind == JsonValueKind.False) return false;
            }
        }
        return null;
    }

    static int? ReadInt(JsonElement obj, string prop)
    {
        if (obj.ValueKind != JsonValueKind.Object) return null;
        foreach (var p in obj.EnumerateObject())
        {
            if (p.Name.Equals(prop, StringComparison.OrdinalIgnoreCase) && p.Value.ValueKind == JsonValueKind.Number && p.Value.TryGetInt32(out var val))
                return val;
        }
        return null;
    }

    static DateTime? ReadDate(JsonElement obj, string prop)
    {
        var s = ReadString(obj, prop);
        return !string.IsNullOrWhiteSpace(s) && DateTime.TryParse(s, out var d) ? d.Date : null;
    }

    static DateTime? ReadDateTime(JsonElement obj, string prop)
    {
        var s = ReadString(obj, prop);
        return !string.IsNullOrWhiteSpace(s) && DateTime.TryParse(s, out var d) ? d.ToUniversalTime() : null;
    }

    static List<string>? ReadStringList(JsonElement obj, string prop)
    {
        if (obj.ValueKind != JsonValueKind.Object) return null;
        foreach (var p in obj.EnumerateObject())
        {
            if (p.Name.Equals(prop, StringComparison.OrdinalIgnoreCase) && p.Value.ValueKind == JsonValueKind.Array)
            {
                return p.Value.EnumerateArray()
                    .Where(e => e.ValueKind == JsonValueKind.String)
                    .Select(e => e.GetString()!)
                    .Where(s => !string.IsNullOrWhiteSpace(s))
                    .ToList();
            }
        }
        return null;
    }
}
