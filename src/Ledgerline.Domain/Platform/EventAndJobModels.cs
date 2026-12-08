using System.Text.Json.Serialization;

namespace Ledgerline.Domain.Platform;

/// Strongly-typed domain event envelope emitted by accounting, governance, and platform operations.
public sealed class DomainEvent
{
    public long Id { get; set; }
    public string EventType { get; set; } = "";
    public int? BookId { get; set; }
    public string EntityType { get; set; } = "";
    public string EntityId { get; set; } = "";
    public string PayloadJson { get; set; } = "{}";
    public int? ActorUserId { get; set; }
    public DateTime OccurredAtUtc { get; set; } = DateTime.UtcNow;

    public DomainEvent Clone() => new()
    {
        Id = Id,
        EventType = EventType,
        BookId = BookId,
        EntityType = EntityType,
        EntityId = EntityId,
        PayloadJson = PayloadJson,
        ActorUserId = ActorUserId,
        OccurredAtUtc = OccurredAtUtc
    };
}

/// Process-wide domain event bus supporting async subscribers and bounded recent-history queries.
public interface IDomainEventBus
{
    DomainEvent Publish(DomainEvent domainEvent);
    IDisposable Subscribe(Func<DomainEvent, CancellationToken, Task> handler);
    IReadOnlyList<DomainEvent> QueryRecent(int? bookId = null, string? eventTypePrefix = null, int limit = 100);
}

/// Lifecycle state of a queued background job.
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum JobStatus
{
    Queued = 0,
    Running = 1,
    Succeeded = 2,
    Failed = 3,
    DeadLetter = 4,
    Cancelled = 5
}

/// Scheduled or one-off background job entry with retry tracking and optional cron recurrence.
public sealed class BackgroundJob
{
    public long Id { get; set; }
    public int? BookId { get; set; }
    public string JobType { get; set; } = "";
    public string PayloadJson { get; set; } = "{}";
    public JobStatus Status { get; set; } = JobStatus.Queued;
    public int Attempts { get; set; }
    public int MaxAttempts { get; set; } = 3;
    public DateTime RunAfterUtc { get; set; } = DateTime.UtcNow;
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? StartedAtUtc { get; set; }
    public DateTime? CompletedAtUtc { get; set; }
    public string? LastError { get; set; }
    public string? ResultJson { get; set; }
    public string? CronExpression { get; set; }
    public int? CreatedByUserId { get; set; }

    public BackgroundJob Clone() => new()
    {
        Id = Id,
        BookId = BookId,
        JobType = JobType,
        PayloadJson = PayloadJson,
        Status = Status,
        Attempts = Attempts,
        MaxAttempts = MaxAttempts,
        RunAfterUtc = RunAfterUtc,
        CreatedAtUtc = CreatedAtUtc,
        StartedAtUtc = StartedAtUtc,
        CompletedAtUtc = CompletedAtUtc,
        LastError = LastError,
        ResultJson = ResultJson,
        CronExpression = CronExpression,
        CreatedByUserId = CreatedByUserId
    };
}

/// Storage port for persistent/in-memory background job queue entries.
public interface IJobQueueStore
{
    BackgroundJob Add(BackgroundJob job);
    BackgroundJob? FindById(long id);
    BackgroundJob Update(BackgroundJob job);
    IReadOnlyList<BackgroundJob> List(int? bookId = null, JobStatus? status = null, int limit = 100);
    IReadOnlyList<BackgroundJob> DequeueReady(DateTime nowUtc, int maxCount = 10);
}
