using Ledgerline.Domain.Abstractions.BookStore;
using Ledgerline.Domain.Banking;
using Ledgerline.Infrastructure.Postgres;

namespace Ledgerline.Infrastructure.BookStore;

// The PostgreSQL implementation of bank reconciliation: the tables are in the book schema (Sql/0001_book.sql), and the methods behave
// exactly like InMemoryBankImportStore / InMemoryPaymentMatchStore (ordering, id assignment, reaction when not found); each method queries the table directly and keeps no working set in memory.

public sealed class PostgresBankImportStore : IBankImportStore
{
    readonly object _lock = new();
    readonly PgBooks _books;
    readonly PgColl<StatementImportBatch> _batches;
    readonly PgColl<ImportedStatementLine> _lines;

    public PostgresBankImportStore(PgDatabase db)
    {
        _books = new PgBooks(db);
        _batches = new PgColl<StatementImportBatch>(db, "bank_import_batch", b => b.BookId)
            .Kid("bank_import_line", b => b.Lines, "batch_id");
        _lines = new PgColl<ImportedStatementLine>(db, "bank_import_line", l => l.BookId);
    }

    public StatementImportBatch SaveBatch(StatementImportBatch batch)
    {
        lock (_lock)
        {
            var copy = batch.Clone();
            using var s = _books.Write(copy.BookId);
            copy.Id = _books.NextId(s, "bank_import_batch");

            foreach (var line in copy.Lines)
            {
                line.Id = _books.NextId(s, "bank_import_line");
                line.BatchId = copy.Id;
                line.BookId = copy.BookId;
                line.BankAccountCode = copy.BankAccountCode;
            }

            _batches.Insert(s, copy);
            s.Commit();
            return copy.Clone();
        }
    }

    public IReadOnlyList<StatementImportBatch> ListBatches(int bookId, string? bankAccountCode = null)
    {
        lock (_lock)
        {
            IEnumerable<StatementImportBatch> q = _batches.ForBook(_books, bookId).Where(b => b.BookId == bookId);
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
            return _batches.Get(_books, bookId, batchId);
    }

    public IReadOnlyList<ImportedStatementLine> ListLines(int bookId, string? bankAccountCode = null, bool unmatchedOnly = false)
    {
        lock (_lock)
        {
            IEnumerable<ImportedStatementLine> q = _lines.ForBook(_books, bookId).Where(l => l.BookId == bookId);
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
            return _lines.Get(_books, bookId, lineId);
    }

    public Dictionary<string, int> GetFingerprintCounts(int bookId, string bankAccountCode)
    {
        var code = bankAccountCode.Trim();
        lock (_lock)
        {
            var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var l in _lines.ForBook(_books, bookId))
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
            foreach (var l in _lines.ForBook(_books, bookId))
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
            using var s = _books.TryWrite(bookId);
            if (s == null) return;
            // Not found (or the book does not match) means nothing is touched: book_id is in the condition.
            using var cmd = s.Cmd(
                $"update {PgRows.Q(s.Schema, "bank_import_line")} set is_matched = true, matched_doc_no = $1, matched_cv_entry_no = $2 where id = $3 and book_id = $4",
                docNo, cvEntryNo, lineId, bookId);
            cmd.ExecuteNonQuery();
            s.Commit();
        }
    }
}

public sealed class PostgresPaymentMatchStore : IPaymentMatchStore
{
    readonly object _lock = new();
    readonly PgBooks _books;
    readonly PgColl<PaymentMatchRule> _rules;
    readonly PgColl<PaymentMatchSession> _sessions;

    public PostgresPaymentMatchStore(PgDatabase db)
    {
        _books = new PgBooks(db);
        _rules = new PgColl<PaymentMatchRule>(db, "payment_match_rule", r => r.BookId);
        _sessions = new PgColl<PaymentMatchSession>(db, "payment_match_session", x => x.BookId)
            .Kid("payment_match_proposal", x => x.Proposals, "session_id");
    }

    public IReadOnlyList<PaymentMatchRule> ListRules(int bookId)
    {
        lock (_lock)
        {
            return _rules.ForBook(_books, bookId)
                .Where(r => r.BookId == bookId)
                .OrderBy(r => r.Priority)
                .ThenBy(r => r.Id)
                .ToList();
        }
    }

    public PaymentMatchRule? FindRule(int bookId, int ruleId)
    {
        lock (_lock)
            return _rules.Get(_books, bookId, ruleId);
    }

    public PaymentMatchRule UpsertRule(PaymentMatchRule rule)
    {
        lock (_lock)
        {
            var copy = rule.Clone();
            using var s = _books.Write(copy.BookId);
            if (copy.Id > 0 && _rules.One(s, copy.Id) is { } existing && existing.BookId == copy.BookId)
            {
                _rules.Put(s, copy);
                s.Commit();
                return copy.Clone();
            }

            copy.Id = _books.NextId(s, "payment_match_rule");
            _rules.Insert(s, copy);
            s.Commit();
            return copy.Clone();
        }
    }

    public bool DeleteRule(int bookId, int ruleId)
    {
        lock (_lock)
        {
            using var s = _books.TryWrite(bookId);
            if (s == null) return false;
            if (_rules.One(s, ruleId) is not { } existing || existing.BookId != bookId)
                return false;
            var removed = _rules.Delete(s, existing) > 0;
            s.Commit();
            return removed;
        }
    }

    public PaymentMatchSession SaveSession(PaymentMatchSession session)
    {
        lock (_lock)
        {
            var copy = session.Clone();
            using var s = _books.Write(copy.BookId);
            copy.Id = _books.NextId(s, "payment_match_session");
            _sessions.Insert(s, copy);
            s.Commit();
            return copy.Clone();
        }
    }

    public PaymentMatchSession? FindSession(int bookId, int sessionId)
    {
        lock (_lock)
            return _sessions.Get(_books, bookId, sessionId);
    }

    public void UpdateSession(PaymentMatchSession session)
    {
        lock (_lock)
        {
            using var s = _books.TryWrite(session.BookId);
            if (s == null) return;
            if (_sessions.One(s, session.Id) is { } existing && existing.BookId == session.BookId)
            {
                _sessions.Put(s, session.Clone());
                s.Commit();
            }
        }
    }
}
