namespace Ledgerline.Domain.GeneralLedger;

public record ItemStats(decimal Sales, decimal Cogs, decimal QtySold, decimal QtyBought)
{
    public decimal Profit => Sales - Cogs;
    public decimal? Margin => Sales == 0 ? null : Profit / Sales;
}

/// Item card figures, computed from the posted ledgers.
public partial class GlBook
{
    /// Unit cost: the current average (stock value / quantity) for inventory items; else the last direct cost.
    public decimal UnitCost(Item i)
    {
        if (i.Type != ItemType.Inventory) return LastDirectCost(i);
        var q = ItemQty(i.Id);
        return q > 0 ? Math.Round(ItemValue(i.Id) / q, 4, MidpointRounding.AwayFromZero) : LastDirectCost(i);
    }

    /// Last direct cost: the price on the most recent purchase invoice line (by posting date, then entry order).
    public decimal LastDirectCost(Item i) => LastDirectCosts().GetValueOrDefault(i.Id);

    // Last purchase price per item, recomputed when documents change.
    Dictionary<int, decimal>? _lastCost;
    (int, int, int) _lastCostKey = (-1, -1, -1);
    public Dictionary<int, decimal> LastDirectCosts()
    {
        if (_lastCost != null && _lastCostKey == (Docs.Count, Registers.Count, _version)) return _lastCost;
        var d = new Dictionary<int, decimal>();
        foreach (var doc in Docs.PostedOfKind(GlKind.PurchaseInvoice).OrderBy(x => x.Date).ThenBy(x => x.RegisterNo))
            foreach (var l in doc.Lines) d[l.ItemId] = l.Price;
        _lastCostKey = (Docs.Count, Registers.Count, _version);
        return _lastCost = d;
    }

    /// Cost is adjusted: no pending cost adjustment for this item.
    public bool CostAdjusted(Item i) => PendingAdjustments().All(p => p.Ile.ItemId != i.Id);

    /// The price a sales line gets when none is given: per the item's price / profit calculation.
    public decimal EffectivePrice(Item i) => i.PriceCalc == PriceProfitCalc.PriceFromProfit && i.ProfitPercent < 100
        ? Money.Round(UnitCost(i) / (1 - i.ProfitPercent / 100))
        : i.UnitPrice;

    /// The item card's sales price on a document in a currency. The card's price is in LCY, so a foreign-currency document
    /// gets it at the document's rate (the typed one, else the rate table's on the date); an LCY document keeps it.
    public decimal EffectivePriceIn(Item i, string currency, DateTime date, decimal? rate = null) =>
        LcyPriceIn(EffectivePrice(i), currency, date, rate);

    /// A price or cost kept in LCY (item card, last direct cost, standard cost) on a document in a currency: divided by the
    /// document's rate and rounded in that currency, as ResolvePurchasePrice converts costs. An LCY document keeps it.
    public decimal LcyPriceIn(decimal lcy, string currency, DateTime date, decimal? rate = null) =>
        currency == "" ? lcy : RoundIn(currency, lcy / DocRate(currency, date, rate));

    /// The cost a purchase line starts with when no price list applies: last direct cost, else standard cost, in the
    /// document's currency.
    public decimal CardCostIn(Item i, string currency, DateTime date, decimal? rate = null) =>
        LcyPriceIn(LastDirectCost(i) > 0m ? LastDirectCost(i) : i.StandardCost, currency, date, rate);

    /// The profit % shown on the card: derived from price and cost when profit = price - cost.
    public decimal ShownProfitPercent(Item i) => i.PriceCalc == PriceProfitCalc.ProfitFromPrice && i.UnitPrice != 0
        ? Math.Round((i.UnitPrice - UnitCost(i)) / i.UnitPrice * 100, 2, MidpointRounding.AwayFromZero)
        : i.ProfitPercent;

    /// Statistics: sales, COGS, quantities, from posted documents and value entries in [from, to].
    public ItemStats Stats(Item i, DateTime from, DateTime to)
    {
        decimal sales = 0, sold = 0, bought = 0;
        var saleDocs = new HashSet<int>();
        foreach (var d in Docs.PostedBetween(from, to))
            foreach (var l in d.Lines.Where(l => l.ItemId == i.Id))
            {
                var net = LineAmount(Math.Abs(l.Qty), l.Price, l.LineDiscountPct, Money.Decimals);
                switch (d.Kind)
                {
                    case GlKind.SalesInvoice: sales += net; sold += l.Qty; saleDocs.Add(d.Id); break;
                    case GlKind.SalesCreditMemo: sales -= net; sold -= l.Qty; saleDocs.Add(d.Id); break;
                    case GlKind.PurchaseInvoice: bought += l.Qty; break;
                    case GlKind.PurchaseCreditMemo: bought -= l.Qty; break;
                }
            }
        // COGS: value entries (including later cost adjustments) of the sales documents' item ledger entries.
        var cogs = -Values.OfItem(i.Id).Where(v => saleDocs.Contains(Iles.Get(v.IleNo).DocId)).Sum(v => v.Amount);
        return new(sales, cogs, sold, bought);
    }
}
