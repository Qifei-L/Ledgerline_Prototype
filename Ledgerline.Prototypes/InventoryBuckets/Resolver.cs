namespace Ledgerline.Prototypes.InventoryBuckets;

/// Resolution: the category tree picks the bucket (nearest assigned node wins);
/// inside the bucket, a matching row wins, else the bucket's own defaults.
public partial class Book
{
    public int ItemNode(Item item) => item.SingleTags.GetValueOrDefault(CategoryGroupId);

    /// Nearest node (self first) with a bucket of this kind.
    public (TagNode? Node, Bucket? Bucket, List<Step> Steps) FindBucket(int nodeId, BucketKind kind)
    {
        var steps = new List<Step>();
        foreach (var n in Ancestors(nodeId))
        {
            var b = n.Assigned.TryGetValue(kind, out var bid) ? BucketById(bid) : null;
            steps.Add(new($"{n.Name}：{b?.Name ?? "没挂"}", b != null));
            if (b != null) return (n, b, steps);
        }
        return (null, null, steps);
    }

    public BucketResolution Resolve(Item item, BucketKind kind, int keyId)
    {
        var nodeId = ItemNode(item);
        if (nodeId == 0) return new(null, null, null, "", [new("商品没选类别", false)]);
        var (node, bucket, steps) = FindBucket(nodeId, kind);
        if (bucket == null) return new(null, null, null, "", steps);
        var row = keyId == 0 ? null : bucket.Rows.FirstOrDefault(r => r.KeyId == keyId);
        var rowText = kind == BucketKind.Costing ? "" : row != null ? $"行「{KeyName(kind, keyId)}」" : "桶默认";
        return new(node, bucket, row, rowText, steps);
    }

    static int Pick(int rowValue, int bucketValue) => rowValue != 0 ? rowValue : bucketValue;

    public CostingMethod Costing(Item item) => Resolve(item, BucketKind.Costing, 0).Bucket?.Method ?? CostingMethod.None;

    public int SalesAccount(Item item, int bpg)
    {
        var r = Resolve(item, BucketKind.ItemPosting, bpg);
        return r.Bucket == null ? 0 : Pick(r.Row?.SalesAccountId ?? 0, r.Bucket.SalesAccountId);
    }

    public int CogsAccount(Item item, int bpg)
    {
        var r = Resolve(item, BucketKind.ItemPosting, bpg);
        return r.Bucket == null ? 0 : Pick(r.Row?.CogsAccountId ?? 0, r.Bucket.CogsAccountId);
    }

    public int PurchaseAccount(Item item, int bpg)
    {
        var r = Resolve(item, BucketKind.ItemPosting, bpg);
        return r.Bucket == null ? 0 : Pick(r.Row?.PurchaseAccountId ?? 0, r.Bucket.PurchaseAccountId);
    }

    public int AdjustmentAccount(Item item, int bpg)
    {
        var r = Resolve(item, BucketKind.ItemPosting, bpg);
        return r.Bucket == null ? 0 : Pick(r.Row?.AdjustmentAccountId ?? 0, r.Bucket.AdjustmentAccountId);
    }

    public int InventoryAccount(Item item, int locationId)
    {
        var r = Resolve(item, BucketKind.InventoryPosting, locationId);
        return r.Bucket == null ? 0 : Pick(r.Row?.InventoryAccountId ?? 0, r.Bucket.InventoryAccountId);
    }

    public int DefaultTaxCode(Item item, Contact? contact)
    {
        var r = Resolve(item, BucketKind.Tax, contact?.BusinessTaxGroupId ?? 0);
        return r.Bucket == null ? 0 : Pick(r.Row?.TaxCodeId ?? 0, r.Bucket.TaxCodeId);
    }

    /// Wizard finish: create the bucket and assign it to the chosen nodes (replacing what was there).
    public void CreateBucket(Bucket b, IEnumerable<int> nodeIds)
    {
        b.Id = NextId();
        Buckets.Add(b);
        foreach (var nid in nodeIds)
            if (Node(nid) is { } n) n.Assigned[b.Kind] = b.Id;
    }

    public List<TagNode> NodesWith(Bucket b) => Nodes.Where(n => n.Assigned.GetValueOrDefault(b.Kind) == b.Id).ToList();
}
