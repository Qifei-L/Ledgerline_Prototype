using Ledgerline.Domain.Reporting;

namespace Ledgerline.Domain.GeneralLedger;

/// 收发存汇总 row: one item's opening, receipts, issues and closing over a period. Quantity by item ledger entry date, value by
/// value entry posting date, variance excluded: the same basis as 存货估值, so the closing here equals that report on the end date.
public record MovementRow(Item Item, decimal OpenQty, decimal OpenValue, decimal InQty, decimal InValue, decimal OutQty, decimal OutValue)
{
    public decimal EndQty => OpenQty + InQty - OutQty;
    public decimal EndValue => OpenValue + InValue - OutValue;
}

/// 存货明细账 line: an item ledger entry with the value posted with it, or a later value posting on an entry (item charge,
/// invoice of a receipt, adjust cost, revaluation) with no quantity. DocId opens the document; Ref is the entry's own document
/// when the line is a later value posting.
public record StockCardLine(DateTime Date, string DocNo, int DocId, string What, string? Ref,
    decimal InQty, decimal InValue, decimal OutQty, decimal OutValue, decimal BalQty, decimal BalValue);

/// 库龄 row: an item's stock on hand as of a date split by age. BucketQty / BucketValue follow InventoryAgingBuckets plus one
/// last bucket for older stock.
public record StockAgingRow(Item Item, decimal Qty, decimal Value, decimal[] BucketQty, decimal[] BucketValue);

/// 商品销售毛利 row: an item's invoiced sales over a period, net of credit memos, and the cost of what those sales took out.
public record SalesMarginRow(Item Item, decimal Qty, decimal Revenue, decimal Cost)
{
    public decimal Margin => Revenue - Cost;
    public decimal? MarginPct => Revenue == 0m ? null : Margin / Revenue;
}

public partial class GlBook
{
    /// 库龄分段的上限天数（含）：0–30、31–60、61–90、91–180、181–365，最后一段是 365 天以上。
    public static readonly int[] InventoryAgingBuckets = [30, 60, 90, 180, 365];

    /// The item ledger entry a value entry belongs to; null for one on no entry.
    Ile? IleOf(ValueEntry v) => v.IleNo > 0 && v.IleNo <= Iles.Count ? Iles[v.IleNo - 1] : null;

    /// 收发存汇总: per item, opening before the period, receipts and issues in it (by the direction of the item ledger entry the value
    /// belongs to: a cost added later to a receipt is a receipt, a cost added later to a sale is an issue), and the closing.
    public List<MovementRow> InventoryMovement(DateTime from, DateTime to)
    {
        // 0 期初数量  1 期初金额  2 收入数量  3 收入金额  4 发出数量  5 发出金额
        var acc = new Dictionary<int, decimal[]>();
        decimal[] Row(int id) => acc.TryGetValue(id, out var r) ? r : acc[id] = new decimal[6];

        foreach (var e in Iles.Where(e => e.Date <= to))
        {
            var r = Row(e.ItemId);
            if (e.Date < from) r[0] += e.Qty;
            else if (e.Qty < 0) r[4] -= e.Qty;
            else r[2] += e.Qty;
        }
        foreach (var v in Values.Where(v => v.Date <= to && v.EntryType != ValueEntryType.Variance))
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

    /// 存货明细账 of one item over a period: the opening balance, then each movement with the running balance. Same basis as
    /// 收发存汇总, so the last balance equals that item's closing there.
    public (decimal OpenQty, decimal OpenValue, List<StockCardLine> Lines) StockCard(int itemId, DateTime from, DateTime to)
    {
        var openQty = Iles.Where(e => e.ItemId == itemId && e.Date < from).Sum(e => e.Qty);
        var openValue = Values.Where(v => v.ItemId == itemId && v.Date < from && v.EntryType != ValueEntryType.Variance).Sum(v => v.Amount);

        var vals = Values.Where(v => v.ItemId == itemId && v.Date >= from && v.Date <= to && v.EntryType != ValueEntryType.Variance && IleOf(v) != null).ToList();
        // A value entry posted by the entry's own document on the entry's own date is that movement's value; anything else is a later posting.
        bool Own(ValueEntry v) { var e = IleOf(v)!; return v.DocNo == e.DocNo && v.Date == e.Date; }
        var ownValue = vals.Where(Own).GroupBy(v => (int)v.IleNo).ToDictionary(g => g.Key, g => g.Sum(v => v.Amount));

        var raw = new List<(DateTime Date, int Order, int IleNo, Ile Ile, string DocNo, int DocId, string What, string? Ref, decimal Qty, decimal Value)>();
        foreach (var e in Iles.Where(e => e.ItemId == itemId && e.Date >= from && e.Date <= to))
            raw.Add((e.Date, 0, e.No, e, e.DocNo, e.DocId.Value, Doc(e.DocId)?.Kind.Text() ?? "", null, e.Qty, ownValue.GetValueOrDefault(e.No)));
        foreach (var g in vals.Where(v => !Own(v)).GroupBy(v => ((int)v.IleNo, v.DocNo, v.Date)))
        {
            var e = Iles[g.Key.Item1 - 1];
            var first = g.First();
            var what = first.EntryType == ValueEntryType.Revaluation ? "存货重估"
                : first.IsAdjustment ? "调整成本"
                : first.ChargeNo != null ? $"附加费 {first.ChargeNo}"
                : Doc(g.Key.DocNo)?.Kind.Text() ?? "成本变动";
            // An adjust-cost posting has no document of its own: it opens the document whose cost it corrects.
            // Its number is shown the way Adjust Cost names it today ("调整成本 SI-033"), whatever older books stored.
            var docId = first.IsAdjustment ? e.DocId.Value : Doc(g.Key.DocNo)?.Id ?? e.DocId.Value;
            var docNo = first.IsAdjustment ? $"调整成本 {e.DocNo}" : g.Key.DocNo;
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

    /// 库龄: each item's stock on hand as of a date (as 存货估值 has it), aged first-in-first-out: what is left is taken to be the
    /// latest receipts, newest first. Transfers between locations are not receipts here, so goods keep the age of their first
    /// arrival. Value per bucket is its quantity at the item's unit cost on that date; the buckets add up to 存货估值's value.
    public List<StockAgingRow> InventoryAging(DateTime asOf)
    {
        var kindOf = Docs.ToDictionary(d => d.Id, d => d.Kind);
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
            var receipts = Iles
                .Where(e => e.ItemId == r.Item.Id && e.Date <= asOf && e.Qty > 0 && kindOf.GetValueOrDefault(e.DocId.Value) != GlKind.Transfer)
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

    /// 商品销售毛利 over a period: revenue is the net amount (excluding tax, in LCY) of item lines on posted sales invoices and debit
    /// notes, less sales credit memos; quantity is invoiced less credited (a debit note changes the price, not the quantity); cost is
    /// the actual cost of the item ledger entries made by sales documents (invoices, shipments, credit memos, return receipts),
    /// posted in the period, adjust cost included.
    public List<SalesMarginRow> SalesMargin(DateTime from, DateTime to)
    {
        var qty = new Dictionary<int, decimal>();
        var revenue = new Dictionary<int, decimal>();
        var cost = new Dictionary<int, decimal>();

        foreach (var d in Docs.Where(d => d.Posted && d.Date >= from && d.Date <= to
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

        var kindOf = Docs.ToDictionary(d => d.Id, d => d.Kind);
        foreach (var v in Values.Where(v => v.Date >= from && v.Date <= to && v.EntryType != ValueEntryType.Variance))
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
