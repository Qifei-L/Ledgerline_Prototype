namespace Ledgerline.Domain.Tables;

// 大表对象：账本的大集合（分录、单据、商品、往来方……）不再以 List 暴露给业务代码。
// 业务代码只能走各表自己开出的查询形状（按号、按单据、按科目+日期、按往来方……）、Add、以及原地修改前的 Touch。
// 每张表有两种实现：内存实现（Domain 里，json 模式、DemoBook 播种、做对照基准）和数据库实现（Infrastructure，按需读行、同一事务里写回）。

/// 撤销用：回滚到标记点时把追加的行砍回去。内存实现裁尾；数据库实现不用它（失败 = 事务回滚 / SAVEPOINT）。
public interface IAppendable
{
    int Count { get; }
    void TrimTo(int count);
}

/// 一张追加型的表：行号 = 位置（第 n 行的 No 是 n）。
public interface IAppendTable<T> : IAppendable where T : class
{
    /// 下一行的 No（= Count + 1；数据库实现是事务内取到的 max + 1）。
    int NextNo => Count + 1;
    void Add(T row);
    /// 按 No 取一行；没有返回 null。
    T? Find(int no);
    /// 最后一行；没有返回 null。
    T? Last();
    /// 整表扫描。只有清单里认定确实要整表的地方才用；调用处要在报告里记为「剩余整表扫描」。
    IEnumerable<T> ScanAll();
    /// 整表替换（载入快照、重置账本用）。
    void ReplaceAll(IEnumerable<T> rows);
    /// 标记点之后追加的行（No > count）：试过账、撤销时用。
    IReadOnlyList<T> After(int count);
}

/// 把 List 当作可撤销的追加表（还没有换成表对象的集合，过渡用）。
public sealed class ListAppendable<T>(List<T> list) : IAppendable
{
    public int Count => list.Count;
    public void TrimTo(int count) { while (list.Count > count) list.RemoveAt(list.Count - 1); }
}

/// 内存实现的公共部分：一个 List，位置 = 号。各表的内存实现继承它，再加自己的查询形状。
public abstract class MemAppendTable<T> : IAppendTable<T> where T : class
{
    protected readonly List<T> Rows = new();
    public int Count => Rows.Count;
    public void Add(T row) => Rows.Add(row);
    public T? Find(int no) => no >= 1 && no <= Rows.Count ? Rows[no - 1] : null;
    /// 按号取一行；号不在范围内抛 ArgumentOutOfRangeException（和以前 List 下标一样）。
    public T Get(int no) => Rows[no - 1];
    public T? Last() => Rows.Count == 0 ? null : Rows[^1];
    public IEnumerable<T> ScanAll() => Rows;
    public virtual void ReplaceAll(IEnumerable<T> rows) { Rows.Clear(); Rows.AddRange(rows); }
    public virtual void TrimTo(int count) { while (Rows.Count > count) Rows.RemoveAt(Rows.Count - 1); }
    /// 标记点之后追加的行（试过账、撤销用）。
    public IReadOnlyList<T> After(int count) => Rows.Skip(count).ToList();
}

/// 全局搜索在数据库里先筛候选用的辅助：只有搜索词里没有「大小写不同的非 ASCII 字母」才能让数据库按小写比较（数据库的小写只管 ASCII），否则不预筛。
public static class SearchPrefilter
{
    public static bool CanUse(string term) => !term.Any(ch => ch > 127 && char.IsLetter(ch) && char.ToLowerInvariant(ch) != char.ToUpperInvariant(ch));
}
