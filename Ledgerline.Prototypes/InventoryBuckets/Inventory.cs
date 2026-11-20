namespace Ledgerline.Prototypes.InventoryBuckets;

public record JournalResult(List<JournalLine> Lines, List<string> Notes);

/// Inventory core: movements from documents, moving-average replay, journals.
public partial class Book
{
    /// Current movements, rebuilt from documents by Recalc().
    public List<Movement> Movements { get; private set; } = new();

    public void Recalc() => Movements = Replay(Docs);

    /// Accounts this line would post to with today's buckets.
    public Frozen Freeze(Doc d, DocLine l)
    {
        var item = ItemById(l.ItemId);
        if (item == null) return new(0, 0, 0, 0, 0, "");
        var bpg = ContactById(d.ContactId)?.BusinessPostingGroupId ?? 0;
        var names = string.Join(" ", new[] { BucketKind.ItemPosting, BucketKind.InventoryPosting }
            .Select(k => Resolve(item, k, 0).Bucket?.Name ?? "?"));
        return new(SalesAccount(item, bpg), CogsAccount(item, bpg), AdjustmentAccount(item, bpg),
            InventoryAccount(item, d.LocationId), InventoryAccount(item, d.ToLocationId), names);
    }

    public void SaveDoc(Doc draft)
    {
        // Accounts are fixed at save time: later bucket changes affect future documents only.
        // Lines keep their accounts on edit unless the editor cleared them (item, contact or location changed).
        foreach (var l in draft.Lines) l.Frozen ??= Freeze(draft, l);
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

    /// Quantity is never stored: sum movements.
    public decimal Qty(int itemId, int locationId) =>
        Movements.Where(m => m.ItemId == itemId && m.LocationId == locationId).Sum(m => m.Qty);

    public decimal Qty(int itemId) => Movements.Where(m => m.ItemId == itemId).Sum(m => m.Qty);

    public decimal Value(int itemId) =>
        Movements.Where(m => m.ItemId == itemId).LastOrDefault()?.RunValue ?? 0m;

    // ---------- movements ----------
    static IEnumerable<Movement> MovementsOf(Doc d)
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
                case DocKind.Transfer:
                    var o = M(d.LocationId, -l.Qty); o.IsTransferLeg = true; yield return o;
                    var n = M(d.ToLocationId, l.Qty); n.IsTransferLeg = true; yield return n;
                    break;
                case DocKind.Adjustment:
                    yield return M(d.LocationId, l.Qty);
                    break;
            }
        }
    }

    /// Replay every item from scratch: date, then creation order, then line.
    public static List<Movement> Replay(IEnumerable<Doc> docs)
    {
        var all = docs.SelectMany(MovementsOf)
            .OrderBy(m => m.Date).ThenBy(m => m.Seq).ThenBy(m => m.LineNo).ToList();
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
                    // 2. Inbound: document amount, or current average for adjustments.
                    var amount = m.InAmount ?? Money.Round(m.Qty * unit);
                    q += m.Qty; v += amount; m.Cost = amount;
                }
                else
                {
                    // 3. Outbound at current average; taking the last unit takes all value.
                    var outQty = -m.Qty;
                    var cost = q > 0 && outQty == q ? v : Money.Round(outQty * unit);
                    q -= outQty; v -= cost; m.Cost = -cost;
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
        if (copy.Id == 0) { copy.Id = -1; copy.Seq = int.MaxValue; }
        var docs = Docs.Where(d => d.Id != copy.Id).Append(copy);
        return Journal(copy, Replay(docs));
    }

    static void Post(List<JournalLine> lines, int acc, decimal debitMinusCredit, string memo)
    {
        if (debitMinusCredit == 0) return;
        lines.Add(debitMinusCredit > 0
            ? new JournalLine { AccountId = acc, Debit = debitMinusCredit, Memo = memo }
            : new JournalLine { AccountId = acc, Credit = -debitMinusCredit, Memo = memo });
    }

    JournalResult Journal(Doc d, List<Movement> moves)
    {
        var lines = new List<JournalLine>();
        var notes = new List<string>();
        var contact = ContactById(d.ContactId);
        var bpg = contact?.BusinessPostingGroupId ?? 0;
        var mine = moves.Where(m => m.DocId == d.Id).ToList();
        decimal gross = 0;

        for (var i = 0; i < d.Lines.Count; i++)
        {
            var l = d.Lines[i];
            var item = ItemById(l.ItemId);
            if (item == null || l.Qty == 0) continue;
            var tag = $"{item.Name}";
            var acc = l.Frozen ?? Freeze(d, l);
            var lineMoves = mine.Where(m => m.LineNo == i).ToList();
            var cost = lineMoves.Sum(m => m.IsTransferLeg ? (m.Qty > 0 ? m.Cost : 0) : -m.Cost);
            var tax = Tax(l.TaxCodeId);
            var net = Money.Round(l.Qty * l.Price);
            var taxAmt = Money.Round(net * (tax?.Rate ?? 0));
            switch (d.Kind)
            {
                case DocKind.Purchase:
                    // Perpetual inventory: goods go straight to the inventory account.
                    Post(lines, acc.Inventory, net, $"{tag} 入库");
                    Post(lines, tax?.InputAccountId ?? 0, taxAmt, $"{tag} 进项税 {tax?.Code}");
                    gross += net + taxAmt;
                    break;
                case DocKind.Sale:
                    Post(lines, acc.Sales, -net, $"{tag} 收入");
                    Post(lines, tax?.OutputAccountId ?? 0, -taxAmt, $"{tag} 销项税 {tax?.Code}");
                    Post(lines, acc.Cogs, cost, $"{tag} 销售成本");
                    Post(lines, acc.Inventory, -cost, $"{tag} 出库");
                    gross += net + taxAmt;
                    break;
                case DocKind.Transfer:
                    var from = acc.Inventory;
                    var to = acc.InventoryTo;
                    if (from == to)
                        notes.Add($"{tag}：两个仓库存货科目相同（{AccLabel(from)}），只动数量，不出分录。");
                    else
                    {
                        Post(lines, to, cost, $"{tag} 调入 {LocName(d.ToLocationId)}");
                        Post(lines, from, -cost, $"{tag} 调出 {LocName(d.LocationId)}");
                    }
                    break;
                case DocKind.Adjustment:
                    var adj = acc.Adjustment;
                    var value = -cost; // signed: + for gain
                    Post(lines, acc.Inventory, value, $"{tag} 调整");
                    Post(lines, adj, -value, $"{tag} 调整");
                    break;
            }
        }
        if (d.Kind == DocKind.Purchase) Post(lines, PayableAccountId, -gross, "应付");
        if (d.Kind == DocKind.Sale && gross != 0) lines.Insert(0, new JournalLine { AccountId = ReceivableAccountId, Debit = gross, Memo = "应收" });

        // Residual when quantity returns to zero with value left.
        foreach (var m in mine.Where(m => m.Residual != 0))
        {
            var item = ItemById(m.ItemId)!;
            var line = d.Lines[m.LineNo];
            var lacc = line.Frozen ?? Freeze(d, line);
            Post(lines, lacc.Cogs, m.Residual, $"{item.Name} 数量归零余值");
            Post(lines, lacc.Inventory, -m.Residual, $"{item.Name} 数量归零余值");
            notes.Add($"{item.Name}：数量回到 0 但还剩价值 {m.Residual:N2}，转入销售成本。");
        }
        return new(lines, notes);
    }
}
