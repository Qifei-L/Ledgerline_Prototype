using Ledgerline.Domain.Abstractions.BookStore;
using Ledgerline.Domain.FixedAssets;
using Ledgerline.Domain.Platform;
using Ledgerline.Infrastructure.Postgres;

namespace Ledgerline.Infrastructure.BookStore;

/// The PostgreSQL implementation of fixed assets: the tables are in the book schema (Sql/0001_book.sql), and the behavior corresponds one to one to InMemoryFixedAssetStore
/// (ordering, id assignment, reaction when not found, case of numbers); each method queries the table directly and keeps no working set in memory.
public sealed class PostgresFixedAssetStore : IFixedAssetStore
{
    readonly object _lock = new();
    readonly PgBooks _books;
    readonly PgColl<FixedAsset> _assets;
    readonly PgColl<FaBookDefinition> _bookDefs;
    readonly PgColl<FaAssetBook> _assetBooks;
    readonly PgColl<FaLedgerEntry> _entries;
    readonly PgColl<FaInsurancePolicy> _policies;

    public PostgresFixedAssetStore(PgDatabase db)
    {
        _books = new PgBooks(db);
        _assets = new PgColl<FixedAsset>(db, "fa_asset", a => a.BookId);
        _bookDefs = new PgColl<FaBookDefinition>(db, "fa_book_definition", d => d.BookId);
        _assetBooks = new PgColl<FaAssetBook>(db, "fa_asset_book", _ => 0);
        _entries = new PgColl<FaLedgerEntry>(db, "fa_ledger_entry", e => e.BookId);
        _policies = new PgColl<FaInsurancePolicy>(db, "fa_insurance_policy", p => p.BookId);
    }

    static string Key(string code) => code.Trim().ToUpperInvariant();

    // ---------- Fixed Asset Cards ----------

    public IReadOnlyList<FixedAsset> ListAssets(int bookId)
    {
        lock (_lock)
        {
            return _assets.ForBook(_books, bookId)
                .Where(a => a.BookId == bookId)
                .OrderBy(a => a.Id)
                .ToList();
        }
    }

    public FixedAsset? FindAssetById(int bookId, int assetId)
    {
        lock (_lock)
            return _assets.Get(_books, bookId, assetId);
    }

    public FixedAsset? FindAssetByCode(int bookId, string code)
    {
        var norm = Key(code);
        lock (_lock)
        {
            return _assets.ForBook(_books, bookId).FirstOrDefault(a =>
                a.BookId == bookId && a.Code.Equals(norm, StringComparison.OrdinalIgnoreCase));
        }
    }

    public bool AssetCodeExists(int bookId, string code, int excludeAssetId = 0)
    {
        var norm = Key(code);
        lock (_lock)
        {
            return _assets.ForBook(_books, bookId).Any(a =>
                a.BookId == bookId &&
                a.Id != excludeAssetId &&
                a.Code.Equals(norm, StringComparison.OrdinalIgnoreCase));
        }
    }

    public FixedAsset AddAsset(FixedAsset asset)
    {
        lock (_lock)
        {
            var copy = asset.Clone();
            copy.Code = Key(copy.Code);
            using var s = _books.Write(copy.BookId);
            if (_assets.Select(s, "book_id = $1", copy.BookId).Any(a => a.BookId == copy.BookId && a.Code.Equals(copy.Code, StringComparison.OrdinalIgnoreCase)))
                throw new ConflictDomainException(L.T("Fixed asset no. already exists: {0}", copy.Code));

            copy.Id = _books.AllocateId(s, "fa_asset", copy.Id);
            _assets.Insert(s, copy);
            s.Commit();
            return copy.Clone();
        }
    }

    public FixedAsset UpdateAsset(FixedAsset asset)
    {
        lock (_lock)
        {
            using var s = _books.Write(asset.BookId);
            if (_assets.One(s, asset.Id) is not { } existing || existing.BookId != asset.BookId)
                throw new NotFoundDomainException(L.T("Fixed asset does not exist: #{0}", asset.Id));

            var copy = asset.Clone();
            copy.Code = existing.Code; // Code changes must go through RenameAssetCode
            _assets.Put(s, copy);
            s.Commit();
            return copy.Clone();
        }
    }

    public FixedAsset RenameAssetCode(int bookId, int assetId, string newCode)
    {
        var norm = Key(newCode);
        if (string.IsNullOrWhiteSpace(norm))
            throw new ArgumentException(L.T("The fixed asset no. cannot be empty"));

        lock (_lock)
        {
            using var s = _books.Write(bookId);
            if (_assets.One(s, assetId) is not { } existing || existing.BookId != bookId)
                throw new NotFoundDomainException(L.T("Fixed asset does not exist: #{0}", assetId));

            if (!existing.Code.Equals(norm, StringComparison.OrdinalIgnoreCase) &&
                _assets.Select(s, "book_id = $1", bookId).Any(a => a.BookId == bookId && a.Id != assetId && a.Code.Equals(norm, StringComparison.OrdinalIgnoreCase)))
                throw new ConflictDomainException(L.T("The fixed asset no. is already taken: {0}", norm));

            existing.Code = norm;
            _assets.Put(s, existing);
            s.Commit();
            return existing.Clone();
        }
    }

    // ---------- Depreciation Book Definitions ----------

    public IReadOnlyList<FaBookDefinition> ListBookDefinitions(int bookId)
    {
        lock (_lock)
        {
            return _bookDefs.ForBook(_books, bookId)
                .Where(d => d.BookId == bookId)
                .OrderBy(d => d.Id)
                .ToList();
        }
    }

    public FaBookDefinition? FindBookDefinition(int bookId, string code)
    {
        var norm = Key(code);
        lock (_lock)
        {
            // The in-memory version finds exactly by (book, upper-case number)
            return _bookDefs.ForBook(_books, bookId).FirstOrDefault(d => d.BookId == bookId && d.Code == norm);
        }
    }

    public FaBookDefinition UpsertBookDefinition(FaBookDefinition definition)
    {
        var norm = Key(definition.Code);
        lock (_lock)
        {
            var copy = definition.Clone();
            copy.Code = norm;
            using var s = _books.Write(copy.BookId);
            var existing = _bookDefs.Select(s, "book_id = $1", copy.BookId).FirstOrDefault(d => d.BookId == copy.BookId && d.Code == norm);
            if (existing != null)
            {
                copy.Id = existing.Id;
            }
            else
            {
                if (copy.Id > 0) _books.Reserve(s, "fa_book_definition", copy.Id);
                else copy.Id = _books.NextId(s, "fa_book_definition");
            }
            _bookDefs.Put(s, copy);
            s.Commit();
            return copy.Clone();
        }
    }

    // ---------- Asset Depreciation Books ----------

    public IReadOnlyList<FaAssetBook> ListAssetBooks(int bookId, int? assetId = null, string? bookCode = null)
    {
        var normCode = string.IsNullOrWhiteSpace(bookCode) ? null : Key(bookCode);
        lock (_lock)
        {
            using var s = _books.TryRead(bookId);
            if (s == null) return [];
            var assetIds = _assets.Select(s, "book_id = $1", bookId).Where(a => a.BookId == bookId).Select(a => a.Id).ToHashSet();
            IEnumerable<FaAssetBook> q = _assetBooks.Select(s).Where(ab => assetIds.Contains(ab.AssetId));

            if (assetId is int aid)
                q = q.Where(ab => ab.AssetId == aid);
            if (normCode != null)
                q = q.Where(ab => ab.BookCode.Equals(normCode, StringComparison.OrdinalIgnoreCase));

            return q.OrderBy(ab => ab.AssetId)
                .ThenBy(ab => ab.BookCode, StringComparer.Ordinal)
                .ToList();
        }
    }

    public FaAssetBook? FindAssetBook(int assetId, string bookCode)
    {
        var norm = Key(bookCode);
        lock (_lock)
        {
            using var c = _books.Open();
            var schema = _books.OwnerWhere(c, "fa_asset_book", "asset_id = $1 and book_code = $2", assetId, norm);
            if (schema == null) return null;
            using var s = _books.OpenSchema(schema, write: false);
            return _assetBooks.Select(s, "asset_id = $1 and book_code = $2", assetId, norm).FirstOrDefault();
        }
    }

    public FaAssetBook UpsertAssetBook(FaAssetBook assetBook)
    {
        var norm = Key(assetBook.BookCode);
        lock (_lock)
        {
            var copy = assetBook.Clone();
            copy.BookCode = norm;
            // Depreciation books follow the fixed asset card: whichever book the asset is in, that book's schema is used (the in-memory version does not look up the asset, but here it must, to locate it).
            using var c = _books.Open();
            var schema = _books.OwnerOf(c, "fa_asset", copy.AssetId)
                ?? throw new NotFoundDomainException(L.T("Fixed asset does not exist: #{0}", copy.AssetId));
            using var s = _books.OpenSchema(schema, write: true);
            _assetBooks.Put(s, copy);
            s.Commit();
            return copy.Clone();
        }
    }

    // ---------- FA Ledger Entries ----------

    public IReadOnlyList<FaLedgerEntry> ListLedgerEntries(int bookId, int? assetId = null, string? bookCode = null)
    {
        var normCode = string.IsNullOrWhiteSpace(bookCode) ? null : Key(bookCode);
        lock (_lock)
        {
            IEnumerable<FaLedgerEntry> q = _entries.ForBook(_books, bookId).Where(e => e.BookId == bookId);
            if (assetId is int aid)
                q = q.Where(e => e.AssetId == aid);
            if (normCode != null)
                q = q.Where(e => e.BookCode.Equals(normCode, StringComparison.OrdinalIgnoreCase));

            return q.OrderBy(e => e.PostingDate)
                .ThenBy(e => e.Id)
                .ToList();
        }
    }

    public FaLedgerEntry AddLedgerEntry(FaLedgerEntry entry)
    {
        lock (_lock)
        {
            var copy = entry.Clone();
            copy.BookCode = Key(copy.BookCode);
            using var s = _books.Write(copy.BookId);
            copy.Id = _books.NextId(s, "fa_ledger_entry");
            _entries.Insert(s, copy);
            s.Commit();
            return copy.Clone();
        }
    }

    public FaLedgerEntry UpdateLedgerEntry(FaLedgerEntry entry)
    {
        lock (_lock)
        {
            using var s = _books.Write(entry.BookId);
            if (_entries.One(s, entry.Id) is not { } existing || existing.BookId != entry.BookId)
                throw new NotFoundDomainException(L.T("Fixed asset entry does not exist: #{0}", entry.Id));

            var copy = entry.Clone();
            copy.BookCode = Key(copy.BookCode);
            _entries.Put(s, copy);
            s.Commit();
            return copy.Clone();
        }
    }

    // ---------- Insurance Policies ----------

    public IReadOnlyList<FaInsurancePolicy> ListInsurancePolicies(int bookId)
    {
        lock (_lock)
        {
            return _policies.ForBook(_books, bookId)
                .Where(p => p.BookId == bookId)
                .OrderBy(p => p.Id)
                .ToList();
        }
    }

    public FaInsurancePolicy? FindInsurancePolicy(int bookId, int policyId)
    {
        lock (_lock)
            return _policies.Get(_books, bookId, policyId);
    }

    public bool InsurancePolicyNoExists(int bookId, string policyNo, int excludePolicyId = 0)
    {
        var norm = Key(policyNo);
        lock (_lock)
        {
            return _policies.ForBook(_books, bookId).Any(p =>
                p.BookId == bookId &&
                p.Id != excludePolicyId &&
                p.PolicyNo.Equals(norm, StringComparison.OrdinalIgnoreCase));
        }
    }

    public FaInsurancePolicy AddInsurancePolicy(FaInsurancePolicy policy)
    {
        lock (_lock)
        {
            var copy = policy.Clone();
            copy.PolicyNo = Key(copy.PolicyNo);
            using var s = _books.Write(copy.BookId);
            if (_policies.Select(s, "book_id = $1", copy.BookId).Any(p => p.BookId == copy.BookId && p.PolicyNo.Equals(copy.PolicyNo, StringComparison.OrdinalIgnoreCase)))
                throw new ConflictDomainException(L.T("Insurance policy no. already exists: {0}", copy.PolicyNo));

            copy.Id = _books.AllocateId(s, "fa_insurance_policy", copy.Id);
            _policies.Insert(s, copy);
            s.Commit();
            return copy.Clone();
        }
    }

    public FaInsurancePolicy UpdateInsurancePolicy(FaInsurancePolicy policy)
    {
        lock (_lock)
        {
            using var s = _books.Write(policy.BookId);
            if (_policies.One(s, policy.Id) is not { } existing || existing.BookId != policy.BookId)
                throw new NotFoundDomainException(L.T("Insurance policy does not exist: #{0}", policy.Id));

            var copy = policy.Clone();
            copy.PolicyNo = Key(copy.PolicyNo);
            if (!existing.PolicyNo.Equals(copy.PolicyNo, StringComparison.OrdinalIgnoreCase) &&
                _policies.Select(s, "book_id = $1", copy.BookId).Any(p => p.BookId == copy.BookId && p.Id != copy.Id && p.PolicyNo.Equals(copy.PolicyNo, StringComparison.OrdinalIgnoreCase)))
                throw new ConflictDomainException(L.T("Insurance policy no. already exists: {0}", copy.PolicyNo));

            _policies.Put(s, copy);
            s.Commit();
            return copy.Clone();
        }
    }
}
