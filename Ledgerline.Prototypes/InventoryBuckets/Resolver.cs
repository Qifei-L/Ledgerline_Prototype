namespace Ledgerline.Prototypes.InventoryBuckets;

public record Overlap(Item Item, List<Bucket> Buckets);
public record Coverage(List<Item> Gaps, List<Overlap> Overlaps)
{
    public bool Ok => Gaps.Count == 0 && Overlaps.Count == 0;
}

/// Filter buckets: per kind, each item must match exactly one bucket.
/// Inside the matched bucket, a matching row wins, else the bucket's own defaults.
public partial class Book
{
    // ---------- filters ----------
    /// Item has node N (or a node under N when includeSub), in N's tag group.
    public bool Has(Item item, int nodeId, bool includeSub)
    {
        var n = Node(nodeId);
        var g = n == null ? null : Group(n.GroupId);
        if (g == null) return false;
        IEnumerable<int> mine = g.MultiSelect ? item.MultiTags
            : item.SingleTags.TryGetValue(g.Id, out var x) ? [x] : [];
        return mine.Any(id => id == nodeId || (includeSub && Ancestors(id).Any(a => a.Id == nodeId)));
    }

    public bool Matches(Item item, Bucket b) =>
        b.Conditions.Count > 0 && b.Conditions.All(c => Has(item, c.NodeId, c.IncludeSub) != c.Negate);

    public string CondText(Cond c)
    {
        var n = Node(c.NodeId);
        if (n == null) return "（未选）";
        var sub = c.IncludeSub && Children(n.Id).Any() ? "（含下级）" : "";
        return $"{Group(n.GroupId)?.Name} {(c.Negate ? "不是" : "是")} {n.Name}{sub}";
    }

    public string FilterText(Bucket b) =>
        b.Conditions.Count == 0 ? "（没有条件）" : string.Join(" 且 ", b.Conditions.Select(CondText));

    /// Every node of every tag group, for the condition builder.
    public List<(int Id, string Name)> AllNodeOptions() =>
        Groups.SelectMany(g => Flatten(g.Id).Select(x => (x.Node.Id, $"{g.Name}：{new string('　', x.Depth)}{x.Node.Name}"))).ToList();

    public List<Bucket> MatchingBuckets(Item item, BucketKind kind, IEnumerable<Bucket>? set = null) =>
        (set ?? Buckets).Where(b => b.Kind == kind && Matches(item, b)).ToList();

    /// Gaps and overlaps for one kind, if the buckets of that kind were exactly `set`.
    public Coverage Check(BucketKind kind, IEnumerable<Bucket> set)
    {
        var list = set.Where(b => b.Kind == kind).ToList();
        var gaps = new List<Item>();
        var overlaps = new List<Overlap>();
        foreach (var item in Items)
        {
            var m = list.Where(b => Matches(item, b)).ToList();
            if (m.Count == 0) gaps.Add(item);
            else if (m.Count > 1) overlaps.Add(new(item, m));
        }
        return new(gaps, overlaps);
    }

    /// Problems for one item (draft), per kind: "② 商品过账组：没有筛选器选中" etc.
    public List<string> ItemProblems(Item item)
    {
        var list = new List<string>();
        if (!InventoryEnabled) return list;
        foreach (var k in Enum.GetValues<BucketKind>())
        {
            var m = MatchingBuckets(item, k);
            if (m.Count == 0) list.Add($"{k.Text()}：没有筛选器选中");
            else if (m.Count > 1) list.Add($"{k.Text()}：同时被 {string.Join("、", m.Select(b => b.Name))} 选中");
        }
        return list;
    }

    // ---------- resolution ----------
    public BucketResolution Resolve(Item item, BucketKind kind, int keyId)
    {
        var m = MatchingBuckets(item, kind);
        if (m.Count != 1) return new(null, m, null, "");
        var b = m[0];
        var row = keyId == 0 ? null : b.Rows.FirstOrDefault(r => r.KeyId == keyId);
        var rowText = kind == BucketKind.Costing ? "" : row != null ? KeyName(kind, keyId) : "默认";
        return new(b, m, row, rowText);
    }

    static int Pick(int rowValue, int bucketValue) => rowValue != 0 ? rowValue : bucketValue;

    int Field(Item item, BucketKind kind, int key, Func<BucketRow, int> row, Func<Bucket, int> bucket)
    {
        var r = Resolve(item, kind, key);
        return r.Bucket == null ? 0 : Pick(r.Row == null ? 0 : row(r.Row), bucket(r.Bucket));
    }

    public CostingMethod Costing(Item item) => Resolve(item, BucketKind.Costing, 0).Bucket?.Method ?? CostingMethod.None;
    public int SalesAccount(Item i, int bpg) => Field(i, BucketKind.ItemPosting, bpg, r => r.SalesAccountId, b => b.SalesAccountId);
    public int CogsAccount(Item i, int bpg) => Field(i, BucketKind.ItemPosting, bpg, r => r.CogsAccountId, b => b.CogsAccountId);
    public int PurchaseAccount(Item i, int bpg) => Field(i, BucketKind.ItemPosting, bpg, r => r.PurchaseAccountId, b => b.PurchaseAccountId);
    public int AdjustmentAccount(Item i, int bpg) => Field(i, BucketKind.ItemPosting, bpg, r => r.AdjustmentAccountId, b => b.AdjustmentAccountId);
    public int InventoryAccount(Item i, int loc) => Field(i, BucketKind.InventoryPosting, loc, r => r.InventoryAccountId, b => b.InventoryAccountId);
    public int DefaultTaxCode(Item i, Contact? c) => Field(i, BucketKind.Tax, c?.BusinessTaxGroupId ?? 0, r => r.TaxCodeId, b => b.TaxCodeId);

    /// The setting a bucket shows in lists.
    public string KeySetting(Bucket b) => b.Kind switch
    {
        BucketKind.Costing => b.Method.Text(),
        BucketKind.ItemPosting => $"{AccLabel(b.SalesAccountId)} / {AccLabel(b.CogsAccountId)}",
        BucketKind.InventoryPosting => AccLabel(b.InventoryAccountId),
        BucketKind.Tax => TaxLabel(b.TaxCodeId),
        _ => ""
    };
}
