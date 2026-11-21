namespace Ledgerline.Prototypes.GeneralLedger;

// 存货第三期 A: 标准成本 (Standard Cost), BC style.
// A standard cost item's inbound entries are valued at 标准成本 × quantity (base). What was actually paid is posted as usual
// (直接成本 value entries: the invoice, a receipt's invoice, item charges); the difference to standard is a 差异 (Variance) value
// entry on the same item ledger entry, Dr / Cr the inventory account against 采购差异科目 (Inventory Posting Setup: Purch. Variance
// Account). A receipt's expected cost is the standard cost. Outbound entries are costed by the replay as an average of what is in
// stock, which for a standard cost item is the standard cost (or the revalued cost after a revaluation, see Revaluation.cs).
// The standard cost changes only through the revaluation journal while there is stock (BC: Standard Cost Worksheet / Revaluation).

/// BC: Value Entry."Entry Type".
public enum ValueEntryType { DirectCost, Variance, Revaluation, Rounding, IndirectCost }

public static class ValueEntryTypeText
{
    public static string Text(this ValueEntryType t) => t switch
    {
        ValueEntryType.Variance => "差异", ValueEntryType.Revaluation => "重估", ValueEntryType.Rounding => "舍入",
        ValueEntryType.IndirectCost => "间接成本", _ => "直接成本"
    };

    public static string Key(this ValueEntryType t) => t switch
    {
        ValueEntryType.Variance => "variance", ValueEntryType.Revaluation => "revaluation", ValueEntryType.Rounding => "rounding",
        ValueEntryType.IndirectCost => "indirectCost", _ => "directCost"
    };
}

public static class StandardCostSetup
{
    /// The purchase variance account of the demo chart (CN books).
    public const string VarianceCode = "640105", VarianceName = "采购差异";

    /// 采购差异科目 of the inventory posting setup row (location × the item's inventory posting group), exact match.
    public static Cell PurchVariance(this BcMaster m, Item i, int locationId)
    {
        var loc = m.LocName(locationId);
        string B(string s) => s == "" ? "（空）" : s;
        var row = m.InventorySetups.FirstOrDefault(x => x.Location == loc && x.InvGroup == i.InvGroup)
            ?? throw new ArgumentException($"缺少存货过账设置：{B(loc)} × {B(i.InvGroup)}");
        if (row.PurchVarianceAccountId == 0)
            throw new ArgumentException($"存货过账设置 {B(loc)} × {B(i.InvGroup)} 没有填采购差异科目：标准成本商品 {i.Name} 入库时，" +
                "实际成本和标准成本的差额要记到这个科目（PUT /api/setup/inventory 的 purchVariance）");
        return new(row.PurchVarianceAccountId, $"存货过账设置 {B(loc)} × {B(i.InvGroup)} · 采购差异科目");
    }

    /// CN books (new or loaded): the purchase variance account in the chart and on every inventory posting setup row that has none.
    /// Other countries' charts have no such account: their rows stay empty, and posting a standard cost item there says what is missing.
    public static void Ensure(GlBook gl)
    {
        var m = gl.M;
        if (m.Company.Country != "CN" || m.InventorySetups.Count == 0) return;
        var quiet = m.Quiet;
        m.Quiet = true;
        try
        {
            var acc = m.Accounts.FirstOrDefault(a => a.Code == VarianceCode) ?? GlOps.AddGlAccount(gl, new(VarianceCode, VarianceName));
            foreach (var s in m.InventorySetups.Where(s => s.PurchVarianceAccountId == 0)) s.PurchVarianceAccountId = acc.Id;
            // 组装 (Assembly.cs): the material variance account of standard cost items that are assembled.
            var mat = m.Accounts.FirstOrDefault(a => a.Code == AssemblySetup.MaterialVarianceCode) ?? GlOps.AddGlAccount(gl, new(AssemblySetup.MaterialVarianceCode, AssemblySetup.MaterialVarianceName));
            foreach (var s in m.InventorySetups.Where(s => s.MaterialVarianceAccountId == 0)) s.MaterialVarianceAccountId = mat.Id;
        }
        finally { m.Quiet = quiet; }
    }
}

public partial class GlBook
{
    /// 标准成本 × quantity (base), the value of a standard cost item's inbound entry.
    static decimal StdValue(Item item, decimal qty)
    {
        if (item.StandardCost <= 0) throw new ArgumentException($"{item.Name} 的计价方法是标准，但商品卡片上的标准成本是 0：先填标准成本");
        return Money.Round(item.StandardCost * qty);
    }

    static bool IsStandard(Item item) => item.Costing == CostingMethod.Standard && item.Type == ItemType.Inventory;

    /// A 差异 value entry on an inbound entry of a standard cost item and its G/L: inventory account vs 采购差异科目.
    /// amount = standard − actual (negative: paid more than standard, the variance account is debited).
    void PostVariance(GlDoc d, Ile ile, Item item, decimal amount, GlLine? line)
    {
        if (amount == 0) return;
        var acc = M.PurchVariance(item, ile.LocationId);
        var ve = AddValue(d, ile, d.Date, ile.InvAccountId, acc.Id, amount, false);
        ve.EntryType = ValueEntryType.Variance;
        var memo = $"{item.Name} 采购差异（{ile.DocNo}）";
        Gl(d, d.Date, new Cell(ile.InvAccountId, InvSource(item, ile, ile.InvAccountId)), amount, memo, ile.LocationId, item.Id, line);
        Gl(d, d.Date, acc, -amount, memo, ile.LocationId, item.Id, line);
    }

    /// Invoicing (part of) a receipt of a standard cost item: the receipt entry's actual cost goes to standard × the quantity invoiced
    /// so far; the last invoice takes what rounding left.
    void ReceiptVariance(GlDoc d, Ile ile, Item item, GlLine l, List<ValueEntry> before, decimal open, decimal actual)
    {
        var invoicedBefore = before.Sum(v => v.InvoicedQty);
        var target = l.Qty == open ? StdValue(item, ile.Qty) : StdValue(item, invoicedBefore + l.Qty);
        var actualBefore = before.Where(v => !v.IsAdjustment && v.EntryType != ValueEntryType.Revaluation).Sum(v => v.ActualAmount);
        PostVariance(d, ile, item, target - actualBefore - actual, l);
    }

    /// The standard cost an item has now, and whether it may be changed on the card: not while there is stock (BC: use the
    /// revaluation journal, which revalues the stock and sets the new standard cost).
    public void CheckStandardCostChange(Item item, decimal newCost)
    {
        if (newCost == item.StandardCost || item.Costing != CostingMethod.Standard) return;
        var qty = ItemQty(item.Id);
        if (qty != 0)
            throw new ArgumentException($"{item.Name} 还有库存 {qty:0.#####} {item.Unit}，不能直接改标准成本：请用重估日记账（存货 › 日记账 › 重估日记账）" +
                "计算存货价值、填重估后的单位成本并过账，过账时会把标准成本改成重估后的单位成本");
    }
}
