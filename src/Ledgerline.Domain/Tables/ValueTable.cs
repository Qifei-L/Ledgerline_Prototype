using Ledgerline.Domain.GeneralLedger;

namespace Ledgerline.Domain.Tables;

/// 价值分录（Value Entry）。No = 位置。
public interface IValueTable : IAppendTable<ValueEntry>
{
    ValueEntry Get(int no);
    /// 某条商品分类账分录的价值分录，按 No 排。
    IReadOnlyList<ValueEntry> OfIle(int ileNo);
    /// 属于这些商品分类账分录，或属于这个单号的价值分录。
    IReadOnlyList<ValueEntry> OfIlesOrDoc(HashSet<int> ileNos, string docNo);
    IReadOnlyList<ValueEntry> OfDocNo(string docNo);
    IReadOnlyList<ValueEntry> OfDocNos(ICollection<string> docNos);
    /// 某商品的价值分录，可限日期（含两端）。
    IReadOnlyList<ValueEntry> OfItem(int itemId, DateTime? from = null, DateTime? to = null);
    /// 重估分录（日期 ≤ upTo），可限商品（null = 全部）。
    IReadOnlyList<ValueEntry> Revaluations(ICollection<int>? itemIds, DateTime? upTo);
    /// 日期 ≤ asOf。
    IReadOnlyList<ValueEntry> UpTo(DateTime asOf);
    /// 估值日期 ≤ asOf。
    IReadOnlyList<ValueEntry> UpToValuation(DateTime asOf);
    /// 日期在 [from, to]。
    IReadOnlyList<ValueEntry> Between(DateTime from, DateTime to);
    /// 附加费价值分录（有附加费编号、不是调整），可限日期。
    IReadOnlyList<ValueEntry> Charged(DateTime? from, DateTime? to);
    bool AnyOfCharge(string chargeNo);
    /// 调整成本产生的价值分录，可限商品。
    IReadOnlyList<ValueEntry> Adjustments(int? itemId);
    /// 价值列表页的筛选：属于这些商品分类账分录（null = 不限），或单号等于 orDocNo；再按商品、附加费、日期。
    IReadOnlyList<ValueEntry> Filter(HashSet<int>? ileNos, string? orDocNo, int? itemId, string? chargeNo, DateTime? from, DateTime? to);
    /// 某商品第一条有数量的直接成本分录。
    ValueEntry? FirstDirectWithQty(int itemId);
    /// 每个商品的金额合计（不含差异分录）。
    Dictionary<int, decimal> AmountByItem();
    /// 每条商品分类账分录的已开票数量合计（只含有已开票数量的），可限日期。
    Dictionary<int, decimal> InvoicedQtyByIle(DateTime? asOf);
    /// 价值分录上出现过的存货科目（去重、按首次出现，含 0）。
    List<int> InvAccounts();
    /// 每（商品分类账分录、存货科目）的金额合计，不含差异分录；itemIds 不为 null 时只算这些商品的。（成本调整的实际过账额）
    Dictionary<(int Ile, int Acc), decimal> ActualByIleAccount(ICollection<int>? itemIds);
    /// 这些商品分类账分录的成本合计、预期成本合计（只含不为 0 的）、已开票数量合计（只含不为 0 的），按分录号。
    (Dictionary<int, decimal> Cost, Dictionary<int, decimal> Expected, Dictionary<int, decimal> Invoiced) SumsByIle(ICollection<int> ileNos);
    /// 这些商品的分录上直接过账的成本（直接成本 + 间接成本，不含调整）和其中的间接成本，按商品分类账分录号（成本重放用，不必读整张表）。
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
