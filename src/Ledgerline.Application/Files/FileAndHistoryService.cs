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
            if (DocLocked(gl, att.EntityType, att.EntityCode))
                throw new ArgumentException($"{att.EntityCode} 已过账，它的附件不能改挂到别处（留作审计依据）");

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
            if (DocLocked(gl, att.EntityType, att.EntityCode))
                throw new ArgumentException($"{att.EntityCode} 已过账，它的附件不能删除（留作审计依据）");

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
        exec.Read(caller, Permissions.BooksRead, gl => DocExists(gl, type, no) ? 0 : throw new NotFoundDomainException($"找不到单据：{no}"));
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
        return DocFileKinds.All.Contains(t) ? t : throw new ArgumentException($"不认识的单据类型：{kind}");
    }

    static bool DocExists(GlBook gl, string type, string no)
    {
        var m = gl.M;
        return type switch
        {
            DocFileKinds.Voucher => m.Vouchers.Any(x => x.No == no),
            DocFileKinds.Invoice => m.InvoiceDrafts.Any(x => x.No == no),
            DocFileKinds.Order => m.Orders.Any(x => x.No == no),
            DocFileKinds.Note => m.NoteDrafts.Any(x => x.No == no),
            DocFileKinds.ReturnOrder => m.ReturnOrders.Any(x => x.No == no),
            DocFileKinds.BankDoc => m.PaymentDocs.Any(x => x.No == no),
            DocFileKinds.BankTransfer => m.TransferDocs.Any(x => x.No == no),
            DocFileKinds.Application => m.ApplicationDocs.Any(x => x.No == no),
            DocFileKinds.InvDoc => m.InvDocs.Any(x => x.No == no),
            DocFileKinds.Transfer => m.Transfers.Any(x => x.No == no),
            DocFileKinds.PhysCount => m.PhysCounts.Any(x => x.No == no),
            DocFileKinds.Revaluation => m.RevalDrafts.Any(x => x.No == no),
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
            DocFileKinds.Voucher => m.Vouchers.Any(x => x.No == no && x.Status != VoucherStatus.Open),
            DocFileKinds.Invoice => m.InvoiceDrafts.Any(x => x.No == no && x.Status != InvoiceDraftStatus.Open),
            DocFileKinds.Order => m.Orders.Any(x => x.No == no && x.PostedDocs.Count > 0),
            DocFileKinds.Note => m.NoteDrafts.Any(x => x.No == no && x.Status != NoteStatus.Draft),
            DocFileKinds.ReturnOrder => m.ReturnOrders.Any(x => x.No == no && x.PostedDocs.Count > 0),
            DocFileKinds.BankDoc => m.PaymentDocs.Any(x => x.No == no && x.Status != BankDocStatus.Open),
            DocFileKinds.BankTransfer => m.TransferDocs.Any(x => x.No == no && x.Status != BankDocStatus.Open),
            DocFileKinds.Application => m.ApplicationDocs.Any(x => x.No == no && x.Status != ApplicationDocStatus.Open),
            DocFileKinds.InvDoc => m.InvDocs.Any(x => x.No == no && x.Status != InvDocStatus.Open),
            DocFileKinds.Transfer => m.Transfers.Any(x => x.No == no && x.Status != TransferStatus.Open),
            DocFileKinds.PhysCount => m.PhysCounts.Any(x => x.No == no && x.Status != PhysCountStatus.Open),
            DocFileKinds.Revaluation => m.RevalDrafts.Any(x => x.No == no && x.Status != RevalDraftStatus.Open),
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
            yield return (DocFileKinds.Application, orig, $"原单 {orig}");
            yield break;
        }
        yield return (DocFileKinds.Posted, orig, $"原单 {orig}");
        foreach (var (t, code, label) in Sources(gl.M, orig))
            if (!(t == type && code == no)) yield return (t, code, $"{label}（原单 {orig}）");
    }

    /// 过出这张已过账单据的草稿、订单（按草稿上记的过账单号找）。
    static IEnumerable<(string Type, string Code, string Label)> Sources(BcMaster m, string docNo)
    {
        foreach (var x in m.Vouchers.Where(x => x.PostedDocNo == docNo))
            yield return (DocFileKinds.Voucher, x.No, $"凭证单 {x.No}");
        foreach (var x in m.InvoiceDrafts.Where(x => x.PostedDocNo == docNo))
            yield return (DocFileKinds.Invoice, x.No, $"{(x.Side == OrderSide.Sales ? "销售发票" : "采购发票")} {x.No}");
        foreach (var x in m.Orders.Where(x => x.PostedDocs.Contains(docNo)))
            yield return (DocFileKinds.Order, x.No, $"{(x.Side == OrderSide.Sales ? "销售订单" : "采购订单")} {x.No}");
        foreach (var x in m.NoteDrafts.Where(x => x.PostedDocNo == docNo))
            yield return (DocFileKinds.Note, x.No, $"{x.Kind.Text()} {x.No}");
        foreach (var x in m.ReturnOrders.Where(x => x.PostedDocs.Contains(docNo)))
            yield return (DocFileKinds.ReturnOrder, x.No, $"退货订单 {x.No}");
        foreach (var x in m.PaymentDocs.Where(x => x.PostedDocNo == docNo))
            yield return (DocFileKinds.BankDoc, x.No, $"{(x.Direction == PaymentDirection.Receipt ? "收款单" : "付款单")} {x.No}");
        foreach (var x in m.TransferDocs.Where(x => x.PostedDocNo == docNo))
            yield return (DocFileKinds.BankTransfer, x.No, $"转账单 {x.No}");
        foreach (var x in m.InvDocs.Where(x => x.PostedDocNo == docNo))
            yield return (DocFileKinds.InvDoc, x.No, $"{x.Kind.KindText()} {x.No}");
        foreach (var x in m.Transfers.Where(x => x.ShipDocNo == docNo || x.ReceiveDocNo == docNo))
            yield return (DocFileKinds.Transfer, x.No, $"调拨单 {x.No}");
        foreach (var x in m.PhysCounts.Where(x => x.PostedDocNo == docNo))
            yield return (DocFileKinds.PhysCount, x.No, $"实物盘点 {x.No}");
        foreach (var x in m.RevalDrafts.Where(x => x.PostedDocNos.Contains(docNo)))
            yield return (DocFileKinds.Revaluation, x.No, $"存货重估 {x.No}");
    }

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

    /// 写归档：先要是在用的用户、能看这本账，再要有任一写权限。给统一入口的是调用方有的第一个写权限。
    string WritePermission(Caller c)
    {
        access.RequireActiveUser(c.UserId);
        access.RequirePermission(c.UserId, c.BookId, Permissions.BooksRead);
        return WritePermissions.FirstOrDefault(p => access.HasPermission(c.UserId, c.BookId, p))
            ?? throw new ForbiddenDomainException("当前角色仅有只读权限，无法写入归档", Permissions.GlPost);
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
