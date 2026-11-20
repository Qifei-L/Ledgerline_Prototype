namespace Ledgerline.Prototypes.InventoryBuckets;

/// Bucket resolution: tag node + exact dimension, then tag node + blank, then up the tree.
public partial class Book
{
    public int ItemNode(Item item, BucketKind bucket)
    {
        if (!BucketGroup.TryGetValue(bucket, out var gid)) return 0;
        return item.SingleTags.TryGetValue(gid, out var nid) ? nid : 0;
    }

    public Resolution<CostingMethod> ResolveCosting(Item item)
    {
        var nodeId = ItemNode(item, BucketKind.Costing);
        if (nodeId == 0) return new(CostingMethod.None, "商品没有这个标签组的标签", new());
        return ResolveCostingNode(nodeId);
    }

    public Resolution<CostingMethod> ResolveCostingNode(int nodeId)
    {
        var steps = new List<Step>();
        foreach (var n in Ancestors(nodeId))
        {
            var hit = n.Costing != CostingMethod.None;
            steps.Add(new($"{n.Name}：{(hit ? n.Costing.Text() : "未设")}", hit));
            if (hit) return new(n.Costing, $"节点「{n.Name}」", steps);
        }
        return new(CostingMethod.None, "根节点没设（不应发生）", steps);
    }

    Resolution<T> ResolveMatrix<T>(int nodeId, int otherId, List<T> cells,
        Func<T, int> nodeOf, Func<T, int> otherOf, Func<int, string> otherName) where T : class
    {
        var steps = new List<Step>();
        if (nodeId == 0) return new(null, "商品没有这个标签组的标签", steps);
        foreach (var n in Ancestors(nodeId))
        {
            var tries = otherId == 0 ? new[] { 0 } : new[] { otherId, 0 };
            foreach (var o in tries)
            {
                var cell = cells.FirstOrDefault(c => nodeOf(c) == n.Id && otherOf(c) == o);
                steps.Add(new($"{n.Name} + {otherName(o)}", cell != null));
                if (cell != null) return new(cell, $"格子「{n.Name} + {otherName(o)}」", steps);
            }
        }
        return new(null, "根+空白格子没设（不应发生）", steps);
    }

    public Resolution<ItemPostingCell> ResolveItemPosting(Item item, int businessPostingGroupId) =>
        ResolveMatrix(ItemNode(item, BucketKind.ItemPosting), businessPostingGroupId, ItemPostingCells,
            c => c.NodeId, c => c.OtherId, BpgName);

    public Resolution<InventoryPostingCell> ResolveInventoryPosting(Item item, int locationId) =>
        ResolveMatrix(ItemNode(item, BucketKind.InventoryPosting), locationId, InventoryPostingCells,
            c => c.NodeId, c => c.OtherId, LocName);

    public Resolution<TaxCell> ResolveTax(Item item, int businessTaxGroupId) =>
        ResolveMatrix(ItemNode(item, BucketKind.Tax), businessTaxGroupId, TaxCells,
            c => c.NodeId, c => c.OtherId, BtgName);

    public int InventoryAccount(Item item, int locationId) =>
        ResolveInventoryPosting(item, locationId).Value?.InventoryAccountId ?? 0;

    public ItemPostingCell? ItemPosting(Item item, int bpgId) => ResolveItemPosting(item, bpgId).Value;

    public int DefaultTaxCode(Item item, Contact? contact) =>
        ResolveTax(item, contact?.BusinessTaxGroupId ?? 0).Value?.TaxCodeId ?? 0;
}
