using System.Linq.Expressions;
using Ledgerline.Domain.GeneralLedger;

namespace Ledgerline.Infrastructure.Postgres;

/// All the rows one read / write involves: table name -> rows (the rows have the same order as the table's columns).
public sealed class RowSet : Dictionary<string, List<object?[]>>
{
    public RowSet() : base(StringComparer.Ordinal) { }

    public List<object?[]> Of(string table)
    {
        if (!TryGetValue(table, out var list)) this[table] = list = new();
        return list;
    }
}

/// The table corresponding to one collection (or one group of settings) in the ledger snapshot: how to take the rows out of the snapshot and how to put the rows back into the snapshot.
public interface IBookTable
{
    string Name { get; }
    /// Itself and all child tables, parents first and children after (written in this order, deleted in the reverse order).
    IEnumerable<string> Names { get; }
    void Seal(PgCatalog catalog);
    void Collect(GlSnapshot s, RowSet rows);
    void Apply(GlSnapshot s, RowSet rows);
}

/// Child table: hangs under a list property of the parent object.
public interface IBookKid<TParent>
{
    string Name { get; }
    IEnumerable<string> Names { get; }
    void Seal(PgCatalog catalog);
    void CollectFor(TParent parent, object?[] parentKey, RowSet rows);
    void ApplyTo(Dictionary<string, TParent> parents, RowSet rows);
    /// Itself and all descendant tables: (table name, the column holding the top-level parent table's primary key) - direct mode fetches / deletes child rows in batches by the top-level parent's key.
    IEnumerable<(string Table, string TopCol)> KidTables();
}

/// The common part of a "list table": one row per element, columns = object properties + extra columns (pos, parent table primary key).
public abstract class BookNode<T> where T : class
{
    public string Name { get; }
    protected PgMap<T> Map = null!;
    protected PgTableInfo Info = null!;
    readonly List<string> _skip = new();
    protected readonly List<IBookKid<T>> Kids = new();
    protected int PosIdx = -1;
    /// The columns of this table that receive the "parent table primary key" (in the order of the parent table's primary key columns).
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

    /// This property is not stored in this table (its content is in another table).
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

    // ---- For the row tables of direct mode (PgRowTable): read / write only the child rows under certain parent objects ----
    public PgTableInfo TableInfo => Info;
    public PgMap<T> RowMap => Map;
    public bool HasKids => Kids.Count > 0;

    /// All descendant tables: (table name, the column holding the top-level parent table's primary key), parents first and children after.
    public IEnumerable<(string Table, string TopCol)> KidTables() => Kids.SelectMany(k => k.KidTables());

    /// Put the child rows of these parent objects (rows already read back) back into the parent objects (rows holds the rows of all descendant tables read back in a batch by parent key).
    public void ApplyKidRows(List<(T Obj, object?[] Row)> items, RowSet rows) => ApplyKids(items, rows);

    /// All the descendant rows a parent object has now (one entry per descendant table, an empty table also has one entry).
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

/// One table for a list on the snapshot (Docs, M.Accounts ...).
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

    /// Hang child tables under a list element: the getter takes the child list on the parent object, and parentCols are the columns in the child table holding the parent table's primary key.
    public BookKid<T, TC> Kid<TC>(string name, Expression<Func<T, List<TC>>> prop, params string[] parentCols) where TC : class
    {
        var (get, set) = Accessors(prop);
        var kid = new BookKid<T, TC>(name, p => get(p), (p, l) => set(p, l), parentCols);
        AddKid(kid, ((MemberExpression)prop.Body).Member.Name);
        return kid;
    }

    /// The content of a child table is not a ready-made list on the parent object (such as a dictionary, customer side / vendor side): give the way to take and put it yourself, and propertyOnParent is the property name on the parent object to skip.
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

/// Child table (a list property of the parent object).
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

/// A setup table with one row per object (id fixed to 1).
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
