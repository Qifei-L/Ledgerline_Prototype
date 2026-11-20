namespace Ledgerline.Prototypes.InventoryBuckets;

public partial class Book
{
    /// Empty book: accounts, tax codes, AR/AP. Inventory not enabled.
    public void ResetEmpty()
    {
        InventoryEnabled = false;
        Accounts.Clear(); Groups.Clear(); Nodes.Clear(); BucketGroup.Clear();
        BusinessPostingGroups.Clear(); BusinessTaxGroups.Clear(); Locations.Clear(); Contacts.Clear();
        TaxCodes.Clear(); Buckets.Clear(); Rules.Clear();
        Items.Clear(); Docs.Clear(); Movements = new();
        _nextId = 1; _nextSeq = 1;

        foreach (var (code, name) in new[]
        {
            ("1122", "应收账款"), ("2202", "应付账款"),
            ("1401", "材料采购"), ("1403", "原材料"), ("1405", "库存商品"), ("1406", "发出商品（寄售）"),
            ("1901", "待处理财产损溢"),
            ("222101", "应交税费—销项税额"), ("222102", "应交税费—进项税额"),
            ("600101", "存货收入"), ("600102", "存货收入—出口"), ("600103", "钢材销售"),
            ("640101", "存货成本"), ("640103", "钢材成本"),
        })
            Accounts.Add(new Account { Id = NextId(), Code = code, Name = name });

        ReceivableAccountId = AccByCode("1122");
        PayableAccountId = AccByCode("2202");
        TaxCodes.Add(new TaxCode { Id = NextId(), Code = "VAT13", Name = "增值税 13%", Rate = 0.13m,
            OutputAccountId = AccByCode("222101"), InputAccountId = AccByCode("222102") });
        TaxCodes.Add(new TaxCode { Id = NextId(), Code = "EXP0", Name = "出口零税率", Rate = 0m,
            OutputAccountId = AccByCode("222101"), InputAccountId = AccByCode("222102") });
    }

    /// "Enable inventory": the item-category tree, one bucket of each kind, and one rule per kind
    /// that matches every item and assigns that bucket. All of it is data.
    public string? EnableInventory()
    {
        if (InventoryEnabled) return "库存已经启用";
        var g = AddGroup("商品类别", multi: false, required: true, rootName: "一般存货");
        var root = Root(g.Id);
        AddNode(root.Id, "钢材");
        AddNode(root.Id, "贵金属");
        AddNode(root.Id, "成品");
        foreach (var k in Enum.GetValues<BucketKind>()) BucketGroup[k] = g.Id;
        int Acc(string code) => Accounts.FirstOrDefault(a => a.Code == code)?.Id ?? 0;
        // One bucket of each kind, and one rule per kind matching every item (category is 一般存货 incl. sub-nodes).
        var made = new[]
        {
            new Bucket { Id = NextId(), Kind = BucketKind.Costing, Name = "移动加权平均", Method = CostingMethod.MovingAverage },
            new Bucket { Id = NextId(), Kind = BucketKind.ItemPosting, Name = "一般存货",
                SalesAccountId = Acc("600101"), CogsAccountId = Acc("640101"), PurchaseAccountId = Acc("1401"), AdjustmentAccountId = Acc("1901") },
            new Bucket { Id = NextId(), Kind = BucketKind.InventoryPosting, Name = "库存商品", InventoryAccountId = Acc("1405") },
            new Bucket { Id = NextId(), Kind = BucketKind.Tax, Name = "一般 13%", TaxCodeId = TaxCodes.FirstOrDefault()?.Id ?? 0 },
        };
        foreach (var b in made)
        {
            Buckets.Add(b);
            Rules.Add(new AssignRule { Id = NextId(), Name = $"全部商品 → {b.Name}", Kind = b.Kind, BucketId = b.Id, Conditions = [new Cond { NodeId = root.Id }] });
        }
        InventoryEnabled = true;
        return null;
    }

    Bucket BucketByName(BucketKind k, string name) => Buckets.First(b => b.Kind == k && b.Name == name);

    TagNode NodeByName(string name) => Nodes.First(n => n.Name == name);

    public void SeedDemo()
    {
        ResetEmpty();
        EnableInventory();

        // Other tag groups
        var brand = AddGroup("品牌", multi: false, required: false);
        AddNode(Root(brand.Id).Id, "宝钢");
        AddNode(Root(brand.Id).Id, "自有品牌");
        var feat = AddGroup("特性", multi: true, required: false);
        AddNode(Root(feat.Id).Id, "进口");
        AddNode(Root(feat.Id).Id, "贵重");
        AddNode(Root(feat.Id).Id, "易碎");

        // Contact dimensions, locations
        var domestic = new NamedRow { Id = NextId(), Name = "国内" };
        var export = new NamedRow { Id = NextId(), Name = "出口" };
        BusinessPostingGroups.AddRange([domestic, export]);
        var taxDomestic = new NamedRow { Id = NextId(), Name = "国内一般" };
        var taxExport = new NamedRow { Id = NextId(), Name = "出口" };
        BusinessTaxGroups.AddRange([taxDomestic, taxExport]);
        var main = new NamedRow { Id = NextId(), Name = "主仓库" };
        var consign = new NamedRow { Id = NextId(), Name = "寄售仓（客户处）" };
        Locations.AddRange([main, consign]);

        // Specific buckets, and rules ahead of the general ones so new items pre-fill to them.
        int steelNode = NodeByName("钢材").Id, metal = NodeByName("贵金属").Id, finished = NodeByName("成品").Id;
        int vat13 = TaxCodes.First(t => t.Code == "VAT13").Id, exp0 = TaxCodes.First(t => t.Code == "EXP0").Id;
        var fifo = new Bucket { Id = NextId(), Kind = BucketKind.Costing, Name = "贵金属先进先出", Method = CostingMethod.Fifo };
        var steelPosting = new Bucket
        {
            Id = NextId(), Kind = BucketKind.ItemPosting, Name = "钢材",
            SalesAccountId = AccByCode("600103"), CogsAccountId = AccByCode("640103"),
            PurchaseAccountId = AccByCode("1401"), AdjustmentAccountId = AccByCode("1901"),
            Rows = [new BucketRow { KeyId = export.Id, SalesAccountId = AccByCode("600102") }]
        };
        var rawInv = new Bucket
        {
            Id = NextId(), Kind = BucketKind.InventoryPosting, Name = "原材料", InventoryAccountId = AccByCode("1403"),
            Rows = [new BucketRow { KeyId = consign.Id, InventoryAccountId = AccByCode("1406") }]
        };
        Buckets.AddRange([fifo, steelPosting, rawInv]);
        Buckets.First(b => b.Name == "一般存货").Rows.Add(new BucketRow { KeyId = export.Id, SalesAccountId = AccByCode("600102") });
        Buckets.First(b => b.Name == "库存商品").Rows.Add(new BucketRow { KeyId = consign.Id, InventoryAccountId = AccByCode("1406") });
        Buckets.First(b => b.Name == "一般 13%").Rows.Add(new BucketRow { KeyId = taxExport.Id, TaxCodeId = exp0 });
        AssignRule R(string name, Bucket b, int node) => new() { Id = NextId(), Name = name, Kind = b.Kind, BucketId = b.Id, Conditions = [new Cond { NodeId = node }] };
        Rules.InsertRange(0,
        [
            R("钢材 → ② 钢材", steelPosting, steelNode),
            R("钢材 → ③ 原材料", rawInv, steelNode),
            R("贵金属 → ③ 原材料", rawInv, metal),
            R("贵金属 → ① 先进先出", fifo, metal),
        ]);

        // Contacts
        var cust = new Contact { Id = NextId(), Name = "华东机械有限公司", IsCustomer = true, BusinessPostingGroupId = domestic.Id, BusinessTaxGroupId = taxDomestic.Id };
        var custEx = new Contact { Id = NextId(), Name = "Pacific Trading Ltd.", IsCustomer = true, BusinessPostingGroupId = export.Id, BusinessTaxGroupId = taxExport.Id };
        var supp = new Contact { Id = NextId(), Name = "上海钢材供应公司", IsSupplier = true, BusinessPostingGroupId = domestic.Id, BusinessTaxGroupId = taxDomestic.Id };
        Contacts.AddRange([cust, custEx, supp]);

        // Items
        var tagGroup = CategoryGroupId;
        Item NewItem(string name, string unit, string node, string? brandNode, params string[] features)
        {
            var it = new Item { Id = NextId(), Name = name, Unit = unit };
            it.SingleTags[tagGroup] = NodeByName(node).Id;
            if (brandNode != null) it.SingleTags[brand.Id] = NodeByName(brandNode).Id;
            foreach (var f in features) it.MultiTags.Add(NodeByName(f).Id);
            Prefill(it, Enum.GetValues<BucketKind>());
            Items.Add(it);
            return it;
        }
        var steel = NewItem("热轧钢板", "吨", "钢材", "宝钢");
        var silver = NewItem("白银锭", "克", "贵金属", null, "进口", "贵重");
        var bearing = NewItem("精密轴承", "件", "成品", "自有品牌", "易碎");

        // Documents (creation order matters for same-day ties and for the backdated cases)
        var n = 0;
        void D(DocKind k, int day, int contact, int loc, int toLoc, params DocLine[] lines) =>
            SaveDoc(new Doc { Kind = k, No = $"{k switch { DocKind.Purchase => "PB", DocKind.Sale => "SI", DocKind.Transfer => "TR", _ => "ADJ" }}-{++n:000}",
                Date = new DateTime(2026, 11, day), ContactId = contact, LocationId = loc, ToLocationId = toLoc, Lines = lines.ToList() });
        DocLine L(Item it, decimal q, decimal p, int tax) => new() { ItemId = it.Id, Qty = q, Price = p, TaxCodeId = tax };

        // Steel: a later backdated bill changes the 11-20 sale's COGS.
        D(DocKind.Purchase, 2, supp.Id, main.Id, 0, L(steel, 10, 4200, vat13));
        D(DocKind.Sale, 20, cust.Id, main.Id, 0, L(steel, 5, 5000, vat13));
        D(DocKind.Purchase, 8, supp.Id, main.Id, 0, L(steel, 10, 4500, vat13));     // backdated
        D(DocKind.Transfer, 21, 0, main.Id, consign.Id, L(steel, 2, 0, 0));          // 1403 -> 1406
        D(DocKind.Adjustment, 25, 0, main.Id, 0, L(steel, -0.5m, 0, 0));
        // A return of 1 t against the 11-20 invoice: lines copied from it.
        var si = Docs.First(d => d.Kind == DocKind.Sale && d.Date.Day == 20);
        SaveDoc(new Doc
        {
            Kind = DocKind.SalesReturn, No = "SR-001", Date = new DateTime(2026, 11, 22), OriginalDocId = si.Id,
            ContactId = si.ContactId, LocationId = si.LocationId,
            Lines = [new DocLine { ItemId = steel.Id, Qty = 1, Price = si.Lines[0].Price, TaxCodeId = si.Lines[0].TaxCodeId, OriginalLine = 0 }]
        });

        // Silver: sold before bought (negative stock), then a backdated purchase fixes the cost.
        D(DocKind.Sale, 5, custEx.Id, main.Id, 0, L(silver, 1000, 7.2m, exp0));
        D(DocKind.Purchase, 3, supp.Id, main.Id, 0, L(silver, 2000, 5.8m, vat13));  // backdated

        // Bearing: export + domestic sales, consignment transfer, oversell then refill -> residual.
        D(DocKind.Purchase, 1, supp.Id, main.Id, 0, L(bearing, 100, 80, vat13));
        D(DocKind.Transfer, 9, 0, main.Id, consign.Id, L(bearing, 10, 0, 0));      // 1405 -> 1406
        D(DocKind.Sale, 10, custEx.Id, main.Id, 0, L(bearing, 60, 150, exp0));
        D(DocKind.Sale, 12, cust.Id, consign.Id, 0, L(bearing, 50, 160, vat13));    // takes stock below 0
        D(DocKind.Purchase, 15, supp.Id, main.Id, 0, L(bearing, 10, 95, vat13));    // back to 0 -> residual
    }
}
