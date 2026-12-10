using System.Diagnostics;
using Ledgerline.Domain.Reporting;

namespace Ledgerline.Domain.GeneralLedger;

/// A field a list row offers to analysis mode: its text (for rows, columns, filters) and, for amounts, its number.
public record AnaField(string Name, Func<object, string> Text, Func<object, decimal>? Number = null)
{
    public bool Numeric => Number != null;
}

/// The fields of one list page.
public class AnaSet
{
    public string Page { get; init; } = "";
    public List<AnaField> Fields { get; init; } = new();
    public AnaField F(string name) => Fields.FirstOrDefault(f => f.Name == name) ?? throw new ArgumentException(L.T("{0} has no field: {1}", Page, name));
}

public class AnaValue
{
    public string Field { get; set; } = "";
    /// sum / count / avg / min / max
    public string Agg { get; set; } = "sum";
}

public class AnaFilter
{
    public string Field { get; set; } = "";
    public List<string> Values { get; set; } = new();
}

/// What sits in the four drop zones: Rows / Columns / Values / Filters.
public class AnaLayout
{
    public List<string> Rows { get; set; } = new();
    public List<string> Columns { get; set; } = new();
    public List<AnaValue> Values { get; set; } = new();
    public List<AnaFilter> Filters { get; set; } = new();
}

/// A saved analysis tab of a list page.
public class SavedAnalysis
{
    public string Page { get; set; } = "";
    public string Name { get; set; } = "";
    public AnaLayout Layout { get; set; } = new();
}

/// A saved view (named filters) of a list page.
public class SavedView
{
    public string Page { get; set; } = "";
    public string Name { get; set; } = "";
    public Dictionary<string, string> Filters { get; set; } = new();
}

public class Acc
{
    public decimal Sum;
    public int Count;
    public decimal Min = decimal.MaxValue;
    public decimal Max = decimal.MinValue;

    public void Add(decimal v)
    {
        Sum += v; Count++;
        if (v < Min) Min = v;
        if (v > Max) Max = v;
    }

    public decimal? Get(string agg) => Count == 0 ? null : agg switch
    {
        "count" => Count,
        "avg" => Math.Round(Sum / Count, 4, MidpointRounding.AwayFromZero),
        "min" => Min,
        "max" => Max,
        _ => Sum
    };
}

/// One row group: a prefix of the row fields' values.
public class PivotNode
{
    public string Key { get; set; } = "";
    public string[] Path { get; set; } = [];
    public int Depth => Path.Length;
    public string Label => Path.Length == 0 ? L.T("Total") : Path[^1];
    public bool HasChildren { get; set; }
    /// Column key ("" = row total) → one accumulator per value.
    public Dictionary<string, Acc[]> Cells { get; } = new();
}

public class PivotResult
{
    public List<string> ColumnKeys { get; set; } = new();
    public bool ColumnsCut { get; set; }
    /// Depth-first, the grand total first (depth 0).
    public List<PivotNode> Nodes { get; set; } = new();
    public int RowCount { get; set; }
    public long Ms { get; set; }
}

public static class Analysis
{
    public const int MaxColumns = 60;
    public static (string Code, string Text)[] Aggs => L.Cached<(string Code, string Text)[]>(() => [("sum", L.T("Total")), ("count", L.T("Count")), ("avg", L.T("Average")), ("min", L.T("Minimum")), ("max", L.T("Maximum"))]);
    public static string AggText(string a) => Aggs.FirstOrDefault(x => x.Code == a).Text ?? a;
    const char Sep = '\u001f';

    /// Rows that match the filter zone.
    public static IEnumerable<object> Filtered(IEnumerable<object> rows, AnaSet set, IEnumerable<AnaFilter> filters)
    {
        foreach (var f in filters.Where(f => f.Values.Count > 0))
        {
            var field = set.F(f.Field);
            var allowed = f.Values.ToHashSet();
            rows = rows.Where(r => allowed.Contains(field.Text(r)));
        }
        return rows;
    }

    /// Drill-down filters (field → allowed values) on a typed list.
    public static List<T> Drill<T>(IEnumerable<T> rows, AnaSet set, Dictionary<string, List<string>> drill) where T : class =>
        Filtered(rows, set, drill.Select(kv => new AnaFilter { Field = kv.Key, Values = kv.Value })).Cast<T>().ToList();

    /// Group by the row fields (every prefix is a node) and the column fields; aggregate every value.
    public static PivotResult Pivot(IEnumerable<object> source, AnaSet set, AnaLayout layout)
    {
        var sw = Stopwatch.StartNew();
        var rowF = layout.Rows.Select(set.F).ToList();
        var colF = layout.Columns.Select(set.F).ToList();
        var values = layout.Values.Count > 0 ? layout.Values : [new AnaValue { Field = set.Fields[0].Name, Agg = "count" }];
        var valF = values.Select(v => set.F(v.Field)).ToList();
        var rows = Filtered(source, set, layout.Filters).ToList();

        // Columns: the most frequent keys when there are too many.
        string ColKey(object r) => string.Join(" / ", colF.Select(f => f.Text(r)));
        var colKeys = colF.Count == 0 ? [] : rows.GroupBy(ColKey).Select(g => (g.Key, N: g.Count())).ToList();
        var cut = colKeys.Count > MaxColumns;
        var keep = (cut ? colKeys.OrderByDescending(x => x.N).Take(MaxColumns) : colKeys).Select(x => x.Key).ToHashSet();

        var nodes = new Dictionary<string, PivotNode>();
        foreach (var r in rows)
        {
            var path = rowF.Select(f => f.Text(r)).ToArray();
            var col = colF.Count == 0 ? null : ColKey(r);
            if (col != null && !keep.Contains(col)) col = L.T("(other)");
            var nums = valF.Select(f => f.Number?.Invoke(r) ?? 0m).ToArray();
            for (var depth = 0; depth <= path.Length; depth++)
            {
                var key = string.Join(Sep, path.Take(depth));
                if (!nodes.TryGetValue(key, out var n))
                    nodes[key] = n = new PivotNode { Key = key, Path = path.Take(depth).ToArray(), HasChildren = depth < path.Length };
                AddTo(n, "", nums);
                if (col != null) AddTo(n, col, nums);
            }
        }
        if (!nodes.ContainsKey("")) nodes[""] = new PivotNode { HasChildren = false };

        // Depth-first order, children sorted by label.
        var children = nodes.Values.Where(n => n.Depth > 0).GroupBy(n => string.Join(Sep, n.Path.Take(n.Depth - 1)))
            .ToDictionary(g => g.Key, g => g.OrderBy(n => n.Label, StringComparer.Ordinal).ToList());
        var ordered = new List<PivotNode>();
        void Walk(PivotNode n)
        {
            ordered.Add(n);
            foreach (var c in children.GetValueOrDefault(n.Key) ?? []) Walk(c);
        }
        Walk(nodes[""]);

        var cols = keep.OrderBy(k => k, StringComparer.Ordinal).ToList();
        if (cut) cols.Add(L.T("(other)"));
        return new PivotResult { ColumnKeys = cols, ColumnsCut = cut, Nodes = ordered, RowCount = rows.Count, Ms = sw.ElapsedMilliseconds };

        void AddTo(PivotNode n, string col, decimal[] nums)
        {
            if (!n.Cells.TryGetValue(col, out var accs)) n.Cells[col] = accs = nums.Select(_ => new Acc()).ToArray();
            for (var i = 0; i < nums.Length; i++) accs[i].Add(nums[i]);
        }
    }

    /// The drill-down filters for one cell: the node's row values, the column's values and the filter zone.
    public static Dictionary<string, List<string>> CellFilters(AnaLayout layout, PivotNode node, string? colKey)
    {
        var d = layout.Filters.Where(f => f.Values.Count > 0).ToDictionary(f => f.Field, f => f.Values.ToList());
        for (var i = 0; i < node.Path.Length; i++) d[layout.Rows[i]] = [node.Path[i]];
        if (!string.IsNullOrEmpty(colKey) && L.Norm(colKey) != "(other)")
        {
            var parts = colKey.Split(" / ");
            for (var i = 0; i < layout.Columns.Count && i < parts.Length; i++) d[layout.Columns[i]] = [parts[i]];
        }
        return d;
    }

    // ---------- the four list pages ----------
    public static (string Page, string Name)[] Pages => L.Cached<(string Page, string Name)[]>(() => [("items", L.T("Item")), ("ile", L.T("Item ledger")), ("values", L.T("Value entries")), ("gl-entries", L.T("G/L entries"))]);

    static string Month(DateTime d) => d.ToString("yyyy-MM");
    static string YesNo(bool b) => b ? L.T("Yes") : L.T("No");
    static string Level(List<string> path, int i) => path.Count > i ? path[i] : L.T("(none)");

    public static AnaSet For(GlBook gl, string page) => page switch
    {
        "items" => ItemSet(gl),
        "ile" => IleSet(gl),
        "values" => ValueSet(gl),
        "gl-entries" => EntrySet(gl),
        _ => throw new ArgumentException(L.T("No such list: {0} (items / ile / values / gl-entries)", page))
    };

    /// The page's rows before any analysis filter (reversed pairs hidden unless Show reversed is on).
    public static IEnumerable<object> RowsOf(GlBook gl, string page, Dictionary<string, string>? filters)
    {
        var cancelled = gl.CancelledDocs();
        return page switch
        {
            "items" => ItemFilter.From(filters).Apply(gl),
            "ile" => gl.Iles.ScanAll().Where(e => gl.ShowReversed || !gl.Hidden(e, cancelled)),
            "values" => gl.Values.ScanAll().Where(v => gl.ShowReversed || !gl.Hidden(v, cancelled)),
            "gl-entries" => gl.Entries.ScanAll().Where(e => gl.ShowReversed || !gl.Hidden(e, cancelled)),
            _ => throw new ArgumentException(L.T("No such list: {0}", page))
        };
    }

    static Func<int, List<string>> CatPaths(GlBook gl)
    {
        var cache = new Dictionary<string, List<string>>();
        return itemId =>
        {
            var c = gl.M.ItemById(itemId)?.Category ?? "";
            if (!cache.TryGetValue(c, out var p)) cache[c] = p = c == "" ? [] : gl.M.CategoryPath(c);
            return p;
        };
    }

    static AnaSet ItemSet(GlBook gl)
    {
        var values = gl.ItemValues();
        var cats = CatPaths(gl);
        Item I(object o) => (Item)o;
        decimal Qty(object o) => gl.ItemQty(I(o).Id);
        return new AnaSet
        {
            Page = "items",
            Fields =
            [
                new(L.T("No."), o => I(o).No), new(L.T("Name"), o => I(o).Name),
                new(L.T("Item category"), o => I(o).Category ?? L.T("(none)")),
                new(L.T("Category level 1"), o => Level(cats(I(o).Id), 0)), new(L.T("Category level 2"), o => Level(cats(I(o).Id), 1)), new(L.T("Category level 3"), o => Level(cats(I(o).Id), 2)),
                new(L.T("Type"), o => I(o).Type.Text()), new(L.T("Costing method"), o => I(o).Costing.Text()),
                new(L.T("Gen. product posting group"), o => I(o).GenProd), new(L.T("Inventory posting group"), o => I(o).InvGroup == "" ? L.T("(empty)") : I(o).InvGroup),
                new(L.T("Sales tax"), o => gl.M.TaxLabels(I(o).SalesTaxIds)), new(L.T("Base unit of measure"), o => I(o).Unit), new(L.T("Tracking code"), o => I(o).Tracking.Text()),
                new(L.T("Blocked"), o => ItemFilter.BlockText(I(o))), new(L.T("In stock"), o => YesNo(Qty(o) > 0)),
                new(L.T("Stock quantity"), o => Qty(o).ToString("0.###"), Qty),
                new(L.T("Stock value"), o => values.GetValueOrDefault(I(o).Id).ToString("N2"), o => values.GetValueOrDefault(I(o).Id)),
                new(L.T("Unit price"), o => I(o).UnitPrice.ToString("N2"), o => I(o).UnitPrice),
                new(L.T("Unit cost"), o => gl.UnitCost(I(o)).ToString("N2"), o => gl.UnitCost(I(o))),
            ]
        };
    }

    static AnaSet IleSet(GlBook gl)
    {
        // Looked up for each row only when used (total cost by entry, document kind by document), without reading all value entries / documents.
        var costOf = new Dictionary<int, decimal>();
        decimal Cost(int ileNo) { if (!costOf.TryGetValue(ileNo, out var c)) costOf[ileNo] = c = gl.Values.OfIle(ileNo).Sum(v => v.Amount); return c; }
        var kindOf = new Dictionary<int, string?>();
        string? KindText(int docId) { if (!kindOf.TryGetValue(docId, out var k)) kindOf[docId] = k = gl.Docs.ById(docId)?.Kind.Text(); return k; }
        var cats = CatPaths(gl);
        Ile E(object o) => (Ile)o;
        return new AnaSet
        {
            Page = "ile",
            Fields =
            [
                new(L.T("Posting date"), o => E(o).Date.ToString("yyyy-MM-dd")), new(L.T("Year"), o => E(o).Date.Year.ToString()), new(L.T("Month"), o => Month(E(o).Date)),
                new(L.T("Document"), o => E(o).DocNo), new(L.T("Document type"), o => KindText(E(o).DocId) ?? L.T("(none)")),
                new(L.T("Item"), o => gl.M.ItemById(E(o).ItemId)?.Name ?? ""),
                new(L.T("Item category"), o => gl.M.ItemById(E(o).ItemId)?.Category ?? L.T("(none)")), new(L.T("Category level 1"), o => Level(cats(E(o).ItemId), 0)),
                new(L.T("Warehouse"), o => gl.M.LocName(E(o).LocationId)), new(L.T("Inbound/outbound"), o => E(o).Qty > 0 ? L.T("Inbound") : L.T("Outbound")),
                new(L.T("Lot no."), o => E(o).LotNo ?? L.T("(none)")), new(L.T("Serial no."), o => E(o).SerialNo ?? L.T("(none)")),
                new(L.T("Inventory account"), o => gl.M.AccLabel(E(o).InvAccountId)), new(L.T("Source code"), o => E(o).SourceCode),
                new(L.T("Quantity"), o => E(o).Qty.ToString("0.###"), o => E(o).Qty),
                new(L.T("Cost amount"), o => Cost(E(o).No).ToString("N2"), o => Cost(E(o).No)),
            ]
        };
    }

    static AnaSet ValueSet(GlBook gl)
    {
        var cats = CatPaths(gl);
        ValueEntry V(object o) => (ValueEntry)o;
        return new AnaSet
        {
            Page = "values",
            Fields =
            [
                new(L.T("Posting date"), o => V(o).Date.ToString("yyyy-MM-dd")), new(L.T("Year"), o => V(o).Date.Year.ToString()), new(L.T("Month"), o => Month(V(o).Date)),
                new(L.T("Cost month"), o => Month(V(o).ValuationDate)), new(L.T("Document"), o => V(o).DocNo),
                new(L.T("Item"), o => gl.M.ItemById(V(o).ItemId)?.Name ?? ""),
                new(L.T("Item category"), o => gl.M.ItemById(V(o).ItemId)?.Category ?? L.T("(none)")), new(L.T("Category level 1"), o => Level(cats(V(o).ItemId), 0)),
                new(L.T("Inventory account"), o => gl.M.AccLabel(V(o).InvAccountId)),
                new(L.T("Offset account"), o => V(o).OffsetAccountId == 0 ? L.T("(on document)") : gl.M.AccLabel(V(o).OffsetAccountId)),
                new(L.T("Entry type"), o => V(o).EntryType.Text()),
                new(L.T("Source code"), o => V(o).SourceCode), new(L.T("Adjustment"), o => YesNo(V(o).IsAdjustment)),
                new(L.T("Amount"), o => V(o).Amount.ToString("N2"), o => V(o).Amount),
            ]
        };
    }

    static AnaSet EntrySet(GlBook gl)
    {
        GlEntry E(object o) => (GlEntry)o;
        return new AnaSet
        {
            Page = "gl-entries",
            Fields =
            [
                new(L.T("Posting date"), o => E(o).Date.ToString("yyyy-MM-dd")), new(L.T("Year"), o => E(o).Date.Year.ToString()), new(L.T("Month"), o => Month(E(o).Date)),
                new(L.T("Account"), o => gl.M.AccLabel(E(o).AccountId)),
                new(L.T("Top-level account"), o => (gl.M.Acc(E(o).AccountId)?.Code ?? "").Length >= 4 ? gl.M.Acc(E(o).AccountId)!.Code[..4] : gl.M.Acc(E(o).AccountId)?.Code ?? ""),
                new(L.T("Document"), o => E(o).DocNo), new(L.T("Department"), o => E(o).Dept ?? L.T("(empty)")), new(L.T("Project"), o => E(o).Project ?? L.T("(empty)")),
                new(L.T("Customer/vendor"), o => gl.M.ContactById(E(o).ContactId)?.Name ?? L.T("(none)")),
                new(L.T("Source code"), o => E(o).SourceCode), new(L.T("Reason code"), o => E(o).ReasonCode ?? L.T("(empty)")),
                new(L.T("Correction"), o => YesNo(E(o).Correction)), new(L.T("Closing"), o => YesNo(E(o).Closing)),
                new(L.T("Debit"), o => E(o).Debit.ToString("N2"), o => E(o).Debit),
                new(L.T("Credit"), o => E(o).Credit.ToString("N2"), o => E(o).Credit),
                new(L.T("Net amount"), o => (E(o).Debit - E(o).Credit).ToString("N2"), o => E(o).Debit - E(o).Credit),
            ]
        };
    }
}

public record ViewReq(string? Page, string Name, Dictionary<string, string>? Filters);
public record AnalysisReq(string Page, Dictionary<string, string>? Filters = null, AnaLayout? Layout = null, string? Saved = null);
public record SaveAnalysisReq(string Page, string Name, AnaLayout Layout);

/// The item list's filters (search box, category tree, filter pane), as one object that saved views store.
public class ItemFilter
{
    public string? Search { get; set; }
    public string? Category { get; set; }
    public string? Type { get; set; }
    /// any / none / blocked / sales / purchase
    public string? Blocked { get; set; }
    public bool? HasStock { get; set; }
    public string? Costing { get; set; }
    public string? GenProd { get; set; }
    public string? InvGroup { get; set; }
    public string? Tax { get; set; }

    public static string BlockText(Item i) =>
        i.Blocked ? L.T("Blocked") : i.SalesBlocked && i.PurchaseBlocked ? L.T("Sales and purchases blocked") : i.SalesBlocked ? L.T("Sales blocked") : i.PurchaseBlocked ? L.T("Purchases blocked") : L.T("No");

    public static ItemFilter From(Dictionary<string, string>? d)
    {
        string? G(string k) => d != null && d.TryGetValue(k, out var v) && !string.IsNullOrWhiteSpace(v) ? v : null;
        return new ItemFilter
        {
            Search = G("search"), Category = G("category"), Type = G("type"), Blocked = G("blocked"),
            HasStock = G("hasStock") is { } h ? L.Norm(h) is "true" or "Yes" : null,
            Costing = G("costing"), GenProd = G("genProd"), InvGroup = G("invGroup"), Tax = G("tax") ?? G("vatProd")
        };
    }

    public Dictionary<string, string> ToDict()
    {
        var d = new Dictionary<string, string>();
        void S(string k, string? v) { if (!string.IsNullOrWhiteSpace(v)) d[k] = v; }
        S("search", Search); S("category", Category); S("type", Type); S("blocked", Blocked);
        S("hasStock", HasStock?.ToString().ToLowerInvariant()); S("costing", Costing); S("genProd", GenProd); S("invGroup", InvGroup); S("tax", Tax);
        return d;
    }

    public bool IsEmpty => ToDict().Count == 0;

    static bool Is(string? filter, string value) => filter == null || filter == value;

    /// Category filter value for items that have no category.
    public static string NoCategory => L.T("(none)");

    public List<Item> Apply(GlBook gl)
    {
        var none = Category == NoCategory;
        var cats = Category == null || none ? null : gl.M.CategoryAndBelow(Category);
        var s = Search?.Trim();
        // The database first filters out what it can (it only ever gives more, never less), and below everything is still checked in memory against all conditions: the result is the same as filtering the whole table, but a large book does not read unrelated items.
        var candidates = gl.M.Items.Candidates(new Ledgerline.Domain.Tables.ItemPrefilter(s, cats?.ToArray(), none,
            Type == null ? null : Enum.GetValues<ItemType>().Where(t => L.Same(t.Text(), Type)).ToArray(),
            Costing == null ? null : Enum.GetValues<CostingMethod>().Where(t => L.Same(t.Text(), Costing)).ToArray(),
            Blocked, GenProd, InvGroup));
        return candidates.Where(i =>
            (string.IsNullOrEmpty(s) || i.No.Contains(s, StringComparison.OrdinalIgnoreCase) || i.Name.Contains(s, StringComparison.OrdinalIgnoreCase) || (i.Barcode != "" && i.Barcode == s)) &&
            (none ? i.Category == null : cats == null || (i.Category != null && cats.Contains(i.Category))) &&
            (Type == null || L.Same(i.Type.Text(), Type)) &&
            (Blocked == null || Blocked switch
            {
                "any" => i.Blocked || i.SalesBlocked || i.PurchaseBlocked,
                "none" => !(i.Blocked || i.SalesBlocked || i.PurchaseBlocked),
                "blocked" => i.Blocked, "sales" => i.SalesBlocked, "purchase" => i.PurchaseBlocked,
                _ => true
            }) &&
            (HasStock == null || (gl.ItemQty(i.Id) > 0) == HasStock) &&
            (Costing == null || L.Same(i.Costing.Text(), Costing)) &&
            Is(GenProd, i.GenProd) && Is(InvGroup, i.InvGroup) && (Tax == null || i.SalesTaxIds.Concat(i.PurchaseTaxIds).Any(id => gl.M.Tax(id)?.Code == Tax))).ToList();
    }

    /// Built-in views of the item list (BC: All plus a few predefined ones).
    public static (string Name, Dictionary<string, string> Filters)[] Predefined => L.Cached<(string Name, Dictionary<string, string> Filters)[]>(() => [
        (L.T("All"), new()), (L.T("In stock"), new() { ["hasStock"] = "true" }), (L.T("Is blocked"), new() { ["blocked"] = "any" }), (L.T("Service"), new() { ["type"] = L.T("Service") }),
    ]);
}

public partial class GlBook
{
    public List<SavedView> Views { get; } = new();
    /// Columns the user picked per list page (LedgerGrid's column chooser).
    public Dictionary<string, List<string>> ColumnPrefs { get; } = new();
    public List<SavedAnalysis> Analyses { get; } = new();

    public SavedView SaveView(string page, string name, Dictionary<string, string> filters)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException(L.T("A view needs a name"));
        if (ItemFilter.Predefined.Any(p => p.Name == name)) throw new ArgumentException(L.T("\"{0}\" is a preset view; use another name", name));
        Views.RemoveAll(v => v.Page == page && v.Name == name);
        var v = new SavedView { Page = page, Name = name.Trim(), Filters = new(filters) };
        Views.Add(v);
        return v;
    }

    public SavedAnalysis SaveAnalysis(string page, string name, AnaLayout layout)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException(L.T("An analysis needs a name"));
        Analysis.For(this, page); // unknown page → error
        Analyses.RemoveAll(a => a.Page == page && a.Name == name);
        var a = new SavedAnalysis
        {
            Page = page, Name = name.Trim(),
            Layout = new AnaLayout
            {
                Rows = layout.Rows.ToList(), Columns = layout.Columns.ToList(),
                Values = layout.Values.Select(v => new AnaValue { Field = v.Field, Agg = v.Agg }).ToList(),
                Filters = layout.Filters.Select(f => new AnaFilter { Field = f.Field, Values = f.Values.ToList() }).ToList()
            }
        };
        Analyses.Add(a);
        return a;
    }
}
