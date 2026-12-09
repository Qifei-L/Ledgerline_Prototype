namespace Ledgerline.Domain.Files;

/// Metadata for a content-addressed file stored in a book's File Center (ported from Rust core/files).
public sealed class StoredAttachment
{
    public int Id { get; set; }
    public int BookId { get; set; }
    public string FileName { get; set; } = "";
    public string ContentType { get; set; } = "application/octet-stream";
    public long SizeBytes { get; set; }
    public string Sha256 { get; set; } = "";
    public string EntityType { get; set; } = "";
    public int? EntityId { get; set; }
    public string EntityCode { get; set; } = "";
    public List<string> Tags { get; set; } = [];
    public int UploadedByUserId { get; set; }
    public DateTime UploadedAtUtc { get; set; } = DateTime.UtcNow;
    public string StorageKey { get; set; } = "";

    public StoredAttachment Clone() => new()
    {
        Id = Id,
        BookId = BookId,
        FileName = FileName,
        ContentType = ContentType,
        SizeBytes = SizeBytes,
        Sha256 = Sha256,
        EntityType = EntityType,
        EntityId = EntityId,
        EntityCode = EntityCode,
        Tags = [.. Tags],
        UploadedByUserId = UploadedByUserId,
        UploadedAtUtc = UploadedAtUtc,
        StorageKey = StorageKey
    };
}

/// Immutable versioned document snapshot (ported from Rust core/history/archive.rs, BC Codeunit 5063 ArchiveManagement).
public sealed class DocumentArchiveVersion
{
    public int Id { get; set; }
    public int BookId { get; set; }
    public string DocType { get; set; } = "";
    public string DocNo { get; set; } = "";
    public int Version { get; set; }
    public string SnapshotJson { get; set; } = "";
    public int ArchivedByUserId { get; set; }
    public string ArchivedByName { get; set; } = "";
    public DateTime ArchivedAtUtc { get; set; } = DateTime.UtcNow;
    public string Reason { get; set; } = "";

    public DocumentArchiveVersion Clone() => new()
    {
        Id = Id,
        BookId = BookId,
        DocType = DocType,
        DocNo = DocNo,
        Version = Version,
        SnapshotJson = SnapshotJson,
        ArchivedByUserId = ArchivedByUserId,
        ArchivedByName = ArchivedByName,
        ArchivedAtUtc = ArchivedAtUtc,
        Reason = Reason
    };
}

/// Immutable field-level audit entry (ported from Rust core/history/changelog.rs, BC Table 405 Change Log Entry).
public sealed class FieldChangeEntry
{
    public long Id { get; set; }
    public int BookId { get; set; }
    public string EntityType { get; set; } = "";
    public int? EntityId { get; set; }
    public string EntityCode { get; set; } = "";
    public string FieldName { get; set; } = "";
    public string? OldValue { get; set; }
    public string? NewValue { get; set; }
    public int ActorUserId { get; set; }
    public string ActorName { get; set; } = "";
    public DateTime TimestampUtc { get; set; } = DateTime.UtcNow;

    public FieldChangeEntry Clone() => new()
    {
        Id = Id,
        BookId = BookId,
        EntityType = EntityType,
        EntityId = EntityId,
        EntityCode = EntityCode,
        FieldName = FieldName,
        OldValue = OldValue,
        NewValue = NewValue,
        ActorUserId = ActorUserId,
        ActorName = ActorName,
        TimestampUtc = TimestampUtc
    };
}

/// Clean blob storage port swappable to local filesystem, S3, or Azure Blob Storage without changing Domain/Application.
public interface IBlobStorage
{
    void Put(string key, byte[] content);
    byte[]? Get(string key);
    bool Delete(string key);
    bool Exists(string key);
}
