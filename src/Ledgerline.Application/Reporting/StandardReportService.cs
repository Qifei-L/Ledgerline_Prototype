using System.Globalization;
using System.Net;
using System.Text;
using Ledgerline.Application.Platform;
using Ledgerline.Domain.Abstractions;
using Ledgerline.Domain.Files;
using Ledgerline.Domain.Platform;
using Ledgerline.Domain.Reporting;
using Ledgerline.Prototypes.GeneralLedger;

namespace Ledgerline.Application.Reporting;

/// Executes the 27 standard ERP reports live against a book's GlBook and renders CSV, Excel XML, and Print HTML exports.
/// 读报表经过 BookCommandExecutor（权限、本账套锁）。
public sealed class StandardReportService(
    IDocumentHistoryStore historyStore,
    BookCommandExecutor exec)
{
    /// 这本账能跑的标准报表清单（要有报表查看权限）。
    public IReadOnlyList<StandardReportDef> ListDefinitions(Caller caller) =>
        exec.Read(caller, Permissions.ReportsRead, gl => StandardReports.Catalog);

    public TabularReport Run(
        Caller caller,
        string code,
        DateTime? from = null,
        DateTime? to = null,
        DateTime? asOf = null,
        string? party = null,
        bool forExport = false) =>
        exec.Read(caller, forExport ? Permissions.ReportsExport : Permissions.ReportsRead, gl =>
    {
        var bookId = caller.BookId;
        var def = StandardReports.Find(code)
            ?? throw new NotFoundDomainException($"未知标准报表：{code}");

        {
            var bookToday = exec.TodayInBook(bookId);
            var defaultFrom = gl.AllowFrom != default
                ? gl.AllowFrom
                : new DateTime(bookToday.Year, 1, 1);
            var maxEntryDate = gl.Entries.Count > 0 ? gl.Entries.Max(e => e.Date) : defaultFrom;
            var defaultTo = gl.AllowTo != default
                ? (maxEntryDate > gl.AllowTo ? maxEntryDate : gl.AllowTo)
                : (gl.Entries.Count > 0 ? maxEntryDate : bookToday);

            var effFrom = from?.Date ?? defaultFrom;
            var effTo = to?.Date ?? asOf?.Date ?? defaultTo;
            var effAsOf = asOf?.Date ?? to?.Date ?? defaultTo;
            var partyFilter = string.IsNullOrWhiteSpace(party) ? null : party.Trim();

            return def.Code switch
            {
                "trial-balance" => BuildTrialBalance(gl, def, effFrom, effTo),
                "detail-trial-balance" => BuildDetailTrialBalance(gl, def, effFrom, effTo),
                "trial-balance-by-period" => BuildTrialBalanceByPeriod(gl, def, effFrom, effTo),
                "chart-of-accounts" => BuildChartOfAccounts(gl, def, effFrom, effTo),
                "gl-register" => BuildGlRegister(gl, def, effFrom, effTo),
                "aged-accounts-receivable" => BuildAging(gl, def, CvSide.Customer, effAsOf, partyFilter),
                "aged-accounts-payable" => BuildAging(gl, def, CvSide.Vendor, effAsOf, partyFilter),
                "customer-balance-to-date" => BuildPartyBalanceToDate(gl, def, CvSide.Customer, effAsOf, partyFilter),
                "vendor-balance-to-date" => BuildPartyBalanceToDate(gl, def, CvSide.Vendor, effAsOf, partyFilter),
                "customer-statement" => BuildPartyStatement(gl, def, CvSide.Customer, effFrom, effTo, partyFilter),
                "vendor-statement" => BuildPartyStatement(gl, def, CvSide.Vendor, effFrom, effTo, partyFilter),
                "remittance-advice-entries" => BuildRemittanceAdvice(gl, def, effFrom, effTo, partyFilter),
                "vat-statement" => BuildVatStatement(gl, def, effFrom, effTo),
                "vat-sales-book" => BuildVatSalesBook(gl, def, effFrom, effTo, partyFilter),
                "vat-purchase-book" => BuildVatPurchaseBook(gl, def, effFrom, effTo, partyFilter),
                "vat-listing" => BuildVatListing(gl, def, effFrom, effTo, partyFilter),
                "wht-report" => BuildWhtReport(gl, def, effFrom, effTo, partyFilter),
                "inventory-valuation" => BuildInventoryValuation(gl, def, effFrom, effTo),
                "inventory-gl-reconciliation" => BuildInventoryGlRecon(gl, def, effAsOf),
                "bank-acc-recon-test" => BuildBankAccReconTest(gl, def, effAsOf),
                "exch-rate-adjustment" => BuildExchRateAdjustment(gl, def, effAsOf),
                "close-income-statement" => BuildCloseIncomeStatement(gl, def, effAsOf),
                "create-fiscal-year" => BuildCreateFiscalYear(gl, def, effFrom),
                "adjust-cost-item-entries" => BuildAdjustCostPreview(gl, def, effAsOf),
                "post-inventory-cost-to-gl" => BuildPostInventoryCostPreview(gl, def, effFrom, effTo),
                "adjust-add-reporting-currency" => BuildAdjustAddReportingCurrency(gl, def, effFrom, effTo),
                "change-log-delete" => BuildChangeLogDeletePreview(gl, bookId, def, effAsOf),
                _ => throw new NotFoundDomainException($"报表未实现：{def.Code}")
            };
        }
    });

    // =========================================================================
    // General Ledger Reports
    // =========================================================================

    static TabularReport BuildTrialBalance(GlBook gl, StandardReportDef def, DateTime from, DateTime to)
    {
        var dec = Dec(gl);
        var cols = new List<ReportColumn>
        {
            new("accountCode", "Account No."),
            new("accountName", "Account Name"),
            new("openingBalance", "Opening Balance", "right", "currency"),
            new("periodDebit", "Period Debit", "right", "currency"),
            new("periodCredit", "Period Credit", "right", "currency"),
            new("netChange", "Net Change", "right", "currency"),
            new("endingDebit", "Ending Debit", "right", "currency"),
            new("endingCredit", "Ending Credit", "right", "currency")
        };

        var openingByAcc = gl.Entries.Where(e => e.Date < from)
            .GroupBy(e => e.AccountId).ToDictionary(g => g.Key, g => g.Sum(e => e.Debit - e.Credit));
        var periodDebitByAcc = gl.Entries.Where(e => e.Date >= from && e.Date <= to)
            .GroupBy(e => e.AccountId).ToDictionary(g => g.Key, g => g.Sum(e => e.Debit));
        var periodCreditByAcc = gl.Entries.Where(e => e.Date >= from && e.Date <= to)
            .GroupBy(e => e.AccountId).ToDictionary(g => g.Key, g => g.Sum(e => e.Credit));

        var rows = new List<Dictionary<string, object?>>();
        decimal tOpen = 0, tDr = 0, tCr = 0, tNet = 0, tEndDr = 0, tEndCr = 0;

        foreach (var acc in gl.M.Accounts
                     .Where(a => gl.InfoOf(a.Id).Type == AccType.Posting)
                     .OrderBy(a => a.Code, StringComparer.Ordinal))
        {
            var accKey = AccountId.From(acc.Id);
            var open = Round(openingByAcc.GetValueOrDefault(accKey), dec);
            var dr = Round(periodDebitByAcc.GetValueOrDefault(accKey), dec);
            var cr = Round(periodCreditByAcc.GetValueOrDefault(accKey), dec);
            var net = Round(dr - cr, dec);
            var end = Round(open + net, dec);
            if (open == 0 && dr == 0 && cr == 0 && end == 0) continue;

            var endDr = end > 0 ? end : 0m;
            var endCr = end < 0 ? -end : 0m;
            tOpen += open; tDr += dr; tCr += cr; tNet += net; tEndDr += endDr; tEndCr += endCr;

            rows.Add(new Dictionary<string, object?>
            {
                ["accountCode"] = acc.Code,
                ["accountName"] = acc.Name,
                ["openingBalance"] = open,
                ["periodDebit"] = dr,
                ["periodCredit"] = cr,
                ["netChange"] = net,
                ["endingDebit"] = endDr,
                ["endingCredit"] = endCr
            });
        }

        var totals = new Dictionary<string, object?>
        {
            ["openingBalance"] = Round(tOpen, dec),
            ["periodDebit"] = Round(tDr, dec),
            ["periodCredit"] = Round(tCr, dec),
            ["netChange"] = Round(tNet, dec),
            ["endingDebit"] = Round(tEndDr, dec),
            ["endingCredit"] = Round(tEndCr, dec)
        };

        return MakeReport(gl, def, $"Period: {from:yyyy-MM-dd} to {to:yyyy-MM-dd}", cols, rows, totals);
    }

    static TabularReport BuildDetailTrialBalance(GlBook gl, StandardReportDef def, DateTime from, DateTime to)
    {
        var dec = Dec(gl);
        var cols = new List<ReportColumn>
        {
            new("accountCode", "Account No."),
            new("accountName", "Account Name"),
            new("postingDate", "Posting Date", "left", "date"),
            new("docNo", "Document No."),
            new("sourceCode", "Source"),
            new("memo", "Description"),
            new("debit", "Debit", "right", "currency"),
            new("credit", "Credit", "right", "currency"),
            new("runningBalance", "Balance", "right", "currency")
        };

        var rows = new List<Dictionary<string, object?>>();
        decimal tDr = 0, tCr = 0;

        foreach (var acc in gl.M.Accounts
                     .Where(a => gl.InfoOf(a.Id).Type == AccType.Posting)
                     .OrderBy(a => a.Code, StringComparer.Ordinal))
        {
            var open = Round(gl.Entries.Where(e => e.AccountId == acc.Id && e.Date < from).Sum(e => e.Debit - e.Credit), dec);
            var inPeriod = gl.Entries.Where(e => e.AccountId == acc.Id && e.Date >= from && e.Date <= to)
                .OrderBy(e => e.Date).ThenBy(e => e.No).ToList();
            if (open == 0 && inPeriod.Count == 0) continue;

            var running = open;
            if (open != 0)
            {
                rows.Add(new Dictionary<string, object?>
                {
                    ["accountCode"] = acc.Code,
                    ["accountName"] = acc.Name,
                    ["postingDate"] = from.ToString("yyyy-MM-dd"),
                    ["docNo"] = "OPENING",
                    ["sourceCode"] = "",
                    ["memo"] = "Opening Balance",
                    ["debit"] = 0m,
                    ["credit"] = 0m,
                    ["runningBalance"] = running
                });
            }

            foreach (var e in inPeriod)
            {
                var dr = Round(e.Debit, dec);
                var cr = Round(e.Credit, dec);
                running = Round(running + dr - cr, dec);
                tDr += dr;
                tCr += cr;

                rows.Add(new Dictionary<string, object?>
                {
                    ["accountCode"] = acc.Code,
                    ["accountName"] = acc.Name,
                    ["postingDate"] = e.Date.ToString("yyyy-MM-dd"),
                    ["docNo"] = e.DocNo,
                    ["sourceCode"] = e.SourceCode,
                    ["memo"] = e.Memo,
                    ["debit"] = dr,
                    ["credit"] = cr,
                    ["runningBalance"] = running
                });
            }
        }

        var totals = new Dictionary<string, object?>
        {
            ["debit"] = Round(tDr, dec),
            ["credit"] = Round(tCr, dec),
            ["runningBalance"] = Round(tDr - tCr, dec)
        };

        return MakeReport(gl, def, $"Period: {from:yyyy-MM-dd} to {to:yyyy-MM-dd}", cols, rows, totals);
    }

    static TabularReport BuildTrialBalanceByPeriod(GlBook gl, StandardReportDef def, DateTime from, DateTime to)
    {
        var dec = Dec(gl);
        var startMonth = new DateTime(from.Year, from.Month, 1);
        var endMonth = new DateTime(to.Year, to.Month, 1);
        if (endMonth < startMonth) endMonth = startMonth;

        var periods = new List<(string Key, DateTime Start, DateTime End, string Label)>();
        var cursor = startMonth;
        while (cursor <= endMonth && periods.Count < 12)
        {
            var pEnd = cursor.AddMonths(1).AddDays(-1);
            periods.Add(($"p_{cursor:yyyyMM}", cursor, pEnd, cursor.ToString("yyyy-MM")));
            cursor = cursor.AddMonths(1);
        }

        var cols = new List<ReportColumn>
        {
            new("accountCode", "Account No."),
            new("accountName", "Account Name"),
            new("opening", "Before Start", "right", "currency")
        };
        foreach (var p in periods)
            cols.Add(new(p.Key, p.Label, "right", "currency"));
        cols.Add(new("endingBalance", "Ending Balance", "right", "currency"));

        var rows = new List<Dictionary<string, object?>>();
        var totals = new Dictionary<string, object?> { ["opening"] = 0m, ["endingBalance"] = 0m };
        foreach (var p in periods) totals[p.Key] = 0m;

        foreach (var acc in gl.M.Accounts
                     .Where(a => gl.InfoOf(a.Id).Type == AccType.Posting)
                     .OrderBy(a => a.Code, StringComparer.Ordinal))
        {
            var accEntries = gl.Entries.Where(e => e.AccountId == acc.Id).ToList();
            var open = Round(accEntries.Where(e => e.Date < startMonth).Sum(e => e.Debit - e.Credit), dec);
            var periodVals = new decimal[periods.Count];
            var anyActivity = open != 0;

            for (var i = 0; i < periods.Count; i++)
            {
                var p = periods[i];
                var v = Round(accEntries.Where(e => e.Date >= p.Start && e.Date <= p.End).Sum(e => e.Debit - e.Credit), dec);
                periodVals[i] = v;
                if (v != 0) anyActivity = true;
            }

            if (!anyActivity) continue;

            var endBal = Round(open + periodVals.Sum(), dec);
            var row = new Dictionary<string, object?>
            {
                ["accountCode"] = acc.Code,
                ["accountName"] = acc.Name,
                ["opening"] = open
            };
            totals["opening"] = Round((decimal)totals["opening"]! + open, dec);
            for (var i = 0; i < periods.Count; i++)
            {
                row[periods[i].Key] = periodVals[i];
                totals[periods[i].Key] = Round((decimal)totals[periods[i].Key]! + periodVals[i], dec);
            }
            row["endingBalance"] = endBal;
            totals["endingBalance"] = Round((decimal)totals["endingBalance"]! + endBal, dec);
            rows.Add(row);
        }

        return MakeReport(gl, def, $"Periods: {periods[0].Label} .. {periods[^1].Label} ({periods.Count} months)", cols, rows, totals);
    }

    static TabularReport BuildChartOfAccounts(GlBook gl, StandardReportDef def, DateTime from, DateTime to)
    {
        var dec = Dec(gl);
        var cols = new List<ReportColumn>
        {
            new("code", "No."),
            new("name", "Name"),
            new("accountType", "Account Type"),
            new("incomeBalance", "Income/Balance"),
            new("totaling", "Totaling"),
            new("netChange", "Net Change", "right", "currency"),
            new("balance", "Balance", "right", "currency")
        };

        var (netMap, balMap) = gl.Sums(from, to, withClosing: true);
        var rows = new List<Dictionary<string, object?>>();
        decimal postingNet = 0, postingBal = 0;

        foreach (var (acc, info, indent) in gl.Chart())
        {
            var (net, bal) = gl.Amounts(acc, from, to, true, netMap, balMap);
            net = Round(net, dec);
            bal = Round(bal, dec);
            if (info.Type == AccType.Posting)
            {
                postingNet += net;
                postingBal += bal;
            }

            var paddedName = indent > 0 ? new string(' ', indent * 2) + acc.Name : acc.Name;
            rows.Add(new Dictionary<string, object?>
            {
                ["code"] = acc.Code,
                ["name"] = paddedName,
                ["accountType"] = info.Type.ToString(),
                ["incomeBalance"] = info.IncomeStatement ? "Income Statement" : "Balance Sheet",
                ["totaling"] = info.Totaling,
                ["netChange"] = info.Type is AccType.Heading or AccType.BeginTotal ? (decimal?)null : net,
                ["balance"] = info.Type is AccType.Heading or AccType.BeginTotal ? (decimal?)null : bal
            });
        }

        var totals = new Dictionary<string, object?>
        {
            ["netChange"] = Round(postingNet, dec),
            ["balance"] = Round(postingBal, dec)
        };

        return MakeReport(gl, def, $"As of {to:yyyy-MM-dd} (Net Change: {from:yyyy-MM-dd}..{to:yyyy-MM-dd})", cols, rows, totals);
    }

    static TabularReport BuildGlRegister(GlBook gl, StandardReportDef def, DateTime from, DateTime to)
    {
        var dec = Dec(gl);
        var cols = new List<ReportColumn>
        {
            new("registerNo", "Register No.", "right", "integer"),
            new("postingDate", "Posting Date", "left", "date"),
            new("sourceCode", "Source Code"),
            new("what", "Description"),
            new("fromEntryNo", "From Entry", "right", "integer"),
            new("toEntryNo", "To Entry", "right", "integer"),
            new("entryCount", "Entries", "right", "integer"),
            new("totalDebit", "Total Debit", "right", "currency"),
            new("totalCredit", "Total Credit", "right", "currency")
        };

        var byReg = gl.Entries.GroupBy(e => e.RegisterNo).ToDictionary(g => g.Key, g => g.ToList());
        var rows = new List<Dictionary<string, object?>>();
        int totalEntries = 0;
        decimal tDr = 0, tCr = 0;

        foreach (var r in gl.Registers.OrderBy(x => x.No))
        {
            var es = byReg.GetValueOrDefault(r.No) ?? [];
            var dt = es.Count > 0 ? es[0].Date : (DateTime?)null;
            if (dt is DateTime d && (d < from || d > to)) continue;

            var dr = Round(es.Sum(e => e.Debit), dec);
            var cr = Round(es.Sum(e => e.Credit), dec);
            totalEntries += es.Count;
            tDr += dr;
            tCr += cr;

            rows.Add(new Dictionary<string, object?>
            {
                ["registerNo"] = r.No,
                ["postingDate"] = dt?.ToString("yyyy-MM-dd") ?? "",
                ["sourceCode"] = r.SourceCode,
                ["what"] = r.What,
                ["fromEntryNo"] = r.From,
                ["toEntryNo"] = r.To,
                ["entryCount"] = es.Count,
                ["totalDebit"] = dr,
                ["totalCredit"] = cr
            });
        }

        var totals = new Dictionary<string, object?>
        {
            ["entryCount"] = totalEntries,
            ["totalDebit"] = Round(tDr, dec),
            ["totalCredit"] = Round(tCr, dec)
        };

        return MakeReport(gl, def, $"Period: {from:yyyy-MM-dd} to {to:yyyy-MM-dd}", cols, rows, totals);
    }

    // =========================================================================
    // Receivables & Payables Reports
    // =========================================================================

    static TabularReport BuildAging(GlBook gl, StandardReportDef def, CvSide side, DateTime asOf, string? party)
    {
        var dec = Dec(gl);
        var cols = new List<ReportColumn>
        {
            new("partyCode", side == CvSide.Customer ? "Customer No." : "Vendor No."),
            new("partyName", side == CvSide.Customer ? "Customer Name" : "Vendor Name"),
            new("currency", "Currency"),
            new("notDue", "Not Due", "right", "currency"),
            new("days1_30", "1-30 Days", "right", "currency"),
            new("days31_60", "31-60 Days", "right", "currency"),
            new("days61_90", "61-90 Days", "right", "currency"),
            new("over90", "> 90 Days", "right", "currency"),
            new("totalLcy", "Balance (LCY)", "right", "currency")
        };

        var aging = gl.Aging(side, asOf, days: 30, periods: 3);
        var rows = new List<Dictionary<string, object?>>();
        decimal t0 = 0, t1 = 0, t2 = 0, t3 = 0, t4 = 0, tAll = 0;

        foreach (var row in aging)
        {
            if (!MatchesParty(row.Contact, party)) continue;
            var b0 = Round(row.Buckets[0], dec);
            var b1 = Round(row.Buckets[1], dec);
            var b2 = Round(row.Buckets[2], dec);
            var b3 = Round(row.Buckets[3], dec);
            var b4 = Round(row.Buckets[4], dec);
            var tot = Round(row.Total, dec);
            t0 += b0; t1 += b1; t2 += b2; t3 += b3; t4 += b4; tAll += tot;

            rows.Add(new Dictionary<string, object?>
            {
                ["partyCode"] = row.Contact.Code,
                ["partyName"] = row.Contact.Name,
                ["currency"] = string.IsNullOrEmpty(row.Currency) ? gl.Company.Currency : row.Currency,
                ["notDue"] = b0,
                ["days1_30"] = b1,
                ["days31_60"] = b2,
                ["days61_90"] = b3,
                ["over90"] = b4,
                ["totalLcy"] = tot
            });
        }

        var totals = new Dictionary<string, object?>
        {
            ["notDue"] = Round(t0, dec),
            ["days1_30"] = Round(t1, dec),
            ["days31_60"] = Round(t2, dec),
            ["days61_90"] = Round(t3, dec),
            ["over90"] = Round(t4, dec),
            ["totalLcy"] = Round(tAll, dec)
        };

        return MakeReport(gl, def, $"Aged as of {asOf:yyyy-MM-dd} (30-day buckets by Due Date)", cols, rows, totals);
    }

    static TabularReport BuildPartyBalanceToDate(GlBook gl, StandardReportDef def, CvSide side, DateTime asOf, string? party)
    {
        var dec = Dec(gl);
        var cols = new List<ReportColumn>
        {
            new("partyCode", side == CvSide.Customer ? "Customer No." : "Vendor No."),
            new("partyName", side == CvSide.Customer ? "Customer Name" : "Vendor Name"),
            new("postingGroup", "Posting Group"),
            new("currency", "Currency"),
            new("openEntries", "Open Entries", "right", "integer"),
            new("overdueLcy", "Overdue (LCY)", "right", "currency"),
            new("balanceLcy", "Remaining Amt. (LCY)", "right", "currency")
        };

        var sideEntries = gl.CvOf(side).Where(e => e.Date <= asOf).ToList();
        var contactIds = sideEntries.Select(e => e.ContactId)
            .Union(gl.M.Contacts.Where(c => side == CvSide.Customer ? c.IsCustomer : c.IsVendor).Select(c => c.Id))
            .Distinct();

        var rows = new List<Dictionary<string, object?>>();
        int tOpen = 0;
        decimal tOverdue = 0, tBal = 0;

        foreach (var cid in contactIds)
        {
            var c = gl.M.ContactById(cid);
            if (c == null || !MatchesParty(c, party)) continue;
            var es = sideEntries.Where(e => e.ContactId == cid).ToList();
            if (es.Count == 0) continue;

            var bal = Round(es.Sum(e => gl.RemainingLcyAt(e, asOf)), dec);
            var openCount = es.Count(e => gl.RemainingAt(e, asOf) != 0);
            var overdue = Round(es.Where(e => e.DueDate < asOf).Sum(e => gl.RemainingLcyAt(e, asOf)), dec);
            tOpen += openCount;
            tOverdue += overdue;
            tBal += bal;

            rows.Add(new Dictionary<string, object?>
            {
                ["partyCode"] = c.Code,
                ["partyName"] = c.Name,
                ["postingGroup"] = (side == CvSide.Customer ? c.CustomerGroup : c.VendorGroup) ?? "",
                ["currency"] = string.IsNullOrEmpty(c.Currency) ? gl.Company.Currency : c.Currency,
                ["openEntries"] = openCount,
                ["overdueLcy"] = overdue,
                ["balanceLcy"] = bal
            });
        }

        rows = rows.OrderBy(r => r["partyCode"]?.ToString(), StringComparer.Ordinal).ToList();

        var controlAccounts = (side == CvSide.Customer ? gl.M.CustomerGroups : gl.M.VendorGroups)
            .Select(g => g.AccountId).Where(id => id != 0).Distinct().ToHashSet();
        var glControlBal = Round(gl.Entries.Where(e => e.Date <= asOf && controlAccounts.Contains(e.AccountId))
            .Sum(e => e.Debit - e.Credit), dec);

        var totals = new Dictionary<string, object?>
        {
            ["openEntries"] = tOpen,
            ["overdueLcy"] = Round(tOverdue, dec),
            ["balanceLcy"] = Round(tBal, dec),
            ["glControlBalance"] = glControlBal,
            ["reconciliationDiff"] = Round(tBal - glControlBal, dec)
        };

        return MakeReport(
            gl,
            def,
            $"As of {asOf:yyyy-MM-dd} | G/L Control Balance: {glControlBal.ToString($"N{dec}", CultureInfo.InvariantCulture)}",
            cols,
            rows,
            totals);
    }

    static TabularReport BuildPartyStatement(GlBook gl, StandardReportDef def, CvSide side, DateTime from, DateTime to, string? party)
    {
        var dec = Dec(gl);
        var cols = new List<ReportColumn>
        {
            new("partyCode", side == CvSide.Customer ? "Customer No." : "Vendor No."),
            new("partyName", side == CvSide.Customer ? "Customer Name" : "Vendor Name"),
            new("currency", "Currency"),
            new("date", "Date", "left", "date"),
            new("docType", "Doc. Type"),
            new("docNo", "Document No."),
            new("description", "Description"),
            new("dueDate", "Due Date", "left", "date"),
            new("amount", "Amount", "right", "currency"),
            new("runningBalance", "Running Balance", "right", "currency")
        };

        var contacts = gl.M.Contacts
            .Where(c => (side == CvSide.Customer ? c.IsCustomer : c.IsVendor) && MatchesParty(c, party))
            .OrderBy(c => c.Code, StringComparer.Ordinal)
            .ToList();

        var rows = new List<Dictionary<string, object?>>();
        decimal tMovement = 0, tClosing = 0;

        foreach (var c in contacts)
        {
            var stmts = gl.Statements(side, c.Id, from, to);
            foreach (var st in stmts)
            {
                var cur = string.IsNullOrEmpty(st.Currency) ? gl.Company.Currency : st.Currency;
                var open = Round(st.Opening, dec);
                rows.Add(new Dictionary<string, object?>
                {
                    ["partyCode"] = c.Code,
                    ["partyName"] = c.Name,
                    ["currency"] = cur,
                    ["date"] = from.ToString("yyyy-MM-dd"),
                    ["docType"] = "Opening",
                    ["docNo"] = "",
                    ["description"] = "Opening Balance",
                    ["dueDate"] = "",
                    ["amount"] = 0m,
                    ["runningBalance"] = open
                });

                foreach (var ln in st.Lines)
                {
                    var amt = Round(ln.Amount, dec);
                    var bal = Round(ln.Balance, dec);
                    tMovement += amt;
                    rows.Add(new Dictionary<string, object?>
                    {
                        ["partyCode"] = c.Code,
                        ["partyName"] = c.Name,
                        ["currency"] = cur,
                        ["date"] = ln.Date.ToString("yyyy-MM-dd"),
                        ["docType"] = ln.DocType,
                        ["docNo"] = ln.DocNo,
                        ["description"] = ln.Description,
                        ["dueDate"] = ln.Due?.ToString("yyyy-MM-dd") ?? "",
                        ["amount"] = amt,
                        ["runningBalance"] = bal
                    });
                }

                tClosing += Round(st.Closing, dec);
            }
        }

        var totals = new Dictionary<string, object?>
        {
            ["amount"] = Round(tMovement, dec),
            ["runningBalance"] = Round(tClosing, dec)
        };

        return MakeReport(gl, def, $"Period: {from:yyyy-MM-dd} to {to:yyyy-MM-dd}", cols, rows, totals);
    }

    static TabularReport BuildRemittanceAdvice(GlBook gl, StandardReportDef def, DateTime from, DateTime to, string? party)
    {
        var dec = Dec(gl);
        var cols = new List<ReportColumn>
        {
            new("paymentDate", "Payment Date", "left", "date"),
            new("paymentDocNo", "Payment Doc."),
            new("vendorCode", "Vendor No."),
            new("vendorName", "Vendor Name"),
            new("appliedDocType", "Applied Type"),
            new("appliedDocNo", "Applied Doc."),
            new("extDocNo", "External Doc."),
            new("currency", "Currency"),
            new("originalAmount", "Original Amt.", "right", "currency"),
            new("discountTaken", "Discount Taken", "right", "currency"),
            new("amountPaid", "Amount Paid", "right", "currency"),
            new("remainingAmount", "Remaining Amt.", "right", "currency")
        };

        var payments = gl.CvOf(CvSide.Vendor)
            .Where(e => e.DocType == CvDocType.Payment && !e.Reversed && e.Date >= from && e.Date <= to)
            .OrderBy(e => e.Date).ThenBy(e => e.No)
            .ToList();

        var rows = new List<Dictionary<string, object?>>();
        decimal tDisc = 0, tPaid = 0;

        foreach (var pmt in payments)
        {
            var vendor = gl.M.ContactById(pmt.ContactId);
            if (!MatchesParty(vendor, party)) continue;
            var cur = string.IsNullOrEmpty(pmt.Currency) ? gl.Company.Currency : pmt.Currency;

            var apps = gl.DtlOf(pmt)
                .Where(d => d.Type == DtlType.Application && !d.Unapplied && d.AppliedEntryNo != 0)
                .ToList();

            if (apps.Count == 0)
            {
                var paid = Round(Math.Abs(pmt.Amount), dec);
                tPaid += paid;
                rows.Add(new Dictionary<string, object?>
                {
                    ["paymentDate"] = pmt.Date.ToString("yyyy-MM-dd"),
                    ["paymentDocNo"] = pmt.DocNo,
                    ["vendorCode"] = vendor?.Code ?? "",
                    ["vendorName"] = vendor?.Name ?? "",
                    ["appliedDocType"] = "Unapplied Payment",
                    ["appliedDocNo"] = "",
                    ["extDocNo"] = pmt.ExtDocNo,
                    ["currency"] = cur,
                    ["originalAmount"] = paid,
                    ["discountTaken"] = 0m,
                    ["amountPaid"] = paid,
                    ["remainingAmount"] = Round(Math.Abs(pmt.Remaining), dec)
                });
                continue;
            }

            foreach (var app in apps)
            {
                var target = gl.CvEntries.FirstOrDefault(x => x.Side == CvSide.Vendor && x.No == app.AppliedEntryNo);
                var disc = target == null
                    ? 0m
                    : gl.DtlOf(target)
                        .Where(x => x.ApplicationNo == app.ApplicationNo && x.Type == DtlType.PaymentDiscount && !x.Unapplied)
                        .Sum(x => Math.Abs(x.Amount));

                var paid = Round(Math.Abs(app.Amount), dec);
                disc = Round(disc, dec);
                tDisc += disc;
                tPaid += paid;

                rows.Add(new Dictionary<string, object?>
                {
                    ["paymentDate"] = pmt.Date.ToString("yyyy-MM-dd"),
                    ["paymentDocNo"] = pmt.DocNo,
                    ["vendorCode"] = vendor?.Code ?? "",
                    ["vendorName"] = vendor?.Name ?? "",
                    ["appliedDocType"] = target?.DocType.ToString() ?? "",
                    ["appliedDocNo"] = target?.DocNo ?? $"#{app.AppliedEntryNo}",
                    ["extDocNo"] = target?.ExtDocNo ?? "",
                    ["currency"] = cur,
                    ["originalAmount"] = Round(Math.Abs(target?.Amount ?? 0m), dec),
                    ["discountTaken"] = disc,
                    ["amountPaid"] = paid,
                    ["remainingAmount"] = Round(Math.Abs(target?.Remaining ?? 0m), dec)
                });
            }
        }

        var totals = new Dictionary<string, object?>
        {
            ["discountTaken"] = Round(tDisc, dec),
            ["amountPaid"] = Round(tPaid, dec)
        };

        return MakeReport(gl, def, $"Period: {from:yyyy-MM-dd} to {to:yyyy-MM-dd}", cols, rows, totals);
    }

    // =========================================================================
    // Tax Reports (VAT & WHT)
    // =========================================================================

    static TabularReport BuildVatStatement(GlBook gl, StandardReportDef def, DateTime from, DateTime to)
    {
        var dec = Dec(gl);
        var cols = new List<ReportColumn>
        {
            new("rowNo", "Row No."),
            new("boxNo", "Box No."),
            new("description", "Description"),
            new("lineType", "Line Type"),
            new("amount", "Amount", "right", "currency")
        };

        var rows = new List<Dictionary<string, object?>>();
        var totals = new Dictionary<string, object?>();

        var firstStmt = gl.M.VatStatementNames.FirstOrDefault();
        if (firstStmt != null && gl.StatementLines(firstStmt.Template, firstStmt.Name).Count > 0)
        {
            var calcRows = gl.CalcStatement(firstStmt.Template, firstStmt.Name, from, to, "all");
            foreach (var r in calcRows)
            {
                if (!r.Line.Print) continue;
                rows.Add(new Dictionary<string, object?>
                {
                    ["rowNo"] = r.Line.RowNo,
                    ["boxNo"] = r.Line.BoxNo,
                    ["description"] = r.Line.Description,
                    ["lineType"] = r.Line.Type.ToString(),
                    ["amount"] = r.Amount.HasValue ? Round(r.Amount.Value, dec) : (decimal?)null
                });
            }
            var netVat = gl.VatEntries
                .Where(v => v.Type != VatEntryType.Settlement && !v.Reversed && v.VatDate >= from && v.VatDate <= to)
                .Sum(v => -v.Amount);
            totals["amount"] = Round(netVat, dec);
            return MakeReport(gl, def, $"Statement: {firstStmt.Template}/{firstStmt.Name} | {from:yyyy-MM-dd} to {to:yyyy-MM-dd}", cols, rows, totals);
        }

        // Fallback summary by posting type and tax code when no custom VAT statement template is configured
        decimal tAmt = 0;
        var idx = 10;
        foreach (var g in gl.VatEntries
                     .Where(v => v.Type != VatEntryType.Settlement && !v.Reversed && v.VatDate >= from && v.VatDate <= to)
                     .GroupBy(v => (v.Type, Code: gl.TaxCodeOf(v)))
                     .OrderBy(g => g.Key.Type).ThenBy(g => g.Key.Code))
        {
            var amt = Round(-g.Sum(v => v.Amount), dec);
            tAmt += amt;
            rows.Add(new Dictionary<string, object?>
            {
                ["rowNo"] = idx.ToString(),
                ["boxNo"] = g.Key.Code,
                ["description"] = $"{g.Key.Type} VAT - {g.Key.Code}",
                ["lineType"] = "VatEntryTotaling",
                ["amount"] = amt
            });
            idx += 10;
        }

        totals["amount"] = Round(tAmt, dec);
        return MakeReport(gl, def, $"Period: {from:yyyy-MM-dd} to {to:yyyy-MM-dd}", cols, rows, totals);
    }

    static TabularReport BuildVatSalesBook(GlBook gl, StandardReportDef def, DateTime from, DateTime to, string? party)
    {
        var dec = Dec(gl);
        var cols = new List<ReportColumn>
        {
            new("vatDate", "VAT Date", "left", "date"),
            new("docNo", "Document No."),
            new("docType", "Doc. Type"),
            new("partyName", "Customer"),
            new("vatRegNo", "VAT Reg. No."),
            new("taxCode", "Tax Code"),
            new("netAmount", "Taxable Base", "right", "currency"),
            new("vatAmount", "Output VAT", "right", "currency"),
            new("grossAmount", "Gross Total", "right", "currency")
        };

        var rows = new List<Dictionary<string, object?>>();
        decimal tNet = 0, tVat = 0, tGross = 0;

        foreach (var v in gl.VatEntries
                     .Where(v => v.Type == VatEntryType.Sale && !v.Reversed && v.VatDate >= from && v.VatDate <= to)
                     .OrderBy(v => v.VatDate).ThenBy(v => v.No))
        {
            var c = gl.M.ContactById(v.ContactId);
            if (!MatchesParty(c, party)) continue;

            // Flip G/L credit sign so sales invoices are positive and sales credit memos are negative
            var net = Round(-v.Base, dec);
            var vat = Round(-v.Amount, dec);
            var gross = Round(net + vat, dec);
            tNet += net; tVat += vat; tGross += gross;

            rows.Add(new Dictionary<string, object?>
            {
                ["vatDate"] = v.VatDate.ToString("yyyy-MM-dd"),
                ["docNo"] = v.DocNo,
                ["docType"] = v.DocType,
                ["partyName"] = c?.Name ?? "",
                ["vatRegNo"] = !string.IsNullOrEmpty(v.VatRegNo) ? v.VatRegNo : (c?.VatRegNo ?? ""),
                ["taxCode"] = gl.TaxCodeOf(v),
                ["netAmount"] = net,
                ["vatAmount"] = vat,
                ["grossAmount"] = gross
            });
        }

        var totals = new Dictionary<string, object?>
        {
            ["netAmount"] = Round(tNet, dec),
            ["vatAmount"] = Round(tVat, dec),
            ["grossAmount"] = Round(tGross, dec)
        };

        return MakeReport(gl, def, $"Sales VAT Period: {from:yyyy-MM-dd} to {to:yyyy-MM-dd}", cols, rows, totals);
    }

    static TabularReport BuildVatPurchaseBook(GlBook gl, StandardReportDef def, DateTime from, DateTime to, string? party)
    {
        var dec = Dec(gl);
        var cols = new List<ReportColumn>
        {
            new("vatDate", "VAT Date", "left", "date"),
            new("docNo", "Document No."),
            new("docType", "Doc. Type"),
            new("partyName", "Vendor"),
            new("vatRegNo", "VAT Reg. No."),
            new("taxCode", "Tax Code"),
            new("netAmount", "Taxable Base", "right", "currency"),
            new("vatAmount", "Input VAT", "right", "currency"),
            new("nonDeductibleVat", "Non-Deductible", "right", "currency"),
            new("grossAmount", "Gross Total", "right", "currency")
        };

        var rows = new List<Dictionary<string, object?>>();
        decimal tNet = 0, tVat = 0, tNd = 0, tGross = 0;

        foreach (var v in gl.VatEntries
                     .Where(v => v.Type == VatEntryType.Purchase && !v.Reversed && v.VatDate >= from && v.VatDate <= to)
                     .OrderBy(v => v.VatDate).ThenBy(v => v.No))
        {
            var c = gl.M.ContactById(v.ContactId);
            if (!MatchesParty(c, party)) continue;

            var net = Round(v.Base, dec);
            var vat = Round(v.Amount, dec);
            var nd = Round(v.NonDeductible, dec);
            var gross = Round(net + vat + nd, dec);
            tNet += net; tVat += vat; tNd += nd; tGross += gross;

            rows.Add(new Dictionary<string, object?>
            {
                ["vatDate"] = v.VatDate.ToString("yyyy-MM-dd"),
                ["docNo"] = v.DocNo,
                ["docType"] = v.DocType,
                ["partyName"] = c?.Name ?? "",
                ["vatRegNo"] = !string.IsNullOrEmpty(v.VatRegNo) ? v.VatRegNo : (c?.VatRegNo ?? ""),
                ["taxCode"] = gl.TaxCodeOf(v),
                ["netAmount"] = net,
                ["vatAmount"] = vat,
                ["nonDeductibleVat"] = nd,
                ["grossAmount"] = gross
            });
        }

        var totals = new Dictionary<string, object?>
        {
            ["netAmount"] = Round(tNet, dec),
            ["vatAmount"] = Round(tVat, dec),
            ["nonDeductibleVat"] = Round(tNd, dec),
            ["grossAmount"] = Round(tGross, dec)
        };

        return MakeReport(gl, def, $"Purchase VAT Period: {from:yyyy-MM-dd} to {to:yyyy-MM-dd}", cols, rows, totals);
    }

    static TabularReport BuildVatListing(GlBook gl, StandardReportDef def, DateTime from, DateTime to, string? party)
    {
        var dec = Dec(gl);
        var cols = new List<ReportColumn>
        {
            new("type", "Type"),
            new("vatDate", "VAT Date", "left", "date"),
            new("docNo", "Document No."),
            new("partyName", "Party"),
            new("vatRegNo", "VAT Reg. No."),
            new("taxCode", "Tax Code"),
            new("tags", "Report Tags"),
            new("baseAmount", "Base", "right", "currency"),
            new("vatAmount", "VAT Amount", "right", "currency"),
            new("nonDeductible", "Non-Deductible", "right", "currency"),
            new("status", "Status")
        };

        var rows = new List<Dictionary<string, object?>>();
        decimal tBase = 0, tVat = 0, tNd = 0;

        foreach (var v in gl.VatEntries
                     .Where(v => v.Type != VatEntryType.Settlement && !v.Reversed && v.VatDate >= from && v.VatDate <= to)
                     .OrderBy(v => v.Type).ThenBy(v => v.VatDate).ThenBy(v => v.No))
        {
            var c = gl.M.ContactById(v.ContactId);
            if (!MatchesParty(c, party)) continue;

            var b = Round(v.Base, dec);
            var a = Round(v.Amount, dec);
            var nd = Round(v.NonDeductible, dec);
            tBase += b; tVat += a; tNd += nd;

            rows.Add(new Dictionary<string, object?>
            {
                ["type"] = v.Type.ToString(),
                ["vatDate"] = v.VatDate.ToString("yyyy-MM-dd"),
                ["docNo"] = v.DocNo,
                ["partyName"] = c?.Name ?? "",
                ["vatRegNo"] = !string.IsNullOrEmpty(v.VatRegNo) ? v.VatRegNo : (c?.VatRegNo ?? ""),
                ["taxCode"] = gl.TaxCodeOf(v),
                ["tags"] = string.Join(", ", v.Tags),
                ["baseAmount"] = b,
                ["vatAmount"] = a,
                ["nonDeductible"] = nd,
                ["status"] = v.Closed ? "Closed" : v.IsUnrealized ? "Unrealized" : "Open"
            });
        }

        var totals = new Dictionary<string, object?>
        {
            ["baseAmount"] = Round(tBase, dec),
            ["vatAmount"] = Round(tVat, dec),
            ["nonDeductible"] = Round(tNd, dec)
        };

        return MakeReport(gl, def, $"Period: {from:yyyy-MM-dd} to {to:yyyy-MM-dd}", cols, rows, totals);
    }

    static TabularReport BuildWhtReport(GlBook gl, StandardReportDef def, DateTime from, DateTime to, string? party)
    {
        var dec = Dec(gl);
        var cols = new List<ReportColumn>
        {
            new("whtType", "Direction"),
            new("returnForm", "Return Form"),
            new("revenueType", "Revenue Type"),
            new("partyName", "Party"),
            new("vatRegNo", "Tax ID"),
            new("ratePercent", "Rate %", "right", "number"),
            new("entryCount", "Entries", "right", "integer"),
            new("baseAmount", "Base Amount", "right", "currency"),
            new("whtAmount", "WHT Amount", "right", "currency")
        };

        var entries = gl.WhtIn(null, from, to)
            .Where(w => MatchesParty(gl.M.ContactById(w.ContactId), party))
            .ToList();

        var rows = new List<Dictionary<string, object?>>();
        int tCount = 0;
        decimal tBase = 0, tWht = 0;

        foreach (var g in entries
                     .GroupBy(w => (w.Type, w.ReturnForm, w.RevenueType, w.ContactId, w.Percent))
                     .OrderBy(g => g.Key.Type).ThenBy(g => g.Key.ReturnForm).ThenBy(g => g.Key.RevenueType))
        {
            var c = gl.M.ContactById(g.Key.ContactId);
            var cnt = g.Count();
            var bas = Round(g.Sum(x => x.Base), dec);
            var amt = Round(g.Sum(x => x.Amount), dec);
            tCount += cnt; tBase += bas; tWht += amt;

            rows.Add(new Dictionary<string, object?>
            {
                ["whtType"] = g.Key.Type == WhtEntryType.Purchase ? "Withheld (AP)" : "Withheld by Customer (AR)",
                ["returnForm"] = g.Key.ReturnForm,
                ["revenueType"] = g.Key.RevenueType,
                ["partyName"] = c?.Name ?? "",
                ["vatRegNo"] = g.First().VatRegNo is { Length: > 0 } vr ? vr : (c?.VatRegNo ?? ""),
                ["ratePercent"] = g.Key.Percent,
                ["entryCount"] = cnt,
                ["baseAmount"] = bas,
                ["whtAmount"] = amt
            });
        }

        var totals = new Dictionary<string, object?>
        {
            ["entryCount"] = tCount,
            ["baseAmount"] = Round(tBase, dec),
            ["whtAmount"] = Round(tWht, dec)
        };

        return MakeReport(gl, def, $"Period: {from:yyyy-MM-dd} to {to:yyyy-MM-dd}", cols, rows, totals);
    }

    // =========================================================================
    // Inventory Reports
    // =========================================================================

    static TabularReport BuildInventoryValuation(GlBook gl, StandardReportDef def, DateTime from, DateTime to)
    {
        var dec = Dec(gl);
        var cols = new List<ReportColumn>
        {
            new("itemNo", "Item No."),
            new("itemName", "Item Name"),
            new("costingMethod", "Costing"),
            new("openingQty", "Opening Qty", "right", "number"),
            new("openingValue", "Opening Value", "right", "currency"),
            new("increaseQty", "Increases Qty", "right", "number"),
            new("increaseValue", "Increases Value", "right", "currency"),
            new("decreaseQty", "Decreases Qty", "right", "number"),
            new("decreaseValue", "Decreases Value", "right", "currency"),
            new("endingQty", "Ending Qty", "right", "number"),
            new("endingValue", "Ending Value", "right", "currency"),
            new("unitCost", "Unit Cost", "right", "currency")
        };

        var ileByNo = gl.Iles.ToDictionary(i => i.No);
        var rows = new List<Dictionary<string, object?>>();
        decimal tOpenQ = 0, tOpenV = 0, tIncQ = 0, tIncV = 0, tDecQ = 0, tDecV = 0, tEndQ = 0, tEndV = 0;

        foreach (var item in gl.M.Items.Where(i => i.Type == ItemType.Inventory).OrderBy(i => i.No, StringComparer.Ordinal))
        {
            var iles = gl.Iles.Where(e => e.ItemId == item.Id).ToList();
            var vals = gl.Values.Where(v => v.ItemId == item.Id).ToList();

            var openQ = iles.Where(e => e.Date < from).Sum(e => e.Qty);
            var openV = Round(vals.Where(v => v.ValuationDate < from).Sum(v => v.Amount), dec);
            var incQ = iles.Where(e => e.Date >= from && e.Date <= to && e.Qty > 0).Sum(e => e.Qty);
            var decQ = iles.Where(e => e.Date >= from && e.Date <= to && e.Qty < 0).Sum(e => -e.Qty);

            var incV = Round(vals.Where(v => v.ValuationDate >= from && v.ValuationDate <= to
                && ileByNo.TryGetValue(v.IleNo, out var ile) && ile.Qty > 0).Sum(v => v.Amount), dec);
            var decV = Round(vals.Where(v => v.ValuationDate >= from && v.ValuationDate <= to
                && ileByNo.TryGetValue(v.IleNo, out var ile) && ile.Qty < 0).Sum(v => -v.Amount), dec);

            var endQ = openQ + incQ - decQ;
            var endV = Round(openV + incV - decV, dec);
            if (openQ == 0 && incQ == 0 && decQ == 0 && openV == 0 && incV == 0 && decV == 0) continue;

            var unitCost = endQ != 0 ? Round(endV / endQ, dec) : 0m;
            tOpenQ += openQ; tOpenV += openV; tIncQ += incQ; tIncV += incV;
            tDecQ += decQ; tDecV += decV; tEndQ += endQ; tEndV += endV;

            rows.Add(new Dictionary<string, object?>
            {
                ["itemNo"] = item.No,
                ["itemName"] = item.Name,
                ["costingMethod"] = item.Costing.ToString(),
                ["openingQty"] = openQ,
                ["openingValue"] = openV,
                ["increaseQty"] = incQ,
                ["increaseValue"] = incV,
                ["decreaseQty"] = decQ,
                ["decreaseValue"] = decV,
                ["endingQty"] = endQ,
                ["endingValue"] = endV,
                ["unitCost"] = unitCost
            });
        }

        var totals = new Dictionary<string, object?>
        {
            ["openingQty"] = tOpenQ,
            ["openingValue"] = Round(tOpenV, dec),
            ["increaseQty"] = tIncQ,
            ["increaseValue"] = Round(tIncV, dec),
            ["decreaseQty"] = tDecQ,
            ["decreaseValue"] = Round(tDecV, dec),
            ["endingQty"] = tEndQ,
            ["endingValue"] = Round(tEndV, dec)
        };

        return MakeReport(gl, def, $"Period: {from:yyyy-MM-dd} to {to:yyyy-MM-dd}", cols, rows, totals);
    }

    static TabularReport BuildInventoryGlRecon(GlBook gl, StandardReportDef def, DateTime asOf)
    {
        var dec = Dec(gl);
        var cols = new List<ReportColumn>
        {
            new("accountCode", "Inventory G/L Acc."),
            new("accountName", "Account Name"),
            new("inventoryValue", "Subledger Actual", "right", "currency"),
            new("expectedCost", "Subledger Expected", "right", "currency"),
            new("glBalance", "G/L Balance", "right", "currency"),
            new("variance", "Variance", "right", "currency"),
            new("pendingAdjustment", "Pending Cost Adj.", "right", "currency")
        };

        var valsUpTo = gl.Values.Where(v => v.Date <= asOf).ToList();
        var pendingByAcc = gl.PendingAdjustments()
            .GroupBy(p => p.Acc).ToDictionary(g => g.Key, g => g.Sum(p => p.Diff));

        var invAccounts = gl.M.InventorySetups
            .SelectMany(s => new[] { s.InventoryAccountId, s.InterimAccountId })
            .Concat(valsUpTo.Select(v => (int)v.InvAccountId))
            .Where(id => id != 0)
            .Distinct()
            .OrderBy(id => gl.M.Acc(id)?.Code ?? "", StringComparer.Ordinal)
            .ToList();

        var rows = new List<Dictionary<string, object?>>();
        decimal tAct = 0, tExp = 0, tGl = 0, tVar = 0, tPend = 0;

        foreach (var accId in invAccounts)
        {
            var acc = gl.M.Acc(accId);
            var actual = Round(valsUpTo.Where(v => v.InvAccountId == accId).Sum(v => v.ActualAmount), dec);
            var expected = Round(valsUpTo.Where(v => v.InvAccountId == accId).Sum(v => v.ExpectedAmount), dec);
            var glBal = Round(gl.Entries.Where(e => e.AccountId == accId && e.Date <= asOf).Sum(e => e.Debit - e.Credit), dec);
            var subTotal = Round(actual + expected, dec);
            var variance = Round(subTotal - glBal, dec);
            var pending = Round(pendingByAcc.GetValueOrDefault(accId), dec);

            tAct += actual; tExp += expected; tGl += glBal; tVar += variance; tPend += pending;

            rows.Add(new Dictionary<string, object?>
            {
                ["accountCode"] = acc?.Code ?? $"#{accId}",
                ["accountName"] = acc?.Name ?? "",
                ["inventoryValue"] = actual,
                ["expectedCost"] = expected,
                ["glBalance"] = glBal,
                ["variance"] = variance,
                ["pendingAdjustment"] = pending
            });
        }

        var totals = new Dictionary<string, object?>
        {
            ["inventoryValue"] = Round(tAct, dec),
            ["expectedCost"] = Round(tExp, dec),
            ["glBalance"] = Round(tGl, dec),
            ["variance"] = Round(tVar, dec),
            ["pendingAdjustment"] = Round(tPend, dec)
        };

        return MakeReport(gl, def, $"Reconciliation as of {asOf:yyyy-MM-dd}", cols, rows, totals);
    }

    // =========================================================================
    // Banking & Batch / Utility Reports
    // =========================================================================

    static TabularReport BuildBankAccReconTest(GlBook gl, StandardReportDef def, DateTime asOf)
    {
        var dec = Dec(gl);

        if (gl.BankRecs.Count > 0)
        {
            var cols = new List<ReportColumn>
            {
                new("bankCode", "Bank Acc."),
                new("statementNo", "Statement No."),
                new("type", "Type"),
                new("statementDate", "Statement Date", "left", "date"),
                new("balanceLastStatement", "Last Stmt Bal.", "right", "currency"),
                new("linesTotal", "Statement Lines", "right", "currency"),
                new("endingBalance", "Ending Balance", "right", "currency"),
                new("glBalanceLcy", "G/L Balance (LCY)", "right", "currency"),
                new("unmatchedDiff", "Unmatched Diff", "right", "currency"),
                new("status", "Status"),
                new("warnings", "Test Warnings")
            };

            var rows = new List<Dictionary<string, object?>>();
            decimal tEnd = 0, tGl = 0, tDiff = 0;

            foreach (var rec in gl.BankRecs.OrderBy(r => r.Bank).ThenBy(r => r.StatementNo))
            {
                var linesTotal = Round(rec.Lines.Sum(l => l.Amount), dec);
                var glBal = Round(gl.BankBalanceLcy(rec.BankAccountId, rec.StatementDate), dec);
                var diff = Round(rec.Lines.Sum(l => gl.LineDifference(rec, l)), dec);
                var warnings = rec.Posted ? "" : string.Join("; ", gl.RecErrors(rec));
                tEnd += Round(rec.EndingBalance, dec);
                tGl += glBal;
                tDiff += diff;

                rows.Add(new Dictionary<string, object?>
                {
                    ["bankCode"] = gl.BankCodeOf(rec),
                    ["statementNo"] = rec.StatementNo,
                    ["type"] = rec.Type == BankRecType.PaymentRec ? "Payment Rec" : "Bank Rec",
                    ["statementDate"] = rec.StatementDate.ToString("yyyy-MM-dd"),
                    ["balanceLastStatement"] = Round(rec.BalanceLastStatement, dec),
                    ["linesTotal"] = linesTotal,
                    ["endingBalance"] = Round(rec.EndingBalance, dec),
                    ["glBalanceLcy"] = glBal,
                    ["unmatchedDiff"] = diff,
                    ["status"] = rec.Posted ? "Posted" : (warnings == "" ? "Ready to Post" : "Has Warnings"),
                    ["warnings"] = warnings
                });
            }

            var totals = new Dictionary<string, object?>
            {
                ["endingBalance"] = Round(tEnd, dec),
                ["glBalanceLcy"] = Round(tGl, dec),
                ["unmatchedDiff"] = Round(tDiff, dec)
            };

            return MakeReport(gl, def, $"Reconciliation Test Report as of {asOf:yyyy-MM-dd}", cols, rows, totals);
        }

        var bankCols = new List<ReportColumn>
        {
            new("bankCode", "Bank Acc."),
            new("name", "Bank Name"),
            new("currency", "Currency"),
            new("lastStatementNo", "Last Stmt No."),
            new("balanceLastStatement", "Last Stmt Bal.", "right", "currency"),
            new("bookBalance", "Book Balance", "right", "currency"),
            new("bookBalanceLcy", "Book Balance (LCY)", "right", "currency"),
            new("openEntries", "Open Bank Entries", "right", "integer")
        };

        var bankRows = new List<Dictionary<string, object?>>();
        decimal totalLcy = 0;
        int totalOpen = 0;

        foreach (var b in gl.M.BankAccounts.OrderBy(x => x.Code, StringComparer.Ordinal))
        {
            var bal = Round(gl.BankBalance(b.Id, asOf), dec);
            var balLcy = Round(gl.BankBalanceLcy(b.Id, asOf), dec);
            var open = gl.BankEntries.Count(e => e.BankAccountId == b.Id && e.Open && !e.Reversed && e.Date <= asOf);
            totalLcy += balLcy;
            totalOpen += open;

            bankRows.Add(new Dictionary<string, object?>
            {
                ["bankCode"] = b.Code,
                ["name"] = b.Name,
                ["currency"] = string.IsNullOrEmpty(b.Currency) ? gl.Company.Currency : b.Currency,
                ["lastStatementNo"] = b.LastStatementNo,
                ["balanceLastStatement"] = Round(b.BalanceLastStatement, dec),
                ["bookBalance"] = bal,
                ["bookBalanceLcy"] = balLcy,
                ["openEntries"] = open
            });
        }

        return MakeReport(
            gl,
            def,
            $"No open bank reconciliation statements — showing bank balances as of {asOf:yyyy-MM-dd}",
            bankCols,
            bankRows,
            new Dictionary<string, object?> { ["bookBalanceLcy"] = Round(totalLcy, dec), ["openEntries"] = totalOpen });
    }

    static TabularReport BuildExchRateAdjustment(GlBook gl, StandardReportDef def, DateTime asOf)
    {
        var dec = Dec(gl);
        var cols = new List<ReportColumn>
        {
            new("accountType", "Account Type"),
            new("group", "Group / Bank"),
            new("name", "Name"),
            new("currency", "Currency"),
            new("docNo", "Document No."),
            new("remainingFcy", "Remaining (FCY)", "right", "currency"),
            new("remainingLcy", "Current (LCY)", "right", "currency"),
            new("adjRate", "Adj. Rate", "right", "number"),
            new("newLcy", "Revalued (LCY)", "right", "currency"),
            new("adjustmentDiff", "Gain / (Loss)", "right", "currency")
        };

        var lines = gl.ExchAdjLines(new ExchAdjReq(asOf));
        var rows = new List<Dictionary<string, object?>>();
        decimal tCur = 0, tNew = 0, tDiff = 0;

        foreach (var l in lines)
        {
            var curLcy = Round(l.RemainingLcy, dec);
            var newLcy = Round(l.NewLcy, dec);
            var diff = Round(l.Diff, dec);
            tCur += curLcy; tNew += newLcy; tDiff += diff;

            rows.Add(new Dictionary<string, object?>
            {
                ["accountType"] = l.AccountType,
                ["group"] = l.Group,
                ["name"] = l.Name,
                ["currency"] = l.Currency,
                ["docNo"] = l.DocNo,
                ["remainingFcy"] = Round(l.Remaining, dec),
                ["remainingLcy"] = curLcy,
                ["adjRate"] = l.Rate,
                ["newLcy"] = newLcy,
                ["adjustmentDiff"] = diff
            });
        }

        var totals = new Dictionary<string, object?>
        {
            ["remainingLcy"] = Round(tCur, dec),
            ["newLcy"] = Round(tNew, dec),
            ["adjustmentDiff"] = Round(tDiff, dec)
        };

        return MakeReport(gl, def, $"FX Revaluation Preview as of {asOf:yyyy-MM-dd}", cols, rows, totals);
    }

    static TabularReport BuildCloseIncomeStatement(GlBook gl, StandardReportDef def, DateTime asOf)
    {
        var dec = Dec(gl);
        var year = asOf.Year;
        var cols = new List<ReportColumn>
        {
            new("accountCode", "Account No."),
            new("accountName", "Account Name"),
            new("ytdBalance", "YTD Balance", "right", "currency"),
            new("closingDebit", "Closing Debit", "right", "currency"),
            new("closingCredit", "Closing Credit", "right", "currency")
        };

        var alreadyClosed = gl.Entries.Any(e => e.Closing && e.Date.Year == year);
        var pnl = gl.Entries
            .Where(e => e.Date.Year == year && gl.InfoOf(e.AccountId).IncomeStatement)
            .GroupBy(e => e.AccountId)
            .Select(g => (Acc: gl.M.Acc(g.Key), Bal: Round(g.Sum(e => e.Debit - e.Credit), dec)))
            .Where(x => x.Bal != 0)
            .OrderBy(x => x.Acc?.Code ?? "", StringComparer.Ordinal)
            .ToList();

        var rows = new List<Dictionary<string, object?>>();
        decimal tBal = 0, tDr = 0, tCr = 0;

        foreach (var (acc, bal) in pnl)
        {
            var closeAmt = -bal;
            var dr = closeAmt > 0 ? closeAmt : 0m;
            var cr = closeAmt < 0 ? -closeAmt : 0m;
            tBal += bal; tDr += dr; tCr += cr;

            rows.Add(new Dictionary<string, object?>
            {
                ["accountCode"] = acc?.Code ?? "",
                ["accountName"] = acc?.Name ?? "",
                ["ytdBalance"] = bal,
                ["closingDebit"] = dr,
                ["closingCredit"] = cr
            });
        }

        if (tBal != 0)
        {
            var reAcc = gl.M.Accounts.FirstOrDefault(a => a.Code == "4104");
            var reDr = tBal > 0 ? tBal : 0m;
            var reCr = tBal < 0 ? -tBal : 0m;
            tDr += reDr; tCr += reCr;

            rows.Add(new Dictionary<string, object?>
            {
                ["accountCode"] = reAcc?.Code ?? "4104",
                ["accountName"] = (reAcc?.Name ?? "Retained Earnings") + " (Net Profit/Loss Offset)",
                ["ytdBalance"] = 0m,
                ["closingDebit"] = reDr,
                ["closingCredit"] = reCr
            });
        }

        var totals = new Dictionary<string, object?>
        {
            ["ytdBalance"] = Round(tBal, dec),
            ["closingDebit"] = Round(tDr, dec),
            ["closingCredit"] = Round(tCr, dec)
        };

        var status = alreadyClosed ? $"Year {year} already closed" : $"Preview for Fiscal Year {year} (C{year}-12-31)";
        return MakeReport(gl, def, status, cols, rows, totals);
    }

    static TabularReport BuildCreateFiscalYear(GlBook gl, StandardReportDef def, DateTime from)
    {
        var year = from.Year;
        var cols = new List<ReportColumn>
        {
            new("periodNo", "Period"),
            new("startDate", "Start Date", "left", "date"),
            new("endDate", "End Date", "left", "date"),
            new("postingAllowed", "Posting Window"),
            new("glEntries", "G/L Entries", "right", "integer"),
            new("vatPeriodStatus", "VAT Period Status")
        };

        var rows = new List<Dictionary<string, object?>>();
        var totalEntries = 0;

        for (var m = 1; m <= 12; m++)
        {
            var start = new DateTime(year, m, 1);
            var end = start.AddMonths(1).AddDays(-1);
            var code = $"{year}-{m:00}";
            var count = gl.Entries.Count(e => e.Date >= start && e.Date <= end);
            totalEntries += count;
            var vatPeriod = gl.VatPeriods.FirstOrDefault(p => p.No == code);
            var allowed = end >= gl.AllowFrom && start <= gl.AllowTo ? "Open" : "Outside Allow Range";

            rows.Add(new Dictionary<string, object?>
            {
                ["periodNo"] = code,
                ["startDate"] = start.ToString("yyyy-MM-dd"),
                ["endDate"] = end.ToString("yyyy-MM-dd"),
                ["postingAllowed"] = allowed,
                ["glEntries"] = count,
                ["vatPeriodStatus"] = vatPeriod?.Status.ToString() ?? "Not Created"
            });
        }

        return MakeReport(
            gl,
            def,
            $"Fiscal Year {year} | Allowed Posting: {gl.AllowFrom:yyyy-MM-dd} .. {gl.AllowTo:yyyy-MM-dd}",
            cols,
            rows,
            new Dictionary<string, object?> { ["glEntries"] = totalEntries });
    }

    static TabularReport BuildAdjustCostPreview(GlBook gl, StandardReportDef def, DateTime asOf)
    {
        var dec = Dec(gl);
        var cols = new List<ReportColumn>
        {
            new("ileNo", "ILE No.", "right", "integer"),
            new("itemNo", "Item No."),
            new("itemName", "Item Name"),
            new("docNo", "Document No."),
            new("postingDate", "Adj. Date", "left", "date"),
            new("accountCode", "Inventory Acc."),
            new("costDiff", "Pending Adjustment", "right", "currency")
        };

        var pending = gl.PendingAdjustments();
        var rows = new List<Dictionary<string, object?>>();
        decimal tDiff = 0;

        foreach (var p in pending)
        {
            var item = gl.M.ItemById(p.Ile.ItemId);
            var acc = gl.M.Acc(p.Acc);
            var diff = Round(p.Diff, dec);
            tDiff += diff;

            rows.Add(new Dictionary<string, object?>
            {
                ["ileNo"] = p.Ile.No,
                ["itemNo"] = item?.No ?? "",
                ["itemName"] = item?.Name ?? "",
                ["docNo"] = p.Ile.DocNo,
                ["postingDate"] = p.Date.ToString("yyyy-MM-dd"),
                ["accountCode"] = acc?.Code ?? $"#{p.Acc}",
                ["costDiff"] = diff
            });
        }

        return MakeReport(
            gl,
            def,
            $"Pending Cost Adjustments Preview as of {asOf:yyyy-MM-dd} ({rows.Count} entries)",
            cols,
            rows,
            new Dictionary<string, object?> { ["costDiff"] = Round(tDiff, dec) });
    }

    static TabularReport BuildPostInventoryCostPreview(GlBook gl, StandardReportDef def, DateTime from, DateTime to)
    {
        var dec = Dec(gl);
        var cols = new List<ReportColumn>
        {
            new("itemNo", "Item No."),
            new("itemName", "Item Name"),
            new("accountCode", "Inventory Acc."),
            new("valueEntries", "Value Entries", "right", "integer"),
            new("actualCost", "Actual Cost", "right", "currency"),
            new("expectedCost", "Expected Cost", "right", "currency"),
            new("expectedPostedToGl", "Expected Posted G/L", "right", "currency"),
            new("unpostedExpected", "Unposted Expected", "right", "currency")
        };

        var rows = new List<Dictionary<string, object?>>();
        int tCnt = 0;
        decimal tAct = 0, tExp = 0, tPosted = 0, tUnposted = 0;

        foreach (var g in gl.Values
                     .Where(v => v.Date >= from && v.Date <= to)
                     .GroupBy(v => (v.ItemId, v.InvAccountId)))
        {
            var item = gl.M.ItemById(g.Key.ItemId);
            var acc = gl.M.Acc(g.Key.InvAccountId);
            var cnt = g.Count();
            var act = Round(g.Sum(v => v.ActualAmount), dec);
            var exp = Round(g.Sum(v => v.ExpectedAmount), dec);
            var posted = Round(g.Sum(v => v.ExpectedPostedToGl), dec);
            var unposted = Round(exp - posted, dec);

            tCnt += cnt; tAct += act; tExp += exp; tPosted += posted; tUnposted += unposted;

            rows.Add(new Dictionary<string, object?>
            {
                ["itemNo"] = item?.No ?? "",
                ["itemName"] = item?.Name ?? "",
                ["accountCode"] = acc?.Code ?? $"#{g.Key.InvAccountId}",
                ["valueEntries"] = cnt,
                ["actualCost"] = act,
                ["expectedCost"] = exp,
                ["expectedPostedToGl"] = posted,
                ["unpostedExpected"] = unposted
            });
        }

        return MakeReport(
            gl,
            def,
            $"Period: {from:yyyy-MM-dd} to {to:yyyy-MM-dd} | Expected Cost Posting to G/L: {(gl.M.InvSetup.ExpectedCostPostingToGl ? "Enabled" : "Disabled")}",
            cols,
            rows,
            new Dictionary<string, object?>
            {
                ["valueEntries"] = tCnt,
                ["actualCost"] = Round(tAct, dec),
                ["expectedCost"] = Round(tExp, dec),
                ["expectedPostedToGl"] = Round(tPosted, dec),
                ["unpostedExpected"] = Round(tUnposted, dec)
            });
    }

    static TabularReport BuildAdjustAddReportingCurrency(GlBook gl, StandardReportDef def, DateTime from, DateTime to)
    {
        var dec = Dec(gl);
        var returnCur = string.IsNullOrWhiteSpace(gl.Company.ReturnCurrency) ? "(Not Configured)" : gl.Company.ReturnCurrency;
        var latestRate = string.IsNullOrWhiteSpace(gl.Company.ReturnCurrency)
            ? null
            : gl.M.ReturnRates
                .Where(r => r.Currency == gl.Company.ReturnCurrency && r.Date <= to)
                .OrderByDescending(r => r.Date)
                .FirstOrDefault();

        var cols = new List<ReportColumn>
        {
            new("scope", "Ledger Scope"),
            new("entryCount", "Entries in Period", "right", "integer"),
            new("lcyTotal", "Base / Net (LCY)", "right", "currency"),
            new("reportingCurrency", "Reporting Currency"),
            new("exchangeRate", "Applied Rate", "right", "number"),
            new("convertedTotal", "Estimated Reporting Amt.", "right", "currency")
        };

        var rate = latestRate?.Rate ?? 1m;
        var rDec = gl.Company.ReturnCurrencyDecimals;

        var glEntries = gl.Entries.Where(e => e.Date >= from && e.Date <= to).ToList();
        var vatEntries = gl.VatEntries.Where(v => v.Type != VatEntryType.Settlement && v.VatDate >= from && v.VatDate <= to).ToList();
        var whtEntries = gl.WhtEntries.Where(w => w.Date >= from && w.Date <= to).ToList();

        var glAmt = Round(glEntries.Sum(e => e.Debit), dec);
        var vatAmt = Round(vatEntries.Sum(v => Math.Abs(v.Amount)), dec);
        var whtAmt = Round(whtEntries.Sum(w => w.Amount), dec);

        var rows = new List<Dictionary<string, object?>>
        {
            new()
            {
                ["scope"] = "General Ledger Entries (Debit Turnover)",
                ["entryCount"] = glEntries.Count,
                ["lcyTotal"] = glAmt,
                ["reportingCurrency"] = returnCur,
                ["exchangeRate"] = latestRate?.Rate ?? 0m,
                ["convertedTotal"] = latestRate != null ? Round(glAmt * rate, rDec) : 0m
            },
            new()
            {
                ["scope"] = "VAT Entries (Open + Closed)",
                ["entryCount"] = vatEntries.Count,
                ["lcyTotal"] = vatAmt,
                ["reportingCurrency"] = returnCur,
                ["exchangeRate"] = latestRate?.Rate ?? 0m,
                ["convertedTotal"] = latestRate != null ? Round(vatAmt * rate, rDec) : 0m
            },
            new()
            {
                ["scope"] = "Withholding Tax Entries",
                ["entryCount"] = whtEntries.Count,
                ["lcyTotal"] = whtAmt,
                ["reportingCurrency"] = returnCur,
                ["exchangeRate"] = latestRate?.Rate ?? 0m,
                ["convertedTotal"] = latestRate != null ? Round(whtAmt * rate, rDec) : 0m
            }
        };

        return MakeReport(
            gl,
            def,
            $"Period: {from:yyyy-MM-dd} to {to:yyyy-MM-dd} | Return Currency: {returnCur} (Rate Date: {latestRate?.Date.ToString("yyyy-MM-dd") ?? "N/A"})",
            cols,
            rows,
            new Dictionary<string, object?>
            {
                ["entryCount"] = glEntries.Count + vatEntries.Count + whtEntries.Count,
                ["lcyTotal"] = Round(glAmt + vatAmt + whtAmt, dec)
            });
    }

    TabularReport BuildChangeLogDeletePreview(GlBook gl, int bookId, StandardReportDef def, DateTime asOf)
    {
        var cols = new List<ReportColumn>
        {
            new("source", "Log Source"),
            new("entityType", "Table / Entity"),
            new("totalEntries", "Total Entries", "right", "integer"),
            new("purgeableEntries", "Older Than Cutoff", "right", "integer"),
            new("protectedEntries", "Protected", "right", "integer"),
            new("oldestUtc", "Oldest Entry"),
            new("newestUtc", "Newest Entry")
        };

        var cutoff = asOf;
        var rows = new List<Dictionary<string, object?>>();
        int tAll = 0, tPurge = 0, tProt = 0;

        foreach (var g in gl.M.ChangeLog.GroupBy(c => c.Table).OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase))
        {
            var isProt = g.Key.Equals("GL_ENTRY", StringComparison.OrdinalIgnoreCase);
            var all = g.Count();
            var older = g.Count(x => x.Time < cutoff);
            var purge = isProt ? 0 : older;
            var prot = isProt ? all : 0;
            tAll += all; tPurge += purge; tProt += prot;

            rows.Add(new Dictionary<string, object?>
            {
                ["source"] = "Master Setup ChangeLog",
                ["entityType"] = g.Key,
                ["totalEntries"] = all,
                ["purgeableEntries"] = purge,
                ["protectedEntries"] = prot,
                ["oldestUtc"] = g.Min(x => x.Time).ToString("yyyy-MM-dd HH:mm"),
                ["newestUtc"] = g.Max(x => x.Time).ToString("yyyy-MM-dd HH:mm")
            });
        }

        var fieldChanges = historyStore.QueryChanges(bookId, limit: 1000);
        foreach (var g in fieldChanges.GroupBy(c => c.EntityType).OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase))
        {
            var isProt = g.Key.Equals("GL_ENTRY", StringComparison.OrdinalIgnoreCase);
            var all = g.Count();
            var older = g.Count(x => x.TimestampUtc < cutoff);
            var purge = isProt ? 0 : older;
            var prot = isProt ? all : 0;
            tAll += all; tPurge += purge; tProt += prot;

            rows.Add(new Dictionary<string, object?>
            {
                ["source"] = "Field History Log",
                ["entityType"] = g.Key,
                ["totalEntries"] = all,
                ["purgeableEntries"] = purge,
                ["protectedEntries"] = prot,
                ["oldestUtc"] = g.Min(x => x.TimestampUtc).ToString("yyyy-MM-dd HH:mm"),
                ["newestUtc"] = g.Max(x => x.TimestampUtc).ToString("yyyy-MM-dd HH:mm")
            });
        }

        return MakeReport(
            gl,
            def,
            $"Retention Cutoff Preview: entries strictly before {cutoff:yyyy-MM-dd}",
            cols,
            rows,
            new Dictionary<string, object?>
            {
                ["totalEntries"] = tAll,
                ["purgeableEntries"] = tPurge,
                ["protectedEntries"] = tProt
            });
    }

    // =========================================================================
    // Zero-Dependency Export Renderers (CSV with UTF-8 BOM, Excel XML, A4 HTML)
    // =========================================================================

    /// Renders a UTF-8 with BOM CSV file so Excel opens CJK, Khmer, Thai, and Vietnamese text cleanly.
    public byte[] ExportCsv(TabularReport report)
    {
        var sb = new StringBuilder();
        sb.AppendLine(string.Join(",", report.Columns.Select(c => CsvEscape(c.Header))));

        foreach (var row in report.Rows)
        {
            var cells = report.Columns.Select(c =>
            {
                row.TryGetValue(c.Key, out var val);
                return CsvEscape(FormatRawCell(val, c.Format));
            });
            sb.AppendLine(string.Join(",", cells));
        }

        if (report.Totals.Count > 0)
        {
            var labelPlaced = false;
            var totalCells = report.Columns.Select(c =>
            {
                if (report.Totals.TryGetValue(c.Key, out var tv))
                    return CsvEscape(FormatRawCell(tv, c.Format));
                if (!labelPlaced)
                {
                    labelPlaced = true;
                    return CsvEscape("TOTAL");
                }
                return "";
            });
            sb.AppendLine(string.Join(",", totalCells));
        }

        var bom = Encoding.UTF8.GetPreamble();
        var body = Encoding.UTF8.GetBytes(sb.ToString());
        var output = new byte[bom.Length + body.Length];
        Buffer.BlockCopy(bom, 0, output, 0, bom.Length);
        Buffer.BlockCopy(body, 0, output, bom.Length, body.Length);
        return output;
    }

    /// Renders a valid Excel SpreadsheetML (.xls) XML workbook with styled headers, numeric cells, and totals row.
    public byte[] ExportExcelXml(TabularReport report)
    {
        var sb = new StringBuilder();
        var colCount = Math.Max(1, report.Columns.Count);
        var sheetName = SanitizeWorksheetName(report.Title);

        sb.AppendLine("<?xml version=\"1.0\" encoding=\"UTF-8\"?>");
        sb.AppendLine("<?mso-application progid=\"Excel.Sheet\"?>");
        sb.AppendLine("<Workbook xmlns=\"urn:schemas-microsoft-com:office:spreadsheet\"");
        sb.AppendLine(" xmlns:o=\"urn:schemas-microsoft-com:office:office\"");
        sb.AppendLine(" xmlns:x=\"urn:schemas-microsoft-com:office:excel\"");
        sb.AppendLine(" xmlns:ss=\"urn:schemas-microsoft-com:office:spreadsheet\">");
        sb.AppendLine(" <Styles>");
        sb.AppendLine("  <Style ss:ID=\"Default\" ss:Name=\"Normal\"><Alignment ss:Vertical=\"Center\"/><Font ss:FontName=\"Inter\" ss:Size=\"10\"/></Style>");
        sb.AppendLine("  <Style ss:ID=\"Title\"><Font ss:FontName=\"Inter\" ss:Size=\"14\" ss:Bold=\"1\" ss:Color=\"#0F172A\"/></Style>");
        sb.AppendLine("  <Style ss:ID=\"Subtitle\"><Font ss:FontName=\"Inter\" ss:Size=\"9\" ss:Color=\"#475569\"/></Style>");
        sb.AppendLine("  <Style ss:ID=\"Header\"><Alignment ss:Horizontal=\"Center\" ss:Vertical=\"Center\"/><Font ss:FontName=\"Inter\" ss:Size=\"10\" ss:Bold=\"1\" ss:Color=\"#FFFFFF\"/><Interior ss:Color=\"#1E293B\" ss:Pattern=\"Solid\"/><Borders><Border ss:Position=\"Bottom\" ss:LineStyle=\"Continuous\" ss:Weight=\"1\" ss:Color=\"#0F172A\"/></Borders></Style>");
        sb.AppendLine("  <Style ss:ID=\"TextLeft\"><Alignment ss:Horizontal=\"Left\" ss:Vertical=\"Center\"/><Borders><Border ss:Position=\"Bottom\" ss:LineStyle=\"Continuous\" ss:Weight=\"1\" ss:Color=\"#E2E8F0\"/></Borders></Style>");
        sb.AppendLine("  <Style ss:ID=\"TextRight\"><Alignment ss:Horizontal=\"Right\" ss:Vertical=\"Center\"/><Borders><Border ss:Position=\"Bottom\" ss:LineStyle=\"Continuous\" ss:Weight=\"1\" ss:Color=\"#E2E8F0\"/></Borders></Style>");
        sb.AppendLine("  <Style ss:ID=\"Currency\"><Alignment ss:Horizontal=\"Right\" ss:Vertical=\"Center\"/><NumberFormat ss:Format=\"#,##0.00\"/><Borders><Border ss:Position=\"Bottom\" ss:LineStyle=\"Continuous\" ss:Weight=\"1\" ss:Color=\"#E2E8F0\"/></Borders></Style>");
        sb.AppendLine("  <Style ss:ID=\"Integer\"><Alignment ss:Horizontal=\"Right\" ss:Vertical=\"Center\"/><NumberFormat ss:Format=\"#,##0\"/><Borders><Border ss:Position=\"Bottom\" ss:LineStyle=\"Continuous\" ss:Weight=\"1\" ss:Color=\"#E2E8F0\"/></Borders></Style>");
        sb.AppendLine("  <Style ss:ID=\"TotalLabel\"><Alignment ss:Horizontal=\"Left\" ss:Vertical=\"Center\"/><Font ss:FontName=\"Inter\" ss:Size=\"10\" ss:Bold=\"1\"/><Interior ss:Color=\"#F1F5F9\" ss:Pattern=\"Solid\"/><Borders><Border ss:Position=\"Top\" ss:LineStyle=\"Continuous\" ss:Weight=\"1\" ss:Color=\"#64748B\"/><Border ss:Position=\"Bottom\" ss:LineStyle=\"Double\" ss:Weight=\"3\" ss:Color=\"#0F172A\"/></Borders></Style>");
        sb.AppendLine("  <Style ss:ID=\"TotalCurrency\"><Alignment ss:Horizontal=\"Right\" ss:Vertical=\"Center\"/><Font ss:FontName=\"Inter\" ss:Size=\"10\" ss:Bold=\"1\"/><NumberFormat ss:Format=\"#,##0.00\"/><Interior ss:Color=\"#F1F5F9\" ss:Pattern=\"Solid\"/><Borders><Border ss:Position=\"Top\" ss:LineStyle=\"Continuous\" ss:Weight=\"1\" ss:Color=\"#64748B\"/><Border ss:Position=\"Bottom\" ss:LineStyle=\"Double\" ss:Weight=\"3\" ss:Color=\"#0F172A\"/></Borders></Style>");
        sb.AppendLine("  <Style ss:ID=\"TotalInteger\"><Alignment ss:Horizontal=\"Right\" ss:Vertical=\"Center\"/><Font ss:FontName=\"Inter\" ss:Size=\"10\" ss:Bold=\"1\"/><NumberFormat ss:Format=\"#,##0\"/><Interior ss:Color=\"#F1F5F9\" ss:Pattern=\"Solid\"/><Borders><Border ss:Position=\"Top\" ss:LineStyle=\"Continuous\" ss:Weight=\"1\" ss:Color=\"#64748B\"/><Border ss:Position=\"Bottom\" ss:LineStyle=\"Double\" ss:Weight=\"3\" ss:Color=\"#0F172A\"/></Borders></Style>");
        sb.AppendLine(" </Styles>");
        sb.AppendLine($" <Worksheet ss:Name=\"{XmlEscape(sheetName)}\">");
        sb.AppendLine("  <Table>");

        // Title & metadata rows
        sb.AppendLine($"   <Row ss:Height=\"22\"><Cell ss:MergeAcross=\"{colCount - 1}\" ss:StyleID=\"Title\"><Data ss:Type=\"String\">{XmlEscape(report.CompanyName)} — {XmlEscape(report.Title)}</Data></Cell></Row>");
        sb.AppendLine($"   <Row ss:Height=\"16\"><Cell ss:MergeAcross=\"{colCount - 1}\" ss:StyleID=\"Subtitle\"><Data ss:Type=\"String\">{XmlEscape(report.Subtitle)} | Currency: {XmlEscape(report.Currency)} | Generated: {report.GeneratedAtUtc:yyyy-MM-dd HH:mm} UTC</Data></Cell></Row>");
        sb.AppendLine("   <Row ss:Height=\"8\"/>");

        // Header row
        sb.Append("   <Row ss:Height=\"20\">");
        foreach (var col in report.Columns)
            sb.Append($"<Cell ss:StyleID=\"Header\"><Data ss:Type=\"String\">{XmlEscape(col.Header)}</Data></Cell>");
        sb.AppendLine("</Row>");

        // Data rows
        foreach (var row in report.Rows)
        {
            sb.Append("   <Row>");
            foreach (var col in report.Columns)
            {
                row.TryGetValue(col.Key, out var val);
                AppendExcelCell(sb, val, col, isTotal: false);
            }
            sb.AppendLine("</Row>");
        }

        // Totals row
        if (report.Totals.Count > 0)
        {
            var labelPlaced = false;
            sb.Append("   <Row ss:Height=\"20\">");
            foreach (var col in report.Columns)
            {
                if (report.Totals.TryGetValue(col.Key, out var tv))
                {
                    AppendExcelCell(sb, tv, col, isTotal: true);
                }
                else if (!labelPlaced)
                {
                    labelPlaced = true;
                    sb.Append("<Cell ss:StyleID=\"TotalLabel\"><Data ss:Type=\"String\">TOTAL</Data></Cell>");
                }
                else
                {
                    sb.Append("<Cell ss:StyleID=\"TotalLabel\"><Data ss:Type=\"String\"></Data></Cell>");
                }
            }
            sb.AppendLine("</Row>");
        }

        sb.AppendLine("  </Table>");
        sb.AppendLine(" </Worksheet>");
        sb.AppendLine("</Workbook>");

        return Encoding.UTF8.GetBytes(sb.ToString());
    }

    /// Renders a print-ready A4 HTML document with Noto Sans Khmer / PingFang SC / Inter font stack and tabular-nums.
    public string ExportPrintHtml(TabularReport report)
    {
        var landscape = report.Columns.Count > 6;
        var pageSize = landscape ? "A4 landscape" : "A4 portrait";
        var sb = new StringBuilder();

        sb.AppendLine("<!DOCTYPE html>");
        sb.AppendLine("<html lang=\"en\">");
        sb.AppendLine("<head>");
        sb.AppendLine("<meta charset=\"UTF-8\">");
        sb.AppendLine($"<title>{WebUtility.HtmlEncode(report.Title)} - {WebUtility.HtmlEncode(report.CompanyName)}</title>");
        sb.AppendLine("<style>");
        sb.AppendLine($"@page {{ size: {pageSize}; margin: 14mm 12mm; }}");
        sb.AppendLine("body { font-family: 'Inter', 'Noto Sans Khmer', 'PingFang SC', 'Hiragino Sans GB', 'Microsoft YaHei', system-ui, -apple-system, sans-serif; color: #0f172a; margin: 0; padding: 24px; background: #ffffff; font-size: 12px; line-height: 1.45; }");
        sb.AppendLine(".toolbar { display: flex; justify-content: flex-end; gap: 8px; margin-bottom: 16px; }");
        sb.AppendLine(".btn { background: #0f172a; color: #fff; border: none; border-radius: 6px; padding: 7px 14px; font-size: 12px; cursor: pointer; font-family: inherit; }");
        sb.AppendLine(".btn:hover { background: #1e293b; }");
        sb.AppendLine(".header { border-bottom: 2px solid #0f172a; padding-bottom: 10px; margin-bottom: 14px; display: flex; justify-content: space-between; align-items: flex-end; }");
        sb.AppendLine(".company { font-size: 13px; font-weight: 600; color: #475569; margin-bottom: 2px; }");
        sb.AppendLine("h1 { margin: 0; font-size: 20px; font-weight: 700; letter-spacing: -0.01em; }");
        sb.AppendLine(".meta { text-align: right; font-size: 11px; color: #475569; }");
        sb.AppendLine(".subtitle { margin-top: 4px; font-size: 12px; color: #334155; }");
        sb.AppendLine("table { width: 100%; border-collapse: collapse; font-variant-numeric: tabular-nums; }");
        sb.AppendLine("thead th { background: #1e293b; color: #ffffff; font-weight: 600; padding: 7px 8px; text-align: left; border: 1px solid #1e293b; white-space: nowrap; }");
        sb.AppendLine("tbody td { padding: 6px 8px; border-bottom: 1px solid #e2e8f0; vertical-align: top; }");
        sb.AppendLine("tbody tr:nth-child(even) { background: #f8fafc; }");
        sb.AppendLine("tfoot td { padding: 7px 8px; font-weight: 700; background: #f1f5f9; border-top: 2px solid #334155; border-bottom: 3px double #0f172a; }");
        sb.AppendLine(".right { text-align: right; font-variant-numeric: tabular-nums; white-space: nowrap; }");
        sb.AppendLine(".neg { color: #b91c1c; }");
        sb.AppendLine(".empty { text-align: center; padding: 24px; color: #64748b; font-style: italic; }");
        sb.AppendLine("@media print { body { padding: 0; } .no-print { display: none !important; } thead { display: table-header-group; } tfoot { display: table-footer-group; } tr { page-break-inside: avoid; break-inside: avoid; } }");
        sb.AppendLine("</style>");
        sb.AppendLine("</head>");
        sb.AppendLine("<body>");
        sb.AppendLine("<div class=\"toolbar no-print\"><button class=\"btn\" onclick=\"window.print()\">Print / Save PDF</button></div>");
        sb.AppendLine("<div class=\"header\">");
        sb.AppendLine("<div>");
        sb.AppendLine($"<div class=\"company\">{WebUtility.HtmlEncode(report.CompanyName)}</div>");
        sb.AppendLine($"<h1>{WebUtility.HtmlEncode(report.Title)}</h1>");
        sb.AppendLine($"<div class=\"subtitle\">{WebUtility.HtmlEncode(report.Subtitle)}</div>");
        sb.AppendLine("</div>");
        sb.AppendLine("<div class=\"meta\">");
        sb.AppendLine($"<div><strong>Currency:</strong> {WebUtility.HtmlEncode(report.Currency)}</div>");
        sb.AppendLine($"<div><strong>Report Code:</strong> {WebUtility.HtmlEncode(report.Code)}</div>");
        sb.AppendLine($"<div><strong>Generated:</strong> {report.GeneratedAtUtc:yyyy-MM-dd HH:mm} UTC</div>");
        sb.AppendLine("</div>");
        sb.AppendLine("</div>");

        sb.AppendLine("<table>");
        sb.AppendLine("<thead><tr>");
        foreach (var col in report.Columns)
        {
            var cls = col.Align.Equals("right", StringComparison.OrdinalIgnoreCase) ? " class=\"right\"" : "";
            sb.AppendLine($"<th{cls}>{WebUtility.HtmlEncode(col.Header)}</th>");
        }
        sb.AppendLine("</tr></thead>");

        sb.AppendLine("<tbody>");
        if (report.Rows.Count == 0)
        {
            sb.AppendLine($"<tr><td class=\"empty\" colspan=\"{report.Columns.Count}\">No records matched the selected filter criteria.</td></tr>");
        }
        else
        {
            foreach (var row in report.Rows)
            {
                sb.AppendLine("<tr>");
                foreach (var col in report.Columns)
                {
                    row.TryGetValue(col.Key, out var val);
                    AppendHtmlCell(sb, val, col);
                }
                sb.AppendLine("</tr>");
            }
        }
        sb.AppendLine("</tbody>");

        if (report.Totals.Count > 0)
        {
            var labelPlaced = false;
            sb.AppendLine("<tfoot><tr>");
            foreach (var col in report.Columns)
            {
                if (report.Totals.TryGetValue(col.Key, out var tv))
                {
                    AppendHtmlCell(sb, tv, col);
                }
                else if (!labelPlaced)
                {
                    labelPlaced = true;
                    sb.AppendLine("<td>TOTAL</td>");
                }
                else
                {
                    sb.AppendLine("<td></td>");
                }
            }
            sb.AppendLine("</tr></tfoot>");
        }

        sb.AppendLine("</table>");
        sb.AppendLine("</body>");
        sb.AppendLine("</html>");
        return sb.ToString();
    }

    // =========================================================================
    // Helpers
    // =========================================================================

    static int Dec(GlBook gl) => Math.Clamp(gl.Company.AmountDecimals, 0, 4);

    static decimal Round(decimal v, int dec) => Math.Round(v, dec, MidpointRounding.AwayFromZero);

    static bool MatchesParty(Contact? contact, string? filter)
    {
        if (string.IsNullOrWhiteSpace(filter)) return true;
        if (contact == null) return false;
        return contact.Code.Contains(filter, StringComparison.OrdinalIgnoreCase)
            || contact.Name.Contains(filter, StringComparison.OrdinalIgnoreCase);
    }

    static TabularReport MakeReport(
        GlBook gl,
        StandardReportDef def,
        string subtitle,
        List<ReportColumn> cols,
        List<Dictionary<string, object?>> rows,
        Dictionary<string, object?> totals) =>
        new(
            def.Code,
            def.Name,
            subtitle,
            gl.Company.Name,
            gl.Company.Currency,
            DateTime.UtcNow,
            cols,
            rows,
            totals);

    static string CsvEscape(string s)
    {
        if (s.IndexOfAny([',', '"', '\r', '\n']) < 0) return s;
        return "\"" + s.Replace("\"", "\"\"") + "\"";
    }

    static string FormatRawCell(object? value, string format) => value switch
    {
        null => "",
        decimal d => format == "integer"
            ? d.ToString("0", CultureInfo.InvariantCulture)
            : d.ToString("0.00", CultureInfo.InvariantCulture),
        double dbl => dbl.ToString("0.00", CultureInfo.InvariantCulture),
        int i => i.ToString(CultureInfo.InvariantCulture),
        long l => l.ToString(CultureInfo.InvariantCulture),
        DateTime dt => dt.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        _ => value.ToString() ?? ""
    };

    static string FormatDisplayCell(object? value, string format) => value switch
    {
        null => "",
        decimal d => format switch
        {
            "integer" => d.ToString("N0", CultureInfo.InvariantCulture),
            "number" => d.ToString("0.####", CultureInfo.InvariantCulture),
            _ => d.ToString("N2", CultureInfo.InvariantCulture)
        },
        double dbl => dbl.ToString("N2", CultureInfo.InvariantCulture),
        int i => i.ToString("N0", CultureInfo.InvariantCulture),
        long l => l.ToString("N0", CultureInfo.InvariantCulture),
        DateTime dt => dt.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        _ => value.ToString() ?? ""
    };

    static void AppendExcelCell(StringBuilder sb, object? value, ReportColumn col, bool isTotal)
    {
        if (value is decimal decVal)
        {
            var style = col.Format == "integer"
                ? (isTotal ? "TotalInteger" : "Integer")
                : (isTotal ? "TotalCurrency" : "Currency");
            sb.Append($"<Cell ss:StyleID=\"{style}\"><Data ss:Type=\"Number\">{decVal.ToString(CultureInfo.InvariantCulture)}</Data></Cell>");
            return;
        }
        if (value is int intVal)
        {
            var style = isTotal ? "TotalInteger" : "Integer";
            sb.Append($"<Cell ss:StyleID=\"{style}\"><Data ss:Type=\"Number\">{intVal.ToString(CultureInfo.InvariantCulture)}</Data></Cell>");
            return;
        }
        if (value is long longVal)
        {
            var style = isTotal ? "TotalInteger" : "Integer";
            sb.Append($"<Cell ss:StyleID=\"{style}\"><Data ss:Type=\"Number\">{longVal.ToString(CultureInfo.InvariantCulture)}</Data></Cell>");
            return;
        }
        if (value is double dblVal)
        {
            var style = isTotal ? "TotalCurrency" : "Currency";
            sb.Append($"<Cell ss:StyleID=\"{style}\"><Data ss:Type=\"Number\">{dblVal.ToString(CultureInfo.InvariantCulture)}</Data></Cell>");
            return;
        }

        var textStyle = isTotal
            ? "TotalLabel"
            : (col.Align.Equals("right", StringComparison.OrdinalIgnoreCase) ? "TextRight" : "TextLeft");
        sb.Append($"<Cell ss:StyleID=\"{textStyle}\"><Data ss:Type=\"String\">{XmlEscape(value?.ToString() ?? "")}</Data></Cell>");
    }

    static void AppendHtmlCell(StringBuilder sb, object? value, ReportColumn col)
    {
        var isRight = col.Align.Equals("right", StringComparison.OrdinalIgnoreCase);
        var isNeg = value is decimal d && d < 0 || value is double dbl && dbl < 0 || value is int i && i < 0 || value is long l && l < 0;
        var cls = (isRight, isNeg) switch
        {
            (true, true) => " class=\"right neg\"",
            (true, false) => " class=\"right\"",
            (false, true) => " class=\"neg\"",
            _ => ""
        };
        sb.AppendLine($"<td{cls}>{WebUtility.HtmlEncode(FormatDisplayCell(value, col.Format))}</td>");
    }

    static string XmlEscape(string s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var sb = new StringBuilder(s.Length);
        foreach (var ch in s)
        {
            if (ch < 0x20 && ch is not ('\t' or '\n' or '\r')) continue;
            sb.Append(ch switch
            {
                '&' => "&amp;",
                '<' => "&lt;",
                '>' => "&gt;",
                '"' => "&quot;",
                '\'' => "&apos;",
                _ => ch.ToString()
            });
        }
        return sb.ToString();
    }

    static string SanitizeWorksheetName(string raw)
    {
        var cleaned = new string(raw.Where(c => c is not ('\\' or '/' or '?' or '*' or '[' or ']' or ':')).ToArray()).Trim();
        if (cleaned.Length == 0) return "Report";
        return cleaned.Length > 31 ? cleaned[..31] : cleaned;
    }
}
