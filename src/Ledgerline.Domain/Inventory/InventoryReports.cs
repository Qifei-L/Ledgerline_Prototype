using Ledgerline.Domain.Reporting;

namespace Ledgerline.Domain.GeneralLedger;

/// Inventory movement summary row: one item's opening, receipts, issues and closing over a period. Quantity by item ledger entry date, value by
/// value entry posting date, variance excluded: the same basis as inventory valuation, so the closing here equals that report on the end date.
public record MovementRow(Item Item, decimal OpenQty, decimal OpenValue, decimal InQty, decimal InValue, decimal OutQty, decimal OutValue)
{
    public decimal EndQty => OpenQty + InQty - OutQty;
    public decimal EndValue => OpenValue + InValue - OutValue;
}

/// Inventory detail ledger line: an item ledger entry with the value posted with it, or a later value posting on an entry (item charge,
/// invoice of a receipt, adjust cost, revaluation) with no quantity. DocId opens the document; Ref is the entry's own document
/// when the line is a later value posting.
public record StockCardLine(DateTime Date, string DocNo, int DocId, string What, string? Ref,
    decimal InQty, decimal InValue, decimal OutQty, decimal OutValue, decimal BalQty, decimal BalValue);

/// Aging row: an item's stock on hand as of a date split by age. BucketQty / BucketValue follow InventoryAgingBuckets plus one
/// last bucket for older stock.
public record StockAgingRow(Item Item, decimal Qty, decimal Value, decimal[] BucketQty, decimal[] BucketValue);

/// Item sales margin row: an item's invoiced sales over a period, net of credit memos, and the cost of what those sales took out.
public record SalesMarginRow(Item Item, decimal Qty, decimal Revenue, decimal Cost)
{
    public decimal Margin => Revenue - Cost;
    public decimal? MarginPct => Revenue == 0m ? null : Margin / Revenue;
}

public partial class GlBook
{
    /// Upper limits (inclusive) in days of the aging buckets: 0-30, 31-60, 61-90, 91-180, 181-365, and the last bucket is over 365 days.
    public static readonly int[] InventoryAgingBuckets = [30, 60, 90, 180, 365];

    /// The item ledger entry a value entry belongs to; null for one on no entry.
    Ile? IleOf(ValueEntry v) => Iles.Find(v.IleNo);

    /// Inventory movement summary: per item, opening before the period, receipts and issues in it (by the direction of the item ledger entry the value
    /// belongs to: a cost added later to a receipt is a receipt, a cost added later to a sale is an issue), and the closing.
    public List<MovementRow> InventoryMovement(DateTime from, DateTime to)
    {
        // 0 opening quantity  1 opening value  2 receipt quantity  3 receipt value  4 issue quantity  5 issue value
        var acc = new Dictionary<int, decimal[]>();
        decimal[] Row(int id) => acc.TryGetValue(id, out var r) ? r : acc[id] = new decimal[6];

        foreach (var e in Iles.UpTo(to))
        {
            var r = Row(e.ItemId);
            if (e.Date < from) r[0] += e.Qty;
            else if (e.Qty < 0) r[4] -= e.Qty;
            else r[2] += e.Qty;
        }
        foreach (var v in Values.UpTo(to).Where(v => v.EntryType != ValueEntryType.Variance))
        {
            var r = Row(v.ItemId);
            if (v.Date < from) r[1] += v.Amount;
            else if (IleOf(v) is { Qty: < 0 }) r[5] -= v.Amount;
            else r[3] += v.Amount;
        }

        return acc.Where(kv => kv.Value.Any(n => n != 0m))
            .Select(kv => new MovementRow(M.ItemById(kv.Key)!, kv.Value[0], kv.Value[1], kv.Value[2], kv.Value[3], kv.Value[4], kv.Value[5]))
            .OrderBy(r => r.Item.No, StringComparer.Ordinal)
            .ToList();
    }

    /// Inventory detail ledger of one item over a period: the opening balance, then each movement with the running balance. Same basis as
    /// the inventory movement summary, so the last balance equals that item's closing there.
    public (decimal OpenQty, decimal OpenValue, List<StockCardLine> Lines) StockCard(int itemId, DateTime from, DateTime to)
    {
        var openQty = Iles.QtyOfItemBefore(itemId, from);
        var openValue = Values.OfItem(itemId).Where(v => v.Date < from && v.EntryType != ValueEntryType.Variance).Sum(v => v.Amount);

        var vals = Values.OfItem(itemId).Where(v => v.Date >= from && v.Date <= to && v.EntryType != ValueEntryType.Variance && IleOf(v) != null).ToList();
        // A value entry posted by the entry's own document on the entry's own date is that movement's value; anything else is a later posting.
        bool Own(ValueEntry v) { var e = IleOf(v)!; return v.DocNo == e.DocNo && v.Date == e.Date; }
        var ownValue = vals.Where(Own).GroupBy(v => (int)v.IleNo).ToDictionary(g => g.Key, g => g.Sum(v => v.Amount));

        var raw = new List<(DateTime Date, int Order, int IleNo, Ile Ile, string DocNo, int DocId, string What, string? Ref, decimal Qty, decimal Value)>();
        foreach (var e in Iles.OfItem(itemId, from, to))
            raw.Add((e.Date, 0, e.No, e, e.DocNo, e.DocId.Value, Doc(e.DocId)?.Kind.Text() ?? "", null, e.Qty, ownValue.GetValueOrDefault(e.No)));
        foreach (var g in vals.Where(v => !Own(v)).GroupBy(v => ((int)v.IleNo, v.DocNo, v.Date)))
        {
            var e = Iles.Get(g.Key.Item1);
            var first = g.First();
            var what = first.EntryType == ValueEntryType.Revaluation ? L.T("Inventory revaluation")
                : first.IsAdjustment ? L.T("Adjust cost")
                : first.ChargeNo != null ? L.T("Item charge {0}", first.ChargeNo)
                : Doc(g.Key.DocNo)?.Kind.Text() ?? L.T("Cost change");
            // An adjust-cost posting has no document of its own: it opens the document whose cost it corrects.
            // Its number is shown the way Adjust Cost names it today ("Adjust cost SI-033"), whatever older books stored.
            var docId = first.IsAdjustment ? e.DocId.Value : Doc(g.Key.DocNo)?.Id ?? e.DocId.Value;
            var docNo = first.IsAdjustment ? L.T("Adjust cost {0}", e.DocNo) : g.Key.DocNo;
            raw.Add((g.Key.Date, 1, e.No, e, docNo, docId, what, first.IsAdjustment ? null : e.DocNo, 0m, g.Sum(v => v.Amount)));
        }

        var lines = new List<StockCardLine>();
        decimal balQty = openQty, balValue = openValue;
        foreach (var x in raw.OrderBy(x => x.Date).ThenBy(x => x.Order).ThenBy(x => x.IleNo))
        {
            var outbound = x.Ile.Qty < 0;
            balQty += x.Qty;
            balValue += x.Value;
            lines.Add(new StockCardLine(x.Date, x.DocNo, x.DocId, x.What, x.Ref,
                outbound ? 0m : x.Qty, outbound ? 0m : x.Value,
                outbound ? -x.Qty : 0m, outbound ? -x.Value : 0m,
                balQty, balValue));
        }
        return (openQty, openValue, lines);
    }

    /// Aging: each item's stock on hand as of a date (as inventory valuation has it), aged first-in-first-out: what is left is taken to be the
    /// latest receipts, newest first. Transfers between locations are not receipts here, so goods keep the age of their first
    /// arrival. Value per bucket is its quantity at the item's unit cost on that date; the buckets add up to inventory valuation's value.
    public List<StockAgingRow> InventoryAging(DateTime asOf)
    {
        var kindOf = Docs.ScanAll().ToDictionary(d => d.Id, d => d.Kind);
        var n = InventoryAgingBuckets.Length + 1;
        int Bucket(DateTime received)
        {
            var days = (asOf.Date - received.Date).Days;
            for (var i = 0; i < InventoryAgingBuckets.Length; i++)
                if (days <= InventoryAgingBuckets[i]) return i;
            return n - 1;
        }

        var rows = new List<StockAgingRow>();
        foreach (var r in InventoryValuation(asOf).Where(r => r.Qty > 0))
        {
            var bq = new decimal[n];
            var left = r.Qty;
            var receipts = Iles.OfItem(r.Item.Id, null, asOf)
                .Where(e => e.Qty > 0 && kindOf.GetValueOrDefault(e.DocId.Value) != GlKind.Transfer)
                .OrderByDescending(e => e.Date).ThenByDescending(e => e.No);
            foreach (var e in receipts)
            {
                if (left <= 0) break;
                var take = Math.Min(left, e.Qty);
                bq[Bucket(e.Date)] += take;
                left -= take;
            }
            // Stock with no receipt to date it (opened by a transfer or a negative balance made good) counts as the oldest.
            if (left > 0) bq[n - 1] += left;

            var unit = r.Total / r.Qty;
            var bv = bq.Select(q => RoundLcy(q * unit)).ToArray();
            // Rounding goes to the bucket holding the most, so the buckets add up to the item's value.
            var biggest = Array.IndexOf(bq, bq.Max());
            bv[biggest] += r.Total - bv.Sum();
            rows.Add(new StockAgingRow(r.Item, r.Qty, r.Total, bq, bv));
        }
        return rows;
    }

    /// Item sales margin over a period: revenue is the net amount (excluding tax, in LCY) of item lines on posted sales invoices and debit
    /// notes, less sales credit memos; quantity is invoiced less credited (a debit note changes the price, not the quantity); cost is
    /// the actual cost of the item ledger entries made by sales documents (invoices, shipments, credit memos, return receipts),
    /// posted in the period, adjust cost included.
    public List<SalesMarginRow> SalesMargin(DateTime from, DateTime to)
    {
        var qty = new Dictionary<int, decimal>();
        var revenue = new Dictionary<int, decimal>();
        var cost = new Dictionary<int, decimal>();

        foreach (var d in Docs.Posted().Where(d => d.Date >= from && d.Date <= to
                     && d.Kind is GlKind.SalesInvoice or GlKind.SalesDebitNote or GlKind.SalesCreditMemo))
        {
            var sign = d.Kind == GlKind.SalesCreditMemo ? -1m : 1m;
            foreach (var l in d.Lines.Where(l => !l.ItemId.IsNone && l.ChargeNo == null))
            {
                revenue[l.ItemId] = revenue.GetValueOrDefault(l.ItemId) + sign * l.NetAmount;
                if (d.Kind != GlKind.SalesDebitNote)
                    qty[l.ItemId] = qty.GetValueOrDefault(l.ItemId) + sign * Math.Abs(l.Qty);
            }
        }

        var kindOf = Docs.ScanAll().ToDictionary(d => d.Id, d => d.Kind);
        foreach (var v in Values.Between(from, to).Where(v => v.EntryType != ValueEntryType.Variance))
        {
            if (IleOf(v) is not { } e) continue;
            var kind = kindOf.GetValueOrDefault(e.DocId.Value, GlKind.Journal);
            if (kind is GlKind.SalesInvoice or GlKind.SalesShipment or GlKind.SalesCreditMemo or GlKind.SalesReturnReceipt)
                cost[v.ItemId] = cost.GetValueOrDefault(v.ItemId) - v.ActualAmount;
        }

        return revenue.Keys.Union(cost.Keys).Union(qty.Keys)
            .Select(id => new SalesMarginRow(M.ItemById(id)!, qty.GetValueOrDefault(id), revenue.GetValueOrDefault(id), cost.GetValueOrDefault(id)))
            .Where(r => r.Qty != 0m || r.Revenue != 0m || r.Cost != 0m)
            .OrderBy(r => r.Item.No, StringComparer.Ordinal)
            .ToList();
    }
}
