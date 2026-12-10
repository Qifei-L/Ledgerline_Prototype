using Ledgerline.Domain.Files;

namespace Ledgerline.Domain.Abstractions.BookStore;

// Book database: attachments, document history.

/// Metadata repository for book-scoped file attachments.
public interface IFileAttachmentStore
{
    StoredAttachment Add(StoredAttachment attachment);
    StoredAttachment? FindById(int id);
    StoredAttachment? FindByHash(int bookId, string sha256);
    IReadOnlyList<StoredAttachment> ListByBook(int bookId, string? tag = null, string? search = null);
    IReadOnlyList<StoredAttachment> ListByEntity(int bookId, string entityType, int? entityId = null, string? entityCode = null);
    StoredAttachment Update(StoredAttachment attachment);
    bool Delete(int id);
    bool IsStorageKeyReferenced(string storageKey);
}

/// Persistence port for immutable document archive versions.
public interface IDocumentHistoryStore
{
    DocumentArchiveVersion AddArchive(DocumentArchiveVersion archive);
    IReadOnlyList<DocumentArchiveVersion> ListArchives(int bookId, string? docType = null, string? docNo = null);
    DocumentArchiveVersion? FindArchiveById(int id);
}
