namespace Ledgerline.Prototypes.InventoryBuckets;

/// Items store their own four buckets; posting reads only those.
/// Conditions are used by the bulk-assign tool and to pre-fill new items from the ordered rules.
public partial class Book
{
    // ---------- conditions ----------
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

    /// Pre-fill the given kinds from the rules: first matching rule of each kind wins; none = left empty.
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

    // ---------- resolution ----------
    public Bucket? ItemBucket(Item item, BucketKind kind) => BucketById(item.Buckets.GetValueOrDefault(kind));

    public BucketResolution Resolve(Item item, BucketKind kind, int keyId)
    {
        var b = ItemBucket(item, kind);
        if (b == null) return new(null, null, "");
        var row = keyId == 0 ? null : b.Rows.FirstOrDefault(r => r.KeyId == keyId);
        var rowText = kind == BucketKind.Costing ? "" : row != null ? KeyName(kind, keyId) : "默认";
        return new(b, row, rowText);
    }

    /// Problems for one item: any of its four buckets missing.
    public List<string> ItemProblems(Item item) =>
        !InventoryEnabled ? [] : Enum.GetValues<BucketKind>().Where(k => ItemBucket(item, k) == null).Select(k => $"{item.Name}：{k.Text()}没选").ToList();

    static int Pick(int rowValue, int bucketValue) => rowValue != 0 ? rowValue : bucketValue;

    int Field(Item item, BucketKind kind, int key, Func<BucketRow, int> row, Func<Bucket, int> bucket)
    {
        var r = Resolve(item, kind, key);
        return r.Bucket == null ? 0 : Pick(r.Row == null ? 0 : row(r.Row), bucket(r.Bucket));
    }

    public CostingMethod Costing(Item item) => ItemBucket(item, BucketKind.Costing)?.Method ?? CostingMethod.None;
    public int SalesAccount(Item i, int bpg) => Field(i, BucketKind.ItemPosting, bpg, r => r.SalesAccountId, b => b.SalesAccountId);
    public int CogsAccount(Item i, int bpg) => Field(i, BucketKind.ItemPosting, bpg, r => r.CogsAccountId, b => b.CogsAccountId);
    public int PurchaseAccount(Item i, int bpg) => Field(i, BucketKind.ItemPosting, bpg, r => r.PurchaseAccountId, b => b.PurchaseAccountId);
    public int AdjustmentAccount(Item i, int bpg) => Field(i, BucketKind.ItemPosting, bpg, r => r.AdjustmentAccountId, b => b.AdjustmentAccountId);
    public int InventoryAccount(Item i, int loc) => Field(i, BucketKind.InventoryPosting, loc, r => r.InventoryAccountId, b => b.InventoryAccountId);
    public int DefaultTaxCode(Item i, Contact? c) => Field(i, BucketKind.Tax, c?.BusinessTaxGroupId ?? 0, r => r.TaxCodeId, b => b.TaxCodeId);

    public string KeySetting(Bucket b) => b.Kind switch
    {
        BucketKind.Costing => b.Method.Text(),
        BucketKind.ItemPosting => $"{AccLabel(b.SalesAccountId)} / {AccLabel(b.CogsAccountId)}",
        BucketKind.InventoryPosting => AccLabel(b.InventoryAccountId),
        BucketKind.Tax => TaxLabel(b.TaxCodeId),
        _ => ""
    };

    /// Why a bucket can't be deleted, or null.
    public string? BucketDeleteBlocker(Bucket b)
    {
        var n = Items.Count(i => i.Buckets.GetValueOrDefault(b.Kind) == b.Id);
        if (n > 0) return $"{n} 个商品在用";
        if (Rules.Any(r => r.BucketId == b.Id)) return "分配规则在用";
        return null;
    }
}
