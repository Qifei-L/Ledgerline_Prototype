using Ledgerline.Core.Primitives;
using Ledgerline.Modules.Gl;
using Ledgerline.Core.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Ledgerline.Modules.Gl;

public sealed record GlEntryFilter(
    int? AccountId = null,
    DateOnly? FromDate = null,
    DateOnly? ToDate = null,
    string? DocumentNo = null,
    int? TransactionNo = null,
    bool HideReversed = false,
    bool ExcludeClosing = false,
    int Limit = 300);

public sealed record TrialBalanceRow(
    int AccountId,
    string AccountCode,
    string AccountName,
    AccountCategory Category,
    IncomeBalance IncomeBalance,
    decimal OpeningBalance,
    decimal PeriodDebit,
    decimal PeriodCredit,
    decimal ClosingBalance);

public sealed record TrialBalanceReport(
    DateOnly? FromDate,
    DateOnly? ToDate,
    string Currency,
    List<TrialBalanceRow> Rows,
    decimal TotalOpeningDebit,
    decimal TotalOpeningCredit,
    decimal TotalPeriodDebit,
    decimal TotalPeriodCredit,
    decimal TotalClosingDebit,
    decimal TotalClosingCredit);

public sealed record AccountDetailRow(
    int EntryNo,
    int TransactionNo,
    DateOnly PostingDate,
    string DocumentNo,
    string Description,
    string SourceCode,
    decimal Debit,
    decimal Credit,
    decimal Amount,
    decimal RunningBalance,
    bool Reversed);

public sealed record AccountDetailReport(
    int AccountId,
    string AccountCode,
    string AccountName,
    DateOnly? FromDate,
    DateOnly? ToDate,
    decimal OpeningBalance,
    decimal TotalDebit,
    decimal TotalCredit,
    decimal ClosingBalance,
    List<AccountDetailRow> Rows);

public sealed record StatementAccountLine(
    int AccountId,
    string AccountCode,
    string AccountName,
    decimal Amount);

public sealed record StatementSection(
    string Key,
    string Title,
    decimal Subtotal,
    List<StatementAccountLine> Accounts);

public sealed record FinancialStatementReport(
    string Kind,
    string Title,
    DateOnly FromDate,
    DateOnly ToDate,
    string Currency,
    List<StatementSection> Sections,
    decimal SummaryAmount,
    string SummaryLabel,
    decimal? BalanceCheckDiff = null);

public sealed record DimensionBalanceRow(
    int AccountId,
    string AccountCode,
    string AccountName,
    string DimensionCode,
    string DimensionValueCode,
    decimal Debit,
    decimal Credit,
    decimal NetAmount);

public sealed class GlReportService(IBookContextFactory factory)
{
    public Task<List<GlEntry>> ListEntriesAsync(CallerContext caller, GlEntryFilter filter, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
        {
            var q = db.GlEntries.AsQueryable();
            if (filter.AccountId.HasValue) q = q.Where(e => e.AccountId == filter.AccountId.Value);
            if (filter.FromDate.HasValue) q = q.Where(e => e.PostingDate >= filter.FromDate.Value);
            if (filter.ToDate.HasValue) q = q.Where(e => e.PostingDate <= filter.ToDate.Value);
            if (!string.IsNullOrWhiteSpace(filter.DocumentNo))
            {
                var doc = filter.DocumentNo.Trim().ToLowerInvariant();
                q = q.Where(e => e.DocumentNo.ToLower().Contains(doc));
            }
            if (filter.TransactionNo.HasValue) q = q.Where(e => e.TransactionNo == filter.TransactionNo.Value);
            if (filter.HideReversed) q = q.Where(e => !e.Reversed && e.ReversedEntryNo == null);
            if (filter.ExcludeClosing) q = q.Where(e => !e.IsClosingEntry);

            return q.OrderByDescending(e => e.EntryNo)
                .Take(Math.Clamp(filter.Limit, 1, 2000))
                .ToListAsync(ct);
        }, ct);

    public Task<List<GlRegister>> ListRegistersAsync(CallerContext caller, int limit = 200, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
            db.GlRegisters.OrderByDescending(r => r.RegisterNo).Take(Math.Clamp(limit, 1, 1000)).ToListAsync(ct), ct);

    public Task<TrialBalanceReport> GetTrialBalanceAsync(
        CallerContext caller,
        DateOnly? fromDate,
        DateOnly? toDate,
        bool showZero = false,
        bool excludeClosing = false,
        CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, async db =>
        {
            var setup = await db.GlSetups.FirstAsync(x => x.Id == 1, ct);
            var accounts = await db.GlAccounts
                .Where(a => a.AccountType == AccountType.Posting)
                .OrderBy(a => a.Code)
                .ToListAsync(ct);

            var baseQ = db.GlEntries.AsQueryable();
            if (excludeClosing) baseQ = baseQ.Where(e => !e.IsClosingEntry);

            Dictionary<int, decimal> openingMap = [];
            if (fromDate.HasValue)
            {
                openingMap = await baseQ
                    .Where(e => e.PostingDate < fromDate.Value)
                    .GroupBy(e => e.AccountId)
                    .Select(g => new { g.Key, Net = g.Sum(x => x.Amount) })
                    .ToDictionaryAsync(x => x.Key, x => x.Net, ct);
            }

            var periodQ = baseQ;
            if (fromDate.HasValue) periodQ = periodQ.Where(e => e.PostingDate >= fromDate.Value);
            if (toDate.HasValue) periodQ = periodQ.Where(e => e.PostingDate <= toDate.Value);

            var periodMap = await periodQ
                .GroupBy(e => e.AccountId)
                .Select(g => new { g.Key, Debit = g.Sum(x => x.DebitAmount), Credit = g.Sum(x => x.CreditAmount), Net = g.Sum(x => x.Amount) })
                .ToDictionaryAsync(x => x.Key, ct);

            var rows = new List<TrialBalanceRow>();
            foreach (var a in accounts)
            {
                openingMap.TryGetValue(a.Id, out var open);
                periodMap.TryGetValue(a.Id, out var per);
                var pDebit = per?.Debit ?? 0m;
                var pCredit = per?.Credit ?? 0m;
                var close = open + (per?.Net ?? 0m);

                if (!showZero && open == 0m && pDebit == 0m && pCredit == 0m && close == 0m)
                    continue;

                rows.Add(new TrialBalanceRow(a.Id, a.Code, a.Name, a.Category, a.IncomeBalance, open, pDebit, pCredit, close));
            }

            return new TrialBalanceReport(
                fromDate,
                toDate,
                setup.LcyCode,
                rows,
                rows.Where(r => r.OpeningBalance > 0m).Sum(r => r.OpeningBalance),
                rows.Where(r => r.OpeningBalance < 0m).Sum(r => -r.OpeningBalance),
                rows.Sum(r => r.PeriodDebit),
                rows.Sum(r => r.PeriodCredit),
                rows.Where(r => r.ClosingBalance > 0m).Sum(r => r.ClosingBalance),
                rows.Where(r => r.ClosingBalance < 0m).Sum(r => -r.ClosingBalance));
        }, ct);

    public Task<AccountDetailReport> GetAccountDetailLedgerAsync(
        CallerContext caller,
        int accountId,
        DateOnly? fromDate,
        DateOnly? toDate,
        CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, async db =>
        {
            var acct = await db.GlAccounts.FirstOrDefaultAsync(a => a.Id == accountId, ct)
                ?? throw new NotFoundDomainException($"G/L Account #{accountId} was not found.");

            decimal opening = 0m;
            if (fromDate.HasValue)
            {
                opening = await db.GlEntries
                    .Where(e => e.AccountId == accountId && e.PostingDate < fromDate.Value)
                    .SumAsync(e => (decimal?)e.Amount, ct) ?? 0m;
            }

            var q = db.GlEntries.Where(e => e.AccountId == accountId);
            if (fromDate.HasValue) q = q.Where(e => e.PostingDate >= fromDate.Value);
            if (toDate.HasValue) q = q.Where(e => e.PostingDate <= toDate.Value);

            var entries = await q.OrderBy(e => e.PostingDate).ThenBy(e => e.EntryNo).ToListAsync(ct);

            var running = opening;
            var rows = new List<AccountDetailRow>(entries.Count);
            foreach (var e in entries)
            {
                running += e.Amount;
                rows.Add(new AccountDetailRow(
                    e.EntryNo,
                    e.TransactionNo,
                    e.PostingDate,
                    e.DocumentNo,
                    e.Description,
                    e.SourceCode,
                    e.DebitAmount,
                    e.CreditAmount,
                    e.Amount,
                    running,
                    e.Reversed));
            }

            return new AccountDetailReport(
                acct.Id,
                acct.Code,
                acct.Name,
                fromDate,
                toDate,
                opening,
                rows.Sum(r => r.Debit),
                rows.Sum(r => r.Credit),
                running,
                rows);
        }, ct);

    public Task<FinancialStatementReport> GetIncomeStatementAsync(
        CallerContext caller,
        DateOnly fromDate,
        DateOnly toDate,
        bool showZero = false,
        bool excludeClosing = true,
        CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, async db =>
        {
            var setup = await db.GlSetups.FirstAsync(x => x.Id == 1, ct);
            var accounts = await db.GlAccounts
                .Where(a => a.AccountType == AccountType.Posting && a.IncomeBalance == IncomeBalance.IncomeStatement)
                .OrderBy(a => a.Code)
                .ToListAsync(ct);

            var q = db.GlEntries.Where(e => e.PostingDate >= fromDate && e.PostingDate <= toDate);
            if (excludeClosing) q = q.Where(e => !e.IsClosingEntry);

            var sums = await q
                .GroupBy(e => e.AccountId)
                .Select(g => new { g.Key, Net = g.Sum(x => x.Amount) })
                .ToDictionaryAsync(x => x.Key, x => x.Net, ct);

            StatementSection BuildSection(string key, string title, AccountCategory cat, bool creditNormal)
            {
                var list = new List<StatementAccountLine>();
                foreach (var a in accounts.Where(x => x.Category == cat))
                {
                    sums.TryGetValue(a.Id, out var net);
                    var display = creditNormal ? -net : net;
                    if (!showZero && display == 0m) continue;
                    list.Add(new StatementAccountLine(a.Id, a.Code, a.Name, display));
                }
                return new StatementSection(key, title, list.Sum(x => x.Amount), list);
            }

            var revenue = BuildSection("income", "Revenue", AccountCategory.Income, creditNormal: true);
            var cogs = BuildSection("cogs", "Cost of Goods Sold", AccountCategory.CostOfGoodsSold, creditNormal: false);
            var expenses = BuildSection("expense", "Operating Expenses", AccountCategory.Expense, creditNormal: false);
            var netIncome = revenue.Subtotal - cogs.Subtotal - expenses.Subtotal;

            return new FinancialStatementReport(
                "income_statement",
                "Income Statement",
                fromDate,
                toDate,
                setup.LcyCode,
                [revenue, cogs, expenses],
                netIncome,
                "Net Income");
        }, ct);

    public Task<FinancialStatementReport> GetBalanceSheetAsync(
        CallerContext caller,
        DateOnly asOfDate,
        bool showZero = false,
        CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, async db =>
        {
            var setup = await db.GlSetups.FirstAsync(x => x.Id == 1, ct);
            var accounts = await db.GlAccounts
                .Where(a => a.AccountType == AccountType.Posting)
                .OrderBy(a => a.Code)
                .ToListAsync(ct);

            var sums = await db.GlEntries
                .Where(e => e.PostingDate <= asOfDate)
                .GroupBy(e => e.AccountId)
                .Select(g => new { g.Key, Net = g.Sum(x => x.Amount) })
                .ToDictionaryAsync(x => x.Key, x => x.Net, ct);

            StatementSection BuildBsSection(string key, string title, AccountCategory cat, bool creditNormal)
            {
                var list = new List<StatementAccountLine>();
                foreach (var a in accounts.Where(x => x.IncomeBalance == IncomeBalance.BalanceSheet && x.Category == cat))
                {
                    sums.TryGetValue(a.Id, out var net);
                    var display = creditNormal ? -net : net;
                    if (!showZero && display == 0m) continue;
                    list.Add(new StatementAccountLine(a.Id, a.Code, a.Name, display));
                }
                return new StatementSection(key, title, list.Sum(x => x.Amount), list);
            }

            var assets = BuildBsSection("assets", "Assets", AccountCategory.Assets, creditNormal: false);
            var liabilities = BuildBsSection("liabilities", "Liabilities", AccountCategory.Liabilities, creditNormal: true);
            var equity = BuildBsSection("equity", "Equity", AccountCategory.Equity, creditNormal: true);

            // Unclosed current-period net income flows into Equity on Balance Sheet
            var unclosedNet = accounts
                .Where(a => a.IncomeBalance == IncomeBalance.IncomeStatement)
                .Sum(a => sums.TryGetValue(a.Id, out var n) ? -n : 0m);
            if (unclosedNet != 0m)
            {
                equity.Accounts.Add(new StatementAccountLine(0, "NET-INC", "Current Period Net Income (Unclosed)", unclosedNet));
                equity = equity with { Subtotal = equity.Subtotal + unclosedNet };
            }

            var totalLiabAndEquity = liabilities.Subtotal + equity.Subtotal;
            var diff = assets.Subtotal - totalLiabAndEquity;

            return new FinancialStatementReport(
                "balance_sheet",
                "Balance Sheet",
                asOfDate,
                asOfDate,
                setup.LcyCode,
                [assets, liabilities, equity],
                assets.Subtotal,
                "Total Assets",
                BalanceCheckDiff: diff);
        }, ct);

    public Task<List<DimensionBalanceRow>> GetBalanceByDimensionAsync(
        CallerContext caller,
        string dimensionCode,
        DateOnly? fromDate,
        DateOnly? toDate,
        CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, async db =>
        {
            var dimCode = CodeNormalizer.NormalizeCode(dimensionCode, "dimension_code");
            var q = from e in db.GlEntries
                    join a in db.GlAccounts on e.AccountId equals a.Id
                    join dse in db.DimensionSetEntries on e.DimensionSetId equals dse.DimensionSetId
                    where dse.DimensionCode == dimCode
                    select new { e, a, dse };

            if (fromDate.HasValue) q = q.Where(x => x.e.PostingDate >= fromDate.Value);
            if (toDate.HasValue) q = q.Where(x => x.e.PostingDate <= toDate.Value);

            var rows = await q
                .GroupBy(x => new { x.a.Id, x.a.Code, x.a.Name, x.dse.DimensionCode, x.dse.DimensionValueCode })
                .Select(g => new DimensionBalanceRow(
                    g.Key.Id,
                    g.Key.Code,
                    g.Key.Name,
                    g.Key.DimensionCode,
                    g.Key.DimensionValueCode,
                    g.Sum(x => x.e.DebitAmount),
                    g.Sum(x => x.e.CreditAmount),
                    g.Sum(x => x.e.Amount)))
                .OrderBy(r => r.AccountCode)
                .ThenBy(r => r.DimensionValueCode)
                .ToListAsync(ct);

            return rows;
        }, ct);
}

public sealed class GlReadStore(IBookContextFactory factory)
{
    public Task<GlAccount?> FindAccountByCodeAsync(CallerContext caller, string code, CancellationToken ct = default)
    {
        var norm = CodeNormalizer.NormalizeCode(code, "account_code");
        return factory.ReadBookAsync(caller.BookSchema, db =>
            db.GlAccounts.FirstOrDefaultAsync(a => a.Code == norm, ct), ct);
    }

    public Task<GlSetup> GetSetupAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db => db.GlSetups.FirstAsync(s => s.Id == 1, ct), ct);
}
