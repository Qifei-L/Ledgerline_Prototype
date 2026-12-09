namespace Ledgerline.Domain.GeneralLedger;

/// 收货未开票 (Received Not Invoiced) row: a posted receipt line and what is still not invoiced as of a date.
public record RniRow(Ile Ile, GlDoc Doc, decimal Qty, decimal Invoiced, decimal ExpectedOpen)
{
    public decimal Open => Qty - Invoiced;
}

/// 发货未开票 (Shipped Not Invoiced) row: a posted sales shipment line and what is still not invoiced as of a date.
public record SniRow(Ile Ile, GlDoc Doc, decimal QtyShipped, decimal QtyInvoiced, decimal ExpectedCogsOpen)
{
    public decimal Open => QtyShipped - QtyInvoiced;
}

/// 退货未开贷项 (Returned Not Credited) row: a posted sales return receipt or purchase return shipment still not credited as of a date.
public record RncRow(string Side, Ile Ile, GlDoc Doc, decimal QtyReturned, decimal QtyCredited, decimal ExpectedOpen)
{
    public decimal Open => QtyReturned - QtyCredited;
}

/// 存货-总账对账行: compares subledger inventory / expected values vs actual G/L balances per account.
public record InvGlReconRow(string AccountCode, string AccountName, string Bucket, decimal SubledgerValue, decimal GlBalance)
{
    public decimal Difference => SubledgerValue - GlBalance;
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
    static Item ChargeItem(ItemCharge c) => new() { Id = 0, No = c.No, Name = $"{c.No} {c.Description}", Type = ItemType.Service, GenProd = c.GenProd, PurchaseTaxIds = c.TaxIds.ToList() };

    /// The invoice side of a charge line: purchase account and taxes; returns the cost to assign.
    decimal PostChargeLine(GlDoc d, GlLine l, Item pseudo, Contact contact, LineTaxResult calc, decimal net, ref decimal gross)
    {
        var purch = M.Purchase(pseudo, contact);
        l.ChargeAccountId = AccountId.From(purch.Id);
        var (vat, nd) = PostLineTaxes(d, l, pseudo, calc, purch.Id);
        Gl(d, d.Date, purch, net + nd, $"{pseudo.Name}（附加费）", 0, 0, l, NetF(1, true));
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
        l.DirectCostAppliedId = AccountId.From(dca.Id);
        var left = total;
        for (var i = 0; i < l.Assign.Count; i++)
        {
            var a = l.Assign[i];
            var amt = i == l.Assign.Count - 1 ? left : Money.Round(total * a.Qty / l.Qty);
            left -= amt;
            a.Amount = amt;
            var ile = Iles[a.IleNo - 1];
            var item = M.ItemById(ile.ItemId)!;
            var memo = $"{item.Name} 附加费 {ch.No}（{ile.DocNo}）";
            if (item.Costing == CostingMethod.Standard)
            {
                // Standard Cost items keep inventory strictly at StandardCost; landed charges post to Purchase Variance.
                var varCell = M.PurchaseVariance(item, contact);
                var ve = AddValue(d, ile, d.Date, 0, varCell.Id, amt, false);
                ve.EntryType = ValueEntryType.Variance;
                ve.ChargeNo = ch.No;
                Gl(d, d.Date, varCell, amt, $"{memo}（标准成本采购价差）", ile.LocationId, item.Id, l);
                Gl(d, d.Date, dca, -amt, memo, ile.LocationId, item.Id, l);
            }
            else
            {
                var ve = AddValue(d, ile, d.Date, ile.InvAccountId, dca.Id, amt, false);
                ve.ChargeNo = ch.No;
                Gl(d, d.Date, new Cell(ile.InvAccountId, InvSource(item, ile, ile.InvAccountId)), amt, memo, ile.LocationId, item.Id, l);
                Gl(d, d.Date, dca, -amt, memo, ile.LocationId, item.Id, l);
            }
        }
    }

    /// The credit memo side of a charge line that reverses an invoice's charge line: taxes mirrored, and the purchase account the
    /// original line posted to credited back (the credit memo's own amount, as every credit memo line).
    void PostChargeCreditLine(GlDoc d, GlLine l, GlLine ol, GlDoc orig, Item pseudo, LineTaxResult calc, decimal net, ref decimal gross)
    {
        if (ol.ChargeAccountId == 0 || ol.Assign.Count == 0)
            throw new ArgumentException($"{orig.No} 的附加费 {ol.ChargeNo} 过账时没有记下采购科目和分配：不能照原样冲销");
        l.ChargeAccountId = ol.ChargeAccountId; l.DirectCostAppliedId = ol.DirectCostAppliedId;
        var (vat, nd) = PostLineTaxes(d, l, pseudo, calc, ol.ChargeAccountId);
        Gl(d, d.Date, new Cell(ol.ChargeAccountId, $"附加费采购科目（原 {orig.No}）"), -(net + nd), $"{pseudo.Name}（冲附加费）", 0, 0, l, NetF(-1, true));
        gross += net + vat;
    }

    /// 冲销 of an invoice's charge lines: on each item ledger entry an assignment went to, a value entry of the same kind, the same
    /// accounts and charge, with the opposite amount; G/L Cr the entry's inventory account (Standard items: the purchase variance
    /// account) / Dr the 直接成本应用科目 the original credited. The next 调整成本 carries the reduction on to what was sold.
    void UnassignCharges(GlDoc d, GlDoc orig, List<(GlLine Line, GlLine Orig)> lines)
    {
        var src = Values.Where(v => v.DocNo == orig.No && v.ChargeNo != null && !v.IsAdjustment).ToList();
        foreach (var (l, ol) in lines)
        {
            // The original's value entries are in its charge lines' order, one per assignment line.
            var at = orig.Lines.TakeWhile(x => x != ol).Where(x => x.ChargeNo != null).Sum(x => x.Assign.Count);
            for (var i = 0; i < ol.Assign.Count; i++)
            {
                var ve = src.ElementAtOrDefault(at + i);
                var a = ol.Assign[i];
                if (ve == null || ve.IleNo != a.IleNo || ve.ChargeNo != ol.ChargeNo)
                    throw new ArgumentException($"{orig.No} 的附加费 {ol.ChargeNo} 找不到它分配时记的价值分录：不能照原样冲销");
                var ile = Iles[ve.IleNo - 1];
                var item = M.ItemById(ile.ItemId)!;
                var dca = ol.DirectCostAppliedId != 0 ? (int)ol.DirectCostAppliedId
                    : ve.EntryType != ValueEntryType.Variance ? (int)ve.OffsetAccountId
                    : throw new ArgumentException($"{orig.No} 的附加费 {ol.ChargeNo} 过账时没有记下直接成本应用科目：不能照原样冲销");
                var memo = $"{item.Name} 冲附加费 {ol.ChargeNo}（{ile.DocNo}，原 {orig.No}）";
                var rv = AddValue(d, ile, d.Date, ve.InvAccountId, ve.OffsetAccountId, -ve.Amount, false);
                rv.EntryType = ve.EntryType;
                rv.ChargeNo = ve.ChargeNo;
                var debitCell = ve.EntryType == ValueEntryType.Variance
                    ? new Cell(ve.OffsetAccountId, $"标准成本采购价差（原 {orig.No}）")
                    : new Cell(ve.InvAccountId, InvSource(item, ile, ve.InvAccountId));
                Gl(d, d.Date, debitCell, -ve.Amount, memo, ile.LocationId, item.Id, l);
                Gl(d, d.Date, new Cell(dca, $"直接成本应用科目（原 {orig.No}）"), ve.Amount, memo, ile.LocationId, item.Id, l);
            }
        }
    }

    /// 冲销 of an invoice line made from a posted receipt / shipment line (撤销开票): the credit memo side. Purchase: its taxes
    /// mirrored; returns its cost (net + non-deductible tax). Sales: revenue back off the account the original line posted it to,
    /// taxes mirrored. The goods stay received / shipped; UninvoiceEntries takes the invoicing off their entry.
    decimal PostUninvoiceLine(GlDoc d, GlLine l, GlLine ol, GlDoc orig, Item item, LineTaxResult calc, decimal net, ref decimal gross)
    {
        if (d.Kind == GlKind.PurchaseCreditMemo)
        {
            // The cost goes back at what the invoice put on the receipt's entry: only the same exchange rate gives the same payables amount.
            if (d.Currency != "" && d.Rate != orig.Rate)
                throw new ArgumentException($"{orig.No} 是外币发票，{d.Date:yyyy-MM-dd} 的汇率和开票时不同：从收货行开的票要按开票时的成本冲回，请用开票日期冲销");
            var rile = Iles[ol.ReceiptIleNo - 1];
            var (vat, nd) = PostLineTaxes(d, l, item, calc, rile.InvAccountId);
            gross += net + vat;
            return net + nd;
        }
        if (ol.SalesAccountId == 0) throw new ArgumentException($"{orig.No} 的 {item.Name} 过账时没有记下收入科目：不能照原样冲销");
        l.SalesAccountId = ol.SalesAccountId; l.CogsAccountId = ol.CogsAccountId;
        l.SalesSource = ol.SalesSource + $"（原 {orig.No}）"; l.CogsSource = ol.CogsSource + $"（原 {orig.No}）";
        Gl(d, d.Date, new Cell(l.SalesAccountId, l.SalesSource), net, $"{item.Name} 冲收入（发货开票，原 {orig.No}）", 0, item.Id, l, NetF(1));
        var (svat, _) = PostLineTaxes(d, l, item, calc, l.SalesAccountId);
        gross -= net + svat;
        return net;
    }

    /// The cost side of 撤销开票: every value entry the invoice put on the receipt's / shipment's entry (charges aside), mirrored on
    /// that entry with the G/L it posted: expected cost open again, actual cost and invoiced quantity off. Adjust Cost carries the
    /// change on to what was sold since.
    void UninvoiceEntries(GlDoc d, GlDoc orig, List<(GlLine Line, GlLine Orig, decimal Cost)> lines)
    {
        var purchase = d.Kind == GlKind.PurchaseCreditMemo;
        foreach (var g in lines.GroupBy(x => purchase ? (int)x.Orig.ReceiptIleNo : (int)x.Orig.ShipmentIleNo))
        {
            var l = g.First().Line;
            var ile = Iles[g.Key - 1];
            var item = M.ItemById(ile.ItemId)!;
            var vs = Values.Where(v => v.DocNo == orig.No && v.IleNo == ile.No && v.ChargeNo == null && !v.IsAdjustment).ToList();
            if (vs.Count == 0) throw new ArgumentException($"{orig.No} 的 {item.Name} 找不到开票时记在 {ile.DocNo} 上的价值分录：不能照原样冲销");
            if (purchase && item.Costing == CostingMethod.Standard)
            {
                // Standard cost: inventory at standard + the variance = the invoiced cost + the indirect cost, whose account was not recorded.
                var std = vs.Where(v => v.EntryType != ValueEntryType.Variance).Sum(v => v.Amount - v.ExpectedAmount);
                var variance = vs.Where(v => v.EntryType == ValueEntryType.Variance).Sum(v => v.Amount);
                if (std + variance != g.Sum(x => x.Cost))
                    throw new ArgumentException($"{orig.No} 的 {item.Name} 是标准成本商品，开票时分摊了间接成本：已分摊间接费用科目过账时没有记下，不能照原样冲销");
            }
            var memo = $"{item.Name} 冲销开票（{ile.DocNo}，原 {orig.No}）";
            foreach (var ve in vs)
            {
                var rv = AddValue(d, ile, d.Date, ve.InvAccountId, ve.OffsetAccountId, -ve.Amount, false);
                rv.EntryType = ve.EntryType;
                rv.ExpectedAmount = -ve.ExpectedAmount; rv.ExpectedPostedToGl = -ve.ExpectedPostedToGl; rv.InvoicedQty = -ve.InvoicedQty;
                switch (ve.EntryType)
                {
                    case ValueEntryType.Variance:
                        Gl(d, d.Date, new Cell(ve.OffsetAccountId, $"开票时的采购价差科目（原 {orig.No}）"), -ve.Amount, memo, ile.LocationId, item.Id, l);
                        break;
                    case ValueEntryType.IndirectCost:
                        Gl(d, d.Date, new Cell(ve.InvAccountId, InvSource(item, ile, ve.InvAccountId)), -ve.Amount, memo, ile.LocationId, item.Id, l);
                        Gl(d, d.Date, new Cell(ve.OffsetAccountId, $"开票时的已分摊间接费用科目（原 {orig.No}）"), ve.Amount, memo, ile.LocationId, item.Id, l);
                        break;
                    default:
                        if (ve.ExpectedPostedToGl != 0 && ile.InterimAccountId != 0)
                        {
                            Gl(d, d.Date, new Cell(ile.InterimAccountId, $"{(purchase ? "收货" : "发货")}时的存货科目（暂估）"), -ve.ExpectedPostedToGl, $"{memo}（预期成本）", ile.LocationId, item.Id, l);
                            Gl(d, d.Date, new Cell(ile.AccrualAccountId, purchase ? "收货时的存货应计科目（暂估）" : "发货时的发出商品（暂估）"), ve.ExpectedPostedToGl, $"{memo}（预期成本）", ile.LocationId, item.Id, l);
                        }
                        var actual = ve.Amount - ve.ExpectedAmount;
                        Gl(d, d.Date, new Cell(ve.InvAccountId, InvSource(item, ile, ve.InvAccountId)), -actual, memo, ile.LocationId, item.Id, l);
                        if (!purchase) Gl(d, d.Date, new Cell(ve.OffsetAccountId, $"开票时的销售成本科目（原 {orig.No}）"), actual, memo, ile.LocationId, item.Id, l);
                        break;
                }
            }
        }
    }

    (decimal Expected, decimal Gl) UndoneReceiptExpected(int srcIleNo, DateTime? asOf = null)
    {
        decimal exp = 0, gl = 0;
        foreach (var v in Values)
        {
            if (asOf is DateTime d && v.Date > d) continue;
            var e = Iles[v.IleNo - 1];
            if (e.FromReceipt && e.Qty < 0 && e.ApplyFromIle == srcIleNo)
            {
                exp += v.ExpectedAmount;
                gl += v.ExpectedPostedToGl;
            }
        }
        return (exp, gl);
    }

    (decimal Expected, decimal Gl) UndoneShipmentExpected(int srcIleNo, DateTime? asOf = null)
    {
        decimal exp = 0, gl = 0;
        foreach (var v in Values)
        {
            if (asOf is DateTime d && v.Date > d) continue;
            var e = Iles[v.IleNo - 1];
            if (e.FromShipment && e.Qty > 0 && e.ApplyFromIle == srcIleNo)
            {
                exp += v.ExpectedAmount;
                gl += v.ExpectedPostedToGl;
            }
        }
        return (exp, gl);
    }

    (decimal Expected, decimal Gl) UndoneReturnReceiptExpected(int srcIleNo, DateTime? asOf = null)
    {
        decimal exp = 0, gl = 0;
        foreach (var v in Values)
        {
            if (asOf is DateTime d && v.Date > d) continue;
            var e = Iles[v.IleNo - 1];
            if (e.FromReturnReceipt && e.Qty < 0 && e.ApplyFromIle == srcIleNo)
            {
                exp += v.ExpectedAmount;
                gl += v.ExpectedPostedToGl;
            }
        }
        return (exp, gl);
    }

    (decimal Expected, decimal Gl) UndoneReturnShipmentExpected(int srcIleNo, DateTime? asOf = null)
    {
        decimal exp = 0, gl = 0;
        foreach (var v in Values)
        {
            if (asOf is DateTime d && v.Date > d) continue;
            var e = Iles[v.IleNo - 1];
            if (e.FromReturnShipment && e.Qty > 0 && e.ApplyFromIle == srcIleNo)
            {
                exp += v.ExpectedAmount;
                gl += v.ExpectedPostedToGl;
            }
        }
        return (exp, gl);
    }

    /// The receipt (or partial/full Undo Receipt): its expected cost as a value entry (预期成本 = 是); with 预期成本过账到总账,
    /// Dr 存货科目（暂估）/ Cr 存货应计科目（暂估）.
    void PostReceiptValue(GlDoc d, Ile ile)
    {
        var amount = ile.FixedAmount ?? 0;
        var item = M.ItemById(ile.ItemId)!;
        var line = d.Lines.FirstOrDefault(x => x.IleNo == ile.No);
        var ve = AddValue(d, ile, d.Date, ile.InvAccountId, ile.AccrualAccountId, amount, false);
        ve.ExpectedAmount = amount; ve.ExpectedCost = true; ve.IleQty = ile.Qty;
        var glAmount = amount;
        if (ile.Qty < 0)
        {
            // Undo Receipt (full or partial): close ONLY the undone quantity on src, and reverse proportional expected GL.
            var undoQty = -ile.Qty;
            ve.InvoicedQty = ile.Qty;
            var src = Iles[ile.ApplyFromIle - 1];
            var srcValues = Values.Where(v => v.IleNo == src.No).ToList();
            var srcOpen = src.Qty - srcValues.Sum(v => v.InvoicedQty);
            var undonePrev = UndoneReceiptExpected(src.No);
            var srcGlOpen = srcValues.Sum(v => v.ExpectedPostedToGl) + undonePrev.Gl;
            glAmount = undoQty == srcOpen ? -srcGlOpen : -RoundLcy(srcGlOpen * undoQty / srcOpen);
            var closeVe = AddValue(d, src, d.Date, src.InvAccountId, 0, 0, false);
            closeVe.InvoicedQty = undoQty;
        }
        if (ile.InterimAccountId == 0 || glAmount == 0) return;
        ve.ExpectedPostedToGl = glAmount;
        Gl(d, d.Date, new Cell(ile.InterimAccountId, "存货过账设置 · 存货科目（暂估）"), glAmount, $"{item.Name} {(ile.Qty < 0 ? "撤销收货（预期成本）" : "收货（预期成本）")}", ile.LocationId, item.Id, line);
        Gl(d, d.Date, new Cell(ile.AccrualAccountId, "一般过账设置 · 存货应计科目（暂估）"), -glAmount, $"{item.Name} {(ile.Qty < 0 ? "撤销收货未开票（预期成本）" : "收货未开票（预期成本）")}", ile.LocationId, item.Id, line);
    }

    /// Sales Shipment (or partial/full Undo Shipment): expected COGS posted to interim accounts until invoiced.
    void PostShipmentValue(GlDoc d, Ile ile, Dictionary<(int Ile, int Acc), decimal> exp)
    {
        var item = M.ItemById(ile.ItemId)!;
        var line = d.Lines.FirstOrDefault(x => x.IleNo == ile.No);

        if (ile.Qty > 0)
        {
            // Undo Sales Shipment (full or partial)
            var amount = ile.FixedAmount ?? 0m; // positive value restoring stock
            var src = Iles[ile.ApplyFromIle - 1];
            var srcValues = Values.Where(v => v.IleNo == src.No).ToList();
            var srcOpen = Math.Abs(src.Qty) - Math.Abs(srcValues.Sum(v => v.InvoicedQty));
            var undonePrev = UndoneShipmentExpected(src.No);
            var srcGlOpen = srcValues.Sum(v => v.ExpectedPostedToGl) + undonePrev.Gl; // negative on outbound
            var glAmount = ile.Qty == srcOpen ? -srcGlOpen : -RoundLcy(srcGlOpen * ile.Qty / srcOpen); // positive

            var ve = AddValue(d, ile, d.Date, ile.InvAccountId, ile.OffsetAccountId, amount, false);
            ve.ExpectedAmount = amount; ve.ExpectedCost = true; ve.IleQty = ile.Qty; ve.InvoicedQty = ile.Qty;
            var closeVe = AddValue(d, src, d.Date, src.InvAccountId, 0, 0, false);
            closeVe.InvoicedQty = -ile.Qty;

            if (ile.InterimAccountId != 0 && glAmount != 0)
            {
                ve.ExpectedPostedToGl = glAmount;
                Gl(d, d.Date, new Cell(ile.InterimAccountId, "存货过账设置 · 存货科目（暂估）"), glAmount, $"{item.Name} 撤销发货（预期成本）", ile.LocationId, item.Id, line);
                Gl(d, d.Date, new Cell(ile.AccrualAccountId, "一般过账设置 · 发出商品/待结转成本（暂估）"), -glAmount, $"{item.Name} 撤销发货（发出商品）", ile.LocationId, item.Id, line);
            }
            return;
        }

        // Outbound Sales Shipment: sum replay parts per inventory account
        var parts = exp.Where(kv => kv.Key.Ile == ile.No).Select(kv => (kv.Key.Acc, kv.Value)).ToList();
        if (parts.Count == 0) parts = [(ile.InvAccountId, 0m)];
        var first = true;
        foreach (var (acc, amount) in parts)
        {
            var ve = AddValue(d, ile, d.Date, acc, ile.OffsetAccountId, amount, false);
            ve.ExpectedAmount = amount; ve.ExpectedCost = true;
            if (first) { ve.IleQty = ile.Qty; first = false; }
            if (ile.InterimAccountId != 0 && amount != 0)
            {
                ve.ExpectedPostedToGl = amount; // negative on outbound
                Gl(d, d.Date, new Cell(ile.InterimAccountId, "存货过账设置 · 存货科目（暂估）"), amount, $"{item.Name} 销售发货（预期成本）", ile.LocationId, item.Id, line);
                Gl(d, d.Date, new Cell(ile.AccrualAccountId, "一般过账设置 · 发出商品/待结转成本（暂估）"), -amount, $"{item.Name} 销售发货（发出商品）", ile.LocationId, item.Id, line);
            }
        }
    }

    /// The invoice side of a sales invoice line invoicing a posted sales shipment: Revenue + VAT + AR here; COGS settles in InvoiceShipment.
    GlLine PostShipmentInvoiceLine(GlDoc d, GlLine l, Item item, Contact contact, LineTaxResult calc, decimal net, ref decimal gross)
    {
        var s = M.Sales(item, contact);
        var c = M.Cogs(item, contact);
        l.SalesAccountId = AccountId.From(s.Id); l.SalesSource = s.Source;
        l.CogsAccountId = AccountId.From(c.Id); l.CogsSource = c.Source;
        Gl(d, d.Date, s, -net, $"{item.Name} 收入（发货开票）", 0, item.Id, l, NetF(-1));
        var (vat, _) = PostLineTaxes(d, l, item, calc, s.Id);
        gross += net + vat;
        return l;
    }

    /// Invoicing a sales shipment (BC: Get Shipment Lines): reverses proportional expected COGS interim accounts,
    /// posts actual COGS (Dr COGS / Cr Inventory), and marks the invoiced quantity on the shipment ILE.
    void InvoiceShipment(GlDoc d, GlLine l)
    {
        var ile = Iles[l.ShipmentIleNo - 1];
        var item = M.ItemById(ile.ItemId)!;
        var vs = Values.Where(v => v.IleNo == ile.No && v.EntryType != ValueEntryType.Variance).ToList();
        var open = Math.Abs(ile.Qty) - Math.Abs(vs.Sum(v => v.InvoicedQty));
        if (l.Qty > open)
            throw new ArgumentException($"{ile.DocNo} 的 {item.Name} 只剩 {open:0.####} 没开票，不能开 {l.Qty:0.####}");

        var undone = UndoneShipmentExpected(ile.No);
        decimal expOpen = vs.Sum(v => v.ExpectedAmount) + undone.Expected; // negative
        decimal glOpen = vs.Sum(v => v.ExpectedPostedToGl) + undone.Gl;    // negative
        var rev = l.Qty == open ? expOpen : RoundLcy(expOpen * l.Qty / open);
        var revGl = l.Qty == open ? glOpen : RoundLcy(glOpen * l.Qty / open);

        // Actual COGS cost equals the reversed expected cost (subsequent AdjustCost carries any inbound cost changes automatically)
        var actual = rev; // negative on inventory side
        var ve = AddValue(d, ile, d.Date, ile.InvAccountId, l.CogsAccountId != 0 ? l.CogsAccountId : ile.OffsetAccountId, actual - rev, false);
        ve.ExpectedAmount = -rev; ve.ExpectedPostedToGl = -revGl; ve.InvoicedQty = -l.Qty;

        if (revGl != 0 && ile.InterimAccountId != 0)
        {
            Gl(d, d.Date, new Cell(ile.InterimAccountId, "发货时的存货科目（暂估）"), -revGl, $"{item.Name} 冲回发货暂估（{ile.DocNo}）", ile.LocationId, item.Id, l);
            Gl(d, d.Date, new Cell(ile.AccrualAccountId, "发货时的发出商品（暂估）"), revGl, $"{item.Name} 冲回发出商品（{ile.DocNo}）", ile.LocationId, item.Id, l);
        }
        var cogsAcc = l.CogsAccountId != 0 ? l.CogsAccountId : ile.OffsetAccountId;
        Gl(d, d.Date, new Cell(ile.InvAccountId, InvSource(item, ile, ile.InvAccountId)), actual, $"{item.Name} 存货结转（{ile.DocNo}）", ile.LocationId, item.Id, l);
        Gl(d, d.Date, new Cell(cogsAcc, l.CogsSource == "" ? "销售成本" : l.CogsSource), -actual, $"{item.Name} 销售成本（{ile.DocNo}）", ile.LocationId, item.Id, l);
    }

    /// The invoice side of a line invoicing a receipt: VAT only here; the cost goes on the receipt's entry afterwards.
    decimal PostReceiptInvoiceLine(GlDoc d, GlLine l, Item item, LineTaxResult calc, decimal net, ref decimal gross)
    {
        var ile = Iles[l.ReceiptIleNo - 1];
        var (vat, nd) = PostLineTaxes(d, l, item, calc, ile.InvAccountId);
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
        var undone = UndoneReceiptExpected(ile.No);
        decimal expOpen = vs.Sum(v => v.ExpectedAmount) + undone.Expected;
        decimal glOpen = vs.Sum(v => v.ExpectedPostedToGl) + undone.Gl;
        var rev = l.Qty == open ? expOpen : RoundLcy(expOpen * l.Qty / open);
        var revGl = l.Qty == open ? glOpen : RoundLcy(glOpen * l.Qty / open);
        if (item.Costing == CostingMethod.Standard)
        {
            var stdVal = RoundLcy(l.Qty * item.StandardCost);
            // The indirect cost goes into the variance (inventory stays at standard), against 已分摊间接费用.
            var ind = IndirectOf(item, actual);
            var variance = actual + ind - stdVal;
            var ve = AddValue(d, ile, d.Date, ile.InvAccountId, 0, stdVal - rev, false);
            ve.ExpectedAmount = -rev; ve.ExpectedPostedToGl = -revGl; ve.InvoicedQty = l.Qty;
            if (revGl != 0)
            {
                Gl(d, d.Date, new Cell(ile.AccrualAccountId, "收货时的存货应计科目（暂估）"), revGl, $"{item.Name} 冲回预期成本（{ile.DocNo}）", ile.LocationId, item.Id, l);
                Gl(d, d.Date, new Cell(ile.InterimAccountId, "收货时的存货科目（暂估）"), -revGl, $"{item.Name} 冲回预期成本（{ile.DocNo}）", ile.LocationId, item.Id, l);
            }
            Gl(d, d.Date, new Cell(ile.InvAccountId, InvSource(item, ile, ile.InvAccountId)), stdVal, $"{item.Name} 存货（标准成本，{ile.DocNo}）", ile.LocationId, item.Id, l);
            if (variance != 0)
            {
                var varCell = M.PurchaseVariance(item, M.ContactById(d.ContactId));
                var vve = AddValue(d, ile, d.Date, 0, varCell.Id, variance, false);
                vve.EntryType = ValueEntryType.Variance;
                Gl(d, d.Date, varCell, variance, $"{item.Name} 标准成本采购价差（{ile.DocNo}）", ile.LocationId, item.Id, l);
            }
            if (ind != 0) Gl(d, d.Date, M.OverheadApplied(item, M.ContactById(d.ContactId)), -ind, $"{item.Name} 已分摊间接费用（{item.IndirectCostPercent:0.##}%，{ile.DocNo}）", ile.LocationId, item.Id, l);
            return;
        }
        var ve2 = AddValue(d, ile, d.Date, ile.InvAccountId, 0, actual - rev, false);
        ve2.ExpectedAmount = -rev; ve2.ExpectedPostedToGl = -revGl; ve2.InvoicedQty = l.Qty;
        if (revGl != 0)
        {
            Gl(d, d.Date, new Cell(ile.AccrualAccountId, "收货时的存货应计科目（暂估）"), revGl, $"{item.Name} 冲回预期成本（{ile.DocNo}）", ile.LocationId, item.Id, l);
            Gl(d, d.Date, new Cell(ile.InterimAccountId, "收货时的存货科目（暂估）"), -revGl, $"{item.Name} 冲回预期成本（{ile.DocNo}）", ile.LocationId, item.Id, l);
        }
        Gl(d, d.Date, new Cell(ile.InvAccountId, InvSource(item, ile, ile.InvAccountId)), actual, $"{item.Name} 存货（实际成本，{ile.DocNo}）", ile.LocationId, item.Id, l);
        PostIndirect(d, ile, item, M.ContactById(d.ContactId), l, actual, $"，{ile.DocNo}");
    }

    /// Sales Return Receipt (or partial/full Undo Sales Return Receipt): expected cost posted to interim accounts (DR 1409 / CR 1406) until credited.
    void PostReturnReceiptValue(GlDoc d, Ile ile, Dictionary<(int Ile, int Acc), decimal> exp)
    {
        var item = M.ItemById(ile.ItemId)!;
        var line = d.Lines.FirstOrDefault(x => x.IleNo == ile.No);

        if (ile.Qty < 0)
        {
            // Undo Sales Return Receipt (full or partial)
            var amount = ile.FixedAmount ?? 0m; // negative reversing stock value
            var undoQty = -ile.Qty;
            var src = Iles[ile.ApplyFromIle - 1];
            var srcValues = Values.Where(v => v.IleNo == src.No).ToList();
            var srcOpen = src.Qty - srcValues.Sum(v => v.InvoicedQty);
            var undonePrev = UndoneReturnReceiptExpected(src.No);
            var srcGlOpen = srcValues.Sum(v => v.ExpectedPostedToGl) + undonePrev.Gl; // positive on inbound return receipt
            var glAmount = undoQty == srcOpen ? -srcGlOpen : -RoundLcy(srcGlOpen * undoQty / srcOpen); // negative

            var ve = AddValue(d, ile, d.Date, ile.InvAccountId, ile.OffsetAccountId, amount, false);
            ve.ExpectedAmount = amount; ve.ExpectedCost = true; ve.IleQty = ile.Qty; ve.InvoicedQty = ile.Qty;
            var closeVe = AddValue(d, src, d.Date, src.InvAccountId, 0, 0, false);
            closeVe.InvoicedQty = undoQty;

            if (ile.InterimAccountId != 0 && glAmount != 0)
            {
                ve.ExpectedPostedToGl = glAmount;
                Gl(d, d.Date, new Cell(ile.InterimAccountId, "存货过账设置 · 存货科目（暂估）"), glAmount, $"{item.Name} 撤销销售退货收货（预期成本）", ile.LocationId, item.Id, line);
                Gl(d, d.Date, new Cell(ile.AccrualAccountId, "一般过账设置 · 发出商品/待结转成本（暂估）"), -glAmount, $"{item.Name} 撤销销售退货收货（发出商品）", ile.LocationId, item.Id, line);
            }
            return;
        }

        // Inbound Sales Return Receipt: replay gives exact original outbound cost (when ApplyFromIle != 0) or current unit cost
        var parts = exp.Where(kv => kv.Key.Ile == ile.No).Select(kv => (kv.Key.Acc, kv.Value)).ToList();
        if (parts.Count == 0) parts = [(ile.InvAccountId, 0m)];
        var first = true;
        foreach (var (acc, amount) in parts)
        {
            var ve = AddValue(d, ile, d.Date, acc, ile.OffsetAccountId, amount, false);
            ve.ExpectedAmount = amount; ve.ExpectedCost = true;
            if (first) { ve.IleQty = ile.Qty; first = false; }
            if (ile.InterimAccountId != 0 && amount != 0)
            {
                ve.ExpectedPostedToGl = amount; // positive on inbound return receipt
                Gl(d, d.Date, new Cell(ile.InterimAccountId, "存货过账设置 · 存货科目（暂估）"), amount, $"{item.Name} 销售退货收货（预期成本）", ile.LocationId, item.Id, line);
                Gl(d, d.Date, new Cell(ile.AccrualAccountId, "一般过账设置 · 发出商品/待结转成本（暂估）"), -amount, $"{item.Name} 销售退货收货（发出商品）", ile.LocationId, item.Id, line);
            }
        }
    }

    /// Purchase Return Shipment (or partial/full Undo Purchase Return Shipment): expected cost posted to interim accounts (CR 1409 / DR 220202) until credited.
    void PostReturnShipmentValue(GlDoc d, Ile ile, Dictionary<(int Ile, int Acc), decimal> exp)
    {
        var item = M.ItemById(ile.ItemId)!;
        var line = d.Lines.FirstOrDefault(x => x.IleNo == ile.No);

        if (ile.Qty > 0)
        {
            // Undo Purchase Return Shipment (full or partial)
            var amount = ile.FixedAmount ?? 0m; // positive restoring stock value
            var src = Iles[ile.ApplyFromIle - 1];
            var srcValues = Values.Where(v => v.IleNo == src.No).ToList();
            var srcOpen = Math.Abs(src.Qty) - Math.Abs(srcValues.Sum(v => v.InvoicedQty));
            var undonePrev = UndoneReturnShipmentExpected(src.No);
            var srcGlOpen = srcValues.Sum(v => v.ExpectedPostedToGl) + undonePrev.Gl; // negative on outbound return shipment
            var glAmount = ile.Qty == srcOpen ? -srcGlOpen : -RoundLcy(srcGlOpen * ile.Qty / srcOpen); // positive

            var ve = AddValue(d, ile, d.Date, ile.InvAccountId, ile.AccrualAccountId, amount, false);
            ve.ExpectedAmount = amount; ve.ExpectedCost = true; ve.IleQty = ile.Qty; ve.InvoicedQty = ile.Qty;
            var closeVe = AddValue(d, src, d.Date, src.InvAccountId, 0, 0, false);
            closeVe.InvoicedQty = -ile.Qty;

            if (ile.InterimAccountId != 0 && glAmount != 0)
            {
                ve.ExpectedPostedToGl = glAmount;
                Gl(d, d.Date, new Cell(ile.InterimAccountId, "存货过账设置 · 存货科目（暂估）"), glAmount, $"{item.Name} 撤销采购退货发货（预期成本）", ile.LocationId, item.Id, line);
                Gl(d, d.Date, new Cell(ile.AccrualAccountId, "一般过账设置 · 存货应计科目（暂估）"), -glAmount, $"{item.Name} 撤销采购退货发货（应付暂估）", ile.LocationId, item.Id, line);
            }
            return;
        }

        // Outbound Purchase Return Shipment: replay gives exact original receipt cost (when ApplyFromIle != 0) or current unit cost
        var parts = exp.Where(kv => kv.Key.Ile == ile.No).Select(kv => (kv.Key.Acc, kv.Value)).ToList();
        if (parts.Count == 0) parts = [(ile.InvAccountId, 0m)];
        var first = true;
        foreach (var (acc, amount) in parts)
        {
            var ve = AddValue(d, ile, d.Date, acc, ile.AccrualAccountId, amount, false);
            ve.ExpectedAmount = amount; ve.ExpectedCost = true;
            if (first) { ve.IleQty = ile.Qty; first = false; }
            if (ile.InterimAccountId != 0 && amount != 0)
            {
                ve.ExpectedPostedToGl = amount; // negative on outbound return shipment
                Gl(d, d.Date, new Cell(ile.InterimAccountId, "存货过账设置 · 存货科目（暂估）"), amount, $"{item.Name} 采购退货发货（预期成本）", ile.LocationId, item.Id, line);
                Gl(d, d.Date, new Cell(ile.AccrualAccountId, "一般过账设置 · 存货应计科目（暂估）"), -amount, $"{item.Name} 采购退货发货（应付暂估）", ile.LocationId, item.Id, line);
            }
        }
    }

    /// Credit-memo side of a sales credit memo line crediting a posted sales return receipt (SRR): revenue + VAT + AR here; inventory/COGS settles in CreditReturnReceipt.
    GlLine PostReturnReceiptCreditLine(GlDoc d, GlLine l, Item item, Contact contact, GlLine? ol, GlDoc? orig, LineTaxResult calc, decimal net, ref decimal gross)
    {
        if (ol != null && ol.SalesAccountId != 0)
        {
            l.SalesAccountId = ol.SalesAccountId; l.SalesSource = ol.SalesSource + $"（原 {orig!.No}）";
            l.CogsAccountId = ol.CogsAccountId; l.CogsSource = ol.CogsSource + $"（原 {orig.No}）";
        }
        else
        {
            var s = M.Sales(item, contact);
            var c = M.Cogs(item, contact);
            l.SalesAccountId = AccountId.From(s.Id); l.SalesSource = s.Source;
            l.CogsAccountId = AccountId.From(c.Id); l.CogsSource = c.Source;
        }
        Gl(d, d.Date, new Cell(l.SalesAccountId, l.SalesSource), net, $"{item.Name} 冲收入（退货贷项）", 0, item.Id, l, NetF(1));
        var (vat, _) = PostLineTaxes(d, l, item, calc, l.SalesAccountId);
        gross -= net + vat;
        return l;
    }

    /// Crediting a Sales Return Receipt (SRR): reverses expected cost (CR 1409 / DR 1406) and posts actual DR Inventory / CR COGS.
    void CreditReturnReceipt(GlDoc d, GlLine l)
    {
        var ile = Iles[l.ReturnReceiptIleNo - 1];
        if (!ile.FromReturnReceipt || ile.Qty <= 0)
            throw new ArgumentException($"分录 #{ile.No}（{ile.DocNo}）不是销售退货收货分录");
        var item = M.ItemById(ile.ItemId)!;
        var vs = Values.Where(v => v.IleNo == ile.No && v.EntryType != ValueEntryType.Variance).ToList();
        var open = ile.Qty - vs.Sum(v => v.InvoicedQty);
        if (l.Qty <= 0 || l.Qty > open)
            throw new ArgumentException($"{ile.DocNo} 的 {item.Name} 只剩 {open:0.####} 未开贷项，不能开 {l.Qty:0.####}");

        var undone = UndoneReturnReceiptExpected(ile.No);
        decimal expOpen = vs.Sum(v => v.ExpectedAmount) + undone.Expected; // positive
        decimal glOpen = vs.Sum(v => v.ExpectedPostedToGl) + undone.Gl;    // positive
        var rev = l.Qty == open ? expOpen : RoundLcy(expOpen * l.Qty / open);
        var revGl = l.Qty == open ? glOpen : RoundLcy(glOpen * l.Qty / open);

        var actual = rev; // positive on inventory side
        var cogsAcc = l.CogsAccountId != 0 ? l.CogsAccountId : ile.OffsetAccountId;
        var ve = AddValue(d, ile, d.Date, ile.InvAccountId, cogsAcc, actual - rev, false);
        ve.ExpectedAmount = -rev; ve.ExpectedPostedToGl = -revGl; ve.InvoicedQty = l.Qty;

        if (revGl != 0 && ile.InterimAccountId != 0)
        {
            Gl(d, d.Date, new Cell(ile.InterimAccountId, "退货收货时的存货科目（暂估）"), -revGl, $"{item.Name} 冲回退货收货暂估（{ile.DocNo}）", ile.LocationId, item.Id, l);
            Gl(d, d.Date, new Cell(ile.AccrualAccountId, "退货收货时的发出商品（暂估）"), revGl, $"{item.Name} 冲回退货发出商品（{ile.DocNo}）", ile.LocationId, item.Id, l);
        }
        Gl(d, d.Date, new Cell(ile.InvAccountId, InvSource(item, ile, ile.InvAccountId)), actual, $"{item.Name} 退货入库存货（{ile.DocNo}）", ile.LocationId, item.Id, l);
        Gl(d, d.Date, new Cell(cogsAcc, l.CogsSource == "" ? "冲减销售成本" : l.CogsSource), -actual, $"{item.Name} 冲减销售成本（{ile.DocNo}）", ile.LocationId, item.Id, l);
    }

    /// Credit-memo side of a purchase credit memo line crediting a posted purchase return shipment (PRS): VAT + AP here; inventory & variance settle in CreditReturnShipment.
    decimal PostReturnShipmentCreditLine(GlDoc d, GlLine l, Item item, LineTaxResult calc, decimal net, ref decimal gross)
    {
        var ile = Iles[l.ReturnShipmentIleNo - 1];
        var (vat, nd) = PostLineTaxes(d, l, item, calc, ile.InvAccountId);
        gross += net + vat;
        return net + nd;
    }

    /// Crediting a Purchase Return Shipment (PRS): reverses expected cost (DR 1409 / CR 220202), posts actual CR Inventory,
    /// and posts ONLY a single variance line if return price != stock cost (never a redundant cancelling COGS pair).
    void CreditReturnShipment(GlDoc d, GlLine l, decimal returnNet)
    {
        var ile = Iles[l.ReturnShipmentIleNo - 1];
        if (!ile.FromReturnShipment || ile.Qty >= 0)
            throw new ArgumentException($"分录 #{ile.No}（{ile.DocNo}）不是采购退货发货分录");
        var item = M.ItemById(ile.ItemId)!;
        var vs = Values.Where(v => v.IleNo == ile.No && v.EntryType != ValueEntryType.Variance).ToList();
        var open = Math.Abs(ile.Qty) - Math.Abs(vs.Sum(v => v.InvoicedQty));
        if (l.Qty <= 0 || l.Qty > open)
            throw new ArgumentException($"{ile.DocNo} 的 {item.Name} 只剩 {open:0.####} 未开贷项，不能开 {l.Qty:0.####}");

        var undone = UndoneReturnShipmentExpected(ile.No);
        decimal expOpen = vs.Sum(v => v.ExpectedAmount) + undone.Expected; // negative
        decimal glOpen = vs.Sum(v => v.ExpectedPostedToGl) + undone.Gl;    // negative
        var rev = l.Qty == open ? expOpen : RoundLcy(expOpen * l.Qty / open);
        var revGl = l.Qty == open ? glOpen : RoundLcy(glOpen * l.Qty / open);

        var actual = rev; // negative on inventory side
        var ve = AddValue(d, ile, d.Date, ile.InvAccountId, 0, actual - rev, false);
        ve.ExpectedAmount = -rev; ve.ExpectedPostedToGl = -revGl; ve.InvoicedQty = -l.Qty;

        if (revGl != 0 && ile.InterimAccountId != 0)
        {
            Gl(d, d.Date, new Cell(ile.InterimAccountId, "退货发货时的存货科目（暂估）"), -revGl, $"{item.Name} 冲回退货发货暂估（{ile.DocNo}）", ile.LocationId, item.Id, l);
            Gl(d, d.Date, new Cell(ile.AccrualAccountId, "退货发货时的应付暂估（暂估）"), revGl, $"{item.Name} 冲回退货应付暂估（{ile.DocNo}）", ile.LocationId, item.Id, l);
        }
        Gl(d, d.Date, new Cell(ile.InvAccountId, InvSource(item, ile, ile.InvAccountId)), actual, $"{item.Name} 采购退货出库存货（{ile.DocNo}）", ile.LocationId, item.Id, l);

        // The returned goods' share of the indirect cost their purchase put into inventory goes back to 已分摊间接费用.
        var indShare = 0m;
        if (ile.ApplyFromIle != 0 && Iles[ile.ApplyFromIle - 1] is { Qty: > 0 } src)
        {
            var srcInd = Values.Where(v => v.IleNo == src.No && v.EntryType == ValueEntryType.IndirectCost).Sum(v => v.Amount);
            if (srcInd != 0)
            {
                indShare = RoundLcy(srcInd * l.Qty / src.Qty);
                Gl(d, d.Date, M.OverheadApplied(item, M.ContactById(d.ContactId)), indShare, $"{item.Name} 退货冲回已分摊间接费用（{src.DocNo}）", ile.LocationId, item.Id, l);
            }
        }

        // Single variance line ONLY when return credit net != actual stock cost (note: actual is negative).
        var lineDiff = returnNet + actual + indShare;
        if (lineDiff != 0)
        {
            var varCell = item.Costing == CostingMethod.Standard
                ? M.PurchaseVariance(item, M.ContactById(d.ContactId))
                : new Cell(ile.OffsetAccountId, "采购退货成本差额");
            Gl(d, d.Date, varCell, -lineDiff, $"{item.Name} 采购退货成本差额（{ile.DocNo}）", ile.LocationId, item.Id, l);
        }
    }

    // What was posted directly (not by Adjust Cost) to each item ledger entry; kept up to date as value entries are appended.
    // The indirect cost (间接成本) posted with a purchase is part of the inbound entry's cost, like its direct cost.
    Dictionary<int, decimal> _direct = new(), _indirect = new();
    int _directCount, _directVersion = -1;
    Dictionary<int, decimal> DirectCosts()
    {
        if (_directVersion != _version || _directCount > Values.Count) { _direct = new(); _indirect = new(); _directCount = 0; _directVersion = _version; }
        for (; _directCount < Values.Count; _directCount++)
        {
            var v = Values[_directCount];
            if (v.IsAdjustment || v.EntryType is not (ValueEntryType.DirectCost or ValueEntryType.IndirectCost)) continue;
            _direct[v.IleNo] = _direct.GetValueOrDefault(v.IleNo) + v.Amount;
            if (v.EntryType == ValueEntryType.IndirectCost) _indirect[v.IleNo] = _indirect.GetValueOrDefault(v.IleNo) + v.Amount;
        }
        return _direct;
    }

    /// The indirect cost posted on each item ledger entry (an output's cost is its components' plus this).
    Dictionary<int, decimal> IndirectCosts() { DirectCosts(); return _indirect; }

    // ---------- views ----------
    /// 已开票数量 per item ledger entry: a receipt's from its value entries; everything else is invoiced when posted.
    public Dictionary<int, decimal> InvoicedQtys(DateTime? asOf = null)
    {
        var d = new Dictionary<int, decimal>();
        foreach (var v in Values)
            if (v.InvoicedQty != 0 && (asOf == null || v.Date <= asOf)) d[v.IleNo] = d.GetValueOrDefault(v.IleNo) + v.InvoicedQty;
        return d;
    }

    /// 收货未开票 (Received Not Invoiced) as of a date (accounts for partial/full undo receipts).
    public List<RniRow> ReceivedNotInvoiced(DateTime asOf)
    {
        var inv = InvoicedQtys(asOf);
        var exp = Values.Where(v => v.Date <= asOf && v.ExpectedAmount != 0).GroupBy(v => v.IleNo).ToDictionary(g => g.Key, g => g.Sum(v => v.ExpectedAmount));
        return Iles.Where(e => e.FromReceipt && e.Qty > 0 && e.Date <= asOf)
            .Select(e =>
            {
                var undone = UndoneReceiptExpected(e.No, asOf);
                return new RniRow(e, Doc(e.DocId)!, e.Qty, inv.GetValueOrDefault(e.No), exp.GetValueOrDefault(IleNo.From(e.No)) + undone.Expected);
            })
            .Where(r => r.Open != 0).ToList();
    }

    /// 发货未开票 (Shipped Not Invoiced) as of a date (accounts for partial/full undo shipments).
    public List<SniRow> ShippedNotInvoiced(DateTime asOf)
    {
        var inv = InvoicedQtys(asOf);
        var exp = Values.Where(v => v.Date <= asOf && v.ExpectedAmount != 0).GroupBy(v => v.IleNo).ToDictionary(g => g.Key, g => g.Sum(v => v.ExpectedAmount));
        return Iles.Where(e => e.FromShipment && e.Qty < 0 && e.Date <= asOf)
            .Select(e =>
            {
                var undone = UndoneShipmentExpected(e.No, asOf);
                var expectedOpen = -(exp.GetValueOrDefault(IleNo.From(e.No)) + undone.Expected);
                return new SniRow(e, Doc(e.DocId)!, Math.Abs(e.Qty), Math.Abs(inv.GetValueOrDefault(e.No)), expectedOpen);
            })
            .Where(r => r.Open != 0).ToList();
    }

    /// 退货未开贷项 (Returned Not Credited) as of a date: covers both Sales Return Receipts (SRR) and Purchase Return Shipments (PRS).
    public List<RncRow> ReturnedNotCredited(DateTime asOf)
    {
        var inv = InvoicedQtys(asOf);
        var exp = Values.Where(v => v.Date <= asOf && v.ExpectedAmount != 0).GroupBy(v => v.IleNo).ToDictionary(g => g.Key, g => g.Sum(v => v.ExpectedAmount));
        var rows = new List<RncRow>();
        foreach (var e in Iles.Where(e => e.FromReturnReceipt && e.Qty > 0 && e.Date <= asOf))
        {
            var undone = UndoneReturnReceiptExpected(e.No, asOf);
            var expectedOpen = exp.GetValueOrDefault(IleNo.From(e.No)) + undone.Expected;
            var r = new RncRow("SalesReturn", e, Doc(e.DocId)!, e.Qty, inv.GetValueOrDefault(e.No), expectedOpen);
            if (r.Open != 0) rows.Add(r);
        }
        foreach (var e in Iles.Where(e => e.FromReturnShipment && e.Qty < 0 && e.Date <= asOf))
        {
            var undone = UndoneReturnShipmentExpected(e.No, asOf);
            var expectedOpen = -(exp.GetValueOrDefault(IleNo.From(e.No)) + undone.Expected);
            var r = new RncRow("PurchaseReturn", e, Doc(e.DocId)!, Math.Abs(e.Qty), Math.Abs(inv.GetValueOrDefault(e.No)), expectedOpen);
            if (r.Open != 0) rows.Add(r);
        }
        return rows.OrderBy(r => r.Ile.Date).ThenBy(r => r.Ile.No).ToList();
    }

    /// 存货-总账对账 (Inventory to G/L Reconciliation) as of a date:
    /// compares subledger actual inventory values & expected interim values against live G/L balances per account.
    public List<InvGlReconRow> InventoryGlReconciliation(DateTime asOf)
    {
        var (invAccs, interimAccs) = InventoryAccounts();
        var subActualByAcc = Values
            .Where(v => v.Date <= asOf && v.EntryType != ValueEntryType.Variance && v.InvAccountId != 0)
            .GroupBy(v => v.InvAccountId)
            .ToDictionary(g => g.Key, g => g.Sum(v => v.ActualAmount));

        var subInterimByAcc = Values
            .Where(v => v.Date <= asOf && v.ExpectedPostedToGl != 0)
            .GroupBy(v => Iles[v.IleNo - 1].InterimAccountId)
            .Where(g => g.Key != 0)
            .ToDictionary(g => g.Key, g => g.Sum(v => v.ExpectedPostedToGl));

        var rows = new List<InvGlReconRow>();
        foreach (var accId in invAccs)
        {
            var acc = M.Acc(accId);
            rows.Add(new InvGlReconRow(acc?.Code ?? $"#{accId}", acc?.Name ?? "", "存货（实际）",
                subActualByAcc.GetValueOrDefault(AccountId.From(accId)), BalanceAt(accId, asOf)));
        }
        foreach (var accId in interimAccs)
        {
            var acc = M.Acc(accId);
            rows.Add(new InvGlReconRow(acc?.Code ?? $"#{accId}", acc?.Name ?? "", "存货（暂估）",
                subInterimByAcc.GetValueOrDefault(AccountId.From(accId)), BalanceAt(accId, asOf)));
        }
        return rows;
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
            invoiced[e.ItemId] = invoiced.GetValueOrDefault(e.ItemId)
                + (e.FromReceipt || e.FromShipment || e.FromReturnReceipt || e.FromReturnShipment ? inv.GetValueOrDefault(e.No) : e.Qty);
        }
        var exp = new Dictionary<int, decimal>();
        var act = new Dictionary<int, decimal>();
        foreach (var v in Values.Where(v => v.Date <= asOf && v.EntryType != ValueEntryType.Variance))
        {
            exp[v.ItemId] = exp.GetValueOrDefault(v.ItemId) + v.ExpectedAmount;
            act[v.ItemId] = act.GetValueOrDefault(v.ItemId) + v.ActualAmount;
        }
        return qty.Keys.Union(act.Keys).Union(exp.Keys).Select(id => M.ItemById(id)!)
            .Select(i => new ValuationRow(i, qty.GetValueOrDefault(i.Id), invoiced.GetValueOrDefault(i.Id), exp.GetValueOrDefault(i.Id), act.GetValueOrDefault(i.Id)))
            .Where(r => r.Qty != 0 || r.Total != 0).OrderBy(r => r.Item.No).ToList();
    }

    /// Expected cost posted to G/L up to a date (what the interim accounts should hold).
    public decimal ExpectedPostedToGl(DateTime asOf) => Values.Where(v => v.Date <= asOf).Sum(v => v.ExpectedPostedToGl);

    /// The inventory G/L accounts: the posting setup's inventory accounts (and any an entry used), and the interim accounts.
    public (List<int> Inventory, List<int> Interim) InventoryAccounts()
    {
        var interim = M.InventorySetups.Select(s => s.InterimAccountId).Concat(Iles.Select(e => (int)e.InterimAccountId)).Where(a => a != 0).Distinct().ToList();
        var inv = M.InventorySetups.Select(s => s.InventoryAccountId).Concat(Values.Select(v => (int)v.InvAccountId)).Where(a => a != 0 && !interim.Contains(a))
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
            var vs = byIle[IleNo.From(e.No)].ToList();
            var charges = vs.Where(v => v.ChargeNo != null).GroupBy(v => v.ChargeNo!).ToDictionary(g => g.Key, g => g.Sum(v => v.Amount));
            list.Add(new LandedRow(e, doc, vs.Where(v => v.ChargeNo == null && !v.IsAdjustment).Sum(v => v.Amount),
                vs.Sum(v => v.ExpectedAmount), charges, vs.Where(v => v.IsAdjustment).Sum(v => v.Amount)));
        }
        return list;
    }
}
