using Ledgerline.Domain.GeneralLedger;

namespace Ledgerline.Domain.Tables;

/// 商品分类账分录列表页的筛选；null = 不限。
public sealed record IleQuery(string? DocNo = null, int? ItemId = null, int? LocationId = null, DateTime? From = null, DateTime? To = null);

/// 预收货 / 预发货 / 退货类分录的来源。
public enum IleOrigin { Receipt, Shipment, ReturnReceipt, ReturnShipment }

/// 商品分类账（Item Ledger Entry）。No = 位置。
public interface IIleTable : IAppendTable<Ile>
{
    /// 按号取；号不在范围内抛 ArgumentOutOfRangeException（和以前 List 下标一样）。
    Ile Get(int no);
    IReadOnlyList<Ile> OfDoc(int docId);
    IReadOnlyList<Ile> OfDocNo(string docNo);
    bool AnyOfDoc(int docId);
    /// 单据有没有入库（Qty > 0）的分录。
    bool AnyInboundOfDoc(int docId);
    int CountOfDocNo(string docNo, DateTime? date = null);
    bool AnyOfItem(int itemId);
    /// 有来源分录（SourceIleNos 非空：装配 / 生产的产出）的分录，按号排。
    IReadOnlyList<Ile> WithSources();
    /// 有分录的商品号（去重）。
    IReadOnlyList<int> ItemIds();
    /// 冲销 / 退回类分录：ApplyFromIle 指向 srcIleNo 的分录。
    IReadOnlyList<Ile> AppliedFrom(int srcIleNo);
    /// 某商品的分录（按 No 排），可限日期（含两端）。
    IReadOnlyList<Ile> OfItem(int itemId, DateTime? from = null, DateTime? to = null);
    /// 某商品在 from 之前的数量合计。
    decimal QtyOfItemBefore(int itemId, DateTime from);
    /// 日期 ≤ asOf 的分录。
    IReadOnlyList<Ile> UpTo(DateTime asOf);
    /// 某仓库、日期 ≤ asOf 的分录。
    IReadOnlyList<Ile> AtLocation(int locationId, DateTime asOf);
    /// 列表页：按筛选取行（按 No 排）。
    IReadOnlyList<Ile> Filter(IleQuery f);
    /// 入库（Qty > 0）的分录。
    IReadOnlyList<Ile> Inbound();
    /// 预收货 / 预发货 / 退货分录，日期 ≤ asOf（收货类 Qty > 0，发货类 Qty < 0）。
    IReadOnlyList<Ile> FromOrigin(IleOrigin origin, DateTime asOf);
    /// 有固定金额的入库分录，可限单号。
    IReadOnlyList<Ile> WithFixedAmount(string? docNo = null);
    /// 数量合计：商品、可选仓库、可选批号、可选序列号。
    decimal Qty(int itemId, int? locationId = null, string? lotNo = null, string? serialNo = null);
    /// 每个商品的数量合计，可限仓库。
    Dictionary<int, decimal> QtyByItem(int? locationId = null);
    /// 每个（商品，仓库）的数量合计。
    Dictionary<(int Item, int Location), decimal> QtyByItemLocation();
    /// 每个（仓库，商品）不为零的数量合计，按首次出现的顺序。
    List<(int Location, int Item, decimal Qty)> NonZeroStock();
    /// 分录上出现过的应计科目（非 0、去重、按首次出现）；receiptOnly 只看预收货分录。
    List<int> AccrualAccounts(bool receiptOnly);
    /// 分录上出现过的过渡科目（去重、按首次出现，含 0）。
    List<int> InterimAccounts();
}

public sealed class MemIleTable : MemAppendTable<Ile>, IIleTable
{
    public IReadOnlyList<Ile> OfDoc(int docId) => Rows.Where(e => e.DocId.Value == docId).ToList();
    public IReadOnlyList<Ile> OfDocNo(string docNo) => Rows.Where(e => e.DocNo == docNo).ToList();
    public bool AnyOfDoc(int docId) => Rows.Any(e => e.DocId.Value == docId);
    public bool AnyInboundOfDoc(int docId) => Rows.Any(e => e.DocId.Value == docId && e.Qty > 0m);
    public int CountOfDocNo(string docNo, DateTime? date = null) => Rows.Count(e => e.DocNo == docNo && (date == null || e.Date == date));
    public bool AnyOfItem(int itemId) => Rows.Any(e => e.ItemId.Value == itemId);
    public IReadOnlyList<Ile> WithSources() => Rows.Where(e => e.SourceIleNos is { Count: > 0 }).ToList();
    public IReadOnlyList<int> ItemIds() => Rows.Select(e => e.ItemId.Value).Distinct().ToList();
    public IReadOnlyList<Ile> AppliedFrom(int srcIleNo) => Rows.Where(e => e.ApplyFromIle == srcIleNo).ToList();
    public IReadOnlyList<Ile> OfItem(int itemId, DateTime? from = null, DateTime? to = null) =>
        Rows.Where(e => e.ItemId.Value == itemId && (from == null || e.Date >= from) && (to == null || e.Date <= to)).ToList();
    public decimal QtyOfItemBefore(int itemId, DateTime from) => Rows.Where(e => e.ItemId.Value == itemId && e.Date < from).Sum(e => e.Qty);
    public IReadOnlyList<Ile> UpTo(DateTime asOf) => Rows.Where(e => e.Date <= asOf).ToList();
    public IReadOnlyList<Ile> AtLocation(int locationId, DateTime asOf) => Rows.Where(e => e.LocationId.Value == locationId && e.Date <= asOf).ToList();
    public IReadOnlyList<Ile> Filter(IleQuery f) => Rows.Where(e => (f.DocNo == null || e.DocNo == f.DocNo) && (f.ItemId == null || e.ItemId.Value == f.ItemId)
        && (f.LocationId == null || e.LocationId.Value == f.LocationId) && (f.From == null || e.Date >= f.From) && (f.To == null || e.Date <= f.To)).ToList();
    public IReadOnlyList<Ile> Inbound() => Rows.Where(e => e.Qty > 0m).ToList();
    public IReadOnlyList<Ile> FromOrigin(IleOrigin origin, DateTime asOf) => origin switch
    {
        IleOrigin.Receipt => Rows.Where(e => e.FromReceipt && e.Qty > 0 && e.Date <= asOf).ToList(),
        IleOrigin.Shipment => Rows.Where(e => e.FromShipment && e.Qty < 0 && e.Date <= asOf).ToList(),
        IleOrigin.ReturnReceipt => Rows.Where(e => e.FromReturnReceipt && e.Qty > 0 && e.Date <= asOf).ToList(),
        _ => Rows.Where(e => e.FromReturnShipment && e.Qty < 0 && e.Date <= asOf).ToList(),
    };
    public IReadOnlyList<Ile> WithFixedAmount(string? docNo = null) => Rows.Where(e => e.FixedAmount != null && e.Qty > 0 && (docNo == null || e.DocNo == docNo)).ToList();
    public decimal Qty(int itemId, int? locationId = null, string? lotNo = null, string? serialNo = null) =>
        Rows.Where(e => e.ItemId.Value == itemId && (locationId == null || e.LocationId.Value == locationId)
            && (lotNo == null || e.LotNo == lotNo) && (serialNo == null || e.SerialNo == serialNo)).Sum(e => e.Qty);
    public Dictionary<int, decimal> QtyByItem(int? locationId = null) =>
        Rows.Where(e => locationId == null || e.LocationId.Value == locationId).GroupBy(e => e.ItemId.Value).ToDictionary(g => g.Key, g => g.Sum(e => e.Qty));
    public Dictionary<(int Item, int Location), decimal> QtyByItemLocation() =>
        Rows.GroupBy(e => (e.ItemId.Value, e.LocationId.Value)).ToDictionary(g => g.Key, g => g.Sum(e => e.Qty));
    public List<(int Location, int Item, decimal Qty)> NonZeroStock() =>
        Rows.GroupBy(e => (e.LocationId, e.ItemId)).Select(g => ((int)g.Key.LocationId, (int)g.Key.ItemId, g.Sum(e => e.Qty))).Where(x => x.Item3 != 0).ToList();
    public List<int> AccrualAccounts(bool receiptOnly) =>
        Rows.Where(e => !receiptOnly || e.FromReceipt).Select(e => (int)e.AccrualAccountId).Where(a => a != 0).Distinct().ToList();
    public List<int> InterimAccounts() => Rows.Select(e => (int)e.InterimAccountId).Distinct().ToList();
}
