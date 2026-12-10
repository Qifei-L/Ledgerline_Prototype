namespace Ledgerline.Domain.Tables;

/// Default dimensions (department, project) of items / parties: one row per Id, and no row is the same as (null, null).
public interface IDimTable
{
    int Count { get; }
    /// The default dimensions of one item / party; no row returns (null, null).
    (string? Dept, string? Project) Get(int id);
    void Set(int id, (string? Dept, string? Project) dim);
    bool Remove(int id);
    /// Full table scan. The caller must record it in the progress file as "remaining full table scan".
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
