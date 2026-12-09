using System.Linq.Expressions;
using Ledgerline.Domain.GeneralLedger;

namespace Ledgerline.Infrastructure.Postgres;

/// 一次读写涉及的所有行：表名 → 行（行和表的列同序）。
public sealed class RowSet : Dictionary<string, List<object?[]>>
{
    public RowSet() : base(StringComparer.Ordinal) { }

    public List<object?[]> Of(string table)
    {
        if (!TryGetValue(table, out var list)) this[table] = list = new();
        return list;
    }
}

/// 账本快照里的一个集合（或一组设置）对应的表：怎么从快照里取出行、怎么把行装回快照。
public interface IBookTable
{
    string Name { get; }
    /// 自己和所有子表的表名，父在前子在后（写入按这个顺序，删除按相反顺序）。
    IEnumerable<string> Names { get; }
    void Seal(PgCatalog catalog);
    void Collect(GlSnapshot s, RowSet rows);
    void Apply(GlSnapshot s, RowSet rows);
}

/// 子表：挂在父对象的某个列表属性下。
public interface IBookKid<TParent>
{
    string Name { get; }
    IEnumerable<string> Names { get; }
    void Seal(PgCatalog catalog);
    void CollectFor(TParent parent, object?[] parentKey, RowSet rows);
    void ApplyTo(Dictionary<string, TParent> parents, RowSet rows);
    /// 自己和所有子孙表：(表名, 装"最上层父表主键"的列)——直连模式按最上层父的键一批取回 / 删除子行。
    IEnumerable<(string Table, string TopCol)> KidTables();
}

/// 一张"列表表"的公共部分：每个元素一行，列 = 对象属性 + 外加列（pos、父表主键）。
public abstract class BookNode<T> where T : class
{
    public string Name { get; }
    protected PgMap<T> Map = null!;
    protected PgTableInfo Info = null!;
    readonly List<string> _skip = new();
    protected readonly List<IBookKid<T>> Kids = new();
    protected int PosIdx = -1;
    /// 本表里接收"父表主键"的列（按父表主键列的顺序）。
    protected readonly string[] ParentCols;
    int[] _parentIdx = [];

    protected BookNode(string name, string[] parentCols)
    {
        Name = name;
        ParentCols = parentCols;
    }

    public IEnumerable<string> Names => new[] { Name }.Concat(Kids.SelectMany(k => k.Names));

    public virtual void Seal(PgCatalog catalog)
    {
        Info = catalog[Name];
        Map = new PgMap<T>(Info, skip: _skip.ToArray());
        PosIdx = Info.TryIndex("pos") ?? -1;
        _parentIdx = ParentCols.Select(Info.Index).ToArray();
        foreach (var k in Kids) k.Seal(catalog);
    }

    protected void AddKid(IBookKid<T> kid, string propertyOnThis)
    {
        _skip.Add(propertyOnThis);
        Kids.Add(kid);
    }

    /// 这个属性不存进本表（它的内容在别的表里）。
    public void AlsoSkip(string property) => _skip.Add(property);

    protected void CollectItems(IList<T>? items, object?[]? parentKey, RowSet rows)
    {
        if (items == null) return;
        var list = rows.Of(Name);
        for (var i = 0; i < items.Count; i++)
        {
            var row = Map.ToRow(items[i]);
            if (PosIdx >= 0) row[PosIdx] = i;
            for (var k = 0; k < _parentIdx.Length; k++) row[_parentIdx[k]] = parentKey![k];
            list.Add(row);
            if (Kids.Count == 0) continue;
            var key = Info.KeyIdx.Select(ix => row[ix]).ToArray();
            foreach (var kid in Kids) kid.CollectFor(items[i], key, rows);
        }
    }

    protected List<(T Obj, object?[] Row)> Materialize(RowSet rows)
    {
        var res = new List<(T, object?[])>();
        foreach (var row in rows.Of(Name)) res.Add((Map.FromRow(row), row));
        return res;
    }

    protected void ApplyKids(List<(T Obj, object?[] Row)> items, RowSet rows)
    {
        if (Kids.Count == 0) return;
        var byKey = new Dictionary<string, T>();
        foreach (var (o, r) in items) byKey[Info.KeyOf(r)] = o;
        foreach (var kid in Kids) kid.ApplyTo(byKey, rows);
    }

    // ---- 直连模式的行表（PgRowTable）用：只读 / 只写某几个父对象下的子行 ----
    public PgTableInfo TableInfo => Info;
    public PgMap<T> RowMap => Map;
    public bool HasKids => Kids.Count > 0;

    /// 所有子孙表：(表名, 装最上层父表主键的列)，父在前子在后。
    public IEnumerable<(string Table, string TopCol)> KidTables() => Kids.SelectMany(k => k.KidTables());

    /// 这些父对象（行已读回）的子行放回父对象（rows 里是按父键一批读回的所有子孙表的行）。
    public void ApplyKidRows(List<(T Obj, object?[] Row)> items, RowSet rows) => ApplyKids(items, rows);

    /// 一个父对象现在的全部子孙行（每个子孙表一项，空表也有一项）。
    public RowSet CollectKidRows(T obj, object?[] parentRow)
    {
        var rs = new RowSet();
        foreach (var (t, _) in KidTables()) rs.Of(t);
        var key = Info.KeyIdx.Select(ix => parentRow[ix]).ToArray();
        foreach (var kid in Kids) kid.CollectFor(obj, key, rs);
        return rs;
    }

    protected string ParentKeyOf(object?[] row) => PgTableInfo.Join(_parentIdx.Select(i => row[i]));
}

/// 快照上的一个列表（Docs、M.Accounts……）一张表。
public sealed class BookList<T> : BookNode<T>, IBookTable where T : class
{
    readonly Func<GlSnapshot, List<T>?> _get;
    readonly Action<GlSnapshot, List<T>> _set;

    public BookList(string name, Func<GlSnapshot, List<T>?> get, Action<GlSnapshot, List<T>> set) : base(name, [])
    {
        _get = get;
        _set = set;
    }

    public void Collect(GlSnapshot s, RowSet rows) => CollectItems(_get(s), null, rows);

    public void Apply(GlSnapshot s, RowSet rows)
    {
        var items = Materialize(rows);
        _set(s, items.Select(x => x.Obj).ToList());
        ApplyKids(items, rows);
    }

    /// 给列表元素挂子表：getter 取父对象上的子列表，parentCols 是子表里装父表主键的列。
    public BookKid<T, TC> Kid<TC>(string name, Expression<Func<T, List<TC>>> prop, params string[] parentCols) where TC : class
    {
        var (get, set) = Accessors(prop);
        var kid = new BookKid<T, TC>(name, p => get(p), (p, l) => set(p, l), parentCols);
        AddKid(kid, ((MemberExpression)prop.Body).Member.Name);
        return kid;
    }

    /// 子表的内容不是父对象上的一个现成列表（如字典、客户侧/供应商侧）：自己给取法和装法，propertyOnParent 是父对象上要跳过的属性名。
    public BookKid<T, TC> KidOf<TC>(string name, string propertyOnParent, Func<T, IList<TC>?> get, Action<T, List<TC>> set, params string[] parentCols) where TC : class
    {
        var kid = new BookKid<T, TC>(name, get, set, parentCols);
        AddKid(kid, propertyOnParent);
        return kid;
    }

    internal static (Func<TO, TP>, Action<TO, TP>) Accessors<TO, TP>(Expression<Func<TO, TP>> e)
    {
        var get = e.Compile();
        var v = Expression.Parameter(typeof(TP));
        var set = Expression.Lambda<Action<TO, TP>>(Expression.Assign(e.Body, v), e.Parameters[0], v).Compile();
        return (get, set);
    }
}

/// 子表（父对象的一个列表属性）。
public sealed class BookKid<TP, T> : BookNode<T>, IBookKid<TP> where T : class
{
    readonly Func<TP, IList<T>?> _get;
    readonly Action<TP, List<T>> _set;

    public BookKid(string name, Func<TP, IList<T>?> get, Action<TP, List<T>> set, string[] parentCols) : base(name, parentCols)
    {
        _get = get;
        _set = set;
    }

    public void CollectFor(TP parent, object?[] parentKey, RowSet rows) => CollectItems(_get(parent), parentKey, rows);

    public IEnumerable<(string Table, string TopCol)> KidTables() =>
        new[] { (Name, ParentCols[0]) }.Concat(Kids.SelectMany(k => k.KidTables()));

    public void ApplyTo(Dictionary<string, TP> parents, RowSet rows)
    {
        var items = Materialize(rows);
        var lists = new Dictionary<string, List<T>>();
        foreach (var (obj, row) in items)
        {
            var pk = ParentKeyOf(row);
            if (!lists.TryGetValue(pk, out var list)) lists[pk] = list = new();
            list.Add(obj);
        }
        foreach (var (pk, list) in lists)
            if (parents.TryGetValue(pk, out var parent)) _set(parent, list);
        ApplyKids(items, rows);
    }

    public BookKid<T, TC> Kid<TC>(string name, Expression<Func<T, List<TC>>> prop, params string[] parentCols) where TC : class
    {
        var (get, set) = BookList<T>.Accessors(prop);
        var kid = new BookKid<T, TC>(name, p => get(p), (p, l) => set(p, l), parentCols);
        AddKid(kid, ((MemberExpression)prop.Body).Member.Name);
        return kid;
    }
}

/// 一对象一行的设置表（id 固定为 1）。
public sealed class BookSingle<T> : BookNode<T>, IBookTable where T : class
{
    readonly Func<GlSnapshot, T?> _get;
    readonly Action<GlSnapshot, T> _set;
    int _idIdx;

    public BookSingle(string name, Func<GlSnapshot, T?> get, Action<GlSnapshot, T> set) : base(name, [])
    {
        _get = get;
        _set = set;
    }

    public override void Seal(PgCatalog catalog)
    {
        base.Seal(catalog);
        _idIdx = Info.Index("id");
    }

    public void Collect(GlSnapshot s, RowSet rows)
    {
        var obj = _get(s);
        if (obj == null) return;
        var row = Map.ToRow(obj);
        row[_idIdx] = (short)1;
        rows.Of(Name).Add(row);
    }

    public void Apply(GlSnapshot s, RowSet rows)
    {
        var list = rows.Of(Name);
        if (list.Count > 0) _set(s, Map.FromRow(list[0]));
    }
}
