using System.Security.Cryptography;
using Ledgerline.Application.Platform;
using Ledgerline.Domain.Files;
using Ledgerline.Domain.Platform;

namespace Ledgerline.Application.Files;

public sealed record UploadFileReq(
    string FileName,
    string? ContentType,
    string ContentBase64,
    string? EntityType = null,
    int? EntityId = null,
    string? EntityCode = null,
    List<string>? Tags = null);

public sealed record RelinkFileReq(
    string? EntityType,
    int? EntityId,
    string? EntityCode,
    List<string>? Tags = null);

public sealed record CreateArchiveReq(
    string DocType,
    string DocNo,
    string SnapshotJson,
    string? Reason = null);

public sealed record RecordFieldChangesReq(
    string EntityType,
    int? EntityId,
    string EntityCode,
    Dictionary<string, string?> Before,
    Dictionary<string, string?> After);

/// Book-scoped File Center service with SHA-256 content-addressed deduplication (ported from Rust core/files).
public sealed class FileCenterService(
    IBlobStorage blobs,
    IFileAttachmentStore store,
    AccessControlService access,
    MultiBookManager books)
{
    public const int MaxFileSizeBytes = 25 * 1024 * 1024; // 25 MiB

    static readonly HashSet<string> BlockedContentTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "text/html",
        "application/xhtml+xml",
        "image/svg+xml",
        "application/javascript",
        "text/javascript",
        "application/x-sh",
        "application/x-msdownload"
    };

    static readonly string[] WritePermissions =
    [
        Permissions.GlPost,
        Permissions.ArWrite,
        Permissions.ApWrite,
        Permissions.BankWrite,
        Permissions.InventoryWrite,
        Permissions.TradeWrite,
        Permissions.TaxManage,
        Permissions.SettingsManage,
        Permissions.BooksManage
    ];

    public StoredAttachment Upload(int actorUserId, int bookId, UploadFileReq req)
    {
        if (string.IsNullOrWhiteSpace(req.ContentBase64))
            throw new ArgumentException("文件内容 (contentBase64) 不能为空");

        var raw = req.ContentBase64.Trim();
        var commaIdx = raw.IndexOf(',');
        if (raw.StartsWith("data:", StringComparison.OrdinalIgnoreCase) && commaIdx > 0)
            raw = raw[(commaIdx + 1)..];

        byte[] bytes;
        try
        {
            bytes = Convert.FromBase64String(raw);
        }
        catch (FormatException)
        {
            throw new ArgumentException("contentBase64 不是有效的 Base64 编码");
        }

        return UploadBytes(
            actorUserId,
            bookId,
            req.FileName,
            req.ContentType,
            bytes,
            req.EntityType,
            req.EntityId,
            req.EntityCode,
            req.Tags);
    }

    public StoredAttachment UploadBytes(
        int actorUserId,
        int bookId,
        string fileName,
        string? contentType,
        byte[] content,
        string? entityType = null,
        int? entityId = null,
        string? entityCode = null,
        IEnumerable<string>? tags = null)
    {
        RequireBookWrite(actorUserId, bookId);

        var safeName = NormalizeFileName(fileName);
        if (content.Length == 0)
            throw new ArgumentException("上传文件不能为空");
        if (content.Length > MaxFileSizeBytes)
            throw new ArgumentException($"文件大小超过上限（最大 {MaxFileSizeBytes / (1024 * 1024)} MB）");

        var mime = ResolveContentType(safeName, contentType);
        if (BlockedContentTypes.Contains(mime))
            throw new ArgumentException($"出于安全策略，不允许上传该文件类型：{mime}");

        var sha256 = Convert.ToHexString(SHA256.HashData(content)).ToLowerInvariant();
        var storageKey = $"book-{bookId}/{sha256}";

        // Content-addressed deduplication: only write blob if this SHA-256 is not already stored.
        if (!blobs.Exists(storageKey))
            blobs.Put(storageKey, content);

        var attachment = new StoredAttachment
        {
            BookId = bookId,
            FileName = safeName,
            ContentType = mime,
            SizeBytes = content.LongLength,
            Sha256 = sha256,
            EntityType = NormalizeOptionalCode(entityType),
            EntityId = entityId,
            EntityCode = entityCode?.Trim() ?? "",
            Tags = NormalizeTags(tags),
            UploadedByUserId = actorUserId,
            UploadedAtUtc = DateTime.UtcNow,
            StorageKey = storageKey
        };

        return store.Add(attachment);
    }

    public (StoredAttachment Metadata, byte[] Content) Download(int actorUserId, int bookId, int attachmentId)
    {
        RequireBookRead(actorUserId, bookId);

        var att = store.FindById(attachmentId);
        if (att == null || att.BookId != bookId)
            throw new NotFoundDomainException($"附件不存在：#{attachmentId}");

        var data = blobs.Get(att.StorageKey)
            ?? throw new NotFoundDomainException($"附件内容对象缺失：{att.StorageKey}");

        return (att, data);
    }

    public StoredAttachment AttachOrRelink(int actorUserId, int bookId, int attachmentId, RelinkFileReq req)
    {
        RequireBookWrite(actorUserId, bookId);

        var att = store.FindById(attachmentId);
        if (att == null || att.BookId != bookId)
            throw new NotFoundDomainException($"附件不存在：#{attachmentId}");

        att.EntityType = NormalizeOptionalCode(req.EntityType);
        att.EntityId = req.EntityId;
        att.EntityCode = req.EntityCode?.Trim() ?? "";
        if (req.Tags != null)
            att.Tags = NormalizeTags(req.Tags);

        return store.Update(att);
    }

    public void Delete(int actorUserId, int bookId, int attachmentId)
    {
        RequireBookWrite(actorUserId, bookId);

        var att = store.FindById(attachmentId);
        if (att == null || att.BookId != bookId)
            throw new NotFoundDomainException($"附件不存在：#{attachmentId}");

        store.Delete(attachmentId);

        // Release underlying blob only when no other attachment references this content hash.
        if (!store.IsStorageKeyReferenced(att.StorageKey))
            blobs.Delete(att.StorageKey);
    }

    public IReadOnlyList<StoredAttachment> ListByBook(int actorUserId, int bookId, string? tag = null, string? search = null)
    {
        RequireBookRead(actorUserId, bookId);
        return store.ListByBook(bookId, tag?.Trim(), search?.Trim());
    }

    public IReadOnlyList<StoredAttachment> ListByEntity(
        int actorUserId,
        int bookId,
        string entityType,
        int? entityId = null,
        string? entityCode = null)
    {
        RequireBookRead(actorUserId, bookId);
        var normalizedType = NormalizeOptionalCode(entityType);
        if (normalizedType == "")
            throw new ArgumentException("entityType 不能为空");
        return store.ListByEntity(bookId, normalizedType, entityId, entityCode?.Trim());
    }

    void RequireBookRead(int actorUserId, int bookId)
    {
        if (books.FindRecord(bookId) == null)
            throw new NotFoundDomainException($"账套不存在：#{bookId}");
        access.RequirePermission(actorUserId, bookId, Permissions.BooksRead);
    }

    void RequireBookWrite(int actorUserId, int bookId)
    {
        RequireBookRead(actorUserId, bookId);
        var canWrite = WritePermissions.Any(p => access.HasPermission(actorUserId, bookId, p));
        if (!canWrite)
            throw new ForbiddenDomainException("当前角色仅有只读权限，无法上传、关联或删除文件", Permissions.GlPost);
    }

    static string NormalizeFileName(string raw)
    {
        var t = raw?.Trim() ?? "";
        if (t.Length == 0 || t.Length > 250 || t.Any(c => char.IsControl(c) || c == '/' || c == '\\'))
            throw new ArgumentException($"文件名不合法：{raw}");
        return t;
    }

    static string NormalizeOptionalCode(string? raw) =>
        string.IsNullOrWhiteSpace(raw) ? "" : raw.Trim().ToUpperInvariant();

    static List<string> NormalizeTags(IEnumerable<string>? tags)
    {
        if (tags == null) return [];
        var list = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in tags)
        {
            var t = raw?.Trim() ?? "";
            if (t.Length == 0) continue;
            if (t.Length > 50 || t.Any(char.IsControl))
                throw new ArgumentException($"标签不合法：{raw}");
            if (seen.Add(t))
                list.Add(t);
        }
        return list;
    }

    static string ResolveContentType(string fileName, string? provided)
    {
        if (!string.IsNullOrWhiteSpace(provided))
            return provided.Trim().Split(';')[0].Trim().ToLowerInvariant();

        var ext = Path.GetExtension(fileName).TrimStart('.').ToLowerInvariant();
        return ext switch
        {
            "pdf" => "application/pdf",
            "png" => "image/png",
            "jpg" or "jpeg" => "image/jpeg",
            "gif" => "image/gif",
            "webp" => "image/webp",
            "xlsx" => "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            "xls" => "application/vnd.ms-excel",
            "docx" => "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
            "zip" => "application/zip",
            "csv" => "text/csv",
            "json" => "application/json",
            "txt" => "text/plain",
            _ => "application/octet-stream"
        };
    }
}

/// Immutable document archive versioning and field-level audit change log service (ported from Rust core/history).
public sealed class DocumentHistoryService(
    IDocumentHistoryStore store,
    AccessControlService access,
    MultiBookManager books)
{
    static readonly string[] WritePermissions =
    [
        Permissions.GlPost,
        Permissions.ArWrite,
        Permissions.ApWrite,
        Permissions.BankWrite,
        Permissions.InventoryWrite,
        Permissions.TradeWrite,
        Permissions.TaxManage,
        Permissions.SettingsManage,
        Permissions.BooksManage
    ];

    public DocumentArchiveVersion ArchiveDocument(int actorUserId, int bookId, CreateArchiveReq req) =>
        ArchiveDocument(actorUserId, bookId, req.DocType, req.DocNo, req.SnapshotJson, req.Reason);

    public DocumentArchiveVersion ArchiveDocument(
        int actorUserId,
        int bookId,
        string docType,
        string docNo,
        string snapshotJson,
        string? reason = null)
    {
        var actor = RequireBookWrite(actorUserId, bookId);

        var normType = NormalizeIdentifier(docType, "单据类型 (docType)");
        var normNo = NormalizeDocNo(docNo);
        if (string.IsNullOrWhiteSpace(snapshotJson))
            throw new ArgumentException("归档快照内容 (snapshotJson) 不能为空");

        var version = new DocumentArchiveVersion
        {
            BookId = bookId,
            DocType = normType,
            DocNo = normNo,
            Version = 0, // Auto-incremented atomically by store per (BookId, DocType, DocNo)
            SnapshotJson = snapshotJson,
            ArchivedByUserId = actor.Id,
            ArchivedByName = string.IsNullOrWhiteSpace(actor.DisplayName) ? actor.Username : actor.DisplayName,
            ArchivedAtUtc = DateTime.UtcNow,
            Reason = reason?.Trim() ?? ""
        };

        return store.AddArchive(version);
    }

    public IReadOnlyList<DocumentArchiveVersion> ListArchives(
        int actorUserId,
        int bookId,
        string? docType = null,
        string? docNo = null)
    {
        RequireBookRead(actorUserId, bookId);
        var normType = string.IsNullOrWhiteSpace(docType) ? null : docType.Trim().ToUpperInvariant();
        var normNo = string.IsNullOrWhiteSpace(docNo) ? null : docNo.Trim();
        return store.ListArchives(bookId, normType, normNo);
    }

    /// Computes and persists field-level diffs between beforeDict and afterDict (ignoring unchanged fields).
    public IReadOnlyList<FieldChangeEntry> RecordDiff(
        int bookId,
        string entityType,
        int? entityId,
        string entityCode,
        IReadOnlyDictionary<string, string?> beforeDict,
        IReadOnlyDictionary<string, string?> afterDict,
        int actorUserId,
        string? actorName = null)
    {
        var normType = NormalizeIdentifier(entityType, "实体类型 (entityType)");
        var normCode = entityCode?.Trim() ?? "";
        var resolvedActorName = !string.IsNullOrWhiteSpace(actorName)
            ? actorName.Trim()
            : $"user#{actorUserId}";

        var allKeys = new SortedSet<string>(beforeDict.Keys, StringComparer.OrdinalIgnoreCase);
        allKeys.UnionWith(afterDict.Keys);

        var now = DateTime.UtcNow;
        var entries = new List<FieldChangeEntry>();
        foreach (var field in allKeys)
        {
            if (string.IsNullOrWhiteSpace(field)) continue;
            beforeDict.TryGetValue(field, out var oldVal);
            afterDict.TryGetValue(field, out var newVal);
            if (string.Equals(oldVal, newVal, StringComparison.Ordinal))
                continue;

            entries.Add(new FieldChangeEntry
            {
                BookId = bookId,
                EntityType = normType,
                EntityId = entityId,
                EntityCode = normCode,
                FieldName = field.Trim(),
                OldValue = oldVal,
                NewValue = newVal,
                ActorUserId = actorUserId,
                ActorName = resolvedActorName,
                TimestampUtc = now
            });
        }

        return entries.Count == 0 ? [] : store.AddChanges(entries);
    }

    public IReadOnlyList<FieldChangeEntry> RecordDiff(int actorUserId, int bookId, RecordFieldChangesReq req)
    {
        var actor = RequireBookWrite(actorUserId, bookId);
        var actorName = string.IsNullOrWhiteSpace(actor.DisplayName) ? actor.Username : actor.DisplayName;
        return RecordDiff(
            bookId,
            req.EntityType,
            req.EntityId,
            req.EntityCode,
            req.Before ?? new Dictionary<string, string?>(),
            req.After ?? new Dictionary<string, string?>(),
            actor.Id,
            actorName);
    }

    public IReadOnlyList<FieldChangeEntry> QueryChanges(
        int actorUserId,
        int bookId,
        string? entityType = null,
        int? entityId = null,
        string? entityCode = null,
        string? fieldName = null,
        DateTime? fromUtc = null,
        DateTime? toUtc = null,
        int limit = 200)
    {
        RequireBookRead(actorUserId, bookId);
        return store.QueryChanges(
            bookId,
            string.IsNullOrWhiteSpace(entityType) ? null : entityType.Trim().ToUpperInvariant(),
            entityId,
            string.IsNullOrWhiteSpace(entityCode) ? null : entityCode.Trim(),
            string.IsNullOrWhiteSpace(fieldName) ? null : fieldName.Trim(),
            fromUtc,
            toUtc,
            Math.Clamp(limit, 1, 1000));
    }

    void RequireBookRead(int actorUserId, int bookId)
    {
        if (books.FindRecord(bookId) == null)
            throw new NotFoundDomainException($"账套不存在：#{bookId}");
        access.RequirePermission(actorUserId, bookId, Permissions.BooksRead);
    }

    UserAccount RequireBookWrite(int actorUserId, int bookId)
    {
        var actor = access.RequireActiveUser(actorUserId);
        RequireBookRead(actorUserId, bookId);
        var canWrite = WritePermissions.Any(p => access.HasPermission(actorUserId, bookId, p));
        if (!canWrite)
            throw new ForbiddenDomainException("当前角色仅有只读权限，无法写入归档或字段变更日志", Permissions.GlPost);
        return actor;
    }

    static string NormalizeIdentifier(string raw, string label)
    {
        var t = raw?.Trim() ?? "";
        if (t.Length == 0 || t.Length > 64 || !t.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '.' or '_'))
            throw new ArgumentException($"{label}不合法（1-64位字母、数字、-、.、_）：{raw}");
        return t.ToUpperInvariant();
    }

    static string NormalizeDocNo(string raw)
    {
        var t = raw?.Trim() ?? "";
        if (t.Length == 0 || t.Length > 64)
            throw new ArgumentException($"单据号 (docNo) 长度必须在 1-64 之间：{raw}");
        return t;
    }
}
