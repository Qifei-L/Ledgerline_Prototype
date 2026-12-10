using System.Security.Cryptography;
using Ledgerline.Application.Governance;
using Ledgerline.Application.Platform;
using Ledgerline.Domain.Files;
using Ledgerline.Domain.GeneralLedger;
using Ledgerline.Domain.Platform;
using Ledgerline.Domain.Abstractions.BookStore;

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

/// 单据附件区的一个文件：From = 从哪张单据带过来（只读；null = 这张单据自己的），CanDelete = 现在能不能删。
public sealed record DocFileView(int Id, string FileName, string ContentType, long SizeBytes, string UploadedBy, DateTime UploadedAtUtc,
    string? From, bool CanDelete);

/// 一张单据的附件区：自己的文件在前，带过来的在后。CanAdd = 这个人能加附件；Posted = 单据已过账（自己的文件也不能删）。
public sealed record DocFilesView(IReadOnlyList<DocFileView> Files, bool CanAdd, bool Posted);

/// 单据附件挂在哪类单据上（附件的 EntityType；EntityCode = 单号）。草稿挂草稿号，已过账单据挂过账单号。
public static class DocFileKinds
{
    public const string Voucher = "VOUCHER";
    public const string Invoice = "INVOICE-DRAFT";
    public const string Order = "ORDER";
    public const string Note = "NOTE-DRAFT";
    public const string ReturnOrder = "RETURN-ORDER";
    public const string BankDoc = "PAYMENT-DOC";
    public const string BankTransfer = "BANK-TRANSFER";
    public const string Application = "APPLICATION";
    public const string InvDoc = "INV-DOC";
    public const string Transfer = "TRANSFER";
    public const string PhysCount = "PHYS-COUNT";
    public const string Revaluation = "REVALUATION";
    /// 已过账单据（单据卡片 /gl/doc）。
    public const string Posted = "GL-DOC";

    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        { Voucher, Invoice, Order, Note, ReturnOrder, BankDoc, BankTransfer, Application, InvDoc, Transfer, PhysCount, Revaluation, Posted };
}

public sealed record CreateArchiveReq(
    string DocType,
    string DocNo,
    string SnapshotJson,
    string? Reason = null);

/// Book-scoped File Center service with SHA-256 content-addressed deduplication (ported from Rust core/files).
/// 每个方法都经过 BookCommandExecutor（权限、本账套锁、审计）。
public sealed class FileCenterService(
    IBlobStorage blobs,
    IFileAttachmentStore store,
    AccessControlService access,
    BookCommandExecutor exec)
{
    static ApprovalRequirement NoPosting => L.Cached<ApprovalRequirement>(() => ApprovalRequirement.Exempt(L.T("Stores the attachment only; nothing is posted")));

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
            throw new ArgumentException(L.T("The file content (contentBase64) cannot be empty"));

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
            throw new ArgumentException(L.T("contentBase64 is not valid Base64"));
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
            throw new ArgumentException(L.T("The uploaded file cannot be empty"));
        if (content.Length > MaxFileSizeBytes)
            throw new ArgumentException(L.T("The file exceeds the size limit (maximum {0} MB)", MaxFileSizeBytes / (1024 * 1024)));

        var mime = ResolveContentType(safeName, contentType);
        if (BlockedContentTypes.Contains(mime))
            throw new ArgumentException(L.T("For security reasons this file type cannot be uploaded: {0}", mime));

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
                throw new NotFoundDomainException(L.T("Attachment does not exist: #{0}", attachmentId));

            var data = blobs.Get(att.StorageKey)
                ?? throw new NotFoundDomainException(L.T("The attachment content object is missing: {0}", att.StorageKey));

            return (att, data);
        });

    public StoredAttachment AttachOrRelink(Caller caller, int attachmentId, RelinkFileReq req) =>
        exec.Write(caller, WritePermission(caller), NoPosting, AuditAction.FileRelinked, gl =>
        {
            var att = store.FindById(attachmentId);
            if (att == null || att.BookId != caller.BookId)
                throw new NotFoundDomainException(L.T("Attachment does not exist: #{0}", attachmentId));
            if (DocLocked(gl, att.EntityType, att.EntityCode))
                throw new ArgumentException(L.T("{0} is posted; its attachments cannot be moved elsewhere (kept as audit evidence)", att.EntityCode));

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
                throw new NotFoundDomainException(L.T("Attachment does not exist: #{0}", attachmentId));
            if (DocLocked(gl, att.EntityType, att.EntityCode))
                throw new ArgumentException(L.T("{0} is posted; its attachments cannot be deleted (kept as audit evidence)", att.EntityCode));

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
                throw new ArgumentException(L.T("entityType cannot be empty"));
            return store.ListByEntity(caller.BookId, normalizedType, entityId, entityCode?.Trim());
        });

    // ---------- 单据上的附件（单据页面的附件区） ----------

    /// 一张单据的附件：自己的在前，再加带过来的（只读）——已过账单据带上过出它的草稿 / 订单的文件，
    /// 更正单带上原单（连同过出原单的草稿）的文件。文件不挪，只在列出时按单据的来源找。
    public DocFilesView DocFiles(Caller caller, string kind, string no) =>
        exec.Read(caller, Permissions.BooksRead, gl =>
        {
            var type = NormalizeDocKind(kind);
            no = no?.Trim() ?? "";
            var canWrite = CanWrite(caller);
            if (no == "") return new DocFilesView([], false, false);
            var posted = DocLocked(gl, type, no);
            var files = new List<DocFileView>();
            var seen = new HashSet<int>();
            void Add(string t, string code, string? from, bool deletable)
            {
                foreach (var a in store.ListByEntity(caller.BookId, t, null, code))
                    if (seen.Add(a.Id)) files.Add(View(a, from, deletable));
            }
            Add(type, no, null, canWrite && !posted);
            foreach (var (t, code, label) in Inherited(gl, type, no)) Add(t, code, label, false);
            return new DocFilesView(files, canWrite, posted);
        });

    /// 给一张单据加附件（草稿或已过账单据都可以加；单据要存在）。
    public StoredAttachment AddDocFile(Caller caller, string kind, string no, string fileName, string? contentType, byte[] content)
    {
        var type = NormalizeDocKind(kind);
        no = no?.Trim() ?? "";
        exec.Read(caller, Permissions.BooksRead, gl => DocExists(gl, type, no) ? 0 : throw new NotFoundDomainException(L.T("Document not found: {0}", no)));
        return UploadBytes(caller, fileName, contentType, content, type, null, no);
    }

    DocFileView View(StoredAttachment a, string? from, bool deletable)
    {
        var u = access.FindUser(a.UploadedByUserId);
        var who = u == null ? "" : u.DisplayName != "" ? u.DisplayName : u.Username;
        return new DocFileView(a.Id, a.FileName, a.ContentType, a.SizeBytes, who, a.UploadedAtUtc, from, deletable);
    }

    bool CanWrite(Caller c) => WritePermissions.Any(p => access.HasPermission(c.UserId, c.BookId, p));

    static string NormalizeDocKind(string kind)
    {
        var t = NormalizeOptionalCode(kind);
        return DocFileKinds.All.Contains(t) ? t : throw new ArgumentException(L.T("Unknown document type: {0}", kind));
    }

    static bool DocExists(GlBook gl, string type, string no)
    {
        var m = gl.M;
        return type switch
        {
            DocFileKinds.Voucher => m.Vouchers.HasNo(no),
            DocFileKinds.Invoice => m.InvoiceDrafts.HasNo(no),
            DocFileKinds.Order => m.Orders.HasNo(no),
            DocFileKinds.Note => m.NoteDrafts.HasNo(no),
            DocFileKinds.ReturnOrder => m.ReturnOrders.HasNo(no),
            DocFileKinds.BankDoc => m.PaymentDocs.HasNo(no),
            DocFileKinds.BankTransfer => m.TransferDocs.HasNo(no),
            DocFileKinds.Application => m.ApplicationDocs.HasNo(no),
            DocFileKinds.InvDoc => m.InvDocs.HasNo(no),
            DocFileKinds.Transfer => m.Transfers.HasNo(no),
            DocFileKinds.PhysCount => m.PhysCounts.HasNo(no),
            DocFileKinds.Revaluation => m.RevalDrafts.HasNo(no),
            DocFileKinds.Posted => gl.Doc(no) != null,
            _ => false
        };
    }

    /// 这张单据已经过账（订单、退货订单：已经过出过单据）：它的附件不能删、不能改挂，留作审计依据。
    /// 不是单据附件的文件（别的 EntityType）不受影响。
    static bool DocLocked(GlBook gl, string type, string no)
    {
        if (string.IsNullOrWhiteSpace(no)) return false;
        var m = gl.M;
        return type.ToUpperInvariant() switch
        {
            DocFileKinds.Voucher => m.Vouchers.HasNoNotOpen(no),
            DocFileKinds.Invoice => m.InvoiceDrafts.HasNoNotOpen(no),
            DocFileKinds.Order => m.Orders.HasNoWithPosting(no),
            DocFileKinds.Note => m.NoteDrafts.HasNoNotOpen(no),
            DocFileKinds.ReturnOrder => m.ReturnOrders.HasNoWithPosting(no),
            DocFileKinds.BankDoc => m.PaymentDocs.HasNoNotOpen(no),
            DocFileKinds.BankTransfer => m.TransferDocs.HasNoNotOpen(no),
            DocFileKinds.Application => m.ApplicationDocs.HasNoNotOpen(no),
            DocFileKinds.InvDoc => m.InvDocs.HasNoNotOpen(no),
            DocFileKinds.Transfer => m.Transfers.HasNoNotOpen(no),
            DocFileKinds.PhysCount => m.PhysCounts.HasNoNotOpen(no),
            DocFileKinds.Revaluation => m.RevalDrafts.HasNoNotOpen(no),
            DocFileKinds.Posted => gl.Doc(no) != null,
            _ => false
        };
    }

    /// 带过来的文件在哪：已过账单据 → 过出它的草稿 / 订单；更正单 → 原单（核销单是原核销单）和过出原单的草稿。
    static IEnumerable<(string Type, string Code, string Label)> Inherited(GlBook gl, string type, string no)
    {
        if (type == DocFileKinds.Posted)
        {
            foreach (var s in Sources(gl.M, no)) yield return s;
            yield break;
        }
        if (PostedDocOps.CorrectionOf(gl.M, no)?.CorrectsNo is not { } orig) yield break;
        if (type == DocFileKinds.Application)
        {
            yield return (DocFileKinds.Application, orig, L.T("Original document {0}", orig));
            yield break;
        }
        yield return (DocFileKinds.Posted, orig, L.T("Original document {0}", orig));
        foreach (var (t, code, label) in Sources(gl.M, orig))
            if (!(t == type && code == no)) yield return (t, code, L.T("{0} (original document {1})", label, orig));
    }

    /// 过出这张已过账单据的草稿、订单（按草稿上记的过账单号找）。
    static IEnumerable<(string Type, string Code, string Label)> Sources(BcMaster m, string docNo)
    {
        foreach (var x in m.Vouchers.OfPostedDocNo(docNo))
            yield return (DocFileKinds.Voucher, x.No, L.T("Voucher document {0}", x.No));
        foreach (var x in m.InvoiceDrafts.OfPostedDocNo(docNo))
            yield return (DocFileKinds.Invoice, x.No, $"{(x.Side == OrderSide.Sales ? L.T("Sales invoice") : L.T("Purchase invoice"))} {x.No}");
        foreach (var x in m.Orders.OfPostedDocNo(docNo))
            yield return (DocFileKinds.Order, x.No, $"{(x.Side == OrderSide.Sales ? L.T("Sales order") : L.T("Purchase order"))} {x.No}");
        foreach (var x in m.NoteDrafts.OfPostedDocNo(docNo))
            yield return (DocFileKinds.Note, x.No, $"{x.Kind.Text()} {x.No}");
        foreach (var x in m.ReturnOrders.OfPostedDocNo(docNo))
            yield return (DocFileKinds.ReturnOrder, x.No, L.T("Return order {0}", x.No));
        foreach (var x in m.PaymentDocs.OfPostedDocNo(docNo))
            yield return (DocFileKinds.BankDoc, x.No, $"{(x.Direction == PaymentDirection.Receipt ? L.T("Receipt document") : L.T("Payment document"))} {x.No}");
        foreach (var x in m.TransferDocs.OfPostedDocNo(docNo))
            yield return (DocFileKinds.BankTransfer, x.No, L.T("Transfer voucher {0}", x.No));
        foreach (var x in m.InvDocs.OfPostedDocNo(docNo))
            yield return (DocFileKinds.InvDoc, x.No, $"{x.Kind.KindText()} {x.No}");
        foreach (var x in m.Transfers.OfShipOrReceiveDocNo(docNo))
            yield return (DocFileKinds.Transfer, x.No, L.T("Transfer order {0}", x.No));
        foreach (var x in m.PhysCounts.OfPostedDocNo(docNo))
            yield return (DocFileKinds.PhysCount, x.No, L.T("Physical count {0}", x.No));
        foreach (var x in m.RevalDrafts.OfPostedDocNo(docNo))
            yield return (DocFileKinds.Revaluation, x.No, L.T("Inventory revaluation {0}", x.No));
    }

    /// 上传、关联、删除文件：先要能看这本账，再要有任一写权限（过账、往来、银行、存货、购销、税务、设置、账套管理）。
    /// 给统一入口的是调用方有的第一个写权限。
    string WritePermission(Caller c)
    {
        access.RequirePermission(c.UserId, c.BookId, Permissions.BooksRead);
        return WritePermissions.FirstOrDefault(p => access.HasPermission(c.UserId, c.BookId, p))
            ?? throw new ForbiddenDomainException(L.T("The current role is read-only and cannot upload, link or delete files"), Permissions.GlPost);
    }

    static string NormalizeFileName(string raw)
    {
        var t = raw?.Trim() ?? "";
        if (t.Length == 0 || t.Length > 250 || t.Any(c => char.IsControl(c) || c == '/' || c == '\\'))
            throw new ArgumentException(L.T("Invalid file name: {0}", raw));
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
                throw new ArgumentException(L.T("Invalid tag: {0}", raw));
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
    static ApprovalRequirement NoPosting => L.Cached<ApprovalRequirement>(() => ApprovalRequirement.Exempt(L.T("Stores document archives or field change records only; nothing is posted")));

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

        var normType = NormalizeIdentifier(req.DocType, L.T("Document type (docType)"));
        var normNo = NormalizeDocNo(req.DocNo);
        if (string.IsNullOrWhiteSpace(req.SnapshotJson))
            throw new ArgumentException(L.T("The archive snapshot content (snapshotJson) cannot be empty"));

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
    }, v => L.T("{0} {1} version {2}", v.DocType, v.DocNo, v.Version));

    public IReadOnlyList<DocumentArchiveVersion> ListArchives(Caller caller, string? docType = null, string? docNo = null) =>
        exec.Read(caller, Permissions.BooksRead, gl =>
        {
            var normType = string.IsNullOrWhiteSpace(docType) ? null : docType.Trim().ToUpperInvariant();
            var normNo = string.IsNullOrWhiteSpace(docNo) ? null : docNo.Trim();
            return store.ListArchives(caller.BookId, normType, normNo);
        });

    /// 写归档：先要是在用的用户、能看这本账，再要有任一写权限。给统一入口的是调用方有的第一个写权限。
    string WritePermission(Caller c)
    {
        access.RequireActiveUser(c.UserId);
        access.RequirePermission(c.UserId, c.BookId, Permissions.BooksRead);
        return WritePermissions.FirstOrDefault(p => access.HasPermission(c.UserId, c.BookId, p))
            ?? throw new ForbiddenDomainException(L.T("The current role is read-only and cannot write archives"), Permissions.GlPost);
    }

    static string NormalizeIdentifier(string raw, string label)
    {
        var t = raw?.Trim() ?? "";
        if (t.Length == 0 || t.Length > 64 || !t.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '.' or '_'))
            throw new ArgumentException(L.T("{0} is not valid (1-64 letters, digits, -, ., _): {1}", label, raw));
        return t.ToUpperInvariant();
    }

    static string NormalizeDocNo(string raw)
    {
        var t = raw?.Trim() ?? "";
        if (t.Length == 0 || t.Length > 64)
            throw new ArgumentException(L.T("The document no. (docNo) must be 1-64 characters long: {0}", raw));
        return t;
    }
}
