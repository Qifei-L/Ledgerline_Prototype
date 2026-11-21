namespace Ledgerline.Prototypes.GeneralLedger;

/// 总账's data sources: the chart of accounts with balances, G/L entries, the trial balance, currencies and the financial report rows.
///   chart?from=&to=, gl-entries?from=&to=&account=&doc=, trial-balance?asOf=, currencies, fin-report?name=&from=&to=
public static partial class UiData
{
    public static void RegisterGl()
    {
        Sources["chart"] = Chart;
        Sources["gl-entries"] = GlEntries;
        Sources["trial-balance"] = TrialBalance;
        Sources["currencies"] = Currencies;
        Sources["fin-report"] = FinReportRows;
    }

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
}
