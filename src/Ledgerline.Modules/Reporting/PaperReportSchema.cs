using System.Text.Json.Serialization;
using Ledgerline.Modules.Gl;
using Ledgerline.Modules.Inventory;

namespace Ledgerline.Modules.Reporting;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum PaperReportRowKind
{
    Heading = 0,
    Account = 1,
    Subtotal = 2,
    GrandTotal = 3,
    Blank = 4
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum PaperReportColAlign
{
    Left = 0,
    Right = 1,
    Center = 2
}

public sealed record PaperReportMetaItem(
    string Label,
    string Value);

public sealed record PaperReportColumn(
    string Key,
    string Label,
    PaperReportColAlign Align = PaperReportColAlign.Right,
    string? Width = null,
    bool GroupSeparator = false);

public sealed record PaperReportCell(
    string Text,
    bool IsNumeric = false,
    bool IsNegative = false,
    bool Bold = false,
    bool GroupSeparator = false,
    string? DrillHref = null);

public sealed record PaperReportRow(
    PaperReportRowKind Kind,
    string? Code,
    string Label,
    IReadOnlyList<PaperReportCell> Cells,
    int Indent = 0,
    string? SectionKey = null,
    string? DrillHref = null,
    bool Bold = false);

/// <summary>
/// Unified read-only JSON-serializable paper report document (Template #6).
/// Every built-in financial statement, statutory subledger report, and custom Financial Report Designer
/// evaluation compiles into this immutable schema for Big-4/Xero paper rendering and Print/PDF.
/// </summary>
public sealed record PaperReportDocument(
    string Title,
    string CompanyName,
    string PeriodLabel,
    string Currency,
    IReadOnlyList<PaperReportMetaItem> MetaItems,
    IReadOnlyList<PaperReportColumn> Columns,
    IReadOnlyList<PaperReportRow> Rows,
    string FooterLeft,
    string FooterRight,
    string? EmptyMessage = null);

/// <summary>
/// Pure read-only builders converting evaluated GL, Subledger, Tax, and Custom Financial Report
/// definitions into PaperReportDocument JSON payloads.
/// </summary>
public static class PaperReportBuilder
{
    private static string Fmt(decimal v, bool blankZero = false) =>
        blankZero && v == 0m ? "" : v.ToString("N2");

    private static PaperReportCell Num(decimal v, bool blankZero = false, bool bold = false, bool sep = false) =>
        new(Fmt(v, blankZero), IsNumeric: true, IsNegative: v < 0m, Bold: bold, GroupSeparator: sep);

    private static PaperReportCell Txt(string? text, bool bold = false, bool sep = false, string? drillHref = null) =>
        new(text ?? "", IsNumeric: false, IsNegative: false, Bold: bold, GroupSeparator: sep, DrillHref: drillHref);

    /// <summary>
    /// Bridges a structured FinReportDefinition evaluation into a read-only PaperReportDocument.
    /// </summary>
    public static PaperReportDocument FromEvaluatedFinReport(
        EvaluatedFinReport eval,
        FinReportDefinition? definition,
        string companyName,
        string currency)
    {
        var cols = new List<PaperReportColumn>
        {
            new("row_no", "Row", PaperReportColAlign.Left, "84px"),
            new("desc", "Description", PaperReportColAlign.Left),
        };
        for (int i = 0; i < eval.ColumnHeaders.Count; i++)
            cols.Add(new($"c{i}", eval.ColumnHeaders[i], PaperReportColAlign.Right, "140px", GroupSeparator: i == 0));

        var rows = new List<PaperReportRow>();
        var lastTotalIdx = -1;
        for (int i = eval.Rows.Count - 1; i >= 0; i--)
        {
            if (eval.Rows[i].RowType is FinReportRowType.Formula or FinReportRowType.Totaling)
            {
                lastTotalIdx = i;
                break;
            }
        }

        for (int idx = 0; idx < eval.Rows.Count; idx++)
        {
            var r = eval.Rows[idx];
            var kind = r.RowType switch
            {
                FinReportRowType.Heading => PaperReportRowKind.Heading,
                FinReportRowType.Blank => PaperReportRowKind.Blank,
                FinReportRowType.Formula or FinReportRowType.Totaling when idx == lastTotalIdx && r.Bold => PaperReportRowKind.GrandTotal,
                FinReportRowType.Formula or FinReportRowType.Totaling => PaperReportRowKind.Subtotal,
                _ => PaperReportRowKind.Account
            };

            var cells = new List<PaperReportCell>();
            if (kind is PaperReportRowKind.Account or PaperReportRowKind.Subtotal or PaperReportRowKind.GrandTotal)
            {
                for (int c = 0; c < r.Values.Count; c++)
                    cells.Add(Num(r.Values[c], blankZero: kind == PaperReportRowKind.Account, bold: r.Bold, sep: c == 0));
            }

            rows.Add(new PaperReportRow(
                Kind: kind,
                Code: r.RowNo,
                Label: r.Description,
                Cells: cells,
                Indent: kind == PaperReportRowKind.Account ? 1 : 0,
                Bold: r.Bold));
        }

        var meta = new List<PaperReportMetaItem>
        {
            new("Report Code", eval.Code),
            new("Currency", currency),
        };
        if (definition != null && !string.IsNullOrWhiteSpace(definition.Description))
            meta.Add(new("Notes", definition.Description));

        return new PaperReportDocument(
            Title: eval.Name.ToUpperInvariant(),
            CompanyName: companyName,
            PeriodLabel: $"{eval.FromDate:yyyy-MM-dd} to {eval.ToDate:yyyy-MM-dd}",
            Currency: currency,
            MetaItems: meta,
            Columns: cols,
            Rows: rows,
            FooterLeft: $"Generated by Ledgerline · Book: {companyName}",
            FooterRight: $"Definition: {eval.Code} · {eval.Rows.Count} rows",
            EmptyMessage: "No rows defined in this financial report.");
    }

    public static PaperReportDocument FromTrialBalance(TrialBalanceReport tb, string companyName)
    {
        var cols = new List<PaperReportColumn>
        {
            new("code", "Account No.", PaperReportColAlign.Left, "104px"),
            new("name", "Account Name", PaperReportColAlign.Left),
            new("open", "Opening", PaperReportColAlign.Right, "130px"),
            new("dr", "Period Debit", PaperReportColAlign.Right, "130px", GroupSeparator: true),
            new("cr", "Period Credit", PaperReportColAlign.Right, "130px"),
            new("close", "Closing Balance", PaperReportColAlign.Right, "140px", GroupSeparator: true),
        };

        var rows = new List<PaperReportRow>();
        foreach (var r in tb.Rows)
        {
            var href = $"/reports/detail-ledger?accountId={r.AccountId}";
            rows.Add(new PaperReportRow(
                Kind: PaperReportRowKind.Account,
                Code: r.AccountCode,
                Label: r.AccountName,
                DrillHref: href,
                Cells:
                [
                    Num(r.OpeningBalance, blankZero: false),
                    Num(r.PeriodDebit, blankZero: true, sep: true),
                    Num(r.PeriodCredit, blankZero: true),
                    Num(r.ClosingBalance, blankZero: false, bold: true, sep: true),
                ]));
        }

        rows.Add(new PaperReportRow(
            Kind: PaperReportRowKind.GrandTotal,
            Code: null,
            Label: $"TOTAL ({tb.Rows.Count} accounts)",
            Bold: true,
            Cells:
            [
                Num(tb.Rows.Sum(x => x.OpeningBalance), bold: true),
                Num(tb.Rows.Sum(x => x.PeriodDebit), bold: true, sep: true),
                Num(tb.Rows.Sum(x => x.PeriodCredit), bold: true),
                Num(tb.Rows.Sum(x => x.ClosingBalance), bold: true, sep: true),
            ]));

        var balanced = tb.TotalClosingDebit == tb.TotalClosingCredit;
        return new PaperReportDocument(
            Title: "TRIAL BALANCE",
            CompanyName: companyName,
            PeriodLabel: $"{tb.FromDate?.ToString("yyyy-MM-dd") ?? "—"} to {tb.ToDate?.ToString("yyyy-MM-dd") ?? "—"}",
            Currency: tb.Currency,
            MetaItems:
            [
                new("Closing Dr", tb.TotalClosingDebit.ToString("N2")),
                new("Closing Cr", tb.TotalClosingCredit.ToString("N2")),
            ],
            Columns: cols,
            Rows: rows,
            FooterLeft: $"Generated by Ledgerline · Book: {companyName}",
            FooterRight: balanced
                ? "Status: Balanced (Dr = Cr)"
                : $"Out of Balance: {(tb.TotalClosingDebit - tb.TotalClosingCredit):N2}",
            EmptyMessage: "No activity in period.");
    }

    public static PaperReportDocument FromFinancialStatement(FinancialStatementReport stmt, string companyName)
    {
        var cols = new List<PaperReportColumn>
        {
            new("code", "Account No.", PaperReportColAlign.Left, "110px"),
            new("name", "Description", PaperReportColAlign.Left),
            new("amt", $"Amount ({stmt.Currency})", PaperReportColAlign.Right, "160px", GroupSeparator: true),
        };

        var rows = new List<PaperReportRow>();
        foreach (var sec in stmt.Sections)
        {
            rows.Add(new PaperReportRow(
                Kind: PaperReportRowKind.Heading,
                Code: null,
                Label: sec.Title,
                SectionKey: sec.Key,
                Cells: []));

            foreach (var acc in sec.Accounts)
            {
                rows.Add(new PaperReportRow(
                    Kind: PaperReportRowKind.Account,
                    Code: acc.AccountCode,
                    Label: acc.AccountName,
                    Indent: 1,
                    SectionKey: sec.Key,
                    DrillHref: $"/reports/detail-ledger?accountId={acc.AccountId}",
                    Cells: [Num(acc.Amount, sep: true)]));
            }

            rows.Add(new PaperReportRow(
                Kind: PaperReportRowKind.Subtotal,
                Code: null,
                Label: $"Total {sec.Title}",
                SectionKey: sec.Key,
                Bold: true,
                Cells: [Num(sec.Subtotal, bold: true, sep: true)]));
        }

        rows.Add(new PaperReportRow(
            Kind: PaperReportRowKind.GrandTotal,
            Code: null,
            Label: stmt.SummaryLabel,
            Bold: true,
            Cells: [Num(stmt.SummaryAmount, bold: true, sep: true)]));

        var meta = new List<PaperReportMetaItem> { new("Currency", stmt.Currency) };
        if (stmt.BalanceCheckDiff.HasValue)
            meta.Add(new("A = L + E Check", stmt.BalanceCheckDiff.Value == 0m ? "Balanced" : $"Diff {stmt.BalanceCheckDiff.Value:N2}"));

        var period = string.Equals(stmt.Kind, "BS", StringComparison.OrdinalIgnoreCase)
            ? $"As of {stmt.ToDate:yyyy-MM-dd}"
            : $"{stmt.FromDate:yyyy-MM-dd} to {stmt.ToDate:yyyy-MM-dd}";

        return new PaperReportDocument(
            Title: stmt.Title.ToUpperInvariant(),
            CompanyName: companyName,
            PeriodLabel: period,
            Currency: stmt.Currency,
            MetaItems: meta,
            Columns: cols,
            Rows: rows,
            FooterLeft: $"Generated by Ledgerline · Book: {companyName}",
            FooterRight: $"{stmt.SummaryLabel}: {stmt.SummaryAmount:N2} {stmt.Currency}",
            EmptyMessage: "No balances in period.");
    }

    public static PaperReportDocument FromCashFlow(CashFlowStatementReport cf, string companyName, string currency)
    {
        var cols = new List<PaperReportColumn>
        {
            new("sec", "Section", PaperReportColAlign.Left, "160px"),
            new("lbl", "Cash Flow Line Item", PaperReportColAlign.Left),
            new("amt", $"Amount ({currency})", PaperReportColAlign.Right, "160px", GroupSeparator: true),
        };

        var rows = new List<PaperReportRow>();
        foreach (var grp in cf.Lines.GroupBy(x => x.Section))
        {
            rows.Add(new PaperReportRow(PaperReportRowKind.Heading, null, grp.Key, [], SectionKey: grp.Key));
            foreach (var line in grp)
            {
                rows.Add(new PaperReportRow(
                    PaperReportRowKind.Account,
                    null,
                    line.Label,
                    [Num(line.Amount, sep: true)],
                    Indent: 1,
                    SectionKey: grp.Key));
            }
            rows.Add(new PaperReportRow(
                PaperReportRowKind.Subtotal,
                null,
                $"Net {grp.Key} Cash Flow",
                [Num(grp.Sum(x => x.Amount), bold: true, sep: true)],
                SectionKey: grp.Key,
                Bold: true));
        }

        rows.Add(new PaperReportRow(PaperReportRowKind.Subtotal, null, "Opening Cash Balance", [Num(cf.OpeningCash, bold: true, sep: true)], Bold: true));
        rows.Add(new PaperReportRow(PaperReportRowKind.Subtotal, null, "Net Change in Cash", [Num(cf.NetChangeInCash, bold: true, sep: true)], Bold: true));
        rows.Add(new PaperReportRow(PaperReportRowKind.GrandTotal, null, "CLOSING CASH BALANCE", [Num(cf.ClosingCash, bold: true, sep: true)], Bold: true));

        return new PaperReportDocument(
            Title: "STATEMENT OF CASH FLOWS (INDIRECT METHOD)",
            CompanyName: companyName,
            PeriodLabel: $"{cf.From:yyyy-MM-dd} to {cf.To:yyyy-MM-dd}",
            Currency: currency,
            MetaItems:
            [
                new("Operating", cf.OperatingCashFlow.ToString("N2")),
                new("Investing", cf.InvestingCashFlow.ToString("N2")),
                new("Financing", cf.FinancingCashFlow.ToString("N2")),
            ],
            Columns: cols,
            Rows: rows,
            FooterLeft: $"Generated by Ledgerline · Book: {companyName}",
            FooterRight: $"Closing Cash: {cf.ClosingCash:N2} {currency}",
            EmptyMessage: "No cash flow activity in period.");
    }

    public static PaperReportDocument FromComparativePnl(ComparativePnlReport pnl, string companyName, string currency)
    {
        var cols = new List<PaperReportColumn>
        {
            new("code", "Account No.", PaperReportColAlign.Left, "104px"),
            new("name", "Account Name", PaperReportColAlign.Left),
            new("p1", $"{pnl.Period1From:yyyy-MM-dd}..{pnl.Period1To:MM-dd}", PaperReportColAlign.Right, "140px", GroupSeparator: true),
            new("p2", $"{pnl.Period2From:yyyy-MM-dd}..{pnl.Period2To:MM-dd}", PaperReportColAlign.Right, "140px"),
            new("var", "Variance", PaperReportColAlign.Right, "130px", GroupSeparator: true),
            new("pct", "Var %", PaperReportColAlign.Right, "90px"),
        };

        var rows = new List<PaperReportRow>();
        foreach (var grp in pnl.Rows.GroupBy(r => r.Category))
        {
            rows.Add(new PaperReportRow(PaperReportRowKind.Heading, null, grp.Key, [], SectionKey: grp.Key));
            foreach (var r in grp)
            {
                rows.Add(new PaperReportRow(
                    PaperReportRowKind.Account,
                    r.AccountCode,
                    r.AccountName,
                    [
                        Num(r.Period1Amount, sep: true),
                        Num(r.Period2Amount),
                        Num(r.Variance, sep: true),
                        new($"{r.VariancePct:N1}%", IsNumeric: true, IsNegative: r.VariancePct < 0m),
                    ],
                    Indent: 1,
                    SectionKey: grp.Key));
            }
        }

        var netVar = pnl.Period1NetIncome - pnl.Period2NetIncome;
        rows.Add(new PaperReportRow(
            PaperReportRowKind.GrandTotal,
            null,
            "NET INCOME",
            [
                Num(pnl.Period1NetIncome, bold: true, sep: true),
                Num(pnl.Period2NetIncome, bold: true),
                Num(netVar, bold: true, sep: true),
                Txt("—"),
            ],
            Bold: true));

        return new PaperReportDocument(
            Title: "COMPARATIVE INCOME STATEMENT",
            CompanyName: companyName,
            PeriodLabel: $"{pnl.Period1From:yyyy-MM-dd}..{pnl.Period1To:yyyy-MM-dd} vs {pnl.Period2From:yyyy-MM-dd}..{pnl.Period2To:yyyy-MM-dd}",
            Currency: currency,
            MetaItems: [new("Currency", currency)],
            Columns: cols,
            Rows: rows,
            FooterLeft: $"Generated by Ledgerline · Book: {companyName}",
            FooterRight: $"Net Income Variance: {netVar:N2} {currency}",
            EmptyMessage: "No comparative P&L activity.");
    }

    public static PaperReportDocument FromAccountDetail(AccountDetailReport detail, string companyName, string currency)
    {
        var cols = new List<PaperReportColumn>
        {
            new("entry", "Entry #", PaperReportColAlign.Left, "74px"),
            new("date", "Date", PaperReportColAlign.Left, "104px"),
            new("doc", "Document No.", PaperReportColAlign.Left, "130px"),
            new("desc", "Description", PaperReportColAlign.Left),
            new("dr", "Debit", PaperReportColAlign.Right, "120px", GroupSeparator: true),
            new("cr", "Credit", PaperReportColAlign.Right, "120px"),
            new("run", "Running Balance", PaperReportColAlign.Right, "134px", GroupSeparator: true),
        };

        var rows = new List<PaperReportRow>
        {
            new(PaperReportRowKind.Subtotal, null, "Opening Balance",
                [Txt(""), Txt(""), Txt(""), Txt(""), Txt("", sep: true), Txt(""), Num(detail.OpeningBalance, bold: true, sep: true)],
                Bold: true)
        };

        foreach (var r in detail.Rows)
        {
            rows.Add(new PaperReportRow(
                PaperReportRowKind.Account,
                r.EntryNo.ToString(),
                r.Description,
                [
                    Txt(r.PostingDate.ToString("yyyy-MM-dd")),
                    Txt(r.DocumentNo, drillHref: $"/gl/entries?docNo={Uri.EscapeDataString(r.DocumentNo)}"),
                    Txt(r.Description),
                    Num(r.Debit, blankZero: true, sep: true),
                    Num(r.Credit, blankZero: true),
                    Num(r.RunningBalance, bold: true, sep: true),
                ]));
        }

        rows.Add(new PaperReportRow(
            PaperReportRowKind.GrandTotal,
            null,
            $"CLOSING BALANCE ({detail.Rows.Count} entries)",
            [
                Txt(""), Txt(""), Txt(""),
                Num(detail.Rows.Sum(x => x.Debit), bold: true, sep: true),
                Num(detail.Rows.Sum(x => x.Credit), bold: true),
                Num(detail.ClosingBalance, bold: true, sep: true),
            ],
            Bold: true));

        return new PaperReportDocument(
            Title: "ACCOUNT DETAIL LEDGER",
            CompanyName: companyName,
            PeriodLabel: $"{detail.FromDate?.ToString("yyyy-MM-dd") ?? "—"} to {detail.ToDate?.ToString("yyyy-MM-dd") ?? "—"}",
            Currency: currency,
            MetaItems:
            [
                new("Account", $"{detail.AccountCode} · {detail.AccountName}"),
                new("Opening", detail.OpeningBalance.ToString("N2")),
                new("Closing", detail.ClosingBalance.ToString("N2")),
            ],
            Columns: cols,
            Rows: rows,
            FooterLeft: $"Generated by Ledgerline · Book: {companyName}",
            FooterRight: $"Account {detail.AccountCode} · Closing {detail.ClosingBalance:N2} {currency}",
            EmptyMessage: "No entries for this account.");
    }

    public static PaperReportDocument FromAging(string title, List<AgingRow> list, DateOnly asOf, string companyName, string currency)
    {
        var cols = new List<PaperReportColumn>
        {
            new("no", "No.", PaperReportColAlign.Left, "96px"),
            new("name", "Party Name", PaperReportColAlign.Left),
            new("cur", "Current", PaperReportColAlign.Right, "112px", GroupSeparator: true),
            new("d30", "1–30 Days", PaperReportColAlign.Right, "112px"),
            new("d60", "31–60 Days", PaperReportColAlign.Right, "112px"),
            new("d90", "61–90 Days", PaperReportColAlign.Right, "112px"),
            new("o90", "> 90 Days", PaperReportColAlign.Right, "112px"),
            new("tot", "Total", PaperReportColAlign.Right, "126px", GroupSeparator: true),
        };

        var rows = list.Select(r => new PaperReportRow(
            PaperReportRowKind.Account,
            r.PartyNo,
            r.PartyName,
            [
                Num(r.Current, blankZero: true, sep: true),
                Num(r.Days1To30, blankZero: true),
                Num(r.Days31To60, blankZero: true),
                Num(r.Days61To90, blankZero: true),
                Num(r.Over90, blankZero: true),
                Num(r.Total, bold: true, sep: true),
            ])).ToList();

        rows.Add(new PaperReportRow(
            PaperReportRowKind.GrandTotal,
            null,
            $"TOTAL ({list.Count} accounts)",
            [
                Num(list.Sum(x => x.Current), bold: true, sep: true),
                Num(list.Sum(x => x.Days1To30), bold: true),
                Num(list.Sum(x => x.Days31To60), bold: true),
                Num(list.Sum(x => x.Days61To90), bold: true),
                Num(list.Sum(x => x.Over90), bold: true),
                Num(list.Sum(x => x.Total), bold: true, sep: true),
            ],
            Bold: true));

        return new PaperReportDocument(
            Title: title.ToUpperInvariant(),
            CompanyName: companyName,
            PeriodLabel: $"As of {asOf:yyyy-MM-dd}",
            Currency: currency,
            MetaItems: [new("Currency", currency), new("Open Parties", list.Count.ToString())],
            Columns: cols,
            Rows: rows,
            FooterLeft: $"Generated by Ledgerline · Book: {companyName}",
            FooterRight: $"Total Open Balance: {list.Sum(x => x.Total):N2} {currency}",
            EmptyMessage: "No open subledger balances.");
    }

    public static PaperReportDocument FromBankPosition(List<BankPositionRow> list, DateOnly asOf, string companyName, string currency)
    {
        var cols = new List<PaperReportColumn>
        {
            new("code", "Code", PaperReportColAlign.Left, "96px"),
            new("name", "Bank Account", PaperReportColAlign.Left),
            new("ccy", "CCY", PaperReportColAlign.Left, "68px"),
            new("book", "Book Balance", PaperReportColAlign.Right, "134px", GroupSeparator: true),
            new("rec", "Reconciled", PaperReportColAlign.Right, "134px"),
            new("diff", "Unreconciled", PaperReportColAlign.Right, "134px", GroupSeparator: true),
        };

        var rows = list.Select(r => new PaperReportRow(
            PaperReportRowKind.Account,
            r.Code,
            r.Name,
            [
                Txt(r.CurrencyCode),
                Num(r.BookBalance, sep: true),
                Num(r.ReconciledBalance),
                Num(r.UnreconciledDifference, bold: true, sep: true),
            ])).ToList();

        rows.Add(new PaperReportRow(
            PaperReportRowKind.GrandTotal,
            null,
            $"TOTAL ({list.Count} bank accounts)",
            [
                Txt(""),
                Num(list.Sum(x => x.BookBalance), bold: true, sep: true),
                Num(list.Sum(x => x.ReconciledBalance), bold: true),
                Num(list.Sum(x => x.UnreconciledDifference), bold: true, sep: true),
            ],
            Bold: true));

        return new PaperReportDocument(
            Title: "BANK POSITION SUMMARY",
            CompanyName: companyName,
            PeriodLabel: $"As of {asOf:yyyy-MM-dd}",
            Currency: currency,
            MetaItems: [new("Bank Accounts", list.Count.ToString())],
            Columns: cols,
            Rows: rows,
            FooterLeft: $"Generated by Ledgerline · Book: {companyName}",
            FooterRight: $"Total Book Balance: {list.Sum(x => x.BookBalance):N2} {currency}",
            EmptyMessage: "No bank accounts configured.");
    }

    public static PaperReportDocument FromVatReturn(VatReturnReport? vat, DateOnly from, DateOnly to, string companyName, string currency)
    {
        var breakdown = vat?.Breakdown ?? [];
        var cols = new List<PaperReportColumn>
        {
            new("tax", "Tax Type", PaperReportColAlign.Left, "96px"),
            new("grp", "Bus. / Prod. Group", PaperReportColAlign.Left),
            new("sbase", "Sales Base", PaperReportColAlign.Right, "118px", GroupSeparator: true),
            new("outvat", "Output VAT", PaperReportColAlign.Right, "118px"),
            new("pbase", "Purchase Base", PaperReportColAlign.Right, "118px", GroupSeparator: true),
            new("invat", "Input VAT", PaperReportColAlign.Right, "118px"),
            new("net", "Net VAT", PaperReportColAlign.Right, "120px", GroupSeparator: true),
        };

        var rows = breakdown.Select(r => new PaperReportRow(
            PaperReportRowKind.Account,
            r.TaxTypeCode,
            $"{r.BusCode} / {r.ProdCode}",
            [
                Num(r.SalesBase, blankZero: true, sep: true),
                Num(r.OutputVat, blankZero: true),
                Num(r.PurchaseBase, blankZero: true, sep: true),
                Num(r.InputVat, blankZero: true),
                Num(r.NetVat, bold: true, sep: true),
            ])).ToList();

        rows.Add(new PaperReportRow(
            PaperReportRowKind.GrandTotal,
            null,
            "NET VAT PAYABLE / (REFUNDABLE)",
            [
                Num(breakdown.Sum(x => x.SalesBase), bold: true, sep: true),
                Num(vat?.TotalOutputVat ?? 0m, bold: true),
                Num(breakdown.Sum(x => x.PurchaseBase), bold: true, sep: true),
                Num(vat?.TotalInputVat ?? 0m, bold: true),
                Num(vat?.NetPayable ?? 0m, bold: true, sep: true),
            ],
            Bold: true));

        return new PaperReportDocument(
            Title: "STATUTORY VAT RETURN SUMMARY",
            CompanyName: companyName,
            PeriodLabel: $"{from:yyyy-MM-dd} to {to:yyyy-MM-dd}",
            Currency: currency,
            MetaItems:
            [
                new("Output VAT", (vat?.TotalOutputVat ?? 0m).ToString("N2")),
                new("Input VAT", (vat?.TotalInputVat ?? 0m).ToString("N2")),
                new("Net Payable", (vat?.NetPayable ?? 0m).ToString("N2")),
            ],
            Columns: cols,
            Rows: rows,
            FooterLeft: $"Generated by Ledgerline · Book: {companyName}",
            FooterRight: $"Net VAT: {(vat?.NetPayable ?? 0m):N2} {currency}",
            EmptyMessage: "No VAT entries in period.");
    }

    public static PaperReportDocument FromAssetRegister(List<AssetRegisterRow> list, DateOnly asOf, string companyName, string currency)
    {
        var cols = new List<PaperReportColumn>
        {
            new("no", "Asset No.", PaperReportColAlign.Left, "100px"),
            new("desc", "Description", PaperReportColAlign.Left),
            new("book", "Book / Status", PaperReportColAlign.Left, "130px"),
            new("cost", "Acquisition Cost", PaperReportColAlign.Right, "134px", GroupSeparator: true),
            new("depr", "Accum. Depr.", PaperReportColAlign.Right, "130px"),
            new("nbv", "Net Book Value", PaperReportColAlign.Right, "134px", GroupSeparator: true),
        };

        var rows = list.Select(r => new PaperReportRow(
            PaperReportRowKind.Account,
            r.AssetNo,
            r.Description,
            [
                Txt($"{r.BookCode} · {r.Status}"),
                Num(r.AcquisitionCost, sep: true),
                Num(r.AccumDepreciation),
                Num(r.NetBookValue, bold: true, sep: true),
            ])).ToList();

        rows.Add(new PaperReportRow(
            PaperReportRowKind.GrandTotal,
            null,
            $"TOTAL ({list.Count} assets)",
            [
                Txt(""),
                Num(list.Sum(x => x.AcquisitionCost), bold: true, sep: true),
                Num(list.Sum(x => x.AccumDepreciation), bold: true),
                Num(list.Sum(x => x.NetBookValue), bold: true, sep: true),
            ],
            Bold: true));

        return new PaperReportDocument(
            Title: "FIXED ASSET REGISTER",
            CompanyName: companyName,
            PeriodLabel: $"As of {asOf:yyyy-MM-dd}",
            Currency: currency,
            MetaItems: [new("Assets", list.Count.ToString())],
            Columns: cols,
            Rows: rows,
            FooterLeft: $"Generated by Ledgerline · Book: {companyName}",
            FooterRight: $"Total NBV: {list.Sum(x => x.NetBookValue):N2} {currency}",
            EmptyMessage: "No fixed assets.");
    }

    public static PaperReportDocument FromInventoryValuation(List<ItemBalanceRow> list, DateOnly asOf, string companyName, string currency)
    {
        var cols = new List<PaperReportColumn>
        {
            new("no", "Item No.", PaperReportColAlign.Left, "108px"),
            new("loc", "Location", PaperReportColAlign.Left),
            new("qty", "Qty On Hand", PaperReportColAlign.Right, "110px", GroupSeparator: true),
            new("act", "Actual Value", PaperReportColAlign.Right, "130px"),
            new("exp", "Expected Value", PaperReportColAlign.Right, "130px"),
            new("avg", "Avg Unit Cost", PaperReportColAlign.Right, "120px", GroupSeparator: true),
        };

        var rows = list.Select(r => new PaperReportRow(
            PaperReportRowKind.Account,
            r.ItemNo,
            r.LocationCode,
            [
                Num(r.QuantityOnHand, sep: true),
                Num(r.InventoryValueActual),
                Num(r.InventoryValueExpected),
                new(r.AverageUnitCost.ToString("N4"), IsNumeric: true, GroupSeparator: true),
            ])).ToList();

        rows.Add(new PaperReportRow(
            PaperReportRowKind.GrandTotal,
            null,
            $"TOTAL ({list.Count} item-location balances)",
            [
                Num(list.Sum(x => x.QuantityOnHand), bold: true, sep: true),
                Num(list.Sum(x => x.InventoryValueActual), bold: true),
                Num(list.Sum(x => x.InventoryValueExpected), bold: true),
                Txt("", sep: true),
            ],
            Bold: true));

        return new PaperReportDocument(
            Title: "INVENTORY VALUATION SUMMARY",
            CompanyName: companyName,
            PeriodLabel: $"As of {asOf:yyyy-MM-dd}",
            Currency: currency,
            MetaItems: [new("SKU-Locations", list.Count.ToString())],
            Columns: cols,
            Rows: rows,
            FooterLeft: $"Generated by Ledgerline · Book: {companyName}",
            FooterRight: $"Total Actual Value: {list.Sum(x => x.InventoryValueActual):N2} {currency}",
            EmptyMessage: "No inventory balances.");
    }

    public static PaperReportDocument FromWhtSummary(List<WhtSummaryRow> list, DateOnly from, DateOnly to, string companyName, string currency)
    {
        var cols = new List<PaperReportColumn>
        {
            new("tax", "Tax Type", PaperReportColAlign.Left, "110px"),
            new("dir", "Direction", PaperReportColAlign.Left),
            new("base", "Base Amount", PaperReportColAlign.Right, "134px", GroupSeparator: true),
            new("wht", "WHT Payable", PaperReportColAlign.Right, "134px"),
            new("cnt", "Entries", PaperReportColAlign.Right, "90px", GroupSeparator: true),
        };

        var rows = list.Select(r => new PaperReportRow(
            PaperReportRowKind.Account,
            r.TaxTypeCode,
            r.Direction,
            [
                Num(r.TotalBase, sep: true),
                Num(r.TotalWithheld, bold: true),
                new(r.EntryCount.ToString(), IsNumeric: true, GroupSeparator: true),
            ])).ToList();

        rows.Add(new PaperReportRow(
            PaperReportRowKind.GrandTotal,
            null,
            "TOTAL WITHHOLDING TAX",
            [
                Num(list.Sum(x => x.TotalBase), bold: true, sep: true),
                Num(list.Sum(x => x.TotalWithheld), bold: true),
                new(list.Sum(x => x.EntryCount).ToString(), IsNumeric: true, Bold: true, GroupSeparator: true),
            ],
            Bold: true));

        return new PaperReportDocument(
            Title: "WITHHOLDING TAX (WHT) SUMMARY",
            CompanyName: companyName,
            PeriodLabel: $"{from:yyyy-MM-dd} to {to:yyyy-MM-dd}",
            Currency: currency,
            MetaItems: [new("Tax Lines", list.Count.ToString())],
            Columns: cols,
            Rows: rows,
            FooterLeft: $"Generated by Ledgerline · Book: {companyName}",
            FooterRight: $"Total WHT: {list.Sum(x => x.TotalWithheld):N2} {currency}",
            EmptyMessage: "No WHT entries in period.");
    }
}
