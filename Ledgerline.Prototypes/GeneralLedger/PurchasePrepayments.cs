namespace Ledgerline.Prototypes.GeneralLedger;

// 预付款 (Prepayments) of a purchase order (PurchaseDocs.cs): the header and line fields, 预付款发票 / 预付款贷项通知单 and their
// deduction when the order is invoiced.

public partial class GlBook
{
    // ---------- 预付款 (Prepayments, orders) ----------

    /// 预付款 % on the header: the lines take it (BC asks; here always), except lines whose prepayment is invoiced already.
    public void SetPrepaymentPct(PurchDraft d, decimal pct)
    {
        if (pct is < 0 or > 100) throw new UiFieldException("prepaymentPercent", "预付款 % 要在 0 ~ 100");
        if (d.Type != PurchDocType.Order && pct != 0) throw new UiFieldException("prepaymentPercent", "只有采购订单有预付款");
        d.PrepaymentPct = pct;
        foreach (var l in d.Lines.Where(l => l.PrepmtAmtInv == 0 && PrepaysLine(l))) l.PrepaymentPct = pct;
    }

    /// Lines that can have a prepayment: item and item charge lines (the prototype's G/L accounts have no 一般产品过账组 to find a
    /// prepayments account by).
    static bool PrepaysLine(PurchDraftLine l) => l.Type != PurchLineType.GlAccount;

    public void SetLinePrepaymentPct(PurchDraft d, PurchDraftLine l, decimal pct)
    {
        if (pct is < 0 or > 100) throw new UiFieldException("prepaymentPercent", "预付款 % 要在 0 ~ 100");
        if (d.Type != PurchDocType.Order && pct != 0) throw new UiFieldException("prepaymentPercent", "只有采购订单有预付款");
        if (!PrepaysLine(l) && pct != 0) throw new UiFieldException("prepaymentPercent", "本原型的总账科目行没有预付款（原型的科目没有一般产品过账组，找不到采购预付款科目）");
        l.PrepaymentPct = pct;
    }

    /// 预付款行金额 (Prepmt. Line Amount, excl. VAT): the line amount × 预付款 %, in the document's currency.
    public decimal PrepmtLineAmount(PurchDraft d, PurchDraftLine l) =>
        l.PrepaymentPct == 0 ? 0 : Money.Round(LineAmount(d, l) * l.PrepaymentPct / 100, DecimalsOf(d.Currency));

    /// BC: a line whose prepayment is invoiced cannot go below it (quantity, cost, discount or prepayment % lowered).
    public void CheckPrepmt(PurchDraft d)
    {
        foreach (var l in d.Lines.Where(l => l.PrepmtAmtInv != 0))
            if (PrepmtLineAmount(d, l) < l.PrepmtAmtInv)
                throw new ArgumentException($"第 {l.LineNo} 行：预付款行金额（不含增值税）{PrepmtLineAmount(d, l):N2} 不能小于已开票预付款金额 {l.PrepmtAmtInv:N2}（BC：Prepmt. Line Amount Excl. VAT cannot be less than Prepmt. Amt. Inv.）");
    }

    /// 待预付 (Pending Prepayment): a released order whose prepayment is not invoiced in full or whose prepayment invoices are not
    /// paid yet (BC sets the status on release and a job queue releases the order when they are paid; here it is worked out).
    public bool PendingPrepayment(PurchDraft d)
    {
        if (d.Type != PurchDocType.Order || d.Status != PurchStatus.Released) return false;
        if (d.Lines.Any(l => PrepmtLineAmount(d, l) > l.PrepmtAmtInv)) return true;
        var docs = Docs.Where(x => x.Posted && x.PrepaymentOrderNo == d.No).Select(x => x.Id).ToHashSet();
        return docs.Count > 0 && CvOf(CvSide.Vendor).Any(e => docs.Contains(e.DocId) && e.Open && e.DocType == CvDocType.Invoice);
    }

    /// 采购预付款科目 and VAT setup of a line: general posting setup (pay-to vendor's business group × the line's product group).
    (int Acc, int Tax) PrepmtAccount(PurchDraftLine l, Contact payTo)
    {
        var prod = l.Type switch
        {
            PurchLineType.Item => GlOps.FindItem(M, l.No).GenProd,
            PurchLineType.ChargeItem => M.Charge(l.No).GenProd,
            _ => throw new ArgumentException($"第 {l.LineNo} 行：本原型的总账科目行没有预付款")
        };
        return (M.PurchPrepayments(payTo.GenBus, prod).Id, M.VatRow(payTo.VatBus, l.VatProd).Id);
    }

    /// 过账预付款发票 / 过账预付款贷项通知单 (Post Prepayment Invoice / Credit Memo), BC codeunit 444: a purchase invoice (credit
    /// memo) to the pay-to vendor with one 采购预付款科目 line per account and VAT group (compressed) or per order line; VAT as any
    /// line's. The invoice bills 预付款行金额 − 已开票; the credit memo credits 已开票 − 已扣除. The order is released.
    public PurchResult PostPrepayment(PurchDraft d, bool creditMemo)
    {
        if (d.Type != PurchDocType.Order) throw new ArgumentException("只有采购订单能过账预付款");
        if (d.Status == PurchStatus.PendingApproval) throw new ArgumentException($"{d.No} 正在等待审批，不能过账");
        if (d.Status == PurchStatus.Open && WorkflowEnabled(d.Type))
            throw new ArgumentException($"采购订单 {d.No} 要先审批通过并发布才能过账预付款：请「发送审批请求」");
        var buy = VendorOf(d);
        var pay = PayToOf(d);
        foreach (var c in new[] { buy, pay }.Distinct())
            if (c.Vend.Blocked == PartyBlocked.All) throw new ArgumentException($"供应商 {c.Name} 已冻结（{c.Vend.Blocked.Text()}）");
        if (!InRange(d.PostingDate))
            throw new UiFieldException("postingDate", $"过账日期 {d.PostingDate:yyyy-MM-dd} 不在允许过账期间 {AllowFrom:yyyy-MM-dd} ~ {AllowTo:yyyy-MM-dd}");
        var field = creditMemo ? "vendorCrMemoNo" : "vendorInvoiceNo";
        var ext = creditMemo ? d.VendorCrMemoNo : d.VendorInvoiceNo;
        if (ext == "") throw new UiFieldException(field, creditMemo ? "请填写供应商贷项通知单编号（预付款贷项通知单也要）" : "请填写供应商发票编号（预付款发票也要；BC：外部单据号必填）");
        var kind = creditMemo ? GlKind.PurchaseCreditMemo : GlKind.PurchaseInvoice;
        var parts = new List<(PurchDraftLine L, decimal Amount, int Acc, int Tax)>();
        foreach (var l in d.Lines)
        {
            var amt = creditMemo ? l.PrepmtAmtInv - l.PrepmtAmtDeducted : PrepmtLineAmount(d, l) - l.PrepmtAmtInv;
            if (amt <= 0) continue;
            var (acc, tax) = PrepmtAccount(l, pay);
            parts.Add((l, amt, acc, tax));
        }
        if (parts.Count == 0)
            throw new ArgumentException(creditMemo ? $"{d.No} 没有可以冲回的预付款（已开票的预付款都已扣除或冲回；BC：There is nothing to post.）"
                : $"{d.No} 没有要开票的预付款：行上的预付款 % 为 0，或预付款已经全部开票（BC：There is nothing to post.）");
        CheckExtDocNo(kind, pay, ext, field);
        d.Status = PurchStatus.Released;
        var g = NewDocFrom(d, kind);
        g.OrderNo = "";
        g.PrepaymentOrderNo = d.No;
        g.ExtDocNo = ext;
        g.PostingDescription = $"{(creditMemo ? "预付款贷项通知单" : "预付款发票")} {d.No}";
        if (!creditMemo)
        {
            g.PaymentTerms = d.PrepmtPaymentTerms ?? d.PaymentTerms;
            g.DueDate = d.PrepaymentDueDate ?? d.DocumentDate;
            if (Terms(g.PaymentTerms) is { DiscountPct: not 0 } t) { g.PmtDiscDate = DateFormula.Calc(t.DiscountDateCalc, d.DocumentDate); g.PmtDiscPct = t.DiscountPct; }
        }
        var compress = d.CompressPrepayment;
        var groups = new List<(GlLine Line, List<(PurchDraftLine L, decimal Amount, int Acc, int Tax)> Parts)>();
        foreach (var grp in parts.GroupBy(x => compress ? (x.Acc, x.Tax, 0) : (x.Acc, x.Tax, x.L.LineNo)))
        {
            var first = grp.First().L;
            g.Lines.Add(new GlLine
            {
                AccountId = grp.Key.Acc, TaxCodeId = grp.Key.Tax, Qty = 1, Price = grp.Sum(x => x.Amount),
                Dept = compress ? null : first.Dept, Project = compress ? null : first.Project,
                Memo = compress ? "" : first.Description,
                // A foreign-currency prepayment credit memo takes back what the prepayment invoices posted in LCY (BC: Prepmt. Amount Inv. (LCY)).
                LcyAmount = creditMemo && d.Currency != "" && grp.All(x => x.L.PrepmtAmtInvLcy != null) ? grp.Sum(x => x.L.PrepmtAmtInvLcy!.Value) : null
            });
            groups.Add((g.Lines[^1], grp.ToList()));
        }
        PostOrThrow(g);
        foreach (var (l, amt, _, _) in parts)
        {
            // Prepmt. Amount Inv. (LCY): kept from the first invoice of a line with nothing open; a credit memo takes it all back.
            if (creditMemo) l.PrepmtAmtInvLcy = l.PrepmtAmtInvLcy == null ? null : 0;
            else if (l.PrepmtAmtInv == l.PrepmtAmtDeducted) l.PrepmtAmtInvLcy ??= 0;
            l.PrepmtAmtInv += creditMemo ? -amt : amt;
        }
        if (!creditMemo)
            foreach (var (line, ps) in groups)
            {
                // The group's LCY (its net amount) split over its order lines by their amounts; the last takes what is left.
                var left = line.NetAmount;
                var total = ps.Sum(x => x.Amount);
                for (var i = 0; i < ps.Count; i++)
                {
                    var share = i == ps.Count - 1 ? left : Money.Round(line.NetAmount * ps[i].Amount / total);
                    left -= share;
                    if (ps[i].L.PrepmtAmtInvLcy != null) ps[i].L.PrepmtAmtInvLcy += share;
                }
            }
        return new($"已过账{(creditMemo ? "预付款贷项通知单" : "预付款发票")} {g.No}（{g.Lines.Count} 行，不含税 {parts.Sum(x => x.Amount):N2}{(d.Currency == "" ? "" : " " + d.Currency)}）", Open(d.Type, d.No));
    }

    /// The vendor's invoice / credit memo no. is used once per pay-to vendor (BC: the external document no. check is by vendor
    /// ledger entry, i.e. the pay-to vendor).
    void CheckExtDocNo(GlKind kind, Contact pay, string ext, string field)
    {
        if (Docs.FirstOrDefault(x => x.Posted && x.Kind == kind && x.ContactId == pay.Id && x.ExtDocNo == ext) is { } dup)
            throw new UiFieldException(field, $"供应商{(kind == GlKind.PurchaseCreditMemo ? "贷项通知单" : "发票")}编号 {ext} 已经用在 {pay.Name} 的 {dup.No} 上（BC 不允许同一（付款）供应商重复）");
    }
}
