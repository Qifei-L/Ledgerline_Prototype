using Ledgerline.Prototypes.Components.Shared;

namespace Ledgerline.Prototypes.GeneralLedger;

// 采购和应付 (Purchasing / Payables), phase 1 of docs/ui-skeleton.md §6: read-only sources for the vendor card, the posted
// purchase receipts / invoices / credit memos, the detailed vendor ledger entries and the payment / purchase journals.
// Every source reads the book as it is; nothing is posted or changed. Fields the book does not keep are left out of the
// rows (the page descriptions show them empty with the hint 「原型未实现」).
public static partial class UiData
{
    static string YesNoText(bool b) => b ? "是" : "否";

    // ---------- 供应商卡片 (Vendor Card) ----------

    /// Everything the vendor card shows. Balances use the sign of BC's Vendor table (its FlowFields are the negated sums
    /// of the detailed entries): positive = we owe the vendor. Overdue counts open invoices only, as the vendor list does.
    static object VendorRecord(GlBook gl, IQueryCollection q)
    {
        var c = VendorByNo(gl, Str(q, "no"));
        var m = gl.M; var v = c.Vend; var asOf = gl.WorkDate;
        var st = gl.Stats(CvSide.Vendor, c.Id, asOf);
        var person = m.Salespeople.FirstOrDefault(p => p.Code == v.PersonCode);
        var method = m.PaymentMethods.FirstOrDefault(p => p.Code == v.PaymentMethod);
        var payTo = v.BillPayToNo == "" ? null : m.Contacts.FirstOrDefault(x => x.IsVendor && x.Vend.No == v.BillPayToNo);
        var overdue = gl.Aging(CvSide.Vendor, asOf).FirstOrDefault(r => r.Contact.Id == c.Id)?.Items
            .Where(i => i.Entry.DocType == CvDocType.Invoice && i.RemainingLcy < 0 && i.Entry.DueDate < asOf).Sum(i => i.RemainingLcy) ?? 0;
        var rcdNotInvd = gl.ReceivedNotInvoiced(asOf).Where(r => r.Doc.ContactId == c.Id).Sum(r => r.ExpectedOpen);
        var docs = gl.Docs.Where(d => d.Posted && d.ContactId == c.Id).ToList();
        // 采购额 (Purchases (LCY)), like BC's Vendor Ledger Entry "Purchase (LCY)": this year's invoices less credit memos, from purchase
        // documents and purchase journals alike, excluding the VAT their posting wrote (deductible or not).
        var year = new DateTime(asOf.Year, 1, 1);
        var vatByTx = gl.VatEntries.Where(x => x.Type == VatEntryType.Purchase).GroupBy(x => x.TransactionNo).ToDictionary(g => g.Key, g => g.Sum(x => x.Amount + x.NonDeductible));
        var purchases = gl.CvOf(CvSide.Vendor).Where(e => e.ContactId == c.Id && e.DocType is CvDocType.Invoice or CvDocType.CreditMemo && e.Date >= year && e.Date <= asOf)
            .Sum(e => -e.AmountLcy - vatByTx.GetValueOrDefault(e.TransactionNo));
        var rec = R(
            ("no", v.No), ("name", c.Name), ("balanceLcy", -st.Balance), ("balanceDueLcy", -overdue),
            ("blocked", v.Blocked == PartyBlocked.None ? "" : v.Blocked.Text()), ("privacyBlocked", YesNoText(c.PrivacyBlocked)),
            ("lastDateModified", D(c.LastModified)), ("purchaserCode", person == null ? v.PersonCode : CodeName(person.Code, person.Name)),
            ("responsibilityCenter", Lk(m.ResponsibilityCenters, v.ResponsibilityCenter)),
            // 地址和联系人
            ("address", c.Address), ("address2", c.Address2), ("countryRegionCode", Lk(m.Countries, c.Country)), ("city", c.City), ("postCode", c.PostCode),
            ("phoneNo", c.Phone), ("mobilePhoneNo", c.Mobile), ("email", c.Email), ("homePage", c.HomePage), ("languageCode", Lk(m.Languages, c.Language)),
            ("primaryContactNo", c.PrimaryContactNo), ("contact", c.People.FirstOrDefault(p => p.No == c.PrimaryContactNo)?.Name),
            // 开票
            ("vatRegistrationNo", c.VatRegNo), ("gln", c.Gln),
            ("payToVendorNo", payTo == null ? v.BillPayToNo : CodeName(v.BillPayToNo, payTo.Name)), ("payToNo", payTo == null ? null : v.BillPayToNo),
            ("invoiceDiscCode", v.InvoiceDiscCode), ("pricesIncludingVat", YesNoText(v.PricesIncludingVat)),
            ("genBusPostingGroup", c.GenBus), ("vatBusPostingGroup", c.VatBus), ("vendorPostingGroup", c.VendorGroup),
            // 付款
            ("currencyCode", c.Currency), ("prepaymentPercent", v.PrepaymentPct), ("applicationMethod", c.ApplyToOldest ? "核销到最早" : "手动"),
            ("partnerType", v.PartnerType.Text()),
            ("paymentTermsCode", CodeName(c.PaymentTerms, m.PaymentTermsList.FirstOrDefault(t => t.Code == c.PaymentTerms)?.Description)),
            ("paymentMethodCode", CodeName(v.PaymentMethod, method?.Description)), ("priority", v.Priority == 0 ? null : v.Priority),
            ("cashFlowPaymentTermsCode", v.CashFlowPaymentTerms), ("blockPaymentTolerance", YesNoText(v.BlockPaymentTolerance)),
            ("preferredBankAccountCode", v.PreferredBankAccount), ("creditorNo", v.CreditorNo),
            // 收货
            ("locationCode", v.LocationCode), ("shipmentMethodCode", Lk(m.ShipmentMethods, v.ShipmentMethod)), ("leadTimeCalculation", v.LeadTime),
            ("baseCalendarCode", v.BaseCalendar),
            // 供应商统计 FactBox (LCY, as of the work date)
            ("asOf", D(asOf)), ("amtRcdNotInvdLcy", rcdNotInvd), ("totalLcy", -st.Balance + rcdNotInvd), ("overdueAmountsLcy", -overdue),
            ("purchasesLcy", purchases), ("lastPaymentDate", st.LastPayment == null ? "" : D(st.LastPayment.Value)),
            ("lastPaymentAmountLcy", st.LastPayment == null ? null : st.LastPaymentAmount), ("paymentsThisYearLcy", st.PaidThisYear),
            ("openInvoices", st.OpenInvoices), ("overdueInvoices", st.OverdueInvoices),
            // 购货供应商历史 FactBox: posted documents only (the book keeps no unposted purchase documents yet)
            ("pstdReceipts", docs.Count(d => d.Kind == GlKind.PurchaseReceipt)), ("pstdInvoices", docs.Count(d => d.Kind == GlKind.PurchaseInvoice)),
            ("pstdCreditMemos", docs.Count(d => d.Kind == GlKind.PurchaseCreditMemo)),
            ("ledgerEntries", gl.CvOf(CvSide.Vendor).Count(e => e.ContactId == c.Id)),
            ("detailedEntries", gl.DtlEntries.Count(x => x.Side == CvSide.Vendor && x.ContactId == c.Id)));
        return R(("record", rec));
    }

    /// A trade document's totals in its own currency, by the same tax engine call posting used (see ItemLines).
    static (decimal Net, decimal Vat) DocTotals(GlBook gl, GlDoc d)
    {
        var rec = new Row();
        ItemLines(gl, d, rec, true, false);
        return ((decimal)rec["totalExclVat"]!, (decimal)rec["totalVat"]!);
    }

    // ---------- 已过账采购收货 / 发票 / 贷项通知单 ----------

    static GlKind PurchaseKind(IQueryCollection q) => Str(q, "kind") switch
    {
        "receipt" => GlKind.PurchaseReceipt, "invoice" => GlKind.PurchaseInvoice, "creditMemo" => GlKind.PurchaseCreditMemo,
        var x => throw new ArgumentException($"单据种类看不懂：{x}（receipt / invoice / creditMemo）")
    };

    /// The page that shows a posted purchase document BC's way.
    static string? PurchaseDocPage(GlDoc? d) => d?.Kind switch
    {
        GlKind.PurchaseReceipt => "ap.posted-receipt", GlKind.PurchaseInvoice => "ap.posted-invoice", GlKind.PurchaseCreditMemo => "ap.posted-credit-memo", _ => null
    };

    /// The vendor ledger entry a posted invoice / credit memo wrote (none for a receipt).
    static Dictionary<int, CvEntry> VendorEntryByDoc(GlBook gl) =>
        gl.CvOf(CvSide.Vendor).Where(e => e.DocId != 0 && e.ReversalOfNo == 0).GroupBy(e => e.DocId).ToDictionary(g => g.Key, g => g.First());

    /// Posted purchase receipts, invoices or credit memos (kind=receipt|invoice|creditMemo), filtered by vendor, posting date and search.
    /// Amounts are in the document's currency and positive, as BC's posted document lists show them.
    static object PostedPurchaseDocs(GlBook gl, IQueryCollection q)
    {
        var kind = PurchaseKind(q);
        var who = Str(q, "vendor") is { } no ? VendorByNo(gl, no).Id : (int?)null;
        DateTime? from = Date(q, "from"), to = Date(q, "to");
        var cv = VendorEntryByDoc(gl);
        var m = gl.M;
        var rows = gl.Docs.Where(d => d.Posted && d.Kind == kind && (who == null || d.ContactId == who || d.BuyFrom == who) && (from == null || d.Date >= from) && (to == null || d.Date <= to))
            .OrderBy(d => d.Id).Select(d =>
            {
                // Buy-from: who the goods came from; pay-to (the document's contact): whose ledger entry it is.
                var c = m.ContactById(d.BuyFrom);
                var pay = m.ContactById(d.ContactId);
                var r = R(("no", d.No), ("buyFromVendorNo", c?.Vend.No), ("buyFromVendorName", c?.Name), ("postingDate", D(d.Date)), ("documentDate", D(d.Date)),
                    ("payToVendorNo", pay?.Vend.No), ("payToName", pay?.Name), ("yourReference", d.YourReference),
                    ("currencyCode", d.Currency), ("locationCode", d.LocationId == 0 ? null : m.LocName(d.LocationId)), ("extDocNo", d.ExtDocNo));
                r["orderNo"] = d.OrderNo == "" ? null : d.OrderNo;
                if (kind == GlKind.PurchaseReceipt) { r["vendorShipmentNo"] = d.ExtDocNo; return r; }
                var (net, vat) = DocTotals(gl, d);
                var e = cv.GetValueOrDefault(d.Id);
                // A vendor invoice's ledger entry is negative and a credit memo's positive: shown positive.
                var sign = kind == GlKind.PurchaseInvoice ? -1 : 1;
                var corrected = gl.CorrectedBy(d);
                r[kind == GlKind.PurchaseInvoice ? "vendorInvoiceNo" : "vendorCrMemoNo"] = d.ExtDocNo;
                r["dueDate"] = D(d.DueDate);
                r["amount"] = net; r["amountIncludingVat"] = net + vat;
                r["remainingAmount"] = e == null ? null : sign * e.Remaining;
                r["paid"] = e == null ? null : YesNoText(e.Remaining == 0);
                r["closed"] = e == null ? null : YesNoText(!e.Open);
                r["cancelled"] = YesNoText(corrected != null); r["corrective"] = YesNoText(d.AppliesToDocId != 0);
                r["prepayment"] = YesNoText(d.PrepaymentOrderNo != null); r["prepaymentOrderNo"] = d.PrepaymentOrderNo;
                r["amountLcy"] = Money.Round(net * d.Rate); r["amountIncludingVatLcy"] = Money.Round((net + vat) * d.Rate);
                r["remainingLcy"] = e == null ? null : sign * e.RemainingLcy;
                return r;
            });
        return List(rows, q, ["no", "buyFromVendorNo", "buyFromVendorName", "payToVendorNo", "payToName", "extDocNo", "yourReference", "prepaymentOrderNo"], "amountLcy", "amountIncludingVatLcy", "remainingLcy");
    }

    /// One posted purchase document (kind=receipt|invoice|creditMemo): the generic posted document (Document) with BC's field names
    /// of Posted Purchase Receipt / Invoice / Credit Memo added. Pay-to is the document's contact (its ledger entry), buy-from the
    /// vendor the goods came from (the same unless the draft had another pay-to vendor); addresses and contacts are the vendor cards'
    /// as they are now (the book keeps no copy on the document).
    static object PostedPurchaseDoc(GlBook gl, IQueryCollection q)
    {
        var kind = PurchaseKind(q);
        var d = gl.Doc(Str(q, "no") ?? "") is { Posted: true } x && x.Kind == kind ? x : throw new ArgumentException($"找不到已过账的{kind.Text()}：{Str(q, "no")}");
        var doc = (Row)Document(gl, q);
        var rec = (Row)doc["record"]!;
        var lines = (List<Row>)doc["lines"]!;
        var m = gl.M;
        var c = m.ContactById(d.BuyFrom);
        var contact = c?.People.FirstOrDefault(p => p.No == c.PrimaryContactNo)?.Name;
        var pay = m.ContactById(d.ContactId);
        var payContact = pay?.People.FirstOrDefault(p => p.No == pay.PrimaryContactNo)?.Name;
        var e = VendorEntryByDoc(gl).GetValueOrDefault(d.Id);
        var corrected = gl.CorrectedBy(d);
        var corrects = d.AppliesToDocId == 0 ? null : gl.Doc(d.AppliesToDocId);
        void Set(params (string Key, object? Value)[] kv) { foreach (var (k, v) in kv) rec[k] = v; }
        Set(("buyFromVendorNo", c?.Vend.No), ("buyFromVendorName", c?.Name), ("buyFromAddress", c?.Address), ("buyFromCity", c?.City), ("buyFromContact", contact),
            ("postingDate", D(d.Date)), ("documentDate", D(d.Date)), ("vatReportingDate", D(d.VatDate ?? d.Date)),
            ("payToVendorNo", pay?.Vend.No), ("payToName", pay?.Name), ("payToAddress", pay?.Address), ("payToCity", pay?.City), ("payToContact", payContact),
            ("vendorNo", c?.Vend.No), ("vendorName", c?.Name), ("phone", c?.Phone), ("email", c?.Email), ("contact", contact),
            ("yourReference", d.YourReference), ("postingDescription", e?.Description ?? d.PostingDescription),
            ("prepaymentInvoice", YesNoText(d.PrepaymentOrderNo != null)), ("prepaymentOrderNo", d.PrepaymentOrderNo), ("orderNo", d.OrderNo == "" ? null : d.OrderNo),
            ("currencyCode", d.Currency), ("locationCode", d.LocationId == 0 ? null : m.LocName(d.LocationId)),
            ("shortcutDim1", d.Dept), ("shortcutDim2", d.Project),
            ("cancelled", YesNoText(corrected != null)), ("corrective", YesNoText(corrects != null)),
            ("correctedByNo", corrected?.No), ("correctedByPage", PurchaseDocPage(corrected)), ("correctsNo", corrects?.No), ("correctsPage", PurchaseDocPage(corrects)));
        switch (kind)
        {
            case GlKind.PurchaseReceipt:
                Set(("vendorShipmentNo", d.ExtDocNo));
                break;
            case GlKind.PurchaseInvoice:
                Set(("vendorInvoiceNo", d.ExtDocNo), ("paymentTermsCode", CodeName(d.PaymentTerms, m.PaymentTermsList.FirstOrDefault(t => t.Code == d.PaymentTerms)?.Description)),
                    ("dueDate", D(d.DueDate)), ("paymentDiscountPct", d.PmtDiscPct == 0 ? null : d.PmtDiscPct), ("pmtDiscountDate", D(d.PmtDiscDate)),
                    ("remainingAmount", e == null ? null : -e.Remaining), ("closed", e == null ? null : YesNoText(!e.Open)));
                break;
            default:
                Set(("vendorCrMemoNo", d.ExtDocNo), ("appliesToDocType", corrects == null ? null : corrects.Kind == GlKind.PurchaseInvoice ? "发票" : corrects.Kind.Text()),
                    ("appliesToDocNo", corrects?.No), ("remainingAmount", e?.Remaining), ("closed", e == null ? null : YesNoText(!e.Open)));
                break;
        }
        if (kind != GlKind.PurchaseReceipt) PostedApprovalFields(gl, rec, d.No);
        if (kind != GlKind.PurchaseReceipt)
        {
            // BC titles the cost columns by the document's Prices Including VAT.
            var incl = (string?)rec["priceTitle"] == "单价（含税）";
            rec["costTitle"] = incl ? "直接单位成本（含增值税）" : "直接单位成本（不含增值税）";
            rec["lineAmountTitle"] = incl ? "行金额（含增值税）" : "行金额（不含增值税）";
            rec["invoiceDiscountAmount"] = d.Lines.Sum(l => l.InvDiscAmount ?? 0);
        }
        var invoiced = kind == GlKind.PurchaseReceipt ? gl.InvoicedQtys() : null;
        for (var i = 0; i < lines.Count && i < d.Lines.Count; i++)
        {
            var l = lines[i]; var dl = d.Lines[i];
            l["quantity"] = l["qty"]; l["unitOfMeasureCode"] = l["unit"]; l["directUnitCost"] = l["price"]; l["locationCode"] = l["location"];
            l["shortcutDim1"] = l["dept"]; l["shortcutDim2"] = l["project"];
            if (invoiced != null)
            {
                // In the line's unit of measure (the entries count base units).
                var per = dl.QtyPerUom ?? 1;
                var inv = Uom.FromBase(invoiced.GetValueOrDefault(dl.IleNo), per);
                l["quantityInvoiced"] = inv; l["qtyRcdNotInvoiced"] = dl.PriceQty - inv; l["correction"] = YesNoText(d.Correction);
            }
        }
        return doc;
    }

    // ---------- 明细供应商分类账分录 (Detailed Vendor Ledg. Entries) ----------

    static DtlType? DtlTypeOf(string? s) => s switch
    {
        null => null,
        "initialEntry" => DtlType.InitialEntry, "application" => DtlType.Application, "unrealizedLoss" => DtlType.UnrealizedLoss,
        "unrealizedGain" => DtlType.UnrealizedGain, "realizedLoss" => DtlType.RealizedLoss, "realizedGain" => DtlType.RealizedGain,
        "paymentDiscount" => DtlType.PaymentDiscount, "paymentTolerance" => DtlType.PaymentTolerance, "applnRounding" => DtlType.ApplnRounding,
        // BC's other entry types (correction of remaining amount, the VAT parts of discounts and tolerances, ...): the book never writes them.
        _ => (DtlType)(-1)
    };

    /// Detailed vendor ledger entries with BC's sign (an invoice negative, a payment positive): the amounts of one vendor ledger
    /// entry add up to its remaining amount. Filters: vendor, entryType, from / to, doc (+ date), entry (one vendor ledger entry), search.
    static object VendorDetailedEntries(GlBook gl, IQueryCollection q)
    {
        var who = Str(q, "vendor") is { } no ? VendorByNo(gl, no).Id : (int?)null;
        var type = DtlTypeOf(Str(q, "entryType"));
        DateTime? from = Date(q, "from"), to = Date(q, "to"), on = Date(q, "date");
        var doc = Str(q, "doc");
        int? entry = int.TryParse(Str(q, "entry"), out var en) ? en : null;
        // Source and reason code of the posting, from its G/L entries (one transaction = one posting).
        var byTx = gl.Entries.Where(e => e.TransactionNo != 0).GroupBy(e => e.TransactionNo)
            .ToDictionary(g => g.Key, g => (g.First().SourceCode, g.Select(e => e.ReasonCode).FirstOrDefault(r => !string.IsNullOrEmpty(r))));
        var rows = gl.DtlEntries
            .Where(x => x.Side == CvSide.Vendor && (who == null || x.ContactId == who) && (type == null || x.Type == type)
                && (from == null || x.Date >= from) && (to == null || x.Date <= to) && (doc == null || x.DocNo == doc) && (on == null || x.Date == on)
                && (entry == null || x.EntryNo == entry))
            .OrderBy(x => x.No)
            .Select(x =>
            {
                var c = gl.M.ContactById(x.ContactId);
                var (src, reason) = byTx.GetValueOrDefault(x.TransactionNo);
                return R(("entryNo", x.No), ("postingDate", D(x.Date)), ("initialDocumentType", x.InitialDocType.Text()), ("entryType", x.Type.Text()),
                    ("documentType", x.DocType.Text()), ("documentNo", x.DocNo), ("vendorNo", c?.Vend.No), ("vendorName", c?.Name),
                    ("currencyCode", x.Currency), ("amount", x.Amount), ("amountLcy", x.AmountLcy),
                    ("debitAmountLcy", x.AmountLcy > 0 ? x.AmountLcy : 0m), ("creditAmountLcy", x.AmountLcy < 0 ? -x.AmountLcy : 0m),
                    ("initialEntryDueDate", D(x.InitialDueDate)), ("sourceCode", src), ("reasonCode", reason),
                    ("unapplied", YesNoText(x.Unapplied)), ("unappliedByEntryNo", x.UnappliedByNo == 0 ? null : x.UnappliedByNo),
                    ("vendorLedgerEntryNo", x.EntryNo), ("appliedVendLedgerEntryNo", x.AppliedEntryNo == 0 ? null : x.AppliedEntryNo),
                    ("transactionNo", x.TransactionNo), ("muted", x.Unapplied),
                    // 撤销核销 (Unapply Entries) from this row: an application not unapplied yet (the latest of its entries; GlBook.Unapply checks).
                    ("applicationNo", x.ApplicationNo == 0 ? null : x.ApplicationNo),
                    ("canUnapply", x.Type == DtlType.Application && !x.Unapplied && x.ApplicationNo != 0 && !gl.Cv(CvSide.Vendor, x.EntryNo).Reversed));
            });
        return List(rows, q, ["documentNo", "vendorNo", "vendorName"], "amountLcy", "debitAmountLcy", "creditAmountLcy");
    }

    // ---------- 付款日记账 / 采购日记账 (unposted lines of the journal batches) ----------

    static object PaymentJournalBatches(GlBook gl, IQueryCollection q) => BatchesOf(gl, q, "付款");
    static object PurchaseJournalBatches(GlBook gl, IQueryCollection q) => BatchesOf(gl, q, "采购");

    /// The batches of one journal template (the batch filter's options).
    static object BatchesOf(GlBook gl, IQueryCollection q, string template) =>
        List(gl.Batches.Where(b => b.Template == template).Select(b => R(("name", b.Name), ("label", $"{b.Lines.Count} 行未过账"), ("lines", b.Lines.Count))), q, ["name"]);

    /// The unposted lines of one batch (template=付款|采购, batch; no batch = the template's first), read-only. BC's footer as the record:
    /// 余额 is the batch's balance up to the last line (lines with a balancing account balance themselves), 总余额 the whole batch's.
    static object JournalBatchLines(GlBook gl, IQueryCollection q)
    {
        var template = Str(q, "template") ?? throw new ArgumentException("请指定日记账模板（template）");
        var b = Str(q, "batch") is { } name ? gl.Batches.FirstOrDefault(x => x.Name == name && x.Template == template)
                ?? throw new ArgumentException($"模板 {template} 没有日记账批：{name}")
            : gl.Batches.FirstOrDefault(x => x.Template == template);
        var m = gl.M;
        (string? No, string? Name, Contact? C) Account(JnlAccType t, string? no)
        {
            if (string.IsNullOrEmpty(no)) return (null, null, null);
            switch (t)
            {
                case JnlAccType.Vendor:
                case JnlAccType.Customer:
                    var c = m.Contacts.FirstOrDefault(x => x.Name == no);
                    return (c == null ? no : t == JnlAccType.Vendor ? c.Vend.No : c.Cust.No, c?.Name ?? no, c);
                case JnlAccType.Bank:
                    return (no, m.BankAccounts.FirstOrDefault(x => x.Code == no)?.Name, null);
                default:
                    return (no, m.Accounts.FirstOrDefault(a => a.Code == no)?.Name, null);
            }
        }
        decimal? Lcy(JournalLine l)
        {
            if (l.Currency == "") return l.Amount;
            try { return GlBook.ToLcy(l.Amount, gl.RateAt(l.Currency, l.Date)); } catch (Exception) { return null; }
        }
        var rows = new List<Row>();
        decimal balance = 0;
        foreach (var l in b?.Lines ?? [])
        {
            var (accNo, accName, c) = Account(l.AccType, l.AccNo);
            var (balNo, balName, _) = l.BalType is { } bt ? Account(bt, l.BalNo) : (null, null, null);
            var lcy = Lcy(l);
            if (!l.HasBal) balance += lcy ?? 0;
            // What the line will apply to: the marked entries (Applies-to ID) or one document (Applies-to Doc. No.).
            var side = l.AccType == JnlAccType.Customer ? CvSide.Customer : CvSide.Vendor;
            var marked = l.AppliesToEntries.Select(n => gl.CvOf(side).FirstOrDefault(e => e.No == n)).OfType<CvEntry>().ToList();
            var byDoc = l.AppliesToDocNo is { Length: > 0 } adn && c != null ? gl.CvOf(side).FirstOrDefault(e => e.ContactId == c.Id && e.DocNo == adn) : null;
            var applied = marked.Count > 0 ? marked : byDoc != null ? [byDoc] : new List<CvEntry>();
            rows.Add(R(("lineNo", l.LineNo), ("postingDate", D(l.Date)), ("documentDate", D(l.Date)), ("documentType", l.DocType),
                ("documentNo", l.DocNo), ("externalDocumentNo", l.ExtDocNo), ("accountType", l.AccType.Text()), ("accountNo", accNo), ("accountName", accName),
                ("description", l.Description), ("currencyCode", l.Currency), ("amount", l.Amount), ("amountLcy", lcy),
                ("balAccountType", l.BalType?.Text()), ("balAccountNo", balNo), ("balAccountName", balName),
                ("appliedYesNo", YesNoText(applied.Count > 0)),
                ("appliesToDocType", string.Join("、", applied.Select(e => e.DocType.Text()).Distinct())),
                ("appliesToDocNo", l.AppliesToDocNo is { Length: > 0 } ? l.AppliesToDocNo : null),
                ("appliesToId", marked.Count > 0 ? l.DocNo : null), ("appliedEntries", string.Join("、", applied.Select(e => $"{e.No} {e.DocNo}"))),
                ("dueDate", D(l.DueDate)), ("shortcutDim1", l.Dept), ("shortcutDim2", l.Project), ("reasonCode", l.ReasonCode),
                ("vatBusPostingGroup", l.VatBus), ("vatProdPostingGroup", l.VatProd),
                ("balance", balance),
                // 核销分录 (Apply Entries, VendorApply.cs) opens from a vendor line with a document no.
                ("isVendorLine", l.AccType == JnlAccType.Vendor && c != null && !string.IsNullOrEmpty(l.DocNo))));
        }
        var r = List(rows, q, ["documentNo", "accountNo", "accountName", "description", "externalDocumentNo"], "amountLcy");
        var last = rows.LastOrDefault();
        r["record"] = R(("template", template), ("batch", b?.Name), ("lineCount", rows.Count),
            ("accountName", last?["accountName"]), ("balAccountName", last?["balAccountName"]), ("balance", balance), ("totalBalance", balance),
            ("errors", b == null || b.Lines.Count == 0 ? "" : string.Join("；", gl.JournalErrors(b))));
        return r;
    }
}
