namespace Ledgerline.Prototypes.InventoryBuckets;

/// The whole in-memory book. Singleton; seeded at startup.
public partial class Book
{
    public bool InventoryEnabled { get; set; }
    public List<Account> Accounts { get; } = new();
    public List<TagGroup> Groups { get; } = new();
    public List<TagNode> Nodes { get; } = new();
    public Dictionary<BucketKind, int> BucketGroup { get; } = new();
    public List<NamedRow> BusinessPostingGroups { get; } = new();
    public List<NamedRow> BusinessTaxGroups { get; } = new();
    public List<NamedRow> Locations { get; } = new();
    public List<Contact> Contacts { get; } = new();
    public List<TaxCode> TaxCodes { get; } = new();
    public List<Bucket> Buckets { get; } = new();
    public List<AssignRule> Rules { get; } = new();
    public List<Item> Items { get; } = new();
    public List<Doc> Docs { get; } = new();
    public int ReceivableAccountId { get; set; }
    public int PayableAccountId { get; set; }

    int _nextId = 1;
    int _nextSeq = 1;
    public int NextId() => _nextId++;
    public int NextSeq() => _nextSeq++;
    /// After loading saved data: make sure new ids don't collide with loaded ones.
    public void BumpIds(int maxId) { if (_nextId <= maxId) _nextId = maxId + 1; }

    public Book() => SeedDemo();

    // ---------- lookups ----------
    public Account? Acc(int id) => Accounts.FirstOrDefault(a => a.Id == id);
    public string AccLabel(int id) => Acc(id)?.Label ?? "（未设）";
    public int AccByCode(string code) => Accounts.First(a => a.Code == code).Id;
    public TagGroup? Group(int id) => Groups.FirstOrDefault(g => g.Id == id);
    public TagNode? Node(int id) => Nodes.FirstOrDefault(n => n.Id == id);
    public TagNode Root(int groupId) => Nodes.First(n => n.GroupId == groupId && n.ParentId == null);
    public IEnumerable<TagNode> Children(int nodeId) => Nodes.Where(n => n.ParentId == nodeId);
    public string LocName(int id) => id == 0 ? "（空白=任意）" : Locations.FirstOrDefault(l => l.Id == id)?.Name ?? "?";
    public string BpgName(int id) => id == 0 ? "（空白=任意）" : BusinessPostingGroups.FirstOrDefault(l => l.Id == id)?.Name ?? "?";
    public string BtgName(int id) => id == 0 ? "（空白=任意）" : BusinessTaxGroups.FirstOrDefault(l => l.Id == id)?.Name ?? "?";
    public Contact? ContactById(int id) => Contacts.FirstOrDefault(c => c.Id == id);
    public Item? ItemById(int id) => Items.FirstOrDefault(i => i.Id == id);
    public TaxCode? Tax(int id) => TaxCodes.FirstOrDefault(t => t.Id == id);
    public string TaxLabel(int id) => Tax(id)?.Label ?? "（未设）";

    /// Self first, then up to the root.
    public List<TagNode> Ancestors(int nodeId)
    {
        var list = new List<TagNode>();
        var n = Node(nodeId);
        while (n != null) { list.Add(n); n = n.ParentId is int p ? Node(p) : null; }
        return list;
    }

    public string NodePath(int nodeId)
    {
        var a = Ancestors(nodeId); a.Reverse();
        return string.Join(" / ", a.Select(n => n.Name));
    }

    /// Tree order with depth, for display.
    public List<(TagNode Node, int Depth)> Flatten(int groupId)
    {
        var result = new List<(TagNode, int)>();
        void Walk(TagNode n, int d)
        {
            result.Add((n, d));
            foreach (var c in Children(n.Id)) Walk(c, d + 1);
        }
        foreach (var r in Nodes.Where(n => n.GroupId == groupId && n.ParentId == null)) Walk(r, 0);
        return result;
    }

    public List<(int Id, string Name)> NodeOptions(int groupId, bool includeRoot) =>
        Flatten(groupId).Where(x => includeRoot || x.Node.ParentId != null)
            .Select(x => (x.Node.Id, new string('　', x.Depth) + x.Node.Name)).ToList();

    public bool IsBucketGroup(int groupId) => BucketGroup.Values.Contains(groupId);
    public int CategoryGroupId => BucketGroup.GetValueOrDefault(BucketKind.Costing);
    public Bucket? BucketById(int id) => Buckets.FirstOrDefault(b => b.Id == id);
    public string KeyName(BucketKind k, int keyId) => k switch
    {
        BucketKind.ItemPosting => BpgName(keyId),
        BucketKind.InventoryPosting => LocName(keyId),
        BucketKind.Tax => BtgName(keyId),
        _ => ""
    };
    public List<(int Id, string Name)> KeyOptions(BucketKind k) => (k switch
    {
        BucketKind.ItemPosting => BusinessPostingGroups,
        BucketKind.InventoryPosting => Locations,
        BucketKind.Tax => BusinessTaxGroups,
        _ => new List<NamedRow>()
    }).Select(r => (r.Id, r.Name)).ToList();

    public TagGroup AddGroup(string name, bool multi, bool required, string? rootName = null)
    {
        var g = new TagGroup { Id = NextId(), Name = name, MultiSelect = multi, Required = required };
        Groups.Add(g);
        Nodes.Add(new TagNode { Id = NextId(), GroupId = g.Id, Name = rootName ?? "全部" + name });
        return g;
    }

    public TagNode AddNode(int parentId, string name)
    {
        var p = Node(parentId)!;
        var n = new TagNode { Id = NextId(), GroupId = p.GroupId, ParentId = p.Id, Name = name };
        Nodes.Add(n);
        return n;
    }

    /// Why a node can't be deleted, or null.
    public string? NodeDeleteBlocker(TagNode n)
    {
        if (n.ParentId == null) return "根节点不能删";
        if (Children(n.Id).Any()) return "有子节点";
        if (Items.Any(i => i.SingleTags.ContainsValue(n.Id) || i.MultiTags.Contains(n.Id))) return "有商品在用";
        if (Rules.Any(r => r.Conditions.Any(c => c.NodeId == n.Id))) return "分配规则在用";
        return null;
    }

    /// Why an item can't be saved, or null.
    public string? ItemSaveBlocker(Item item)
    {
        if (string.IsNullOrWhiteSpace(item.Name)) return "商品名称必填";
        foreach (var g in Groups.Where(g => !g.MultiSelect && g.Required))
            if (!item.SingleTags.TryGetValue(g.Id, out var nid) || nid == 0)
                return $"必填标签组「{g.Name}」没选";
        if (InventoryEnabled)
            foreach (var k in Enum.GetValues<BucketKind>())
                if (BucketById(item.Buckets.GetValueOrDefault(k)) == null)
                    return $"{k.Text()}没选";
        return null;
    }
}
