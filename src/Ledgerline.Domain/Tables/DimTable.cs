namespace Ledgerline.Domain.Tables;

/// 商品 / 往来方的默认维度（部门、项目）：按 Id 一行，没有行等于 (null, null)。
public interface IDimTable
{
    int Count { get; }
    /// 某个商品 / 往来方的默认维度；没有行返回 (null, null)。
    (string? Dept, string? Project) Get(int id);
    void Set(int id, (string? Dept, string? Project) dim);
    bool Remove(int id);
    /// 整表扫描。调用处要在进度文件里记为「剩余整表扫描」。
    IEnumerable<KeyValuePair<int, (string? Dept, string? Project)>> ScanAll();
    void ReplaceAll(IEnumerable<KeyValuePair<int, (string? Dept, string? Project)>> rows);
}

public sealed class MemDimTable : IDimTable
{
    readonly Dictionary<int, (string? Dept, string? Project)> _rows = new();
    public int Count => _rows.Count;
    public (string? Dept, string? Project) Get(int id) => _rows.GetValueOrDefault(id);
    public void Set(int id, (string? Dept, string? Project) dim) => _rows[id] = dim;
    public bool Remove(int id) => _rows.Remove(id);
    public IEnumerable<KeyValuePair<int, (string? Dept, string? Project)>> ScanAll() => _rows;
    public void ReplaceAll(IEnumerable<KeyValuePair<int, (string? Dept, string? Project)>> rows) { _rows.Clear(); foreach (var kv in rows) _rows[kv.Key] = kv.Value; }
}
