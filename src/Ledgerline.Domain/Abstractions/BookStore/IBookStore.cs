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

/// 给每个账套造一个账本存储（postgres 模式用：每个账套自己的 schema）；返回 null = 这个账套用纯内存存储。
public interface IBookStoreFactory
{
    IBookStore? Create(string companyCode);
}
