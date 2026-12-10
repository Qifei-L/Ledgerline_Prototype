using Ledgerline.Domain.Numbering;

namespace Ledgerline.Domain.Abstractions.BookStore;

// Book database: numbering rules.

/// Storage port for per-book Number Series and duplicate tracking.
public interface INoSeriesStore
{
    IReadOnlyList<NoSeries> ListByBook(int bookId);
    NoSeries? FindByCode(int bookId, string code);
    NoSeries? FindById(int id);
    NoSeries Add(NoSeries series);
    NoSeries Update(NoSeries series);
    bool Delete(int bookId, string code);
    bool IsNumberUsed(int bookId, string seriesCode, string number);
    void RecordUsedNumber(int bookId, string seriesCode, string number);
    IReadOnlyList<string> ListUsedNumbers(int bookId, string seriesCode);

    /// Atomically allocates the next number for a book's series under the store concurrency lock.
    NoSeriesAllocationResult AllocateAtomic(int bookId, string seriesCode, DateTime date);
}
