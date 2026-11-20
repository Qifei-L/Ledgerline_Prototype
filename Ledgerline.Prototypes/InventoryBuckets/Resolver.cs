namespace Ledgerline.Prototypes.InventoryBuckets;

/// Items store their own four buckets, with a dated history kept by bucket change documents.
/// Buckets keep dated versions of their settings the same way. Every document resolves by its own date.
public partial class Book
{
    // ---------- conditions (bulk assign, pre-fill rules) ----------
    public bool Has(Item item, int nodeId, bool includeSub)
    {
        var n = Node(nodeId);
        var g = n == null ? null : Group(n.GroupId);
        if (g == null) return false;
        IEnumerable<int> mine = g.MultiSelect ? item.MultiTags
            : item.SingleTags.TryGetValue(g.Id, out var x) ? [x] : [];
        return mine.Any(id => id == nodeId || (includeSub && Ancestors(id).Any(a => a.Id == nodeId)));
    }

    public bool Matches(Item item, List<Cond> conds) =>
        conds.Count > 0 && conds.All(c => c.NodeId != 0 && Has(item, c.NodeId, c.IncludeSub) != c.Negate);

    public string CondText(Cond c)
    {
        var n = Node(c.NodeId);
        if (n == null) return "（未选）";
        var sub = c.IncludeSub && Children(n.Id).Any() ? "（含下级）" : "";
        return $"{Group(n.GroupId)?.Name} {(c.Negate ? "不是" : "是")} {n.Name}{sub}";
    }

    public string CondsText(List<Cond> conds) =>
        conds.Count == 0 ? "（没有条件）" : string.Join(" 且 ", conds.Select(CondText));

    public List<(int Id, string Name)> AllNodeOptions() =>
        Groups.SelectMany(g => Flatten(g.Id).Select(x => (x.Node.Id, $"{g.Name}：{new string('　', x.Depth)}{x.Node.Name}"))).ToList();

    /// Pre-fill a new item's starting buckets: first matching rule of each kind wins; none = left empty.
    public void Prefill(Item item, IEnumerable<BucketKind> kinds)
    {
        foreach (var k in kinds)
        {
            var rule = PrefillRule(item, k);
            if (rule != null) item.Buckets[k] = rule.BucketId;
            else item.Buckets.Remove(k);
        }
    }

    public AssignRule? PrefillRule(Item item, BucketKind k) =>
        Rules.FirstOrDefault(r => r.Kind == k && Matches(item, r.Conditions));

    // ---------- dated history ----------
    IEnumerable<Doc> ChangesBefore(At at) => Docs.Where(d => d.Kind == DocKind.BucketChange && d.At.Before(at))
        .OrderBy(d => d.Date).ThenBy(d => d.Seq);

    /// Which bucket of this kind the item uses at this point.
    public int BucketIdAt(Item item, BucketKind k, At at)
    {
        var id = item.Buckets.GetValueOrDefault(k);
        foreach (var d in ChangesBefore(at))
            if (!d.IsSettingChange && d.ChangeKind == k && d.Lines.Any(l => l.ItemId == item.Id)) id = d.TargetBucketId;
        return id;
    }

    /// The bucket's settings (name, defaults, cells) in force at this point.
    public Bucket? VersionAt(int bucketId, At at)
    {
        var v = BucketById(bucketId);
        if (v == null) return null;
        foreach (var d in ChangesBefore(at))
            if (d.Versions.FirstOrDefault(x => x.Id == bucketId) is { } snap) v = snap;
        return v;
    }

    public Bucket? ItemBucket(Item item, BucketKind k, At at) => VersionAt(BucketIdAt(item, k, at), at);
    /// Current = after every change document, including future-dated ones.
    public Bucket? ItemBucket(Item item, BucketKind k) => ItemBucket(item, k, At.Max);
    public Bucket? Current(int bucketId) => VersionAt(bucketId, At.Max);

    /// A bucket is "used" once any item starts in it or moves into it; then its settings change only by document.
    public bool BucketUsed(int bucketId) =>
        Items.Any(i => i.Buckets.ContainsValue(bucketId)) ||
        Docs.Any(d => d.Kind == DocKind.BucketChange && (d.TargetBucketId == bucketId || d.Versions.Any(v => v.Id == bucketId)));

    // ---------- cells ----------
    static string Mark(BucketKind k) => k switch
    {
        BucketKind.Costing => "①", BucketKind.ItemPosting => "②", BucketKind.InventoryPosting => "③", _ => "④"
    };

    /// Cell of a bucket version: the column's value if set, else the row default.
    public Cell CellOf(Bucket? b, int key, Func<BucketRow, int> row, Func<Bucket, int> def, string what = "")
    {
        if (b == null) return new(0, "（没有桶）");
        var r = key == 0 ? null : b.Rows.FirstOrDefault(x => x.KeyId == key);
        var rv = r == null ? 0 : row(r);
        return rv != 0
            ? new(rv, $"{Mark(b.Kind)} {b.Name} / {KeyName(b.Kind, key)}{what}")
            : new(def(b), $"{Mark(b.Kind)} {b.Name} / 默认{what}");
    }

    public Cell Sales(Item i, int bpg, At at) => CellOf(ItemBucket(i, BucketKind.ItemPosting, at), bpg, r => r.SalesAccountId, b => b.SalesAccountId, "·销售");
    public Cell Cogs(Item i, int bpg, At at) => CellOf(ItemBucket(i, BucketKind.ItemPosting, at), bpg, r => r.CogsAccountId, b => b.CogsAccountId, "·成本");
    public Cell Adjustment(Item i, int bpg, At at) => CellOf(ItemBucket(i, BucketKind.ItemPosting, at), bpg, r => r.AdjustmentAccountId, b => b.AdjustmentAccountId, "·调整");
    public Cell Inventory(Item i, int loc, At at) => CellOf(ItemBucket(i, BucketKind.InventoryPosting, at), loc, r => r.InventoryAccountId, b => b.InventoryAccountId);
    public Cell InventoryOf(Bucket? b, int loc) => CellOf(b, loc, r => r.InventoryAccountId, x => x.InventoryAccountId);
    public Cell TaxCell(Item i, int btg, At at) => CellOf(ItemBucket(i, BucketKind.Tax, at), btg, r => r.TaxCodeId, b => b.TaxCodeId);

    // Current-value shortcuts for screens.
    public int SalesAccount(Item i, int bpg) => Sales(i, bpg, At.Max).Id;
    public int CogsAccount(Item i, int bpg) => Cogs(i, bpg, At.Max).Id;
    public int InventoryAccount(Item i, int loc) => Inventory(i, loc, At.Max).Id;
    public int DefaultTaxCode(Item i, Contact? c) => TaxCell(i, c?.BusinessTaxGroupId ?? 0, At.Max).Id;
    public int DefaultTaxCode(Item i, Contact? c, At at) => TaxCell(i, c?.BusinessTaxGroupId ?? 0, at).Id;

    public string RowText(Item item, BucketKind k, int key)
    {
        var b = ItemBucket(item, k);
        return b == null ? "" : key != 0 && b.Rows.Any(r => r.KeyId == key) ? KeyName(k, key) : "默认";
    }

    /// Problems for one item: any of its four buckets missing.
    public List<string> ItemProblems(Item item) =>
        !InventoryEnabled ? [] : Enum.GetValues<BucketKind>().Where(k => ItemBucket(item, k) == null).Select(k => $"{item.Name}：{k.Text()}没选").ToList();

    public string KeySetting(Bucket b) => b.Kind switch
    {
        BucketKind.Costing => b.Method.Text(),
        BucketKind.ItemPosting => $"{AccLabel(b.SalesAccountId)} / {AccLabel(b.CogsAccountId)}",
        BucketKind.InventoryPosting => AccLabel(b.InventoryAccountId),
        BucketKind.Tax => TaxLabel(b.TaxCodeId),
        _ => ""
    };

    public string? BucketDeleteBlocker(Bucket b)
    {
        if (BucketUsed(b.Id)) return "有商品用过它";
        if (Rules.Any(r => r.BucketId == b.Id)) return "分配规则在用";
        return null;
    }
}
