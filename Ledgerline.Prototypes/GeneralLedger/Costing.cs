namespace Ledgerline.Prototypes.GeneralLedger;

/// Inventory costing: the cost replay (average / FIFO / specific), pending adjustments and Adjust Cost.
public partial class GlBook
{
    // ---------- cost ----------
    class Pool { public int Loc, Acc; public decimal Qty; public decimal Value; }

    /// What every item ledger entry's cost should be, per inventory account, replaying by posting date.
    /// Average cost: moving average per item, variant and location (BC: 平均成本计算类型 = 商品 & 位置 & 变体); within a location a
    /// pool per inventory account, and an outbound drains its location's oldest account pool first, so stock received into an old
    /// account is relieved from that account. The open pools handed back in states are summed per inventory account.
    /// FIFO items: see ReplayFifo; apps, when given, collects their item applications.
    /// 重估 (Revaluation.cs): a revaluation value entry is put in at its date (after the entries that existed when it was posted):
    /// it adds to the pool / layer / lot of the entry it revalues, so later outbounds take the revalued cost; earlier ones keep theirs.
    /// asOf: only entries up to that date; states, when given, gets each item's open pools / layers / lots at the end (计算存货价值).
    public Dictionary<(int Ile, int Acc), decimal> Replay(IEnumerable<int>? itemIds = null, List<ItemApplication>? apps = null,
        DateTime? asOf = null, Dictionary<int, CostState>? states = null)
    {
        var exp = new Dictionary<(int Ile, int Acc), decimal>();
        var totals = new Dictionary<int, decimal>();
        decimal Total(int no) => totals.GetValueOrDefault(no);
        void Add(int no, int acc, decimal v)
        {
            exp[(no, acc)] = exp.GetValueOrDefault((no, acc)) + v;
            totals[no] = totals.GetValueOrDefault(no) + v;
        }
        // A revaluation is what the entry should hold, but not part of its own cost (a correction applied from it takes that).
        void AddExp(int no, int acc, decimal v) => exp[(no, acc)] = exp.GetValueOrDefault((no, acc)) + v;
        var revals = Revaluations();
        bool Get(int no, out Ile e) { e = no >= 1 && no <= Iles.Count ? Iles[no - 1] : null!; return e != null; }
        GetIle getIle = Get;
        // An inbound purchase costs what was posted to it directly: the invoice, or the receipt's expected cost and its invoice,
        // plus item charges assigned to it later (BC: direct cost value entries; Adjust Cost carries them to what was sold).
        var direct = DirectCosts();
        decimal Fixed(Ile e, decimal f) => e.AsmOutput ? AsmOutputCost(e, direct, Total) : direct.TryGetValue(e.No, out var posted) ? posted : f;
        // Assembly (Assembly.cs): components before the items assembled from them; components not asked for are replayed but not returned.
        var order = ReplayOrder(itemIds, out var extra);

        // 变体 (PurchPricing.cs): each variant of an item is a cost unit of its own; an item without variants is one unit, as before.
        foreach (var (id, unit) in order.SelectMany(id => VariantUnits((IEnumerable<Ile>?)_byItem.GetValueOrDefault(id) ?? []).Select(u => (id, u))))
        {
            IEnumerable<Ile> g = unit;
            if (asOf is { } cut) g = g.Where(e => e.Date <= cut);
            var rq = new RevalQueue(RevalsOfUnit(revals.GetValueOrDefault(id), unit), asOf);
            var st = states == null ? null : states.TryGetValue(id, out var st0) ? st0 : states[id] = new CostState();
            if (M.ItemById(id) is { Costing: CostingMethod.Specific }) { ReplaySpecific(g, Add, AddExp, Total, getIle, Fixed, rq, st); continue; }
            if (M.ItemById(id) is { Costing: CostingMethod.Fifo }) { ReplayFifo(g, Add, AddExp, Total, getIle, Fixed, extra?.Contains(id) == true ? null : apps, rq, st); continue; }
            // Average and standard cost. BC's 平均成本计算类型 = 商品 & 位置 & 变体 (Item & Location & Variant): the average is kept
            // per item, variant (the cost unit above) and location; within a location a pool per inventory account, so stock
            // received into an old account is relieved from that account. An outbound takes the cost of its own location's pools.
            var pools = new List<Pool>();
            decimal lastUnit = 0;
            var lastAt = new Dictionary<int, decimal>();
            Pool P(int loc, int acc)
            {
                var p = pools.FirstOrDefault(x => x.Loc == loc && x.Acc == acc);
                if (p == null) pools.Add(p = new Pool { Loc = loc, Acc = acc });
                return p;
            }
            void Revalue(ValueEntry v)
            {
                var p = P(Get(v.IleNo, out var re) ? re.LocationId : 0, v.InvAccountId);
                if (p.Qty <= 0) return;   // nothing left to revalue: Adjust Cost takes it back to the entry's offset
                p.Value += v.Amount;
                AddExp(v.IleNo, v.InvAccountId, v.Amount);
            }
            foreach (var e in g)
            {
                foreach (var v in rq.Before(e)) Revalue(v);
                var here = pools.Where(p => p.Loc == e.LocationId).ToList();
                var tq = here.Sum(p => p.Qty);
                // No stock at the location: the last known unit cost there, else the item's.
                var avg = tq > 0 ? here.Sum(p => p.Value) / tq : lastAt.TryGetValue(e.LocationId, out var lu) ? lu : lastUnit;
                if (e.Qty > 0)
                {
                    decimal amount;
                    if (e.FixedAmount is decimal f || e.AsmOutput) amount = Fixed(e, e.FixedAmount ?? 0);
                    else if (e.ApplyFromIle != 0 && Get(e.ApplyFromIle, out var from) && from.Qty != 0)
                        amount = Money.Round(e.Qty * Total(from.No) / from.Qty);
                    else amount = Money.Round(e.Qty * avg);
                    var p = P(e.LocationId, e.InvAccountId);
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
                        var p = P(inb.LocationId, inb.InvAccountId);
                        var cost = Money.Round(remaining * Total(inb.No) / inb.Qty);
                        p.Qty -= remaining; p.Value -= cost; Add(e.No, p.Acc, -cost);
                        remaining = 0;
                    }
                    foreach (var p in here.Where(p => p.Qty > 0))
                    {
                        if (remaining == 0) break;
                        var take = Math.Min(remaining, p.Qty);
                        var cost = take == p.Qty ? p.Value : Money.Round(take * p.Value / p.Qty);
                        p.Qty -= take; p.Value -= cost; Add(e.No, p.Acc, -cost);
                        remaining -= take;
                    }
                    if (remaining > 0)
                    {
                        // Negative stock: on the location and account in force at posting, at the last known cost.
                        var p = P(e.LocationId, e.InvAccountId);
                        var cost = Money.Round(remaining * avg);
                        p.Qty -= remaining; p.Value -= cost; Add(e.No, p.Acc, -cost);
                    }
                }
                foreach (var loc in new[] { e.LocationId, e.ApplyFromIle != 0 && Get(e.ApplyFromIle, out var af) ? af.LocationId : e.LocationId }.Distinct())
                {
                    var lq = pools.Where(p => p.Loc == loc).Sum(p => p.Qty);
                    if (lq > 0) lastAt[loc] = pools.Where(p => p.Loc == loc).Sum(p => p.Value) / lq;
                }
                var q = pools.Sum(p => p.Qty);
                if (q > 0) lastUnit = pools.Sum(p => p.Value) / q;
            }
            foreach (var v in rq.Before(null)) Revalue(v);
            if (st != null) foreach (var p in pools) st.Pools[p.Acc] = st.Pools.TryGetValue(p.Acc, out var had) ? (had.Qty + p.Qty, had.Value + p.Value) : (p.Qty, p.Value);
        }
        if (extra != null)
            foreach (var k in exp.Keys.Where(k => extra.Contains(Iles[k.Ile - 1].ItemId)).ToList()) exp.Remove(k);
        return exp;
    }

    /// 个别计价: every lot / serial is its own cost bucket; outbound takes the cost of the same lot / serial.
    static void ReplaySpecific(IEnumerable<Ile> g, Action<int, int, decimal> add, Action<int, int, decimal> addExp, Func<int, decimal> total,
        GetIle get, Func<Ile, decimal, decimal> fixedOf, RevalQueue rq, CostState? st)
    {
        var buckets = new Dictionary<string, (decimal Qty, decimal Value, int Acc)>();
        void Revalue(ValueEntry v)
        {
            if (!get(v.IleNo, out var ie)) return;
            var k = ie.SerialNo ?? ie.LotNo ?? "";
            if (!buckets.TryGetValue(k, out var bk) || bk.Qty <= 0) return;
            buckets[k] = (bk.Qty, bk.Value + v.Amount, bk.Acc);
            addExp(v.IleNo, v.InvAccountId, v.Amount);
        }
        foreach (var e in g)
        {
            foreach (var v in rq.Before(e)) Revalue(v);
            var key = e.SerialNo ?? e.LotNo ?? "";
            (decimal Qty, decimal Value, int Acc) b = buckets.GetValueOrDefault(key, (0m, 0m, e.InvAccountId));
            if (e.Qty > 0)
            {
                var amount = (e.FixedAmount is decimal || e.AsmOutput ? fixedOf(e, e.FixedAmount ?? 0) : (decimal?)null)
                    ?? (e.ApplyFromIle != 0 && get(e.ApplyFromIle, out var from) && from.Qty != 0 ? Money.Round(e.Qty * total(from.No) / from.Qty) : 0m);
                b = (b.Qty + e.Qty, b.Value + amount, e.InvAccountId);
                add(e.No, e.InvAccountId, amount);
            }
            else
            {
                var take = -e.Qty;
                var cost = b.Qty > 0 && take >= b.Qty ? b.Value : b.Qty > 0 ? Money.Round(take * b.Value / b.Qty) : 0m;
                b = (b.Qty - take, b.Value - cost, b.Acc);
                add(e.No, b.Acc, -cost);
            }
            buckets[key] = b;
        }
        foreach (var v in rq.Before(null)) Revalue(v);
        if (st != null) foreach (var (k, b) in buckets) st.Buckets[k] = b;
    }

    /// A FIFO cost layer: what is left of one inbound item ledger entry at its location (and lot / serial). A transfer receipt
    /// gets one layer per layer its shipment took, so the original costs travel with the goods. Qty below zero: an outbound
    /// that found no stock, waiting for the next inbound at that location.
    sealed class Layer
    {
        public int Ile, Acc, Loc;
        public string? Lot, Serial;
        public decimal Qty, Value;
        public bool Transfer;
    }

    /// 先进先出 (FIFO), as BC's item application entries. Every inbound entry is a cost layer at its location: its direct cost
    /// (invoice, or the receipt's expected cost then its invoice, plus item charges), or for a correction the cost of the entry it
    /// is applied from. An outbound takes the oldest open layers at its location (and lot / serial) by posting date, then entry
    /// no., each at that layer's unit cost; a layer taken in full gives up all its value, so nothing is left behind by rounding.
    /// An outbound with an applies-from entry (return to vendor, reversed adjustment) takes that entry's layer first.
    /// The replay runs again on every posting and Adjust Cost, so a later cost change of an inbound reaches whatever took it.
    /// No stock: the outbound is costed at the last known unit cost (open layers' average, as the average path) and waits;
    /// the next inbound at that location is applied to it and the outbound takes that inbound's cost (BC: Adjust Cost revalues
    /// it). A transfer shipped with no stock keeps what it carried to its receipt; the difference stays in the inbound's layer.
    static void ReplayFifo(IEnumerable<Ile> g, Action<int, int, decimal> add, Action<int, int, decimal> addExp, Func<int, decimal> total, GetIle get,
        Func<Ile, decimal, decimal> fixedOf, List<ItemApplication>? apps, RevalQueue rq, CostState? st)
    {
        var layers = new List<Layer>();
        // Transfer shipments: the quantity and cost each layer gave, for the receipt that follows.
        var shipped = new Dictionary<int, List<(decimal Qty, decimal Cost)>>();
        decimal lastUnit = 0;

        static List<(Layer L, decimal Qty, decimal Cost)> Take(IEnumerable<Layer> from, decimal qty)
        {
            var parts = new List<(Layer, decimal, decimal)>();
            foreach (var l in from)
            {
                if (qty == 0) break;
                if (l.Qty <= 0) continue;
                var take = Math.Min(qty, l.Qty);
                var cost = take == l.Qty ? l.Value : Money.Round(take * l.Value / l.Qty);
                l.Qty -= take; l.Value -= cost; qty -= take;
                parts.Add((l, take, cost));
            }
            return parts;
        }

        // A revaluation changes the value of what is left of the entry's layer(s), so its unit cost; spread by quantity.
        void Revalue(ValueEntry v)
        {
            var mine = layers.Where(l => l.Ile == v.IleNo && l.Qty > 0).ToList();
            if (mine.Count == 0) return;   // the layer is gone: Adjust Cost takes it back to the entry's offset
            var q = mine.Sum(l => l.Qty);
            var left = v.Amount;
            for (var i = 0; i < mine.Count; i++)
            {
                var part = i == mine.Count - 1 ? left : Money.Round(v.Amount * mine[i].Qty / q);
                mine[i].Value += part; left -= part;
            }
            addExp(v.IleNo, v.InvAccountId, v.Amount);
        }

        foreach (var e in g)
        {
            foreach (var v in rq.Before(e)) Revalue(v);
            decimal oq = 0, ov = 0;
            foreach (var l in layers) if (l.Qty > 0) { oq += l.Qty; ov += l.Value; }
            var avg = oq > 0 ? ov / oq : lastUnit;
            if (e.Qty > 0)
            {
                var mine = new List<Layer>();
                void New(decimal q, decimal v)
                {
                    var l = new Layer { Ile = e.No, Acc = e.InvAccountId, Loc = e.LocationId, Lot = e.LotNo, Serial = e.SerialNo, Qty = q, Value = v };
                    layers.Add(l); mine.Add(l);
                    add(e.No, l.Acc, v);
                }
                if (e.FixedAmount is decimal || e.AsmOutput) New(e.Qty, fixedOf(e, e.FixedAmount ?? 0));
                else if (e.ApplyFromIle != 0 && get(e.ApplyFromIle, out var from) && from.Qty != 0)
                {
                    if (from.DocId == e.DocId && from.Qty == -e.Qty && shipped.TryGetValue(from.No, out var took))
                        foreach (var (q, c) in took) New(q, c);
                    else New(e.Qty, Money.Round(e.Qty * total(from.No) / from.Qty));
                }
                else New(e.Qty, Money.Round(e.Qty * avg));

                // Outbounds still waiting for stock at this location are applied to this inbound, oldest first.
                foreach (var n in layers.Where(n => n.Qty < 0 && n.Loc == e.LocationId
                             && (n.Lot == null || n.Lot == e.LotNo) && (n.Serial == null || n.Serial == e.SerialNo)).ToList())
                {
                    var avail = mine.Sum(l => l.Qty);
                    if (avail <= 0) break;
                    var fill = Math.Min(avail, -n.Qty);
                    var prov = fill == -n.Qty ? -n.Value : Money.Round(fill * n.Value / n.Qty);
                    n.Qty += fill; n.Value += prov;
                    var parts = Take(mine, fill);
                    foreach (var p in parts) apps?.Add(new(n.Ile, p.L.Ile, p.Qty));
                    if (!n.Transfer)
                    {
                        add(n.Ile, n.Acc, prov);
                        foreach (var p in parts) add(n.Ile, p.L.Acc, -p.Cost);
                    }
                    else
                    {
                        var diff = parts.Sum(p => p.Cost) - prov;
                        if (mine.FirstOrDefault(l => l.Qty > 0) is { } keep) keep.Value += diff;
                        else add(e.No, mine[0].Acc, -diff);   // nothing left of this inbound: the residual goes to its offset, as the average path
                    }
                }
            }
            else if (e.Qty < 0)
            {
                var qty = -e.Qty;
                var parts = new List<(Layer L, decimal Qty, decimal Cost)>();
                if (e.ApplyFromIle != 0 && get(e.ApplyFromIle, out var inb) && inb.Qty > 0)
                    parts.AddRange(Take(layers.Where(l => l.Ile == inb.No), qty));
                qty -= parts.Sum(p => p.Qty);
                parts.AddRange(Take(layers.Where(l => l.Loc == e.LocationId
                    && (e.LotNo == null || l.Lot == e.LotNo) && (e.SerialNo == null || l.Serial == e.SerialNo)), qty));
                qty = -e.Qty - parts.Sum(p => p.Qty);
                foreach (var p in parts) { add(e.No, p.L.Acc, -p.Cost); apps?.Add(new(e.No, p.L.Ile, p.Qty)); }
                var took = parts.Select(p => (p.Qty, p.Cost)).ToList();
                if (qty > 0)
                {
                    var cost = Money.Round(qty * avg);
                    layers.Add(new Layer
                    {
                        Ile = e.No, Acc = e.InvAccountId, Loc = e.LocationId, Lot = e.LotNo, Serial = e.SerialNo,
                        Qty = -qty, Value = -cost, Transfer = e.OffsetAccountId == 0
                    });
                    add(e.No, e.InvAccountId, -cost);
                    took.Add((qty, cost));
                }
                if (e.OffsetAccountId == 0) shipped[e.No] = took;
            }
            layers.RemoveAll(l => l.Qty == 0 && l.Value == 0);
            oq = 0; ov = 0;
            foreach (var l in layers) if (l.Qty > 0) { oq += l.Qty; ov += l.Value; }
            if (oq > 0) lastUnit = ov / oq;
        }
        foreach (var v in rq.Before(null)) Revalue(v);
        if (st != null) st.Layers.AddRange(layers.Where(l => l.Qty > 0).Select(l => (l.Ile, l.Acc, l.Qty, l.Value)));
    }

    /// 商品应用分录 (Item Application Entries) of a FIFO item, from the cost replay: which outbound entry took how much of which
    /// inbound entry. Not stored: worked out again each time, like the costs.
    public List<ItemApplication> ItemApplications(int itemId)
    {
        var apps = new List<ItemApplication>();
        Replay([itemId], apps);
        // A transfer receipt's layers are one inbound entry: one row per outbound / inbound pair.
        return apps.GroupBy(a => (a.OutboundEntryNo, a.InboundEntryNo))
            .Select(g => new ItemApplication(g.Key.OutboundEntryNo, g.Key.InboundEntryNo, g.Sum(a => a.Qty))).ToList();
    }

    delegate bool GetIle(int no, out Ile e);

    public record Pending(Ile Ile, int Acc, decimal Diff, DateTime Date);

    /// Differences between what entries should cost and what was posted.
    public List<Pending> PendingAdjustments(HashSet<int>? items = null)
    {
        var exp = Replay(items);
        var act = Values.Where(v => items == null || items.Contains(v.ItemId)).GroupBy(v => (v.IleNo, v.InvAccountId)).ToDictionary(g => g.Key, g => g.Sum(v => v.Amount));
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
    /// items: BC's 商品编号筛选 (Item No. Filter) on 调整成本 - 商品分录; null = every item.
    /// As BC: an adjustment value entry and its G/L entries carry the adjusted entry's document no. and its posting date (or the
    /// first allowed date), so Navigate / 查找分录 on that document finds them; the source code (INVTADJMT, as BC) and the
    /// value entry's 调整 flag tell them apart. They belong to no document of their own (document id 0).
    public int AdjustCost(HashSet<int>? items = null)
    {
        var pending = PendingAdjustments(items);
        var asm = AsmVariancePending(items);
        if (pending.Count == 0 && asm.Count == 0) return 0;
        Open("调整成本", "INVTADJMT");
        var pseudo = new GlDoc { Id = 0 };
        foreach (var p in pending)
        {
            var item = M.ItemById(p.Ile.ItemId)!;
            pseudo.No = p.Ile.DocNo;
            AddValue(pseudo, p.Ile, p.Date, p.Acc, p.Ile.OffsetAccountId, p.Diff, true);
            var memo = $"{item.Name} 调整成本（{p.Ile.DocNo} {p.Ile.Date:MM-dd}）";
            Gl(pseudo, p.Date, new Cell(p.Acc, "入库时的存货科目"), p.Diff, memo, p.Ile.LocationId, item.Id);
            // Transfer legs have no offset: their two adjustments offset each other.
            if (p.Ile.OffsetAccountId != 0)
                Gl(pseudo, p.Date, new Cell(p.Ile.OffsetAccountId, "过账时记下的成本/调整科目"), -p.Diff, memo, p.Ile.LocationId, item.Id);
        }
        foreach (var a in asm) { pseudo.No = a.Ile.DocNo; AdjustAsmVariance(pseudo, a); }
        Close();
        return pending.Count + asm.Count * 2;
    }
}
