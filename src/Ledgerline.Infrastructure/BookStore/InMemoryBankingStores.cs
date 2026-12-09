using Ledgerline.Domain.Banking;
using Ledgerline.Domain.Abstractions.BookStore;

namespace Ledgerline.Infrastructure.BookStore;

/// Thread-safe in-memory store for imported bank statement batches and statement lines.
/// Returns defensive clones so behavior matches future PostgreSQL repositories.
public sealed class InMemoryBankImportStore : IBankImportStore
{
    readonly object _lock = new();
    readonly Dictionary<int, StatementImportBatch> _batches = new();
    readonly Dictionary<int, ImportedStatementLine> _lines = new();
    int _nextBatchId = 1;
    int _nextLineId = 1;

    public StatementImportBatch SaveBatch(StatementImportBatch batch)
    {
        lock (_lock)
        {
            var copy = batch.Clone();
            copy.Id = _nextBatchId++;

            foreach (var line in copy.Lines)
            {
                line.Id = _nextLineId++;
                line.BatchId = copy.Id;
                line.BookId = copy.BookId;
                line.BankAccountCode = copy.BankAccountCode;
                _lines[line.Id] = line;
            }

            _batches[copy.Id] = copy;
            return copy.Clone();
        }
    }

    public IReadOnlyList<StatementImportBatch> ListBatches(int bookId, string? bankAccountCode = null)
    {
        lock (_lock)
        {
            IEnumerable<StatementImportBatch> q = _batches.Values.Where(b => b.BookId == bookId);
            if (!string.IsNullOrWhiteSpace(bankAccountCode))
            {
                var code = bankAccountCode.Trim();
                q = q.Where(b => b.BankAccountCode.Equals(code, StringComparison.OrdinalIgnoreCase));
            }
            return q.OrderByDescending(b => b.Id).Select(b => b.Clone()).ToList();
        }
    }

    public StatementImportBatch? FindBatch(int bookId, int batchId)
    {
        lock (_lock)
        {
            return _batches.TryGetValue(batchId, out var b) && b.BookId == bookId
                ? b.Clone()
                : null;
        }
    }

    public IReadOnlyList<ImportedStatementLine> ListLines(int bookId, string? bankAccountCode = null, bool unmatchedOnly = false)
    {
        lock (_lock)
        {
            IEnumerable<ImportedStatementLine> q = _lines.Values.Where(l => l.BookId == bookId);
            if (!string.IsNullOrWhiteSpace(bankAccountCode))
            {
                var code = bankAccountCode.Trim();
                q = q.Where(l => l.BankAccountCode.Equals(code, StringComparison.OrdinalIgnoreCase));
            }
            if (unmatchedOnly)
                q = q.Where(l => !l.IsMatched);

            return q.OrderBy(l => l.BookingDate).ThenBy(l => l.Id).Select(l => l.Clone()).ToList();
        }
    }

    public ImportedStatementLine? FindLine(int bookId, int lineId)
    {
        lock (_lock)
        {
            return _lines.TryGetValue(lineId, out var l) && l.BookId == bookId
                ? l.Clone()
                : null;
        }
    }

    public Dictionary<string, int> GetFingerprintCounts(int bookId, string bankAccountCode)
    {
        var code = bankAccountCode.Trim();
        lock (_lock)
        {
            var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var l in _lines.Values)
            {
                if (l.BookId != bookId || !l.BankAccountCode.Equals(code, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (string.IsNullOrEmpty(l.FingerprintSha256))
                    continue;
                counts[l.FingerprintSha256] = counts.GetValueOrDefault(l.FingerprintSha256) + 1;
            }
            return counts;
        }
    }

    public HashSet<string> GetExternalIds(int bookId, string bankAccountCode)
    {
        var code = bankAccountCode.Trim();
        lock (_lock)
        {
            var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var l in _lines.Values)
            {
                if (l.BookId != bookId || !l.BankAccountCode.Equals(code, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (!string.IsNullOrWhiteSpace(l.ExternalId))
                    ids.Add(l.ExternalId.Trim().ToUpperInvariant());
            }
            return ids;
        }
    }

    public void MarkLineMatched(int bookId, int lineId, string? docNo, int? cvEntryNo)
    {
        lock (_lock)
        {
            if (!_lines.TryGetValue(lineId, out var line) || line.BookId != bookId)
                return;

            line.IsMatched = true;
            line.MatchedDocNo = docNo;
            line.MatchedCvEntryNo = cvEntryNo;
        }
    }
}

/// Thread-safe in-memory store for payment matching rules and payment matching sessions.
public sealed class InMemoryPaymentMatchStore : IPaymentMatchStore
{
    readonly object _lock = new();
    readonly Dictionary<int, PaymentMatchRule> _rules = new();
    readonly Dictionary<int, PaymentMatchSession> _sessions = new();
    int _nextRuleId = 1;
    int _nextSessionId = 1;

    public IReadOnlyList<PaymentMatchRule> ListRules(int bookId)
    {
        lock (_lock)
        {
            return _rules.Values
                .Where(r => r.BookId == bookId)
                .OrderBy(r => r.Priority)
                .ThenBy(r => r.Id)
                .Select(r => r.Clone())
                .ToList();
        }
    }

    public PaymentMatchRule? FindRule(int bookId, int ruleId)
    {
        lock (_lock)
        {
            return _rules.TryGetValue(ruleId, out var r) && r.BookId == bookId
                ? r.Clone()
                : null;
        }
    }

    public PaymentMatchRule UpsertRule(PaymentMatchRule rule)
    {
        lock (_lock)
        {
            var copy = rule.Clone();
            if (copy.Id > 0 && _rules.TryGetValue(copy.Id, out var existing) && existing.BookId == copy.BookId)
            {
                _rules[copy.Id] = copy;
                return copy.Clone();
            }

            copy.Id = _nextRuleId++;
            _rules[copy.Id] = copy;
            return copy.Clone();
        }
    }

    public bool DeleteRule(int bookId, int ruleId)
    {
        lock (_lock)
        {
            if (!_rules.TryGetValue(ruleId, out var existing) || existing.BookId != bookId)
                return false;
            return _rules.Remove(ruleId);
        }
    }

    public PaymentMatchSession SaveSession(PaymentMatchSession session)
    {
        lock (_lock)
        {
            var copy = session.Clone();
            copy.Id = _nextSessionId++;
            _sessions[copy.Id] = copy;
            return copy.Clone();
        }
    }

    public PaymentMatchSession? FindSession(int bookId, int sessionId)
    {
        lock (_lock)
        {
            return _sessions.TryGetValue(sessionId, out var s) && s.BookId == bookId
                ? s.Clone()
                : null;
        }
    }

    public void UpdateSession(PaymentMatchSession session)
    {
        lock (_lock)
        {
            if (_sessions.TryGetValue(session.Id, out var existing) && existing.BookId == session.BookId)
                _sessions[session.Id] = session.Clone();
        }
    }
}
