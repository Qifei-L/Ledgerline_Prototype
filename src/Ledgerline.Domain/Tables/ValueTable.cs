using Ledgerline.Domain.GeneralLedger;

namespace Ledgerline.Domain.Tables;

/// Value Entry. No = position.
public interface IValueTable : IAppendTable<ValueEntry>
{
    ValueEntry Get(int no);
    /// The value entries of one item ledger entry, ordered by No.
    IReadOnlyList<ValueEntry> OfIle(int ileNo);
    /// The value entries that belong to these item ledger entries, or to this document number.
    IReadOnlyList<ValueEntry> OfIlesOrDoc(HashSet<int> ileNos, string docNo);
    IReadOnlyList<ValueEntry> OfDocNo(string docNo);
    IReadOnlyList<ValueEntry> OfDocNos(ICollection<string> docNos);
    /// The value entries of an item, the date may be limited (both ends included).
    IReadOnlyList<ValueEntry> OfItem(int itemId, DateTime? from = null, DateTime? to = null);
    /// Revaluation entries (date <= upTo), the item may be limited (null = all).
    IReadOnlyList<ValueEntry> Revaluations(ICollection<int>? itemIds, DateTime? upTo);
    /// Date <= asOf.
    IReadOnlyList<ValueEntry> UpTo(DateTime asOf);
    /// Valuation date <= asOf.
    IReadOnlyList<ValueEntry> UpToValuation(DateTime asOf);
    /// Date within [from, to].
    IReadOnlyList<ValueEntry> Between(DateTime from, DateTime to);
    /// Item charge value entries (with an item charge no., not adjustments), the date may be limited.
    IReadOnlyList<ValueEntry> Charged(DateTime? from, DateTime? to);
    bool AnyOfCharge(string chargeNo);
    /// Value entries produced by Adjust Cost, the item may be limited.
    IReadOnlyList<ValueEntry> Adjustments(int? itemId);
    /// The filter of the value list page: belonging to these item ledger entries (null = no limit), or whose document number equals orDocNo; then by item, additional fee, date.
    IReadOnlyList<ValueEntry> Filter(HashSet<int>? ileNos, string? orDocNo, int? itemId, string? chargeNo, DateTime? from, DateTime? to);
    /// The first direct cost entry with a quantity of an item.
    ValueEntry? FirstDirectWithQty(int itemId);
    /// The amount total of each item (not including variance entries).
    Dictionary<int, decimal> AmountByItem();
    /// The invoiced quantity total of each item ledger entry (only those with an invoiced quantity), the date may be limited.
    Dictionary<int, decimal> InvoicedQtyByIle(DateTime? asOf);
    /// The inventory accounts that appear on value entries (distinct, in order of first appearance, including 0).
    List<int> InvAccounts();
    /// The amount total of each (item ledger entry, inventory account), not including variance entries; when itemIds is not null only those items' are counted. (the actual posted amount of cost adjustment)
    Dictionary<(int Ile, int Acc), decimal> ActualByIleAccount(ICollection<int>? itemIds);
    /// The cost total, expected cost total (only those not 0) and invoiced quantity total (only those not 0) of these item ledger entries, by entry number.
    (Dictionary<int, decimal> Cost, Dictionary<int, decimal> Expected, Dictionary<int, decimal> Invoiced) SumsByIle(ICollection<int> ileNos);
    /// The cost posted directly on the entries of these items (direct cost + indirect cost, not including adjustments) and the indirect cost among it, by item ledger entry number (used by cost replay, without reading the whole table).
    (Dictionary<int, decimal> Direct, Dictionary<int, decimal> Indirect) DirectCostsOf(ICollection<int> itemIds);
}

public sealed class MemValueTable : MemAppendTable<ValueEntry>, IValueTable
{
    public (Dictionary<int, decimal> Cost, Dictionary<int, decimal> Expected, Dictionary<int, decimal> Invoiced) SumsByIle(ICollection<int> ileNos)
    {
        Dictionary<int, decimal> cost = new(), exp = new(), inv = new();
        foreach (var v in Rows.Where(v => ileNos.Contains(v.IleNo.Value)))
        {
            cost[v.IleNo] = cost.GetValueOrDefault(v.IleNo) + v.Amount;
            if (v.ExpectedAmount != 0) exp[v.IleNo] = exp.GetValueOrDefault(v.IleNo) + v.ExpectedAmount;
            if (v.InvoicedQty != 0) inv[v.IleNo] = inv.GetValueOrDefault(v.IleNo) + v.InvoicedQty;
        }
        return (cost, exp, inv);
    }
    public (Dictionary<int, decimal> Direct, Dictionary<int, decimal> Indirect) DirectCostsOf(ICollection<int> itemIds)
    {
        Dictionary<int, decimal> direct = new(), indirect = new();
        foreach (var v in Rows)
        {
            if (v.IsAdjustment || v.EntryType is not (ValueEntryType.DirectCost or ValueEntryType.IndirectCost) || !itemIds.Contains(v.ItemId.Value)) continue;
            direct[v.IleNo] = direct.GetValueOrDefault(v.IleNo) + v.Amount;
            if (v.EntryType == ValueEntryType.IndirectCost) indirect[v.IleNo] = indirect.GetValueOrDefault(v.IleNo) + v.Amount;
        }
        return (direct, indirect);
    }
    public IReadOnlyList<ValueEntry> OfIle(int ileNo) => Rows.Where(v => v.IleNo.Value == ileNo).ToList();
    public IReadOnlyList<ValueEntry> OfIlesOrDoc(HashSet<int> ileNos, string docNo) => Rows.Where(v => ileNos.Contains(v.IleNo.Value) || v.DocNo == docNo).ToList();
    public IReadOnlyList<ValueEntry> OfDocNo(string docNo) => Rows.Where(v => v.DocNo == docNo).ToList();
    public IReadOnlyList<ValueEntry> OfDocNos(ICollection<string> docNos) => Rows.Where(v => docNos.Contains(v.DocNo)).ToList();
    public IReadOnlyList<ValueEntry> Revaluations(ICollection<int>? itemIds, DateTime? upTo) =>
        Rows.Where(v => v.EntryType == ValueEntryType.Revaluation && (upTo == null || v.Date <= upTo.Value) && (itemIds == null || itemIds.Contains(v.ItemId.Value))).ToList();
    public IReadOnlyList<ValueEntry> OfItem(int itemId, DateTime? from = null, DateTime? to = null) =>
        Rows.Where(v => v.ItemId.Value == itemId && (from == null || v.Date >= from) && (to == null || v.Date <= to)).ToList();
    public IReadOnlyList<ValueEntry> UpTo(DateTime asOf) => Rows.Where(v => v.Date <= asOf).ToList();
    public IReadOnlyList<ValueEntry> UpToValuation(DateTime asOf) => Rows.Where(v => v.ValuationDate <= asOf).ToList();
    public IReadOnlyList<ValueEntry> Between(DateTime from, DateTime to) => Rows.Where(v => v.Date >= from && v.Date <= to).ToList();
    public IReadOnlyList<ValueEntry> Charged(DateTime? from, DateTime? to) =>
        Rows.Where(v => v.ChargeNo != null && !v.IsAdjustment && (from == null || v.Date >= from) && (to == null || v.Date <= to)).ToList();
    public bool AnyOfCharge(string chargeNo) => Rows.Any(v => v.ChargeNo == chargeNo);
    public IReadOnlyList<ValueEntry> Adjustments(int? itemId) => Rows.Where(v => v.IsAdjustment && (itemId == null || v.ItemId.Value == itemId)).ToList();
    public IReadOnlyList<ValueEntry> Filter(HashSet<int>? ileNos, string? orDocNo, int? itemId, string? chargeNo, DateTime? from, DateTime? to) =>
        Rows.Where(v => (ileNos == null || ileNos.Contains(v.IleNo.Value) || (orDocNo != null && v.DocNo == orDocNo)) && (itemId == null || v.ItemId.Value == itemId)
            && (chargeNo == null || v.ChargeNo == chargeNo) && (from == null || v.Date >= from) && (to == null || v.Date <= to)).ToList();
    public ValueEntry? FirstDirectWithQty(int itemId) =>
        Rows.FirstOrDefault(v => v.ItemId.Value == itemId && v.EntryType == ValueEntryType.DirectCost && v.IleQty > 0);
    public Dictionary<int, decimal> AmountByItem()
    {
        var d = new Dictionary<int, decimal>();
        foreach (var v in Rows)
            if (v.EntryType != ValueEntryType.Variance)
                d[v.ItemId] = d.GetValueOrDefault(v.ItemId) + v.Amount;
        return d;
    }
    public Dictionary<int, decimal> InvoicedQtyByIle(DateTime? asOf)
    {
        var d = new Dictionary<int, decimal>();
        foreach (var v in Rows)
            if (v.InvoicedQty != 0 && (asOf == null || v.Date <= asOf)) d[v.IleNo] = d.GetValueOrDefault(v.IleNo) + v.InvoicedQty;
        return d;
    }
    public List<int> InvAccounts() => Rows.Select(v => (int)v.InvAccountId).Distinct().ToList();
    public Dictionary<(int Ile, int Acc), decimal> ActualByIleAccount(ICollection<int>? itemIds) =>
        Rows.Where(v => v.EntryType != ValueEntryType.Variance && (itemIds == null || itemIds.Contains(v.ItemId.Value)))
            .GroupBy(v => ((int)v.IleNo, (int)v.InvAccountId)).ToDictionary(g => g.Key, g => g.Sum(v => v.Amount));
}
