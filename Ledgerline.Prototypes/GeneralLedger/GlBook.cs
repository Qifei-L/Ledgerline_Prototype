using Ledgerline.Prototypes.InventoryBuckets;

namespace Ledgerline.Prototypes.GeneralLedger;

/// Append-only general ledger (BC style). Posted documents and entries are never changed;
/// corrections and cost adjustments are new documents and new entries.
public partial class GlBook
{
    /// Master data (accounts, items with their four buckets, buckets, contacts, locations), no documents.
    /// Items' buckets and buckets' accounts are read at posting time; changes affect new postings only.
    public Book M { get; private set; } = null!;
    public List<GlDoc> Docs { get; } = new();
    public List<GlEntry> Entries { get; } = new();
    public List<GlRegister> Registers { get; } = new();
    public List<Ile> Iles { get; } = new();
    public List<ValueEntry> Values { get; } = new();
    public DateTime AllowFrom { get; set; }
    public DateTime AllowTo { get; set; }
    int _id = 1;
    readonly Dictionary<GlKind, int> _seq = new();
    /// Each item's ledger entries in (date, entry no.) order, kept sorted on insert.
    readonly Dictionary<int, List<Ile>> _byItem = new();

    public GlBook()
    {
        // Persisted book if there is one, otherwise the demo book (which is then saved).
        if (!GlStore.TryLoad(this)) { Reset(false); GlStore.Save(this); }
    }

    public GlDoc? Doc(string no) => Docs.FirstOrDefault(d => d.No.Equals(no, StringComparison.OrdinalIgnoreCase));
    public GlDoc? Doc(int id) => Docs.FirstOrDefault(d => d.Id == id);
    public bool InRange(DateTime d) => d >= AllowFrom && d <= AllowTo;

    string NextNo(GlKind k)
    {
        var n = _seq[k] = _seq.GetValueOrDefault(k) + 1;
        return $"{k.Prefix()}-{n:000}";
    }

    /// After loading: next document id, number series per kind, and the per-item entry index.
    void RestoreCounters()
    {
        _id = Docs.Select(d => d.Id).DefaultIfEmpty(0).Max() + 1;
        _seq.Clear();
        foreach (var d in Docs)
            if (int.TryParse(d.No.Split('-').Last(), out var n) && n > _seq.GetValueOrDefault(d.Kind)) _seq[d.Kind] = n;
        _byItem.Clear();
        foreach (var e in Iles) Index(e);
    }

    void Index(Ile e)
    {
        if (!_byItem.TryGetValue(e.ItemId, out var list)) _byItem[e.ItemId] = list = new();
        var i = list.Count;
        while (i > 0 && (list[i - 1].Date > e.Date)) i--;
        list.Insert(i, e);
    }

    public GlDoc NewDoc(GlKind k, DateTime date) =>
        new() { Id = _id++, Kind = k, No = NextNo(k), Date = date, LocationId = M.Locations.FirstOrDefault()?.Id ?? 0 };

    // ---------- posting ----------
    GlRegister? _reg;

    void Gl(GlDoc d, DateTime date, Cell acc, decimal dmc, string memo, int loc = 0, int item = 0, GlLine? line = null)
    {
        if (dmc == 0) return;
        var (dept, proj) = Dims(d, line, item, acc.Id);
        Entries.Add(new GlEntry
        {
            No = Entries.Count + 1, Date = date, DocId = d.Id, DocNo = d.No, AccountId = acc.Id,
            Debit = dmc > 0 ? dmc : 0, Credit = dmc < 0 ? -dmc : 0, ContactId = d.ContactId, LocationId = loc,
            Memo = memo, Source = acc.Source, RegisterNo = _reg!.No, TransactionNo = _reg.No, Dept = dept, Project = proj
        });
    }

    GlRegister Open(string what) => _reg = new GlRegister { No = Registers.Count + 1, What = what, From = Entries.Count + 1 };
    void Close() { _reg!.To = Entries.Count; Registers.Add(_reg); }

    Cell Arap(int id) => new(id, "往来科目");

    /// Post a draft. Returns an error, or null.
    public string? Post(GlDoc d)
    {
        if (d.Posted) return $"{d.No} 已过账，不能再改";
        if (!InRange(d.Date)) return $"{d.Date:yyyy-MM-dd} 不在允许过账期间 {AllowFrom:yyyy-MM-dd} ~ {AllowTo:yyyy-MM-dd}";
        if (d.Lines.Count == 0) return "没有行";
        if (d.Kind == GlKind.Journal && d.Lines.Sum(l => l.Debit - l.Credit) != 0) return "凭证借贷不平";
        var orig = d.AppliesToDocId == 0 ? null : Doc(d.AppliesToDocId);
        if (d.AppliesToDocId != 0 && (orig == null || !orig.Posted)) return "原单据不存在或没过账";

        if (!Docs.Contains(d)) Docs.Add(d);
        var reg = Open($"过账 {d.No}");
        d.RegisterNo = reg.No;
        var contact = M.ContactById(d.ContactId);
        var bpg = contact?.BusinessPostingGroupId ?? 0;
        var newIles = new List<Ile>();
        decimal gross = 0;

        foreach (var l in d.Lines)
        {
            if (d.Kind == GlKind.Journal)
            {
                Gl(d, d.Date, new Cell(l.AccountId, d.Origin == "" ? "手工凭证" : d.Origin), l.Debit - l.Credit, l.Memo, 0, 0, l);
                continue;
            }
            var item = M.ItemById(l.ItemId)!;
            var tax = M.Tax(l.TaxCodeId);
            var net = Money.Round(Math.Abs(l.Qty) * l.Price);
            var taxAmt = Money.Round(net * (tax?.Rate ?? 0));
            var inv = M.Inventory(item, d.LocationId, At.Max);
            var ol = orig != null && l.OrigLine >= 0 ? orig.Lines[l.OrigLine] : null;
            var ile = new Ile
            {
                No = Iles.Count + newIles.Count + 1, Date = d.Date, DocId = d.Id, DocNo = d.No, ItemId = item.Id,
                LocationId = d.LocationId, InvAccountId = inv.Id
            };
            switch (d.Kind)
            {
                case GlKind.PurchaseInvoice:
                    ile.Qty = l.Qty; ile.FixedAmount = net;
                    ile.OffsetAccountId = M.Cogs(item, 0, At.Max).Id;
                    Gl(d, d.Date, new Cell(tax?.InputAccountId ?? 0, $"税码 {tax?.Code}"), taxAmt, $"{item.Name} 进项税", 0, item.Id, l);
                    gross -= net + taxAmt;
                    break;
                case GlKind.SalesInvoice:
                    var s = M.Sales(item, bpg, At.Max); var c = M.Cogs(item, bpg, At.Max);
                    l.SalesAccountId = s.Id; l.SalesSource = s.Source; l.CogsAccountId = c.Id; l.CogsSource = c.Source;
                    ile.Qty = -l.Qty; ile.OffsetAccountId = c.Id;
                    Gl(d, d.Date, s, -net, $"{item.Name} 收入", 0, item.Id, l);
                    Gl(d, d.Date, new Cell(tax?.OutputAccountId ?? 0, $"税码 {tax?.Code}"), -taxAmt, $"{item.Name} 销项税", 0, item.Id, l);
                    gross += net + taxAmt;
                    break;
                case GlKind.SalesCreditMemo:
                    // Revenue, tax and COGS go back exactly where the original line posted them.
                    l.SalesAccountId = ol!.SalesAccountId; l.CogsAccountId = ol.CogsAccountId;
                    l.SalesSource = ol.SalesSource + $"（原 {orig!.No}）"; l.CogsSource = ol.CogsSource + $"（原 {orig.No}）";
                    ile.Qty = l.Qty; ile.ApplyFromIle = ol.IleNo; ile.OffsetAccountId = ol.CogsAccountId;
                    Gl(d, d.Date, new Cell(l.SalesAccountId, l.SalesSource), net, $"{item.Name} 冲收入", 0, item.Id, l);
                    Gl(d, d.Date, new Cell(tax?.OutputAccountId ?? 0, $"税码 {tax?.Code}（原 {orig.No}）"), taxAmt, $"{item.Name} 冲销项税", 0, item.Id, l);
                    gross -= net + taxAmt;
                    break;
                case GlKind.PurchaseCreditMemo:
                    var src = Iles[ol!.IleNo - 1];
                    ile.Qty = -l.Qty; ile.ApplyFromIle = src.No; ile.InvAccountId = src.InvAccountId;
                    ile.OffsetAccountId = M.Cogs(item, 0, At.Max).Id;
                    Gl(d, d.Date, new Cell(tax?.InputAccountId ?? 0, $"税码 {tax?.Code}（原 {orig!.No}）"), -taxAmt, $"{item.Name} 冲进项税", 0, item.Id, l);
                    gross += net + taxAmt;
                    break;
                case GlKind.Transfer:
                    // Two entries: out of one location, into the other at the same cost.
                    ile.Qty = -l.Qty;
                    var into = new Ile
                    {
                        No = ile.No + 1, Date = d.Date, DocId = d.Id, DocNo = d.No, ItemId = item.Id, LocationId = d.ToLocationId,
                        Qty = l.Qty, ApplyFromIle = ile.No, InvAccountId = M.Inventory(item, d.ToLocationId, At.Max).Id
                    };
                    l.IleNo = ile.No;
                    newIles.Add(ile);
                    newIles.Add(into);
                    continue;
                case GlKind.Adjustment:
                    ile.Qty = l.Qty;
                    ile.OffsetAccountId = M.Adjustment(item, 0, At.Max).Id;
                    if (ol != null) ile.ApplyFromIle = ol.IleNo;
                    break;
            }
            l.IleNo = ile.No;
            newIles.Add(ile);
        }
        if (d.Kind is GlKind.PurchaseInvoice or GlKind.PurchaseCreditMemo) Gl(d, d.Date, Arap(M.PayableAccountId), gross, "应付");
        if (d.Kind is GlKind.SalesInvoice or GlKind.SalesCreditMemo) Gl(d, d.Date, Arap(M.ReceivableAccountId), gross, "应收");

        // Inventory value: purchases at their invoiced amount; everything else at the cost the replay gives now.
        Iles.AddRange(newIles);
        foreach (var e in newIles) Index(e);
        var exp = Replay(newIles.Select(e => e.ItemId).Distinct());
        foreach (var ile in newIles)
        {
            var parts = ile.FixedAmount is decimal f
                ? [(ile.InvAccountId, f)]
                : exp.Where(kv => kv.Key.Ile == ile.No).Select(kv => (kv.Key.Acc, kv.Value)).ToList();
            foreach (var (acc, amount) in parts)
            {
                var item = M.ItemById(ile.ItemId)!;
                var offset = d.Kind is GlKind.PurchaseInvoice or GlKind.Transfer ? 0 : ile.OffsetAccountId;
                AddValue(d, ile, d.Date, acc, offset, amount, false);
                var line = d.Lines.FirstOrDefault(x => x.IleNo == ile.No);
                Gl(d, d.Date, new Cell(acc, InvSource(item, acc)), amount, $"{item.Name} 存货", ile.LocationId, item.Id, line);
                if (offset != 0) Gl(d, d.Date, new Cell(offset, OffsetSource(d, ile)), -amount, $"{item.Name} {(d.Kind == GlKind.Adjustment ? "调整" : "成本")}", ile.LocationId, item.Id, line);
            }
        }
        // A vendor return at a cost different from its price: the difference goes to COGS so the entry balances.
        if (d.Kind == GlKind.PurchaseCreditMemo)
        {
            var diff = Entries.Where(e => e.RegisterNo == reg.No).Sum(e => e.Debit - e.Credit);
            if (diff != 0) Gl(d, d.Date, new Cell(newIles[0].OffsetAccountId, "差额"), -diff, "退货成本差额");
        }
        d.Posted = true;
        Close();
        return null;
    }

    void AddValue(GlDoc d, Ile ile, DateTime date, int acc, int offset, decimal amount, bool adj) => Values.Add(new ValueEntry
    {
        No = Values.Count + 1, IleNo = ile.No, Date = date, DocNo = adj ? $"调整成本#{_reg!.No}" : d.No, ItemId = ile.ItemId,
        Amount = amount, InvAccountId = acc, OffsetAccountId = offset, IsAdjustment = adj, ValuationDate = ile.Date
    });

    string InvSource(Item item, int acc) =>
        M.Inventory(item, 0, At.Max).Id == acc || M.Locations.Any(l => M.Inventory(item, l.Id, At.Max).Id == acc)
            ? M.Inventory(item, 0, At.Max).Source : "入库时的存货科目";

    string OffsetSource(GlDoc d, Ile ile) => d.Kind switch
    {
        GlKind.SalesInvoice => d.Lines.First(l => l.IleNo == ile.No).CogsSource,
        GlKind.SalesCreditMemo => d.Lines.First(l => l.IleNo == ile.No).CogsSource,
        GlKind.Adjustment => "② 调整科目",
        _ => "② 成本科目"
    };

    // ---------- cost ----------
    class Pool { public int Acc; public decimal Qty; public decimal Value; }

    /// What every item ledger entry's cost should be, per inventory account, replaying by posting date.
    /// Cost: moving average within each account's pool; outbound drains the oldest account's pool first,
    /// so stock received into an old account is relieved from that account.
    public Dictionary<(int Ile, int Acc), decimal> Replay(IEnumerable<int>? itemIds = null)
    {
        var exp = new Dictionary<(int Ile, int Acc), decimal>();
        var totals = new Dictionary<int, decimal>();
        decimal Total(int no) => totals.GetValueOrDefault(no);
        void Add(int no, int acc, decimal v)
        {
            exp[(no, acc)] = exp.GetValueOrDefault((no, acc)) + v;
            totals[no] = totals.GetValueOrDefault(no) + v;
        }
        bool Get(int no, out Ile e) { e = no >= 1 && no <= Iles.Count ? Iles[no - 1] : null!; return e != null; }

        foreach (var g in (itemIds ?? _byItem.Keys).Select(id => _byItem.GetValueOrDefault(id) ?? []))
        {
            var pools = new List<Pool>();
            decimal lastUnit = 0;
            Pool P(int acc)
            {
                var p = pools.FirstOrDefault(x => x.Acc == acc);
                if (p == null) pools.Add(p = new Pool { Acc = acc });
                return p;
            }
            foreach (var e in g)
            {
                var tq = pools.Sum(p => p.Qty);
                var avg = tq > 0 ? pools.Sum(p => p.Value) / tq : lastUnit;
                if (e.Qty > 0)
                {
                    decimal amount;
                    if (e.FixedAmount is decimal f) amount = f;
                    else if (e.ApplyFromIle != 0 && Get(e.ApplyFromIle, out var from) && from.Qty != 0)
                        amount = Money.Round(e.Qty * Total(from.No) / from.Qty);
                    else amount = Money.Round(e.Qty * avg);
                    var p = P(e.InvAccountId);
                    p.Qty += e.Qty; p.Value += amount;
                    Add(e.No, p.Acc, amount);
                    // Quantity back to zero with value left: the residual goes to COGS.
                    if (p.Qty == 0 && p.Value != 0) { Add(e.No, p.Acc, -p.Value); p.Value = 0; }
                }
                else
                {
                    var remaining = -e.Qty;
                    if (e.ApplyFromIle != 0 && Get(e.ApplyFromIle, out var inb) && inb.Qty != 0)
                    {
                        var p = P(inb.InvAccountId);
                        var cost = Money.Round(remaining * Total(inb.No) / inb.Qty);
                        p.Qty -= remaining; p.Value -= cost; Add(e.No, p.Acc, -cost);
                        remaining = 0;
                    }
                    foreach (var p in pools.Where(p => p.Qty > 0).ToList())
                    {
                        if (remaining == 0) break;
                        var take = Math.Min(remaining, p.Qty);
                        var cost = take == p.Qty ? p.Value : Money.Round(take * p.Value / p.Qty);
                        p.Qty -= take; p.Value -= cost; Add(e.No, p.Acc, -cost);
                        remaining -= take;
                    }
                    if (remaining > 0)
                    {
                        // Negative stock: on the account in force at posting, at the last known cost.
                        var p = P(e.InvAccountId);
                        var cost = Money.Round(remaining * avg);
                        p.Qty -= remaining; p.Value -= cost; Add(e.No, p.Acc, -cost);
                    }
                }
                var q = pools.Sum(p => p.Qty);
                if (q > 0) lastUnit = pools.Sum(p => p.Value) / q;
            }
        }
        return exp;
    }

    public record Pending(Ile Ile, int Acc, decimal Diff, DateTime Date);

    /// Differences between what entries should cost and what was posted.
    public List<Pending> PendingAdjustments()
    {
        var exp = Replay();
        var act = Values.GroupBy(v => (v.IleNo, v.InvAccountId)).ToDictionary(g => g.Key, g => g.Sum(v => v.Amount));
        var list = new List<Pending>();
        foreach (var key in exp.Keys.Union(act.Keys).OrderBy(k => k.Item1))
        {
            var diff = exp.GetValueOrDefault(key) - act.GetValueOrDefault(key);
            if (diff == 0) continue;
            var ile = Iles[key.Item1 - 1];
            list.Add(new(ile, key.Item2, diff, InRange(ile.Date) ? ile.Date : AllowFrom));
        }
        return list;
    }

    /// Adjust Cost: append value entries and G/L entries for every difference. Nothing is changed.
    public int AdjustCost()
    {
        var pending = PendingAdjustments();
        if (pending.Count == 0) return 0;
        var reg = Open("调整成本");
        var pseudo = new GlDoc { Id = 0, No = $"调整成本#{reg.No}" };
        foreach (var p in pending)
        {
            var item = M.ItemById(p.Ile.ItemId)!;
            AddValue(pseudo, p.Ile, p.Date, p.Acc, p.Ile.OffsetAccountId, p.Diff, true);
            var memo = $"{item.Name} 调整成本（{p.Ile.DocNo} {p.Ile.Date:MM-dd}）";
            Gl(pseudo, p.Date, new Cell(p.Acc, "入库时的存货科目"), p.Diff, memo, p.Ile.LocationId, item.Id);
            // Transfer legs have no offset: their two adjustments offset each other.
            if (p.Ile.OffsetAccountId != 0)
                Gl(pseudo, p.Date, new Cell(p.Ile.OffsetAccountId, "过账时记下的成本/调整科目"), -p.Diff, memo, p.Ile.LocationId, item.Id);
        }
        Close();
        return pending.Count;
    }

    // ---------- corrections ----------
    /// Credit memo for an invoice, or reversal of a journal / adjustment, as a new document copying the lines.
    public GlDoc Correction(GlDoc orig, DateTime date)
    {
        var kind = orig.Kind switch
        {
            GlKind.SalesInvoice => GlKind.SalesCreditMemo,
            GlKind.PurchaseInvoice => GlKind.PurchaseCreditMemo,
            _ => orig.Kind
        };
        var d = NewDoc(kind, date);
        d.ContactId = orig.ContactId; d.LocationId = orig.LocationId; d.AppliesToDocId = orig.Id;
        if (orig.Kind == GlKind.Transfer) { d.LocationId = orig.ToLocationId; d.ToLocationId = orig.LocationId; }
        d.Lines = orig.Lines.Select((l, i) => new GlLine
        {
            ItemId = l.ItemId, Qty = kind == GlKind.Adjustment ? -l.Qty : l.Qty, Price = l.Price, TaxCodeId = l.TaxCodeId,
            AccountId = l.AccountId, Debit = l.Credit, Credit = l.Debit, Memo = "冲销 " + orig.No, OrigLine = i
        }).ToList();
        return d;
    }

    public GlDoc? CorrectedBy(GlDoc d) => Docs.FirstOrDefault(x => x.Posted && x.AppliesToDocId == d.Id);

    // ---------- views ----------
    public Dictionary<int, decimal> Balances(DateTime asOf) => Entries.Where(e => e.Date <= asOf)
        .GroupBy(e => e.AccountId).ToDictionary(g => g.Key, g => g.Sum(e => e.Debit - e.Credit));

    public decimal ItemQty(int itemId) => _byItem.GetValueOrDefault(itemId)?.Sum(i => i.Qty) ?? 0;
    public IReadOnlyList<Ile> ItemIles(int itemId) => _byItem.GetValueOrDefault(itemId) ?? [];
    public decimal ItemValue(int itemId) => Values.Where(v => v.ItemId == itemId).Sum(v => v.Amount);
    public Dictionary<int, decimal> ItemValueByAccount(int itemId) => Values.Where(v => v.ItemId == itemId)
        .GroupBy(v => v.InvAccountId).ToDictionary(g => g.Key, g => g.Sum(v => v.Amount));

    // ---------- demo ----------
    /// Back to the demo book (Demo/DemoBook.cs), or to the basic setup only.
    public void Reset(bool empty)
    {
        // Basic setup only: accounts, tax codes, the category tree and one starter bucket (and rule) per kind.
        M = new Book();
        M.ResetEmpty();
        M.EnableInventory();
        Docs.Clear(); Entries.Clear(); Registers.Clear(); Iles.Clear(); Values.Clear();
        _seq.Clear(); _byItem.Clear();
        ResetFeatures();
        _id = 1;
        AllowFrom = new DateTime(2026, 11, 1);
        AllowTo = new DateTime(2026, 11, 30);
        if (!empty) Demo.DemoBook.Load(this);
    }

}
