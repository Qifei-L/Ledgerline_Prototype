using Dapper;
using Ledgerline.Core.Persistence;
using Ledgerline.Core.Primitives;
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

/// <summary>
/// General Ledger read-only reporting service backed by pure PostgreSQL SQL + Dapper.
/// </summary>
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
        factory.ReadSqlAsync(caller.BookSchema, async (conn, _) =>
        {
            var lcy = await conn.ExecuteScalarAsync<string>(@"SELECT ""LcyCode"" FROM gl_setup WHERE ""Id"" = 1") ?? "USD";
            var closingFilter = excludeClosing ? @" AND ""IsClosingEntry"" = FALSE" : "";

            var sql = $@"
                WITH opening AS (
                    SELECT ""AccountId"", SUM(""Amount"") AS open_net
                    FROM gl_entry
                    WHERE @fromDate IS NOT NULL AND ""PostingDate"" < @fromDate {closingFilter}
                    GROUP BY ""AccountId""
                ),
                period AS (
                    SELECT ""AccountId"",
                           SUM(""DebitAmount"") AS p_debit,
                           SUM(""CreditAmount"") AS p_credit,
                           SUM(""Amount"") AS p_net
                    FROM gl_entry
                    WHERE (@fromDate IS NULL OR ""PostingDate"" >= @fromDate)
                      AND (@toDate IS NULL OR ""PostingDate"" <= @toDate)
                      {closingFilter}
                    GROUP BY ""AccountId""
                )
                SELECT a.""Id"" AS AccountId,
                       a.""Code"" AS AccountCode,
                       a.""Name"" AS AccountName,
                       a.""Category"" AS CategoryStr,
                       a.""IncomeBalance"" AS IncomeBalanceStr,
                       COALESCE(o.open_net, 0) AS OpeningBalance,
                       COALESCE(p.p_debit, 0) AS PeriodDebit,
                       COALESCE(p.p_credit, 0) AS PeriodCredit,
                       COALESCE(o.open_net, 0) + COALESCE(p.p_net, 0) AS ClosingBalance
                FROM gl_account a
                LEFT JOIN opening o ON o.""AccountId"" = a.""Id""
                LEFT JOIN period p ON p.""AccountId"" = a.""Id""
                WHERE a.""AccountType"" = 'Posting'
                ORDER BY a.""Code""";

            var raw = await conn.QueryAsync<(int AccountId, string AccountCode, string AccountName, string CategoryStr, string IncomeBalanceStr, decimal OpeningBalance, decimal PeriodDebit, decimal PeriodCredit, decimal ClosingBalance)>(
                sql,
                new
                {
                    fromDate = fromDate?.ToDateTime(TimeOnly.MinValue),
                    toDate = toDate?.ToDateTime(TimeOnly.MinValue)
                });

            var rows = new List<TrialBalanceRow>();
            foreach (var r in raw)
            {
                if (!showZero && r.OpeningBalance == 0m && r.PeriodDebit == 0m && r.PeriodCredit == 0m && r.ClosingBalance == 0m)
                    continue;
                Enum.TryParse<AccountCategory>(r.CategoryStr, out var cat);
                Enum.TryParse<IncomeBalance>(r.IncomeBalanceStr, out var ib);
                rows.Add(new TrialBalanceRow(r.AccountId, r.AccountCode, r.AccountName, cat, ib, r.OpeningBalance, r.PeriodDebit, r.PeriodCredit, r.ClosingBalance));
            }

            return new TrialBalanceReport(
                fromDate,
                toDate,
                lcy,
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
        factory.ReadSqlAsync(caller.BookSchema, async (conn, _) =>
        {
            var acct = await conn.QueryFirstOrDefaultAsync<(int Id, string Code, string Name)>(
                @"SELECT ""Id"", ""Code"", ""Name"" FROM gl_account WHERE ""Id"" = @accountId",
                new { accountId });
            if (acct.Id == 0)
                throw new NotFoundDomainException($"G/L Account #{accountId} was not found.");

            decimal opening = 0m;
            if (fromDate.HasValue)
            {
                opening = await conn.ExecuteScalarAsync<decimal>(
                    @"SELECT COALESCE(SUM(""Amount""), 0) FROM gl_entry WHERE ""AccountId"" = @accountId AND ""PostingDate"" < @fromDate",
                    new { accountId, fromDate = fromDate.Value.ToDateTime(TimeOnly.MinValue) });
            }

            var entries = (await conn.QueryAsync<(int EntryNo, int TransactionNo, DateOnly PostingDate, string DocumentNo, string Description, string SourceCode, decimal DebitAmount, decimal CreditAmount, decimal Amount, bool Reversed)>(
                @"SELECT ""EntryNo"", ""TransactionNo"", ""PostingDate"", ""DocumentNo"", ""Description"", ""SourceCode"",
                         ""DebitAmount"", ""CreditAmount"", ""Amount"", ""Reversed""
                  FROM gl_entry
                  WHERE ""AccountId"" = @accountId
                    AND (@fromDate IS NULL OR ""PostingDate"" >= @fromDate)
                    AND (@toDate IS NULL OR ""PostingDate"" <= @toDate)
                  ORDER BY ""PostingDate"", ""EntryNo""",
                new
                {
                    accountId,
                    fromDate = fromDate?.ToDateTime(TimeOnly.MinValue),
                    toDate = toDate?.ToDateTime(TimeOnly.MinValue)
                })).ToList();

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
        factory.ReadSqlAsync(caller.BookSchema, async (conn, _) =>
        {
            var lcy = await conn.ExecuteScalarAsync<string>(@"SELECT ""LcyCode"" FROM gl_setup WHERE ""Id"" = 1") ?? "USD";
            var closingFilter = excludeClosing ? @" AND ""IsClosingEntry"" = FALSE" : "";

            var sql = $@"
                WITH sums AS (
                    SELECT ""AccountId"", SUM(""Amount"") AS net_amt
                    FROM gl_entry
                    WHERE ""PostingDate"" >= @fromDate AND ""PostingDate"" <= @toDate {closingFilter}
                    GROUP BY ""AccountId""
                )
                SELECT a.""Id"" AS AccountId, a.""Code"" AS AccountCode, a.""Name"" AS AccountName,
                       a.""Category"" AS CategoryStr, COALESCE(s.net_amt, 0) AS NetAmount
                FROM gl_account a
                LEFT JOIN sums s ON s.""AccountId"" = a.""Id""
                WHERE a.""AccountType"" = 'Posting' AND a.""IncomeBalance"" = 'IncomeStatement'
                ORDER BY a.""Code""";

            var raw = (await conn.QueryAsync<(int AccountId, string AccountCode, string AccountName, string CategoryStr, decimal NetAmount)>(
                sql,
                new { fromDate = fromDate.ToDateTime(TimeOnly.MinValue), toDate = toDate.ToDateTime(TimeOnly.MinValue) })).ToList();

            StatementSection BuildSection(string key, string title, AccountCategory cat, bool creditNormal)
            {
                var catStr = cat.ToString();
                var list = new List<StatementAccountLine>();
                foreach (var r in raw.Where(x => x.CategoryStr == catStr))
                {
                    var display = creditNormal ? -r.NetAmount : r.NetAmount;
                    if (!showZero && display == 0m) continue;
                    list.Add(new StatementAccountLine(r.AccountId, r.AccountCode, r.AccountName, display));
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
                lcy,
                [revenue, cogs, expenses],
                netIncome,
                "Net Income");
        }, ct);

    public Task<FinancialStatementReport> GetBalanceSheetAsync(
        CallerContext caller,
        DateOnly asOfDate,
        bool showZero = false,
        CancellationToken ct = default) =>
        factory.ReadSqlAsync(caller.BookSchema, async (conn, _) =>
        {
            var lcy = await conn.ExecuteScalarAsync<string>(@"SELECT ""LcyCode"" FROM gl_setup WHERE ""Id"" = 1") ?? "USD";

            var sql = @"
                WITH sums AS (
                    SELECT ""AccountId"", SUM(""Amount"") AS net_amt
                    FROM gl_entry
                    WHERE ""PostingDate"" <= @asOfDate
                    GROUP BY ""AccountId""
                )
                SELECT a.""Id"" AS AccountId, a.""Code"" AS AccountCode, a.""Name"" AS AccountName,
                       a.""IncomeBalance"" AS IncomeBalanceStr, a.""Category"" AS CategoryStr,
                       COALESCE(s.net_amt, 0) AS NetAmount
                FROM gl_account a
                LEFT JOIN sums s ON s.""AccountId"" = a.""Id""
                WHERE a.""AccountType"" = 'Posting'
                ORDER BY a.""Code""";

            var raw = (await conn.QueryAsync<(int AccountId, string AccountCode, string AccountName, string IncomeBalanceStr, string CategoryStr, decimal NetAmount)>(
                sql,
                new { asOfDate = asOfDate.ToDateTime(TimeOnly.MinValue) })).ToList();

            StatementSection BuildBsSection(string key, string title, AccountCategory cat, bool creditNormal)
            {
                var catStr = cat.ToString();
                var list = new List<StatementAccountLine>();
                foreach (var r in raw.Where(x => x.IncomeBalanceStr == "BalanceSheet" && x.CategoryStr == catStr))
                {
                    var display = creditNormal ? -r.NetAmount : r.NetAmount;
                    if (!showZero && display == 0m) continue;
                    list.Add(new StatementAccountLine(r.AccountId, r.AccountCode, r.AccountName, display));
                }
                return new StatementSection(key, title, list.Sum(x => x.Amount), list);
            }

            var assets = BuildBsSection("assets", "Assets", AccountCategory.Assets, creditNormal: false);
            var liabilities = BuildBsSection("liabilities", "Liabilities", AccountCategory.Liabilities, creditNormal: true);
            var equity = BuildBsSection("equity", "Equity", AccountCategory.Equity, creditNormal: true);

            var unclosedNet = raw
                .Where(r => r.IncomeBalanceStr == "IncomeStatement")
                .Sum(r => -r.NetAmount);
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
                lcy,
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
        factory.ReadSqlAsync(caller.BookSchema, async (conn, _) =>
        {
            var dimCode = CodeNormalizer.NormalizeCode(dimensionCode, "dimension_code");
            var sql = @"
                SELECT a.""Id"" AS AccountId,
                       a.""Code"" AS AccountCode,
                       a.""Name"" AS AccountName,
                       dse.""DimensionCode"",
                       dse.""DimensionValueCode"",
                       SUM(e.""DebitAmount"") AS Debit,
                       SUM(e.""CreditAmount"") AS Credit,
                       SUM(e.""Amount"") AS NetAmount
                FROM gl_entry e
                JOIN gl_account a ON a.""Id"" = e.""AccountId""
                JOIN dimension_set_entry dse ON dse.""DimensionSetId"" = e.""DimensionSetId""
                WHERE dse.""DimensionCode"" = @dimCode
                  AND (@fromDate IS NULL OR e.""PostingDate"" >= @fromDate)
                  AND (@toDate IS NULL OR e.""PostingDate"" <= @toDate)
                GROUP BY a.""Id"", a.""Code"", a.""Name"", dse.""DimensionCode"", dse.""DimensionValueCode""
                ORDER BY a.""Code"", dse.""DimensionValueCode""";

            var rows = await conn.QueryAsync<DimensionBalanceRow>(
                sql,
                new
                {
                    dimCode,
                    fromDate = fromDate?.ToDateTime(TimeOnly.MinValue),
                    toDate = toDate?.ToDateTime(TimeOnly.MinValue)
                });
            return rows.ToList();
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
