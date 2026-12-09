using Ledgerline.Domain.Files;
using Ledgerline.Domain.Platform;

namespace Ledgerline.Infrastructure.Files;

/// Thread-safe in-memory blob storage (swappable to local disk or S3 without touching Application/Domain).
public sealed class InMemoryBlobStorage : IBlobStorage
{
    readonly object _lock = new();
    readonly Dictionary<string, byte[]> _blobs = new(StringComparer.Ordinal);

    public void Put(string key, byte[] content)
    {
        lock (_lock)
            _blobs[key] = content.ToArray();
    }

    public byte[]? Get(string key)
    {
        lock (_lock)
            return _blobs.TryGetValue(key, out var data) ? data.ToArray() : null;
    }

    public bool Delete(string key)
    {
        lock (_lock)
            return _blobs.Remove(key);
    }

    public bool Exists(string key)
    {
        lock (_lock)
            return _blobs.ContainsKey(key);
    }
}

/// Thread-safe in-memory metadata repository for File Center attachments.
public sealed class InMemoryFileAttachmentStore : IFileAttachmentStore
{
    readonly object _lock = new();
    readonly Dictionary<int, StoredAttachment> _byId = new();
    int _nextId = 1;

    public StoredAttachment Add(StoredAttachment attachment)
    {
        lock (_lock)
        {
            var copy = attachment.Clone();
            copy.Id = copy.Id > 0 && !_byId.ContainsKey(copy.Id) ? copy.Id : _nextId++;
            if (copy.Id >= _nextId) _nextId = copy.Id + 1;
            _byId[copy.Id] = copy;
            return copy.Clone();
        }
    }

    public StoredAttachment? FindById(int id)
    {
        lock (_lock)
            return _byId.TryGetValue(id, out var a) ? a.Clone() : null;
    }

    public StoredAttachment? FindByHash(int bookId, string sha256)
    {
        lock (_lock)
        {
            var found = _byId.Values.FirstOrDefault(a =>
                a.BookId == bookId && a.Sha256.Equals(sha256, StringComparison.OrdinalIgnoreCase));
            return found?.Clone();
        }
    }

    public IReadOnlyList<StoredAttachment> ListByBook(int bookId, string? tag = null, string? search = null)
    {
        lock (_lock)
        {
            IEnumerable<StoredAttachment> q = _byId.Values.Where(a => a.BookId == bookId);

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
                .Select(a => a.Clone())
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
            IEnumerable<StoredAttachment> q = _byId.Values.Where(a =>
                a.BookId == bookId &&
                a.EntityType.Equals(entityType, StringComparison.OrdinalIgnoreCase));

            if (entityId is int eid)
                q = q.Where(a => a.EntityId == eid);

            if (!string.IsNullOrWhiteSpace(entityCode))
                q = q.Where(a => a.EntityCode.Equals(entityCode, StringComparison.OrdinalIgnoreCase));

            return q.OrderByDescending(a => a.UploadedAtUtc)
                .ThenByDescending(a => a.Id)
                .Select(a => a.Clone())
                .ToList();
        }
    }

    public StoredAttachment Update(StoredAttachment attachment)
    {
        lock (_lock)
        {
            if (!_byId.ContainsKey(attachment.Id))
                throw new NotFoundDomainException($"附件不存在：#{attachment.Id}");
            var copy = attachment.Clone();
            _byId[copy.Id] = copy;
            return copy.Clone();
        }
    }

    public bool Delete(int id)
    {
        lock (_lock)
            return _byId.Remove(id);
    }

    public bool IsStorageKeyReferenced(string storageKey)
    {
        lock (_lock)
            return _byId.Values.Any(a => a.StorageKey.Equals(storageKey, StringComparison.Ordinal));
    }
}

/// Thread-safe in-memory repository for immutable document archive versions and field-level change logs.
public sealed class InMemoryDocumentHistoryStore : IDocumentHistoryStore
{
    readonly object _lock = new();
    readonly List<DocumentArchiveVersion> _archives = [];
    readonly List<FieldChangeEntry> _changes = [];
    int _nextArchiveId = 1;
    long _nextChangeId = 1;

    public DocumentArchiveVersion AddArchive(DocumentArchiveVersion archive)
    {
        lock (_lock)
        {
            var copy = archive.Clone();
            copy.Id = _nextArchiveId++;

            if (copy.Version <= 0)
            {
                var maxVersion = _archives
                    .Where(a =>
                        a.BookId == copy.BookId &&
                        a.DocType.Equals(copy.DocType, StringComparison.OrdinalIgnoreCase) &&
                        a.DocNo.Equals(copy.DocNo, StringComparison.OrdinalIgnoreCase))
                    .Select(a => a.Version)
                    .DefaultIfEmpty(0)
                    .Max();
                copy.Version = maxVersion + 1;
            }

            _archives.Add(copy);
            return copy.Clone();
        }
    }

    public IReadOnlyList<DocumentArchiveVersion> ListArchives(int bookId, string? docType = null, string? docNo = null)
    {
        lock (_lock)
        {
            IEnumerable<DocumentArchiveVersion> q = _archives.Where(a => a.BookId == bookId);

            if (!string.IsNullOrWhiteSpace(docType))
                q = q.Where(a => a.DocType.Equals(docType, StringComparison.OrdinalIgnoreCase));

            if (!string.IsNullOrWhiteSpace(docNo))
                q = q.Where(a => a.DocNo.Equals(docNo, StringComparison.OrdinalIgnoreCase));

            return q.OrderByDescending(a => a.ArchivedAtUtc)
                .ThenByDescending(a => a.Version)
                .ThenByDescending(a => a.Id)
                .Select(a => a.Clone())
                .ToList();
        }
    }

    public DocumentArchiveVersion? FindArchiveById(int id)
    {
        lock (_lock)
            return _archives.FirstOrDefault(a => a.Id == id)?.Clone();
    }

    public IReadOnlyList<FieldChangeEntry> AddChanges(IEnumerable<FieldChangeEntry> entries)
    {
        lock (_lock)
        {
            var saved = new List<FieldChangeEntry>();
            foreach (var entry in entries)
            {
                var copy = entry.Clone();
                copy.Id = _nextChangeId++;
                _changes.Add(copy);
                saved.Add(copy.Clone());
            }

            // Keep memory bounded cleanly for long-running sessions
            if (_changes.Count > 50_000)
                _changes.RemoveRange(0, _changes.Count - 50_000);

            return saved;
        }
    }

    public IReadOnlyList<FieldChangeEntry> QueryChanges(
        int bookId,
        string? entityType = null,
        int? entityId = null,
        string? entityCode = null,
        string? fieldName = null,
        DateTime? fromUtc = null,
        DateTime? toUtc = null,
        int limit = 200)
    {
        lock (_lock)
        {
            IEnumerable<FieldChangeEntry> q = _changes.Where(c => c.BookId == bookId);

            if (!string.IsNullOrWhiteSpace(entityType))
                q = q.Where(c => c.EntityType.Equals(entityType, StringComparison.OrdinalIgnoreCase));

            if (entityId is int eid)
                q = q.Where(c => c.EntityId == eid);

            if (!string.IsNullOrWhiteSpace(entityCode))
                q = q.Where(c => c.EntityCode.Equals(entityCode, StringComparison.OrdinalIgnoreCase));

            if (!string.IsNullOrWhiteSpace(fieldName))
                q = q.Where(c => c.FieldName.Equals(fieldName, StringComparison.OrdinalIgnoreCase));

            if (fromUtc is DateTime f)
                q = q.Where(c => c.TimestampUtc >= f);

            if (toUtc is DateTime t)
                q = q.Where(c => c.TimestampUtc <= t);

            return q.OrderByDescending(c => c.Id)
                .Take(Math.Clamp(limit, 1, 1000))
                .Select(c => c.Clone())
                .ToList();
        }
    }
}
