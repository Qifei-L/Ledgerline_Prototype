namespace Ledgerline.Prototypes.GeneralLedger;

public record ItemStats(decimal Sales, decimal Cogs, decimal QtySold, decimal QtyBought)
{
    public decimal Profit => Sales - Cogs;
}

/// Item card figures, computed from the posted ledgers.
public partial class GlBook
{
    /// 单位成本: the current average (stock value / quantity) for 库存 items; else the last direct cost.
    public decimal UnitCost(Item i)
    {
        // BC: a standard cost item's unit cost is its standard cost.
        if (i.Costing == CostingMethod.Standard && i.StandardCost > 0 && i.Type == ItemType.Inventory) return i.StandardCost;
        // 单位成本 entered on the card (UiWriteItemCard.cs) holds until the item has entries (BC).
        if (i.UnitCost != 0 && ItemIles(i.Id).Count == 0 && LastDirectCost(i) == 0) return i.UnitCost;
        if (i.Type != ItemType.Inventory) return LastDirectCost(i);
        var q = ItemQty(i.Id);
        return q > 0 ? Math.Round(ItemValue(i.Id) / q, 4, MidpointRounding.AwayFromZero) : LastDirectCost(i);
    }

    /// 最近直接成本 (Last Direct Cost, LCY): the price on the most recent purchase invoice line (by posting date, then entry order);
    /// a foreign-currency invoice's price in LCY at the invoice's rate (BC: Direct Unit Cost / Currency Factor).
    public decimal LastDirectCost(Item i) => LastDirectCosts().GetValueOrDefault(i.Id);

    // Last purchase price per item, recomputed when documents change.
    Dictionary<int, decimal>? _lastCost;
    (int, int, int) _lastCostKey = (-1, -1, -1);
    public Dictionary<int, decimal> LastDirectCosts()
    {
        if (_lastCost != null && _lastCostKey == (Docs.Count, Registers.Count, _version)) return _lastCost;
        var d = new Dictionary<int, decimal>();
        foreach (var doc in Docs.Where(x => x.Posted && x.Kind == GlKind.PurchaseInvoice).OrderBy(x => x.Date).ThenBy(x => x.RegisterNo))
            // Per base unit: a line in another unit divides its price by 每单位数量.
            foreach (var l in doc.Lines.Where(l => l.ItemId != 0))
            {
                var price = doc.Currency == "" ? l.Price : Math.Round(l.Price * doc.Rate, 5, MidpointRounding.AwayFromZero);
                d[l.ItemId] = l.QtyPerUom is decimal per && per != 0 ? Math.Round(price / per, 5, MidpointRounding.AwayFromZero) : price;
            }
        _lastCostKey = (Docs.Count, Registers.Count, _version);
        return _lastCost = d;
    }

    /// 成本已调整: no pending cost adjustment for this item.
    public bool CostAdjusted(Item i) => PendingAdjustments().All(p => p.Ile.ItemId != i.Id);

    /// The price a sales line gets when none is given: per the item's 价格/利润计算.
    public decimal EffectivePrice(Item i) => i.PriceCalc == PriceProfitCalc.PriceFromProfit && i.ProfitPercent < 100
        ? Money.Round(UnitCost(i) / (1 - i.ProfitPercent / 100))
        : i.UnitPrice;

    /// The profit % shown on the card: derived from price and cost when 利润=价格−成本.
    public decimal ShownProfitPercent(Item i) => i.PriceCalc == PriceProfitCalc.ProfitFromPrice && i.UnitPrice != 0
        ? Math.Round((i.UnitPrice - UnitCost(i)) / i.UnitPrice * 100, 2, MidpointRounding.AwayFromZero)
        : i.ProfitPercent;

    /// 统计: sales, COGS, quantities, from posted documents and value entries in [from, to].
    public ItemStats Stats(Item i, DateTime from, DateTime to)
    {
        decimal sales = 0, sold = 0, bought = 0;
        var saleDocs = new HashSet<int>();
        foreach (var d in Docs.Where(d => d.Posted && d.Date >= from && d.Date <= to))
            foreach (var l in d.Lines.Where(l => l.ItemId == i.Id))
            {
                // In LCY: a foreign-currency document's line amount at its rate.
                var net = Money.Round(Math.Abs(l.PriceQty) * l.Price);
                if (d.Currency != "" && d.Kind != GlKind.Journal) net = ToLcy(net, d.Rate);
                switch (d.Kind)
                {
                    case GlKind.SalesInvoice: sales += net; sold += l.Qty; saleDocs.Add(d.Id); break;
                    case GlKind.SalesCreditMemo: sales -= net; sold -= l.Qty; saleDocs.Add(d.Id); break;
                    case GlKind.PurchaseInvoice: bought += l.Qty; break;
                    case GlKind.PurchaseCreditMemo: bought -= l.Qty; break;
                }
            }
        // COGS: value entries (including later cost adjustments) of the sales documents' item ledger entries.
        var cogs = -Values.Where(v => v.ItemId == i.Id && saleDocs.Contains(Iles[v.IleNo - 1].DocId)).Sum(v => v.Amount);
        return new(sales, cogs, sold, bought);
    }
}

/// The Item Card fields the prototype had no place for. Stored and shown; posting does not read them (see each).
public partial class Item
{
    /// 单位成本 (Unit Cost) entered on the card while the item has no ledger entries (BC); afterwards it is computed (GlBook.UnitCost).
    public decimal UnitCost { get; set; }
    /// 供应商商品编号 (Vendor Item No.): the vendor's number for this item (the item vendor catalog has one per vendor).
    public string VendorItemNo { get; set; } = "";
    /// 关税号 (Tariff No.) and 原产国/地区代码 (Country/Region of Origin Code): Intrastat fields.
    public string TariffNo { get; set; } = "";
    public string CountryOfOrigin { get; set; } = "";
    /// 防止负库存 (Prevent Negative Inventory): stored only; posting does not enforce it yet.
    public bool PreventNegativeInventory { get; set; }
}

public partial class BcMaster
{
    /// After an item's No. or description changed: the lookups by id / name are rebuilt on next use.
    public void ItemsRenamed() => _itemById = null;
}
