using Ledgerline.Domain.Abstractions.BookStore;
using Ledgerline.Domain.Approval;
using Ledgerline.Domain.Numbering;
using Ledgerline.Domain.Platform;
using Ledgerline.Infrastructure.Postgres;

namespace Ledgerline.Infrastructure.BookStore;

// The PostgreSQL implementation of numbering rules and approval: the tables are in the book schema (Sql/0001_book.sql), and the behavior corresponds one to one to InMemoryNoSeriesStore / InMemoryApprovalStore
// (ordering, id assignment, reaction when not found); each method queries the table directly and keeps no working set in memory.

public sealed class PostgresNoSeriesStore : INoSeriesStore
{
    readonly object _lock = new();
    readonly PgBooks _books;
    readonly PgColl<NoSeries> _t;

    public PostgresNoSeriesStore(PgDatabase db)
    {
        _books = new PgBooks(db);
        _t = new PgColl<NoSeries>(db, "no_series", x => x.BookId)
            .Kid("no_series_line", x => x.Lines, "series_id");
    }

    public IReadOnlyList<NoSeries> ListByBook(int bookId)
    {
        lock (_lock)
        {
            return _t.ForBook(_books, bookId)
                .Where(s => s.BookId == bookId)
                .OrderBy(s => s.Code, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
    }

    public NoSeries? FindByCode(int bookId, string code)
    {
        var key = code.Trim();
        lock (_lock)
        {
            using var s = _books.TryRead(bookId);
            return s == null ? null : FindByCodeUnlocked(s, bookId, key);
        }
    }

    public NoSeries? FindById(int id)
    {
        lock (_lock)
            return _t.FindAnywhere(_books, id);
    }

    public NoSeries Add(NoSeries series)
    {
        lock (_lock)
        {
            var copy = series.Clone();
            using var s = _books.Write(copy.BookId);
            copy.Id = _books.AllocateId(s, "no_series", copy.Id);

            AssignLineIdsUnlocked(s, copy);
            _t.Insert(s, copy);
            s.Commit();
            return copy.Clone();
        }
    }

    public NoSeries Update(NoSeries series)
    {
        lock (_lock)
        {
            using var c = _books.Open();
            var schema = _books.OwnerOf(c, "no_series", series.Id)
                ?? throw new NotFoundDomainException(L.T("Number series does not exist: #{0}", series.Id));

            var copy = series.Clone();
            using var s = _books.OpenSchema(schema, write: true);
            AssignLineIdsUnlocked(s, copy);
            _t.Put(s, copy);
            s.Commit();
            return copy.Clone();
        }
    }

    public bool Delete(int bookId, string code)
    {
        var key = code.Trim();
        lock (_lock)
        {
            using var s = _books.TryWrite(bookId);
            if (s == null) return false;
            var found = FindByCodeUnlocked(s, bookId, key);
            if (found == null)
                return false;

            _t.DeleteWhere(s, "id = $1", found.Id);
            using (var cmd = s.Cmd(
                $"delete from {PgRows.Q(s.Schema, "no_series_used_number")} where book_id = $1 and series_code = $2",
                bookId, found.Code.ToUpperInvariant()))
                cmd.ExecuteNonQuery();
            s.Commit();
            return true;
        }
    }

    public bool IsNumberUsed(int bookId, string seriesCode, string number)
    {
        lock (_lock)
        {
            using var s = _books.TryRead(bookId);
            return s != null && IsNumberUsedUnlocked(s, bookId, seriesCode, number);
        }
    }

    public void RecordUsedNumber(int bookId, string seriesCode, string number)
    {
        var trimmed = number.Trim();
        if (trimmed.Length == 0)
            return;

        lock (_lock)
        {
            using var s = _books.Write(bookId);
            RecordUsedNumberUnlocked(s, bookId, seriesCode, trimmed);
            s.Commit();
        }
    }

    public IReadOnlyList<string> ListUsedNumbers(int bookId, string seriesCode)
    {
        var code = seriesCode.Trim().ToUpperInvariant();
        lock (_lock)
        {
            using var s = _books.TryRead(bookId);
            if (s == null) return [];
            var numbers = new List<string>();
            using (var cmd = s.Cmd(
                $"select number from {PgRows.Q(s.Schema, "no_series_used_number")} where book_id = $1 and series_code = $2", bookId, code))
            using (var r = cmd.ExecuteReader())
                while (r.Read()) numbers.Add(r.GetString(0));
            return numbers.OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
        }
    }

    public NoSeriesAllocationResult AllocateAtomic(int bookId, string seriesCode, DateTime date)
    {
        lock (_lock)
        {
            using var s = _books.Write(bookId);
            // Lock this book's number series row, so that another process taking a number at the same time waits until this commit.
            using (var cmd = s.Cmd($"select 1 from {PgRows.Q(s.Schema, "no_series")} where book_id = $1 for update", bookId))
                cmd.ExecuteNonQuery();

            var series = FindByCodeUnlocked(s, bookId, seriesCode)
                ?? throw new NotFoundDomainException(L.T("Number series does not exist: {0}", seriesCode));

            NoSeriesAllocationResult result;
            try
            {
                result = NoSeriesEngine.Allocate(
                    series,
                    date,
                    num => IsNumberUsedUnlocked(s, bookId, series.Code, num));
            }
            catch
            {
                // In the in-memory version the change the engine makes to the number row (closing the number row when used up) has already been left behind before the exception is thrown: here it is likewise saved and then thrown.
                _t.Put(s, series);
                s.Commit();
                throw;
            }

            RecordUsedNumberUnlocked(s, bookId, series.Code, result.Number);
            _t.Put(s, series);
            s.Commit();
            return result;
        }
    }

    NoSeries? FindByCodeUnlocked(PgBookSession s, int bookId, string code) =>
        _t.Select(s, "book_id = $1", bookId).FirstOrDefault(x => x.BookId == bookId && x.Code.Equals(code, StringComparison.OrdinalIgnoreCase));

    static bool IsNumberUsedUnlocked(PgBookSession s, int bookId, string seriesCode, string number)
    {
        using var cmd = s.Cmd(
            $"select exists (select 1 from {PgRows.Q(s.Schema, "no_series_used_number")} where book_id = $1 and series_code = $2 and lower(number) = lower($3))",
            bookId, seriesCode.Trim().ToUpperInvariant(), number.Trim());
        return (bool)cmd.ExecuteScalar()!;
    }

    static void RecordUsedNumberUnlocked(PgBookSession s, int bookId, string seriesCode, string number)
    {
        using var cmd = s.Cmd(
            $"insert into {PgRows.Q(s.Schema, "no_series_used_number")} (book_id, series_code, number) values ($1, $2, $3) on conflict do nothing",
            bookId, seriesCode.Trim().ToUpperInvariant(), number);
        cmd.ExecuteNonQuery();
    }

    void AssignLineIdsUnlocked(PgBookSession s, NoSeries series)
    {
        foreach (var line in series.Lines)
        {
            if (line.Id <= 0)
                line.Id = _books.NextId(s, "no_series_line");
            else
                _books.Reserve(s, "no_series_line", line.Id);
        }
    }
}

public sealed class PostgresApprovalStore : IApprovalStore
{
    readonly object _lock = new();
    readonly PgBooks _books;
    readonly PgColl<ApprovalRule> _rules;
    readonly PgColl<ApprovalDelegate> _delegates;
    readonly PgColl<ApprovalRequest> _requests;

    public PostgresApprovalStore(PgDatabase db)
    {
        _books = new PgBooks(db);
        _rules = new PgColl<ApprovalRule>(db, "approval_rule", r => r.BookId);
        _delegates = new PgColl<ApprovalDelegate>(db, "approval_delegate", d => d.BookId);
        _requests = new PgColl<ApprovalRequest>(db, "approval_request", r => r.BookId)
            .Kid("approval_entry", r => r.Entries, "request_id");
    }

    // ---------- Rules ----------

    public IReadOnlyList<ApprovalRule> ListRules(int bookId)
    {
        lock (_lock)
        {
            return _rules.ForBook(_books, bookId)
                .Where(r => r.BookId == bookId)
                .OrderBy(r => r.Sequence)
                .ThenBy(r => r.Id)
                .ToList();
        }
    }

    public ApprovalRule? FindRuleById(int id)
    {
        lock (_lock) return _rules.FindAnywhere(_books, id);
    }

    public ApprovalRule AddRule(ApprovalRule rule)
    {
        lock (_lock)
        {
            var copy = rule.Clone();
            using var s = _books.Write(copy.BookId);
            copy.Id = _books.AllocateId(s, "approval_rule", copy.Id);
            _rules.Insert(s, copy);
            s.Commit();
            return copy.Clone();
        }
    }

    public ApprovalRule UpdateRule(ApprovalRule rule)
    {
        lock (_lock)
        {
            using var c = _books.Open();
            var schema = _books.OwnerOf(c, "approval_rule", rule.Id)
                ?? throw new NotFoundDomainException(L.T("Approval rule does not exist: #{0}", rule.Id));
            var copy = rule.Clone();
            using var s = _books.OpenSchema(schema, write: true);
            _rules.Put(s, copy);
            s.Commit();
            return copy.Clone();
        }
    }

    public bool DeleteRule(int bookId, int id)
    {
        lock (_lock)
        {
            using var s = _books.TryWrite(bookId);
            if (s == null) return false;
            if (_rules.One(s, id) is not { } existing || existing.BookId != bookId)
                return false;
            var removed = _rules.DeleteWhere(s, "id = $1", id) > 0;
            s.Commit();
            return removed;
        }
    }

    // ---------- Delegates ----------

    public IReadOnlyList<ApprovalDelegate> ListDelegates(int bookId)
    {
        lock (_lock)
        {
            return _delegates.ForBook(_books, bookId)
                .Where(d => d.BookId == bookId)
                .OrderBy(d => d.Id)
                .ToList();
        }
    }

    public ApprovalDelegate? FindDelegateById(int id)
    {
        lock (_lock) return _delegates.FindAnywhere(_books, id);
    }

    public ApprovalDelegate AddDelegate(ApprovalDelegate approvalDelegate)
    {
        lock (_lock)
        {
            var copy = approvalDelegate.Clone();
            using var s = _books.Write(copy.BookId);
            copy.Id = _books.AllocateId(s, "approval_delegate", copy.Id);
            _delegates.Insert(s, copy);
            s.Commit();
            return copy.Clone();
        }
    }

    public bool DeleteDelegate(int bookId, int id)
    {
        lock (_lock)
        {
            using var s = _books.TryWrite(bookId);
            if (s == null) return false;
            if (_delegates.One(s, id) is not { } existing || existing.BookId != bookId)
                return false;
            var removed = _delegates.DeleteWhere(s, "id = $1", id) > 0;
            s.Commit();
            return removed;
        }
    }

    // ---------- Requests ----------

    public IReadOnlyList<ApprovalRequest> ListRequests(int bookId, ApprovalStatus? status = null)
    {
        lock (_lock)
        {
            IEnumerable<ApprovalRequest> q = _requests.ForBook(_books, bookId).Where(r => r.BookId == bookId);
            if (status.HasValue)
                q = q.Where(r => r.Status == status.Value);

            return q.OrderByDescending(r => r.Id)
                .ToList();
        }
    }

    public ApprovalRequest? FindRequestById(int id)
    {
        lock (_lock) return _requests.FindAnywhere(_books, id);
    }

    public ApprovalRequest? FindActiveRequest(int bookId, ApprovalDocType docType, string docNo)
    {
        var key = docNo.Trim();
        lock (_lock)
        {
            return _requests.ForBook(_books, bookId).FirstOrDefault(r =>
                r.BookId == bookId
                && r.DocType == docType
                && r.DocNo.Equals(key, StringComparison.OrdinalIgnoreCase)
                && r.Status == ApprovalStatus.Pending);
        }
    }

    public ApprovalRequest AddRequest(ApprovalRequest request)
    {
        lock (_lock)
        {
            var copy = request.Clone();
            using var s = _books.Write(copy.BookId);
            copy.Id = _books.AllocateId(s, "approval_request", copy.Id);
            _requests.Insert(s, copy);
            s.Commit();
            return copy.Clone();
        }
    }

    public ApprovalRequest UpdateRequest(ApprovalRequest request)
    {
        lock (_lock)
        {
            using var c = _books.Open();
            var schema = _books.OwnerOf(c, "approval_request", request.Id)
                ?? throw new NotFoundDomainException(L.T("Approval request does not exist: #{0}", request.Id));
            var copy = request.Clone();
            using var s = _books.OpenSchema(schema, write: true);
            _requests.Put(s, copy);
            s.Commit();
            return copy.Clone();
        }
    }
}
