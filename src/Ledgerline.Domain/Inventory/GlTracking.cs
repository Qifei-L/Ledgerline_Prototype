using Ledgerline.Domain.Reporting;

namespace Ledgerline.Domain.GeneralLedger;

/// One tracking assignment on a line: a lot (with expiry) or a serial, and its quantity.
public record TrackReq(string? Lot = null, string? Serial = null, DateTime? Expiry = null, decimal Qty = 1);

public record TrackPart(decimal Qty, string? Lot, string? Serial, DateTime? Expiry);

/// 追踪 (Item Tracking): lots and serials on item ledger entries.
public partial class GlBook
{
    /// Quantity on hand for a lot / serial (optionally at one location).
    public decimal Remaining(int itemId, string? lot, string? serial, int? locationId = null) =>
        ItemIles(itemId).Where(e => e.LotNo == lot && e.SerialNo == serial && (locationId == null || e.LocationId == locationId)).Sum(e => e.Qty);

    /// Lots / serials with stock, per location, earliest expiry first.
    public List<(string? Lot, string? Serial, int Location, decimal Qty, DateTime? Expiry)> OnHand(int itemId) =>
        ItemIles(itemId).Where(e => e.LotNo != null || e.SerialNo != null)
            .GroupBy(e => (e.LotNo, e.SerialNo, Location: (int)e.LocationId))
            .Select(g => (g.Key.LotNo, g.Key.SerialNo, g.Key.Location, g.Sum(e => e.Qty), g.Max(e => e.Expiry)))
            .Where(x => x.Item4 != 0)
            .OrderBy(x => x.Item5 ?? DateTime.MaxValue).ThenBy(x => x.LotNo).ThenBy(x => x.SerialNo).ToList();

    /// Split one line into tracked parts. Inbound must name every lot / serial; outbound serials must be named,
    /// outbound lots are picked by earliest expiry (FEFO) when none is given.
    public List<TrackPart> TrackingParts(Item item, decimal qty, bool inbound, int locationId, List<TrackReq>? given)
    {
        var t = item.Tracking;
        if (t == TrackingCode.None) return [new(qty, null, null, null)];
        var sign = Math.Sign(qty);
        var total = Math.Abs(qty);
        var loc = M.LocName(locationId);

        if (given is { Count: > 0 })
        {
            if (given.Sum(x => x.Qty) != total) throw new ArgumentException($"商品 {item.Name} 的追踪数量 {given.Sum(x => x.Qty):0.###} 和行数量 {total:0.###} 不一致");
            foreach (var g in given)
            {
                if (t.UsesLot() && string.IsNullOrEmpty(g.Lot)) throw new ArgumentException($"商品 {item.Name} 需要批号");
                if (t == TrackingCode.Serial && (string.IsNullOrEmpty(g.Serial) || g.Qty != 1)) throw new ArgumentException($"商品 {item.Name} 需要序列号，每个序列号数量为 1");
                if (inbound && t == TrackingCode.LotExpiry && g.Expiry == null) throw new ArgumentException($"商品 {item.Name} 的批号 {g.Lot} 需要到期日");
                if (inbound && t == TrackingCode.Serial && Remaining(item.Id, null, g.Serial) > 0) throw new ArgumentException($"序列号 {g.Serial} 已经在库");
                if (!inbound && !StockChecksOff)
                {
                    var left = Remaining(item.Id, t.UsesLot() ? g.Lot : null, t == TrackingCode.Serial ? g.Serial : null, locationId);
                    if (left < g.Qty) throw new ArgumentException($"{(t == TrackingCode.Serial ? $"序列号 {g.Serial}" : $"批号 {g.Lot}")} 在 {loc} 只剩 {left:0.###}");
                }
            }
            return given.Select(g => new TrackPart(sign * g.Qty, t.UsesLot() ? g.Lot : null, t == TrackingCode.Serial ? g.Serial : null,
                inbound ? g.Expiry : ExpiryOf(item.Id, g.Lot))).ToList();
        }

        if (inbound) throw new ArgumentException($"商品 {item.Name} 需要{t.Text()}（采购和盘盈要写明）");
        if (t == TrackingCode.Serial) throw new ArgumentException($"商品 {item.Name} 需要指定序列号");
        // FEFO: earliest expiry first, at this location.
        var parts = new List<TrackPart>();
        foreach (var lot in OnHand(item.Id).Where(x => x.Location == locationId && x.Qty > 0))
        {
            if (total == 0) break;
            var take = Math.Min(total, lot.Qty);
            parts.Add(new(sign * take, lot.Lot, null, lot.Expiry));
            total -= take;
        }
        if (total > 0 && StockChecksOff) parts.Add(new(sign * total, null, null, null));
        else if (total > 0)
        {
            var have = Math.Abs(qty) - total;
            throw new ArgumentException(locationId == 0
                ? $"{item.Name} 按批号出库，要先选仓库"
                : $"{item.Name} 库存不足：{loc} 可用 {have:0.###}，本单需要 {Math.Abs(qty):0.###}");
        }
        return parts;
    }

    DateTime? ExpiryOf(int itemId, string? lot) => lot == null ? null : ItemIles(itemId).Where(e => e.LotNo == lot).Max(e => e.Expiry);
}
