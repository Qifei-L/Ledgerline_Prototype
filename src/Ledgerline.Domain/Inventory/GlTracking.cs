using Ledgerline.Domain.Reporting;

namespace Ledgerline.Domain.GeneralLedger;

/// One tracking assignment on a line: a lot (with expiry) or a serial, and its quantity.
public record TrackReq(string? Lot = null, string? Serial = null, DateTime? Expiry = null, decimal Qty = 1);

public record TrackPart(decimal Qty, string? Lot, string? Serial, DateTime? Expiry);

/// Tracking (Item Tracking): lots and serials on item ledger entries.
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
            if (given.Sum(x => x.Qty) != total) throw new ArgumentException(L.T("Tracking quantity {1:0.###} of item {0} does not match the line quantity {2:0.###}", item.Name, given.Sum(x => x.Qty), total));
            foreach (var g in given)
            {
                if (t.UsesLot() && string.IsNullOrEmpty(g.Lot)) throw new ArgumentException(L.T("Item {0} needs a lot no.", item.Name));
                if (t == TrackingCode.Serial && (string.IsNullOrEmpty(g.Serial) || g.Qty != 1)) throw new ArgumentException(L.T("Item {0} needs a serial no., with quantity 1 per serial no.", item.Name));
                if (inbound && t == TrackingCode.LotExpiry && g.Expiry == null) throw new ArgumentException(L.T("Lot no. {1} of item {0} needs an expiry date", item.Name, g.Lot));
                if (inbound && t == TrackingCode.Serial && Remaining(item.Id, null, g.Serial) > 0) throw new ArgumentException(L.T("Serial no. {0} is already in stock", g.Serial));
                if (!inbound && !StockChecksOff)
                {
                    var left = Remaining(item.Id, t.UsesLot() ? g.Lot : null, t == TrackingCode.Serial ? g.Serial : null, locationId);
                    if (left < g.Qty) throw new ArgumentException(L.T("Only {2:0.###} of {0} is left in {1}", (t == TrackingCode.Serial ? L.T("Serial no. {0}", g.Serial) : L.T("Lot no. {0}", g.Lot)), loc, left));
                }
            }
            return given.Select(g => new TrackPart(sign * g.Qty, t.UsesLot() ? g.Lot : null, t == TrackingCode.Serial ? g.Serial : null,
                inbound ? g.Expiry : ExpiryOf(item.Id, g.Lot))).ToList();
        }

        if (inbound) throw new ArgumentException(L.T("Item {0} needs {1} (required for purchases and count surpluses)", item.Name, t.Text()));
        if (t == TrackingCode.Serial) throw new ArgumentException(L.T("Item {0} needs a serial no.", item.Name));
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
                ? L.T("{0} is issued by lot no.: select a warehouse first", item.Name)
                : L.T("Insufficient stock of {0}: {1} available {2:0.###}, this document needs {3:0.###}", item.Name, loc, have, Math.Abs(qty)));
        }
        return parts;
    }

    DateTime? ExpiryOf(int itemId, string? lot) => lot == null ? null : ItemIles(itemId).Where(e => e.LotNo == lot).Max(e => e.Expiry);
}
