namespace Ledgerline.Prototypes.InventoryBuckets;

public partial class Book
{
    /// Empty book: accounts, tax codes, AR/AP. Inventory not enabled.
    public void ResetEmpty()
    {
        InventoryEnabled = false;
        Accounts.Clear(); Groups.Clear(); Nodes.Clear(); BucketGroup.Clear();
        BusinessPostingGroups.Clear(); BusinessTaxGroups.Clear(); Locations.Clear(); Contacts.Clear();
        TaxCodes.Clear(); ItemPostingCells.Clear(); InventoryPostingCells.Clear(); TaxCells.Clear();
        Items.Clear(); Docs.Clear(); Movements = new();
        _nextId = 1; _nextSeq = 1;

        foreach (var (code, name) in new[]
        {
            ("1122", "应收账款"), ("2202", "应付账款"),
            ("1401", "材料采购"), ("1403", "原材料"), ("1405", "库存商品"), ("1406", "发出商品（寄售）"),
            ("1901", "待处理财产损溢"),
            ("222101", "应交税费—销项税额"), ("222102", "应交税费—进项税额"),
            ("600101", "主营业务收入—国内"), ("600102", "主营业务收入—出口"),
            ("6051", "其他业务收入"), ("6401", "主营业务成本"), ("6402", "其他业务成本"),
        })
            Accounts.Add(new Account { Id = NextId(), Code = code, Name = name });

        ReceivableAccountId = AccByCode("1122");
        PayableAccountId = AccByCode("2202");
        TaxCodes.Add(new TaxCode { Id = NextId(), Code = "VAT13", Name = "增值税 13%", Rate = 0.13m,
            OutputAccountId = AccByCode("222101"), InputAccountId = AccByCode("222102") });
        TaxCodes.Add(new TaxCode { Id = NextId(), Code = "EXP0", Name = "出口零税率", Rate = 0m,
            OutputAccountId = AccByCode("222101"), InputAccountId = AccByCode("222102") });
    }

    /// "Enable inventory": bucket tag group, four buckets on the root, root + blank cells.
    public string? EnableInventory()
    {
        if (InventoryEnabled) return "库存已经启用";
        var g = AddGroup("类型", multi: false, required: true);
        var root = Root(g.Id);
        var raw = AddNode(root.Id, "原材料");
        AddNode(raw.Id, "钢材");
        AddNode(raw.Id, "贵金属");
        AddNode(root.Id, "成品");

        foreach (var b in Enum.GetValues<BucketKind>()) BucketGroup[b] = g.Id;
        root.Costing = CostingMethod.MovingAverage;
        ItemPostingCells.Add(new ItemPostingCell
        {
            Id = NextId(), NodeId = root.Id, OtherId = 0,
            SalesAccountId = AccByCode("600101"), CogsAccountId = AccByCode("6401"),
            PurchaseAccountId = AccByCode("1401"), AdjustmentAccountId = AccByCode("1901")
        });
        InventoryPostingCells.Add(new InventoryPostingCell { Id = NextId(), NodeId = root.Id, InventoryAccountId = AccByCode("1405") });
        TaxCells.Add(new TaxCell { Id = NextId(), NodeId = root.Id, TaxCodeId = TaxCodes.First(t => t.Code == "VAT13").Id });
        InventoryEnabled = true;
        return null;
    }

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

        // Bucket overrides
        var root = Root(BucketGroup[BucketKind.Costing]);
        var raw = NodeByName("原材料");
        NodeByName("贵金属").Costing = CostingMethod.Fifo;
        ItemPostingCells.Add(new ItemPostingCell
        {
            Id = NextId(), NodeId = root.Id, OtherId = export.Id,
            SalesAccountId = AccByCode("600102"), CogsAccountId = AccByCode("6401"),
            PurchaseAccountId = AccByCode("1401"), AdjustmentAccountId = AccByCode("1901")
        });
        ItemPostingCells.Add(new ItemPostingCell
        {
            Id = NextId(), NodeId = raw.Id, OtherId = 0,
            SalesAccountId = AccByCode("6051"), CogsAccountId = AccByCode("6402"),
            PurchaseAccountId = AccByCode("1401"), AdjustmentAccountId = AccByCode("1901")
        });
        InventoryPostingCells.Add(new InventoryPostingCell { Id = NextId(), NodeId = root.Id, OtherId = consign.Id, InventoryAccountId = AccByCode("1406") });
        InventoryPostingCells.Add(new InventoryPostingCell { Id = NextId(), NodeId = raw.Id, OtherId = 0, InventoryAccountId = AccByCode("1403") });
        TaxCells.Add(new TaxCell { Id = NextId(), NodeId = root.Id, OtherId = taxExport.Id, TaxCodeId = TaxCodes.First(t => t.Code == "EXP0").Id });

        // Contacts
        var cust = new Contact { Id = NextId(), Name = "华东机械有限公司", IsCustomer = true, BusinessPostingGroupId = domestic.Id, BusinessTaxGroupId = taxDomestic.Id };
        var custEx = new Contact { Id = NextId(), Name = "Pacific Trading Ltd.", IsCustomer = true, BusinessPostingGroupId = export.Id, BusinessTaxGroupId = taxExport.Id };
        var supp = new Contact { Id = NextId(), Name = "上海钢材供应公司", IsSupplier = true, BusinessPostingGroupId = domestic.Id, BusinessTaxGroupId = taxDomestic.Id };
        Contacts.AddRange([cust, custEx, supp]);

        // Items
        var tagGroup = BucketGroup[BucketKind.Costing];
        Item NewItem(string name, string unit, string node, string? brandNode, params string[] features)
        {
            var it = new Item { Id = NextId(), Name = name, Unit = unit };
            it.SingleTags[tagGroup] = NodeByName(node).Id;
            if (brandNode != null) it.SingleTags[brand.Id] = NodeByName(brandNode).Id;
            foreach (var f in features) it.MultiTags.Add(NodeByName(f).Id);
            Items.Add(it);
            return it;
        }
        var steel = NewItem("热轧钢板", "吨", "钢材", "宝钢");
        var silver = NewItem("白银锭", "克", "贵金属", null, "进口", "贵重");
        var bearing = NewItem("精密轴承", "件", "成品", "自有品牌", "易碎");

        // Documents (creation order matters for same-day ties and for the backdated cases)
        int vat13 = TaxCodes.First(t => t.Code == "VAT13").Id, exp0 = TaxCodes.First(t => t.Code == "EXP0").Id;
        var n = 0;
        void D(DocKind k, int day, int contact, int loc, int toLoc, params DocLine[] lines) =>
            SaveDoc(new Doc { Kind = k, No = $"{k switch { DocKind.Purchase => "PB", DocKind.Sale => "SI", DocKind.Transfer => "TR", _ => "ADJ" }}-{++n:000}",
                Date = new DateTime(2026, 11, day), ContactId = contact, LocationId = loc, ToLocationId = toLoc, Lines = lines.ToList() });
        DocLine L(Item it, decimal q, decimal p, int tax) => new() { ItemId = it.Id, Qty = q, Price = p, TaxCodeId = tax };

        // Steel: a later backdated bill changes the 11-20 sale's COGS.
        D(DocKind.Purchase, 2, supp.Id, main.Id, 0, L(steel, 10, 4200, vat13));
        D(DocKind.Sale, 20, cust.Id, main.Id, 0, L(steel, 5, 5000, vat13));
        D(DocKind.Purchase, 8, supp.Id, main.Id, 0, L(steel, 10, 4500, vat13));     // backdated
        D(DocKind.Transfer, 21, 0, main.Id, consign.Id, L(steel, 2, 0, 0));          // 1403 -> 1403: no journal
        D(DocKind.Adjustment, 25, 0, main.Id, 0, L(steel, -0.5m, 0, 0));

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
