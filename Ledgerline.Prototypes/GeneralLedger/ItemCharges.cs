namespace Ledgerline.Prototypes.GeneralLedger;

/// 收货未开票 (Received Not Invoiced) row: a posted receipt line and what is still not invoiced as of a date.
public record RniRow(Ile Ile, GlDoc Doc, decimal Qty, decimal Invoiced, decimal ExpectedOpen)
{
    public decimal Open => Qty - Invoiced;
}

/// 存货估值 (Inventory Valuation) row: quantity and value as of a date, expected / actual split.
public record ValuationRow(Item Item, decimal Qty, decimal InvoicedQty, decimal Expected, decimal Actual)
{
    public decimal Total => Expected + Actual;
}

/// 入库成本明细 row (an addition, not a BC page): an inbound purchase entry, its goods cost and each item charge.
public record LandedRow(Ile Ile, GlDoc Doc, decimal Goods, decimal ExpectedPart, Dictionary<string, decimal> Charges, decimal Adjust)
{
    public decimal Total => Goods + Charges.Values.Sum();
}

/// Item charges (商品附加费) and expected cost (预期成本: receipt posted before the invoice), BC style:
/// value entries are appended to the item ledger entries; nothing posted is changed.
public partial class GlBook
{
    /// A charge line goes through the same VAT / posting setup lookups as an item line, with the charge's posting groups.
    static Item ChargeItem(ItemCharge c) => new() { Id = 0, No = c.No, Name = $"{c.No} {c.Description}", Type = ItemType.Service, GenProd = c.GenProd, VatProd = c.VatProd };

    /// The invoice side of a charge line: purchase account (vendor's gen. bus. × the charge's gen. prod.) and VAT; returns the cost to assign.
    decimal PostChargeLine(GlDoc d, GlLine l, Item pseudo, Contact contact, VatSetup? tax, TaxCalc? calc, decimal net, ref decimal gross)
    {
        var purch = M.Purchase(pseudo, contact);
        var (vat, nd) = PostLineVat(d, l, pseudo, tax, calc, purch.Id);
        Gl(d, d.Date, purch, net + nd, $"{pseudo.Name}（附加费）", 0, 0, l);
        gross -= net + vat;
        return net + nd;
    }

    /// Each assignment line: a value entry on the item ledger entry (直接成本, 商品附加费编号) and
    /// Dr the entry's inventory account / Cr 直接成本应用科目 (vendor's gen. bus. × the charge's gen. prod.).
    void AssignCharge(GlDoc d, Contact contact, GlLine l, ItemCharge ch, decimal total)
    {
        var assigned = l.Assign.Sum(a => a.Qty);
        if (l.Assign.Count == 0 || assigned != l.Qty) throw new ArgumentException($"附加费 {ch.No} 的数量 {l.Qty:0.#####} 没有全部分配（已分配 {assigned:0.#####}）：BC 要求全部分配后才能开票");
        var dca = M.DirectCostApplied(contact.GenBus, ch.GenProd);
        var left = total;
        for (var i = 0; i < l.Assign.Count; i++)
        {
            var a = l.Assign[i];
            var amt = i == l.Assign.Count - 1 ? left : Money.Round(total * a.Qty / l.Qty);
            left -= amt;
            a.Amount = amt;
            var ile = Iles[a.IleNo - 1];
            var item = M.ItemById(ile.ItemId)!;
            var ve = AddValue(d, ile, d.Date, ile.InvAccountId, dca.Id, amt, false);
            ve.ChargeNo = ch.No;
            var memo = $"{item.Name} 附加费 {ch.No}（{ile.DocNo}）";
            Gl(d, d.Date, new Cell(ile.InvAccountId, InvSource(item, ile, ile.InvAccountId)), amt, memo, ile.LocationId, item.Id, l);
            Gl(d, d.Date, dca, -amt, memo, ile.LocationId, item.Id, l);
            // Standard cost item: the charge does not change the standard value; it all goes to the purchase variance.
            if (IsStandard(item)) PostVariance(d, ile, item, -amt, l);
        }
    }

    /// The receipt: its expected cost as a value entry (预期成本 = 是); with 预期成本过账到总账,
    /// Dr 存货科目（暂估）/ Cr 存货应计科目（暂估）.
    void PostReceiptValue(GlDoc d, Ile ile)
    {
        var item = M.ItemById(ile.ItemId)!;
        // A standard cost item's expected cost is its standard cost (the variance comes with the invoice).
        var amount = IsStandard(item) ? StdValue(item, ile.Qty) : ile.FixedAmount ?? 0;
        var line = d.Lines.FirstOrDefault(x => x.IleNo == ile.No);
        var ve = AddValue(d, ile, d.Date, ile.InvAccountId, ile.AccrualAccountId, amount, false);
        ve.ExpectedAmount = amount; ve.ExpectedCost = true; ve.IleQty = ile.Qty;
        if (ile.InterimAccountId == 0) return;
        ve.ExpectedPostedToGl = amount;
        Gl(d, d.Date, new Cell(ile.InterimAccountId, "存货过账设置 · 存货科目（暂估）"), amount, $"{item.Name} 收货（预期成本）", ile.LocationId, item.Id, line);
        Gl(d, d.Date, new Cell(ile.AccrualAccountId, "一般过账设置 · 存货应计科目（暂估）"), -amount, $"{item.Name} 收货未开票（预期成本）", ile.LocationId, item.Id, line);
    }

    /// The invoice side of a line invoicing a receipt: VAT only here; the cost goes on the receipt's entry afterwards.
    decimal PostReceiptInvoiceLine(GlDoc d, GlLine l, Item item, VatSetup? tax, TaxCalc? calc, decimal net, ref decimal gross)
    {
        var ile = Iles[l.ReceiptIleNo - 1];
        var (vat, nd) = PostLineVat(d, l, item, tax, calc, ile.InvAccountId);
        gross -= net + vat;
        return net + nd;
    }

    /// Invoicing a receipt (BC): one value entry on the receipt's item ledger entry with 成本金额（预期）= − the expected cost of the
    /// quantity invoiced and 成本金额（实际）= the invoiced cost, 已开票数量 = the quantity; the interim accounts are reversed
    /// and the actual cost debits the inventory account. The difference reaches what was sold through Adjust Cost.
    void InvoiceReceipt(GlDoc d, GlLine l, decimal actual)
    {
        var ile = Iles[l.ReceiptIleNo - 1];
        var item = M.ItemById(ile.ItemId)!;
        var vs = Values.Where(v => v.IleNo == ile.No).ToList();
        var open = ile.Qty - vs.Sum(v => v.InvoicedQty);
        if (l.Qty > open) throw new ArgumentException($"{ile.DocNo} 的 {item.Name} 只剩 {open:0.###} 没开票，不能开 {l.Qty:0.###}");
        decimal expOpen = vs.Sum(v => v.ExpectedAmount), glOpen = vs.Sum(v => v.ExpectedPostedToGl);
        var rev = l.Qty == open ? expOpen : Money.Round(expOpen * l.Qty / open);
        var revGl = l.Qty == open ? glOpen : Money.Round(glOpen * l.Qty / open);
        // 自动成本过账 off: the actual cost is posted later against 直接成本应用科目 (InventoryPosting.cs).
        var dca = DeferredDca(d, item);
        var ve = AddValue(d, ile, d.Date, ile.InvAccountId, dca?.Id ?? 0, actual - rev, false);
        ve.ExpectedAmount = -rev; ve.ExpectedPostedToGl = -revGl; ve.InvoicedQty = l.Qty;
        if (revGl != 0)
        {
            Gl(d, d.Date, new Cell(ile.AccrualAccountId, "收货时的存货应计科目（暂估）"), revGl, $"{item.Name} 冲回预期成本（{ile.DocNo}）", ile.LocationId, item.Id, l);
            Gl(d, d.Date, new Cell(ile.InterimAccountId, "收货时的存货科目（暂估）"), -revGl, $"{item.Name} 冲回预期成本（{ile.DocNo}）", ile.LocationId, item.Id, l);
        }
        Gl(d, d.Date, new Cell(ile.InvAccountId, InvSource(item, ile, ile.InvAccountId)), actual, $"{item.Name} 存货（实际成本，{ile.DocNo}）", ile.LocationId, item.Id, l);
        if (dca != null) DeferredPurchase(d, item, dca, actual, ile.LocationId, l);
        if (IsStandard(item)) ReceiptVariance(d, ile, item, l, vs, open, actual);
    }

    // What was posted directly (not by Adjust Cost) to each item ledger entry; kept up to date as value entries are appended.
    Dictionary<int, decimal> _direct = new();
    int _directCount, _directVersion = -1;
    Dictionary<int, decimal> DirectCosts()
    {
        if (_directVersion != _version || _directCount > Values.Count) { _direct = new(); _directCount = 0; _directVersion = _version; }
        for (; _directCount < Values.Count; _directCount++)
        {
            var v = Values[_directCount];
            // Revaluations are not the entry's own cost: the replay puts them in at their date (Revaluation.cs).
            if (!v.IsAdjustment && v.EntryType != ValueEntryType.Revaluation) _direct[v.IleNo] = _direct.GetValueOrDefault(v.IleNo) + v.Amount;
        }
        return _direct;
    }

    // ---------- views ----------
    /// 已开票数量 per item ledger entry: a receipt's from its value entries; everything else is invoiced when posted.
    public Dictionary<int, decimal> InvoicedQtys(DateTime? asOf = null)
    {
        var d = new Dictionary<int, decimal>();
        foreach (var v in Values)
            if (v.InvoicedQty != 0 && (asOf == null || v.Date <= asOf)) d[v.IleNo] = d.GetValueOrDefault(v.IleNo) + v.InvoicedQty;
        return d;
    }

    /// 收货未开票 (Received Not Invoiced) as of a date.
    public List<RniRow> ReceivedNotInvoiced(DateTime asOf)
    {
        var inv = InvoicedQtys(asOf);
        var exp = Values.Where(v => v.Date <= asOf && v.ExpectedAmount != 0).GroupBy(v => v.IleNo).ToDictionary(g => g.Key, g => g.Sum(v => v.ExpectedAmount));
        return Iles.Where(e => e.FromReceipt && e.Date <= asOf)
            .Select(e => new RniRow(e, Doc(e.DocId)!, e.Qty, inv.GetValueOrDefault(e.No), exp.GetValueOrDefault(e.No)))
            .Where(r => r.Open != 0).ToList();
    }

    /// 存货估值 (Inventory Valuation) as of a date: quantity by item ledger entry date, value by value entry posting date.
    public List<ValuationRow> InventoryValuation(DateTime asOf)
    {
        var qty = new Dictionary<int, decimal>();
        var invoiced = new Dictionary<int, decimal>();
        var inv = InvoicedQtys(asOf);
        foreach (var e in Iles.Where(e => e.Date <= asOf))
        {
            qty[e.ItemId] = qty.GetValueOrDefault(e.ItemId) + e.Qty;
            invoiced[e.ItemId] = invoiced.GetValueOrDefault(e.ItemId) + (e.FromReceipt || e.FromShipment ? inv.GetValueOrDefault(e.No) : e.Qty);
        }
        var exp = new Dictionary<int, decimal>();
        var act = new Dictionary<int, decimal>();
        foreach (var v in Values.Where(v => v.Date <= asOf))
        {
            exp[v.ItemId] = exp.GetValueOrDefault(v.ItemId) + v.ExpectedAmount;
            act[v.ItemId] = act.GetValueOrDefault(v.ItemId) + v.ActualAmount;
        }
        return qty.Keys.Union(act.Keys).Union(exp.Keys).Select(id => M.ItemById(id)!)
            .Select(i => new ValuationRow(i, qty.GetValueOrDefault(i.Id), invoiced.GetValueOrDefault(i.Id), exp.GetValueOrDefault(i.Id), act.GetValueOrDefault(i.Id)))
            .Where(r => r.Qty != 0 || r.Total != 0).OrderBy(r => r.Item.No).ToList();
    }

    /// Expected cost posted to G/L up to a date (what the interim accounts should hold).
    public decimal ExpectedPostedToGl(DateTime asOf)
    {
        // 自动成本过账 off (InventoryPosting.cs): what still waits in 过账值分录到总账 is not in the G/L yet.
        var pending = PendingNos();
        return Values.Where(v => v.Date <= asOf).Sum(v => ExpectedCostPostedToGl(v, pending));
    }

    /// The inventory G/L accounts: the posting setup's inventory accounts (and any an entry used), and the interim accounts.
    public (List<int> Inventory, List<int> Interim) InventoryAccounts()
    {
        var interim = M.InventorySetups.Select(s => s.InterimAccountId).Concat(Iles.Select(e => e.InterimAccountId)).Where(a => a != 0).Distinct().ToList();
        var inv = M.InventorySetups.Select(s => s.InventoryAccountId).Concat(Values.Select(v => v.InvAccountId)).Where(a => a != 0 && !interim.Contains(a))
            .Distinct().OrderBy(a => M.Acc(a)?.Code).ToList();
        return (inv, interim.OrderBy(a => M.Acc(a)?.Code).ToList());
    }

    public decimal BalanceAt(int account, DateTime asOf) => Entries.Where(e => e.AccountId == account && e.Date <= asOf).Sum(e => e.Debit - e.Credit);

    /// 入库成本明细 (addition): every inbound purchase entry (receipt, or invoice that received goods) with its goods cost, each item charge
    /// and later cost adjustments, from its value entries.
    public List<LandedRow> LandedCosts(string? docNo = null)
    {
        var byIle = Values.ToLookup(v => v.IleNo);
        var list = new List<LandedRow>();
        foreach (var e in Iles.Where(e => e.FixedAmount != null && e.Qty > 0 && (docNo == null || e.DocNo == docNo)))
        {
            var doc = Doc(e.DocId);
            if (doc == null || doc.Kind is not (GlKind.PurchaseReceipt or GlKind.PurchaseInvoice)) continue;
            var vs = byIle[e.No].ToList();
            var charges = vs.Where(v => v.ChargeNo != null).GroupBy(v => v.ChargeNo!).ToDictionary(g => g.Key, g => g.Sum(v => v.Amount));
            // Goods and charges: what was paid (直接成本); variances, revaluations and cost adjustments are later adjustments.
            bool Direct(ValueEntry v) => !v.IsAdjustment && v.EntryType == ValueEntryType.DirectCost;
            charges = vs.Where(v => v.ChargeNo != null && Direct(v)).GroupBy(v => v.ChargeNo!).ToDictionary(g => g.Key, g => g.Sum(v => v.Amount));
            list.Add(new LandedRow(e, doc, vs.Where(v => v.ChargeNo == null && Direct(v)).Sum(v => v.Amount),
                vs.Sum(v => v.ExpectedAmount), charges, vs.Where(v => !Direct(v)).Sum(v => v.Amount)));
        }
        return list;
    }
}
