using Ledgerline.Domain.Tables;

namespace Ledgerline.Domain.GeneralLedger;

/// Received Not Invoiced row: a posted receipt line and what is still not invoiced as of a date.
public record RniRow(Ile Ile, GlDoc Doc, decimal Qty, decimal Invoiced, decimal ExpectedOpen)
{
    public decimal Open => Qty - Invoiced;
}

/// Shipped Not Invoiced row: a posted sales shipment line and what is still not invoiced as of a date.
public record SniRow(Ile Ile, GlDoc Doc, decimal QtyShipped, decimal QtyInvoiced, decimal ExpectedCogsOpen)
{
    public decimal Open => QtyShipped - QtyInvoiced;
}

/// Returned Not Credited row: a posted sales return receipt or purchase return shipment still not credited as of a date.
public record RncRow(string Side, Ile Ile, GlDoc Doc, decimal QtyReturned, decimal QtyCredited, decimal ExpectedOpen)
{
    public decimal Open => QtyReturned - QtyCredited;
}

/// Inventory-to-G/L reconciliation row: compares subledger inventory / expected values vs actual G/L balances per account.
public record InvGlReconRow(string AccountCode, string AccountName, string Bucket, decimal SubledgerValue, decimal GlBalance)
{
    public decimal Difference => SubledgerValue - GlBalance;
}

/// Inventory Valuation row: quantity and value as of a date, expected / actual split.
public record ValuationRow(Item Item, decimal Qty, decimal InvoicedQty, decimal Expected, decimal Actual)
{
    public decimal Total => Expected + Actual;
}

/// Inbound cost detail row (an addition, not a BC page): an inbound purchase entry, its goods cost and each item charge.
public record LandedRow(Ile Ile, GlDoc Doc, decimal Goods, decimal ExpectedPart, Dictionary<string, decimal> Charges, decimal Adjust)
{
    public decimal Total => Goods + Charges.Values.Sum();
}

/// Item charges and expected cost (receipt posted before the invoice), BC style:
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
        Gl(d, d.Date, purch, net + nd, L.T("{0} (item charge)", pseudo.Name), 0, 0, l, NetF(1, true));
        gross -= net + vat;
        return net + nd;
    }

    /// Each assignment line: a value entry on the item ledger entry (direct cost, item charge no.) and
    /// Dr the entry's inventory account / Cr direct cost applied account (vendor's gen. bus. x the charge's gen. prod.).
    void AssignCharge(GlDoc d, Contact contact, GlLine l, ItemCharge ch, decimal total)
    {
        var assigned = l.Assign.Sum(a => a.Qty);
        if (l.Assign.Count == 0 || assigned != l.Qty) throw new ArgumentException(L.T("Quantity {1:0.#####} of item charge {0} is not fully assigned (assigned {2:0.#####}): BC requires full assignment before invoicing", ch.No, l.Qty, assigned));
        var dca = M.DirectCostApplied(contact.GenBus, ch.GenProd);
        l.DirectCostAppliedId = AccountId.From(dca.Id);
        var left = total;
        for (var i = 0; i < l.Assign.Count; i++)
        {
            var a = l.Assign[i];
            var amt = i == l.Assign.Count - 1 ? left : Money.Round(total * a.Qty / l.Qty);
            left -= amt;
            a.Amount = amt;
            var ile = Iles.Get(a.IleNo);
            var item = M.ItemById(ile.ItemId)!;
            var memo = L.T("{0} item charge {1} ({2})", item.Name, ch.No, ile.DocNo);
            if (item.Costing == CostingMethod.Standard)
            {
                // Standard Cost items keep inventory strictly at StandardCost; landed charges post to Purchase Variance.
                var varCell = M.PurchaseVariance(item, contact);
                var ve = AddValue(d, ile, d.Date, 0, varCell.Id, amt, false);
                ve.EntryType = ValueEntryType.Variance;
                ve.ChargeNo = ch.No;
                Gl(d, d.Date, varCell, amt, L.T("{0} (standard cost purchase price variance)", memo), ile.LocationId, item.Id, l);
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
            throw new ArgumentException(L.T("Purchase account and assignment of item charge {1} of {0} were not recorded at posting: it cannot be reversed as is", orig.No, ol.ChargeNo));
        l.ChargeAccountId = ol.ChargeAccountId; l.DirectCostAppliedId = ol.DirectCostAppliedId;
        var (vat, nd) = PostLineTaxes(d, l, pseudo, calc, ol.ChargeAccountId);
        Gl(d, d.Date, new Cell(ol.ChargeAccountId, L.T("Item charge purchase account (originally {0})", orig.No)), -(net + nd), L.T("{0} (reverse item charge)", pseudo.Name), 0, 0, l, NetF(-1, true));
        gross += net + vat;
    }

    /// Reversal of an invoice's charge lines: on each item ledger entry an assignment went to, a value entry of the same kind, the same
    /// accounts and charge, with the opposite amount; G/L Cr the entry's inventory account (Standard items: the purchase variance
    /// account) / Dr the direct cost applied account the original credited. The next Adjust Cost carries the reduction on to what was sold.
    void UnassignCharges(GlDoc d, GlDoc orig, List<(GlLine Line, GlLine Orig)> lines)
    {
        var src = Values.OfDocNo(orig.No).Where(v => v.ChargeNo != null && !v.IsAdjustment).ToList();
        foreach (var (l, ol) in lines)
        {
            // The original's value entries are in its charge lines' order, one per assignment line.
            var at = orig.Lines.TakeWhile(x => x != ol).Where(x => x.ChargeNo != null).Sum(x => x.Assign.Count);
            for (var i = 0; i < ol.Assign.Count; i++)
            {
                var ve = src.ElementAtOrDefault(at + i);
                var a = ol.Assign[i];
                if (ve == null || ve.IleNo != a.IleNo || ve.ChargeNo != ol.ChargeNo)
                    throw new ArgumentException(L.T("The value entries recorded when item charge {1} of {0} was assigned cannot be found: it cannot be reversed as is", orig.No, ol.ChargeNo));
                var ile = Iles.Get(ve.IleNo);
                var item = M.ItemById(ile.ItemId)!;
                var dca = ol.DirectCostAppliedId != 0 ? (int)ol.DirectCostAppliedId
                    : ve.EntryType != ValueEntryType.Variance ? (int)ve.OffsetAccountId
                    : throw new ArgumentException(L.T("The direct cost applied account of item charge {1} of {0} was not recorded at posting: it cannot be reversed as is", orig.No, ol.ChargeNo));
                var memo = L.T("{0} reverse item charge {1} ({2}, originally {3})", item.Name, ol.ChargeNo, ile.DocNo, orig.No);
                var rv = AddValue(d, ile, d.Date, ve.InvAccountId, ve.OffsetAccountId, -ve.Amount, false);
                rv.EntryType = ve.EntryType;
                rv.ChargeNo = ve.ChargeNo;
                var debitCell = ve.EntryType == ValueEntryType.Variance
                    ? new Cell(ve.OffsetAccountId, L.T("Standard cost purchase price variance (originally {0})", orig.No))
                    : new Cell(ve.InvAccountId, InvSource(item, ile, ve.InvAccountId));
                Gl(d, d.Date, debitCell, -ve.Amount, memo, ile.LocationId, item.Id, l);
                Gl(d, d.Date, new Cell(dca, L.T("Direct cost applied account (originally {0})", orig.No)), ve.Amount, memo, ile.LocationId, item.Id, l);
            }
        }
    }

    /// Reversal of an invoice line made from a posted receipt / shipment line (undo invoicing): the credit memo side. Purchase: its taxes
    /// mirrored; returns its cost (net + non-deductible tax). Sales: revenue back off the account the original line posted it to,
    /// taxes mirrored. The goods stay received / shipped; UninvoiceEntries takes the invoicing off their entry.
    decimal PostUninvoiceLine(GlDoc d, GlLine l, GlLine ol, GlDoc orig, Item item, LineTaxResult calc, decimal net, ref decimal gross)
    {
        if (d.Kind == GlKind.PurchaseCreditMemo)
        {
            // The cost goes back at what the invoice put on the receipt's entry: only the same exchange rate gives the same payables amount.
            if (d.Currency != "" && d.Rate != orig.Rate)
                throw new ArgumentException(L.T("{0} is a foreign-currency invoice and the rate on {1:yyyy-MM-dd} differs from the rate at invoicing: an invoice from receipt lines is reversed at the cost at invoicing, so reverse it with the invoice date", orig.No, d.Date));
            var rile = Iles.Get(ol.ReceiptIleNo);
            var (vat, nd) = PostLineTaxes(d, l, item, calc, rile.InvAccountId);
            gross += net + vat;
            return net + nd;
        }
        if (ol.SalesAccountId == 0) throw new ArgumentException(L.T("The revenue account of {1} of {0} was not recorded at posting: it cannot be reversed as is", orig.No, item.Name));
        l.SalesAccountId = ol.SalesAccountId; l.CogsAccountId = ol.CogsAccountId;
        l.SalesSource = L.T("{0} (originally {1})", ol.SalesSource, orig.No); l.CogsSource = L.T("{0} (originally {1})", ol.CogsSource, orig.No);
        Gl(d, d.Date, new Cell(l.SalesAccountId, l.SalesSource), net, L.T("{0} reverse revenue (shipment invoiced, originally {1})", item.Name, orig.No), 0, item.Id, l, NetF(1));
        var (svat, _) = PostLineTaxes(d, l, item, calc, l.SalesAccountId);
        gross -= net + svat;
        return net;
    }

    /// The cost side of undo invoicing: every value entry the invoice put on the receipt's / shipment's entry (charges aside), mirrored on
    /// that entry with the G/L it posted: expected cost open again, actual cost and invoiced quantity off. Adjust Cost carries the
    /// change on to what was sold since.
    void UninvoiceEntries(GlDoc d, GlDoc orig, List<(GlLine Line, GlLine Orig, decimal Cost)> lines)
    {
        var purchase = d.Kind == GlKind.PurchaseCreditMemo;
        foreach (var g in lines.GroupBy(x => purchase ? (int)x.Orig.ReceiptIleNo : (int)x.Orig.ShipmentIleNo))
        {
            var l = g.First().Line;
            var ile = Iles.Get(g.Key);
            var item = M.ItemById(ile.ItemId)!;
            var vs = Values.OfDocNo(orig.No).Where(v => v.IleNo == ile.No && v.ChargeNo == null && !v.IsAdjustment).ToList();
            if (vs.Count == 0) throw new ArgumentException(L.T("The value entries recorded on {2} when {1} of {0} was invoiced cannot be found: it cannot be reversed as is", orig.No, item.Name, ile.DocNo));
            if (purchase && item.Costing == CostingMethod.Standard)
            {
                // Standard cost: inventory at standard + the variance = the invoiced cost + the indirect cost, whose account was not recorded.
                var std = vs.Where(v => v.EntryType != ValueEntryType.Variance).Sum(v => v.Amount - v.ExpectedAmount);
                var variance = vs.Where(v => v.EntryType == ValueEntryType.Variance).Sum(v => v.Amount);
                if (std + variance != g.Sum(x => x.Cost))
                    throw new ArgumentException(L.T("{1} of {0} is a standard cost item and overhead was applied when invoiced: the overhead applied account was not recorded at posting, so it cannot be reversed as is", orig.No, item.Name));
            }
            var memo = L.T("{0} reverse invoicing ({1}, originally {2})", item.Name, ile.DocNo, orig.No);
            foreach (var ve in vs)
            {
                var rv = AddValue(d, ile, d.Date, ve.InvAccountId, ve.OffsetAccountId, -ve.Amount, false);
                rv.EntryType = ve.EntryType;
                rv.ExpectedAmount = -ve.ExpectedAmount; rv.ExpectedPostedToGl = -ve.ExpectedPostedToGl; rv.InvoicedQty = -ve.InvoicedQty;
                switch (ve.EntryType)
                {
                    case ValueEntryType.Variance:
                        Gl(d, d.Date, new Cell(ve.OffsetAccountId, L.T("Purchase variance account at invoicing (originally {0})", orig.No)), -ve.Amount, memo, ile.LocationId, item.Id, l);
                        break;
                    case ValueEntryType.IndirectCost:
                        Gl(d, d.Date, new Cell(ve.InvAccountId, InvSource(item, ile, ve.InvAccountId)), -ve.Amount, memo, ile.LocationId, item.Id, l);
                        Gl(d, d.Date, new Cell(ve.OffsetAccountId, L.T("Overhead applied account at invoicing (originally {0})", orig.No)), ve.Amount, memo, ile.LocationId, item.Id, l);
                        break;
                    default:
                        if (ve.ExpectedPostedToGl != 0 && ile.InterimAccountId != 0)
                        {
                            Gl(d, d.Date, new Cell(ile.InterimAccountId, L.T("Inventory account at {0} (provisional)", (purchase ? L.T("Goods receipt") : L.T("Shipping")))), -ve.ExpectedPostedToGl, L.T("{0} (expected cost)", memo), ile.LocationId, item.Id, l);
                            Gl(d, d.Date, new Cell(ile.AccrualAccountId, purchase ? L.T("Inventory accrual account at receipt (provisional)") : L.T("Goods shipped at shipment (provisional)")), ve.ExpectedPostedToGl, L.T("{0} (expected cost)", memo), ile.LocationId, item.Id, l);
                        }
                        var actual = ve.Amount - ve.ExpectedAmount;
                        Gl(d, d.Date, new Cell(ve.InvAccountId, InvSource(item, ile, ve.InvAccountId)), -actual, memo, ile.LocationId, item.Id, l);
                        if (!purchase) Gl(d, d.Date, new Cell(ve.OffsetAccountId, L.T("Cost of sales account at invoicing (originally {0})", orig.No)), actual, memo, ile.LocationId, item.Id, l);
                        break;
                }
            }
        }
    }

    (decimal Expected, decimal Gl) UndoneReceiptExpected(int srcIleNo, DateTime? asOf = null)
    {
        decimal exp = 0, gl = 0;
        foreach (var e in Iles.AppliedFrom(srcIleNo).Where(e => e.FromReceipt && e.Qty < 0))
            foreach (var v in Values.OfIle(e.No))
            {
                if (asOf is DateTime d && v.Date > d) continue;
                exp += v.ExpectedAmount;
                gl += v.ExpectedPostedToGl;
            }
        return (exp, gl);
    }

    (decimal Expected, decimal Gl) UndoneShipmentExpected(int srcIleNo, DateTime? asOf = null)
    {
        decimal exp = 0, gl = 0;
        foreach (var e in Iles.AppliedFrom(srcIleNo).Where(e => e.FromShipment && e.Qty > 0))
            foreach (var v in Values.OfIle(e.No))
            {
                if (asOf is DateTime d && v.Date > d) continue;
                exp += v.ExpectedAmount;
                gl += v.ExpectedPostedToGl;
            }
        return (exp, gl);
    }

    (decimal Expected, decimal Gl) UndoneReturnReceiptExpected(int srcIleNo, DateTime? asOf = null)
    {
        decimal exp = 0, gl = 0;
        foreach (var e in Iles.AppliedFrom(srcIleNo).Where(e => e.FromReturnReceipt && e.Qty < 0))
            foreach (var v in Values.OfIle(e.No))
            {
                if (asOf is DateTime d && v.Date > d) continue;
                exp += v.ExpectedAmount;
                gl += v.ExpectedPostedToGl;
            }
        return (exp, gl);
    }

    (decimal Expected, decimal Gl) UndoneReturnShipmentExpected(int srcIleNo, DateTime? asOf = null)
    {
        decimal exp = 0, gl = 0;
        foreach (var e in Iles.AppliedFrom(srcIleNo).Where(e => e.FromReturnShipment && e.Qty > 0))
            foreach (var v in Values.OfIle(e.No))
            {
                if (asOf is DateTime d && v.Date > d) continue;
                exp += v.ExpectedAmount;
                gl += v.ExpectedPostedToGl;
            }
        return (exp, gl);
    }

    /// The receipt (or partial/full Undo Receipt): its expected cost as a value entry (expected cost = yes); with expected cost posting to G/L,
    /// Dr Inventory account (interim) / Cr Invt. accrual account (interim).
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
            var src = Iles.Get(ile.ApplyFromIle);
            var srcValues = Values.OfIle(src.No).ToList();
            var srcOpen = src.Qty - srcValues.Sum(v => v.InvoicedQty);
            var undonePrev = UndoneReceiptExpected(src.No);
            var srcGlOpen = srcValues.Sum(v => v.ExpectedPostedToGl) + undonePrev.Gl;
            glAmount = undoQty == srcOpen ? -srcGlOpen : -RoundLcy(srcGlOpen * undoQty / srcOpen);
            var closeVe = AddValue(d, src, d.Date, src.InvAccountId, 0, 0, false);
            closeVe.InvoicedQty = undoQty;
        }
        if (ile.InterimAccountId == 0 || glAmount == 0) return;
        ve.ExpectedPostedToGl = glAmount;
        Gl(d, d.Date, new Cell(ile.InterimAccountId, L.T("Inventory posting setup · Inventory account (provisional)")), glAmount, $"{item.Name} {(ile.Qty < 0 ? L.T("Undo receipt (expected cost)") : L.T("Receipt (expected cost)"))}", ile.LocationId, item.Id, line);
        Gl(d, d.Date, new Cell(ile.AccrualAccountId, L.T("General posting setup · Inventory accrual account (provisional)")), -glAmount, $"{item.Name} {(ile.Qty < 0 ? L.T("Undo receipt not invoiced (expected cost)") : L.T("Receipt not invoiced (expected cost)"))}", ile.LocationId, item.Id, line);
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
            var src = Iles.Get(ile.ApplyFromIle);
            var srcValues = Values.OfIle(src.No).ToList();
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
                Gl(d, d.Date, new Cell(ile.InterimAccountId, L.T("Inventory posting setup · Inventory account (provisional)")), glAmount, L.T("{0} undo shipment (expected cost)", item.Name), ile.LocationId, item.Id, line);
                Gl(d, d.Date, new Cell(ile.AccrualAccountId, L.T("General posting setup · Goods shipped / cost to be carried forward (provisional)")), -glAmount, L.T("{0} undo shipment (goods shipped)", item.Name), ile.LocationId, item.Id, line);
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
                Gl(d, d.Date, new Cell(ile.InterimAccountId, L.T("Inventory posting setup · Inventory account (provisional)")), amount, L.T("{0} sales shipment (expected cost)", item.Name), ile.LocationId, item.Id, line);
                Gl(d, d.Date, new Cell(ile.AccrualAccountId, L.T("General posting setup · Goods shipped / cost to be carried forward (provisional)")), -amount, L.T("{0} sales shipment (goods shipped)", item.Name), ile.LocationId, item.Id, line);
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
        Gl(d, d.Date, s, -net, L.T("{0} revenue (shipment invoiced)", item.Name), 0, item.Id, l, NetF(-1));
        var (vat, _) = PostLineTaxes(d, l, item, calc, s.Id);
        gross += net + vat;
        return l;
    }

    /// Invoicing a sales shipment (BC: Get Shipment Lines): reverses proportional expected COGS interim accounts,
    /// posts actual COGS (Dr COGS / Cr Inventory), and marks the invoiced quantity on the shipment ILE.
    void InvoiceShipment(GlDoc d, GlLine l)
    {
        var ile = Iles.Get(l.ShipmentIleNo);
        var item = M.ItemById(ile.ItemId)!;
        var vs = Values.OfIle(ile.No).Where(v => v.EntryType != ValueEntryType.Variance).ToList();
        var open = Math.Abs(ile.Qty) - Math.Abs(vs.Sum(v => v.InvoicedQty));
        if (l.Qty > open)
            throw new ArgumentException(L.T("Only {2:0.####} of {1} of {0} is left uninvoiced; cannot invoice {3:0.####}", ile.DocNo, item.Name, open, l.Qty));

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
            Gl(d, d.Date, new Cell(ile.InterimAccountId, L.T("Inventory account at shipment (provisional)")), -revGl, L.T("{0} reverse shipment provisional ({1})", item.Name, ile.DocNo), ile.LocationId, item.Id, l);
            Gl(d, d.Date, new Cell(ile.AccrualAccountId, L.T("Goods shipped at shipment (provisional)")), revGl, L.T("{0} reverse goods shipped ({1})", item.Name, ile.DocNo), ile.LocationId, item.Id, l);
        }
        var cogsAcc = l.CogsAccountId != 0 ? l.CogsAccountId : ile.OffsetAccountId;
        Gl(d, d.Date, new Cell(ile.InvAccountId, InvSource(item, ile, ile.InvAccountId)), actual, L.T("{0} inventory carry-forward ({1})", item.Name, ile.DocNo), ile.LocationId, item.Id, l);
        Gl(d, d.Date, new Cell(cogsAcc, l.CogsSource == "" ? L.T("Cost of sales") : l.CogsSource), -actual, L.T("{0} cost of sales ({1})", item.Name, ile.DocNo), ile.LocationId, item.Id, l);
    }

    /// The invoice side of a line invoicing a receipt: VAT only here; the cost goes on the receipt's entry afterwards.
    decimal PostReceiptInvoiceLine(GlDoc d, GlLine l, Item item, LineTaxResult calc, decimal net, ref decimal gross)
    {
        var ile = Iles.Get(l.ReceiptIleNo);
        var (vat, nd) = PostLineTaxes(d, l, item, calc, ile.InvAccountId);
        gross -= net + vat;
        return net + nd;
    }

    /// Invoicing a receipt (BC): one value entry on the receipt's item ledger entry with Cost Amount (Expected) = - the expected cost of the
    /// quantity invoiced and Cost Amount (Actual) = the invoiced cost, Invoiced Quantity = the quantity; the interim accounts are reversed
    /// and the actual cost debits the inventory account. The difference reaches what was sold through Adjust Cost.
    void InvoiceReceipt(GlDoc d, GlLine l, decimal actual)
    {
        var ile = Iles.Get(l.ReceiptIleNo);
        var item = M.ItemById(ile.ItemId)!;
        var vs = Values.OfIle(ile.No).ToList();
        var open = ile.Qty - vs.Sum(v => v.InvoicedQty);
        if (l.Qty > open) throw new ArgumentException(L.T("Only {2:0.###} of {1} of {0} is left uninvoiced; cannot invoice {3:0.###}", ile.DocNo, item.Name, open, l.Qty));
        var undone = UndoneReceiptExpected(ile.No);
        decimal expOpen = vs.Sum(v => v.ExpectedAmount) + undone.Expected;
        decimal glOpen = vs.Sum(v => v.ExpectedPostedToGl) + undone.Gl;
        var rev = l.Qty == open ? expOpen : RoundLcy(expOpen * l.Qty / open);
        var revGl = l.Qty == open ? glOpen : RoundLcy(glOpen * l.Qty / open);
        if (item.Costing == CostingMethod.Standard)
        {
            var stdVal = RoundLcy(l.Qty * item.StandardCost);
            // The indirect cost goes into the variance (inventory stays at standard), against Overhead applied.
            var ind = IndirectOf(item, actual);
            var variance = actual + ind - stdVal;
            var ve = AddValue(d, ile, d.Date, ile.InvAccountId, 0, stdVal - rev, false);
            ve.ExpectedAmount = -rev; ve.ExpectedPostedToGl = -revGl; ve.InvoicedQty = l.Qty;
            if (revGl != 0)
            {
                Gl(d, d.Date, new Cell(ile.AccrualAccountId, L.T("Inventory accrual account at receipt (provisional)")), revGl, L.T("{0} reverse expected cost ({1})", item.Name, ile.DocNo), ile.LocationId, item.Id, l);
                Gl(d, d.Date, new Cell(ile.InterimAccountId, L.T("Inventory account at receipt (provisional)")), -revGl, L.T("{0} reverse expected cost ({1})", item.Name, ile.DocNo), ile.LocationId, item.Id, l);
            }
            Gl(d, d.Date, new Cell(ile.InvAccountId, InvSource(item, ile, ile.InvAccountId)), stdVal, L.T("{0} inventory (standard cost, {1})", item.Name, ile.DocNo), ile.LocationId, item.Id, l);
            if (variance != 0)
            {
                var varCell = M.PurchaseVariance(item, M.PostingContact(d));
                var vve = AddValue(d, ile, d.Date, 0, varCell.Id, variance, false);
                vve.EntryType = ValueEntryType.Variance;
                Gl(d, d.Date, varCell, variance, L.T("{0} standard cost purchase price variance ({1})", item.Name, ile.DocNo), ile.LocationId, item.Id, l);
            }
            if (ind != 0) Gl(d, d.Date, M.OverheadApplied(item, M.PostingContact(d)), -ind, L.T("{0} overhead applied ({1:0.##}%, {2})", item.Name, item.IndirectCostPercent, ile.DocNo), ile.LocationId, item.Id, l);
            return;
        }
        var ve2 = AddValue(d, ile, d.Date, ile.InvAccountId, 0, actual - rev, false);
        ve2.ExpectedAmount = -rev; ve2.ExpectedPostedToGl = -revGl; ve2.InvoicedQty = l.Qty;
        if (revGl != 0)
        {
            Gl(d, d.Date, new Cell(ile.AccrualAccountId, L.T("Inventory accrual account at receipt (provisional)")), revGl, L.T("{0} reverse expected cost ({1})", item.Name, ile.DocNo), ile.LocationId, item.Id, l);
            Gl(d, d.Date, new Cell(ile.InterimAccountId, L.T("Inventory account at receipt (provisional)")), -revGl, L.T("{0} reverse expected cost ({1})", item.Name, ile.DocNo), ile.LocationId, item.Id, l);
        }
        Gl(d, d.Date, new Cell(ile.InvAccountId, InvSource(item, ile, ile.InvAccountId)), actual, L.T("{0} inventory (actual cost, {1})", item.Name, ile.DocNo), ile.LocationId, item.Id, l);
        PostIndirect(d, ile, item, M.PostingContact(d), l, actual, L.T(", {0}", ile.DocNo));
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
            var src = Iles.Get(ile.ApplyFromIle);
            var srcValues = Values.OfIle(src.No).ToList();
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
                Gl(d, d.Date, new Cell(ile.InterimAccountId, L.T("Inventory posting setup · Inventory account (provisional)")), glAmount, L.T("{0} undo sales return receipt (expected cost)", item.Name), ile.LocationId, item.Id, line);
                Gl(d, d.Date, new Cell(ile.AccrualAccountId, L.T("General posting setup · Goods shipped / cost to be carried forward (provisional)")), -glAmount, L.T("{0} undo sales return receipt (goods shipped)", item.Name), ile.LocationId, item.Id, line);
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
                Gl(d, d.Date, new Cell(ile.InterimAccountId, L.T("Inventory posting setup · Inventory account (provisional)")), amount, L.T("{0} sales return receipt (expected cost)", item.Name), ile.LocationId, item.Id, line);
                Gl(d, d.Date, new Cell(ile.AccrualAccountId, L.T("General posting setup · Goods shipped / cost to be carried forward (provisional)")), -amount, L.T("{0} sales return receipt (goods shipped)", item.Name), ile.LocationId, item.Id, line);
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
            var src = Iles.Get(ile.ApplyFromIle);
            var srcValues = Values.OfIle(src.No).ToList();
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
                Gl(d, d.Date, new Cell(ile.InterimAccountId, L.T("Inventory posting setup · Inventory account (provisional)")), glAmount, L.T("{0} undo purchase return shipment (expected cost)", item.Name), ile.LocationId, item.Id, line);
                Gl(d, d.Date, new Cell(ile.AccrualAccountId, L.T("General posting setup · Inventory accrual account (provisional)")), -glAmount, L.T("{0} undo purchase return shipment (accrued payable)", item.Name), ile.LocationId, item.Id, line);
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
                Gl(d, d.Date, new Cell(ile.InterimAccountId, L.T("Inventory posting setup · Inventory account (provisional)")), amount, L.T("{0} purchase return shipment (expected cost)", item.Name), ile.LocationId, item.Id, line);
                Gl(d, d.Date, new Cell(ile.AccrualAccountId, L.T("General posting setup · Inventory accrual account (provisional)")), -amount, L.T("{0} purchase return shipment (accrued payable)", item.Name), ile.LocationId, item.Id, line);
            }
        }
    }

    /// Credit-memo side of a sales credit memo line crediting a posted sales return receipt (SRR): revenue + VAT + AR here; inventory/COGS settles in CreditReturnReceipt.
    GlLine PostReturnReceiptCreditLine(GlDoc d, GlLine l, Item item, Contact contact, GlLine? ol, GlDoc? orig, LineTaxResult calc, decimal net, ref decimal gross)
    {
        if (ol != null && ol.SalesAccountId != 0)
        {
            l.SalesAccountId = ol.SalesAccountId; l.SalesSource = L.T("{0} (originally {1})", ol.SalesSource, orig!.No);
            l.CogsAccountId = ol.CogsAccountId; l.CogsSource = L.T("{0} (originally {1})", ol.CogsSource, orig.No);
        }
        else
        {
            var s = M.Sales(item, contact);
            var c = M.Cogs(item, contact);
            l.SalesAccountId = AccountId.From(s.Id); l.SalesSource = s.Source;
            l.CogsAccountId = AccountId.From(c.Id); l.CogsSource = c.Source;
        }
        Gl(d, d.Date, new Cell(l.SalesAccountId, l.SalesSource), net, L.T("{0} reverse revenue (return credit)", item.Name), 0, item.Id, l, NetF(1));
        var (vat, _) = PostLineTaxes(d, l, item, calc, l.SalesAccountId);
        gross -= net + vat;
        return l;
    }

    /// Crediting a Sales Return Receipt (SRR): reverses expected cost (CR 1409 / DR 1406) and posts actual DR Inventory / CR COGS.
    void CreditReturnReceipt(GlDoc d, GlLine l)
    {
        var ile = Iles.Get(l.ReturnReceiptIleNo);
        if (!ile.FromReturnReceipt || ile.Qty <= 0)
            throw new ArgumentException(L.T("Entry #{0} ({1}) is not a sales return receipt entry", ile.No, ile.DocNo));
        var item = M.ItemById(ile.ItemId)!;
        var vs = Values.OfIle(ile.No).Where(v => v.EntryType != ValueEntryType.Variance).ToList();
        var open = ile.Qty - vs.Sum(v => v.InvoicedQty);
        if (l.Qty <= 0 || l.Qty > open)
            throw new ArgumentException(L.T("Only {2:0.####} of {1} of {0} is left uncredited; cannot credit {3:0.####}", ile.DocNo, item.Name, open, l.Qty));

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
            Gl(d, d.Date, new Cell(ile.InterimAccountId, L.T("Inventory account at return receipt (provisional)")), -revGl, L.T("{0} reverse return receipt provisional ({1})", item.Name, ile.DocNo), ile.LocationId, item.Id, l);
            Gl(d, d.Date, new Cell(ile.AccrualAccountId, L.T("Goods shipped at return receipt (provisional)")), revGl, L.T("{0} reverse returned goods shipped ({1})", item.Name, ile.DocNo), ile.LocationId, item.Id, l);
        }
        Gl(d, d.Date, new Cell(ile.InvAccountId, InvSource(item, ile, ile.InvAccountId)), actual, L.T("{0} returned stock into inventory ({1})", item.Name, ile.DocNo), ile.LocationId, item.Id, l);
        Gl(d, d.Date, new Cell(cogsAcc, l.CogsSource == "" ? L.T("Reduce cost of sales") : l.CogsSource), -actual, L.T("{0} reduce cost of sales ({1})", item.Name, ile.DocNo), ile.LocationId, item.Id, l);
    }

    /// Credit-memo side of a purchase credit memo line crediting a posted purchase return shipment (PRS): VAT + AP here; inventory & variance settle in CreditReturnShipment.
    decimal PostReturnShipmentCreditLine(GlDoc d, GlLine l, Item item, LineTaxResult calc, decimal net, ref decimal gross)
    {
        var ile = Iles.Get(l.ReturnShipmentIleNo);
        var (vat, nd) = PostLineTaxes(d, l, item, calc, ile.InvAccountId);
        gross += net + vat;
        return net + nd;
    }

    /// Crediting a Purchase Return Shipment (PRS): reverses expected cost (DR 1409 / CR 220202), posts actual CR Inventory,
    /// and posts ONLY a single variance line if return price != stock cost (never a redundant cancelling COGS pair).
    void CreditReturnShipment(GlDoc d, GlLine l, decimal returnNet)
    {
        var ile = Iles.Get(l.ReturnShipmentIleNo);
        if (!ile.FromReturnShipment || ile.Qty >= 0)
            throw new ArgumentException(L.T("Entry #{0} ({1}) is not a purchase return shipment entry", ile.No, ile.DocNo));
        var item = M.ItemById(ile.ItemId)!;
        var vs = Values.OfIle(ile.No).Where(v => v.EntryType != ValueEntryType.Variance).ToList();
        var open = Math.Abs(ile.Qty) - Math.Abs(vs.Sum(v => v.InvoicedQty));
        if (l.Qty <= 0 || l.Qty > open)
            throw new ArgumentException(L.T("Only {2:0.####} of {1} of {0} is left uncredited; cannot credit {3:0.####}", ile.DocNo, item.Name, open, l.Qty));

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
            Gl(d, d.Date, new Cell(ile.InterimAccountId, L.T("Inventory account at return shipment (provisional)")), -revGl, L.T("{0} reverse return shipment provisional ({1})", item.Name, ile.DocNo), ile.LocationId, item.Id, l);
            Gl(d, d.Date, new Cell(ile.AccrualAccountId, L.T("Accrued payable at return shipment (provisional)")), revGl, L.T("{0} reverse return accrued payable ({1})", item.Name, ile.DocNo), ile.LocationId, item.Id, l);
        }
        Gl(d, d.Date, new Cell(ile.InvAccountId, InvSource(item, ile, ile.InvAccountId)), actual, L.T("{0} purchase return stock out of inventory ({1})", item.Name, ile.DocNo), ile.LocationId, item.Id, l);

        // The returned goods' share of the indirect cost their purchase put into inventory goes back to Overhead applied.
        var indShare = 0m;
        if (ile.ApplyFromIle != 0 && Iles.Get(ile.ApplyFromIle) is { Qty: > 0 } src)
        {
            var srcInd = Values.OfIle(src.No).Where(v => v.EntryType == ValueEntryType.IndirectCost).Sum(v => v.Amount);
            if (srcInd != 0)
            {
                indShare = RoundLcy(srcInd * l.Qty / src.Qty);
                Gl(d, d.Date, M.OverheadApplied(item, M.PostingContact(d)), indShare, L.T("{0} return reverses overhead applied ({1})", item.Name, src.DocNo), ile.LocationId, item.Id, l);
            }
        }

        // Single variance line ONLY when return credit net != actual stock cost (note: actual is negative).
        var lineDiff = returnNet + actual + indShare;
        if (lineDiff != 0)
        {
            var varCell = item.Costing == CostingMethod.Standard
                ? M.PurchaseVariance(item, M.PostingContact(d))
                : new Cell(ile.OffsetAccountId, L.T("Purchase return cost difference"));
            Gl(d, d.Date, varCell, -lineDiff, L.T("{0} purchase return cost difference ({1})", item.Name, ile.DocNo), ile.LocationId, item.Id, l);
        }
    }

    // What was posted directly (not by Adjust Cost) to each item ledger entry; kept up to date as value entries are appended.
    // The indirect cost posted with a purchase is part of the inbound entry's cost, like its direct cost.
    Dictionary<int, decimal> _direct = new(), _indirect = new();
    int _directCount, _directVersion = -1;
    Dictionary<int, decimal> DirectCosts()
    {
        if (_directVersion != _version || _directCount > Values.Count) { _direct = new(); _indirect = new(); _directCount = 0; _directVersion = _version; }
        foreach (var v in Values.After(_directCount))
        {
            if (v.IsAdjustment || v.EntryType is not (ValueEntryType.DirectCost or ValueEntryType.IndirectCost)) continue;
            _direct[v.IleNo] = _direct.GetValueOrDefault(v.IleNo) + v.Amount;
            if (v.EntryType == ValueEntryType.IndirectCost) _indirect[v.IleNo] = _indirect.GetValueOrDefault(v.IleNo) + v.Amount;
        }
        _directCount = Values.Count;
        return _direct;
    }

    /// The indirect cost posted on each item ledger entry (an output's cost is its components' plus this).
    Dictionary<int, decimal> IndirectCosts() { DirectCosts(); return _indirect; }

    // ---------- views ----------
    /// Invoiced quantity per item ledger entry: a receipt's from its value entries; everything else is invoiced when posted.
    public Dictionary<int, decimal> InvoicedQtys(DateTime? asOf = null)
    {
        return Values.InvoicedQtyByIle(asOf);
    }

    /// Received Not Invoiced as of a date (accounts for partial/full undo receipts).
    public List<RniRow> ReceivedNotInvoiced(DateTime asOf)
    {
        var inv = InvoicedQtys(asOf);
        var exp = Values.UpTo(asOf).Where(v => v.ExpectedAmount != 0).GroupBy(v => v.IleNo).ToDictionary(g => g.Key, g => g.Sum(v => v.ExpectedAmount));
        return Iles.FromOrigin(IleOrigin.Receipt, asOf)
            .Select(e =>
            {
                var undone = UndoneReceiptExpected(e.No, asOf);
                return new RniRow(e, Doc(e.DocId)!, e.Qty, inv.GetValueOrDefault(e.No), exp.GetValueOrDefault(IleNo.From(e.No)) + undone.Expected);
            })
            .Where(r => r.Open != 0).ToList();
    }

    /// Shipped Not Invoiced as of a date (accounts for partial/full undo shipments).
    public List<SniRow> ShippedNotInvoiced(DateTime asOf)
    {
        var inv = InvoicedQtys(asOf);
        var exp = Values.UpTo(asOf).Where(v => v.ExpectedAmount != 0).GroupBy(v => v.IleNo).ToDictionary(g => g.Key, g => g.Sum(v => v.ExpectedAmount));
        return Iles.FromOrigin(IleOrigin.Shipment, asOf)
            .Select(e =>
            {
                var undone = UndoneShipmentExpected(e.No, asOf);
                var expectedOpen = -(exp.GetValueOrDefault(IleNo.From(e.No)) + undone.Expected);
                return new SniRow(e, Doc(e.DocId)!, Math.Abs(e.Qty), Math.Abs(inv.GetValueOrDefault(e.No)), expectedOpen);
            })
            .Where(r => r.Open != 0).ToList();
    }

    /// Returned Not Credited as of a date: covers both Sales Return Receipts (SRR) and Purchase Return Shipments (PRS).
    public List<RncRow> ReturnedNotCredited(DateTime asOf)
    {
        var inv = InvoicedQtys(asOf);
        var exp = Values.UpTo(asOf).Where(v => v.ExpectedAmount != 0).GroupBy(v => v.IleNo).ToDictionary(g => g.Key, g => g.Sum(v => v.ExpectedAmount));
        var rows = new List<RncRow>();
        foreach (var e in Iles.FromOrigin(IleOrigin.ReturnReceipt, asOf))
        {
            var undone = UndoneReturnReceiptExpected(e.No, asOf);
            var expectedOpen = exp.GetValueOrDefault(IleNo.From(e.No)) + undone.Expected;
            var r = new RncRow("SalesReturn", e, Doc(e.DocId)!, e.Qty, inv.GetValueOrDefault(e.No), expectedOpen);
            if (r.Open != 0) rows.Add(r);
        }
        foreach (var e in Iles.FromOrigin(IleOrigin.ReturnShipment, asOf))
        {
            var undone = UndoneReturnShipmentExpected(e.No, asOf);
            var expectedOpen = -(exp.GetValueOrDefault(IleNo.From(e.No)) + undone.Expected);
            var r = new RncRow("PurchaseReturn", e, Doc(e.DocId)!, Math.Abs(e.Qty), Math.Abs(inv.GetValueOrDefault(e.No)), expectedOpen);
            if (r.Open != 0) rows.Add(r);
        }
        return rows.OrderBy(r => r.Ile.Date).ThenBy(r => r.Ile.No).ToList();
    }

    /// Inventory to G/L Reconciliation as of a date:
    /// compares subledger actual inventory values & expected interim values against live G/L balances per account.
    public List<InvGlReconRow> InventoryGlReconciliation(DateTime asOf)
    {
        var (invAccs, interimAccs) = InventoryAccounts();
        var subActualByAcc = Values.UpTo(asOf)
            .Where(v => v.EntryType != ValueEntryType.Variance && v.InvAccountId != 0)
            .GroupBy(v => v.InvAccountId)
            .ToDictionary(g => g.Key, g => g.Sum(v => v.ActualAmount));

        var subInterimByAcc = Values.UpTo(asOf)
            .Where(v => v.ExpectedPostedToGl != 0)
            .GroupBy(v => Iles.Get(v.IleNo).InterimAccountId)
            .Where(g => g.Key != 0)
            .ToDictionary(g => g.Key, g => g.Sum(v => v.ExpectedPostedToGl));

        var rows = new List<InvGlReconRow>();
        foreach (var accId in invAccs)
        {
            var acc = M.Acc(accId);
            rows.Add(new InvGlReconRow(acc?.Code ?? $"#{accId}", acc?.Name ?? "", L.T("Inventory (actual)"),
                subActualByAcc.GetValueOrDefault(AccountId.From(accId)), BalanceAt(accId, asOf)));
        }
        foreach (var accId in interimAccs)
        {
            var acc = M.Acc(accId);
            rows.Add(new InvGlReconRow(acc?.Code ?? $"#{accId}", acc?.Name ?? "", L.T("Inventory (provisional)"),
                subInterimByAcc.GetValueOrDefault(AccountId.From(accId)), BalanceAt(accId, asOf)));
        }
        return rows;
    }

    /// Inventory Valuation as of a date: quantity by item ledger entry date, value by value entry posting date.
    public List<ValuationRow> InventoryValuation(DateTime asOf)
    {
        var qty = new Dictionary<int, decimal>();
        var invoiced = new Dictionary<int, decimal>();
        var inv = InvoicedQtys(asOf);
        foreach (var e in Iles.UpTo(asOf))
        {
            qty[e.ItemId] = qty.GetValueOrDefault(e.ItemId) + e.Qty;
            invoiced[e.ItemId] = invoiced.GetValueOrDefault(e.ItemId)
                + (e.FromReceipt || e.FromShipment || e.FromReturnReceipt || e.FromReturnShipment ? inv.GetValueOrDefault(e.No) : e.Qty);
        }
        var exp = new Dictionary<int, decimal>();
        var act = new Dictionary<int, decimal>();
        foreach (var v in Values.UpTo(asOf).Where(v => v.EntryType != ValueEntryType.Variance))
        {
            exp[v.ItemId] = exp.GetValueOrDefault(v.ItemId) + v.ExpectedAmount;
            act[v.ItemId] = act.GetValueOrDefault(v.ItemId) + v.ActualAmount;
        }
        return qty.Keys.Union(act.Keys).Union(exp.Keys).Select(id => M.ItemById(id)!)
            .Select(i => new ValuationRow(i, qty.GetValueOrDefault(i.Id), invoiced.GetValueOrDefault(i.Id), exp.GetValueOrDefault(i.Id), act.GetValueOrDefault(i.Id)))
            .Where(r => r.Qty != 0 || r.Total != 0).OrderBy(r => r.Item.No).ToList();
    }

    /// Expected cost posted to G/L up to a date (what the interim accounts should hold).
    public decimal ExpectedPostedToGl(DateTime asOf) => Values.UpTo(asOf).Sum(v => v.ExpectedPostedToGl);

    /// The inventory G/L accounts: the posting setup's inventory accounts (and any an entry used), and the interim accounts.
    public (List<int> Inventory, List<int> Interim) InventoryAccounts()
    {
        var interim = M.InventorySetups.Select(s => s.InterimAccountId).Concat(Iles.InterimAccounts()).Where(a => a != 0).Distinct().ToList();
        var inv = M.InventorySetups.Select(s => s.InventoryAccountId).Concat(Values.InvAccounts()).Where(a => a != 0 && !interim.Contains(a))
            .Distinct().OrderBy(a => M.Acc(a)?.Code).ToList();
        return (inv, interim.OrderBy(a => M.Acc(a)?.Code).ToList());
    }

    public decimal BalanceAt(int account, DateTime asOf) => Entries.Balance(account, asOf);

    /// Inbound cost detail (addition): every inbound purchase entry (receipt, or invoice that received goods) with its goods cost, each item charge
    /// and later cost adjustments, from its value entries.
    public List<LandedRow> LandedCosts(string? docNo = null)
    {
        var byIle = Values.ScanAll().ToLookup(v => v.IleNo);
        var list = new List<LandedRow>();
        foreach (var e in Iles.WithFixedAmount(docNo))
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
