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
    public AnaField F(string name) => Fields.FirstOrDefault(f => f.Name == name) ?? throw new ArgumentException($"{Page} 没有字段：{name}");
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

/// What sits in the four drop zones: 行 / 列 / 值 / 筛选.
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
    public string Label => Path.Length == 0 ? "合计" : Path[^1];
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
    public static readonly (string Code, string Text)[] Aggs = [("sum", "合计"), ("count", "计数"), ("avg", "平均"), ("min", "最小"), ("max", "最大")];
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
            if (col != null && !keep.Contains(col)) col = "（其他）";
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
        if (cut) cols.Add("（其他）");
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
        if (!string.IsNullOrEmpty(colKey) && colKey != "（其他）")
        {
            var parts = colKey.Split(" / ");
            for (var i = 0; i < layout.Columns.Count && i < parts.Length; i++) d[layout.Columns[i]] = [parts[i]];
        }
        return d;
    }

    // ---------- the four list pages ----------
    public static readonly (string Page, string Name)[] Pages = [("items", "商品"), ("ile", "商品分类账"), ("values", "价值分录"), ("gl-entries", "总账分录")];

    static string Month(DateTime d) => d.ToString("yyyy-MM");
    static string YesNo(bool b) => b ? "是" : "否";
    static string Level(List<string> path, int i) => path.Count > i ? path[i] : "（无）";

    public static AnaSet For(GlBook gl, string page) => page switch
    {
        "items" => ItemSet(gl),
        "ile" => IleSet(gl),
        "values" => ValueSet(gl),
        "gl-entries" => EntrySet(gl),
        _ => throw new ArgumentException($"没有这个列表：{page}（items / ile / values / gl-entries）")
    };

    /// The page's rows before any analysis filter (reversed pairs hidden unless 显示已冲销 is on).
    public static IEnumerable<object> RowsOf(GlBook gl, string page, Dictionary<string, string>? filters)
    {
        var cancelled = gl.CancelledDocs();
        return page switch
        {
            "items" => ItemFilter.From(filters).Apply(gl),
            "ile" => gl.Iles.ScanAll().Where(e => gl.ShowReversed || !gl.Hidden(e, cancelled)),
            "values" => gl.Values.ScanAll().Where(v => gl.ShowReversed || !gl.Hidden(v, cancelled)),
            "gl-entries" => gl.Entries.ScanAll().Where(e => gl.ShowReversed || !gl.Hidden(e, cancelled)),
            _ => throw new ArgumentException($"没有这个列表：{page}")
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
                new("编号", o => I(o).No), new("名称", o => I(o).Name),
                new("商品类别", o => I(o).Category ?? "（无）"),
                new("一级类别", o => Level(cats(I(o).Id), 0)), new("二级类别", o => Level(cats(I(o).Id), 1)), new("三级类别", o => Level(cats(I(o).Id), 2)),
                new("类型", o => I(o).Type.Text()), new("计价方法", o => I(o).Costing.Text()),
                new("一般产品过账组", o => I(o).GenProd), new("存货过账组", o => I(o).InvGroup == "" ? "（空）" : I(o).InvGroup),
                new("销售税种", o => gl.M.TaxLabels(I(o).SalesTaxIds)), new("基本计量单位", o => I(o).Unit), new("追踪代码", o => I(o).Tracking.Text()),
                new("冻结", o => ItemFilter.BlockText(I(o))), new("有库存", o => YesNo(Qty(o) > 0)),
                new("库存数量", o => Qty(o).ToString("0.###"), Qty),
                new("库存价值", o => values.GetValueOrDefault(I(o).Id).ToString("N2"), o => values.GetValueOrDefault(I(o).Id)),
                new("单价", o => I(o).UnitPrice.ToString("N2"), o => I(o).UnitPrice),
                new("单位成本", o => gl.UnitCost(I(o)).ToString("N2"), o => gl.UnitCost(I(o))),
            ]
        };
    }

    static AnaSet IleSet(GlBook gl)
    {
        // 每行用到才查（成本合计按分录、单据种类按单据），不把全部价值分录 / 单据读进来。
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
                new("过账日期", o => E(o).Date.ToString("yyyy-MM-dd")), new("年", o => E(o).Date.Year.ToString()), new("月份", o => Month(E(o).Date)),
                new("单据", o => E(o).DocNo), new("单据类型", o => KindText(E(o).DocId) ?? "（无）"),
                new("商品", o => gl.M.ItemById(E(o).ItemId)?.Name ?? ""),
                new("商品类别", o => gl.M.ItemById(E(o).ItemId)?.Category ?? "（无）"), new("一级类别", o => Level(cats(E(o).ItemId), 0)),
                new("仓库", o => gl.M.LocName(E(o).LocationId)), new("入库/出库", o => E(o).Qty > 0 ? "入库" : "出库"),
                new("批号", o => E(o).LotNo ?? "（无）"), new("序列号", o => E(o).SerialNo ?? "（无）"),
                new("存货科目", o => gl.M.AccLabel(E(o).InvAccountId)), new("来源代码", o => E(o).SourceCode),
                new("数量", o => E(o).Qty.ToString("0.###"), o => E(o).Qty),
                new("成本金额", o => Cost(E(o).No).ToString("N2"), o => Cost(E(o).No)),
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
                new("过账日期", o => V(o).Date.ToString("yyyy-MM-dd")), new("年", o => V(o).Date.Year.ToString()), new("月份", o => Month(V(o).Date)),
                new("成本月份", o => Month(V(o).ValuationDate)), new("单据", o => V(o).DocNo),
                new("商品", o => gl.M.ItemById(V(o).ItemId)?.Name ?? ""),
                new("商品类别", o => gl.M.ItemById(V(o).ItemId)?.Category ?? "（无）"), new("一级类别", o => Level(cats(V(o).ItemId), 0)),
                new("存货科目", o => gl.M.AccLabel(V(o).InvAccountId)),
                new("对方科目", o => V(o).OffsetAccountId == 0 ? "（单据上）" : gl.M.AccLabel(V(o).OffsetAccountId)),
                new("分录类型", o => V(o).EntryType.Text()),
                new("来源代码", o => V(o).SourceCode), new("调整", o => YesNo(V(o).IsAdjustment)),
                new("金额", o => V(o).Amount.ToString("N2"), o => V(o).Amount),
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
                new("过账日期", o => E(o).Date.ToString("yyyy-MM-dd")), new("年", o => E(o).Date.Year.ToString()), new("月份", o => Month(E(o).Date)),
                new("科目", o => gl.M.AccLabel(E(o).AccountId)),
                new("一级科目", o => (gl.M.Acc(E(o).AccountId)?.Code ?? "").Length >= 4 ? gl.M.Acc(E(o).AccountId)!.Code[..4] : gl.M.Acc(E(o).AccountId)?.Code ?? ""),
                new("单据", o => E(o).DocNo), new("部门", o => E(o).Dept ?? "（空）"), new("项目", o => E(o).Project ?? "（空）"),
                new("往来方", o => gl.M.ContactById(E(o).ContactId)?.Name ?? "（无）"),
                new("来源代码", o => E(o).SourceCode), new("原因代码", o => E(o).ReasonCode ?? "（空）"),
                new("更正", o => YesNo(E(o).Correction)), new("结转", o => YesNo(E(o).Closing)),
                new("借方", o => E(o).Debit.ToString("N2"), o => E(o).Debit),
                new("贷方", o => E(o).Credit.ToString("N2"), o => E(o).Credit),
                new("净额", o => (E(o).Debit - E(o).Credit).ToString("N2"), o => E(o).Debit - E(o).Credit),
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
        i.Blocked ? "冻结" : i.SalesBlocked && i.PurchaseBlocked ? "销售、采购冻结" : i.SalesBlocked ? "销售冻结" : i.PurchaseBlocked ? "采购冻结" : "否";

    public static ItemFilter From(Dictionary<string, string>? d)
    {
        string? G(string k) => d != null && d.TryGetValue(k, out var v) && !string.IsNullOrWhiteSpace(v) ? v : null;
        return new ItemFilter
        {
            Search = G("search"), Category = G("category"), Type = G("type"), Blocked = G("blocked"),
            HasStock = G("hasStock") is { } h ? h is "true" or "是" : null,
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
    public const string NoCategory = "（无）";

    public List<Item> Apply(GlBook gl)
    {
        var none = Category == NoCategory;
        var cats = Category == null || none ? null : gl.M.CategoryAndBelow(Category);
        var s = Search?.Trim();
        // 数据库先筛掉能筛的条件（只多不少），下面照旧在内存里按全部条件过一遍：结果和整表过滤一样，但大账套不读不相干的商品。
        var candidates = gl.M.Items.Candidates(new Ledgerline.Domain.Tables.ItemPrefilter(s, cats?.ToArray(), none,
            Type == null ? null : Enum.GetValues<ItemType>().Where(t => t.Text() == Type).ToArray(),
            Costing == null ? null : Enum.GetValues<CostingMethod>().Where(t => t.Text() == Costing).ToArray(),
            Blocked, GenProd, InvGroup));
        return candidates.Where(i =>
            (string.IsNullOrEmpty(s) || i.No.Contains(s, StringComparison.OrdinalIgnoreCase) || i.Name.Contains(s, StringComparison.OrdinalIgnoreCase) || (i.Barcode != "" && i.Barcode == s)) &&
            (none ? i.Category == null : cats == null || (i.Category != null && cats.Contains(i.Category))) &&
            (Type == null || i.Type.Text() == Type) &&
            (Blocked == null || Blocked switch
            {
                "any" => i.Blocked || i.SalesBlocked || i.PurchaseBlocked,
                "none" => !(i.Blocked || i.SalesBlocked || i.PurchaseBlocked),
                "blocked" => i.Blocked, "sales" => i.SalesBlocked, "purchase" => i.PurchaseBlocked,
                _ => true
            }) &&
            (HasStock == null || (gl.ItemQty(i.Id) > 0) == HasStock) &&
            (Costing == null || i.Costing.Text() == Costing) &&
            Is(GenProd, i.GenProd) && Is(InvGroup, i.InvGroup) && (Tax == null || i.SalesTaxIds.Concat(i.PurchaseTaxIds).Any(id => gl.M.Tax(id)?.Code == Tax))).ToList();
    }

    /// Built-in views of the item list (BC: 全部 plus a few predefined ones).
    public static readonly (string Name, Dictionary<string, string> Filters)[] Predefined =
    [
        ("全部", new()), ("有库存", new() { ["hasStock"] = "true" }), ("已冻结", new() { ["blocked"] = "any" }), ("服务", new() { ["type"] = "服务" }),
    ];
}

public partial class GlBook
{
    public List<SavedView> Views { get; } = new();
    /// Columns the user picked per list page (LedgerGrid's column chooser).
    public Dictionary<string, List<string>> ColumnPrefs { get; } = new();
    public List<SavedAnalysis> Analyses { get; } = new();

    public SavedView SaveView(string page, string name, Dictionary<string, string> filters)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("视图要有名称");
        if (ItemFilter.Predefined.Any(p => p.Name == name)) throw new ArgumentException($"「{name}」是预设视图，换个名字");
        Views.RemoveAll(v => v.Page == page && v.Name == name);
        var v = new SavedView { Page = page, Name = name.Trim(), Filters = new(filters) };
        Views.Add(v);
        return v;
    }

    public SavedAnalysis SaveAnalysis(string page, string name, AnaLayout layout)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("分析要有名称");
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
