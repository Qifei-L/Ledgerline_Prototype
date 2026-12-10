using Ledgerline.Domain.Approval;
using Ledgerline.Domain.Numbering;
using Ledgerline.Domain.Platform;
using Ledgerline.Domain.Abstractions.BookStore;
using Ledgerline.Infrastructure.Governance;

namespace Ledgerline.Infrastructure.BookStore;

/// Thread-safe in-memory implementation of INoSeriesStore returning defensive clones.
public sealed class InMemoryNoSeriesStore : INoSeriesStore
{
    readonly object _lock = new();
    readonly Dictionary<int, NoSeries> _byId = new();
    readonly Dictionary<(int BookId, string SeriesCode), HashSet<string>> _usedNumbers = new();
    int _nextSeriesId = 1;
    int _nextLineId = 1;

    public IReadOnlyList<NoSeries> ListByBook(int bookId)
    {
        lock (_lock)
        {
            return _byId.Values
                .Where(s => s.BookId == bookId)
                .OrderBy(s => s.Code, StringComparer.OrdinalIgnoreCase)
                .Select(s => s.Clone())
                .ToList();
        }
    }

    public NoSeries? FindByCode(int bookId, string code)
    {
        var key = code.Trim();
        lock (_lock)
        {
            var found = FindByCodeUnlocked(bookId, key);
            return found?.Clone();
        }
    }

    public NoSeries? FindById(int id)
    {
        lock (_lock)
        {
            return _byId.TryGetValue(id, out var series) ? series.Clone() : null;
        }
    }

    public NoSeries Add(NoSeries series)
    {
        lock (_lock)
        {
            var copy = series.Clone();
            copy.Id = copy.Id > 0 && !_byId.ContainsKey(copy.Id) ? copy.Id : _nextSeriesId++;
            if (copy.Id >= _nextSeriesId) _nextSeriesId = copy.Id + 1;

            AssignLineIdsUnlocked(copy);
            _byId[copy.Id] = copy;
            return copy.Clone();
        }
    }

    public NoSeries Update(NoSeries series)
    {
        lock (_lock)
        {
            if (!_byId.ContainsKey(series.Id))
                throw new NotFoundDomainException(L.T("Number series does not exist: #{0}", series.Id));

            var copy = series.Clone();
            AssignLineIdsUnlocked(copy);
            _byId[copy.Id] = copy;
            return copy.Clone();
        }
    }

    public bool Delete(int bookId, string code)
    {
        var key = code.Trim();
        lock (_lock)
        {
            var found = FindByCodeUnlocked(bookId, key);
            if (found == null)
                return false;

            _byId.Remove(found.Id);
            _usedNumbers.Remove((bookId, found.Code.ToUpperInvariant()));
            return true;
        }
    }

    public bool IsNumberUsed(int bookId, string seriesCode, string number)
    {
        lock (_lock)
        {
            return IsNumberUsedUnlocked(bookId, seriesCode, number);
        }
    }

    public void RecordUsedNumber(int bookId, string seriesCode, string number)
    {
        var trimmed = number.Trim();
        if (trimmed.Length == 0)
            return;

        lock (_lock)
        {
            RecordUsedNumberUnlocked(bookId, seriesCode, trimmed);
        }
    }

    public IReadOnlyList<string> ListUsedNumbers(int bookId, string seriesCode)
    {
        var key = (bookId, seriesCode.Trim().ToUpperInvariant());
        lock (_lock)
        {
            return _usedNumbers.TryGetValue(key, out var set)
                ? set.OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList()
                : [];
        }
    }

    public NoSeriesAllocationResult AllocateAtomic(int bookId, string seriesCode, DateTime date)
    {
        lock (_lock)
        {
            var series = FindByCodeUnlocked(bookId, seriesCode)
                ?? throw new NotFoundDomainException(L.T("Number series does not exist: {0}", seriesCode));

            var result = NoSeriesEngine.Allocate(
                series,
                date,
                num => IsNumberUsedUnlocked(bookId, series.Code, num));

            RecordUsedNumberUnlocked(bookId, series.Code, result.Number);
            return result;
        }
    }

    NoSeries? FindByCodeUnlocked(int bookId, string code) =>
        _byId.Values.FirstOrDefault(s => s.BookId == bookId && s.Code.Equals(code, StringComparison.OrdinalIgnoreCase));

    bool IsNumberUsedUnlocked(int bookId, string seriesCode, string number)
    {
        var key = (bookId, seriesCode.Trim().ToUpperInvariant());
        return _usedNumbers.TryGetValue(key, out var set) && set.Contains(number.Trim());
    }

    void RecordUsedNumberUnlocked(int bookId, string seriesCode, string number)
    {
        var key = (bookId, seriesCode.Trim().ToUpperInvariant());
        if (!_usedNumbers.TryGetValue(key, out var set))
        {
            set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            _usedNumbers[key] = set;
        }
        set.Add(number);
    }

    void AssignLineIdsUnlocked(NoSeries series)
    {
        foreach (var line in series.Lines)
        {
            if (line.Id <= 0)
                line.Id = _nextLineId++;
            else if (line.Id >= _nextLineId)
                _nextLineId = line.Id + 1;
        }
    }
}

/// Thread-safe in-memory implementation of IApprovalStore returning defensive clones.
public sealed class InMemoryApprovalStore : IApprovalStore
{
    readonly object _lock = new();
    readonly Dictionary<int, ApprovalRule> _rules = new();
    readonly Dictionary<int, ApprovalDelegate> _delegates = new();
    readonly Dictionary<int, ApprovalRequest> _requests = new();
    int _nextRuleId = 1;
    int _nextDelegateId = 1;
    int _nextRequestId = 1;

    // ---------- Rules ----------

    public IReadOnlyList<ApprovalRule> ListRules(int bookId)
    {
        lock (_lock)
        {
            return _rules.Values
                .Where(r => r.BookId == bookId)
                .OrderBy(r => r.Sequence)
                .ThenBy(r => r.Id)
                .Select(r => r.Clone())
                .ToList();
        }
    }

    public ApprovalRule? FindRuleById(int id)
    {
        lock (_lock) return _rules.TryGetValue(id, out var rule) ? rule.Clone() : null;
    }

    public ApprovalRule AddRule(ApprovalRule rule)
    {
        lock (_lock)
        {
            var copy = rule.Clone();
            copy.Id = copy.Id > 0 && !_rules.ContainsKey(copy.Id) ? copy.Id : _nextRuleId++;
            if (copy.Id >= _nextRuleId) _nextRuleId = copy.Id + 1;
            _rules[copy.Id] = copy;
            return copy.Clone();
        }
    }

    public ApprovalRule UpdateRule(ApprovalRule rule)
    {
        lock (_lock)
        {
            if (!_rules.ContainsKey(rule.Id))
                throw new NotFoundDomainException(L.T("Approval rule does not exist: #{0}", rule.Id));
            var copy = rule.Clone();
            _rules[copy.Id] = copy;
            return copy.Clone();
        }
    }

    public bool DeleteRule(int bookId, int id)
    {
        lock (_lock)
        {
            if (!_rules.TryGetValue(id, out var existing) || existing.BookId != bookId)
                return false;
            return _rules.Remove(id);
        }
    }

    // ---------- Delegates ----------

    public IReadOnlyList<ApprovalDelegate> ListDelegates(int bookId)
    {
        lock (_lock)
        {
            return _delegates.Values
                .Where(d => d.BookId == bookId)
                .OrderBy(d => d.Id)
                .Select(d => d.Clone())
                .ToList();
        }
    }

    public ApprovalDelegate? FindDelegateById(int id)
    {
        lock (_lock) return _delegates.TryGetValue(id, out var del) ? del.Clone() : null;
    }

    public ApprovalDelegate AddDelegate(ApprovalDelegate approvalDelegate)
    {
        lock (_lock)
        {
            var copy = approvalDelegate.Clone();
            copy.Id = copy.Id > 0 && !_delegates.ContainsKey(copy.Id) ? copy.Id : _nextDelegateId++;
            if (copy.Id >= _nextDelegateId) _nextDelegateId = copy.Id + 1;
            _delegates[copy.Id] = copy;
            return copy.Clone();
        }
    }

    public bool DeleteDelegate(int bookId, int id)
    {
        lock (_lock)
        {
            if (!_delegates.TryGetValue(id, out var existing) || existing.BookId != bookId)
                return false;
            return _delegates.Remove(id);
        }
    }

    // ---------- Requests ----------

    public IReadOnlyList<ApprovalRequest> ListRequests(int bookId, ApprovalStatus? status = null)
    {
        lock (_lock)
        {
            IEnumerable<ApprovalRequest> q = _requests.Values.Where(r => r.BookId == bookId);
            if (status.HasValue)
                q = q.Where(r => r.Status == status.Value);

            return q.OrderByDescending(r => r.Id)
                .Select(r => r.Clone())
                .ToList();
        }
    }

    public ApprovalRequest? FindRequestById(int id)
    {
        lock (_lock) return _requests.TryGetValue(id, out var req) ? req.Clone() : null;
    }

    public ApprovalRequest? FindActiveRequest(int bookId, ApprovalDocType docType, string docNo)
    {
        var key = docNo.Trim();
        lock (_lock)
        {
            var found = _requests.Values.FirstOrDefault(r =>
                r.BookId == bookId
                && r.DocType == docType
                && r.DocNo.Equals(key, StringComparison.OrdinalIgnoreCase)
                && r.Status == ApprovalStatus.Pending);
            return found?.Clone();
        }
    }

    public ApprovalRequest AddRequest(ApprovalRequest request)
    {
        lock (_lock)
        {
            var copy = request.Clone();
            copy.Id = copy.Id > 0 && !_requests.ContainsKey(copy.Id) ? copy.Id : _nextRequestId++;
            if (copy.Id >= _nextRequestId) _nextRequestId = copy.Id + 1;
            _requests[copy.Id] = copy;
            return copy.Clone();
        }
    }

    public ApprovalRequest UpdateRequest(ApprovalRequest request)
    {
        lock (_lock)
        {
            if (!_requests.ContainsKey(request.Id))
                throw new NotFoundDomainException(L.T("Approval request does not exist: #{0}", request.Id));
            var copy = request.Clone();
            _requests[copy.Id] = copy;
            return copy.Clone();
        }
    }
}
