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
}

/// 把 List 当作可撤销的追加表（还没有换成表对象的集合，过渡用）。
public sealed class ListAppendable<T>(List<T> list) : IAppendable
{
    public int Count => list.Count;
    public void TrimTo(int count) { while (list.Count > count) list.RemoveAt(list.Count - 1); }
}
