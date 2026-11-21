namespace Ledgerline.Prototypes.GeneralLedger;

// 采购和应付: read sources for the unposted purchase documents (drafts, PurchaseDocs.cs) and the posted return shipments.
public static partial class UiData
{
    public static void RegisterPurchDrafts()
    {
        Sources["purchase-drafts"] = PurchaseDrafts;
        Sources["purchase-draft"] = PurchaseDraft;
        Sources["purchase-line-nos"] = PurchaseLineNos;
        Sources["posted-return-shipments"] = PostedReturnShipments;
        Sources["posted-return-shipment"] = PostedReturnShipment;
    }

    // ---------- 未过账采购单据 (drafts) ----------

    /// The draft's totals in its currency, by the same tax engine call posting uses (a line whose VAT setup is missing counts no VAT).
    static (decimal Net, decimal Vat, List<(decimal Amount, decimal Net, decimal Vat)> Lines) DraftTotals(GlBook gl, PurchDraft d)
    {
        var m = gl.M;
        // VAT by the pay-to vendor's VAT business posting group (BC: Bill-to/Pay-to VAT calculation).
        var vendor = m.ContactById(d.PayTo);
        var doc = new GlDoc { Kind = d.Type is PurchDocType.CreditMemo or PurchDocType.ReturnOrder ? GlKind.PurchaseCreditMemo : GlKind.PurchaseInvoice, Currency = d.Currency };
        var keep = Money.Decimals;
        var list = new List<(decimal, decimal, decimal)>();
        decimal net = 0, vat = 0;
        try
        {
            Money.Decimals = gl.DecimalsOf(d.Currency);
            foreach (var l in d.Lines)
            {
                var amount = gl.LineAmount(d, l);
                VatSetup? tax = null;
                if (vendor != null && l.No != "") { try { tax = m.VatRow(vendor.VatBus, l.VatProd); } catch (ArgumentException) { } }
                // 发票折扣 (PurchPricing.cs): VAT and the totals are after the line's invoice discount.
                var calc = GlBook.LineTax(doc, tax, amount - l.InvDiscAmount, qty: l.Quantity * l.QtyPerUom);
                var n = GlBook.NetOf(calc, amount - l.InvDiscAmount);
                list.Add((amount, n, calc?.Charged ?? 0));
                net += n; vat += calc?.Charged ?? 0;
            }
        }
        finally { Money.Decimals = keep; }
        return (net, vat, list);
    }

    /// The draft's amount incl. VAT in its currency (what approval limits are checked against, in LCY).
    public static decimal DraftAmountInclVat(GlBook gl, PurchDraft d) { var (net, vat, _) = DraftTotals(gl, d); return net + vat; }

    static PurchStatus? StatusOf(string? s) => s switch
    {
        null => null, "open" => PurchStatus.Open, "released" => PurchStatus.Released, "pendingApproval" => PurchStatus.PendingApproval,
        _ => (PurchStatus)(-1)   // 待预付 (Pending Prepayment): worked out, see StatusText
    };

    /// 状态 as BC shows it: a released order with prepayment not invoiced or not paid is 待预付 (Pending Prepayment).
    static (string Text, string Key) StatusText(GlBook gl, PurchDraft d) =>
        gl.PendingPrepayment(d) ? ("待预付", "pendingPrepayment") : (d.Status.Text(), d.Status.Key());

    /// Unposted purchase documents of one type (type=quote|blanketOrder|order|invoice|creditMemo|returnOrder), by status, vendor and search.
    static object PurchaseDrafts(GlBook gl, IQueryCollection q)
    {
        var type = PurchText.ParseType(Str(q, "type"));
        var statusKey = Str(q, "status");
        var status = statusKey == "pendingPrepayment" ? null : StatusOf(statusKey);
        var who = Str(q, "vendor") is { } vno ? VendorByNo(gl, vno).Id : (int?)null;
        var m = gl.M;
        var rows = gl.PurchDrafts.Where(d => d.Type == type && (status == null || d.Status == status) && (who == null || d.VendorId == who || d.PayTo == who)
            && (statusKey != "pendingPrepayment" || gl.PendingPrepayment(d))).Select(d =>
        {
            var c = m.ContactById(d.VendorId);
            var pay = m.ContactById(d.PayTo);
            var (net, vat, _) = DraftTotals(gl, d);
            var (stText, stKey) = StatusText(gl, d);
            return R(("no", d.No), ("buyFromVendorNo", c?.Vend.No), ("buyFromVendorName", c?.Name), ("vendorInvoiceNo", d.VendorInvoiceNo),
                ("payToVendorNo", pay?.Vend.No), ("payToName", pay?.Name), ("yourReference", d.YourReference),
                ("vendorCrMemoNo", d.VendorCrMemoNo), ("vendorAuthorizationNo", d.VendorAuthorizationNo), ("vendorOrderNo", d.VendorOrderNo),
                ("orderDate", D(d.OrderDate)), ("postingDate", D(d.PostingDate)), ("documentDate", D(d.DocumentDate)), ("dueDate", D(d.DueDate)),
                ("expectedReceiptDate", D(d.ExpectedReceiptDate)), ("locationCode", d.LocationId == 0 ? null : m.LocName(d.LocationId)),
                ("assignedUserId", d.AssignedUser), ("currencyCode", d.Currency), ("status", stText), ("statusKey", stKey),
                ("quoteNo", d.QuoteNo), ("amount", net), ("amountIncludingVat", net + vat),
                ("isOpen", d.Status == PurchStatus.Open), ("isReleased", d.Status == PurchStatus.Released), ("canPost", d.Status != PurchStatus.PendingApproval),
                ("canSendApproval", d.Status == PurchStatus.Open && gl.WorkflowEnabled(d.Type)), ("canCancelApproval", d.Status == PurchStatus.PendingApproval),
                ("approvalStatus", gl.ApprovalStatusText(d)));
        });
        return List(rows, q, ["no", "buyFromVendorNo", "buyFromVendorName", "payToVendorNo", "payToName", "yourReference", "vendorInvoiceNo", "vendorCrMemoNo", "vendorAuthorizationNo"], "amount", "amountIncludingVat");
    }

    /// One draft: header fields keyed like the document pages, the lines, totals and the flags the actions use (if: isOpen, ...).
    static object PurchaseDraft(GlBook gl, IQueryCollection q) => DraftOut(gl, gl.Draft(Str(q, "no")), Str(q, "user"));

    /// user: the desktop's current user (params.user / the source's user=): the approval buttons' flags depend on it.
    public static Row DraftOut(GlBook gl, PurchDraft d, string? user = null)
    {
        var m = gl.M;
        var c = m.ContactById(d.VendorId);
        var contact = c?.People.FirstOrDefault(p => p.No == c.PrimaryContactNo)?.Name;
        var pay = m.ContactById(d.PayTo);
        var payContact = pay?.People.FirstOrDefault(p => p.No == pay.PrimaryContactNo)?.Name;
        var (net, vat, amounts) = DraftTotals(gl, d);
        var (stText, stKey) = StatusText(gl, d);
        var prepmt = d.Lines.Select(l => gl.PrepmtLineAmount(d, l)).ToList();
        var applies = d.AppliesToDocNo == "" ? null : gl.Doc(d.AppliesToDocNo);
        var open = d.Status == PurchStatus.Open;
        var rec = R(("no", d.No), ("type", d.Type.Text()), ("typeKey", d.Type.Key()),
            ("buyFromVendorNo", c?.Vend.No), ("buyFromVendorName", c?.Name), ("buyFromContact", contact),
            ("orderDate", D(d.OrderDate)), ("documentDate", D(d.DocumentDate)), ("postingDate", D(d.PostingDate)), ("vatDate", D(d.PostingDate)),
            ("dueDate", D(d.DueDate)), ("expectedReceiptDate", D(d.ExpectedReceiptDate)),
            ("vendorInvoiceNo", d.VendorInvoiceNo), ("vendorCrMemoNo", d.VendorCrMemoNo), ("vendorOrderNo", d.VendorOrderNo),
            ("vendorShipmentNo", d.VendorShipmentNo), ("vendorAuthorizationNo", d.VendorAuthorizationNo), ("quoteNo", d.QuoteNo),
            ("assignedUserId", d.AssignedUser), ("status", stText), ("statusKey", stKey), ("sourceDocNo", d.SourceDocNo),
            ("currencyCode", d.Currency), ("pricesIncludingVat", "否"), ("vatBusPostingGroup", pay?.VatBus),
            ("genBusPostingGroup", pay?.GenBus), ("vendorPostingGroup", pay?.VendorGroup),
            ("yourReference", d.YourReference), ("postingDescription", d.PostingDescription),
            ("paymentTermsCode", d.PaymentTerms), ("shortcutDimension1Code", d.Dept), ("shortcutDimension2Code", d.Project),
            ("locationCode", d.LocationId == 0 ? null : m.LocName(d.LocationId)),
            ("payToOption", d.PayTo == d.VendorId ? "默认（供应商）" : "另一家供应商"), ("payToVendorNo", pay?.Vend.No),
            ("payToName", pay?.Name), ("payToAddress", pay?.Address), ("payToCity", pay?.City), ("payToContact", payContact),
            // 预付款 (orders)
            ("prepaymentPercent", d.Type == PurchDocType.Order ? d.PrepaymentPct : null),
            ("compressPrepayment", d.Type == PurchDocType.Order ? YesNoText(d.CompressPrepayment) : null),
            ("prepmtPaymentTermsCode", d.Type == PurchDocType.Order ? d.PrepmtPaymentTerms ?? d.PaymentTerms : null),
            ("prepaymentDueDate", d.Type == PurchDocType.Order ? D(d.PrepaymentDueDate) : null),
            ("prepmtLineAmount", d.Type == PurchDocType.Order ? prepmt.Sum() : null),
            ("prepmtAmtInv", d.Type == PurchDocType.Order ? d.Lines.Sum(l => l.PrepmtAmtInv) : null),
            ("prepmtAmtDeducted", d.Type == PurchDocType.Order ? d.Lines.Sum(l => l.PrepmtAmtDeducted) : null),
            ("canPostPrepmtInvoice", d.Type == PurchDocType.Order && d.Status != PurchStatus.PendingApproval && d.Lines.Select((l, i) => prepmt[i] > l.PrepmtAmtInv).Any(x => x)),
            ("canPostPrepmtCrMemo", d.Type == PurchDocType.Order && d.Status != PurchStatus.PendingApproval && d.Lines.Any(l => l.PrepmtAmtInv > l.PrepmtAmtDeducted)),
            ("shipToOption", "默认（公司地址）"),
            ("appliesToDocType", applies == null ? null : "发票"), ("appliesToDocNo", d.AppliesToDocNo == "" ? null : d.AppliesToDocNo),
            ("subtotalExclVat", net + d.Lines.Sum(l => l.InvDiscAmount)), ("invDiscountAmount", d.Lines.Sum(l => l.InvDiscAmount)),
            ("invDiscountPercent", d.InvDiscCalc == InvDiscCalc.Percent ? d.InvDiscValue
                : net + d.Lines.Sum(l => l.InvDiscAmount) is var sub && sub != 0 ? Math.Round(d.Lines.Sum(l => l.InvDiscAmount) / sub * 100, 2, MidpointRounding.AwayFromZero) : 0m),
            ("totalExclVat", net), ("totalVat", vat), ("totalInclVat", net + vat),
            // flags for the buttons ("if") and the editable fields
            ("isOpen", open), ("isReleased", d.Status == PurchStatus.Released), ("canPost", d.Status != PurchStatus.PendingApproval),
            ("hasLines", d.Lines.Count > 0), ("invDiscountCalculation", d.InvDiscCalc switch { InvDiscCalc.Percent => "%", InvDiscCalc.Amount => "金额", _ => "无" }),
            // 审批 (Approvals.cs): status line, and what the current user may do
            ("approvalStatus", gl.ApprovalStatusText(d)),
            ("workflowEnabled", gl.WorkflowEnabled(d.Type)),
            ("canSendApproval", open && gl.WorkflowEnabled(d.Type)),
            ("canCancelApproval", d.Status == PurchStatus.PendingApproval && (user == null || gl.CurrentRequest(d).FirstOrDefault()?.SenderId.Equals(user, StringComparison.OrdinalIgnoreCase) != false)),
            ("canApprove", d.Status == PurchStatus.PendingApproval && gl.OpenEntryFor(d, user) != null),
            ("approvalSender", gl.CurrentRequest(d).FirstOrDefault()?.SenderId),
            ("currentApprover", gl.CurrentRequest(d).FirstOrDefault(e => e.Status == ApprovalStatus.Open)?.ApproverId),
            // 供应商详细信息 / 供应商统计 FactBoxes: the buy-from vendor's card.
            ("vendorNo", c?.Vend.No), ("name", c?.Name), ("phoneNo", c?.Phone), ("email", c?.Email), ("contact", contact),
            ("vendorDetailNo", c?.Vend.No), ("vendorDetailName", c?.Name), ("vendorDetailAddress", c == null ? null : string.Join(" ", new[] { c.Address, c.Address2 }.Where(x => x != ""))),
            ("vendorDetailCity", c == null ? null : string.Join(" ", new[] { c.PostCode, c.City }.Where(x => x != ""))), ("vendorDetailCountry", c?.Country),
            ("vendorDetailPhone", c?.Phone), ("vendorDetailEmail", c?.Email), ("vendorDetailContact", contact),
            ("balanceLcy", c == null ? null : -gl.Stats(CvSide.Vendor, c.Id, gl.WorkDate).Balance));
        if (d.Type == PurchDocType.Order && gl.Terms(d.PrepmtPaymentTerms ?? d.PaymentTerms) is { DiscountPct: not 0 } pt)
        {
            rec["prepmtPaymentDiscountPercent"] = pt.DiscountPct;
            rec["prepmtPmtDiscountDate"] = D(DateFormula.Calc(pt.DiscountDateCalc, d.DocumentDate));
        }
        if (gl.Terms(d.PaymentTerms) is { DiscountPct: not 0 } t)
        {
            rec["paymentDiscountPercent"] = t.DiscountPct;
            rec["pmtDiscountDate"] = D(DateFormula.Calc(t.DiscountDateCalc, d.DocumentDate));
        }
        var lines = d.Lines.Select((l, i) =>
        {
            var item = l.Type == PurchLineType.Item && l.No != "" ? m.ItemByName(l.No) ?? m.Items.FirstOrDefault(x => x.No == l.No) : null;
            var charge = l.Type == PurchLineType.ChargeItem;
            var r = R(("lineNo", l.LineNo), ("type", l.Type.Text()), ("typeKey", l.Type.Key()), ("no", l.No), ("description", l.Description),
                ("locationCode", l.Type == PurchLineType.Item && GlBook.LineLoc(d, l) is var loc && loc != 0 ? m.LocName(loc) : null),
                ("currencyCode", d.Currency == "" ? null : d.Currency),
                ("quantity", l.Quantity), ("unitOfMeasureCode", item == null ? null : l.Uom != "" ? l.Uom : item.Unit),
                ("qtyPerUnitOfMeasure", item == null ? null : l.QtyPerUom), ("quantityBase", item == null ? null : Uom.Base(l.Quantity, l.QtyPerUom)),
                ("directUnitCost", l.DirectUnitCost), ("lineDiscountPercent", l.LineDiscountPct),
                ("lineAmount", amounts[i].Amount), ("vatProdPostingGroup", l.VatProd), ("vatAmount", amounts[i].Vat),
                ("expectedReceiptDate", D(l.ExpectedReceiptDate)), ("shortcutDimension1Code", l.Dept), ("shortcutDimension2Code", l.Project),
                ("applToItemEntry", l.ApplToItemEntry == 0 ? null : l.ApplToItemEntry),
                ("blanketOrderNo", l.BlanketOrderNo == "" ? null : l.BlanketOrderNo), ("blanketOrderLineNo", l.BlanketOrderLineNo == 0 ? null : l.BlanketOrderLineNo),
                ("assignTo", charge ? l.AssignTo : null), ("assignMethod", charge ? l.AssignMethod : null),
                ("qtyToAssign", charge ? (d.Type is PurchDocType.Invoice or PurchDocType.CreditMemo ? l.Quantity : l.QtyToInvoice) : null),
                ("qtyAssigned", charge ? l.QtyInvoiced : null), ("isOpen", open),
                // 库位 (Warehouse.cs) and what demand has reserved of an order line (Reservations.cs).
                ("binCode", l.BinCode),
                // 预付款 (orders): %, 预付款行金额, 已开票 / 已扣除
                ("prepaymentPercent", d.Type == PurchDocType.Order ? l.PrepaymentPct : null),
                ("prepmtLineAmount", d.Type == PurchDocType.Order ? prepmt[i] : null),
                ("prepmtAmtInv", d.Type == PurchDocType.Order ? l.PrepmtAmtInv : null),
                ("prepmtAmtDeducted", d.Type == PurchDocType.Order ? l.PrepmtAmtDeducted : null),
                ("reservedQuantity", d.Type == PurchDocType.Order && l.Type == PurchLineType.Item ? gl.ReservedOnPurchLine(d.No, l.LineNo) : null),
                // 变体, 商品参考, 发票折扣 (PurchPricing.cs)
                ("variantCode", l.VariantCode), ("itemReferenceNo", l.ItemRefNo), ("vendorItemNo", l.VendorItemNo),
                ("invDiscountAmount", l.InvDiscAmount), ("allowInvoiceDisc", YesNoText(l.AllowInvDisc != false)), ("documentNo", d.No));
            switch (d.Type)
            {
                case PurchDocType.BlanketOrder:
                    r["qtyToReceive"] = l.QtyToReceive; r["quantityReceived"] = l.QtyReceived; r["quantityInvoiced"] = l.QtyInvoiced;
                    r["qtyOnOrders"] = gl.QtyOnOrders(d, l);
                    break;
                case PurchDocType.Order:
                    r["qtyToReceive"] = l.QtyToReceive; r["quantityReceived"] = l.QtyReceived; r["qtyToInvoice"] = l.QtyToInvoice; r["quantityInvoiced"] = l.QtyInvoiced;
                    break;
                case PurchDocType.ReturnOrder:
                    r["returnQtyToShip"] = l.ReturnQtyToShip; r["returnQtyShipped"] = l.ReturnQtyShipped; r["qtyToInvoice"] = l.QtyToInvoice; r["quantityInvoiced"] = l.QtyInvoiced;
                    break;
            }
            return r;
        }).ToList();
        // 商品追踪行, 获取收货行, 核销分录 (UiWritePurchTracking.cs)
        DraftTrackingFields(gl, d, rec, lines);
        ApprovalBoxFields(gl, d, rec);
        return R(("record", rec), ("lines", lines), ("rows", lines));
    }

    /// The 审批 FactBox of a draft, in short values that fit it: 状态 (待审批 / 已批准 / 已拒绝 / 已取消 / 未发送), the step, who sent it,
    /// who it waits for; after a rejection who rejected it, when, and the comment (BC: Approval FactBox, Approval Entries' Comments).
    static void ApprovalBoxFields(GlBook gl, PurchDraft d, Row rec)
    {
        var req = gl.CurrentRequest(d);
        var open = req.FirstOrDefault(e => e.Status == ApprovalStatus.Open);
        var rejected = req.FirstOrDefault(e => e.Status == ApprovalStatus.Rejected);
        var steps = req.Count(e => e.Status != ApprovalStatus.Delegated);
        var done = req.Count(e => e.Status == ApprovalStatus.Approved);
        rec["approvalState"] = req.Count == 0 ? (gl.WorkflowEnabled(d.Type) ? "未发送" : "未启用工作流")
            : open != null ? "待审批" : rejected != null ? "已拒绝"
            : req.All(e => e.Status is ApprovalStatus.Approved or ApprovalStatus.Delegated) ? "已批准" : "已取消";
        rec["approvalStep"] = open != null ? $"{done + 1} / {steps}" : null;
        var acted = rejected ?? (open == null && req.Count > 0 ? req.OrderByDescending(e => e.LastModifiedAt).First() : null);
        rec["approvalActedBy"] = acted?.LastModifiedBy;
        rec["approvalActedAt"] = acted?.LastModifiedAt.ToString("yyyy-MM-dd HH:mm");
        var ids = req.Select(e => e.EntryNo).ToHashSet();
        var comment = gl.Appr.Comments.Where(x => x.DocType == d.Type && x.DocNo == d.No && ids.Contains(x.EntryNo) && (acted == null || x.UserId.Equals(acted.LastModifiedBy, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(x => x.At).LastOrDefault();
        rec["approvalComment"] = rejected == null ? null : comment?.Comment;
        rec["approvalRejected"] = rejected != null;
    }

    /// What a line's 编号 can be, by its type (type=item|glAccount|chargeItem; also the type's text): the lookup of the lines' no. column.
    static object PurchaseLineNos(GlBook gl, IQueryCollection q)
    {
        var m = gl.M;
        IEnumerable<Row> rows = PurchText.ParseLineType(Str(q, "type")) switch
        {
            PurchLineType.Item => m.Items.Where(i => !i.Blocked && !i.PurchaseBlocked).OrderBy(i => i.No, StringComparer.Ordinal).Select(i => R(("no", i.No), ("name", i.Name), ("label", $"{i.No} {i.Name}"))),
            PurchLineType.GlAccount => gl.Chart().Where(x => x.Info.Type == AccType.Posting).Select(x => R(("no", x.Acc.Code), ("name", x.Acc.Name), ("label", $"{x.Acc.Code} {x.Acc.Name}"))),
            _ => m.ItemCharges.Select(c => R(("no", c.No), ("name", c.Description), ("label", $"{c.No} {c.Description}")))
        };
        return List(rows, q, ["no", "name"]);
    }

    // ---------- 已过账退货发货 (Posted Return Shipments) ----------

    static object PostedReturnShipments(GlBook gl, IQueryCollection q)
    {
        var who = Str(q, "vendor") is { } no ? VendorByNo(gl, no).Id : (int?)null;
        DateTime? from = Date(q, "from"), to = Date(q, "to");
        var m = gl.M;
        var rows = gl.Docs.Where(d => d.Posted && d.Kind == GlKind.ReturnShipment && (who == null || d.ContactId == who || d.BuyFrom == who) && (from == null || d.Date >= from) && (to == null || d.Date <= to))
            .OrderBy(d => d.Id).Select(d =>
            {
                var c = m.ContactById(d.BuyFrom);
                return R(("no", d.No), ("buyFromVendorNo", c?.Vend.No), ("buyFromVendorName", c?.Name), ("returnOrderNo", d.OrderNo), ("currencyCode", d.Currency),
                    ("locationCode", d.LocationId == 0 ? null : m.LocName(d.LocationId)), ("postingDate", D(d.Date)), ("documentDate", D(d.Date)),
                    ("vendorAuthorizationNo", d.ExtDocNo), ("noPrinted", 0));
            });
        return List(rows, q, ["no", "buyFromVendorNo", "buyFromVendorName", "returnOrderNo", "vendorAuthorizationNo"]);
    }

    /// One posted return shipment: the generic posted document with BC's field names, and per line what is still not credited.
    static object PostedReturnShipment(GlBook gl, IQueryCollection q)
    {
        var d = gl.Doc(Str(q, "no") ?? "") is { Posted: true, Kind: GlKind.ReturnShipment } x ? x : throw new ArgumentException($"找不到已过账退货发货：{Str(q, "no")}");
        var doc = (Row)Document(gl, q);
        var rec = (Row)doc["record"]!;
        var lines = (List<Row>)doc["lines"]!;
        var m = gl.M;
        var c = m.ContactById(d.BuyFrom);
        var contact = c?.People.FirstOrDefault(p => p.No == c.PrimaryContactNo)?.Name;
        var pay = m.ContactById(d.ContactId);
        var payContact = pay?.People.FirstOrDefault(p => p.No == pay.PrimaryContactNo)?.Name;
        foreach (var (k, v) in new (string, object?)[]
        {
            ("buyFromVendorNo", c?.Vend.No), ("buyFromVendorName", c?.Name), ("buyFromAddress", c?.Address), ("buyFromCity", c?.City), ("buyFromContact", contact),
            ("postingDate", D(d.Date)), ("documentDate", D(d.Date)), ("returnOrderNo", d.OrderNo), ("vendorAuthorizationNo", d.ExtDocNo), ("noPrinted", 0),
            ("payToVendorNo", pay?.Vend.No), ("payToName", pay?.Name), ("payToAddress", pay?.Address), ("payToCity", pay?.City), ("payToContact", payContact),
            ("shortcutDim1", d.Dept), ("shortcutDim2", d.Project), ("locationCode", d.LocationId == 0 ? null : m.LocName(d.LocationId))
        }) rec[k] = v;
        var invoiced = gl.InvoicedQtys();
        for (var i = 0; i < lines.Count && i < d.Lines.Count; i++)
        {
            var l = lines[i]; var dl = d.Lines[i];
            var inv = Uom.FromBase(-invoiced.GetValueOrDefault(dl.IleNo), dl.QtyPerUom ?? 1);
            l["quantity"] = dl.PriceQty; l["unitOfMeasureCode"] = l["unit"]; l["locationCode"] = l["location"];
            l["quantityInvoiced"] = inv; l["returnQtyShippedNotInvd"] = dl.PriceQty - inv; l["correction"] = YesNoText(d.Correction);
            l["shortcutDim1"] = l["dept"]; l["shortcutDim2"] = l["project"]; l["applToItemEntry"] = dl.ApplToIleNo == 0 ? null : dl.ApplToIleNo;
        }
        return doc;
    }
}
