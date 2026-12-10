using Ledgerline.Domain.GeneralLedger;

namespace Ledgerline.Domain.Abstractions.BookStore;

/// Persistence port for loading and saving a general ledger book snapshot.
/// Implemented by JSON snapshot storage today and replaceable by PostgreSQL without touching Domain code.
public interface IBookStore
{
    string CurrentCompany { get; set; }
    bool TryLoad(GlBook book);
    void Save(GlBook book);
    bool Exists(string companyCode);
}

/// Pure in-memory store for isolated domain tests and ephemeral sessions.
public sealed class InMemoryBookStore : IBookStore
{
    readonly Dictionary<string, GlSnapshot> _books = new(StringComparer.OrdinalIgnoreCase);

    public string CurrentCompany { get; set; } = "DEMO";

    public bool TryLoad(GlBook book)
    {
        if (!_books.TryGetValue(CurrentCompany, out var snap)) return false;
        book.FromSnapshot(snap);
        return true;
    }

    public void Save(GlBook book) => _books[CurrentCompany] = book.ToSnapshot();

    public bool Exists(string companyCode) => _books.ContainsKey(companyCode);
}

/// One operation on one book in direct mode (Ledgerline:Store=direct): one database transaction. If it was not committed on Dispose it is rolled back and leaves nothing.
public interface IBookOperation : IDisposable
{
    /// Commit the transaction (a write operation must Save first and then Commit).
    void Commit();

    /// A write operation failed: all the data this operation wrote is undone, and only the numbers already used in the ledger (document id, voucher number, transaction number) are left and not given back.
    void Abandon(GlBook book);
}

/// Direct store: the ledger is not kept in memory. One operation = Begin -> TryLoad (load a new ledger) -> command -> Save (write the differences) -> Commit.
/// After Begin, TryLoad / Save in the same async call flow are done inside this operation's transaction;
/// when TryLoad / Save are called without Begin (whole-book operations such as creating, copying and resetting a book): TryLoad reads on its own and Save replaces the whole book.
public interface IDirectBookStore : IBookStore
{
    /// Write operation: open a transaction and take an advisory lock by book (only one write at a time on the same book). Read operation: a repeatable-read read-only transaction, no lock.
    IBookOperation Begin(bool write);

    /// The summary numbers of a book (a few aggregate queries, the ledger is not loaded): number of posted documents, G/L entries, tax codes, parties, items, debit total.
    BookCounts Counts();

    /// The modules turned off in the book (book_setting.modules_off; the ledger is not loaded).
    IReadOnlyList<BookModule> ModulesOff();

    /// Whether this exception is a conflict caused by "a concurrently committed write operation and a read-only operation (preview / trial posting) touching the same rows" (can be started again).
    bool IsConflict(Exception e);
}

/// The summary numbers on the book list (used by BookSummaryView).
public sealed record BookCounts(int PostedDocs, int Entries, int Taxes, int Contacts, int Items, decimal TotalDebit);

/// Build a ledger store for each book (used in postgres mode: each book has its own schema); returns null = this book uses a pure in-memory store.
public interface IBookStoreFactory
{
    IBookStore? Create(string companyCode);
}
