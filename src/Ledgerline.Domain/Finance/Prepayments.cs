namespace Ledgerline.Domain.GeneralLedger;

// Prepayments (BC: Prepayments). An order with a prepayment % gets a prepayment invoice: the share of each line to the prepayment
// account (customer prepayments = liability, vendor prepayments = asset), VAT on it, receivables / payables for the gross.
// Each later invoice from the order deducts prepayment with a prepayment credit memo applied to that invoice, until used up.

/// Prepayment accounts (BC: General Posting Setup, Sales / Purchase Prepayments Account), one pair per book in this prototype.
public class PrepaymentSetup
{
    public int SalesPrepaymentAccountId { get; set; }
    public int PurchasePrepaymentAccountId { get; set; }
}

public partial class BcMaster
{
    public PrepaymentSetup Prepayment { get; set; } = new();
}

public record PrepaymentSetupReq(string? SalesAccount = null, string? PurchaseAccount = null);
public record PrepaymentInvoiceReq(DateTime Date, string? ExternalDocNo = null, decimal? Percent = null);

public partial class GlBook
{
    public PrepaymentSetup SetPrepaymentAccounts(PrepaymentSetupReq r)
    {
        int Acc(string code)
        {
            var id = M.AccByCode(code);
            if (InfoOf(id).Type != AccType.Posting) throw new ArgumentException(L.T("{0} is not a posting account", code));
            return id;
        }
        if (r.SalesAccount != null) M.Prepayment.SalesPrepaymentAccountId = Acc(r.SalesAccount);
        if (r.PurchaseAccount != null) M.Prepayment.PurchasePrepaymentAccountId = Acc(r.PurchaseAccount);
        return M.Prepayment;
    }

    int PrepaymentAccount(OrderSide side)
    {
        var id = side == OrderSide.Sales ? M.Prepayment.SalesPrepaymentAccountId : M.Prepayment.PurchasePrepaymentAccountId;
        if (id == 0) throw new ArgumentException(L.T("The {0} prepayment account is not set up yet", (side == OrderSide.Sales ? L.T("Sales") : L.T("Purchases"))));
        return id;
    }

    /// VAT taxes of an order line: the ones stated on the line, else the item's defaults through the fiscal position.
    List<int> OrderLineVat(TradeOrder o, OrderLine l)
    {
        var use = o.Side == OrderSide.Sales ? TaxUse.Sale : TaxUse.Purchase;
        var item = M.ItemById(l.ItemId)!;
        var ids = l.TaxIds ?? M.ResolveTaxes(use == TaxUse.Sale ? item.SalesTaxIds : item.PurchaseTaxIds, M.ContactById(o.ContactId), use).Select(t => t.Id).ToList();
        return ids.Where(id => M.Tax(id) is { IsWithholding: false }).ToList();
    }

    /// Post a prepayment invoice for the order (BC: Post Prepayment Invoice).
    /// Supports foreign currencies and multiple prepayment invoices per order up to the order's target Prepayment % (or explicit Percent).
    public GlDoc PostPrepaymentInvoice(string orderNo, PrepaymentInvoiceReq r) => Atomic(() =>
    {
        M.RequireTradeFeature(TradeFeature.Prepayment);
        var o = OrderOps.Order(M, orderNo);
        if (o.Status != OrderStatus.Open) throw new ArgumentException(L.T("{0} is already completed", o.No));
        var targetPct = r.Percent ?? o.PrepaymentPct;
        if (targetPct <= 0 || targetPct > 100) throw new ArgumentException(L.T("{0} prepayment percentage must be between 0 and 100", o.No));
        var acc = M.Code(PrepaymentAccount(o.Side))!;
        var contact = M.ContactById(o.ContactId)!;
        var cur = o.Currency;

        var picked = new List<(OrderLine Line, decimal NetDoc, decimal GrossDoc, List<int> Vat)>();
        foreach (var l in o.Lines)
        {
            var remainingQty = l.Qty - l.QtyInvoiced;
            if (remainingQty <= 0) continue;
            var vat = OrderLineVat(o, l);
            var fullLineNet = LineAmount(l.Qty, l.Price, l.LineDiscountPct, DecimalsOf(cur));
            var fullLineGross = GrossOf(o, l, fullLineNet, vat);
            var targetTotalGross = r.Percent is decimal explicitPct
                ? RoundIn(cur, l.PrepaidGross + fullLineGross * explicitPct / 100m)
                : RoundIn(cur, fullLineGross * targetPct / 100m);
            var maxAllowedGross = GrossOf(o, l, LineAmount(remainingQty, l.Price, l.LineDiscountPct, DecimalsOf(cur)), vat) + l.PrepaidDeducted;
            var cappedTarget = Math.Min(targetTotalGross, maxAllowedGross);
            var addGross = RoundIn(cur, cappedTarget - l.PrepaidGross);
            if (addGross <= 0m) continue;
            decimal addNet;
            using (Money.Scope(DecimalsOf(cur)))
                addNet = vat.Count == 0 ? addGross
                    : TaxEngine.ComputeAll(vat.Select(id => M.Tax(id)!).ToList(), o.Side == OrderSide.Sales ? TaxUse.Sale : TaxUse.Purchase, TaxDoc.Invoice, addGross, 1, amountIncludesTax: true).NetAmount;
            picked.Add((l, addNet, addGross, vat));
        }

        if (picked.Count == 0) throw new ArgumentException(L.T("{0} has no prepayment amount left to invoice", o.No));
        var d = PostBill(new BillReq(o.Side == OrderSide.Sales ? "customer" : "vendor", contact.Name, r.Date,
            picked.Select(x => new BillLineReq(acc, x.GrossDoc, x.Vat.Select(id => M.Tax(id)!.Code).ToList(), L.T("{0} line {1} prepayment", o.No, x.Line.LineNo))).ToList(),
            AmountsIncludeTax: true, CurrencyCode: cur, ExternalDocNo: r.ExternalDocNo, Description: L.T("Prepayment invoice {0}", o.No), DocumentDate: o.DocumentDate, CurrencyRate: o.CurrencyRate, Salesperson: o.Salesperson, ShipTo: o.ShipTo, BillTo: o.BillTo));
        d.Origin += L.T("(prepayment {0})", o.No);
        foreach (var x in picked)
        {
            x.Line.PrepaidGross = RoundIn(cur, x.Line.PrepaidGross + x.GrossDoc);
            x.Line.PrepaidTaxIds = x.Vat;
        }
        o.PostedDocs.Add(d.No);
        return d;
    });

    /// After an order invoice: proportionally deduct prepayment for the lines invoiced (BC proportional prepayment deduction),
    /// supporting foreign currencies and deducting any remaining prepayment balance on the final invoice.
    internal void AfterOrderInvoice(TradeOrder o, GlDoc invoice, List<(OrderLine Line, decimal Qty)> picks)
    {
        var cur = o.Currency;
        var deduct = new List<(OrderLine Line, decimal GrossDoc)>();
        foreach (var (line, qty) in picks)
        {
            var left = RoundIn(cur, line.PrepaidGross - line.PrepaidDeducted);
            if (left <= 0) continue;
            var lineGross = GrossOf(o, line, LineAmount(qty, line.Price, line.LineDiscountPct, DecimalsOf(cur)), line.PrepaidTaxIds);
            decimal amount;
            if (line.QtyInvoiced >= line.Qty)
            {
                amount = left;
            }
            else
            {
                var remainingQtyBefore = line.Qty - (line.QtyInvoiced - qty);
                var proportional = remainingQtyBefore > 0 ? RoundIn(cur, left * qty / remainingQtyBefore) : left;
                amount = Math.Min(left, Math.Min(lineGross, proportional));
            }
            if (amount > 0) deduct.Add((line, amount));
        }
        if (deduct.Count == 0) return;
        var acc = M.Code(PrepaymentAccount(o.Side))!;
        var contact = M.ContactById(o.ContactId)!;
        var cm = PostBill(new BillReq(o.Side == OrderSide.Sales ? "customer" : "vendor", contact.Name, invoice.Date,
            deduct.Select(x => new BillLineReq(acc, x.GrossDoc, x.Line.PrepaidTaxIds.Select(id => M.Tax(id)!.Code).ToList(), L.T("{0} line {1}: prepayment deducted proportionally", o.No, x.Line.LineNo))).ToList(),
            "credit", AmountsIncludeTax: true, CurrencyCode: cur, Description: L.T("Deduct prepayment {0} → {1}", o.No, invoice.No),
            DocumentDate: invoice.DocumentDate, CurrencyRate: invoice.EnteredRate, Salesperson: invoice.Salesperson, ShipTo: invoice.ShipTo, BillTo: invoice.BillTo));
        cm.Origin += L.T("(prepayment deducted {0})", o.No);
        foreach (var (line, gross) in deduct) line.PrepaidDeducted = RoundIn(cur, line.PrepaidDeducted + gross);
        o.PostedDocs.Add(cm.No);
        var side = o.Side == OrderSide.Sales ? CvSide.Customer : CvSide.Vendor;
        var target = CvEntries.OfDoc(invoice.Id, invoice.No, side).FirstOrDefault(e => e.Open);
        var mine = CvEntries.OfDoc(cm.Id, cm.No, side).First();
        if (target != null) ApplySet(cm, mine, [new ApplyTarget(target)], cm.Date, NextApplicationNo());
    }

    /// Gross (net + VAT) of an order line amount in order currency, with the specified VAT taxes.
    decimal GrossOf(TradeOrder o, OrderLine line, decimal net, List<int>? vatIds = null)
    {
        var ids = vatIds ?? line.PrepaidTaxIds;
        var vat = ids.Select(id => M.Tax(id)!).ToList();
        if (vat.Count == 0) return net;
        // Order with prices including tax: the line amount is itself the amount including tax.
        if (o.PricesIncludeTax) return RoundIn(o.Currency, net);
        var use = o.Side == OrderSide.Sales ? TaxUse.Sale : TaxUse.Purchase;
        using (Money.Scope(DecimalsOf(o.Currency)))
            return RoundIn(o.Currency, net + TaxEngine.ComputeAll(vat, use, TaxDoc.Invoice, net, 1).Charged);
    }
}
