namespace Ledgerline.Prototypes.GeneralLedger;

// 预付款 (BC: Prepayments). An order with a prepayment % gets a prepayment invoice: the share of each line to the prepayment
// account (customer prepayments = liability, vendor prepayments = asset), VAT on it, receivables / payables for the gross.
// Each later invoice from the order deducts prepayment with a prepayment credit memo applied to that invoice, until used up.

/// 预付款科目 (BC: General Posting Setup, Sales / Purchase Prepayments Account), one pair per book in this prototype.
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
public record PrepaymentInvoiceReq(DateTime Date, string? ExternalDocNo = null);

public partial class GlBook
{
    public PrepaymentSetup SetPrepaymentAccounts(PrepaymentSetupReq r)
    {
        int Acc(string code)
        {
            var id = M.AccByCode(code);
            if (InfoOf(id).Type != AccType.Posting) throw new ArgumentException($"{code} 不是过账科目");
            return id;
        }
        if (r.SalesAccount != null) M.Prepayment.SalesPrepaymentAccountId = Acc(r.SalesAccount);
        if (r.PurchaseAccount != null) M.Prepayment.PurchasePrepaymentAccountId = Acc(r.PurchaseAccount);
        return M.Prepayment;
    }

    int PrepaymentAccount(OrderSide side)
    {
        var id = side == OrderSide.Sales ? M.Prepayment.SalesPrepaymentAccountId : M.Prepayment.PurchasePrepaymentAccountId;
        if (id == 0) throw new ArgumentException($"还没设置{(side == OrderSide.Sales ? "销售" : "采购")}预付款科目");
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

    /// Post the order's prepayment invoice (BC: Post Prepayment Invoice). One per order in this prototype; LCY orders only.
    public GlDoc PostPrepaymentInvoice(string orderNo, PrepaymentInvoiceReq r) => Atomic(() =>
    {
        var o = OrderOps.Order(M, orderNo);
        if (o.Status != OrderStatus.Open) throw new ArgumentException($"{o.No} 已完成");
        if (o.PrepaymentPct <= 0) throw new ArgumentException($"{o.No} 没有预付款百分比");
        if (o.Currency != "") throw new ArgumentException("本原型的预付款只做本位币订单");
        if (o.Lines.Any(l => l.PrepaidGross != 0)) throw new ArgumentException($"{o.No} 已经开过预付款发票");
        if (o.Lines.Any(l => l.QtyInvoiced != 0)) throw new ArgumentException($"{o.No} 已经开过票，不能再开预付款发票");
        var acc = M.Code(PrepaymentAccount(o.Side));
        var contact = M.ContactById(o.ContactId)!;
        var picked = o.Lines.Select(l => (Line: l, Net: Money.Round(l.Qty * l.Price * o.PrepaymentPct / 100), Vat: OrderLineVat(o, l)))
            .Where(x => x.Net > 0).ToList();
        if (picked.Count == 0) throw new ArgumentException($"{o.No} 的预付款金额是 0");
        var d = PostBill(new BillReq(o.Side == OrderSide.Sales ? "customer" : "vendor", contact.Name, r.Date,
            picked.Select(x => new BillLineReq(acc, x.Net, x.Vat.Select(id => M.Tax(id)!.Code).ToList(), $"{o.No} 第 {x.Line.LineNo} 行预付款 {o.PrepaymentPct:0.##}%")).ToList(),
            ExternalDocNo: r.ExternalDocNo, Description: $"预付款发票 {o.No}"));
        d.Origin += $"（预付款 {o.No}）";
        // The bill's G/L lines are in the order of its request lines.
        for (var i = 0; i < picked.Count; i++)
        {
            var gl = d.Lines[i];
            picked[i].Line.PrepaidGross = Math.Abs(gl.Debit - gl.Credit);
            picked[i].Line.PrepaidTaxIds = picked[i].Vat;
        }
        o.PostedDocs.Add(d.No);
        return d;
    });

    /// After an order invoice: deduct prepayment for the lines it invoiced (BC: prepayment deduction on the final invoice),
    /// as a prepayment credit memo applied to the invoice. Each line deducts what is left of its prepayment, up to the gross
    /// this invoice charged for it; the line's last invoice deducts the rest.
    internal void AfterOrderInvoice(TradeOrder o, GlDoc invoice, List<(OrderLine Line, decimal Qty)> picks)
    {
        var deduct = new List<(OrderLine Line, decimal Gross)>();
        foreach (var (line, qty) in picks)
        {
            var left = line.PrepaidGross - line.PrepaidDeducted;
            if (left <= 0) continue;
            var lineGross = GrossOf(o, line, Money.Round(qty * line.Price));
            var amount = line.QtyInvoiced >= line.Qty ? left : Math.Min(left, lineGross);
            if (amount > 0) deduct.Add((line, amount));
        }
        if (deduct.Count == 0) return;
        var acc = M.Code(PrepaymentAccount(o.Side));
        var contact = M.ContactById(o.ContactId)!;
        var cm = PostBill(new BillReq(o.Side == OrderSide.Sales ? "customer" : "vendor", contact.Name, invoice.Date,
            deduct.Select(x => new BillLineReq(acc, x.Gross, x.Line.PrepaidTaxIds.Select(id => M.Tax(id)!.Code).ToList(), $"{o.No} 第 {x.Line.LineNo} 行扣预付款")).ToList(),
            "credit", AmountsIncludeTax: true, Description: $"扣预付款 {o.No} → {invoice.No}"));
        cm.Origin += $"（扣预付款 {o.No}）";
        foreach (var (line, gross) in deduct) line.PrepaidDeducted += gross;
        o.PostedDocs.Add(cm.No);
        var side = o.Side == OrderSide.Sales ? CvSide.Customer : CvSide.Vendor;
        var target = CvEntries.FirstOrDefault(e => e.Side == side && e.DocId == invoice.Id && e.DocNo == invoice.No && e.Open);
        var mine = CvEntries.First(e => e.Side == side && e.DocId == cm.Id && e.DocNo == cm.No);
        if (target != null) ApplySet(cm, mine, [new ApplyTarget(target)], cm.Date, NextApplicationNo());
    }

    /// Gross (net + VAT) of an order line amount, with the VAT the line's prepayment used.
    decimal GrossOf(TradeOrder o, OrderLine line, decimal net)
    {
        var vat = line.PrepaidTaxIds.Select(id => M.Tax(id)!).ToList();
        if (vat.Count == 0) return net;
        var use = o.Side == OrderSide.Sales ? TaxUse.Sale : TaxUse.Purchase;
        return net + TaxEngine.ComputeAll(vat, use, TaxDoc.Invoice, net, 1).Calcs.Sum(c => c.TaxAmount);
    }
}
