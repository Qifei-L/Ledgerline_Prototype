using Ledgerline.Domain.GeneralLedger;

namespace Ledgerline.Domain.Tables;

/// The filter of the item ledger entry list page; null = no limit.
public sealed record IleQuery(string? DocNo = null, int? ItemId = null, int? LocationId = null, DateTime? From = null, DateTime? To = null);

/// The source of pre-receipt / pre-shipment / return entries.
public enum IleOrigin { Receipt, Shipment, ReturnReceipt, ReturnShipment }

/// Item Ledger Entry. No = position.
public interface IIleTable : IAppendTable<Ile>
{
    /// Get by number; a number out of range throws ArgumentOutOfRangeException (same as the earlier List index).
    Ile Get(int no);
    IReadOnlyList<Ile> OfDoc(int docId);
    IReadOnlyList<Ile> OfDocNo(string docNo);
    bool AnyOfDoc(int docId);
    /// Whether the document has an inbound entry (Qty > 0).
    bool AnyInboundOfDoc(int docId);
    int CountOfDocNo(string docNo, DateTime? date = null);
    bool AnyOfItem(int itemId);
    /// Entries with source entries (SourceIleNos not empty: assembly / production output), ordered by number.
    IReadOnlyList<Ile> WithSources();
    /// The item ids that have entries (distinct).
    IReadOnlyList<int> ItemIds();
    /// Reversal / return entries: entries whose ApplyFromIle points to srcIleNo.
    IReadOnlyList<Ile> AppliedFrom(int srcIleNo);
    /// The entries of an item (ordered by No), the date may be limited (both ends included).
    IReadOnlyList<Ile> OfItem(int itemId, DateTime? from = null, DateTime? to = null);
    /// The total quantity of an item before from.
    decimal QtyOfItemBefore(int itemId, DateTime from);
    /// Entries dated <= asOf.
    IReadOnlyList<Ile> UpTo(DateTime asOf);
    /// Entries of a warehouse dated <= asOf.
    IReadOnlyList<Ile> AtLocation(int locationId, DateTime asOf);
    /// List page: fetch rows by the filter (ordered by No).
    IReadOnlyList<Ile> Filter(IleQuery f);
    /// Inbound entries (Qty > 0).
    IReadOnlyList<Ile> Inbound();
    /// Pre-receipt / pre-shipment / return entries, dated <= asOf (receipt kinds Qty > 0, shipment kinds Qty < 0).
    IReadOnlyList<Ile> FromOrigin(IleOrigin origin, DateTime asOf);
    /// Inbound entries with a fixed amount, the document number may be limited.
    IReadOnlyList<Ile> WithFixedAmount(string? docNo = null);
    /// Quantity total: item, optional warehouse, optional lot, optional serial.
    decimal Qty(int itemId, int? locationId = null, string? lotNo = null, string? serialNo = null);
    /// The quantity total of each item, the warehouse may be limited.
    Dictionary<int, decimal> QtyByItem(int? locationId = null);
    /// The quantity total of each (item, warehouse).
    Dictionary<(int Item, int Location), decimal> QtyByItemLocation();
    /// The non-zero quantity total of each (warehouse, item), in the order of first appearance.
    List<(int Location, int Item, decimal Qty)> NonZeroStock();
    /// The accrual accounts that appear on entries (non-0, distinct, in order of first appearance); receiptOnly looks only at pre-receipt entries.
    List<int> AccrualAccounts(bool receiptOnly);
    /// The interim accounts that appear on entries (distinct, in order of first appearance, including 0).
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
