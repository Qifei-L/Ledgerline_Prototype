namespace Ledgerline.Prototypes.GeneralLedger;

/// 应收's data sources (runs: UiWriteReceivables.cs), over CvLedger.cs and Reminders.cs:
///   customers, customer?no=, customer-entries?customer=&open=&doc= (+ canUnapply / detailedCount for the 明细分录 / 撤销核销 actions),
///   aged-receivables?asOf=
///   customer-detailed-entries?customer=&entryType=&entry=&doc=&date=&from=&to=   明细客户分类账分录 (Detailed Cust. Ledg. Entries)
///   cv-statement?side=customer|vendor&customer=|vendor=&from=&to=&agingDays=      对账单 (Customer / Vendor Statement, BC 116 / 1316)
///   reminders?kind=reminder|finCharge&issued=&customer=                           催款单 / 财务费用通知单 lists (draft or issued)
///   reminder?no=                                                                  one document (record + lines)
public static partial class UiData
{
    public static void RegisterReceivables()
    {
        Sources["customers"] = Customers;
        Sources["customer"] = Customer;
        Sources["customer-entries"] = (gl, q) => WithEntryActions(gl, q, CustomerEntries(gl, q));
        Sources["aged-receivables"] = AgedReceivables;
        Sources["customer-detailed-entries"] = CustomerDetailedEntries;
        Sources["cv-statement"] = CvStatement;
        Sources["reminders"] = ReminderList;
        Sources["reminder"] = ReminderCard;
    }

    // ---------- 应收 ----------

    static object Customers(GlBook gl, IQueryCollection q)
    {
        var asOf = gl.WorkDate;
        var m = gl.M;
        var rows = m.Contacts.Where(c => c.IsCustomer).Select(c =>
        {
            var s = gl.Stats(CvSide.Customer, c.Id, asOf);
            var person = m.Salespeople.FirstOrDefault(p => p.Code == c.Cust.PersonCode);
            return R(("no", c.Cust.No), ("name", c.Name), ("currency", c.Currency), ("paymentTerms", CodeName(c.PaymentTerms, m.PaymentTermsList.FirstOrDefault(t => t.Code == c.PaymentTerms)?.Description)),
                ("postingGroup", c.CustomerGroup), ("balance", s.Balance), ("balanceDue", s.BalanceDue), ("openInvoices", s.OpenInvoices),
                ("overdueInvoices", s.OverdueInvoices), ("creditLimit", c.CreditLimit),
                ("reminderTerms", CodeName(c.ReminderTerms, m.ReminderTermsList.FirstOrDefault(t => t.Code == c.ReminderTerms)?.Description)),
                ("applicationMethod", c.ApplyToOldest ? "核销到最早" : "手动"), ("vatRegNo", c.VatRegNo), ("country", Lk(m.Countries, c.Country)), ("city", c.City),
                ("phone", c.Phone), ("contact", c.People.FirstOrDefault(p => p.No == c.PrimaryContactNo)?.Name),
                ("salesperson", person == null ? c.Cust.PersonCode : CodeName(person.Code, person.Name)), ("blocked", c.Cust.Blocked == PartyBlocked.None ? "" : c.Cust.Blocked.Text()),
                ("asOf", D(asOf)));
        });
        return List(rows, q, ["no", "name", "city", "phone", "vatRegNo"], "balance", "balanceDue", "openInvoices", "overdueInvoices");
    }

    /// Everything the customer card shows: fields, statistics, aging and entry counts (the card has no entry tables).
    static object Customer(GlBook gl, IQueryCollection q)
    {
        var c = CustomerByNo(gl, Str(q, "no"));
        var m = gl.M; var s = c.Cust; var asOf = gl.WorkDate;
        var st = gl.Stats(CvSide.Customer, c.Id, asOf);
        var entries = gl.CvOf(CvSide.Customer).Where(e => e.ContactId == c.Id).ToList();
        var (buckets, unapplied) = AgingOf(gl, c.Id, asOf);
        var person = m.Salespeople.FirstOrDefault(p => p.Code == s.PersonCode);
        var method = m.PaymentMethods.FirstOrDefault(p => p.Code == s.PaymentMethod);
        var billTo = s.BillPayToNo == "" ? null : m.Contacts.FirstOrDefault(x => x.Cust.No == s.BillPayToNo);
        string YesNo(bool b) => b ? "是" : "否";
        var rec = R(
            ("no", s.No), ("name", c.Name), ("name2", c.Name2), ("searchName", c.SearchName == "" ? c.Name.ToUpperInvariant() : c.SearchName),
            ("balance", st.Balance), ("balanceDue", st.BalanceDue), ("creditLimit", c.CreditLimit), ("creditAvailable", c.CreditLimit == 0 ? null : c.CreditLimit - st.Balance),
            ("blocked", s.Blocked == PartyBlocked.None ? "" : s.Blocked.Text()), ("privacyBlocked", YesNo(c.PrivacyBlocked)),
            ("salesperson", person == null ? s.PersonCode : CodeName(person.Code, person.Name)), ("responsibilityCenter", Lk(m.ResponsibilityCenters, s.ResponsibilityCenter)),
            ("lastModified", D(c.LastModified)),
            ("address", c.Address), ("address2", c.Address2), ("country", Lk(m.Countries, c.Country)), ("city", c.City), ("postCode", c.PostCode), ("county", c.County),
            ("phone", c.Phone), ("mobile", c.Mobile), ("email", c.Email), ("fax", c.Fax), ("homePage", c.HomePage), ("language", Lk(m.Languages, c.Language)),
            ("contact", c.People.FirstOrDefault(p => p.No == c.PrimaryContactNo)?.Name),
            ("billTo", billTo == null ? "" : CodeName(s.BillPayToNo, billTo.Name)), ("billToNo", billTo == null ? null : s.BillPayToNo),
            ("vatRegNo", c.VatRegNo), ("genBus", c.GenBus), ("vatBus", c.VatBus), ("postingGroup", c.CustomerGroup),
            ("pricesIncludingVat", YesNo(s.PricesIncludingVat)), ("priceGroup", s.PriceGroup), ("discGroup", s.DiscGroup), ("prepaymentPercent", s.PrepaymentPct),
            ("currency", c.Currency), ("paymentTerms", CodeName(c.PaymentTerms, m.PaymentTermsList.FirstOrDefault(t => t.Code == c.PaymentTerms)?.Description)),
            ("paymentMethod", CodeName(s.PaymentMethod, method?.Description)),
            ("reminderTerms", CodeName(c.ReminderTerms, m.ReminderTermsList.FirstOrDefault(t => t.Code == c.ReminderTerms)?.Description)),
            ("finChargeTerms", c.FinChargeTerms), ("applicationMethod", c.ApplyToOldest ? "核销到最早" : "手动"), ("printStatements", YesNo(s.PrintStatements)),
            ("blockPaymentTolerance", YesNo(s.BlockPaymentTolerance)), ("preferredBank", s.PreferredBankAccount),
            ("location", s.LocationCode), ("shipmentMethod", Lk(m.ShipmentMethods, s.ShipmentMethod)), ("shippingAgent", s.ShippingAgent), ("combineShipments", YesNo(s.CombineShipments)),
            // statistics (LCY, as of the work date)
            ("asOf", D(asOf)), ("invoicedThisYear", st.InvoicedThisYear), ("receivedThisYear", -st.PaidThisYear), ("discountsThisYear", -st.DiscountsThisYear),
            ("lastPayment", st.LastPayment == null ? "" : D(st.LastPayment.Value)), ("lastPaymentAmount", st.LastPayment == null ? null : -st.LastPaymentAmount),
            ("notDue", buckets[0]), ("overdue1", buckets[1]), ("overdue2", buckets[2]), ("overdue3", buckets[3]), ("overdue4", buckets[4]), ("unapplied", unapplied),
            // counts for the Navigate-style FactBox
            ("openEntries", entries.Count(e => e.Open)), ("allEntries", entries.Count), ("detailedEntries", gl.DtlEntries.Count(x => x.Side == CvSide.Customer && x.ContactId == c.Id)),
            ("openInvoices", st.OpenInvoices), ("overdueInvoices", st.OverdueInvoices),
            ("reminders", gl.Reminders.Count(r => r.Issued && r.ContactId == c.Id)), ("finChargeMemos", gl.FinChargeMemos.Count(r => r.Issued && r.ContactId == c.Id)));
        return R(("record", rec));
    }

    /// Remaining LCY by due-date bucket; payments and credit memos not yet applied are kept apart (they are not overdue debts).
    static (decimal[] Buckets, decimal Unapplied) AgingOf(GlBook gl, int contactId, DateTime asOf, CvSide side = CvSide.Customer)
    {
        var row = gl.Aging(side, asOf).FirstOrDefault(r => r.Contact.Id == contactId);
        return AgingOf(row, side);
    }

    /// Unapplied = a payment, refund or credit memo whose remaining amount is on the opposite side of a debt
    /// (a customer's is negative, a vendor's positive); it is not overdue, so it never goes into a bucket.
    static (decimal[] Buckets, decimal Unapplied) AgingOf(GlBook.AgingRow? row, CvSide side)
    {
        var debt = side == CvSide.Customer ? 1 : -1;
        var b = new decimal[5];
        var unapplied = 0m;
        foreach (var i in row?.Items ?? [])
        {
            if (i.Entry.DocType is CvDocType.Payment or CvDocType.CreditMemo or CvDocType.Refund && i.RemainingLcy * debt < 0) unapplied += i.RemainingLcy;
            else b[Math.Min(i.Bucket, 4)] += i.RemainingLcy;
        }
        return (b, unapplied);
    }

    static object CustomerEntries(GlBook gl, IQueryCollection q)
    {
        var who = Str(q, "customer") is { } no ? CustomerByNo(gl, no).Id : (int?)null;
        bool? open = Bool(q, "open");
        DateTime? from = Date(q, "from"), to = Date(q, "to");
        var doc = Str(q, "doc");
        var rows = gl.CvOf(CvSide.Customer)
            .Where(e => (who == null || e.ContactId == who) && (open == null || e.Open == open) && (doc == null || e.DocNo == doc)
                && (from == null || e.Date >= from) && (to == null || e.Date <= to))
            .OrderBy(e => e.No)
            .Select(e =>
            {
                var c = gl.M.ContactById(e.ContactId);
                // A customer's Payment is money received: 收款 here (BC calls the document type Payment).
                var type = e.DocType == CvDocType.Payment ? "收款" : e.DocType == CvDocType.Refund ? "退款" : e.DocType.Text();
                return R(("entryNo", e.No), ("postingDate", D(e.Date)), ("documentType", type), ("documentNo", e.DocNo), ("docPage", DocPage(gl.Doc(e.DocNo))),
                    ("customerNo", c?.Cust.No), ("customerName", c?.Name), ("description", e.Description), ("externalDocNo", e.ExtDocNo),
                    ("currency", e.Currency), ("amount", e.Amount), ("amountLcy", e.AmountLcy), ("remaining", e.Remaining), ("remainingLcy", e.RemainingLcy),
                    ("dueDate", e.DocType == CvDocType.Payment ? "" : D(e.DueDate)), ("open", e.Open ? "未结清" : "已结清"), ("isOpen", e.Open),
                    ("pmtDiscDate", D(e.PmtDiscDate)), ("remPmtDisc", e.RemPmtDiscPossible), ("closedBy", e.ClosedByNo == 0 ? null : e.ClosedByNo),
                    ("postingGroup", e.PostingGroup), ("reversed", e.Reversed));
            });
        return List(rows, q, ["documentNo", "customerName", "description", "externalDocNo"], "amountLcy", "remainingLcy", "amount", "remaining");
    }

    static object AgedReceivables(GlBook gl, IQueryCollection q)
    {
        var asOf = Date(q, "asOf") ?? gl.WorkDate;
        var rows = gl.Aging(CvSide.Customer, asOf).Select(r =>
        {
            var (b, un) = AgingOf(r, CvSide.Customer);
            return R(("no", r.Contact.Cust.No), ("name", r.Contact.Name), ("notDue", b[0]), ("overdue1", b[1]), ("overdue2", b[2]), ("overdue3", b[3]), ("overdue4", b[4]),
                ("unapplied", un), ("total", b.Sum() + un), ("currency", r.Currency == "*" ? "多币种" : r.Currency), ("asOf", D(asOf)));
        });
        return List(rows, q, ["no", "name"], "notDue", "overdue1", "overdue2", "overdue3", "overdue4", "unapplied", "total");
    }

    // ---------- 明细客户分类账分录 ----------

    /// Detailed customer ledger entries, G/L sign (an invoice positive, a payment negative): the amounts of one customer ledger
    /// entry add up to its remaining amount. Filters as the vendor page: customer, entryType, entry, doc (+ date), from / to, search.
    static object CustomerDetailedEntries(GlBook gl, IQueryCollection q)
    {
        var who = Str(q, "customer") is { } no ? CustomerByNo(gl, no).Id : (int?)null;
        var type = DtlTypeOf(Str(q, "entryType"));
        DateTime? from = Date(q, "from"), to = Date(q, "to"), on = Date(q, "date");
        var doc = Str(q, "doc");
        int? entry = int.TryParse(Str(q, "entry"), out var en) ? en : null;
        var byTx = gl.Entries.Where(e => e.TransactionNo != 0).GroupBy(e => e.TransactionNo)
            .ToDictionary(g => g.Key, g => (g.First().SourceCode, g.Select(e => e.ReasonCode).FirstOrDefault(r => !string.IsNullOrEmpty(r))));
        var rows = gl.DtlEntries
            .Where(x => x.Side == CvSide.Customer && (who == null || x.ContactId == who) && (type == null || x.Type == type)
                && (from == null || x.Date >= from) && (to == null || x.Date <= to) && (doc == null || x.DocNo == doc) && (on == null || x.Date == on)
                && (entry == null || x.EntryNo == entry))
            .OrderBy(x => x.No)
            .Select(x =>
            {
                var c = gl.M.ContactById(x.ContactId);
                var (src, reason) = byTx.GetValueOrDefault(x.TransactionNo);
                return R(("entryNo", x.No), ("postingDate", D(x.Date)), ("initialDocumentType", CustDocText(x.InitialDocType)), ("entryType", x.Type.Text()),
                    ("documentType", CustDocText(x.DocType)), ("documentNo", x.DocNo), ("customerNo", c?.Cust.No), ("customerName", c?.Name),
                    ("currencyCode", x.Currency), ("amount", x.Amount), ("amountLcy", x.AmountLcy),
                    ("debitAmountLcy", x.AmountLcy > 0 ? x.AmountLcy : 0m), ("creditAmountLcy", x.AmountLcy < 0 ? -x.AmountLcy : 0m),
                    ("initialEntryDueDate", D(x.InitialDueDate)), ("sourceCode", src), ("reasonCode", reason),
                    ("unapplied", YesNoText(x.Unapplied)), ("unappliedByEntryNo", x.UnappliedByNo == 0 ? null : x.UnappliedByNo),
                    ("custLedgerEntryNo", x.EntryNo), ("appliedCustLedgerEntryNo", x.AppliedEntryNo == 0 ? null : x.AppliedEntryNo),
                    ("transactionNo", x.TransactionNo), ("muted", x.Unapplied),
                    ("applicationNo", x.ApplicationNo == 0 ? null : x.ApplicationNo),
                    ("canUnapply", x.Type == DtlType.Application && !x.Unapplied && x.ApplicationNo != 0 && !gl.Cv(CvSide.Customer, x.EntryNo).Reversed));
            });
        return List(rows, q, ["documentNo", "customerNo", "customerName"], "amountLcy", "debitAmountLcy", "creditAmountLcy");
    }

    /// A customer's Payment is money received: 收款 (BC zh-CN), as on 客户分类账分录.
    static string CustDocText(CvDocType t) => t == CvDocType.Payment ? "收款" : t.Text();

    /// 客户分类账分录 rows + what the entry actions need: canUnapply (an application not undone yet), detailedCount; entryNo= keeps one entry
    /// (the link from a detailed entry to its ledger entry).
    static object WithEntryActions(GlBook gl, IQueryCollection q, object res)
    {
        if (res is not Row r || r.GetValueOrDefault("rows") is not List<Row> rows) return res;
        if (int.TryParse(Str(q, "entryNo"), out var only))
        {
            rows.RemoveAll(x => x.GetValueOrDefault("entryNo") is not int n || n != only);
            r["total"] = rows.Count;
            if (r.GetValueOrDefault("totals") is Row t)
                foreach (var k in t.Keys.ToList()) t[k] = rows.Sum(x => x.GetValueOrDefault(k) is decimal d ? d : 0);
        }
        foreach (var row in rows)
        {
            if (row.GetValueOrDefault("entryNo") is not int no) continue;
            var e = gl.Cv(CvSide.Customer, no);
            row["canUnapply"] = !e.Reversed && gl.LatestApplication(e) != 0;
            row["detailedCount"] = gl.DtlOf(e).Count;
        }
        return res;
    }

    // ---------- 客户对账单 / 供应商对账单 ----------

    /// cv-statement?side=customer|vendor&customer=|vendor=&from=&to=&agingDays=30: per contact and currency (GlBook.Statements) a heading,
    /// 期初余额, every movement in the period with the running balance (in the currency), 期末余额; then the entries still open at the
    /// end with their days overdue and the aging bands (未到期, 1–n, n+1–2n, 2n+1–3n, > 3n days past the due date) of that balance.
    /// G/L sign: a customer invoice and a vendor payment positive (the vendor page negates). No contact = every contact with something to show.
    static object CvStatement(GlBook gl, IQueryCollection q)
    {
        var side = Str(q, "side") == "vendor" ? CvSide.Vendor : CvSide.Customer;
        DateTime from = Date(q, "from") ?? new DateTime(gl.WorkDate.Year, gl.WorkDate.Month, 1), to = Date(q, "to") ?? gl.WorkDate;
        if (to < from) throw new ArgumentException("日期筛选的结束日期早于开始日期");
        var days = int.TryParse(Str(q, "agingDays"), out var n) && n > 0 ? n : 30;
        var key = side == CvSide.Customer ? "customer" : "vendor";
        Contact? only = Str(q, key) is { } no ? side == CvSide.Customer ? CustomerByNo(gl, no) : VendorByNo(gl, no) : null;
        string NoOf(Contact c) => side == CvSide.Customer ? c.Cust.No : c.Vend.No;
        var contacts = gl.M.Contacts.Where(c => (side == CvSide.Customer ? c.IsCustomer : c.IsVendor) && (only == null || c == only))
            .OrderBy(NoOf, StringComparer.Ordinal);
        var rows = new List<Row>();
        var period = $"{D(from)}..{D(to)}";
        foreach (var c in contacts)
            foreach (var s in gl.Statements(side, c.Id, from, to))
            {
                var cur = s.Currency;
                var curText = cur == "" ? gl.Company.Currency : cur;
                Row Line(string type, bool bold, int indent, params (string, object?)[] kv)
                {
                    var x = R(("rowType", type), ("bold", bold), ("indent", indent), ("contactNo", NoOf(c)), ("currency", cur), ("period", period), ("asOf", D(to)));
                    foreach (var (k, v) in kv) x[k] = v;
                    return x;
                }
                rows.Add(Line("heading", true, 0, ("description", $"{NoOf(c)} {c.Name}（{curText}）")));
                rows.Add(Line("opening", false, 1, ("postingDate", D(from.AddDays(-1))), ("description", "期初余额"), ("balance", s.Opening)));
                foreach (var l in s.Lines)
                    rows.Add(Line("entry", false, 1, ("postingDate", D(l.Date)), ("documentType", side == CvSide.Customer && l.DocType == "付款" ? "收款" : l.DocType),
                        ("documentNo", l.DocNo), ("description", l.Description), ("dueDate", D(l.Due)), ("amount", l.Amount), ("balance", l.Balance)));
                rows.Add(Line("closing", true, 1, ("postingDate", D(to)), ("description", "期末余额"), ("balance", s.Closing)));
                // What is open at the end: the overdue entries, then the aging bands of the whole open balance.
                var open = gl.CvOf(side).Where(e => e.ContactId == c.Id && e.Currency == cur && e.Date <= to)
                    .Select(e => (E: e, Rem: gl.RemainingAt(e, to))).Where(x => x.Rem != 0).OrderBy(x => x.E.DueDate).ThenBy(x => x.E.No).ToList();
                if (open.Count == 0) continue;
                var overdue = open.Where(x => x.E.DueDate < to && x.E.DocType != CvDocType.Payment).ToList();
                if (overdue.Count > 0)
                {
                    rows.Add(Line("overdueHeading", true, 1, ("description", $"逾期分录（截至 {D(to)}）")));
                    foreach (var (e, rem) in overdue)
                        rows.Add(Line("overdue", false, 2, ("postingDate", D(e.Date)), ("documentType", side == CvSide.Customer ? CustDocText(e.DocType) : e.DocType.Text()),
                            ("documentNo", e.DocNo), ("description", e.Description), ("dueDate", D(e.DueDate)), ("amount", rem), ("daysOverdue", (to - e.DueDate).Days),
                            ("entryNo", e.No)));
                }
                var bands = new decimal[5];
                foreach (var (e, rem) in open)
                {
                    var over = (to - e.DueDate).Days;
                    bands[over <= 0 ? 0 : Math.Min(4, (over - 1) / days + 1)] += rem;
                }
                rows.Add(Line("agingHeading", true, 1, ("description", $"账龄（按到期日，每段 {days} 天）")));
                string[] names = ["未到期", $"逾期 1–{days} 天", $"逾期 {days + 1}–{2 * days} 天", $"逾期 {2 * days + 1}–{3 * days} 天", $"逾期 {3 * days} 天以上"];
                for (var i = 0; i < 5; i++)
                    rows.Add(Line("aging", false, 2, ("description", names[i]), ("amount", bands[i])));
                rows.Add(Line("agingTotal", true, 2, ("description", "未结清合计"), ("amount", bands.Sum())));
            }
        return List(rows, q, ["description", "documentNo", "contactNo"]);
    }

    // ---------- 催款单 / 财务费用通知单 ----------

    static object ReminderList(GlBook gl, IQueryCollection q)
    {
        var fin = Str(q, "kind") == "finCharge";
        var issued = Bool(q, "issued") == true;
        var who = Str(q, "customer") is { } no ? CustomerByNo(gl, no).Id : (int?)null;
        var rows = (fin ? gl.FinChargeMemos : gl.Reminders).Where(d => d.Issued == issued && (who == null || d.ContactId == who))
            .Select(d => ReminderHead(gl, d));
        return List(rows, q, ["no", "issuedNo", "customerNo", "customerName"], "total", "remainingAmount");
    }

    static Row ReminderHead(GlBook gl, ReminderDoc d)
    {
        var c = gl.M.ContactById(d.ContactId);
        var entry = d.EntryNo == 0 ? null : gl.CvOf(CvSide.Customer).FirstOrDefault(e => e.No == d.EntryNo);
        var terms = d.FinCharge ? CodeName(d.Terms, gl.M.FinChargeTermsList.FirstOrDefault(t => t.Code == d.Terms)?.Description)
            : CodeName(d.Terms, gl.M.ReminderTermsList.FirstOrDefault(t => t.Code == d.Terms)?.Description);
        return R(("no", d.Issued ? d.IssuedNo : d.No), ("draftNo", d.No), ("issuedNo", d.Issued ? d.IssuedNo : null), ("kind", d.FinCharge ? "财务费用通知单" : "催款单"),
            ("customerNo", c?.Cust.No), ("customerName", c?.Name), ("currencyCode", d.Currency), ("postingDate", D(d.PostingDate)),
            ("documentDate", D(d.DocumentDate)), ("dueDate", D(d.DueDate)), ("terms", terms), ("level", d.FinCharge ? null : d.Level),
            ("lines", d.Lines.Count(l => l.EntryNo != 0)),
            ("remainingAmount", d.Lines.Where(l => l.EntryNo != 0).Sum(l => l.RemainingAmount)),
            ("interestAmount", d.Lines.Where(l => l.Type == "利息").Sum(l => l.Amount)),
            ("additionalFee", d.Lines.Where(l => l.Type == "附加费").Sum(l => l.Amount)),
            ("total", d.Total), ("issued", d.Issued), ("canIssue", !d.Issued), ("status", d.Issued ? "已发出" : "未发出"),
            ("entryNo", entry?.No), ("entryRemaining", entry?.Remaining), ("entryOpen", entry == null ? null : entry.Open ? "未结清" : "已结清"));
    }

    static object ReminderCard(GlBook gl, IQueryCollection q)
    {
        var d = gl.ReminderDocOf(Str(q, "no") ?? throw new ArgumentException("请指定催款单 / 财务费用通知单编号（no）"));
        var lines = d.Lines.Select((l, i) => R(("lineNo", (i + 1) * 10000), ("type", l.Type), ("entryNo", l.EntryNo == 0 ? null : l.EntryNo),
            ("documentType", l.EntryNo == 0 ? null : CustDocText(l.DocType)), ("documentNo", l.DocNo == "" ? null : l.DocNo), ("dueDate", D(l.DueDate)),
            ("originalAmount", l.EntryNo == 0 ? null : l.OriginalAmount), ("remainingAmount", l.EntryNo == 0 ? null : l.RemainingAmount),
            ("days", l.EntryNo == 0 ? null : l.Days), ("amount", l.Amount), ("description", l.Description), ("currencyCode", d.Currency))).ToList();
        return R(("record", ReminderHead(gl, d)), ("lines", lines));
    }
}
