using System.Diagnostics;

namespace Ledgerline.Prototypes.GeneralLedger;

public record BulkReq(int Items = 10, int Documents = 10000, DateTime? From = null, DateTime? To = null, int Seed = 42);

/// One generated document, in posting order. Indexes point into the fixed lists below.
public record GenDoc(string Type, DateTime Date, int Contact, int Loc, int ToLoc, int Item, decimal Qty, decimal Price);

/// Generates a realistic mix: ~40% purchases, ~50% sales, ~5% transfers, ~5% adjustments;
/// about 2% of documents are entered late (backdated), so some sales go negative before the purchase arrives.
public static class Bulk
{
    static readonly string[] Locs = ["主仓库", "寄售仓", "分仓"];
    static readonly string[] Customers = ["客户01", "客户02", "客户03", "客户04", "客户05"];
    static readonly string[] Vendors = ["供应商01", "供应商02", "供应商03"];
    static readonly string[] Templates = ["钢材", "贵金属", "成品"];
    static string ItemName(int i) => $"商品{i + 1:00}";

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
                < 0.40 => new("purchase", date, rnd.Next(Vendors.Length), loc, 0, item, rnd.Next(10, 51), Vary(basePrice[item])),
                < 0.90 => new("sale", date, rnd.Next(Customers.Length), loc, 0, item, rnd.Next(5, 41), Vary(basePrice[item] * 1.3m)),
                < 0.95 => new("transfer", date, 0, loc, (loc + 1 + rnd.Next(2)) % 3, item, rnd.Next(1, 11), 0),
                _ => new("adjustment", date, 0, loc, 0, item, rnd.Next(1, 6) * (rnd.Next(2) == 0 ? -1 : 1), 0)
            };
            var late = rnd.NextDouble() < 0.02 ? rnd.Next(5, 61) : 0;
            list.Add((d, date.AddDays(late), k));
        }
        return list.OrderBy(x => x.PostKey).ThenBy(x => x.Index).Select(x => x.Doc).ToList();
    }

    /// Empty book with the demo's BC setup, plus a third location, more parties and generated items.
    static void Master(GlBook gl, int items)
    {
        Demo.DemoBook.Master(gl);
        var m = gl.M;
        GlOps.AddLocation(m, new("分仓"));
        GlOps.PutInventorySetup(m, new("分仓", "原材料", "1403"));
        GlOps.PutInventorySetup(m, new("分仓", "库存商品", "1405"));
        StandardCostSetup.Ensure(gl);
        for (var i = 0; i < Customers.Length; i++)
            GlOps.AddContact(m, i == 4
                ? new(Customers[i], GenBusPostingGroup: "出口", VatBusPostingGroup: "出口", CustomerPostingGroup: "国外客户")
                : new(Customers[i], GenBusPostingGroup: "国内", VatBusPostingGroup: "国内一般", CustomerPostingGroup: "国内客户"));
        foreach (var v in Vendors)
            GlOps.AddContact(m, new(v, GenBusPostingGroup: "国内", VatBusPostingGroup: "国内一般", VendorPostingGroup: "国内供应商"));
        for (var i = 0; i < items; i++)
            GlOps.AddItem(m, new(ItemName(i), Template: Templates[i % 3]));
    }

    /// Every document goes through the normal posting path.
    public static object Load(GlBook gl, BulkReq r, List<GenDoc> docs)
    {
        gl.Reset(true);
        gl.AllowFrom = r.From ?? new DateTime(2026, 1, 1);
        gl.AllowTo = r.To ?? new DateTime(2026, 11, 30);
        Master(gl, r.Items);
        var sw = Stopwatch.StartNew();
        var failed = new List<string>();
        foreach (var g in docs)
        {
            var line = new LineReq(ItemName(g.Item), g.Qty, g.Price, null, null, 0, 0, null);
            var party = g.Type == "purchase" ? Vendors[g.Contact] : g.Type == "sale" ? Customers[g.Contact] : null;
            var req = new DocReq(g.Type, g.Date, party, Locs[g.Loc], g.Type == "transfer" ? Locs[g.ToLoc] : null, [line]);
            // Purchases go through a purchase invoice draft (approved and posted); the rest posts directly.
            try { if (g.Type == "purchase") gl.PostPurchase(new(PurchDocType.Invoice, party!, g.Date, [line], Locs[g.Loc])); else GlOps.Post(gl, req); }
            catch (ArgumentException e) { if (failed.Count < 5) failed.Add(e.Message); }
        }
        var postMs = sw.ElapsedMilliseconds;
        sw.Restart();
        var pending = gl.PendingAdjustments().Count;
        return new
        {
            postMs, perDocMs = Math.Round((double)postMs / Math.Max(1, docs.Count), 3), failedExamples = failed,
            documents = gl.Docs.Count(d => d.Posted), glEntries = gl.Entries.Count, itemLedgerEntries = gl.Iles.Count,
            valueEntries = gl.Values.Count, pendingAdjustments = pending, pendingCheckMs = sw.ElapsedMilliseconds
        };
    }
}
