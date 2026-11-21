using System.Text.Json.Serialization;

namespace Ledgerline.Prototypes.GeneralLedger;

/// 总账 - 商品分类账关系 (G/L - Item Ledger Relation, table 5823): one row per G/L entry and value entry it was posted for.
/// Written for every posting from now on (only appended). Books saved before it have none; their relations are worked out
/// when asked (GlBook.Relations: same document, date, account, location and amount) and never saved.
public class GlItemRelation
{
    public int GlEntryNo { get; set; }
    public int ValueEntryNo { get; set; }
    public int GlRegisterNo { get; set; }
}

/// 过账值分录到总账 (Post Value Entry to G/L, table 5811): a value entry whose cost is not in the G/L yet (自动成本过账 = 否).
/// 过账存货成本到总账 (report 1002) posts it and takes it off the list.
public class PostValueEntryToGl
{
    public int ValueEntryNo { get; set; }
    public int ItemId { get; set; }
    public DateTime PostingDate { get; set; }
    /// 原型补充: the G/L lines the value entry posts, worked out with the posting setup when the item was posted (BC works them
    /// out when the batch runs). No., register and transaction are filled in by the batch.
    public List<GlEntry> Lines { get; set; } = new();
    /// Transfer legs: the document whose legs post together (the batch nets them per account, as the posting did).
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Group { get; set; }
}

/// One row of 存货 - 总账对账 (Inventory - G/L Reconciliation, page 5845).
public record ReconRow(string Key, string Title, string En, List<int> Accounts, decimal Inventory, decimal Gl, string Warning)
{
    public decimal Difference => Inventory - Gl;
}

/// Period-end inventory cost flow, as BC:
/// - 自动成本过账 (Automatic Cost Posting, Inventory Setup). On (every book before this, and the demo): an item posting writes its
///   value entries and their G/L entries at once, as it always did. Off: the value entries are written, their G/L lines wait in
///   过账值分录到总账 (CostQueue) and 已过账到总账的成本 stays 0 until 过账存货成本到总账 posts them, per entry or per posting group.
///   A purchase invoice (crediting a receipt, a return shipment) then posts 采购科目 against the vendor at once and the inventory cost
///   later against 直接成本应用科目 (BC: Purch. Account / Direct Cost Applied Account). With automatic posting on the prototype keeps
///   posting the inventory account straight against the vendor, as before.
/// - 总账 - 商品分类账关系: every G/L entry posted for value entries (at once, by Adjust Cost, or by the batch) gets its relations.
/// - 自动调整成本 (Automatic Cost Adjustment): Never (every book before this) … Always: a posting dated within that period before the
///   work date runs Adjust Cost for the items it posted.
/// - 存货 - 总账对账: value entries' cost by account type next to the G/L balances of the posting setups' accounts.
public partial class GlBook
{
    public List<GlItemRelation> GlItemRelations { get; } = new();
    public List<PostValueEntryToGl> CostQueue { get; } = new();

    // The value entries the G/L lines being posted belong to (set by AddValue); null = not inventory cost.
    ValueEntry[]? _cost;
    string? _costGroup;
    void CostOf(ValueEntry v) { _cost = [v]; _costGroup = null; }
    void NoCost() { _cost = null; _costGroup = null; }
    bool DeferCost => !M.InvSetup.AutoCostPosting;

    void Relate(GlEntry e, int valueEntryNo) => GlItemRelations.Add(new GlItemRelation { GlEntryNo = e.No, ValueEntryNo = valueEntryNo, GlRegisterNo = e.RegisterNo });

    /// 自动成本过账 off: the line goes to the value entry's row in 过账值分录到总账 instead of the G/L.
    void Defer(ValueEntry v, GlEntry line)
    {
        line.No = 0; line.RegisterNo = 0; line.TransactionNo = 0;
        var q = CostQueue.Count > 0 && CostQueue[^1].ValueEntryNo == v.No ? CostQueue[^1] : CostQueue.FirstOrDefault(x => x.ValueEntryNo == v.No);
        if (q == null)
        {
            q = new PostValueEntryToGl { ValueEntryNo = v.No, ItemId = v.ItemId, PostingDate = v.Date, Group = _costGroup };
            CostQueue.Add(q);
            var added = q;
            OnUndo(() => CostQueue.Remove(added));
        }
        else OnUndo(() => q.Lines.Remove(line));
        q.Lines.Add(line);
    }

    /// 自动成本过账 off, purchase documents: 直接成本应用科目 (vendor's gen. bus. × the item's gen. prod.) takes the other side of the
    /// inventory cost; null when automatic cost posting is on (the inventory account is posted against the vendor, as before).
    Cell? DeferredDca(GlDoc d, Item item) => DeferCost ? M.DirectCostApplied(M.ContactById(d.ContactId)?.GenBus ?? "", item.GenProd) : null;

    /// The deferred 直接成本应用 line of the value entry being posted, and the document's 采购科目 line now (BC: the purchase posting
    /// debits Purch. Account; Post Inventory Cost to G/L later debits inventory and credits Direct Cost Applied).
    void DeferredPurchase(GlDoc d, Item item, Cell dca, decimal amount, int loc, GlLine? line)
    {
        Gl(d, d.Date, dca, -amount, $"{item.Name} 直接成本应用", loc, item.Id, line);
        var keep = (_cost, _costGroup);
        NoCost();
        Gl(d, d.Date, M.Purchase(item, M.ContactById(d.ContactId)), amount, $"{item.Name} 采购（存货成本待过账到总账）", 0, item.Id, line);
        (_cost, _costGroup) = keep;
    }

    // ---------- 自动调整成本 ----------

    /// BC: the posting date is not before the work date minus the period (Day 1D, Week 1W, Month 1M, Quarter 1Q, Year 1Y); Always: any date.
    public bool AutoAdjustDue(DateTime postingDate)
    {
        var w = WorkDate;
        return M.InvSetup.AutoAdjust switch
        {
            AutoCostAdjustment.Never => false,
            AutoCostAdjustment.Always => true,
            AutoCostAdjustment.Day => postingDate >= w.AddDays(-1),
            AutoCostAdjustment.Week => postingDate >= w.AddDays(-7),
            AutoCostAdjustment.Month => postingDate >= w.AddMonths(-1),
            AutoCostAdjustment.Quarter => postingDate >= w.AddMonths(-3),
            _ => postingDate >= w.AddYears(-1)
        };
    }

    void AutoAdjustCost(DateTime postingDate, HashSet<int> items)
    {
        if (items.Count == 0 || !AutoAdjustDue(postingDate)) return;
        AdjustCost(items);
    }

    // ---------- 过账存货成本到总账 (Post Inventory Cost to G/L, report 1002) ----------

    public record InvtCostPosting(int ValueEntries, int GlEntries, string Message);

    /// Post the waiting value entries (optionally of some items, up to a posting date): per entry (one G/L transaction per value entry,
    /// document no. = the value entry's) or per posting group (one per posting date, lines summed per account, location and dimensions,
    /// under the given document no.). Writes the relations and takes the entries off 过账值分录到总账.
    public InvtCostPosting PostInventoryCostToGl(bool perPostingGroup, string? docNo, HashSet<int>? items = null, DateTime? to = null)
    {
        var todo = CostQueue.Where(q => (items == null || items.Contains(q.ItemId)) && (to == null || q.PostingDate <= to)).ToList();
        // A transfer's legs go together (filtered in or out as a whole).
        var groups = todo.Where(q => q.Group != null).Select(q => q.Group).ToHashSet();
        todo = CostQueue.Where(q => todo.Contains(q) || (q.Group != null && groups.Contains(q.Group))).OrderBy(q => q.ValueEntryNo).ToList();
        if (todo.Count == 0) throw new ArgumentException("没有要过账的：过账值分录到总账里没有符合筛选的价值分录");
        if (perPostingGroup && string.IsNullOrWhiteSpace(docNo)) throw new UiFieldException("documentNo", "按过账组过账时要填单据编号（BC：Document No.）");
        foreach (var q in todo)
            if (!InRange(q.PostingDate))
                throw new ArgumentException($"价值分录 {q.ValueEntryNo} 的过账日期 {q.PostingDate:yyyy-MM-dd} 不在允许过账期间 {AllowFrom:yyyy-MM-dd} ~ {AllowTo:yyyy-MM-dd}");
        if (M.SourceCodes.All(c => c.Code != "INVTPCOST"))
        {
            var sc = new GroupCode { Code = "INVTPCOST", Description = "过账存货成本到总账" };
            M.SourceCodes.Add(sc);
            OnUndo(() => M.SourceCodes.Remove(sc));
        }
        var reg = Open(perPostingGroup ? $"过账存货成本到总账（按过账组，{docNo}）" : "过账存货成本到总账（按分录）", "INVTPCOST");
        var before = Entries.Count;
        var first = true;
        void Txn() { if (!first) NewTransaction(); first = false; }
        // Lines with the same key are one G/L entry; each G/L entry is related to every value entry that put a line in it.
        void Emit(IEnumerable<(PostValueEntryToGl Q, GlEntry L)> lines, Func<(PostValueEntryToGl Q, GlEntry L), object> key, Func<GlEntry, string> doc, Func<GlEntry, string> memo, Func<GlEntry, int> docId)
        {
            foreach (var g in lines.GroupBy(key))
            {
                var t = g.First().L;
                var amount = g.Sum(x => x.L.Debit - x.L.Credit);
                if (amount == 0) continue;
                var (debit, credit) = Sides(amount, t.Correction);
                var acy = g.Any(x => x.L.AddCurrAmount != null) ? g.Sum(x => x.L.AddCurrAmount ?? 0) : (decimal?)null;
                var e = new GlEntry
                {
                    No = Entries.Count + 1, Date = t.Date, DocId = docId(t), DocNo = doc(t), AccountId = t.AccountId, Debit = debit, Credit = credit,
                    ContactId = g.Select(x => x.L.ContactId).Distinct().Count() == 1 ? t.ContactId : 0, LocationId = t.LocationId, Memo = memo(t), Source = t.Source,
                    RegisterNo = reg.No, TransactionNo = _txn, Dept = t.Dept, Project = t.Project, SourceCode = reg.SourceCode,
                    ReasonCode = t.ReasonCode, Correction = t.Correction, AddCurrAmount = acy
                };
                Entries.Add(e);
                foreach (var v in g.Select(x => x.Q.ValueEntryNo).Distinct()) Relate(e, v);
            }
        }
        if (perPostingGroup)
        {
            foreach (var day in todo.SelectMany(q => q.Lines.Select(l => (Q: q, L: l))).GroupBy(x => x.L.Date).OrderBy(g => g.Key))
            {
                Txn();
                Emit(day, x => (x.L.AccountId, x.L.LocationId, x.L.Dept, x.L.Project, x.L.Correction), _ => docNo!.Trim(),
                    l => $"过账存货成本（按过账组）{M.Acc(l.AccountId)?.Name}", _ => 0);
            }
        }
        else
        {
            // One G/L transaction per value entry (a transfer: per document), under the value entry's own document no. and lines.
            foreach (var g in todo.GroupBy(q => q.Group ?? $"#{q.ValueEntryNo}"))
            {
                Txn();
                var transfer = g.First().Group != null;
                var n = 0;
                Emit(g.SelectMany(q => q.Lines.Select(l => (Q: q, L: l))), x => transfer ? (x.L.AccountId, x.Q.ItemId, x.L.Dept, x.L.Project) : (object)n++,
                    l => l.DocNo, l => l.Memo, l => l.DocId);
            }
        }
        foreach (var q in todo)
        {
            var at = CostQueue.IndexOf(q);
            CostQueue.RemoveAt(at);
            OnUndo(() => CostQueue.Insert(Math.Min(at, CostQueue.Count), q));
        }
        Close();
        var gls = Entries.Count - before;
        return new(todo.Count, gls, $"已过账 {todo.Count} 条价值分录的成本到总账：{gls} 条总账分录（{(perPostingGroup ? $"按过账组，单据编号 {docNo}" : "按分录")}，总账登记 {reg.No}）");
    }

    /// 已过账到总账的成本 (Cost Posted to G/L) and 已过账到总账的预期成本 of a value entry: nothing while it waits in 过账值分录到总账.
    public HashSet<int> PendingNos() => CostQueue.Select(q => q.ValueEntryNo).ToHashSet();
    public static decimal CostPostedToGl(ValueEntry v, HashSet<int> pending) => pending.Contains(v.No) ? 0 : v.ActualAmount;
    public static decimal ExpectedCostPostedToGl(ValueEntry v, HashSet<int> pending) => pending.Contains(v.No) ? 0 : v.ExpectedPostedToGl;

    // ---------- 总账 - 商品分类账关系 ----------

    /// What a value entry posts (or posted) to the G/L, per account: the actual cost on its inventory account against its offset
    /// account (none: against the vendor, a purchase with automatic cost posting on; a transfer leg), the expected cost posted to G/L
    /// on the interim accounts of its item ledger entry.
    public List<(int Acc, decimal Amount)> IntendedGl(ValueEntry v)
    {
        var list = new List<(int, decimal)>();
        var actual = v.ActualAmount;
        if (actual != 0)
        {
            list.Add((v.InvAccountId, actual));
            if (v.OffsetAccountId != 0) list.Add((v.OffsetAccountId, -actual));
        }
        if (v.ExpectedPostedToGl != 0)
        {
            var e = Iles[v.IleNo - 1];
            if (e.InterimAccountId != 0) list.Add((e.InterimAccountId, v.ExpectedPostedToGl));
            if (e.AccrualAccountId != 0) list.Add((e.AccrualAccountId, -v.ExpectedPostedToGl));
        }
        return list;
    }

    /// The relations: those written at posting, and for value entries posted before relations were written (older books), the ones
    /// worked out (推断): the G/L entries of the same document and date on the account, location and amount the value entry posts.
    public (ILookup<int, int> ByValue, ILookup<int, int> ByGl, HashSet<int> Inferred) Relations()
    {
        var key = (Entries.Count, Values.Count, GlItemRelations.Count, CostQueue.Count, _version);
        if (_rel != null && _relKey == key) return _rel.Value;
        var pairs = GlItemRelations.Select(r => (Gl: r.GlEntryNo, Ve: r.ValueEntryNo)).ToList();
        var related = GlItemRelations.Select(r => r.ValueEntryNo).ToHashSet();
        var claimed = GlItemRelations.Select(r => r.GlEntryNo).ToHashSet();
        var inferred = new HashSet<int>();
        var pending = PendingNos();
        // Older postings: value entries with no relation (and not waiting), matched within their document and date.
        var legacy = Values.Where(v => !related.Contains(v.No) && !pending.Contains(v.No)).ToList();
        if (legacy.Count > 0)
        {
            var byDoc = Entries.Where(e => !claimed.Contains(e.No)).ToLookup(e => (e.DocNo, e.Date));
            var used = new HashSet<int>();
            foreach (var v in legacy)
            {
                var ile = Iles[v.IleNo - 1];
                var cands = byDoc[(v.DocNo, v.Date)].ToList();
                if (cands.Count == 0) continue;
                var transfer = Doc(ile.DocId)?.Kind.IsTransfer() == true;
                var name = M.ItemById(v.ItemId)?.Name ?? "";
                foreach (var (acc, amount) in IntendedGl(v))
                {
                    var hit = cands.FirstOrDefault(e => !used.Contains(e.No) && e.AccountId == acc && e.Debit - e.Credit == amount && e.LocationId == ile.LocationId)
                        ?? cands.FirstOrDefault(e => !used.Contains(e.No) && e.AccountId == acc && e.Debit - e.Credit == amount && e.Memo.Contains(name));
                    // Transfers netted their legs per account: the netted entry belongs to every leg.
                    if (hit == null && transfer) hit = cands.FirstOrDefault(e => e.AccountId == acc && e.Memo.Contains(name));
                    if (hit == null) continue;
                    if (!transfer) used.Add(hit.No);
                    pairs.Add((hit.No, v.No));
                    inferred.Add(v.No);
                }
            }
        }
        _rel = (pairs.ToLookup(p => p.Ve, p => p.Gl), pairs.ToLookup(p => p.Gl, p => p.Ve), inferred);
        _relKey = key;
        return _rel.Value;
    }
    (ILookup<int, int>, ILookup<int, int>, HashSet<int>)? _rel;
    (int, int, int, int, int) _relKey;

    // ---------- 存货 - 总账对账 (Inventory - G/L Reconciliation) ----------

    /// The rows that apply to the prototype (no production, no sales shipments) and their accounts from the posting setups; an account
    /// that plays several parts counts in the first row only (the G/L cannot be split between them).
    List<(string Key, string Title, string En, List<int> Accounts)> ReconAccounts()
    {
        var m = M;
        IEnumerable<int> Gen(Func<GeneralSetup, int> f) => m.GeneralSetups.Select(f);
        IEnumerable<int> Inv(Func<InventorySetup, int> f) => m.InventorySetups.Select(f);
        var rows = new List<(string, string, string, IEnumerable<int>)>
        {
            ("inventory", "存货", "Inventory", Inv(s => s.InventoryAccountId).Concat(Values.Select(v => v.InvAccountId))),
            ("inventoryInterim", "存货（暂估）", "Inventory (Interim)", Inv(s => s.InterimAccountId).Concat(Iles.Select(e => e.InterimAccountId))),
            ("directCostApplied", "直接成本应用", "Direct Cost Applied", Gen(g => g.DirectCostAppliedAccountId)),
            ("purchaseVariance", "采购差异", "Purchase Variance", Inv(s => s.PurchVarianceAccountId)),
            ("inventoryAdjmt", "存货调整", "Inventory Adjmt.", Gen(g => g.InvAdjAccountId)),
            ("invtAccrualInterim", "存货应计（暂估）", "Invt. Accrual (Interim)", Gen(g => g.InvtAccrualInterimAccountId).Concat(Iles.Select(e => e.AccrualAccountId))),
            ("cogs", "销售成本", "COGS", Gen(g => g.CogsAccountId)),
            ("materialVariance", "材料差异", "Material Variance", Inv(s => s.MaterialVarianceAccountId)),
        };
        var seen = new HashSet<int>();
        return rows.Select(r => (r.Item1, r.Item2, r.Item3, r.Item4.Where(a => a != 0 && seen.Add(a)).OrderBy(a => m.Acc(a)?.Code, StringComparer.Ordinal).ToList())).ToList();
    }

    /// Inventory column: the value entries' cost on each row's accounts (IntendedGl: also what still waits for the batch); G/L column:
    /// the balance of the row's accounts (all G/L entries, as BC). With an item or location filter the G/L entries are found through
    /// 总账 - 商品分类账关系 (a G/L entry posted for several value entries counts by each one's share). Dates: posting dates of both.
    public List<ReconRow> InventoryGlReconciliation(DateTime? from, DateTime? to, HashSet<int>? items, int? location)
    {
        var rows = ReconAccounts();
        var rowOf = new Dictionary<int, string>();
        foreach (var r in rows) foreach (var a in r.Accounts) rowOf[a] = r.Key;
        bool InDates(DateTime d) => (from == null || d >= from) && (to == null || d <= to);
        bool Pick(ValueEntry v) => (items == null || items.Contains(v.ItemId)) && (location == null || Iles[v.IleNo - 1].LocationId == location);
        var inv = new Dictionary<string, decimal>();
        var gl = new Dictionary<string, decimal>();
        var pendingRows = new Dictionary<string, decimal>();
        var pending = PendingNos();
        foreach (var v in Values.Where(v => InDates(v.Date) && Pick(v)))
            foreach (var (acc, amt) in IntendedGl(v))
                if (rowOf.TryGetValue(acc, out var k))
                {
                    inv[k] = inv.GetValueOrDefault(k) + amt;
                    if (pending.Contains(v.No)) pendingRows[k] = pendingRows.GetValueOrDefault(k) + amt;
                }
        var (_, byGl, _) = Relations();
        var unrelated = new Dictionary<string, decimal>();
        if (items == null && location == null)
        {
            // Year-end closing entries (结转损益, dated on the closing date) are not inventory postings: left out, as a BC date filter
            // without the closing date leaves them out.
            foreach (var e in Entries.Where(e => InDates(e.Date) && !e.Closing))
                if (rowOf.TryGetValue(e.AccountId, out var k))
                {
                    gl[k] = gl.GetValueOrDefault(k) + e.Debit - e.Credit;
                    if (!byGl.Contains(e.No)) unrelated[k] = unrelated.GetValueOrDefault(k) + e.Debit - e.Credit;
                }
        }
        else
        {
            var picked = Values.Where(Pick).Select(v => v.No).ToHashSet();
            foreach (var e in Entries.Where(e => InDates(e.Date) && byGl.Contains(e.No)))
            {
                if (!rowOf.TryGetValue(e.AccountId, out var k)) continue;
                var ves = byGl[e.No].Distinct().ToList();
                if (!ves.Any(picked.Contains)) continue;
                gl[k] = gl.GetValueOrDefault(k) + Share(e, ves, picked);
            }
        }
        var shared = SharedAccounts();
        var list = new List<ReconRow>();
        foreach (var r in rows)
        {
            var i = inv.GetValueOrDefault(r.Key);
            var g = gl.GetValueOrDefault(r.Key);
            if (r.Accounts.Count == 0 && i == 0) continue;
            var warn = new List<string>();
            if (i != g)
            {
                if (pendingRows.GetValueOrDefault(r.Key) is var p && p != 0)
                    warn.Add($"有成本还没过账到总账（{p:N2}，自动成本过账关闭）：运行「过账存货成本到总账」");
                if (unrelated.GetValueOrDefault(r.Key) is var u && u != 0)
                    warn.Add($"总账里有不是价值分录过账的分录（{u:N2}，如手工凭证、采购科目和这个科目相同时的采购）");
                foreach (var a in r.Accounts)
                    if (shared.TryGetValue(a, out var what)) warn.Add($"科目 {M.Acc(a)?.Code} 同时是{what}");
                if (warn.Count == 0) warn.Add("存货和总账不一致");
            }
            list.Add(new ReconRow(r.Key, r.Title, r.En, r.Accounts, i, g, string.Join("；", warn)));
        }
        var ti = list.Sum(x => x.Inventory);
        var tg = list.Sum(x => x.Gl);
        var tw = list.Any(x => x.Warning != "") ? "见上面有警告的行" : "";
        // Purchases with automatic cost posting on post the inventory account against the vendor: the inventory column does not add up to 0.
        list.Add(new ReconRow("total", "合计", "Total", list.SelectMany(x => x.Accounts).ToList(), ti, tg, tw));
        return list;
    }

    /// A G/L entry's amount that belongs to the picked value entries: by each one's own amount on that account.
    decimal Share(GlEntry e, List<int> ves, HashSet<int> picked)
    {
        var amount = e.Debit - e.Credit;
        if (ves.All(picked.Contains)) return amount;
        decimal Own(int no) => IntendedGl(Values[no - 1]).Where(x => x.Acc == e.AccountId).Sum(x => x.Amount);
        var all = ves.Sum(Own);
        var mine = ves.Where(picked.Contains).Sum(Own);
        return all == 0 ? Money.Round(amount * ves.Count(picked.Contains) / ves.Count) : Money.Round(amount * mine / all);
    }

    /// Reconciliation accounts that another posting setup field also uses (the G/L balance then holds those postings too).
    Dictionary<int, string> SharedAccounts()
    {
        var d = new Dictionary<int, string>();
        void Add(int a, string what) { if (a != 0 && !d.ContainsKey(a)) d[a] = what; }
        foreach (var g in M.GeneralSetups) { Add(g.PurchaseAccountId, "一般过账设置的采购科目"); Add(g.SalesAccountId, "一般过账设置的销售科目"); }
        return d;
    }

    /// A reconciliation row's accounts (drill-down: the value entries that post to them).
    public List<int> ReconRowAccounts(string row) => ReconAccounts().FirstOrDefault(r => r.Key == row).Accounts ?? [];
}
