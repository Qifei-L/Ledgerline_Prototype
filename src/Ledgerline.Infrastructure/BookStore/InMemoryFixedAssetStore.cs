using Ledgerline.Domain.FixedAssets;
using Ledgerline.Domain.Platform;
using Ledgerline.Domain.Abstractions.BookStore;

namespace Ledgerline.Infrastructure.BookStore;

/// Thread-safe in-memory implementation of <see cref="IFixedAssetStore"/> returning defensive clones.
public sealed class InMemoryFixedAssetStore : IFixedAssetStore
{
    readonly object _lock = new();
    readonly Dictionary<int, FixedAsset> _assets = new();
    readonly Dictionary<(int BookId, string Code), FaBookDefinition> _bookDefs = new();
    readonly Dictionary<(int AssetId, string BookCode), FaAssetBook> _assetBooks = new();
    readonly List<FaLedgerEntry> _entries = [];
    readonly Dictionary<int, FaInsurancePolicy> _policies = new();

    int _nextAssetId = 1;
    int _nextBookDefId = 1;
    int _nextEntryId = 1;
    int _nextPolicyId = 1;

    static string Key(string code) => code.Trim().ToUpperInvariant();

    // ---------- Fixed Asset Cards ----------

    public IReadOnlyList<FixedAsset> ListAssets(int bookId)
    {
        lock (_lock)
        {
            return _assets.Values
                .Where(a => a.BookId == bookId)
                .OrderBy(a => a.Id)
                .Select(a => a.Clone())
                .ToList();
        }
    }

    public FixedAsset? FindAssetById(int bookId, int assetId)
    {
        lock (_lock)
        {
            return _assets.TryGetValue(assetId, out var asset) && asset.BookId == bookId
                ? asset.Clone()
                : null;
        }
    }

    public FixedAsset? FindAssetByCode(int bookId, string code)
    {
        var norm = Key(code);
        lock (_lock)
        {
            var found = _assets.Values.FirstOrDefault(a =>
                a.BookId == bookId && a.Code.Equals(norm, StringComparison.OrdinalIgnoreCase));
            return found?.Clone();
        }
    }

    public bool AssetCodeExists(int bookId, string code, int excludeAssetId = 0)
    {
        var norm = Key(code);
        lock (_lock)
        {
            return _assets.Values.Any(a =>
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
            if (_assets.Values.Any(a => a.BookId == copy.BookId && a.Code.Equals(copy.Code, StringComparison.OrdinalIgnoreCase)))
                throw new ConflictDomainException(L.T("Fixed asset no. already exists: {0}", copy.Code));

            copy.Id = copy.Id > 0 && !_assets.ContainsKey(copy.Id) ? copy.Id : _nextAssetId++;
            if (copy.Id >= _nextAssetId) _nextAssetId = copy.Id + 1;
            _assets[copy.Id] = copy;
            return copy.Clone();
        }
    }

    public FixedAsset UpdateAsset(FixedAsset asset)
    {
        lock (_lock)
        {
            if (!_assets.TryGetValue(asset.Id, out var existing) || existing.BookId != asset.BookId)
                throw new NotFoundDomainException(L.T("Fixed asset does not exist: #{0}", asset.Id));

            var copy = asset.Clone();
            copy.Code = existing.Code; // Code changes must go through RenameAssetCode
            _assets[copy.Id] = copy;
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
            if (!_assets.TryGetValue(assetId, out var existing) || existing.BookId != bookId)
                throw new NotFoundDomainException(L.T("Fixed asset does not exist: #{0}", assetId));

            if (!existing.Code.Equals(norm, StringComparison.OrdinalIgnoreCase) &&
                _assets.Values.Any(a => a.BookId == bookId && a.Id != assetId && a.Code.Equals(norm, StringComparison.OrdinalIgnoreCase)))
                throw new ConflictDomainException(L.T("The fixed asset no. is already taken: {0}", norm));

            existing.Code = norm;
            return existing.Clone();
        }
    }

    // ---------- Depreciation Book Definitions ----------

    public IReadOnlyList<FaBookDefinition> ListBookDefinitions(int bookId)
    {
        lock (_lock)
        {
            return _bookDefs.Values
                .Where(d => d.BookId == bookId)
                .OrderBy(d => d.Id)
                .Select(d => d.Clone())
                .ToList();
        }
    }

    public FaBookDefinition? FindBookDefinition(int bookId, string code)
    {
        var norm = Key(code);
        lock (_lock)
        {
            return _bookDefs.TryGetValue((bookId, norm), out var def) ? def.Clone() : null;
        }
    }

    public FaBookDefinition UpsertBookDefinition(FaBookDefinition definition)
    {
        var norm = Key(definition.Code);
        lock (_lock)
        {
            var copy = definition.Clone();
            copy.Code = norm;
            if (_bookDefs.TryGetValue((copy.BookId, norm), out var existing))
            {
                copy.Id = existing.Id;
            }
            else
            {
                copy.Id = copy.Id > 0 ? copy.Id : _nextBookDefId++;
                if (copy.Id >= _nextBookDefId) _nextBookDefId = copy.Id + 1;
            }
            _bookDefs[(copy.BookId, norm)] = copy;
            return copy.Clone();
        }
    }

    // ---------- Asset Depreciation Books ----------

    public IReadOnlyList<FaAssetBook> ListAssetBooks(int bookId, int? assetId = null, string? bookCode = null)
    {
        var normCode = string.IsNullOrWhiteSpace(bookCode) ? null : Key(bookCode);
        lock (_lock)
        {
            IEnumerable<FaAssetBook> q = _assetBooks.Values.Where(ab =>
                _assets.TryGetValue(ab.AssetId, out var a) && a.BookId == bookId);

            if (assetId is int aid)
                q = q.Where(ab => ab.AssetId == aid);
            if (normCode != null)
                q = q.Where(ab => ab.BookCode.Equals(normCode, StringComparison.OrdinalIgnoreCase));

            return q.OrderBy(ab => ab.AssetId)
                .ThenBy(ab => ab.BookCode, StringComparer.Ordinal)
                .Select(ab => ab.Clone())
                .ToList();
        }
    }

    public FaAssetBook? FindAssetBook(int assetId, string bookCode)
    {
        var norm = Key(bookCode);
        lock (_lock)
        {
            return _assetBooks.TryGetValue((assetId, norm), out var ab) ? ab.Clone() : null;
        }
    }

    public FaAssetBook UpsertAssetBook(FaAssetBook assetBook)
    {
        var norm = Key(assetBook.BookCode);
        lock (_lock)
        {
            var copy = assetBook.Clone();
            copy.BookCode = norm;
            _assetBooks[(copy.AssetId, norm)] = copy;
            return copy.Clone();
        }
    }

    // ---------- FA Ledger Entries ----------

    public IReadOnlyList<FaLedgerEntry> ListLedgerEntries(int bookId, int? assetId = null, string? bookCode = null)
    {
        var normCode = string.IsNullOrWhiteSpace(bookCode) ? null : Key(bookCode);
        lock (_lock)
        {
            IEnumerable<FaLedgerEntry> q = _entries.Where(e => e.BookId == bookId);
            if (assetId is int aid)
                q = q.Where(e => e.AssetId == aid);
            if (normCode != null)
                q = q.Where(e => e.BookCode.Equals(normCode, StringComparison.OrdinalIgnoreCase));

            return q.OrderBy(e => e.PostingDate)
                .ThenBy(e => e.Id)
                .Select(e => e.Clone())
                .ToList();
        }
    }

    public FaLedgerEntry AddLedgerEntry(FaLedgerEntry entry)
    {
        lock (_lock)
        {
            var copy = entry.Clone();
            copy.BookCode = Key(copy.BookCode);
            copy.Id = _nextEntryId++;
            _entries.Add(copy);
            return copy.Clone();
        }
    }

    public FaLedgerEntry UpdateLedgerEntry(FaLedgerEntry entry)
    {
        lock (_lock)
        {
            var idx = _entries.FindIndex(e => e.Id == entry.Id && e.BookId == entry.BookId);
            if (idx < 0)
                throw new NotFoundDomainException(L.T("Fixed asset entry does not exist: #{0}", entry.Id));

            var copy = entry.Clone();
            copy.BookCode = Key(copy.BookCode);
            _entries[idx] = copy;
            return copy.Clone();
        }
    }

    // ---------- Insurance Policies ----------

    public IReadOnlyList<FaInsurancePolicy> ListInsurancePolicies(int bookId)
    {
        lock (_lock)
        {
            return _policies.Values
                .Where(p => p.BookId == bookId)
                .OrderBy(p => p.Id)
                .Select(p => p.Clone())
                .ToList();
        }
    }

    public FaInsurancePolicy? FindInsurancePolicy(int bookId, int policyId)
    {
        lock (_lock)
        {
            return _policies.TryGetValue(policyId, out var policy) && policy.BookId == bookId
                ? policy.Clone()
                : null;
        }
    }

    public bool InsurancePolicyNoExists(int bookId, string policyNo, int excludePolicyId = 0)
    {
        var norm = Key(policyNo);
        lock (_lock)
        {
            return _policies.Values.Any(p =>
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
            if (_policies.Values.Any(p => p.BookId == copy.BookId && p.PolicyNo.Equals(copy.PolicyNo, StringComparison.OrdinalIgnoreCase)))
                throw new ConflictDomainException(L.T("Insurance policy no. already exists: {0}", copy.PolicyNo));

            copy.Id = copy.Id > 0 && !_policies.ContainsKey(copy.Id) ? copy.Id : _nextPolicyId++;
            if (copy.Id >= _nextPolicyId) _nextPolicyId = copy.Id + 1;
            _policies[copy.Id] = copy;
            return copy.Clone();
        }
    }

    public FaInsurancePolicy UpdateInsurancePolicy(FaInsurancePolicy policy)
    {
        lock (_lock)
        {
            if (!_policies.TryGetValue(policy.Id, out var existing) || existing.BookId != policy.BookId)
                throw new NotFoundDomainException(L.T("Insurance policy does not exist: #{0}", policy.Id));

            var copy = policy.Clone();
            copy.PolicyNo = Key(copy.PolicyNo);
            if (!existing.PolicyNo.Equals(copy.PolicyNo, StringComparison.OrdinalIgnoreCase) &&
                _policies.Values.Any(p => p.BookId == copy.BookId && p.Id != copy.Id && p.PolicyNo.Equals(copy.PolicyNo, StringComparison.OrdinalIgnoreCase)))
                throw new ConflictDomainException(L.T("Insurance policy no. already exists: {0}", copy.PolicyNo));

            _policies[copy.Id] = copy;
            return copy.Clone();
        }
    }
}
