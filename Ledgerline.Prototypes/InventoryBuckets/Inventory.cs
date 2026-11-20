namespace Ledgerline.Prototypes.InventoryBuckets;

public record JournalResult(List<JournalLine> Lines, List<string> Notes);

/// Inventory core: movements from documents, moving-average replay, journals.
/// Accounts are resolved by each document's own date from the dated bucket history.
public partial class Book
{
    /// Current movements, rebuilt from documents by Recalc().
    public List<Movement> Movements { get; private set; } = new();

    public void Recalc() => Movements = Replay(Docs);

    public void SaveDoc(Doc draft)
    {
        var i = Docs.FindIndex(d => d.Id == draft.Id);
        if (i >= 0) Docs[i] = draft;
        else
        {
            draft.Id = NextId();
            draft.Seq = NextSeq();
            Docs.Add(draft);
        }
        Recalc();
    }

    public void DeleteDoc(int id)
    {
        Docs.RemoveAll(d => d.Id == id);
        Recalc();
    }

    /// Draft change document: move items to a bucket from a date.
    public Doc ItemChangeDoc(DateTime date, BucketKind kind, int targetBucketId, IEnumerable<int> itemIds) => new()
    {
        Kind = DocKind.BucketChange, No = NextNo("BC"), Date = date, ChangeKind = kind, TargetBucketId = targetBucketId,
        Lines = itemIds.Select(id => new DocLine { ItemId = id, Qty = 0 }).ToList()
    };

    /// Draft change document: new settings for buckets from a date.
    public Doc SettingChangeDoc(DateTime date, IEnumerable<Bucket> versions)
    {
        var vs = versions.Select(v => v.Copy()).ToList();
        return new() { Kind = DocKind.BucketChange, No = NextNo("BC"), Date = date, ChangeKind = vs.FirstOrDefault()?.Kind ?? BucketKind.Costing, Versions = vs };
    }

    public string NextNo(string prefix)
    {
        var next = Docs.Select(d => d.No.StartsWith(prefix + "-") && int.TryParse(d.No[(prefix.Length + 1)..], out var n) ? n : 0)
            .DefaultIfEmpty(0).Max() + 1;
        return $"{prefix}-{next:000}";
    }

    /// Quantity is never stored: sum movements.
    public decimal Qty(int itemId, int locationId) =>
        Movements.Where(m => m.ItemId == itemId && m.LocationId == locationId).Sum(m => m.Qty);

    public decimal Qty(int itemId) => Movements.Where(m => m.ItemId == itemId).Sum(m => m.Qty);

    public decimal Value(int itemId) =>
        Movements.Where(m => m.ItemId == itemId).LastOrDefault()?.RunValue ?? 0m;

    // ---------- movements ----------
    IEnumerable<Movement> MovementsOf(Doc d)
    {
        for (var i = 0; i < d.Lines.Count; i++)
        {
            var l = d.Lines[i];
            if (l.ItemId == 0 || l.Qty == 0) continue;
            Movement M(int loc, decimal qty) => new()
            {
                DocId = d.Id, DocNo = d.No, Kind = d.Kind, Date = d.Date, Seq = d.Seq, LineNo = i,
                ItemId = l.ItemId, LocationId = loc, Qty = qty
            };
            switch (d.Kind)
            {
                case DocKind.Purchase:
                    var p = M(d.LocationId, l.Qty);
                    p.InAmount = Money.Round(l.Qty * l.Price);
                    yield return p;
                    break;
                case DocKind.Sale:
                    yield return M(d.LocationId, -l.Qty);
                    break;
                case DocKind.SalesReturn:
                    var r = M(d.LocationId, l.Qty);
                    r.ReturnOfDocId = d.OriginalDocId; r.ReturnOfLine = l.OriginalLine;
                    yield return r;
                    break;
                case DocKind.Transfer:
                    var o = M(d.LocationId, -l.Qty); o.IsTransferLeg = true; yield return o;
                    var n = M(d.ToLocationId, l.Qty); n.IsTransferLeg = true; yield return n;
                    break;
                case DocKind.Adjustment:
                    yield return M(d.LocationId, l.Qty);
                    break;
                case DocKind.BucketChange:
                    break;
            }
        }
    }

    /// Replay every item from scratch: date, then creation order, then line.
    public List<Movement> Replay(IEnumerable<Doc> docs)
    {
        var all = docs.SelectMany(MovementsOf)
            .OrderBy(m => m.Date).ThenBy(m => m.Seq).ThenBy(m => m.LineNo).ToList();
        var outUnit = new Dictionary<(int, int), decimal>();
        foreach (var itemMoves in all.GroupBy(m => m.ItemId))
        {
            decimal q = 0, v = 0, lastUnit = 0;
            foreach (var m in itemMoves)
            {
                var unit = q > 0 ? v / q : lastUnit;
                if (m.IsTransferLeg)
                {
                    // 1. Transfer moves quantity between locations; total value is unchanged.
                    var c = Money.Round(Math.Abs(m.Qty) * unit);
                    m.Cost = m.Qty < 0 ? -c : c;
                }
                else if (m.Qty > 0)
                {
                    // 2. Inbound: document amount; a return comes back at the cost it went out at;
                    //    an adjustment at the current average.
                    var returnUnit = m.ReturnOfDocId != 0 && outUnit.TryGetValue((m.ReturnOfDocId, m.ReturnOfLine), out var u) ? u : unit;
                    var amount = m.InAmount ?? Money.Round(m.Qty * returnUnit);
                    q += m.Qty; v += amount; m.Cost = amount;
                }
                else
                {
                    // 3. Outbound at current average; taking the last unit takes all value.
                    var outQty = -m.Qty;
                    var cost = q > 0 && outQty == q ? v : Money.Round(outQty * unit);
                    q -= outQty; v -= cost; m.Cost = -cost;
                    outUnit[(m.DocId, m.LineNo)] = cost / outQty;
                }
                // 4. Quantity 0 but value left: residual goes to COGS.
                if (q == 0 && v != 0) { m.Residual = v; v = 0; }
                if (q > 0) lastUnit = v / q;
                m.RunQty = q;
                m.RunValue = v;
                m.UnitCost = Money.RoundUnit(q > 0 ? v / q : lastUnit);
            }
        }
        return all;
    }

    // ---------- journals ----------
    public JournalResult Journal(Doc d) => Journal(d, Movements);

    /// Journal for an unsaved draft: replay with the draft in place.
    public JournalResult Preview(Doc draft)
    {
        var copy = draft.Copy();
        if (copy.Id == 0) copy.Id = -1;
        var docs = Docs.Where(d => d.Id != copy.Id).Append(copy).ToList();
        // A draft change document must also count in the history while previewing.
        var saved = Docs.ToList();
        Docs.Clear(); Docs.AddRange(docs);
        try { return Journal(copy, Replay(docs)); }
        finally { Docs.Clear(); Docs.AddRange(saved); }
    }

    static void Post(List<JournalLine> lines, Cell acc, decimal debitMinusCredit, string memo)
    {
        if (debitMinusCredit == 0) return;
        lines.Add(debitMinusCredit > 0
            ? new JournalLine { AccountId = acc.Id, Debit = debitMinusCredit, Memo = memo, Source = acc.Source }
            : new JournalLine { AccountId = acc.Id, Credit = -debitMinusCredit, Memo = memo, Source = acc.Source });
    }

    JournalResult Journal(Doc d, List<Movement> moves)
    {
        if (d.Kind == DocKind.BucketChange) return ChangeJournal(d, moves);
        var lines = new List<JournalLine>();
        var notes = new List<string>();
        var at = d.At;
        var bpg = ContactById(d.ContactId)?.BusinessPostingGroupId ?? 0;
        var mine = moves.Where(m => m.DocId == d.Id).ToList();
        var original = d.Kind == DocKind.SalesReturn ? Docs.FirstOrDefault(x => x.Id == d.OriginalDocId) : null;
        decimal gross = 0;

        for (var i = 0; i < d.Lines.Count; i++)
        {
            var l = d.Lines[i];
            var item = ItemById(l.ItemId);
            if (item == null || l.Qty == 0) continue;
            var tag = item.Name;
            var lineMoves = mine.Where(m => m.LineNo == i).ToList();
            var cost = lineMoves.Sum(m => m.IsTransferLeg ? (m.Qty > 0 ? m.Cost : 0) : -m.Cost);
            var tax = Tax(l.TaxCodeId);
            var net = Money.Round(l.Qty * l.Price);
            var taxAmt = Money.Round(net * (tax?.Rate ?? 0));
            var taxSrc = new Cell(0, $"税码 {tax?.Code}");
            switch (d.Kind)
            {
                case DocKind.Purchase:
                    // Perpetual inventory: goods go straight to the inventory account.
                    Post(lines, Inventory(item, d.LocationId, at), net, $"{tag} 入库");
                    Post(lines, taxSrc with { Id = tax?.InputAccountId ?? 0 }, taxAmt, $"{tag} 进项税");
                    gross += net + taxAmt;
                    break;
                case DocKind.Sale:
                    Post(lines, Sales(item, bpg, at), -net, $"{tag} 收入");
                    Post(lines, taxSrc with { Id = tax?.OutputAccountId ?? 0 }, -taxAmt, $"{tag} 销项税");
                    Post(lines, Cogs(item, bpg, at), cost, $"{tag} 销售成本");
                    Post(lines, Inventory(item, d.LocationId, at), -cost, $"{tag} 出库");
                    gross += net + taxAmt;
                    break;
                case DocKind.SalesReturn:
                    // Revenue, COGS and tax reverse exactly where the original invoice line posted them.
                    var oat = original?.At ?? at;
                    var obpg = ContactById(original?.ContactId ?? 0)?.BusinessPostingGroupId ?? 0;
                    var src = $"（原发票 {original?.No}）";
                    var s = Sales(item, obpg, oat); var c = Cogs(item, obpg, oat);
                    Post(lines, s with { Source = s.Source + src }, net, $"{tag} 退货冲收入");
                    Post(lines, new Cell(tax?.OutputAccountId ?? 0, $"税码 {tax?.Code}{src}"), taxAmt, $"{tag} 冲销项税");
                    var back = -cost; // value coming back into stock, at the cost it went out at
                    Post(lines, Inventory(item, d.LocationId, at), back, $"{tag} 退回入库");
                    Post(lines, c with { Source = c.Source + src }, -back, $"{tag} 冲销售成本");
                    gross += net + taxAmt;
                    break;
                case DocKind.Transfer:
                    var from = Inventory(item, d.LocationId, at);
                    var to = Inventory(item, d.ToLocationId, at);
                    if (from.Id == to.Id)
                        notes.Add($"{tag}：两个仓库存货科目相同（{AccLabel(from.Id)}），只动数量，不出分录。");
                    else
                    {
                        Post(lines, to, cost, $"{tag} 调入 {LocName(d.ToLocationId)}");
                        Post(lines, from, -cost, $"{tag} 调出 {LocName(d.LocationId)}");
                    }
                    break;
                case DocKind.Adjustment:
                    var value = -cost; // signed: + for gain
                    Post(lines, Inventory(item, d.LocationId, at), value, $"{tag} 调整");
                    Post(lines, Adjustment(item, 0, at), -value, $"{tag} 调整");
                    break;
            }
        }
        var arap = new Cell(0, "往来科目");
        if (d.Kind == DocKind.Purchase) Post(lines, arap with { Id = PayableAccountId }, -gross, "应付");
        if (d.Kind == DocKind.Sale && gross != 0) lines.Insert(0, new JournalLine { AccountId = ReceivableAccountId, Debit = gross, Memo = "应收", Source = arap.Source });
        if (d.Kind == DocKind.SalesReturn) Post(lines, arap with { Id = ReceivableAccountId }, -gross, "冲应收");

        // Residual when quantity returns to zero with value left.
        foreach (var m in mine.Where(m => m.Residual != 0))
        {
            var item = ItemById(m.ItemId)!;
            Post(lines, Cogs(item, bpg, at), m.Residual, $"{item.Name} 数量归零余值");
            Post(lines, Inventory(item, m.LocationId, at), -m.Residual, $"{item.Name} 数量归零余值");
            notes.Add($"{item.Name}：数量回到 0 但还剩价值 {m.Residual:N2}，转入销售成本。");
        }
        return new(lines, notes);
    }

    /// Items affected by a change document, with their bucket before and after it.
    public List<(Item Item, Bucket? Old, Bucket? New)> Affected(Doc d)
    {
        var at = d.At;
        if (!d.IsSettingChange)
            return d.Lines.Select(l => ItemById(l.ItemId)).OfType<Item>()
                .Select(i => (i, ItemBucket(i, d.ChangeKind, at), VersionAt(d.TargetBucketId, at))).ToList();
        return d.Versions.SelectMany(v => Items.Where(i => BucketIdAt(i, v.Kind, at) == v.Id)
            .Select(i => (i, VersionAt(v.Id, at), (Bucket?)v))).ToList();
    }

    /// Inventory value booked per location for an item before a point (what sits in each location's account).
    public Dictionary<int, decimal> BookedByLocation(int itemId, At at, List<Movement> moves) =>
        moves.Where(m => m.ItemId == itemId && m.At.Before(at)).GroupBy(m => m.LocationId)
            .ToDictionary(g => g.Key, g => g.Sum(m => m.Cost - m.Residual));

    JournalResult ChangeJournal(Doc d, List<Movement> moves)
    {
        var lines = new List<JournalLine>();
        var notes = new List<string>();
        foreach (var (item, oldB, newB) in Affected(d))
        {
            if (newB == null) continue;
            var label = $"{item.Name}：{oldB?.Name ?? "（无）"} → {newB.Name}";
            switch (newB.Kind)
            {
                case BucketKind.InventoryPosting:
                    // Move the stock's booked value, per location, from the old account to the new one.
                    var moved = false;
                    foreach (var (loc, amount) in BookedByLocation(item.Id, d.At, moves))
                    {
                        var from = InventoryOf(oldB, loc);
                        var to = InventoryOf(newB, loc);
                        if (from.Id == to.Id || amount == 0) continue;
                        Post(lines, to, amount, $"{item.Name} {LocName(loc)} 转入");
                        Post(lines, from, -amount, $"{item.Name} {LocName(loc)} 转出");
                        moved = true;
                    }
                    if (!moved) notes.Add($"{label}，没有要转的存货余额。");
                    break;
                case BucketKind.Costing:
                    var ms = moves.Where(m => m.ItemId == item.Id && m.At.Before(d.At)).ToList();
                    var q = ms.Sum(m => m.Qty);
                    var v = ms.LastOrDefault()?.RunValue ?? 0;
                    notes.Add(oldB?.Method == newB.Method ? $"{label}，计价方法不变。"
                        : $"{label}：{oldB?.Method.Text()} → {newB.Method.Text()}；当前 {q:0.###} 件、价值 {v:N2} 作为一个期初批次（只显示）。");
                    break;
                default:
                    notes.Add($"{label}，从 {d.Date:yyyy-MM-dd} 起生效，不出分录。");
                    break;
            }
        }
        return new(lines, notes);
    }
}
