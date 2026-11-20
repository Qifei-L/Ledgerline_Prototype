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

    public static void MapGlApi(this WebApplication app)
    {
        var api = app.MapGroup("/api");

        // ---------- write ----------
        api.MapPost("/reset", (GlBook gl, ResetReq? r) => Do(gl, () =>
        {
            gl.Reset(r?.Empty ?? false);
            return new { book = r?.Empty == true ? "空账（只有基础设置）" : "演示账簿" };
        }));
        api.MapPost("/accounts", (GlBook gl, AccountReq r) => Do(gl, () => GlOps.AddAccount(gl, r).Label));
        api.MapPost("/locations", (GlBook gl, LocationReq r) => Do(gl, () => GlOps.AddLocation(gl, r).Name));
        api.MapPost("/contacts", (GlBook gl, ContactReq r) => Do(gl, () => GlOps.AddContact(gl, r).Name));
        api.MapPost("/buckets", (GlBook gl, BucketReq r) => Do(gl, () => GlOps.PutBucket(gl, r).Name));
        api.MapPost("/items", (GlBook gl, ItemReq r) => Do(gl, () =>
        {
            var i = GlOps.AddItem(gl, r);
            return new { item = i.Name, buckets = Enum.GetValues<BucketKind>().ToDictionary(k => k.Text(), k => gl.M.ItemBucket(i, k)?.Name) };
        }));
        api.MapPut("/items/{name}/buckets", (GlBook gl, string name, BucketNames r) => Do(gl, () =>
        {
            var i = GlOps.FindItem(gl, name);
            GlOps.SetBuckets(gl, i, r);
            return new { item = i.Name, buckets = Enum.GetValues<BucketKind>().ToDictionary(k => k.Text(), k => gl.M.ItemBucket(i, k)?.Name), note = "只影响以后过账" };
        }));
        api.MapPost("/documents", (GlBook gl, DocReq r) => Do(gl, () => DocOut(gl, GlOps.Post(gl, r))));
        api.MapPost("/documents/{no}/reverse", (GlBook gl, string no, ReverseReq? r) => Do(gl, () => DocOut(gl, GlOps.Reverse(gl, no, r))));
        api.MapPost("/adjust-cost", (GlBook gl) => Do(gl, () =>
        {
            var n = gl.AdjustCost();
            return new { adjusted = n, register = n == 0 ? (int?)null : gl.Registers.Last().No };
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
            var i = GlOps.FindItem(gl, item);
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
