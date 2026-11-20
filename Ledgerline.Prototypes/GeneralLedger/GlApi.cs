using Ledgerline.Prototypes.InventoryBuckets;

namespace Ledgerline.Prototypes.GeneralLedger;

/// Local JSON API for the append-only G/L. No auth (prototype, local only).
public static class GlApi
{
    /// Run a write under one lock; domain errors become { "error": "..." }.
    static IResult Do(GlBook gl, Func<object> f)
    {
        lock (gl)
        {
            try { return Results.Ok(f()); }
            catch (ArgumentException e) { return Results.BadRequest(new { error = e.Message }); }
        }
    }

    static object DocOut(GlBook gl, GlDoc d) => new
    {
        no = d.No, type = d.Kind.Text(), date = d.Date.ToString("yyyy-MM-dd"),
        contact = gl.M.ContactById(d.ContactId)?.Name, location = d.LocationId == 0 ? null : gl.M.LocName(d.LocationId),
        toLocation = d.ToLocationId == 0 ? null : gl.M.LocName(d.ToLocationId),
        corrects = d.AppliesToDocId == 0 ? null : gl.Doc(d.AppliesToDocId)?.No, correctedBy = gl.CorrectedBy(d)?.No,
        register = d.RegisterNo,
        lines = d.Lines.Select(l => new
        {
            item = gl.M.ItemById(l.ItemId)?.Name, qty = l.Qty, price = l.Price, tax = gl.M.Tax(l.TaxCodeId)?.Code,
            account = l.AccountId == 0 ? null : gl.M.AccLabel(l.AccountId), debit = l.Debit, credit = l.Credit
        }),
        entries = gl.Entries.Where(e => e.DocId == d.Id).Select(e => EntryOut(gl, e))
    };

    static object EntryOut(GlBook gl, GlEntry e) => new
    {
        no = e.No, date = e.Date.ToString("yyyy-MM-dd"), doc = e.DocNo, account = gl.M.AccLabel(e.AccountId),
        debit = e.Debit, credit = e.Credit, contact = gl.M.ContactById(e.ContactId)?.Name,
        location = e.LocationId == 0 ? null : gl.M.LocName(e.LocationId), memo = e.Memo, source = e.Source, register = e.RegisterNo
    };

    /// Post through the domain and report how long it took and how much was appended.
    static object Timed(GlBook gl, Func<GlDoc> post)
    {
        var e0 = gl.Entries.Count; var v0 = gl.Values.Count;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var d = post();
        return new { ms = sw.ElapsedMilliseconds, glEntriesAppended = gl.Entries.Count - e0, valueEntriesAppended = gl.Values.Count - v0, document = DocOut(gl, d) };
    }

    /// A document for the editable inventory prototype, from the same request shape.
    static Doc InvDoc(Book b, DocReq r)
    {
        var kind = r.Type switch
        {
            "purchase" => DocKind.Purchase, "sale" => DocKind.Sale, "adjustment" => DocKind.Adjustment, "transfer" => DocKind.Transfer,
            _ => throw new ArgumentException($"单据类型看不懂：{r.Type}")
        };
        var d = new Doc { Kind = kind, Date = r.Date, LocationId = b.Locations.FirstOrDefault()?.Id ?? 0 };
        d.No = b.NextNo(kind switch { DocKind.Purchase => "PB", DocKind.Sale => "SI", DocKind.Transfer => "TR", _ => "ADJ" });
        if (r.Location != null) d.LocationId = GlOps.Named(b.Locations, l => l.Name, r.Location, "仓库").Id;
        if (r.ToLocation != null) d.ToLocationId = GlOps.Named(b.Locations, l => l.Name, r.ToLocation, "仓库").Id;
        if (r.Contact != null) d.ContactId = GlOps.Named(b.Contacts, c => c.Name, r.Contact, "往来方").Id;
        foreach (var l in r.Lines)
        {
            var item = GlOps.FindItem(b, l.Item ?? throw new ArgumentException("行要有商品"));
            d.Lines.Add(new DocLine { ItemId = item.Id, Qty = l.Qty, Price = l.Price, TaxCodeId = b.DefaultTaxCode(item, b.ContactById(d.ContactId)) });
        }
        return d;
    }

    public static void MapGlApi(this WebApplication app)
    {
        var api = app.MapGroup("/api");

        // ---------- write ----------
        api.MapPost("/reset", (GlBook gl, ResetReq? r) => Do(gl, () =>
        {
            gl.Reset(r?.Empty ?? false);
            return new { book = r?.Empty == true ? "空账（只有基础设置）" : "演示账簿" };
        }));
        api.MapPost("/accounts", (GlBook gl, AccountReq r) => Do(gl, () => GlOps.AddAccount(gl.M, r).Label));
        api.MapPost("/locations", (GlBook gl, LocationReq r) => Do(gl, () => GlOps.AddLocation(gl.M, r).Name));
        api.MapPost("/contacts", (GlBook gl, ContactReq r) => Do(gl, () => GlOps.AddContact(gl.M, r).Name));
        api.MapPost("/buckets", (GlBook gl, BucketReq r) => Do(gl, () => GlOps.PutBucket(gl.M, r).Name));
        api.MapPost("/items", (GlBook gl, ItemReq r) => Do(gl, () =>
        {
            var i = GlOps.AddItem(gl.M, r);
            return new { item = i.Name, buckets = Enum.GetValues<BucketKind>().ToDictionary(k => k.Text(), k => gl.M.ItemBucket(i, k)?.Name) };
        }));
        api.MapPut("/items/{name}/buckets", (GlBook gl, string name, BucketNames r) => Do(gl, () =>
        {
            var i = GlOps.FindItem(gl.M, name);
            GlOps.SetBuckets(gl.M, i, r);
            return new { item = i.Name, buckets = Enum.GetValues<BucketKind>().ToDictionary(k => k.Text(), k => gl.M.ItemBucket(i, k)?.Name), note = "只影响以后过账" };
        }));
        api.MapPost("/documents", (GlBook gl, DocReq r) => Do(gl, () => Timed(gl, () => GlOps.Post(gl, r))));
        api.MapPost("/documents/{no}/reverse", (GlBook gl, string no, ReverseReq? r) => Do(gl, () => Timed(gl, () => GlOps.Reverse(gl, no, r))));
        api.MapPost("/adjust-cost", (GlBook gl) => Do(gl, () =>
        {
            var e0 = gl.Entries.Count;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var n = gl.AdjustCost();
            return new { ms = sw.ElapsedMilliseconds, valueEntriesAppended = n, glEntriesAppended = gl.Entries.Count - e0, register = n == 0 ? (int?)null : gl.Registers.Last().No };
        }));

        // ---------- bulk and the editable model ----------
        api.MapPost("/bulk", (GlBook gl, Book inv, BulkReq? r) => Do(gl, () =>
        {
            r ??= new BulkReq();
            var docs = Bulk.Generate(r);
            var model = r.Model ?? "both";
            object? g = null, i = null;
            if (model is "both" or "gl") g = Bulk.LoadGl(gl, r, docs);
            if (model is "both" or "inv") lock (inv) i = Bulk.LoadInv(inv, r, docs);
            return new { gl = g, inv = i };
        }));
        api.MapPost("/inv/documents", (GlBook gl, Book inv, DocReq r) => Do(gl, () =>
        {
            lock (inv)
            {
                var d = InvDoc(inv, r);
                return new { no = d.No, result = Bulk.TimedInv(inv, () => inv.SaveDoc(d)) };
            }
        }));
        api.MapDelete("/inv/documents/{no}", (GlBook gl, Book inv, string no) => Do(gl, () =>
        {
            lock (inv)
            {
                var d = inv.Docs.FirstOrDefault(x => x.No == no) ?? throw new ArgumentException($"找不到单据：{no}");
                return new { no, result = Bulk.TimedInv(inv, () => inv.DeleteDoc(d.Id)) };
            }
        }));
        api.MapPut("/periods", (GlBook gl, PeriodReq r) => Do(gl, () =>
        {
            GlOps.SetPeriod(gl, r);
            return new { from = gl.AllowFrom.ToString("yyyy-MM-dd"), to = gl.AllowTo.ToString("yyyy-MM-dd") };
        }));

        // ---------- read ----------
        api.MapGet("/gl-entries", (GlBook gl, string? account, string? doc) => Do(gl, () => gl.Entries
            .Where(e => account == null || gl.M.Acc(e.AccountId)?.Code == account)
            .Where(e => doc == null || e.DocNo == doc)
            .Select(e => EntryOut(gl, e)).ToList()));
        api.MapGet("/trial-balance", (GlBook gl, DateTime? asOf) => Do(gl, () =>
        {
            var bal = gl.Balances(asOf ?? DateTime.MaxValue).Where(kv => kv.Value != 0).OrderBy(kv => gl.M.Acc(kv.Key)?.Code).ToList();
            return new
            {
                asOf = asOf?.ToString("yyyy-MM-dd"),
                accounts = bal.Select(kv => new { account = gl.M.AccLabel(kv.Key), debit = Math.Max(kv.Value, 0), credit = Math.Max(-kv.Value, 0) }),
                totalDebit = bal.Where(x => x.Value > 0).Sum(x => x.Value),
                totalCredit = bal.Where(x => x.Value < 0).Sum(x => -x.Value)
            };
        }));
        api.MapGet("/item-ledger", (GlBook gl, string item) => Do(gl, () =>
        {
            var i = GlOps.FindItem(gl.M, item);
            return new
            {
                item = i.Name, qty = gl.ItemQty(i.Id), value = gl.ItemValue(i.Id),
                valueByAccount = gl.ItemValueByAccount(i.Id).Where(kv => kv.Value != 0).ToDictionary(kv => gl.M.AccLabel(kv.Key), kv => kv.Value),
                entries = gl.Iles.Where(e => e.ItemId == i.Id).Select(e => new
                {
                    no = e.No, date = e.Date.ToString("yyyy-MM-dd"), doc = e.DocNo, location = gl.M.LocName(e.LocationId), qty = e.Qty,
                    account = gl.M.AccLabel(e.InvAccountId),
                    values = gl.Values.Where(v => v.IleNo == e.No).Select(v => new
                    {
                        no = v.No, date = v.Date.ToString("yyyy-MM-dd"), amount = v.Amount, account = gl.M.AccLabel(v.InvAccountId),
                        adjustment = v.IsAdjustment
                    })
                })
            };
        }));
        api.MapGet("/documents", (GlBook gl) => Do(gl, () => gl.Docs.Where(d => d.Posted)
            .Select(d => new { no = d.No, type = d.Kind.Text(), date = d.Date.ToString("yyyy-MM-dd"), correctedBy = gl.CorrectedBy(d)?.No }).ToList()));
        api.MapGet("/documents/{no}", (GlBook gl, string no) => Do(gl, () =>
            DocOut(gl, gl.Doc(no) ?? throw new ArgumentException($"找不到单据：{no}"))));
        api.MapGet("/registers", (GlBook gl) => Do(gl, () => gl.Registers.Select(r => new { no = r.No, what = r.What, from = r.From, to = r.To }).ToList()));
    }
}
