using System.Security.Cryptography;
using Ledgerline.Application.Governance;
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
/// 每个方法都经过 BookCommandExecutor（权限、本账套锁、审计）。
public sealed class FileCenterService(
    IBlobStorage blobs,
    IFileAttachmentStore store,
    AccessControlService access,
    BookCommandExecutor exec)
{
    static readonly ApprovalRequirement NoPosting = ApprovalRequirement.Exempt("只存附件，不过账");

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

    public StoredAttachment Upload(Caller caller, UploadFileReq req)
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
            caller,
            req.FileName,
            req.ContentType,
            bytes,
            req.EntityType,
            req.EntityId,
            req.EntityCode,
            req.Tags);
    }

    public StoredAttachment UploadBytes(
        Caller caller,
        string fileName,
        string? contentType,
        byte[] content,
        string? entityType = null,
        int? entityId = null,
        string? entityCode = null,
        IEnumerable<string>? tags = null) =>
        exec.Write(caller, WritePermission(caller), NoPosting, AuditAction.FileUploaded, gl =>
    {
        var bookId = caller.BookId;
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
            UploadedByUserId = caller.UserId,
            UploadedAtUtc = DateTime.UtcNow,
            StorageKey = storageKey
        };

        return store.Add(attachment);
    }, a => $"#{a.Id} {a.FileName}");

    public (StoredAttachment Metadata, byte[] Content) Download(Caller caller, int attachmentId) =>
        exec.Read(caller, Permissions.BooksRead, gl =>
        {
            var att = store.FindById(attachmentId);
            if (att == null || att.BookId != caller.BookId)
                throw new NotFoundDomainException($"附件不存在：#{attachmentId}");

            var data = blobs.Get(att.StorageKey)
                ?? throw new NotFoundDomainException($"附件内容对象缺失：{att.StorageKey}");

            return (att, data);
        });

    public StoredAttachment AttachOrRelink(Caller caller, int attachmentId, RelinkFileReq req) =>
        exec.Write(caller, WritePermission(caller), NoPosting, AuditAction.FileRelinked, gl =>
        {
            var att = store.FindById(attachmentId);
            if (att == null || att.BookId != caller.BookId)
                throw new NotFoundDomainException($"附件不存在：#{attachmentId}");

            att.EntityType = NormalizeOptionalCode(req.EntityType);
            att.EntityId = req.EntityId;
            att.EntityCode = req.EntityCode?.Trim() ?? "";
            if (req.Tags != null)
                att.Tags = NormalizeTags(req.Tags);

            return store.Update(att);
        }, a => $"#{a.Id} {a.FileName} → {a.EntityType} {a.EntityCode}".TrimEnd());

    public void Delete(Caller caller, int attachmentId) =>
        exec.Write(caller, WritePermission(caller), NoPosting, AuditAction.FileDeleted, gl =>
        {
            var att = store.FindById(attachmentId);
            if (att == null || att.BookId != caller.BookId)
                throw new NotFoundDomainException($"附件不存在：#{attachmentId}");

            store.Delete(attachmentId);

            // Release underlying blob only when no other attachment references this content hash.
            if (!store.IsStorageKeyReferenced(att.StorageKey))
                blobs.Delete(att.StorageKey);
            return att;
        }, a => $"#{a.Id} {a.FileName}");

    public IReadOnlyList<StoredAttachment> ListByBook(Caller caller, string? tag = null, string? search = null) =>
        exec.Read(caller, Permissions.BooksRead, gl => store.ListByBook(caller.BookId, tag?.Trim(), search?.Trim()));

    public IReadOnlyList<StoredAttachment> ListByEntity(
        Caller caller,
        string entityType,
        int? entityId = null,
        string? entityCode = null) =>
        exec.Read(caller, Permissions.BooksRead, gl =>
        {
            var normalizedType = NormalizeOptionalCode(entityType);
            if (normalizedType == "")
                throw new ArgumentException("entityType 不能为空");
            return store.ListByEntity(caller.BookId, normalizedType, entityId, entityCode?.Trim());
        });

    /// 上传、关联、删除文件：先要能看这本账，再要有任一写权限（过账、往来、银行、存货、购销、税务、设置、账套管理）。
    /// 给统一入口的是调用方有的第一个写权限。
    string WritePermission(Caller c)
    {
        access.RequirePermission(c.UserId, c.BookId, Permissions.BooksRead);
        return WritePermissions.FirstOrDefault(p => access.HasPermission(c.UserId, c.BookId, p))
            ?? throw new ForbiddenDomainException("当前角色仅有只读权限，无法上传、关联或删除文件", Permissions.GlPost);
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
/// 每个方法都经过 BookCommandExecutor（权限、本账套锁、审计）。
public sealed class DocumentHistoryService(
    IDocumentHistoryStore store,
    AccessControlService access,
    BookCommandExecutor exec)
{
    static readonly ApprovalRequirement NoPosting = ApprovalRequirement.Exempt("只存单据归档或字段变更记录，不过账");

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

    public DocumentArchiveVersion ArchiveDocument(Caller caller, CreateArchiveReq req) =>
        exec.Write(caller, WritePermission(caller), NoPosting, AuditAction.HistoryArchived, gl =>
    {
        var actor = access.RequireActiveUser(caller.UserId);

        var normType = NormalizeIdentifier(req.DocType, "单据类型 (docType)");
        var normNo = NormalizeDocNo(req.DocNo);
        if (string.IsNullOrWhiteSpace(req.SnapshotJson))
            throw new ArgumentException("归档快照内容 (snapshotJson) 不能为空");

        var version = new DocumentArchiveVersion
        {
            BookId = caller.BookId,
            DocType = normType,
            DocNo = normNo,
            Version = 0, // Auto-incremented atomically by store per (BookId, DocType, DocNo)
            SnapshotJson = req.SnapshotJson,
            ArchivedByUserId = actor.Id,
            ArchivedByName = string.IsNullOrWhiteSpace(actor.DisplayName) ? actor.Username : actor.DisplayName,
            ArchivedAtUtc = DateTime.UtcNow,
            Reason = req.Reason?.Trim() ?? ""
        };

        return store.AddArchive(version);
    }, v => $"{v.DocType} {v.DocNo} 第 {v.Version} 版");

    public IReadOnlyList<DocumentArchiveVersion> ListArchives(Caller caller, string? docType = null, string? docNo = null) =>
        exec.Read(caller, Permissions.BooksRead, gl =>
        {
            var normType = string.IsNullOrWhiteSpace(docType) ? null : docType.Trim().ToUpperInvariant();
            var normNo = string.IsNullOrWhiteSpace(docNo) ? null : docNo.Trim();
            return store.ListArchives(caller.BookId, normType, normNo);
        });

    /// Computes and persists field-level diffs between beforeDict and afterDict (ignoring unchanged fields).
    IReadOnlyList<FieldChangeEntry> RecordDiff(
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

    public IReadOnlyList<FieldChangeEntry> RecordDiff(Caller caller, RecordFieldChangesReq req) =>
        exec.Write(caller, WritePermission(caller), NoPosting, AuditAction.HistoryChangesRecorded, gl =>
    {
        var actor = access.RequireActiveUser(caller.UserId);
        var actorName = string.IsNullOrWhiteSpace(actor.DisplayName) ? actor.Username : actor.DisplayName;
        return RecordDiff(
            caller.BookId,
            req.EntityType,
            req.EntityId,
            req.EntityCode,
            req.Before ?? new Dictionary<string, string?>(),
            req.After ?? new Dictionary<string, string?>(),
            actor.Id,
            actorName);
    }, r => $"{req.EntityType} {req.EntityCode}：{r.Count} 个字段");

    public IReadOnlyList<FieldChangeEntry> QueryChanges(
        Caller caller,
        string? entityType = null,
        int? entityId = null,
        string? entityCode = null,
        string? fieldName = null,
        DateTime? fromUtc = null,
        DateTime? toUtc = null,
        int limit = 200) =>
        exec.Read(caller, Permissions.BooksRead, gl => store.QueryChanges(
            caller.BookId,
            string.IsNullOrWhiteSpace(entityType) ? null : entityType.Trim().ToUpperInvariant(),
            entityId,
            string.IsNullOrWhiteSpace(entityCode) ? null : entityCode.Trim(),
            string.IsNullOrWhiteSpace(fieldName) ? null : fieldName.Trim(),
            fromUtc,
            toUtc,
            Math.Clamp(limit, 1, 1000)));

    /// 写归档、字段变更：先要是在用的用户、能看这本账，再要有任一写权限。给统一入口的是调用方有的第一个写权限。
    string WritePermission(Caller c)
    {
        access.RequireActiveUser(c.UserId);
        access.RequirePermission(c.UserId, c.BookId, Permissions.BooksRead);
        return WritePermissions.FirstOrDefault(p => access.HasPermission(c.UserId, c.BookId, p))
            ?? throw new ForbiddenDomainException("当前角色仅有只读权限，无法写入归档或字段变更日志", Permissions.GlPost);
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
