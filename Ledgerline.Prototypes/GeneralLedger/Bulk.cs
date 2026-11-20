using System.Diagnostics;
using Ledgerline.Prototypes.InventoryBuckets;

namespace Ledgerline.Prototypes.GeneralLedger;

public record BulkReq(int Items = 10, int Documents = 10000, DateTime? From = null, DateTime? To = null, int Seed = 42, string? Model = "both");

/// One generated document, in posting order. Indexes point into the fixed master lists below.
public record GenDoc(string Type, DateTime Date, int Contact, int Loc, int ToLoc, int Item, decimal Qty, decimal Price);

/// Generates the same realistic mix for both models: ~40% purchases, ~50% sales, ~5% transfers, ~5% adjustments;
/// about 2% of documents are entered late (backdated), so some sales go negative before the purchase arrives.
public static class Bulk
{
    static readonly string[] Locs = ["主仓库", "寄售仓", "分仓"];
    static readonly (string Name, string Bpg, string Btg)[] Parties =
    [
        ("客户01", "国内", "国内一般"), ("客户02", "国内", "国内一般"), ("客户03", "国内", "国内一般"), ("客户04", "国内", "国内一般"),
        ("客户05", "出口", "出口"), ("供应商01", "国内", "国内一般"), ("供应商02", "国内", "国内一般"), ("供应商03", "国内", "国内一般")
    ];
    static string ItemName(int i) => $"商品{i + 1:00}";
    static string Category(int i) => (i % 3) switch { 0 => "钢材", 1 => "贵金属", _ => "成品" };

    public static List<GenDoc> Generate(BulkReq r)
    {
        var rnd = new Random(r.Seed);
        var from = r.From ?? new DateTime(2026, 1, 1);
        var to = r.To ?? new DateTime(2026, 11, 30);
        var days = (to - from).Days;
        var basePrice = Enumerable.Range(0, r.Items).Select(_ => Math.Round(50 + (decimal)rnd.NextDouble() * 4950, 2)).ToArray();
        decimal Vary(decimal p) => Math.Round(p * (0.9m + 0.2m * (decimal)rnd.NextDouble()), 2, MidpointRounding.AwayFromZero);

        var list = new List<(GenDoc Doc, DateTime PostKey, int Index)>();
        for (var k = 0; k < r.Documents; k++)
        {
            var date = from.AddDays(rnd.Next(days + 1));
            var item = rnd.Next(r.Items);
            var loc = rnd.NextDouble() < 0.7 ? 0 : rnd.Next(1, 3);
            var roll = rnd.NextDouble();
            GenDoc d = roll switch
            {
                < 0.40 => new("purchase", date, 5 + rnd.Next(3), loc, 0, item, rnd.Next(10, 51), Vary(basePrice[item])),
                < 0.90 => new("sale", date, rnd.Next(5), loc, 0, item, rnd.Next(5, 41), Vary(basePrice[item] * 1.3m)),
                < 0.95 => new("transfer", date, 0, loc, (loc + 1 + rnd.Next(2)) % 3, item, rnd.Next(1, 11), 0),
                _ => new("adjustment", date, 0, loc, 0, item, rnd.Next(1, 6) * (rnd.Next(2) == 0 ? -1 : 1), 0)
            };
            var late = rnd.NextDouble() < 0.02 ? rnd.Next(5, 61) : 0;
            list.Add((d, date.AddDays(late), k));
        }
        return list.OrderBy(x => x.PostKey).ThenBy(x => x.Index).Select(x => x.Doc).ToList();
    }

    /// The same master data in any book: locations, parties, buckets with export / consignment cells, items.
    static void Master(Book m, int items)
    {
        foreach (var l in Locs) GlOps.AddLocation(m, new(l));
        foreach (var (n, bpg, btg) in Parties) GlOps.AddContact(m, new(n, bpg, btg));
        GlOps.PutBucket(m, new("posting", "一般存货", null, null, null, null, null, null, null, [new("出口", "600102", null, null, null, null, null)]));
        GlOps.PutBucket(m, new("inventory", "库存商品", null, null, null, null, null, null, null, [new("寄售仓", null, null, null, null, "1406", null)]));
        GlOps.PutBucket(m, new("tax", "一般 13%", null, null, null, null, null, null, null, [new("出口", null, null, null, null, null, "EXP0")]));
        GlOps.PutBucket(m, new("posting", "钢材", null, "600103", "640103", "1401", "1901", null, null, [new("出口", "600102", null, null, null, null, null)]));
        GlOps.PutBucket(m, new("inventory", "原材料", null, null, null, null, null, "1403", null, [new("寄售仓", null, null, null, null, "1406", null)]));
        GlOps.PutBucket(m, new("costing", "贵金属先进先出", "fifo", null, null, null, null, null, null, null));
        for (var i = 0; i < items; i++)
        {
            var cat = Category(i);
            BucketNames? b = cat switch
            {
                "钢材" => new(null, "钢材", "原材料", null),
                "贵金属" => new("贵金属先进先出", null, "原材料", null),
                _ => null
            };
            GlOps.AddItem(m, new(ItemName(i), "件", cat, b));
        }
    }

    /// Append-only G/L: every document goes through the normal posting path.
    public static object LoadGl(GlBook gl, BulkReq r, List<GenDoc> docs)
    {
        gl.Reset(true);
        gl.AllowFrom = r.From ?? new DateTime(2026, 1, 1);
        gl.AllowTo = r.To ?? new DateTime(2026, 11, 30);
        Master(gl.M, r.Items);
        var sw = Stopwatch.StartNew();
        var failed = 0;
        foreach (var g in docs)
        {
            var line = new LineReq(ItemName(g.Item), g.Qty, g.Price, null, null, 0, 0, null);
            var req = new DocReq(g.Type, g.Date, g.Type is "purchase" or "sale" ? Parties[g.Contact].Name : null,
                Locs[g.Loc], g.Type == "transfer" ? Locs[g.ToLoc] : null, [line]);
            try { GlOps.Post(gl, req); } catch (ArgumentException) { failed++; }
        }
        var postMs = sw.ElapsedMilliseconds;
        sw.Restart();
        var pending = gl.PendingAdjustments().Count;
        return new
        {
            model = "总账（只追加）", postMs, perDocMs = Math.Round((double)postMs / Math.Max(1, docs.Count), 3), failed,
            documents = gl.Docs.Count(d => d.Posted), glEntries = gl.Entries.Count, itemLedgerEntries = gl.Iles.Count,
            valueEntries = gl.Values.Count, pendingAdjustments = pending, pendingCheckMs = sw.ElapsedMilliseconds
        };
    }

    /// Editable model: documents are saved, then the whole book is replayed once.
    public static object LoadInv(Book b, BulkReq r, List<GenDoc> docs)
    {
        b.ResetEmpty();
        b.EnableInventory();
        Master(b, r.Items);
        var items = Enumerable.Range(0, r.Items).Select(i => b.Items.First(x => x.Name == ItemName(i))).ToArray();
        var locs = Locs.Select(n => b.Locations.First(l => l.Name == n).Id).ToArray();
        var parties = Parties.Select(p => b.Contacts.First(c => c.Name == p.Name)).ToArray();
        // No bucket change documents exist yet, so default tax codes can be looked up once.
        var tax = new Dictionary<(int, int), int>();
        int Tax(int item, int contact) => tax.TryGetValue((item, contact), out var t) ? t
            : tax[(item, contact)] = b.DefaultTaxCode(items[item], parties[contact]);
        var counters = new Dictionary<string, int>();
        string No(string p) => $"{p}-{(counters[p] = counters.GetValueOrDefault(p) + 1):000}";

        foreach (var g in docs)
        {
            var kind = g.Type switch { "purchase" => DocKind.Purchase, "sale" => DocKind.Sale, "transfer" => DocKind.Transfer, _ => DocKind.Adjustment };
            var d = new Doc
            {
                Id = b.NextId(), Seq = b.NextSeq(), Kind = kind, Date = g.Date,
                No = No(kind switch { DocKind.Purchase => "PB", DocKind.Sale => "SI", DocKind.Transfer => "TR", _ => "ADJ" }),
                ContactId = g.Type is "purchase" or "sale" ? parties[g.Contact].Id : 0,
                LocationId = locs[g.Loc], ToLocationId = g.Type == "transfer" ? locs[g.ToLoc] : 0,
                Lines = [new DocLine { ItemId = items[g.Item].Id, Qty = g.Qty, Price = g.Price,
                    TaxCodeId = g.Type is "purchase" or "sale" ? Tax(g.Item, g.Contact) : 0 }]
            };
            b.Docs.Add(d);
        }
        var sw = Stopwatch.StartNew();
        b.Recalc();
        return new { model = "存货（可改可删、往后重算）", replayMs = sw.ElapsedMilliseconds, documents = b.Docs.Count, movements = b.Movements.Count };
    }

    /// Save or delete in the editable model and count what the forward replay changed.
    public static object TimedInv(Book b, Action change)
    {
        var before = b.Movements.ToDictionary(m => (m.DocId, m.LineNo, m.LocationId, m.Qty > 0), m => (m.Cost, m.Residual));
        var sw = Stopwatch.StartNew();
        change();
        var ms = sw.ElapsedMilliseconds;
        // Existing movements whose cost the replay rewrote (the new or deleted document itself not counted).
        var changed = b.Movements.Where(m => before.TryGetValue((m.DocId, m.LineNo, m.LocationId, m.Qty > 0), out var v) && v != (m.Cost, m.Residual)).ToList();
        return new { ms, movementsChanged = changed.Count, documentsWithChangedCost = changed.Select(m => m.DocId).Distinct().Count() };
    }
}
