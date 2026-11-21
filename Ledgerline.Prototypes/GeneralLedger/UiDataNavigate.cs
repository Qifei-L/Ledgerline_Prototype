namespace Ledgerline.Prototypes.GeneralLedger;

/// Posted documents and 查找分录 (Navigate): the document list, one posted document (doc.trade / doc.journal or the document's own
/// posted page), the ledgers a document no. has entries in, and the preview of a correction.
///   documents, document?no=, navigate?doc=&date=, correction-preview?no=
///   navigate-entries?doc=&date=&ledger=gl|cust|custDtl|vend|vendDtl|bank|vat|wht|item|value   查找分录 (gl.navigate) as tabs: one
///     ledger's entries of a document in a few compact columns; every row carries `page` / `params`: the ledger's own list page
///     filtered to the document (the row's link).
public static partial class UiData
{
    public static void RegisterNavigate()
    {
        Sources["documents"] = Documents;
        Sources["document"] = Document;
        Sources["navigate"] = Navigate;
        Sources["correction-preview"] = CorrectionPreview;
        Sources["navigate-entries"] = NavigateEntries;
    }

    // ---------- 单据 ----------

    /// The one table from posted document type to the page that shows it: each kind with a BC-style posted page goes there,
    /// journals to doc.journal (debit / credit lines), and the rest (sales documents, adjustments, direct transfers) to doc.trade.
    static string? DocPage(GlDoc? d) => d == null || !d.Posted ? null : d.Kind switch
    {
        GlKind.PurchaseReceipt => "ap.posted-receipt",
        GlKind.PurchaseInvoice => "ap.posted-invoice",
        GlKind.PurchaseCreditMemo => "ap.posted-credit-memo",
        GlKind.ReturnShipment => "ap.posted-return-shipment",
        GlKind.TransferShipment => "inv.posted-transfer-shipment",
        GlKind.TransferReceipt => "inv.posted-transfer-receipt",
        GlKind.Assembly => "inv.posted-assembly-order",
        GlKind.SalesShipment or GlKind.SalesInvoice or GlKind.SalesCreditMemo or GlKind.SalesReturnReceipt => GlBook.SalesPostedPage(d.Kind),
        GlKind.Journal => "doc.journal",
        _ => "doc.trade"
    };

    static object Documents(GlBook gl, IQueryCollection q)
    {
        DateTime? from = Date(q, "from"), to = Date(q, "to");
        var rows = gl.Docs.Where(d => d.Posted && (from == null || d.Date >= from) && (to == null || d.Date <= to)).OrderBy(d => d.Id).Select(d => R(
            ("no", d.No), ("type", gl.DocTypeText(d)), ("date", D(d.Date)), ("contact", gl.M.ContactById(d.ContactId)?.Name), ("externalDocNo", d.ExtDocNo),
            ("currency", d.Currency), ("register", d.RegisterNo), ("corrects", d.AppliesToDocId == 0 ? null : gl.Doc(d.AppliesToDocId)?.No),
            ("correctedBy", gl.CorrectedBy(d)?.No), ("docPage", DocPage(d)), ("origin", d.Origin)));
        return List(rows, q, ["no", "type", "contact", "externalDocNo"]);
    }

    static object Document(GlBook gl, IQueryCollection q)
    {
        var d = gl.Doc(Str(q, "no") ?? "") is { Posted: true } x ? x : throw new ArgumentException($"找不到已过账单据：{Str(q, "no")}");
        var m = gl.M;
        var contact = m.ContactById(d.ContactId);
        var sale = d.Kind is GlKind.SalesInvoice or GlKind.SalesCreditMemo;
        var trade = sale || d.Kind is GlKind.PurchaseInvoice or GlKind.PurchaseCreditMemo;
        var es = gl.Entries.Where(e => e.DocId == d.Id).ToList();
        // A journal-posted document is named by its lines' Document Type (付款, 退款, 发票, ...; BC: Posted General Journal), else 普通凭证.
        var caption = gl.DocTypeText(d);
        var rec = R(("no", d.No), ("type", caption), ("caption", caption), ("bcName", En(d.Kind)), ("date", D(d.Date)),
            ("vatDate", d.VatDate != null && d.VatDate != d.Date ? D(d.VatDate) : null),
            ("contactRole", trade || d.Kind == GlKind.PurchaseReceipt ? (sale ? "客户" : "供应商") : "往来方"),
            ("contactNo", contact == null ? null : sale || !contact.IsVendor ? contact.Cust.No : contact.Vend.No), ("contactName", contact?.Name),
            ("contact", contact == null ? "" : CodeName(sale || !contact.IsVendor ? contact.Cust.No : contact.Vend.No, contact.Name)),
            ("contactPage", contact == null ? null : sale || !contact.IsVendor ? "ar.customer.card" : null),
            ("externalDocNo", d.ExtDocNo), ("location", d.LocationId == 0 ? null : m.LocName(d.LocationId)),
            ("corrects", d.AppliesToDocId == 0 ? null : gl.Doc(d.AppliesToDocId)?.No), ("correctedBy", gl.CorrectedBy(d)?.No),
            ("dept", d.Dept), ("project", d.Project), ("reasonCode", d.ReasonCode), ("origin", d.Origin),
            ("currency", d.Currency), ("lcy", gl.Company.Currency), ("rate", d.Currency == "" ? null : d.Rate),
            ("dueDate", D(d.DueDate)), ("pmtDiscDate", D(d.PmtDiscDate)), ("pmtDiscPercent", d.PmtDiscPct == 0 ? null : d.PmtDiscPct), ("paymentTerms", d.PaymentTerms),
            ("register", d.RegisterNo), ("entryRange", es.Count == 0 ? "" : $"{es.First().No} – {es.Last().No}"), ("entryDebit", es.Where(e => e.ReversalOfNo == 0).Sum(e => e.Debit)),
            ("canCorrect", d.AppliesToDocId == 0 && gl.CorrectedBy(d) == null && d.Origin == "" && d.Kind is not (GlKind.PurchaseReceipt or GlKind.ReturnShipment or GlKind.Assembly)
                && d.Lines.All(l => l.ChargeNo == null && l.ReceiptIleNo == 0)),
            ("correctionTitle", d.Kind switch { GlKind.SalesInvoice => "预览销售贷项过账", GlKind.PurchaseInvoice => "预览采购贷项过账", _ => "预览冲销过账" }));
        // 查找分录: one count per table, each linked to the list page that shows them (when that page exists).
        foreach (var n in DocNav.Rows(gl, d.No, d.Date))
        {
            var key = NavKey(n.Table);
            rec[key] = n.Count;
            if (UiPages.PageOfHref(n.Href) is { } target) { rec[key + "Page"] = target.Page; rec[key + "Params"] = target.Params; }
        }
        var lines = d.Kind == GlKind.Journal ? JournalLines(gl, d) : ItemLines(gl, d, rec, trade, sale);
        return R(("record", rec), ("lines", lines));
    }

    static string NavKey(string table) => table switch
    {
        "总账分录" => "navGl", "客户分类账分录" => "navCust", "明细客户分类账分录" => "navCustDtl", "供应商分类账分录" => "navVend", "明细供应商分类账分录" => "navVendDtl",
        "银行账户分类账分录" => "navBank", "增值税分录" => "navVat", "预扣税分录" => "navWht", "商品分类账分录" => "navIle", "价值分录" => "navValue", _ => "nav" + table
    };

    /// The lines as entered (来源 录入), then the G/L lines posting added (系统生成: FX, discounts, rounding, VAT, ...) with the
    /// reason, so the lines add up to the document's debit / credit total.
    static List<Row> JournalLines(GlBook gl, GlDoc d)
    {
        var entered = gl.EnteredLines(d);
        var rows = EnteredRows(gl, entered);
        foreach (var x in gl.SystemLines(d, entered))
        {
            var code = gl.M.Code(x.AccountId);
            rows.Add(R(("accountType", JnlAccType.GL.Text()), ("no", code), ("name", gl.M.Acc(x.AccountId)?.Name), ("account", CodeName(code, gl.M.Acc(x.AccountId)?.Name)),
                ("memo", x.Reason), ("currency", ""), ("amount", null), ("debit", x.Debit), ("credit", x.Credit), ("appliesTo", null), ("vat", null),
                ("dept", x.Dept), ("project", x.Project), ("lineSource", "系统生成"), ("entryNo", x.EntryNo), ("system", true)));
        }
        return rows;
    }

    static List<Row> EnteredRows(GlBook gl, List<EnteredLine> entered) => entered.Select(l => R(
        ("lineSource", "录入"), ("accountType", l.Type.Text()), ("no", l.No), ("name", l.Name),
        ("account", l.Type == JnlAccType.Customer ? CodeName(gl.M.Contacts.FirstOrDefault(c => c.Name == l.No)?.Cust.No, l.Name)
            : l.Type == JnlAccType.Vendor ? CodeName(gl.M.Contacts.FirstOrDefault(c => c.Name == l.No)?.Vend.No, l.Name) : CodeName(l.No, l.Name)),
        ("page", l.Type == JnlAccType.Customer ? "ar.customer.card" : null), ("customerNo", l.Type == JnlAccType.Customer ? gl.M.Contacts.FirstOrDefault(c => c.Name == l.No)?.Cust.No : null),
        ("memo", l.Memo), ("currency", l.Currency), ("amount", l.Currency == "" ? null : l.Amount), ("debit", l.Debit), ("credit", l.Credit),
        ("appliesTo", l.AppliesTo), ("vat", l.Vat), ("dept", l.Dept), ("project", l.Project))).ToList();

    /// Item lines as entered, and the document totals in the document's currency, computed by the same tax engine call posting used.
    static List<Row> ItemLines(GlBook gl, GlDoc d, Row rec, bool trade, bool sale)
    {
        var m = gl.M;
        var dec = gl.DecimalsOf(d.Currency);
        decimal net = 0, vat = 0, cost = 0;
        var keep = Money.Decimals;
        var rows = new List<Row>();
        try
        {
            Money.Decimals = dec;
            foreach (var l in d.Lines)
            {
                var item = m.ItemById(l.ItemId);
                var charge = l.ChargeNo == null ? null : m.ItemCharges.FirstOrDefault(c => c.No == l.ChargeNo);
                var tax = m.Tax(l.TaxCodeId);
                var amount = Money.Round(Math.Abs(l.PriceQty) * l.Price, dec);
                // 发票折扣 (PurchPricing.cs): the totals are after it, as posting worked them out.
                var calc = trade ? GlBook.LineTax(d, tax, amount - (l.InvDiscAmount ?? 0), l.VatBase, l.Qty) : null;
                var lineNet = GlBook.NetOf(calc, amount - (l.InvDiscAmount ?? 0));
                net += lineNet; vat += calc?.Charged ?? 0;
                var glLine = l.ItemId == 0 && l.ChargeNo == null && l.AccountId != 0;
                rows.Add(R(("type", charge != null ? "附加费（商品）" : glLine ? "总账科目" : "商品"), ("no", l.ChargeNo ?? item?.No ?? (glLine ? m.Code(l.AccountId) : null)),
                    ("description", charge?.Description ?? item?.Name ?? (glLine ? m.Acc(l.AccountId)?.Name : null)),
                    ("location", m.LocName(l.LocationId != 0 ? l.LocationId : l.ReceiptIleNo != 0 ? gl.Iles[l.ReceiptIleNo - 1].LocationId : d.LocationId)), ("qty", l.PriceQty), ("unit", l.Uom ?? item?.Unit), ("qtyPerUnitOfMeasure", item == null ? null : l.QtyPerUom ?? 1m),
                    ("quantityBase", item == null ? null : l.Qty), ("price", l.Price), ("lineAmount", amount), ("netAmount", lineNet),
                    ("vatProd", tax == null ? "" : CodeName(tax.VatProd, null)), ("taxCode", tax?.Code), ("lot", l.LotNo ?? l.SerialNo),
                    ("receipt", l.ReceiptIleNo == 0 ? null : gl.Iles[l.ReceiptIleNo - 1].DocNo), ("dept", l.Dept), ("project", l.Project), ("currency", d.Currency),
                    ("variantCode", l.VariantCode), ("itemReferenceNo", l.ItemRefNo), ("invDiscountAmount", l.InvDiscAmount)));
                rows[^1]["serialNo"] = l.SerialNo; rows[^1]["lotNo"] = l.LotNo;
                if (sale && item != null)
                {
                    // 销售成本 (cost of sales, LCY) of the line: the value entries of its item ledger entry.
                    var r = rows[^1];
                    if (l.IleNo != 0 && item.Type == ItemType.Inventory)
                    {
                        var c = -gl.Values.Where(v => v.IleNo == l.IleNo).Sum(v => v.Amount);
                        r["costOfSales"] = c; cost += c;
                    }
                }
            }
        }
        finally { Money.Decimals = keep; }
        if (sale) { rec["totalCostOfSales"] = cost; rec["grossProfit"] = Money.Round(net * (d.Currency == "" ? 1 : d.Rate)) - cost; }
        var included = d.Lines.Any(l => m.Tax(l.TaxCodeId)?.PriceIncluded == true);
        rec["priceTitle"] = included ? "单价（含税）" : "单价（不含税）";
        rec["amountTitle"] = included ? "行金额（含税）" : "行金额（不含税）";
        if (trade)
        {
            rec["totalExclVat"] = net; rec["totalVat"] = vat; rec["totalInclVat"] = net + vat;
        }
        return rows;
    }

    static string En(GlKind k) => k switch
    {
        GlKind.SalesInvoice => "Posted Sales Invoice", GlKind.SalesCreditMemo => "Posted Sales Credit Memo",
        GlKind.PurchaseInvoice => "Posted Purchase Invoice", GlKind.PurchaseCreditMemo => "Posted Purchase Credit Memo",
        GlKind.Journal => "Posted General Journal", GlKind.Transfer => "Posted Transfer", GlKind.PurchaseReceipt => "Posted Purchase Receipt",
        GlKind.ReturnShipment => "Posted Return Shipment", GlKind.TransferShipment => "Posted Transfer Shipment",
        GlKind.TransferReceipt => "Posted Transfer Receipt", GlKind.Assembly => "Posted Assembly Order", _ => "Posted Item Journal"
    };

    /// 查找分录 (Navigate): the document, then one row per table that has its entries.
    static object Navigate(GlBook gl, IQueryCollection q)
    {
        var no = Str(q, "doc");
        if (no == null) return R(("total", 0), ("rows", new List<Row>()), ("record", R()));
        var date = Date(q, "date");
        var docNo = gl.Doc(no)?.No ?? gl.Entries.FirstOrDefault(e => e.DocNo.Equals(no, StringComparison.OrdinalIgnoreCase))?.DocNo ?? no;
        var d = gl.Doc(docNo);
        var rows = DocNav.Rows(gl, docNo, date).Select(n =>
        {
            var target = UiPages.PageOfHref(n.Href);
            return R(("table", n.Table), ("count", n.Count), ("page", target?.Page), ("params", target?.Params));
        }).ToList();
        var rec = R(("doc", docNo), ("found", rows.Count > 0), ("type", gl.DocTypeText(d)), ("date", d == null ? null : D(d.Date)),
            ("contact", d == null ? null : gl.M.ContactById(d.ContactId)?.Name), ("docPage", DocPage(d)),
            ("summary", rows.Count == 0 ? $"没有找到单据 {no} 的分录" : d == null ? $"{docNo}（没有单据卡片：成本调整或结转）" : $"{d.No} · {gl.DocTypeText(d)} · {D(d.Date)}"
                + (d.ContactId == 0 ? "" : $" · {gl.M.ContactById(d.ContactId)?.Name}")));
        return R(("total", rows.Count), ("rows", rows), ("record", rec));
    }

    /// What correcting a posted document would post (nothing is written).
    static object CorrectionPreview(GlBook gl, IQueryCollection q)
    {
        var d = gl.Doc(Str(q, "no") ?? "") ?? throw new ArgumentException($"找不到单据：{Str(q, "no")}");
        var p = gl.PreviewCorrection(d);
        var rows = p.Entries.Select(e => R(("date", D(e.Date)), ("doc", e.DocNo), ("accountCode", gl.M.Acc(e.AccountId)?.Code), ("accountName", gl.M.Acc(e.AccountId)?.Name),
            ("memo", e.Memo), ("debit", e.Debit), ("credit", e.Credit), ("contact", gl.M.ContactById(e.ContactId)?.Name))).ToList();
        return R(("total", rows.Count), ("rows", rows), ("totals", R(("debit", rows.Sum(r => (decimal)r["debit"]!)), ("credit", rows.Sum(r => (decimal)r["credit"]!)))),
            ("record", R(("what", p.What), ("error", p.Error))));
    }

    static readonly Dictionary<string, string> NavLedgers = new()
    {
        ["gl"] = "总账分录", ["cust"] = "客户分类账分录", ["custDtl"] = "明细客户分类账分录", ["vend"] = "供应商分类账分录",
        ["vendDtl"] = "明细供应商分类账分录", ["bank"] = "银行账户分类账分录", ["vat"] = "增值税分录", ["wht"] = "预扣税分录",
        ["item"] = "商品分类账分录", ["value"] = "价值分录",
    };

    static object NavigateEntries(GlBook gl, IQueryCollection q)
    {
        var no = Str(q, "doc");
        var ledger = Str(q, "ledger") ?? "gl";
        if (!NavLedgers.TryGetValue(ledger, out var table)) throw new ArgumentException($"ledger 看不懂：{ledger}（{string.Join(" / ", NavLedgers.Keys)}）");
        if (no == null) return R(("total", 0), ("rows", new List<Row>()));
        var date = Date(q, "date");
        var docNo = gl.Doc(no)?.No ?? gl.Entries.FirstOrDefault(e => e.DocNo.Equals(no, StringComparison.OrdinalIgnoreCase))?.DocNo ?? no;
        bool On(DateTime d) => date == null || d.Date == date.Value.Date;
        var m = gl.M;
        string? Acc(int id) => m.Acc(id) is { } a ? CodeName(a.Code, a.Name) : null;
        string? Who(int id) => id == 0 ? null : m.ContactById(id)?.Name;
        // The row's link: the ledger's list page filtered to the document (as the counts of the old 查找分录 linked).
        var target = DocNav.Rows(gl, docNo, date).FirstOrDefault(r => r.Table == table) is { } nav ? UiPages.PageOfHref(nav.Href) : null;
        Row Link(Row r)
        {
            r["page"] = target?.Page;
            r["params"] = target?.Params;
            return r;
        }
        IEnumerable<Row> rows = ledger switch
        {
            "gl" => gl.Entries.Where(e => e.DocNo == docNo && On(e.Date)).OrderBy(e => e.No).Select(e => R(
                ("entryNo", e.No), ("date", D(e.Date)), ("account", Acc(e.AccountId)), ("memo", e.Memo), ("debit", e.Debit), ("credit", e.Credit),
                ("contact", Who(e.ContactId)))),
            "cust" or "vend" => gl.CvEntries.Where(e => e.Side == (ledger == "cust" ? CvSide.Customer : CvSide.Vendor) && e.DocNo == docNo && On(e.Date))
                .OrderBy(e => e.No).Select(e => R(
                    ("entryNo", e.No), ("date", D(e.Date)), ("docType", e.DocType.Text()), ("contact", Who(e.ContactId)), ("description", e.Description),
                    ("currencyCode", e.Currency), ("amount", e.Amount), ("remaining", e.Remaining), ("dueDate", D(e.DueDate)), ("open", e.Open ? "是" : "否"))),
            "custDtl" or "vendDtl" => gl.DtlEntries.Where(e => e.Side == (ledger == "custDtl" ? CvSide.Customer : CvSide.Vendor) && e.DocNo == docNo && On(e.Date))
                .OrderBy(e => e.No).Select(e => R(
                    ("entryNo", e.No), ("date", D(e.Date)), ("type", e.Type.Text()), ("docType", e.DocType.Text()), ("cvEntryNo", e.EntryNo),
                    ("contact", Who(e.ContactId)), ("currencyCode", e.Currency), ("amount", e.Amount), ("amountLcy", e.AmountLcy))),
            "bank" => gl.BankEntries.Where(e => e.DocNo == docNo && On(e.Date)).OrderBy(e => e.No).Select(e => R(
                ("entryNo", e.No), ("date", D(e.Date)), ("bank", e.Bank), ("description", e.Description), ("currencyCode", e.Currency),
                ("amount", e.Amount), ("amountLcy", e.AmountLcy), ("open", e.Open ? "是" : "否"))),
            "vat" => gl.VatEntries.Where(v => v.DocNo == docNo && On(v.PostingDate)).OrderBy(v => v.No).Select(v => R(
                ("entryNo", v.No), ("date", D(v.PostingDate)), ("type", v.Type.Text()), ("vatBus", v.VatBus), ("vatProd", v.VatProd),
                ("taxType", v.TaxType), ("base", v.Base), ("amount", v.Amount), ("contact", Who(v.ContactId)))),
            "wht" => gl.WhtEntries.Where(w => w.DocNo == docNo && On(w.Date)).OrderBy(w => w.No).Select(w => R(
                ("entryNo", w.No), ("date", D(w.Date)), ("invoiceNo", w.InvoiceNo), ("whtBus", w.WhtBus), ("whtProd", w.WhtProd),
                ("base", w.Base), ("percent", w.Percent), ("amount", w.Amount), ("contact", Who(w.ContactId)))),
            "item" => gl.Iles.Where(e => e.DocNo == docNo && On(e.Date)).OrderBy(e => e.No).Select(e => R(
                ("entryNo", e.No), ("date", D(e.Date)), ("itemNo", m.ItemById(e.ItemId)?.No), ("description", m.ItemById(e.ItemId)?.Name),
                ("location", m.LocName(e.LocationId)), ("quantity", e.Qty), ("lotNo", e.LotNo ?? e.SerialNo))),
            _ => ValueRows(gl, docNo, On),
        };
        var list = rows.Select(Link).ToList();
        return R(("total", list.Count), ("rows", list));
    }

    /// 价值分录: those of the document's item ledger entries, and the ones posted under its number (as DocNav counts them).
    static IEnumerable<Row> ValueRows(GlBook gl, string docNo, Func<DateTime, bool> on)
    {
        var iles = gl.Iles.Where(e => e.DocNo == docNo && on(e.Date)).Select(e => e.No).ToHashSet();
        return gl.Values.Where(v => iles.Contains(v.IleNo) || (v.DocNo == docNo && on(v.Date))).OrderBy(v => v.No).Select(v => R(
            ("entryNo", v.No), ("date", D(v.Date)), ("itemNo", gl.M.ItemById(v.ItemId)?.No), ("ileNo", v.IleNo), ("entryType", v.EntryType.Text()),
            ("expected", v.ExpectedAmount), ("actual", v.ActualAmount), ("invoicedQty", v.InvoicedQty)));
    }
}
