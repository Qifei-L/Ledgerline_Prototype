using System.Text.RegularExpressions;
using Ledgerline.Domain.Abstractions.BookStore;
using Ledgerline.Domain.Files;
using Ledgerline.Domain.Platform;
using Ledgerline.Infrastructure.Postgres;
using NpgsqlTypes;

namespace Ledgerline.Infrastructure.BookStore;

// The PostgreSQL implementation of the file center and document history: the tables are in the book schema (Sql/0001_book.sql), and the behavior corresponds one to one to InMemoryBlobStorage /
// InMemoryFileAttachmentStore / InMemoryDocumentHistoryStore; each method queries the table directly.

/// File contents are stored in the file_blob table (bytea) of the book schema. The key must be book-<book id>/... (this is how the file center generates it), and the book id decides which schema it goes in.
public sealed partial class PostgresBlobStorage(PgDatabase db) : IBlobStorage
{
    readonly PgBooks _books = new(db);

    [GeneratedRegex(@"^book-(\d+)/")]
    private static partial Regex BookKey();

    static bool TryBook(string key, out int bookId)
    {
        var m = BookKey().Match(key);
        bookId = 0;
        return m.Success && int.TryParse(m.Groups[1].Value, out bookId);
    }

    public void Put(string key, byte[] content)
    {
        if (!TryBook(key, out var bookId))
            throw new ArgumentException(L.T("The storage key must start with book-<book id>/: {0}", key));
        using var s = _books.Write(bookId);
        using var cmd = s.Cmd(
            $"insert into {PgRows.Q(s.Schema, "file_blob")} (storage_key, content) values ($1, $2) " +
            "on conflict (storage_key) do update set content = excluded.content", key);
        cmd.Parameters.Add(new Npgsql.NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bytea, Value = content.ToArray() });
        cmd.ExecuteNonQuery();
        s.Commit();
    }

    public byte[]? Get(string key)
    {
        if (!TryBook(key, out var bookId)) return null;
        using var s = _books.TryRead(bookId);
        if (s == null) return null;
        using var cmd = s.Cmd($"select content from {PgRows.Q(s.Schema, "file_blob")} where storage_key = $1", key);
        return cmd.ExecuteScalar() as byte[];
    }

    public bool Delete(string key)
    {
        if (!TryBook(key, out var bookId)) return false;
        using var s = _books.TryWrite(bookId);
        if (s == null) return false;
        using var cmd = s.Cmd($"delete from {PgRows.Q(s.Schema, "file_blob")} where storage_key = $1", key);
        var removed = cmd.ExecuteNonQuery() > 0;
        s.Commit();
        return removed;
    }

    public bool Exists(string key)
    {
        if (!TryBook(key, out var bookId)) return false;
        using var s = _books.TryRead(bookId);
        if (s == null) return false;
        using var cmd = s.Cmd($"select exists (select 1 from {PgRows.Q(s.Schema, "file_blob")} where storage_key = $1)", key);
        return (bool)cmd.ExecuteScalar()!;
    }
}

public sealed class PostgresFileAttachmentStore : IFileAttachmentStore
{
    readonly object _lock = new();
    readonly PgBooks _books;
    readonly PgColl<StoredAttachment> _t;

    public PostgresFileAttachmentStore(PgDatabase db)
    {
        _books = new PgBooks(db);
        _t = new PgColl<StoredAttachment>(db, "file_attachment", a => a.BookId);
    }

    public StoredAttachment Add(StoredAttachment attachment)
    {
        lock (_lock)
        {
            var copy = attachment.Clone();
            using var s = _books.Write(copy.BookId);
            copy.Id = _books.AllocateId(s, "file_attachment", copy.Id);
            _t.Insert(s, copy);
            s.Commit();
            return copy.Clone();
        }
    }

    public StoredAttachment? FindById(int id)
    {
        lock (_lock)
            return _t.FindAnywhere(_books, id);
    }

    public StoredAttachment? FindByHash(int bookId, string sha256)
    {
        lock (_lock)
        {
            var found = _t.ForBook(_books, bookId).FirstOrDefault(a =>
                a.BookId == bookId && a.Sha256.Equals(sha256, StringComparison.OrdinalIgnoreCase));
            return found;
        }
    }

    public IReadOnlyList<StoredAttachment> ListByBook(int bookId, string? tag = null, string? search = null)
    {
        lock (_lock)
        {
            IEnumerable<StoredAttachment> q = _t.ForBook(_books, bookId).Where(a => a.BookId == bookId);

            if (!string.IsNullOrWhiteSpace(tag))
                q = q.Where(a => a.Tags.Any(t => t.Equals(tag, StringComparison.OrdinalIgnoreCase)));

            if (!string.IsNullOrWhiteSpace(search))
            {
                q = q.Where(a =>
                    a.FileName.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                    a.EntityCode.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                    a.EntityType.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                    a.Tags.Any(t => t.Contains(search, StringComparison.OrdinalIgnoreCase)));
            }

            return q.OrderByDescending(a => a.UploadedAtUtc)
                .ThenByDescending(a => a.Id)
                .ToList();
        }
    }

    public IReadOnlyList<StoredAttachment> ListByEntity(
        int bookId,
        string entityType,
        int? entityId = null,
        string? entityCode = null)
    {
        lock (_lock)
        {
            IEnumerable<StoredAttachment> q = _t.ForBook(_books, bookId).Where(a =>
                a.BookId == bookId &&
                a.EntityType.Equals(entityType, StringComparison.OrdinalIgnoreCase));

            if (entityId is int eid)
                q = q.Where(a => a.EntityId == eid);

            if (!string.IsNullOrWhiteSpace(entityCode))
                q = q.Where(a => a.EntityCode.Equals(entityCode, StringComparison.OrdinalIgnoreCase));

            return q.OrderByDescending(a => a.UploadedAtUtc)
                .ThenByDescending(a => a.Id)
                .ToList();
        }
    }

    public StoredAttachment Update(StoredAttachment attachment)
    {
        lock (_lock)
        {
            using var c = _books.Open();
            var schema = _books.OwnerOf(c, "file_attachment", attachment.Id)
                ?? throw new NotFoundDomainException(L.T("Attachment does not exist: #{0}", attachment.Id));
            var copy = attachment.Clone();
            using var s = _books.OpenSchema(schema, write: true);
            _t.Put(s, copy);
            s.Commit();
            return copy.Clone();
        }
    }

    public bool Delete(int id)
    {
        lock (_lock)
        {
            using var c = _books.Open();
            var schema = _books.OwnerOf(c, "file_attachment", id);
            if (schema == null) return false;
            using var s = _books.OpenSchema(schema, write: true);
            var removed = _t.DeleteWhere(s, "id = $1", id) > 0;
            s.Commit();
            return removed;
        }
    }

    public bool IsStorageKeyReferenced(string storageKey)
    {
        lock (_lock)
        {
            using var c = _books.Open();
            return _books.OwnerWhere(c, "file_attachment", "storage_key = $1", storageKey) != null;
        }
    }
}

public sealed class PostgresDocumentHistoryStore : IDocumentHistoryStore
{
    readonly object _lock = new();
    readonly PgBooks _books;
    readonly PgColl<DocumentArchiveVersion> _t;

    public PostgresDocumentHistoryStore(PgDatabase db)
    {
        _books = new PgBooks(db);
        _t = new PgColl<DocumentArchiveVersion>(db, "document_archive", a => a.BookId);
    }

    public DocumentArchiveVersion AddArchive(DocumentArchiveVersion archive)
    {
        lock (_lock)
        {
            var copy = archive.Clone();
            using var s = _books.Write(copy.BookId);
            copy.Id = _books.NextId(s, "document_archive");

            if (copy.Version <= 0)
            {
                var maxVersion = _t.Select(s, "book_id = $1", copy.BookId)
                    .Where(a =>
                        a.BookId == copy.BookId &&
                        a.DocType.Equals(copy.DocType, StringComparison.OrdinalIgnoreCase) &&
                        a.DocNo.Equals(copy.DocNo, StringComparison.OrdinalIgnoreCase))
                    .Select(a => a.Version)
                    .DefaultIfEmpty(0)
                    .Max();
                copy.Version = maxVersion + 1;
            }

            _t.Insert(s, copy);
            s.Commit();
            return copy.Clone();
        }
    }

    public IReadOnlyList<DocumentArchiveVersion> ListArchives(int bookId, string? docType = null, string? docNo = null)
    {
        lock (_lock)
        {
            IEnumerable<DocumentArchiveVersion> q = _t.ForBook(_books, bookId).Where(a => a.BookId == bookId);

            if (!string.IsNullOrWhiteSpace(docType))
                q = q.Where(a => a.DocType.Equals(docType, StringComparison.OrdinalIgnoreCase));

            if (!string.IsNullOrWhiteSpace(docNo))
                q = q.Where(a => a.DocNo.Equals(docNo, StringComparison.OrdinalIgnoreCase));

            return q.OrderByDescending(a => a.ArchivedAtUtc)
                .ThenByDescending(a => a.Version)
                .ThenByDescending(a => a.Id)
                .ToList();
        }
    }

    public DocumentArchiveVersion? FindArchiveById(int id)
    {
        lock (_lock)
            return _t.FindAnywhere(_books, id);
    }
}
