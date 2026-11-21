namespace Ledgerline.Prototypes.GeneralLedger;

/// The data behind page descriptions: GET /api/ui/data/{source}. Read-only; every source wraps the book's existing logic.
/// A list answers { total, rows, totals, ms }: rows are flat objects keyed like the description's columns. Any list takes
/// search, sort, desc, page and pageSize; a record answers { record, lines, ms }. Decimals stay exact (strings in MessagePack).
public static partial class UiData
{
    public delegate object Source(GlBook gl, IQueryCollection q);

    static readonly Dictionary<string, Source> Sources = new()
    {
        ["chart"] = Chart,
        ["gl-entries"] = GlEntries,
        ["trial-balance"] = TrialBalance,
        ["currencies"] = Currencies,
        ["fin-report"] = FinReportRows,
        ["customers"] = Customers,
        ["customer"] = Customer,
        ["customer-entries"] = CustomerEntries,
        ["aged-receivables"] = AgedReceivables,
        ["vendors"] = Vendors,
        ["vendor-entries"] = VendorEntries,
        ["aged-payables"] = AgedPayables,
        // 采购和应付 (UiDataPurchasing.cs)
        ["vendor"] = VendorRecord,
        ["posted-purchase-docs"] = PostedPurchaseDocs,
        ["posted-purchase-doc"] = PostedPurchaseDoc,
        ["vendor-detailed-entries"] = VendorDetailedEntries,
        ["payment-journal-batches"] = PaymentJournalBatches,
        ["purchase-journal-batches"] = PurchaseJournalBatches,
        ["journal-batch-lines"] = JournalBatchLines,
        // 供应商报表 (VendorReports.cs)
        ["vendor-balance-to-date"] = VendorBalanceToDate,
        ["vendor-trial-balance"] = VendorTrialBalance,
        ["vendor-detail-trial-balance"] = VendorDetailTrialBalance,
        ["vendor-payments-on-hold"] = VendorPaymentsOnHold,
        ["vendor-posting-groups"] = VendorPostingGroups,
        ["bank-accounts"] = BankAccountRows,
        // 日记账录入 (UiWriteJournals.cs)
        ["journal-lines"] = JournalLines,
        ["general-journal-batches"] = GeneralJournalBatches,
        ["journal-accounts"] = JournalAccounts,
        ["journal-apply-docs"] = JournalApplyDocs,
        ["documents"] = Documents,
        ["document"] = Document,
        ["navigate"] = Navigate,
        ["correction-preview"] = CorrectionPreview,
        ["items"] = Items,
        ["item"] = ItemRecord,
        ["item-categories"] = ItemCategories,
        ["item-templates"] = ItemTemplates,
        ["item-charges"] = ItemChargeRows,
        ["locations"] = Locations,
        ["item-ledger"] = ItemLedger,
        ["value-entries"] = ValueEntries,
        ["inventory-valuation"] = InventoryValuation,
        ["received-not-invoiced"] = ReceivedNotInvoiced,
        ["landed-cost"] = LandedCost,
        // 未过账采购单据和已过账退货发货 (UiDataPurchDrafts.cs)
        ["purchase-drafts"] = PurchaseDrafts,
        ["purchase-draft"] = PurchaseDraft,
        ["purchase-line-nos"] = PurchaseLineNos,
        ["posted-return-shipments"] = PostedReturnShipments,
        ["posted-return-shipment"] = PostedReturnShipment,
        // 审批 (UiDataApprovals.cs); users = the desktop's current-user choice
        ["users"] = Users,
        ["approval-users"] = ApprovalUsers,
        ["approval-entries"] = ApprovalEntries,
        ["approval-requests"] = ApprovalRequests,
        ["approval-workflows"] = ApprovalWorkflows,
        ["posted-approval-entries"] = PostedApprovalEntries,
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
        // 总账 - 商品分类账关系 (InventoryPosting.cs): the G/L entries of one value entry (valueEntryNo), or of an item's / a location's
        // value entries (item, location: the 存货 - 总账对账 drill-down).
        HashSet<int>? related = null;
        if (int.TryParse(Str(q, "valueEntryNo"), out var vn)) related = gl.Relations().ByValue[vn].ToHashSet();
        else if (Str(q, "item") is { } itemNo || Str(q, "location") is not null)
        {
            var it = Str(q, "item") is { } x ? ItemOf(gl, x).Id : (int?)null;
            var loc = Str(q, "location") is { } ln ? gl.M.Locations.FirstOrDefault(l => l.Name == ln)?.Id ?? -1 : (int?)null;
            var (byValue, _) = gl.Relations();
            related = gl.Values.Where(v => (it == null || v.ItemId == it) && (loc == null || gl.Iles[v.IleNo - 1].LocationId == loc))
                .SelectMany(v => byValue[v.No]).ToHashSet();
        }
        var rows = gl.Entries
            .Where(e => related == null || related.Contains(e.No))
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
        // 附加币种金额 (Additional-Currency Amount): only while the book has an additional reporting currency.
        if (gl.Arc != null)
            foreach (var (row, e) in items.Zip(sorted.Skip((p - 1) * size).Take(size)))
            {
                row["additionalCurrencyAmount"] = e.AddCurrAmount;
                row["acyDebit"] = e.AddCurrAmount > 0 ? e.AddCurrAmount : 0m;
                row["acyCredit"] = e.AddCurrAmount < 0 ? -e.AddCurrAmount : 0m;
            }
        return R(("total", rows.Count), ("rows", items), ("totals", R(("debit", rows.Sum(e => e.Debit)), ("credit", rows.Sum(e => e.Credit)),
            ("amount", rows.Sum(e => e.Debit - e.Credit)))));
    }

    /// 币种 (Currencies): the currency card, the exchange rate in force on the work date, the last adjustment.
    static object Currencies(GlBook gl, IQueryCollection q)
    {
        var m = gl.M; var asOf = gl.WorkDate;
        var rows = m.Currencies.Select(c =>
        {
            var rate = m.ExchRates.Where(r => r.Currency == c.Code && r.StartingDate <= asOf).MaxBy(r => r.StartingDate);
            var adj = gl.ExchAdjRegisters.Where(x => x.Currency == c.Code).Select(x => (DateTime?)x.EndDate).Max();
            return R(("code", c.Code), ("description", c.Description), ("isoCode", c.Code),
                ("exchangeRateDate", D(rate?.StartingDate)), ("exchangeRate", rate?.Rate), ("adjustmentExchRate", rate?.AdjustmentRate),
                ("unrealizedGainsAcc", m.Code(c.UnrealizedGainsAccId)), ("realizedGainsAcc", m.Code(c.RealizedGainsAccId)),
                ("unrealizedLossesAcc", m.Code(c.UnrealizedLossesAccId)), ("realizedLossesAcc", m.Code(c.RealizedLossesAccId)),
                ("amountRoundingPrecision", 1m / (decimal)Math.Pow(10, c.Decimals)), ("applnRoundingPrecision", c.ApplnRoundingPrecision),
                ("emuCurrency", c.EmuCurrency ? "是" : "否"), ("residualGainsAccount", m.Code(c.ResidualGainsAccId)), ("residualLossesAccount", m.Code(c.ResidualLossesAccId)),
                ("additionalReportingCurrency", gl.Arc == c.Code ? "是" : "否"), ("lastDateAdjusted", D(adj)));
        });
        return List(rows, q, ["code", "description"]);
    }

    static object TrialBalance(GlBook gl, IQueryCollection q)
    {
        var asOf = Date(q, "asOf") ?? DateTime.MaxValue;
        // 以附加报告币种显示金额 (BC: Show Amounts in Add. Reporting Currency): the ACY balances instead of LCY.
        var acy = Bool(q, "acy") == true;
        if (acy && gl.Arc == null) throw new ArgumentException("总账设置没有附加报告币种：先在 总账 › 期末 › 调整附加报告币种 里设置");
        var bal = (acy ? gl.AcyBalances(asOf) : gl.Balances(asOf)).Where(kv => kv.Value != 0).OrderBy(kv => gl.M.Acc(kv.Key)?.Code, StringComparer.Ordinal).ToList();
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
        var docsById = DocsById(gl);
        var rows = gl.CvOf(CvSide.Vendor)
            .Where(e => (who == null || e.ContactId == who) && (open == null || e.Open == open) && (doc == null || e.DocNo == doc)
                && (from == null || e.Date >= from) && (to == null || e.Date <= to)
                && (!overdue || Late(e)) && (docType == null || e.DocType == docType)
                && status switch { "open" => e.Open, "closed" => !e.Open, "overdue" => Late(e), _ => true })
            .OrderBy(e => e.No)
            .Select(e =>
            {
                var c = gl.M.ContactById(e.ContactId);
                var doc0 = e.DocId == 0 ? null : docsById.GetValueOrDefault(e.DocId);
                var late = Late(e) ? (asOf - e.DueDate).Days : 0;
                return R(("entryNo", e.No), ("postingDate", D(e.Date)), ("documentType", e.DocType.Text()), ("documentNo", e.DocNo), ("docPage", DocPage(gl.Doc(e.DocNo))),
                    ("vendorNo", c?.Vend.No), ("vendorName", c?.Name), ("description", e.Description), ("externalDocNo", e.ExtDocNo),
                    ("currency", e.Currency), ("amount", e.Amount), ("amountLcy", e.AmountLcy), ("remaining", e.Remaining), ("remainingLcy", e.RemainingLcy),
                    ("dueDate", e.DocType == CvDocType.Payment ? "" : D(e.DueDate)), ("daysOverdue", late > 0 ? late : null),
                    ("open", e.Open ? "未结清" : "已结清"), ("isOpen", e.Open), ("onHold", e.OnHold),
                    ("pmtDiscDate", D(e.PmtDiscDate)), ("remPmtDisc", e.Open && e.PmtDiscDate >= asOf ? e.RemPmtDiscPossible : 0m),
                    ("closedBy", e.ClosedByNo == 0 ? null : e.ClosedByNo), ("closedAt", D(e.ClosedAt)),
                    ("postingGroup", e.PostingGroup), ("reversed", e.Reversed),
                    // 购货供应商编号 (Buy-from Vendor No.) of a document posted to another pay-to vendor; 预付款 (Prepayment).
                    ("buyFromVendorNo", doc0 is { BuyFromId: not null } ? gl.M.ContactById(doc0.BuyFrom)?.Vend.No : c?.Vend.No),
                    ("prepayment", YesNoText(doc0?.PrepaymentOrderNo != null)),
                    // 核销分录 / 撤销核销 / 冲销交易 (Apply Entries, Unapply Entries, Reverse Transaction) on this row.
                    ("appliesToId", e.AppliesToId), ("canApply", e.Open && !e.Reversed),
                    ("canUnapply", !e.Reversed && gl.LatestApplication(e) != 0),
                    ("canReverse", !e.Reversed && e.ReversalOfNo == 0 && doc0?.Kind == GlKind.Journal));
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
            ("contactPage", contact == null ? null : sale || !contact.IsVendor ? "customer.card" : null),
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
        ("page", l.Type == JnlAccType.Customer ? "customer.card" : null), ("customerNo", l.Type == JnlAccType.Customer ? gl.M.Contacts.FirstOrDefault(c => c.Name == l.No)?.Cust.No : null),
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

    // ---------- 存货 ----------
    // Item ledger entries, value entries and the inventory reports, read from the book (nothing is posted here).

    static Item ItemOf(GlBook gl, string? no) => no == null ? throw new ArgumentException("请指定商品编号（no）") : GlOps.FindItem(gl.M, no);

    /// BC's Item Ledger Entry Type (项目分类账分录类型) from the document that posted the entry.
    static string IleType(GlDoc? d, decimal qty) => d?.Kind switch
    {
        GlKind.PurchaseInvoice or GlKind.PurchaseReceipt or GlKind.PurchaseCreditMemo or GlKind.ReturnShipment => "采购",
        GlKind.SalesInvoice or GlKind.SalesCreditMemo or GlKind.SalesShipment or GlKind.SalesReturnReceipt => "销售",
        GlKind.Transfer or GlKind.TransferShipment or GlKind.TransferReceipt => "调拨",
        GlKind.Assembly => qty < 0 ? "组装消耗" : "组装产出",
        _ => qty >= 0 ? "正调整" : "负调整"
    };

    static string IleTypeKey(string text) => text switch { "采购" => "purchase", "销售" => "sale", "调拨" => "transfer", "正调整" => "positiveAdjmt", "组装消耗" => "assemblyConsumption", "组装产出" => "assemblyOutput", _ => "negativeAdjmt" };

    static Dictionary<int, GlDoc> DocsById(GlBook gl) => gl.Docs.GroupBy(d => d.Id).ToDictionary(g => g.Key, g => g.First());

    /// The items list (存货 › 商品) and the item lookups: type / category / blocked filter like the item views (ItemFilter).
    static object Items(GlBook gl, IQueryCollection q)
    {
        var f = GeneralLedger.ItemFilter.From(new() { ["type"] = Str(q, "type") ?? "", ["category"] = Str(q, "category") ?? "", ["blocked"] = Str(q, "blocked") ?? "" });
        var values = gl.ItemValues();
        var m = gl.M;
        return List(f.Apply(gl).OrderBy(i => i.No, StringComparer.Ordinal).Select(i => R(("no", i.No), ("name", i.Name), ("label", $"{i.No} {i.Name}"),
            ("type", i.Type.Text()), ("category", CodeName(i.Category, m.Categories.FirstOrDefault(c => c.Code == i.Category)?.Description)),
            ("baseUnit", i.Unit), ("costingMethod", i.Costing.Text()), ("unitPrice", i.UnitPrice),
            ("inventory", gl.ItemQty(i.Id)), ("value", values.GetValueOrDefault(i.Id)), ("blocked", GeneralLedger.ItemFilter.BlockText(i) is var b && b != "否" ? b : ""))),
            q, ["no", "name"], "value");
    }

    /// Everything the item card shows: the item's fields, its stock and cost figures, and the FactBox counts.
    static object ItemRecord(GlBook gl, IQueryCollection q)
    {
        var i = ItemOf(gl, Str(q, "no"));
        var m = gl.M;
        var asOf = gl.WorkDate;
        string YesNo(bool b) => b ? "是" : "否";
        var iles = gl.ItemIles(i.Id);
        var values = gl.Values.Where(v => v.ItemId == i.Id).ToList();
        var invoiced = gl.InvoicedQtys();
        var y = gl.Stats(i, new DateTime(asOf.Year, 1, 1), asOf);
        var cat = m.Categories.FirstOrDefault(c => c.Code == i.Category);
        var lastPost = iles.Count == 0 ? null : (DateTime?)iles.Max(e => e.Date);
        var rec = R(
            ("no", i.No), ("name", i.Name), ("type", i.Type.Text()), ("baseUnit", i.Unit),
            ("blocked", i.Blocked ? "已冻结" : i.SalesBlocked && i.PurchaseBlocked ? "销售和采购冻结" : i.SalesBlocked ? "销售冻结" : i.PurchaseBlocked ? "采购冻结" : ""),
            ("blockedYesNo", YesNo(i.Blocked)), ("category", CodeName(i.Category, cat?.Description)),
            // 库存
            ("inventory", gl.ItemQty(i.Id)), ("inventoryValue", gl.ItemValue(i.Id)), ("searchDescription", i.Name.ToUpperInvariant()),
            ("netWeight", i.NetWeight), ("grossWeight", i.GrossWeight), ("unitVolume", i.UnitVolume),
            ("lotLines", gl.OnHand(i.Id).Count(x => x.Qty != 0)),
            // 变体 (PurchPricing.cs): how many, and the inventory of each.
            ("variantsCount", GlBook.VariantsOf(i).Count),
            ("inventoryByVariant", GlBook.VariantsOf(i).Count == 0 ? null : string.Join("；", gl.InventoryByVariant(i).OrderBy(x => x.Key, StringComparer.Ordinal)
                .Select(x => $"{(x.Key == "" ? "无变体" : x.Key)} {x.Value.Qty:0.#####}"))),
            // 成本和过账
            ("costingMethod", i.Costing.Text()),
            ("purchVarianceAccount", PurchVarianceText(gl, i)),
            ("standardCost", i.StandardCost), ("unitCost", gl.UnitCost(i)), ("indirectCostPercent", i.IndirectCostPercent),
            ("lastDirectCost", gl.LastDirectCost(i)),
            ("netInvoicedQty", iles.Sum(e => e.FromReceipt ? invoiced.GetValueOrDefault(e.No) : e.Qty)),
            ("costIsAdjusted", YesNo(gl.CostAdjusted(i))), ("costIsPostedToGl", YesNo(gl.CostQueue.All(x => x.ItemId != i.Id))),
            ("genProd", CodeName(i.GenProd, m.GenProdGroups.FirstOrDefault(g => g.Code == i.GenProd)?.Description)),
            ("vatProd", CodeName(i.VatProd, m.VatProdGroups.FirstOrDefault(g => g.Code == i.VatProd)?.Description)),
            ("invGroup", CodeName(i.InvGroup, m.InvGroups.FirstOrDefault(g => g.Code == i.InvGroup)?.Description)),
            ("whtProd", i.WhtProd),
            // 价格和销售
            ("unitPrice", i.UnitPrice), ("priceProfitCalc", i.PriceCalc.Text()), ("profitPercent", gl.ShownProfitPercent(i)),
            ("priceForSales", gl.EffectivePrice(i)), ("salesBlocked", YesNo(i.SalesBlocked)),
            // 补货
            ("purchasingBlocked", YesNo(i.PurchaseBlocked)),
            // 计量单位 (ItemUoms.cs): the defaults of purchase / sales lines
            ("purchUnitOfMeasure", i.PurchUom == "" ? i.Unit : i.PurchUom), ("salesUnitOfMeasure", i.SalesUom == "" ? i.Unit : i.SalesUom),
            // 商品跟踪
            ("trackingCode", i.Tracking.Text()),
            // FactBox: statistics this year (to the work date) and counts
            ("asOf", D(asOf)), ("year", asOf.Year), ("salesThisYear", y.Sales), ("cogsThisYear", y.Cogs), ("profitThisYear", y.Profit),
            ("qtySoldThisYear", y.QtySold), ("qtyBoughtThisYear", y.QtyBought),
            ("ileCount", iles.Count), ("valueEntryCount", values.Count), ("lastPostingDate", D(lastPost)),
            ("pendingAdjustments", gl.PendingAdjustments([i.Id]).Count));
        return R(("record", rec), ("lines", ItemUomRows(gl, i)));
    }

    static object ItemCategories(GlBook gl, IQueryCollection q)
    {
        var (direct, total) = gl.M.CategoryCounts();
        var tree = gl.M.CategoryTree();
        var rows = tree.Select((x, k) => R(("code", x.Cat.Code), ("description", x.Cat.Description), ("parent", x.Cat.Parent), ("indent", x.Depth),
            ("heading", k + 1 < tree.Count && tree[k + 1].Depth > x.Depth),
            ("items", direct.GetValueOrDefault(x.Cat.Code)), ("itemsIncludingChildren", total.GetValueOrDefault(x.Cat.Code))));
        return List(rows, q, ["code", "description"]);
    }

    static object ItemTemplates(GlBook gl, IQueryCollection q)
    {
        var m = gl.M;
        var rows = m.Templates.OrderBy(t => t.Code, StringComparer.Ordinal).Select(t => R(("code", t.Code),
            ("category", CodeName(t.Category, m.Categories.FirstOrDefault(c => c.Code == t.Category)?.Description)), ("costingMethod", t.Costing.Text()),
            ("genProd", t.GenProd), ("invGroup", t.InvGroup), ("vatProd", t.VatProd),
            ("items", m.Items.Count(i => i.Category == t.Category && i.Costing == t.Costing && i.GenProd == t.GenProd && i.InvGroup == t.InvGroup && i.VatProd == t.VatProd))));
        return List(rows, q, ["code", "category"]);
    }

    static object ItemChargeRows(GlBook gl, IQueryCollection q)
    {
        var m = gl.M;
        var assigned = gl.Values.Where(v => v.ChargeNo != null).GroupBy(v => v.ChargeNo!).ToDictionary(g => g.Key, g => g.Sum(v => v.Amount));
        var rows = m.ItemCharges.Select(c => R(("no", c.No), ("description", c.Description),
            ("genProd", CodeName(c.GenProd, m.GenProdGroups.FirstOrDefault(g => g.Code == c.GenProd)?.Description)),
            ("vatProd", CodeName(c.VatProd, m.VatProdGroups.FirstOrDefault(g => g.Code == c.VatProd)?.Description)),
            ("assigned", assigned.GetValueOrDefault(c.No))));
        return List(rows, q, ["no", "description"], "assigned");
    }

    static object Locations(GlBook gl, IQueryCollection q)
    {
        // 库位强制 / 默认库位 / 库位数 (UiWarehouse.cs).
        return List(LocationRows(gl), q, ["code", "name"]);
    }

    /// Large: filtered and sorted on the entries, only the asked page becomes rows (like gl-entries).
    static object ItemLedger(GlBook gl, IQueryCollection q)
    {
        DateTime? from = Date(q, "from"), to = Date(q, "to");
        string? doc = Str(q, "doc"), s = Str(q, "search"), sort = Str(q, "sort"), type = Str(q, "entryType"), loc = Str(q, "location");
        var item = Str(q, "item") is { } no ? ItemOf(gl, no) : null;
        var locId = loc == null ? (int?)null : gl.M.Locations.FirstOrDefault(l => l.Name == loc)?.Id ?? -1;
        int? only = int.TryParse(Str(q, "entryNo"), out var en) ? en : null;
        // entries=1,2,3: the entries of one document line (商品追踪行 on a posted receipt / invoice line).
        var among = Str(q, "entries") is { Length: > 0 } el ? el.Split(',', '，').Select(x => int.TryParse(x.Trim(), out var k) ? k : 0).ToHashSet() : null;
        // 变体代码 filter (PurchPricing.cs): "-" = entries without a variant.
        var variant = Str(q, "variant") is { } vf ? vf == "-" ? "" : vf : null;
        var docs = DocsById(gl);
        var items = gl.M.Items.ToDictionary(i => i.Id);
        GlDoc? DocOf(Ile e) => docs.GetValueOrDefault(e.DocId);
        var rows = (item == null ? (IEnumerable<Ile>)gl.Iles : gl.ItemIles(item.Id))
            .Where(e => (from == null || e.Date >= from) && (to == null || e.Date <= to) && (doc == null || e.DocNo == doc) && (locId == null || e.LocationId == locId)
                && (only == null || e.No == only) && (among == null || among.Contains(e.No)) && (variant == null || (e.VariantCode ?? "") == variant))
            .Where(e => type == null || IleTypeKey(IleType(DocOf(e), e.Qty)) == type)
            .Where(e => s == null || e.DocNo.Contains(s, StringComparison.OrdinalIgnoreCase)
                || items.GetValueOrDefault(e.ItemId)?.Name.Contains(s, StringComparison.OrdinalIgnoreCase) == true
                || items.GetValueOrDefault(e.ItemId)?.No.Contains(s, StringComparison.OrdinalIgnoreCase) == true
                || (e.LotNo ?? e.SerialNo ?? "").Contains(s, StringComparison.OrdinalIgnoreCase))
            .ToList();
        var ids = rows.Select(e => e.No).ToHashSet();
        var vals = gl.Values.Where(v => ids.Contains(v.IleNo)).GroupBy(v => v.IleNo)
            .ToDictionary(g => g.Key, g => (Exp: g.Sum(v => v.ExpectedAmount), Act: g.Sum(v => v.Amount - v.ExpectedAmount), Inv: g.Sum(v => v.InvoicedQty)));
        decimal Invoiced(Ile e) => e.FromReceipt ? vals.GetValueOrDefault(e.No).Inv : e.Qty;
        // 剩余数量 / 未结 (ItemJournals.cs RemainingQtys), worked out for the items on the page only.
        Dictionary<int, decimal>? remaining = null;
        IEnumerable<Ile> sorted = sort switch
        {
            null or "entryNo" => rows.OrderBy(e => e.No),
            "postingDate" => rows.OrderBy(e => e.Date).ThenBy(e => e.No),
            "documentNo" => rows.OrderBy(e => e.DocNo, StringComparer.Ordinal).ThenBy(e => e.No),
            "itemNo" => rows.OrderBy(e => items.GetValueOrDefault(e.ItemId)?.No, StringComparer.Ordinal).ThenBy(e => e.No),
            "quantity" => rows.OrderBy(e => e.Qty).ThenBy(e => e.No),
            "costAmountActual" => rows.OrderBy(e => vals.GetValueOrDefault(e.No).Act).ThenBy(e => e.No),
            _ => throw new ArgumentException($"不能按这一列排序：{sort}")
        };
        if (Bool(q, "desc") == true) sorted = sorted.Reverse();
        var size = Math.Clamp(int.TryParse(Str(q, "pageSize"), out var z) ? z : 200, 1, 1000);
        var p = Math.Max(1, int.TryParse(Str(q, "page"), out var pp) ? pp : 1);
        var pageIles = sorted.Skip((p - 1) * size).Take(size).ToList();
        remaining = pageIles.Select(e => e.ItemId).Distinct().SelectMany(id => gl.RemainingQtys(id)).ToDictionary(kv => kv.Key, kv => kv.Value);
        var page = pageIles.Select(e =>
        {
            var d = DocOf(e);
            var it = items.GetValueOrDefault(e.ItemId);
            var rem = remaining.GetValueOrDefault(e.No);
            var v = vals.GetValueOrDefault(e.No);
            return R(("entryNo", e.No), ("postingDate", D(e.Date)), ("entryType", IleType(d, e.Qty)), ("documentType", gl.DocTypeText(d)), ("documentNo", e.DocNo),
                ("docPage", DocPage(d)), ("itemNo", it?.No), ("description", it?.Name), ("location", gl.M.LocName(e.LocationId)),
                ("lotNo", e.LotNo), ("serialNo", e.SerialNo), ("expirationDate", D(e.Expiry)),
                ("quantity", e.Qty), ("invoicedQuantity", Invoiced(e)), ("unit", it?.Unit),
                ("costAmountExpected", v.Exp), ("costAmountActual", v.Act), ("costAmount", v.Exp + v.Act),
                ("completelyInvoiced", Invoiced(e) == e.Qty ? "是" : "否"), ("account", gl.M.AccLabel(e.InvAccountId)), ("sourceCode", e.SourceCode),
                ("remainingQuantity", rem), ("open", rem != 0 ? "是" : "否"),
                // 来源类型 / 来源编号 (Source Type / No.): the buy-from vendor of a purchase (not its pay-to vendor), the customer of a sale.
                ("sourceType", SourceOf(gl, d).Type), ("sourceNo", SourceOf(gl, d).No), ("variantCode", e.VariantCode));
        }).ToList();
        return R(("total", rows.Count), ("rows", page), ("totals", R(("quantity", rows.Sum(e => e.Qty)), ("invoicedQuantity", rows.Sum(Invoiced)),
            ("costAmountExpected", rows.Sum(e => vals.GetValueOrDefault(e.No).Exp)), ("costAmountActual", rows.Sum(e => vals.GetValueOrDefault(e.No).Act)))));
    }

    static (string? Type, string? No) SourceOf(GlBook gl, GlDoc? d)
    {
        if (d == null || gl.M.ContactById(d.BuyFrom) is not { } c) return (null, null);
        return d.Kind switch
        {
            GlKind.PurchaseInvoice or GlKind.PurchaseCreditMemo or GlKind.PurchaseReceipt or GlKind.ReturnShipment => ("供应商", c.Vend.No),
            GlKind.SalesInvoice or GlKind.SalesCreditMemo or GlKind.SalesShipment or GlKind.SalesReturnReceipt => ("客户", c.Cust.No),
            _ => (null, null)
        };
    }

    /// Large: like item-ledger. Filter by item, item ledger entry, document (the value entry's or its item ledger entry's).
    static object ValueEntries(GlBook gl, IQueryCollection q)
    {
        DateTime? from = Date(q, "from"), to = Date(q, "to");
        string? doc = Str(q, "doc"), s = Str(q, "search"), sort = Str(q, "sort");
        var item = Str(q, "item") is { } no ? ItemOf(gl, no) : null;
        int? ile = int.TryParse(Str(q, "itemLedgerEntryNo"), out var n) ? n : null;
        var kind = Str(q, "kind");
        var docs = DocsById(gl);
        var docsByNo = gl.Docs.GroupBy(d => d.No).ToDictionary(g => g.Key, g => g.First());
        var items = gl.M.Items.ToDictionary(i => i.Id);
        // 存货 - 总账对账 drill-down (reconRow, location) and 总账 - 商品分类账关系 (glEntryNo), InventoryPosting.cs.
        var reconAccs = Str(q, "reconRow") is { } rr ? gl.ReconRowAccounts(rr).ToHashSet() : null;
        var loc = Str(q, "location") is { } ln ? gl.M.Locations.FirstOrDefault(l => l.Name == ln)?.Id ?? -1 : (int?)null;
        var byGl = int.TryParse(Str(q, "glEntryNo"), out var gn) ? gl.Relations().ByGl[gn].ToHashSet() : null;
        var pending = gl.PendingNos();
        var rows = gl.Values
            .Where(v => (item == null || v.ItemId == item.Id) && (ile == null || v.IleNo == ile) && (from == null || v.Date >= from) && (to == null || v.Date <= to))
            .Where(v => (reconAccs == null || gl.IntendedGl(v).Any(x => reconAccs.Contains(x.Acc))) && (loc == null || gl.Iles[v.IleNo - 1].LocationId == loc) && (byGl == null || byGl.Contains(v.No)))
            .Where(v => doc == null || v.DocNo == doc || gl.Iles[v.IleNo - 1].DocNo == doc)
            .Where(v => kind switch { "adjustment" => v.IsAdjustment, "charge" => v.ChargeNo != null, "expected" => v.ExpectedAmount != 0,
                "variance" => v.EntryType == ValueEntryType.Variance, "revaluation" => v.EntryType == ValueEntryType.Revaluation,
                "notPosted" => pending.Contains(v.No), _ => true })
            .Where(v => s == null || v.DocNo.Contains(s, StringComparison.OrdinalIgnoreCase) || items.GetValueOrDefault(v.ItemId)?.Name.Contains(s, StringComparison.OrdinalIgnoreCase) == true
                || items.GetValueOrDefault(v.ItemId)?.No.Contains(s, StringComparison.OrdinalIgnoreCase) == true || (v.ChargeNo ?? "").Contains(s, StringComparison.OrdinalIgnoreCase))
            .ToList();
        IEnumerable<ValueEntry> sorted = sort switch
        {
            null or "entryNo" => rows.OrderBy(v => v.No),
            "postingDate" => rows.OrderBy(v => v.Date).ThenBy(v => v.No),
            "documentNo" => rows.OrderBy(v => v.DocNo, StringComparer.Ordinal).ThenBy(v => v.No),
            "itemNo" => rows.OrderBy(v => items.GetValueOrDefault(v.ItemId)?.No, StringComparer.Ordinal).ThenBy(v => v.No),
            "itemLedgerEntryNo" => rows.OrderBy(v => v.IleNo).ThenBy(v => v.No),
            "costAmountActual" => rows.OrderBy(v => v.ActualAmount).ThenBy(v => v.No),
            _ => throw new ArgumentException($"不能按这一列排序：{sort}")
        };
        if (Bool(q, "desc") == true) sorted = sorted.Reverse();
        var size = Math.Clamp(int.TryParse(Str(q, "pageSize"), out var z) ? z : 200, 1, 1000);
        var p = Math.Max(1, int.TryParse(Str(q, "page"), out var pp) ? pp : 1);
        // 销售金额（实际）(Sales Amount (Actual)): a sales line's net amount (LCY) on the value entry that posted its item ledger entry; minus on a credit memo.
        var firstValue = gl.Values.Where(v => !v.IsAdjustment).GroupBy(v => v.IleNo).ToDictionary(g => g.Key, g => g.First().No);
        var salesAmount = new Dictionary<int, decimal>();
        foreach (var sd in gl.Docs.Where(x => x.Posted && x.Kind is GlKind.SalesInvoice or GlKind.SalesCreditMemo))
            foreach (var l in sd.Lines.Where(x => x.IleNo != 0 && firstValue.ContainsKey(x.IleNo)))
                salesAmount[firstValue[l.IleNo]] = salesAmount.GetValueOrDefault(firstValue[l.IleNo]) + (sd.Kind == GlKind.SalesInvoice ? l.NetAmount : -l.NetAmount);
        var page = sorted.Skip((p - 1) * size).Take(size).Select(v =>
        {
            var e = gl.Iles[v.IleNo - 1];
            var d = docsByNo.GetValueOrDefault(v.DocNo) ?? docs.GetValueOrDefault(e.DocId);
            var it = items.GetValueOrDefault(v.ItemId);
            var valued = v.InvoicedQty != 0 ? v.InvoicedQty : v.IleQty;
            return R(("entryNo", v.No), ("postingDate", D(v.Date)), ("valuationDate", D(v.ValuationDate)), ("itemLedgerEntryType", IleType(docs.GetValueOrDefault(e.DocId), e.Qty)),
                ("entryType", v.EntryType.Text()), ("entryTypeKey", v.EntryType.Key()), ("adjustment", v.IsAdjustment ? "是" : "否"), ("isAdjustment", v.IsAdjustment),
                ("documentType", docsByNo.ContainsKey(v.DocNo) ? gl.DocTypeText(d) : v.IsAdjustment ? "成本调整" : v.EntryType == ValueEntryType.Revaluation ? "重估" : null), ("documentNo", v.DocNo),
                ("docPage", DocPage(docsByNo.GetValueOrDefault(v.DocNo))), ("itemNo", it?.No), ("description", it?.Name), ("location", gl.M.LocName(e.LocationId)),
                ("itemLedgerEntryQuantity", v.IleQty), ("invoicedQuantity", v.InvoicedQty), ("valuedQuantity", valued),
                // BC: Cost per Unit = the actual cost of an invoiced entry, else its expected cost, over the valued quantity.
                ("costPerUnit", valued == 0 ? null : Math.Round((v.InvoicedQty != 0 ? v.ActualAmount : v.ExpectedAmount) / valued, 4, MidpointRounding.AwayFromZero)),
                ("salesAmountActual", salesAmount.GetValueOrDefault(v.No)),
                ("costAmountExpected", v.ExpectedAmount), ("costAmountActual", v.ActualAmount),
                // 成本金额（非存货）: no non-inventoriable costs (BC: assembly resources / services) are valued in this prototype.
                ("costAmountNonInvtbl", 0m),
                ("costPostedToGl", GlBook.CostPostedToGl(v, pending)), ("expectedCostPostedToGl", GlBook.ExpectedCostPostedToGl(v, pending)), ("expectedCost", v.ExpectedCost ? "是" : "否"),
                ("itemChargeNo", v.ChargeNo), ("itemLedgerEntryNo", v.IleNo), ("account", gl.M.AccLabel(v.InvAccountId)), ("sourceCode", v.SourceCode),
                ("variantCode", v.VariantCode ?? e.VariantCode));
        }).ToList();
        return R(("total", rows.Count), ("rows", page), ("totals", R(("costAmountExpected", rows.Sum(v => v.ExpectedAmount)), ("costAmountActual", rows.Sum(v => v.ActualAmount)),
            ("costPostedToGl", rows.Sum(v => GlBook.CostPostedToGl(v, pending))), ("expectedCostPostedToGl", rows.Sum(v => GlBook.ExpectedCostPostedToGl(v, pending))),
            ("itemLedgerEntryQuantity", rows.Sum(v => v.IleQty)), ("invoicedQuantity", rows.Sum(v => v.InvoicedQty)))));
    }

    /// 存货估价 (BC report 1001 Inventory Valuation): per item, at the starting date, increases and decreases in the period, and at the ending date.
    /// Quantity by item ledger entry date, value by value entry posting date (its total = 期末价值 here).
    static object InventoryValuation(GlBook gl, IQueryCollection q)
    {
        var asOf = Date(q, "asOf") ?? gl.WorkDate;
        var start = Date(q, "from");
        if (start > asOf) throw new ArgumentException("起始日期晚于结束日期");
        // 按变体细分 (Breakdown by Variants, PurchPricing.cs): one row per item and variant.
        if (Bool(q, "byVariant") == true) return InventoryValuationByVariant(gl, q, asOf, start);
        var end = gl.InventoryValuation(asOf).ToDictionary(r => r.Item.Id);
        var before = start is { } f ? gl.InventoryValuation(f.AddDays(-1)).ToDictionary(r => r.Item.Id) : new Dictionary<int, ValuationRow>();
        var inbound = new Dictionary<int, (decimal Qty, decimal Value)>();
        var outbound = new Dictionary<int, (decimal Qty, decimal Value)>();
        bool In(DateTime d) => (start == null || d >= start) && d <= asOf;
        foreach (var e in gl.Iles.Where(e => In(e.Date)))
        {
            var t = e.Qty >= 0 ? inbound : outbound;
            var x = t.GetValueOrDefault(e.ItemId);
            t[e.ItemId] = (x.Qty + Math.Abs(e.Qty), x.Value);
        }
        foreach (var v in gl.Values.Where(v => In(v.Date)))
        {
            var t = gl.Iles[v.IleNo - 1].Qty >= 0 ? inbound : outbound;
            var x = t.GetValueOrDefault(v.ItemId);
            t[v.ItemId] = (x.Qty, x.Value + (t == inbound ? v.Amount : -v.Amount));
        }
        var ids = end.Keys.Union(before.Keys).Union(inbound.Keys).Union(outbound.Keys).ToHashSet();
        var rows = gl.M.Items.Where(i => ids.Contains(i.Id)).OrderBy(i => i.No, StringComparer.Ordinal).Select(i =>
        {
            var b = before.GetValueOrDefault(i.Id);
            var e = end.GetValueOrDefault(i.Id);
            var inc = inbound.GetValueOrDefault(i.Id);
            var dec = outbound.GetValueOrDefault(i.Id);
            return R(("no", i.No), ("description", i.Name), ("unit", i.Unit), ("costingMethod", i.Costing.Text()),
                ("startQty", b?.Qty ?? 0), ("startValue", b?.Total ?? 0), ("incQty", inc.Qty), ("incValue", inc.Value), ("decQty", dec.Qty), ("decValue", dec.Value),
                ("endQty", e?.Qty ?? 0), ("endValue", e?.Total ?? 0), ("expected", e?.Expected ?? 0), ("actual", e?.Actual ?? 0), ("invoicedQty", e?.InvoicedQty ?? 0),
                ("asOf", D(asOf)), ("from", D(start)));
        }).Where(r => new[] { "startQty", "startValue", "incQty", "incValue", "decQty", "decValue", "endQty", "endValue" }.Any(k => r[k] is decimal d && d != 0));
        return List(rows, q, ["no", "description"], "startValue", "incValue", "decValue", "endValue", "expected", "actual");
    }

    static object ReceivedNotInvoiced(GlBook gl, IQueryCollection q)
    {
        var asOf = Date(q, "asOf") ?? gl.WorkDate;
        var rows = gl.ReceivedNotInvoiced(asOf).Select(r =>
        {
            var it = gl.M.ItemById(r.Ile.ItemId);
            var c = gl.M.ContactById(r.Doc.BuyFrom);
            return R(("receipt", r.Doc.No), ("docPage", DocPage(r.Doc)), ("date", D(r.Ile.Date)), ("vendorNo", c?.Vend.No), ("vendor", c?.Name),
                ("itemNo", it?.No), ("item", it?.Name), ("itemLedgerEntryNo", r.Ile.No), ("location", gl.M.LocName(r.Ile.LocationId)),
                ("quantity", r.Qty), ("invoicedQuantity", r.Invoiced), ("quantityNotInvoiced", r.Open), ("unit", it?.Unit), ("expectedCost", r.ExpectedOpen),
                ("asOf", D(asOf)));
        });
        return List(rows, q, ["receipt", "vendor", "item", "itemNo"], "expectedCost");
    }

    static object LandedCost(GlBook gl, IQueryCollection q)
    {
        var names = gl.M.ItemCharges.ToDictionary(c => c.No, c => c.Description);
        var rows = gl.LandedCosts(Str(q, "doc")).Select(r =>
        {
            var it = gl.M.ItemById(r.Ile.ItemId);
            return R(("doc", r.Doc.No), ("docPage", DocPage(r.Doc)), ("docType", gl.DocTypeText(r.Doc)), ("date", D(r.Ile.Date)), ("itemLedgerEntryNo", r.Ile.No),
                ("itemNo", it?.No), ("item", it?.Name), ("quantity", r.Ile.Qty), ("unit", it?.Unit),
                ("goods", r.Goods), ("expectedPart", r.ExpectedPart), ("charges", r.Charges.Values.Sum()),
                ("chargeDetail", string.Join("；", r.Charges.Select(kv => $"{names.GetValueOrDefault(kv.Key, kv.Key)} {kv.Value:0.##}"))),
                ("total", r.Total), ("unitCost", r.Ile.Qty == 0 ? 0 : Math.Round(r.Total / r.Ile.Qty, 4, MidpointRounding.AwayFromZero)),
                ("laterAdjustments", r.Adjust));
        });
        return List(rows, q, ["doc", "item", "itemNo", "chargeDetail"], "goods", "expectedPart", "charges", "total", "laterAdjustments");
    }
}
