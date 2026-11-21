using Ledgerline.Prototypes.Components.Shared;

namespace Ledgerline.Prototypes.GeneralLedger;

/// The data behind page descriptions: GET /api/ui/data/{source}. Read-only; every source wraps the book's existing logic.
/// A list answers { total, rows, totals, ms }: rows are flat objects keyed like the description's columns. Any list takes
/// search, sort, desc, page and pageSize; a record answers { record, lines, ms }. Decimals stay exact (strings in MessagePack).
public static class UiData
{
    public delegate object Source(GlBook gl, IQueryCollection q);

    static readonly Dictionary<string, Source> Sources = new()
    {
        ["chart"] = Chart,
        ["gl-entries"] = GlEntries,
        ["trial-balance"] = TrialBalance,
        ["fin-report"] = FinReportRows,
        ["customers"] = Customers,
        ["customer"] = Customer,
        ["customer-entries"] = CustomerEntries,
        ["aged-receivables"] = AgedReceivables,
        ["vendors"] = Vendors,
        ["vendor-entries"] = VendorEntries,
        ["aged-payables"] = AgedPayables,
        ["documents"] = Documents,
        ["document"] = Document,
        ["navigate"] = Navigate,
        ["correction-preview"] = CorrectionPreview,
    };

    public static IResult Serve(GlBook gl, string source, IQueryCollection q)
    {
        if (!Sources.TryGetValue(source, out var f)) return Results.NotFound(new { error = $"没有这个数据：{source}" });
        lock (gl)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                var r = f(gl, q);
                if (r is Dictionary<string, object?> d) d["ms"] = sw.ElapsedMilliseconds;
                return Results.Ok(r);
            }
            catch (Exception e) when (e is ArgumentException or FormatException) { return Results.BadRequest(new { error = e.Message }); }
        }
    }

    // ---------- helpers ----------

    public class Row : Dictionary<string, object?> { }

    static Row R(params (string Key, object? Value)[] kv)
    {
        var r = new Row();
        foreach (var (k, v) in kv) r[k] = v;
        return r;
    }

    static string? Str(IQueryCollection q, string k) => q.TryGetValue(k, out var v) && !string.IsNullOrWhiteSpace(v) ? v.ToString().Trim() : null;
    static DateTime? Date(IQueryCollection q, string k) => Str(q, k) is { } s ? DateTime.TryParse(s, out var d) ? d : throw new FormatException($"日期看不懂：{s}") : null;
    static bool? Bool(IQueryCollection q, string k) => Str(q, k) is { } s ? s is "true" or "1" : null;
    static string D(DateTime d) => d.ToString("yyyy-MM-dd");
    static string? D(DateTime? d) => d?.ToString("yyyy-MM-dd");
    static string CodeName(string? code, string? name) => string.IsNullOrEmpty(code) ? "" : string.IsNullOrEmpty(name) ? code : $"{code} {name}";
    static string Lk(List<GroupCode> list, string code) => CodeName(code, list.FirstOrDefault(g => g.Code == code)?.Description);

    static int Cmp(object? a, object? b) => (a, b) switch
    {
        (null, null) => 0, (null, _) => -1, (_, null) => 1,
        (decimal x, decimal y) => x.CompareTo(y),
        (int x, int y) => x.CompareTo(y),
        (bool x, bool y) => x.CompareTo(y),
        _ => string.CompareOrdinal(a.ToString(), b.ToString())
    };

    /// Search (any of the given keys contains the text), sort by a row key, one page. Totals are over the whole filter.
    static Row List(IEnumerable<Row> all, IQueryCollection q, string[] searchKeys, params string[] sumKeys)
    {
        var rows = all.ToList();
        if (Str(q, "search") is { } s)
            rows = rows.Where(r => searchKeys.Any(k => r.GetValueOrDefault(k)?.ToString()?.Contains(s, StringComparison.OrdinalIgnoreCase) == true)).ToList();
        if (Str(q, "sort") is { } key)
        {
            var sorted = rows.Select((r, i) => (r, i)).OrderBy(x => x.r.GetValueOrDefault(key), Comparer<object?>.Create(Cmp)).ThenBy(x => x.i).Select(x => x.r);
            rows = (Bool(q, "desc") == true ? sorted.Reverse() : sorted).ToList();
        }
        var totals = new Row();
        foreach (var k in sumKeys) totals[k] = rows.Sum(r => r.GetValueOrDefault(k) is decimal d ? d : 0);
        var total = rows.Count;
        if (Str(q, "page") is { } p)
        {
            var size = Math.Clamp(int.TryParse(Str(q, "pageSize"), out var z) ? z : 200, 1, 1000);
            rows = rows.Skip((Math.Max(1, int.Parse(p)) - 1) * size).Take(size).ToList();
        }
        else if (total > 20000) throw new ArgumentException($"一次最多 20000 行，这里有 {total} 行：请分页或缩小筛选");
        return R(("total", total), ("rows", rows), ("totals", totals));
    }

    static Contact CustomerByNo(GlBook gl, string? no) =>
        gl.M.Contacts.FirstOrDefault(c => c.IsCustomer && (c.Cust.No == no || c.Name == no)) ?? throw new ArgumentException($"找不到客户：{no}");

    // ---------- 总账 ----------

    static object Chart(GlBook gl, IQueryCollection q)
    {
        DateTime f = Date(q, "from") ?? DateTime.MinValue, t = Date(q, "to") ?? DateTime.MaxValue;
        var (net, bal) = gl.Sums(f, t, false);
        var rows = gl.Chart().Select(x =>
        {
            var (n, b) = gl.Amounts(x.Acc, f, t, false, net, bal);
            var posting = x.Info.Type == AccType.Posting;
            return R(("code", x.Acc.Code), ("name", x.Acc.Name), ("type", x.Info.Type.Text()), ("totaling", x.Info.Totaling), ("indent", x.Indent),
                ("netChange", n), ("balance", b), ("heading", !posting), ("hasAmounts", posting || x.Info.Totaling != ""),
                ("incomeStatement", x.Info.IncomeStatement ? "损益" : "资产负债"), ("accountFilter", x.Info.Totaling != "" ? x.Info.Totaling : x.Acc.Code));
        });
        return List(rows, q, ["code", "name"]);
    }

    /// A financial report (row definition × column definition) as of one date, run by the report engine (FrCalc):
    /// current = column 1, prior = column 2 (e.g. 「IFRS 期末对比」: 本期末 / 上年末). The date filter runs from 1 January to asOf
    /// and includes the closing entries dated asOf (C date), so a year-end balance sheet shows the closed year.
    /// Rows hidden by their Show setting are left out; headings have no amounts.
    static object FinReportRows(GlBook gl, IQueryCollection q)
    {
        var name = Str(q, "name") ?? throw new ArgumentException("请指定财务报表名称（name）");
        var asOf = Date(q, "asOf") ?? gl.WorkDate;
        var report = gl.M.FinReports.FirstOrDefault(r => r.Name == name) ?? throw new ArgumentException($"没有财务报表：{name}");
        var calc = new FrCalc(gl, report, new FrFilters(new DateTime(asOf.Year, 1, 1), asOf, true,
            report.DeptFilter == "" ? null : report.DeptFilter, report.ProjectFilter == "" ? null : report.ProjectFilter));
        int? cur = calc.Cols.Lines.Count > 0 ? 0 : null, prior = calc.Cols.Lines.Count > 1 ? 1 : null;
        string? priorDate = prior is int p0 && calc.ColRange(calc.Cols.Lines[p0]) is { IsEmpty: false } pr ? D(pr.To) : null;
        decimal? Val(int r, int? c) => c is int j && calc.Cell(r, j) is { Hidden: false } x ? x.Value : null;
        string? Err(int r) => new[] { cur, prior }.OfType<int>().Select(j => calc.Cell(r, j).Error).FirstOrDefault(e => e != null);
        var rows = Enumerable.Range(0, calc.Rows.Lines.Count).Where(calc.ShowRow).Select(r =>
        {
            var l = calc.Rows.Lines[r];
            return R(("rowNo", l.RowNo), ("description", l.Description), ("indent", l.Indentation), ("bold", l.Bold), ("italic", l.Italic),
                ("underline", l.DoubleUnderline ? "double" : l.Underline ? "single" : ""),
                ("current", Val(r, cur)), ("prior", Val(r, prior)), ("error", Err(r)),
                ("accountFilter", l.TotalingType == FrTotalingType.PostingAccounts && !FrCalc.IsHeading(l) ? l.Totaling : null),
                ("asOf", D(asOf)), ("priorDate", priorDate));
        });
        return List(rows, q, ["rowNo", "description"]);
    }

    /// Large: filtered and sorted on typed entries, only the asked page becomes rows.
    static object GlEntries(GlBook gl, IQueryCollection q)
    {
        DateTime? from = Date(q, "from"), to = Date(q, "to");
        string? account = Str(q, "account"), doc = Str(q, "doc"), s = Str(q, "search"), sort = Str(q, "sort");
        var rows = gl.Entries
            .Where(e => account == null || gl.AccountMatches(e, account))
            .Where(e => doc == null || e.DocNo == doc)
            .Where(e => (from == null || e.Date >= from) && (to == null || e.Date <= to))
            .Where(e => s == null || e.DocNo.Contains(s, StringComparison.OrdinalIgnoreCase) || e.Memo.Contains(s, StringComparison.OrdinalIgnoreCase)
                || gl.M.AccLabel(e.AccountId).Contains(s, StringComparison.OrdinalIgnoreCase))
            .ToList();
        IEnumerable<GlEntry> sorted = sort switch
        {
            null or "no" => rows.OrderBy(e => e.No),
            "date" => rows.OrderBy(e => e.Date).ThenBy(e => e.No),
            "doc" => rows.OrderBy(e => e.DocNo, StringComparer.Ordinal).ThenBy(e => e.No),
            "accountCode" => rows.OrderBy(e => gl.M.Acc(e.AccountId)?.Code, StringComparer.Ordinal).ThenBy(e => e.No),
            "debit" => rows.OrderBy(e => e.Debit).ThenBy(e => e.No),
            "credit" => rows.OrderBy(e => e.Credit).ThenBy(e => e.No),
            "amount" => rows.OrderBy(e => e.Debit - e.Credit).ThenBy(e => e.No),
            _ => throw new ArgumentException($"不能按这一列排序：{sort}")
        };
        if (Bool(q, "desc") == true) sorted = sorted.Reverse();
        var size = Math.Clamp(int.TryParse(Str(q, "pageSize"), out var z) ? z : 200, 1, 1000);
        var p = Math.Max(1, int.TryParse(Str(q, "page"), out var pp) ? pp : 1);
        var docs = gl.Docs.Where(d => d.Posted).Select(d => d.No).ToHashSet();
        var items = sorted.Skip((p - 1) * size).Take(size).Select(e => R(
            ("no", e.No), ("date", D(e.Date)), ("doc", e.DocNo), ("hasDoc", docs.Contains(e.DocNo)), ("docPage", DocPage(gl.Doc(e.DocNo))),
            ("accountCode", gl.M.Acc(e.AccountId)?.Code ?? ""), ("accountName", gl.M.Acc(e.AccountId)?.Name ?? ""), ("memo", e.Memo),
            ("debit", e.Debit), ("credit", e.Credit), ("amount", e.Debit - e.Credit), ("contact", gl.M.ContactById(e.ContactId)?.Name),
            ("dept", e.Dept), ("project", e.Project), ("transaction", e.TransactionNo), ("sourceCode", e.SourceCode), ("register", e.RegisterNo),
            ("reversed", e.ReversedByNo != 0 || e.ReversalOfNo != 0), ("closing", e.Closing))).ToList();
        return R(("total", rows.Count), ("rows", items), ("totals", R(("debit", rows.Sum(e => e.Debit)), ("credit", rows.Sum(e => e.Credit)),
            ("amount", rows.Sum(e => e.Debit - e.Credit)))));
    }

    static object TrialBalance(GlBook gl, IQueryCollection q)
    {
        var asOf = Date(q, "asOf") ?? DateTime.MaxValue;
        var bal = gl.Balances(asOf).Where(kv => kv.Value != 0).OrderBy(kv => gl.M.Acc(kv.Key)?.Code, StringComparer.Ordinal).ToList();
        var rows = bal.Select(kv => R(("code", gl.M.Acc(kv.Key)?.Code ?? ""), ("name", gl.M.Acc(kv.Key)?.Name ?? ""),
            ("debit", Math.Max(kv.Value, 0)), ("credit", Math.Max(-kv.Value, 0)), ("asOf", asOf == DateTime.MaxValue ? "" : D(asOf))));
        var r = List(rows, q, ["code", "name"], "debit", "credit");
        var totals = (Row)r["totals"]!;
        totals["balanced"] = (decimal)totals["debit"]! == (decimal)totals["credit"]! ? "借贷平衡" : "借贷不平";
        return r;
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

    // ---------- 应付 ----------
    // Amounts keep BC's sign (a vendor invoice is negative); the page descriptions show them negated, so "we owe" reads positive.

    static Contact VendorByNo(GlBook gl, string? no) =>
        gl.M.Contacts.FirstOrDefault(c => c.IsVendor && (c.Vend.No == no || c.Name == no)) ?? throw new ArgumentException($"找不到供应商：{no}");

    static object Vendors(GlBook gl, IQueryCollection q)
    {
        var asOf = gl.WorkDate;
        var m = gl.M;
        var aging = gl.Aging(CvSide.Vendor, asOf).ToDictionary(r => r.Contact.Id);
        var rows = m.Contacts.Where(c => c.IsVendor).Select(c =>
        {
            var s = gl.Stats(CvSide.Vendor, c.Id, asOf);
            var person = m.Salespeople.FirstOrDefault(p => p.Code == c.Vend.PersonCode);
            var method = m.PaymentMethods.FirstOrDefault(p => p.Code == c.Vend.PaymentMethod);
            // Still to pay, by due date: the earliest open invoice, and what falls due within the next 7 days (overdue included).
            var debts = aging.TryGetValue(c.Id, out var a) ? a.Items.Where(i => i.Entry.DocType == CvDocType.Invoice && i.RemainingLcy < 0).ToList() : [];
            var next = debts.MinBy(i => i.Entry.DueDate);
            var terms = m.PaymentTermsList.FirstOrDefault(t => t.Code == c.PaymentTerms)?.Description;
            return R(("no", c.Vend.No), ("name", c.Name), ("currency", c.Currency),
                ("paymentTerms", string.IsNullOrEmpty(terms) ? c.PaymentTerms : terms),
                ("paymentMethod", CodeName(c.Vend.PaymentMethod, method?.Description)), ("postingGroup", c.VendorGroup),
                ("balance", s.Balance), ("balanceDue", debts.Where(i => i.Entry.DueDate < asOf).Sum(i => i.RemainingLcy)), ("dueIn7", debts.Where(i => i.Entry.DueDate <= asOf.AddDays(7)).Sum(i => i.RemainingLcy)),
                ("nextDueDate", next == null ? "" : D(next.Entry.DueDate)), ("openInvoices", s.OpenInvoices), ("overdueInvoices", s.OverdueInvoices),
                ("purchasesThisYear", s.InvoicedThisYear), ("paidThisYear", s.PaidThisYear),
                ("lastPayment", s.LastPayment == null ? "" : D(s.LastPayment.Value)),
                ("applicationMethod", c.ApplyToOldest ? "核销到最早" : "手动"), ("preferredBank", c.Vend.PreferredBankAccount),
                ("vatRegNo", c.VatRegNo), ("country", Lk(m.Countries, c.Country)), ("city", c.City), ("phone", c.Phone),
                ("contact", c.People.FirstOrDefault(p => p.No == c.PrimaryContactNo)?.Name),
                ("purchaser", person == null ? c.Vend.PersonCode : CodeName(person.Code, person.Name)),
                ("blocked", c.Vend.Blocked == PartyBlocked.None ? "" : c.Vend.Blocked.Text()), ("asOf", D(asOf)));
        });
        return List(rows, q, ["no", "name", "city", "phone", "vatRegNo"],
            "balance", "balanceDue", "dueIn7", "openInvoices", "overdueInvoices", "purchasesThisYear", "paidThisYear");
    }

    static object VendorEntries(GlBook gl, IQueryCollection q)
    {
        var who = Str(q, "vendor") is { } no ? VendorByNo(gl, no).Id : (int?)null;
        // The page sends status=open|overdue|closed (absent = all); older callers send open=true/false and overdue=true,
        // which still work and stack with it.
        bool? open = Bool(q, "open");
        var overdue = Bool(q, "overdue") == true;
        var status = Str(q, "status");
        if (status is not (null or "open" or "overdue" or "closed")) throw new ArgumentException($"状态看不懂：{status}（open / overdue / closed）");
        // The page sends docType=invoice|payment|creditMemo (absent = all); refund is accepted too, since a vendor can refund us.
        var docType = Str(q, "docType") switch
        {
            null => (CvDocType?)null,
            "invoice" => CvDocType.Invoice, "payment" => CvDocType.Payment, "creditMemo" => CvDocType.CreditMemo, "refund" => CvDocType.Refund,
            var x => throw new ArgumentException($"单据类型看不懂：{x}（invoice / payment / creditMemo / refund）")
        };
        DateTime? from = Date(q, "from"), to = Date(q, "to");
        var doc = Str(q, "doc");
        var asOf = gl.WorkDate;
        // Only an invoice is a debt to a vendor, so only an open invoice past its due date is overdue.
        bool Late(CvEntry e) => e.Open && e.DocType == CvDocType.Invoice && e.DueDate < asOf;
        var rows = gl.CvOf(CvSide.Vendor)
            .Where(e => (who == null || e.ContactId == who) && (open == null || e.Open == open) && (doc == null || e.DocNo == doc)
                && (from == null || e.Date >= from) && (to == null || e.Date <= to)
                && (!overdue || Late(e)) && (docType == null || e.DocType == docType)
                && status switch { "open" => e.Open, "closed" => !e.Open, "overdue" => Late(e), _ => true })
            .OrderBy(e => e.No)
            .Select(e =>
            {
                var c = gl.M.ContactById(e.ContactId);
                var late = Late(e) ? (asOf - e.DueDate).Days : 0;
                return R(("entryNo", e.No), ("postingDate", D(e.Date)), ("documentType", e.DocType.Text()), ("documentNo", e.DocNo), ("docPage", DocPage(gl.Doc(e.DocNo))),
                    ("vendorNo", c?.Vend.No), ("vendorName", c?.Name), ("description", e.Description), ("externalDocNo", e.ExtDocNo),
                    ("currency", e.Currency), ("amount", e.Amount), ("amountLcy", e.AmountLcy), ("remaining", e.Remaining), ("remainingLcy", e.RemainingLcy),
                    ("dueDate", e.DocType == CvDocType.Payment ? "" : D(e.DueDate)), ("daysOverdue", late > 0 ? late : null),
                    ("open", e.Open ? "未结清" : "已结清"), ("isOpen", e.Open),
                    ("pmtDiscDate", D(e.PmtDiscDate)), ("remPmtDisc", e.Open && e.PmtDiscDate >= asOf ? e.RemPmtDiscPossible : 0m),
                    ("closedBy", e.ClosedByNo == 0 ? null : e.ClosedByNo), ("closedAt", D(e.ClosedAt)),
                    ("postingGroup", e.PostingGroup), ("reversed", e.Reversed));
            });
        return List(rows, q, ["documentNo", "vendorName", "description", "externalDocNo"], "amountLcy", "remainingLcy", "amount", "remaining", "remPmtDisc");
    }

    static object AgedPayables(GlBook gl, IQueryCollection q)
    {
        var asOf = Date(q, "asOf") ?? gl.WorkDate;
        var rows = gl.Aging(CvSide.Vendor, asOf).Select(r =>
        {
            var (b, un) = AgingOf(r, CvSide.Vendor);
            var due7 = r.Items.Where(i => i.Entry.DocType == CvDocType.Invoice && i.RemainingLcy < 0 && i.Entry.DueDate >= asOf && i.Entry.DueDate <= asOf.AddDays(7)).Sum(i => i.RemainingLcy);
            return R(("no", r.Contact.Vend.No), ("name", r.Contact.Name), ("notDue", b[0]), ("dueIn7", due7), ("overdue1", b[1]), ("overdue2", b[2]), ("overdue3", b[3]), ("overdue4", b[4]),
                ("overdue", b[1] + b[2] + b[3] + b[4]), ("unapplied", un), ("total", b.Sum() + un), ("currency", r.Currency == "*" ? "多币种" : r.Currency), ("asOf", D(asOf)));
        });
        return List(rows, q, ["no", "name"], "notDue", "dueIn7", "overdue1", "overdue2", "overdue3", "overdue4", "overdue", "unapplied", "total");
    }

    // ---------- 单据 ----------

    /// Which document page shows a posted document: journals as entered (debit / credit lines), everything else with item lines.
    static string? DocPage(GlDoc? d) => d == null || !d.Posted ? null : d.Kind == GlKind.Journal ? "doc.journal" : "doc.trade";

    static object Documents(GlBook gl, IQueryCollection q)
    {
        DateTime? from = Date(q, "from"), to = Date(q, "to");
        var rows = gl.Docs.Where(d => d.Posted && (from == null || d.Date >= from) && (to == null || d.Date <= to)).OrderBy(d => d.Id).Select(d => R(
            ("no", d.No), ("type", d.Kind.Text()), ("date", D(d.Date)), ("contact", gl.M.ContactById(d.ContactId)?.Name), ("externalDocNo", d.ExtDocNo),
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
        // A journal posted from the cash receipt / payment journal is a receipt / payment to the accountant (BC: Posted General Journal).
        var caption = d.Kind != GlKind.Journal ? d.Kind.Text() : d.Origin.StartsWith("收款") ? "收款凭证" : d.Origin.StartsWith("付款") ? "付款凭证" : d.Kind.Text();
        var rec = R(("no", d.No), ("type", caption), ("caption", caption), ("bcName", En(d.Kind)), ("date", D(d.Date)),
            ("vatDate", d.VatDate != null && d.VatDate != d.Date ? D(d.VatDate) : null),
            ("contactRole", trade || d.Kind == GlKind.PurchaseReceipt ? (sale ? "客户" : "供应商") : "往来方"),
            ("contactNo", contact == null ? null : sale || !contact.IsVendor ? contact.Cust.No : contact.Vend.No), ("contactName", contact?.Name),
            ("contact", contact == null ? "" : CodeName(sale || !contact.IsVendor ? contact.Cust.No : contact.Vend.No, contact.Name)),
            ("contactPage", contact == null ? null : sale || !contact.IsVendor ? "customer.card" : null),
            ("externalDocNo", d.ExtDocNo), ("location", d.LocationId == 0 ? null : m.LocName(d.LocationId)),
            ("corrects", d.AppliesToDocId == 0 ? null : gl.Doc(d.AppliesToDocId)?.No), ("correctedBy", gl.CorrectedBy(d)?.No),
            ("dept", d.Dept), ("project", d.Project), ("reasonCode", d.ReasonCode), ("origin", d.Origin),
            ("currency", d.Currency), ("lcy", gl.Company.Currency), ("rate", d.Currency == "" ? null : d.Rate),
            ("dueDate", D(d.DueDate)), ("pmtDiscDate", D(d.PmtDiscDate)), ("pmtDiscPercent", d.PmtDiscPct == 0 ? null : d.PmtDiscPct), ("paymentTerms", d.PaymentTerms),
            ("register", d.RegisterNo), ("entryRange", es.Count == 0 ? "" : $"{es.First().No} – {es.Last().No}"), ("entryDebit", es.Sum(e => e.Debit)),
            ("canCorrect", d.AppliesToDocId == 0 && gl.CorrectedBy(d) == null && d.Origin == "" && d.Kind != GlKind.PurchaseReceipt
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

    static List<Row> JournalLines(GlBook gl, GlDoc d) => gl.EnteredLines(d).Select(l => R(
        ("accountType", l.Type.Text()), ("no", l.No), ("name", l.Name),
        ("account", l.Type == JnlAccType.Customer ? CodeName(gl.M.Contacts.FirstOrDefault(c => c.Name == l.No)?.Cust.No, l.Name)
            : l.Type == JnlAccType.Vendor ? CodeName(gl.M.Contacts.FirstOrDefault(c => c.Name == l.No)?.Vend.No, l.Name) : CodeName(l.No, l.Name)),
        ("page", l.Type == JnlAccType.Customer ? "customer.card" : null), ("customerNo", l.Type == JnlAccType.Customer ? gl.M.Contacts.FirstOrDefault(c => c.Name == l.No)?.Cust.No : null),
        ("memo", l.Memo), ("currency", l.Currency), ("amount", l.Currency == "" ? null : l.Amount), ("debit", l.Debit), ("credit", l.Credit),
        ("appliesTo", l.AppliesTo), ("vat", l.Vat), ("dept", l.Dept), ("project", l.Project))).ToList();

    /// Item lines as entered, and the document totals in the document's currency, computed by the same tax engine call posting used.
    static List<Row> ItemLines(GlBook gl, GlDoc d, Row rec, bool trade, bool sale)
    {
        var m = gl.M;
        var dec = gl.DecimalsOf(d.Currency);
        decimal net = 0, vat = 0;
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
                var amount = Money.Round(Math.Abs(l.Qty) * l.Price, dec);
                var calc = trade ? GlBook.LineTax(d, tax, amount, l.VatBase) : null;
                var lineNet = GlBook.NetOf(calc, amount);
                net += lineNet; vat += calc?.Charged ?? 0;
                rows.Add(R(("type", charge != null ? "附加费（商品）" : "商品"), ("no", l.ChargeNo ?? item?.No), ("description", charge?.Description ?? item?.Name),
                    ("location", m.LocName(d.LocationId)), ("qty", l.Qty), ("unit", item?.Unit), ("price", l.Price), ("lineAmount", amount), ("netAmount", lineNet),
                    ("vatProd", tax == null ? "" : CodeName(tax.VatProd, null)), ("taxCode", tax?.Code), ("lot", l.LotNo ?? l.SerialNo),
                    ("receipt", l.ReceiptIleNo == 0 ? null : gl.Iles[l.ReceiptIleNo - 1].DocNo), ("dept", l.Dept), ("project", l.Project), ("currency", d.Currency)));
            }
        }
        finally { Money.Decimals = keep; }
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
        GlKind.Journal => "Posted General Journal", GlKind.Transfer => "Posted Transfer", GlKind.PurchaseReceipt => "Posted Purchase Receipt", _ => "Posted Item Journal"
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
        var rec = R(("doc", docNo), ("found", rows.Count > 0), ("type", d?.Kind.Text()), ("date", d == null ? null : D(d.Date)),
            ("contact", d == null ? null : gl.M.ContactById(d.ContactId)?.Name), ("docPage", DocPage(d)),
            ("summary", rows.Count == 0 ? $"没有找到单据 {no} 的分录" : d == null ? $"{docNo}（没有单据卡片：成本调整或结转）" : $"{d.No} · {d.Kind.Text()} · {D(d.Date)}"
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
}
