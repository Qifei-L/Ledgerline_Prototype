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

/// One file in a document's attachments area: From = which document it was brought over from (read-only; null = this document's own), CanDelete = whether it can be deleted now.
public sealed record DocFileView(int Id, string FileName, string ContentType, long SizeBytes, string UploadedBy, DateTime UploadedAtUtc,
    string? From, bool CanDelete);

/// The attachments area of one document: its own files first, those brought over after. CanAdd = this person can add attachments; Posted = the document is posted (its own files cannot be deleted either).
public sealed record DocFilesView(IReadOnlyList<DocFileView> Files, bool CanAdd, bool Posted);

/// Which kind of document the attachments hang on (the attachment's EntityType; EntityCode = document number). A draft hangs on the draft number, a posted document on the posted number.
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
    /// A posted document (document card /gl/doc).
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
/// Every method goes through BookCommandExecutor (permissions, this book's lock, audit).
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

    // ---------- Attachments on documents (the attachments area of a document page) ----------

    /// The attachments of one document: its own first, then those brought over (read-only) - a posted document brings the files of the draft / order that issued it,
    /// a correction document brings the files of the original (together with the draft that issued the original). Files are not moved; they are only looked up by the document's origin when listed.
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

    /// Add an attachment to a document (drafts and posted documents can both have them; the document must exist).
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

    /// This document is already posted (an order or return order: it has already issued documents): its attachments cannot be deleted or re-attached, and are kept as audit evidence.
    /// Files that are not document attachments (other EntityType) are not affected.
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

    /// Where the brought-over files come from: posted document -> the draft / order that issued it; correction document -> the original (for an application document, the original application document) and the draft that issued the original.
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

    /// The draft / order that issued this posted document (found by the posted number recorded on the draft).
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

    /// Upload, link and delete files: first one must be able to see this book, then have any write permission (posting, parties, bank, inventory, trade, tax, setup, book management).
    /// What is given to the unified entry is the first write permission the caller has.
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
/// Every method goes through BookCommandExecutor (permissions, this book's lock, audit).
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

    /// Writing the archive: first one must be an active user able to see this book, then have any write permission. What is given to the unified entry is the first write permission the caller has.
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
