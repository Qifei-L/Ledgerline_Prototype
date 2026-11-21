namespace Ledgerline.Prototypes.GeneralLedger;

// 发票折扣 (Invoice Discount, PurchPricing.cs): 计算发票折扣 on purchase documents and the separate discount posting (PostCore).

public partial class GlBook
{
    // ================= 发票折扣 (Invoice Discount) =================

    /// Lines that take part in the invoice discount (BC: Allow Invoice Disc.; the service charge line itself does not).
    static bool InvDiscLine(PurchDraftLine l) => !l.SystemCreated && l.No != "" && l.AllowInvDisc;

    /// 发票折扣基数: the line amounts of the lines that allow invoice discount.
    public decimal InvDiscBase(PurchDraft d) => d.Lines.Where(InvDiscLine).Sum(l => LineAmount(d, l));

    /// Spread an invoice discount amount over the lines by line amount (BC: PurchLine.UpdateInvoiceDiscount / CalcInvDiscToInvoice):
    /// each line its share, rounded, the last line the rest.
    void DistributeInvDisc(PurchDraft d, decimal total)
    {
        var lines = d.Lines.Where(InvDiscLine).Where(l => LineAmount(d, l) != 0).ToList();
        foreach (var l in d.Lines.Where(l => !lines.Contains(l))) l.InvDiscAmount = l.InvDiscInvoiced;
        var baseAmt = lines.Sum(l => LineAmount(d, l));
        if (total != 0 && baseAmt == 0) throw new UiFieldException("invDiscountAmount", "没有可以给发票折扣的行");
        if (Math.Abs(total) > Math.Abs(baseAmt)) throw new UiFieldException("invDiscountAmount", $"发票折扣金额 {total:N2} 不能大于发票折扣基数 {baseAmt:N2}");
        var dec = DecimalsOf(d.Currency);
        decimal left = total;
        for (var i = 0; i < lines.Count; i++)
        {
            var part = i == lines.Count - 1 ? left : Money.Round(total * LineAmount(d, lines[i]) / baseAmt, dec);
            lines[i].InvDiscAmount = part;
            left -= part;
        }
    }

    /// After lines changed (BC: the subform redistributes the invoice discount): % again on the new base, an amount spread again,
    /// or, with 计算发票折扣 in the setup and nothing entered by hand, the vendor's terms again.
    public void RedistributeInvDisc(PurchDraft d)
    {
        // A document that invoiced already keeps its discount (the invoices took their shares).
        if (d.Lines.Any(l => l.QtyInvoiced != 0)) return;
        switch (d.InvDiscCalc)
        {
            case InvDiscCalc.Percent: DistributeInvDisc(d, Money.Round(InvDiscBase(d) * d.InvDiscValue / 100, DecimalsOf(d.Currency))); break;
            case InvDiscCalc.Amount: DistributeInvDisc(d, Math.Min(d.InvDiscValue, InvDiscBase(d))); break;
            default:
                if (Pp.Setup.CalcInvDiscount && d.VendorId != 0) CalcInvDiscount(d);
                break;
        }
    }

    /// 发票折扣金额 entered by hand (BC: Invoice Discount Amount on the document totals): the calculation becomes 金额.
    public void SetInvDiscountAmount(PurchDraft d, decimal amount)
    {
        if (amount < 0) throw new UiFieldException("invDiscountAmount", "发票折扣金额不能是负数");
        if (d.Lines.Any(l => l.QtyInvoiced != 0)) throw new UiFieldException("invDiscountAmount", "单据已经开过票，不能再改发票折扣");
        DistributeInvDisc(d, amount);
        d.InvDiscCalc = amount == 0 ? InvDiscCalc.None : InvDiscCalc.Amount;
        d.InvDiscValue = amount;
    }

    /// The vendor's invoice discount terms for a base amount (BC Vendor Invoice Disc.GetRec): rows of the code in the document's currency
    /// with the highest minimum amount not above the base; with none in the currency, the LCY rows converted at the document date's rate.
    public (decimal Pct, decimal ServiceCharge, VendorInvoiceDisc? Row) VendorInvDiscFor(string code, string currency, decimal baseAmt, DateTime date)
    {
        var rows = Pp.VendorInvoiceDiscs.Where(x => x.Code.Equals(code, StringComparison.OrdinalIgnoreCase)).ToList();
        var cur = rows.Where(x => x.CurrencyCode == currency).ToList();
        if (cur.Count > 0 || currency == "")
        {
            var r = cur.Where(x => x.MinimumAmount <= baseAmt).OrderByDescending(x => x.MinimumAmount).FirstOrDefault();
            return (r?.DiscountPct ?? 0, r?.ServiceCharge ?? 0, r);
        }
        var rate = RateAt(currency, date);
        var dec = DecimalsOf(currency);
        var lcy = rows.Where(x => x.CurrencyCode == "" && Money.Round(x.MinimumAmount / rate, dec) <= baseAmt).OrderByDescending(x => x.MinimumAmount).FirstOrDefault();
        return (lcy?.DiscountPct ?? 0, lcy == null ? 0 : Money.Round(lcy.ServiceCharge / rate, dec), lcy);
    }

    /// 计算发票折扣 (Calculate Invoice Discount, BC codeunit Purch.-Calc.Discount): base = the lines that allow invoice discount; the
    /// pay-to vendor's 发票折扣代码 gives the discount % and service charge; the discount is spread over the lines, the service charge
    /// is a system-created G/L account line (the vendor posting group's 服务费科目). Returns what it did.
    public string CalcInvDiscount(PurchDraft d)
    {
        var vendor = PayToOf(d);
        d.Lines.RemoveAll(l => l.SystemCreated && l.QtyInvoiced == 0);
        var baseAmt = InvDiscBase(d);
        var code = vendor.Vend.InvoiceDiscCode;
        var (pct, svc, row) = code == "" ? (0m, 0m, null) : VendorInvDiscFor(code, d.Currency, baseAmt, PriceDate(d));
        DistributeInvDisc(d, Money.Round(baseAmt * pct / 100, DecimalsOf(d.Currency)));
        d.InvDiscCalc = pct == 0 ? InvDiscCalc.None : InvDiscCalc.Percent;
        d.InvDiscValue = pct;
        if (svc != 0)
        {
            var g = M.VendorGroups.FirstOrDefault(x => x.Code == vendor.VendorGroup) ?? throw new ArgumentException($"{vendor.Name} 没有供应商过账组");
            if (g.ServiceChargeAccId == 0) throw new ArgumentException($"供应商过账组 {g.Code} 没有填服务费科目（BC：Service Charge Acc.），不能加服务费 {svc:N2}");
            var l = NewDraftLine(d);
            l.Type = PurchLineType.GlAccount; l.No = M.Code(g.ServiceChargeAccId)!; l.Description = $"服务费（发票折扣代码 {code}）";
            l.VatProd = d.Lines.FirstOrDefault(x => x.VatProd != "")?.VatProd ?? "";
            l.SystemCreated = true; l.AllowInvDisc = false;
            l.Quantity = 1; l.DirectUnitCost = svc;
            SetQuantity(d, l, 1);
        }
        return code == "" ? $"付款供应商 {vendor.Name} 没有发票折扣代码：发票折扣为 0"
            : row == null ? $"发票折扣代码 {code} 没有适用的条件（基数 {baseAmt:N2}）：发票折扣为 0"
            : $"发票折扣：基数 {baseAmt:N2} × {pct:0.##}% = {d.Lines.Sum(l => l.InvDiscAmount):N2}（发票折扣代码 {code}，最小金额 {row.MinimumAmount:N2}{(row.CurrencyCode == "" ? "" : " " + row.CurrencyCode)}）" + (svc != 0 ? $"；服务费 {svc:N2}" : "");
    }

    /// Before release and posting: with 计算发票折扣 in the setup the discount is worked out again (BC: Purch.-Post / Release check
    /// PurchSetup."Calc. Inv. Discount"), unless the user entered an amount or the document invoiced already.
    public void AutoInvDisc(PurchDraft d)
    {
        if (!Pp.Setup.CalcInvDiscount || d.InvDiscCalc == InvDiscCalc.Amount || d.Lines.Any(l => l.QtyInvoiced != 0) || d.VendorId == 0) return;
        CalcInvDiscount(d);
    }

    /// A draft line posted as several document lines (lots / serials, receipts): the invoice discount spread over them by quantity.
    static void SplitInvDisc(List<GlLine> lines, int from, decimal total, int decimals)
    {
        var parts = lines.Skip(from).Where(x => x.InvDiscAmount != null).ToList();
        if (parts.Count < 2 || total == 0) return;
        var sum = parts.Sum(x => Math.Abs(x.PriceQty));
        decimal left = total;
        for (var i = 0; i < parts.Count; i++)
        {
            var share = i == parts.Count - 1 ? left : sum == 0 ? 0 : Money.Round(total * Math.Abs(parts[i].PriceQty) / sum, decimals);
            parts[i].InvDiscAmount = share; left -= share;
        }
    }

    /// The invoice discount a posting of q (in the line's unit) takes: the line's share, everything left with the last quantity.
    public static decimal InvDiscToPost(PurchDraftLine l, decimal q, int decimals)
    {
        if (l.InvDiscAmount == 0 || l.Quantity == 0) return 0;
        var left = l.InvDiscAmount - l.InvDiscInvoiced;
        return q == l.Quantity - l.QtyInvoiced ? left : Money.Round(l.InvDiscAmount * q / l.Quantity, decimals);
    }

    // ---------- separate discount posting (PostCore) ----------

    /// 折扣过账 (Discount Posting) in 采购和应付设置: with 发票折扣 / 行折扣 / 所有折扣 a purchase invoice (credit memo) line posts its
    /// discount on the general posting setup's 采购发票折扣科目 / 采购行折扣科目, the purchase account taking the amount before it
    /// (BC: Purch. Account gross, Purch. Inv. Disc. Account / Purch. Line Disc. Account credit). The prototype's inventory lines debit
    /// the inventory account directly (no purchase / direct cost applied pair), so the discount is a pair of its own: Dr 采购科目,
    /// Cr 折扣科目 (reversed on a credit memo). G/L account lines keep their discounts in the line amount (the prototype's accounts
    /// have no 一般产品过账组 to find a discount account by).
    void PostPurchDiscounts(GlDoc d, GlLine l, Item item, Contact? contact, bool fcy)
    {
        var mode = Pp.Setup.DiscountPosting;
        if (mode == DiscountPosting.NoDiscounts || l.PrepmtDeduction) return;
        if (l.ItemId == 0 && l.ChargeNo == null) return;
        var sign = d.Kind == GlKind.PurchaseInvoice ? 1 : -1;
        var dec = DecimalsOf(d.Currency);
        var inv = mode is DiscountPosting.InvoiceDiscounts or DiscountPosting.AllDiscounts ? l.InvDiscAmount ?? 0 : 0;
        var line = mode is DiscountPosting.LineDiscounts or DiscountPosting.AllDiscounts && l.DirectUnitCost is decimal duc
            ? Money.Round(Math.Abs(l.PriceQty) * duc, dec) - Money.Round(Math.Abs(l.PriceQty) * l.Price, dec) : 0;
        foreach (var (amtF, isInv) in new[] { (inv, true), (line, false) })
        {
            if (amtF == 0) continue;
            var lcy = fcy ? ToLcy(amtF, d.Rate) : amtF;
            var bus = contact?.GenBus ?? "";
            var row = M.GeneralRow(bus, item.GenProd);
            var acc = isInv ? row.PurchInvDiscAccountId : row.PurchLineDiscAccountId;
            var what = isInv ? "采购发票折扣" : "采购行折扣";
            if (acc == 0) throw new ArgumentException($"一般过账设置 {(bus == "" ? "（空）" : bus)} × {(item.GenProd == "" ? "（空）" : item.GenProd)} 没有填{what}科目（采购和应付设置的折扣过账是「{mode.Text()}」）");
            Gl(d, d.Date, M.Purchase(item, contact), sign * lcy, $"{item.Name} 采购（{what}前）", 0, item.Id, l);
            Gl(d, d.Date, new Cell(acc, $"一般过账设置 {(bus == "" ? "（空）" : bus)} × {item.GenProd} · {what}"), -sign * lcy, $"{item.Name} {what}", 0, item.Id, l);
        }
    }
}
