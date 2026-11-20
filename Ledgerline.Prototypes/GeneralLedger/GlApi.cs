using Ledgerline.Prototypes.InventoryBuckets;

namespace Ledgerline.Prototypes.GeneralLedger;

/// Local JSON API for the append-only G/L. No auth (prototype, local only).
public static class GlApi
{
    /// Run under one lock; domain errors become { "error": "..." }.
    static IResult Do(GlBook gl, Func<object> f)
    {
        lock (gl)
        {
            try { return Results.Ok(f()); }
            catch (ArgumentException e) { return Results.BadRequest(new { error = e.Message }); }
        }
    }

    /// A write: like Do, then the whole book is saved to data/book.json (also after a refused write, harmlessly).
    static IResult W(GlBook gl, Func<object> f)
    {
        lock (gl)
        {
            var r = Do(gl, f);
            GlStore.Save(gl);
            return r;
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

    static object Settings(GlBook gl) => new
    {
        showReversed = gl.ShowReversed, allowFrom = gl.AllowFrom.ToString("yyyy-MM-dd"), allowTo = gl.AllowTo.ToString("yyyy-MM-dd")
    };

    static object RegOut(GlBook gl, GlRegister r) => new
    {
        register = r.No, what = r.What, from = r.From, to = r.To,
        entries = gl.Entries.Skip(r.From - 1).Take(r.To - r.From + 1).Select(e => EntryOut(gl, e))
    };

    static object EntryOut(GlBook gl, GlEntry e) => new
    {
        no = e.No, date = e.Date.ToString("yyyy-MM-dd"), doc = e.DocNo, account = gl.M.AccLabel(e.AccountId),
        debit = e.Debit, credit = e.Credit, contact = gl.M.ContactById(e.ContactId)?.Name,
        location = e.LocationId == 0 ? null : gl.M.LocName(e.LocationId), memo = e.Memo, source = e.Source, register = e.RegisterNo,
        dept = e.Dept, project = e.Project, transaction = e.TransactionNo,
        reversedBy = e.ReversedByNo == 0 ? (int?)null : e.ReversedByNo, reversalOf = e.ReversalOfNo == 0 ? (int?)null : e.ReversalOfNo,
        closing = e.Closing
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
        api.MapPost("/reset", (GlBook gl, ResetReq? r) => W(gl, () =>
        {
            gl.Reset(r?.Empty ?? false);
            return new { book = r?.Empty == true ? "空账（只有基础设置）" : "演示账簿" };
        }));
        api.MapPost("/accounts", (GlBook gl, AccountReq r) => W(gl, () => GlOps.AddGlAccount(gl, r).Label));
        api.MapPost("/locations", (GlBook gl, LocationReq r) => W(gl, () => GlOps.AddLocation(gl.M, r).Name));
        api.MapPost("/contacts", (GlBook gl, ContactReq r) => W(gl, () =>
        {
            var c = GlOps.AddContact(gl.M, r);
            if (r.Dept != null || r.Project != null) gl.ContactDims[c.Id] = (r.Dept, r.Project);
            return c.Name;
        }));
        api.MapPost("/buckets", (GlBook gl, BucketReq r) => W(gl, () => GlOps.PutBucket(gl.M, r).Name));
        api.MapPost("/items", (GlBook gl, ItemReq r) => W(gl, () =>
        {
            var i = GlOps.AddItem(gl.M, r);
            if (r.Dept != null || r.Project != null) gl.ItemDims[i.Id] = (r.Dept, r.Project);
            return new { item = i.Name, buckets = Enum.GetValues<BucketKind>().ToDictionary(k => k.Text(), k => gl.M.ItemBucket(i, k)?.Name) };
        }));
        api.MapPut("/items/{name}/buckets", (GlBook gl, string name, BucketNames r) => W(gl, () =>
        {
            var i = GlOps.FindItem(gl.M, name);
            GlOps.SetBuckets(gl.M, i, r);
            return new { item = i.Name, buckets = Enum.GetValues<BucketKind>().ToDictionary(k => k.Text(), k => gl.M.ItemBucket(i, k)?.Name), note = "只影响以后过账" };
        }));
        api.MapPost("/documents", (GlBook gl, DocReq r) => W(gl, () => Timed(gl, () => GlOps.Post(gl, r))));
        api.MapPost("/documents/{no}/reverse", (GlBook gl, string no, ReverseReq? r) => W(gl, () => Timed(gl, () => GlOps.Reverse(gl, no, r))));
        api.MapPost("/adjust-cost", (GlBook gl) => W(gl, () =>
        {
            var e0 = gl.Entries.Count;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var n = gl.AdjustCost();
            return new { ms = sw.ElapsedMilliseconds, valueEntriesAppended = n, glEntriesAppended = gl.Entries.Count - e0, register = n == 0 ? (int?)null : gl.Registers.Last().No };
        }));

        api.MapGet("/settings", (GlBook gl) => Do(gl, () => Settings(gl)));
        api.MapPut("/settings", (GlBook gl, SettingsReq r) => W(gl, () =>
        {
            if (r.ShowReversed is { } v) gl.ShowReversed = v;
            return Settings(gl);
        }));

        // ---------- Business Central G/L features ----------
        api.MapPut("/dimensions/defaults", (GlBook gl, DimDefaultReq r) => W(gl, () => GlOps.SetDefaultDims(gl, r)));
        api.MapPost("/gl-entries/{no:int}/reverse-transaction", (GlBook gl, int no) => W(gl, () => RegOut(gl, gl.ReverseTransaction(no))));
        api.MapPost("/registers/{no:int}/reverse", (GlBook gl, int no) => W(gl, () => RegOut(gl, gl.ReverseRegister(no))));
        api.MapPost("/recurring", (GlBook gl, RecurringReq r) => W(gl, () => GlOps.AddRecurring(gl, r).Name));
        api.MapPost("/recurring/run", (GlBook gl, RunRecurringReq r) => W(gl, () => gl.RunRecurring(r.Date).Select(d => DocOut(gl, d)).ToList()));
        api.MapPost("/close-year", (GlBook gl, CloseYearReq r) => W(gl, () =>
            RegOut(gl, gl.CloseYear(r.Year, r.Account == null ? gl.RetainedEarningsId : gl.M.AccByCode(r.Account)))));
        api.MapPut("/budget", (GlBook gl, List<BudgetReq> rows) => W(gl, () => { foreach (var b in rows) GlOps.SetBudget(gl, b); return new { rows = rows.Count }; }));
        api.MapGet("/chart", (GlBook gl, DateTime? from, DateTime? to) => Do(gl, () =>
        {
            DateTime f = from ?? DateTime.MinValue, t = to ?? DateTime.MaxValue;
            var (net, bal) = gl.Sums(f, t, false);
            return gl.Chart().Select(x => { var (n, b) = gl.Amounts(x.Acc, f, t, false, net, bal); return new { code = x.Acc.Code, name = x.Acc.Name, type = x.Info.Type.Text(), totaling = x.Info.Totaling, indent = x.Indent, netChange = n, balance = b }; }).ToList();
        }));
        api.MapGet("/navigate", (GlBook gl, string doc, DateTime? date) => Do(gl, () => new
        {
            doc, date = date?.ToString("yyyy-MM-dd"),
            glEntries = gl.Entries.Count(e => e.DocNo == doc && (date == null || e.Date == date)),
            itemLedgerEntries = gl.Iles.Count(e => e.DocNo == doc && (date == null || e.Date == date)),
            valueEntries = gl.Values.Count(v => v.DocNo == doc || gl.Iles[v.IleNo - 1].DocNo == doc),
            contactEntries = gl.Entries.Count(e => e.DocNo == doc && (e.AccountId == gl.M.ReceivableAccountId || e.AccountId == gl.M.PayableAccountId))
        }));

        // ---------- bulk and the editable model ----------
        api.MapPost("/bulk", (GlBook gl, Book inv, BulkReq? r) => W(gl, () =>
        {
            r ??= new BulkReq();
            var docs = Bulk.Generate(r);
            var model = r.Model ?? "both";
            object? g = null, i = null;
            if (model is "both" or "gl") g = Bulk.LoadGl(gl, r, docs);
            if (model is "both" or "inv") lock (inv) i = Bulk.LoadInv(inv, r, docs);
            return new { gl = g, inv = i };
        }));
        api.MapPost("/inv/documents", (GlBook gl, Book inv, DocReq r) => W(gl, () =>
        {
            lock (inv)
            {
                var d = InvDoc(inv, r);
                return new { no = d.No, result = Bulk.TimedInv(inv, () => inv.SaveDoc(d)) };
            }
        }));
        api.MapDelete("/inv/documents/{no}", (GlBook gl, Book inv, string no) => W(gl, () =>
        {
            lock (inv)
            {
                var d = inv.Docs.FirstOrDefault(x => x.No == no) ?? throw new ArgumentException($"找不到单据：{no}");
                return new { no, result = Bulk.TimedInv(inv, () => inv.DeleteDoc(d.Id)) };
            }
        }));
        api.MapPut("/periods", (GlBook gl, PeriodReq r) => W(gl, () =>
        {
            GlOps.SetPeriod(gl, r);
            return new { from = gl.AllowFrom.ToString("yyyy-MM-dd"), to = gl.AllowTo.ToString("yyyy-MM-dd") };
        }));

        // ---------- read ----------
        api.MapGet("/gl-entries", (GlBook gl, string? account, string? doc, DateTime? from, DateTime? to, string? dept, string? project) => Do(gl, () => gl.Entries
            .Where(e => account == null || gl.AccountMatches(e, account))
            .Where(e => doc == null || e.DocNo == doc)
            .Where(e => (from == null || e.Date >= from) && (to == null || e.Date <= to))
            .Where(e => (dept == null || e.Dept == dept) && (project == null || e.Project == project))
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
