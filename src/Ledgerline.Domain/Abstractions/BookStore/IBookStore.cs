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

/// 直连模式（Ledgerline:Store=direct）下一次对一本账的操作：一个数据库事务。Dispose 时没提交就回滚，什么都不留。
public interface IBookOperation : IDisposable
{
    /// 提交事务（写操作要先 Save 再 Commit）。
    void Commit();

    /// 写操作失败了：这次操作写的所有数据都撤销，只把账本里已经用掉的号码（单据 id、凭证号、交易号）留下，不退回。
    void Abandon(GlBook book);
}

/// 直连存储：账本不常驻内存。一次操作 = Begin → TryLoad（载入一本新账）→ 命令 → Save（写差异）→ Commit。
/// Begin 之后同一个异步调用流里的 TryLoad / Save 都在这次操作的事务里做；
/// 没有 Begin 就直接调 TryLoad / Save（建账、复制、重置这类整本操作）：TryLoad 单独读，Save 整本替换。
public interface IDirectBookStore : IBookStore
{
    /// 写操作：开事务、按账套加咨询锁（同一本账同时只有一个写）。读操作：可重复读的只读事务，不加锁。
    IBookOperation Begin(bool write);

    /// 账套的汇总数字（几条聚合查询，不载入账本）：已过账单据数、总账分录数、税种数、往来方数、商品数、借方合计。
    BookCounts Counts();

    /// 账套里关掉的模块（book_setting.modules_off；不载入账本）。
    IReadOnlyList<BookModule> ModulesOff();

    /// 这个异常是不是"并发提交的写操作和只读操作（预览 / 试过账）碰到同一批行"造成的冲突（可以从头再来）。
    bool IsConflict(Exception e);
}

/// 账套列表上的汇总数字（BookSummaryView 用）。
public sealed record BookCounts(int PostedDocs, int Entries, int Taxes, int Contacts, int Items, decimal TotalDebit);

/// 给每个账套造一个账本存储（postgres 模式用：每个账套自己的 schema）；返回 null = 这个账套用纯内存存储。
public interface IBookStoreFactory
{
    IBookStore? Create(string companyCode);
}
