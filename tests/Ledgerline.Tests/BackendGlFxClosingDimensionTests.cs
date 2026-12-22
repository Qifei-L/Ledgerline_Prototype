using Ledgerline.Core.Persistence;
using Ledgerline.Core.Primitives;
using Ledgerline.Core.Security;
using Ledgerline.Modules.Bank;
using Ledgerline.Modules.Foundation;
using Ledgerline.Modules.Gl;
using Ledgerline.Modules.Gateway;
using Ledgerline.Modules.Iam;
using Ledgerline.Modules.Journals;
using Npgsql;
using Xunit;
using Xunit.Abstractions;

namespace Ledgerline.Tests;

/// <summary>
/// Real PostgreSQL 15 backend accounting integration tests ported from the highest-priority
/// zero-coverage Python backend suites:
///   1. Multi-Currency, FX Rates &amp; Period-End FX Revaluation (test_gl_currencies_and_fx / test_gl_fx_edge_cases)
///   2. Accounting Period Closing Lock &amp; Year-End Close Income Statement (test_gl_periods_and_closing)
///   3. Dimensions: Mandatory Rule Guard, DimensionSet Deduplication &amp; Slicing Report (test_gl_dimensions)
///   4. Financial Report Engine: Row/Column Definitions &amp; Formula Evaluation (GlAnalysisService)
/// </summary>
[Collection("Postgres")]
public sealed class BackendGlFxClosingDimensionTests
{
    private readonly ITestOutputHelper _output;

    public BackendGlFxClosingDimensionTests(ITestOutputHelper output) => _output = output;

    private static string ResolveConnStr() =>
        Environment.GetEnvironmentVariable("DATABASE_URL") is { Length: > 0 } dbUrl
            ? ConvertUriIfNeeded(dbUrl)
            : Environment.GetEnvironmentVariable("LEDGERLINE_TEST_PG")
              ?? "Host=127.0.0.1;Port=5439;Database=ledgerline_wave1;Username=postgres";

    private static string ConvertUriIfNeeded(string raw)
    {
        if (!raw.StartsWith("postgresql://", StringComparison.OrdinalIgnoreCase)
            && !raw.StartsWith("postgres://", StringComparison.OrdinalIgnoreCase))
            return raw;
        var uri = new Uri(raw);
        var userInfo = uri.UserInfo.Split(':');
        var b = new NpgsqlConnectionStringBuilder
        {
            Host = uri.Host,
            Port = uri.Port > 0 ? uri.Port : 5432,
            Database = uri.AbsolutePath.TrimStart('/'),
            Username = userInfo.Length > 0 ? Uri.UnescapeDataString(userInfo[0]) : "postgres",
            Password = userInfo.Length > 1 ? Uri.UnescapeDataString(userInfo[1]) : ""
        };
        return b.ConnectionString;
    }

    private static async Task<(PostgresBookContextFactory Factory, string Schema, CallerContext Caller, string ConnStr)> CreateIsolatedBookAsync()
    {
        var connStr = ResolveConnStr();
        var schema = $"book_fx_{Guid.NewGuid():N}"[..24];
        var factory = new PostgresBookContextFactory(
            new PersistenceOptions { ConnectionString = connStr },
            [new IamDbConfig(), new IamApiKeyDbConfig(), new GatewayManagementDbConfig()],
            [
                new FoundationDbConfig(),
                new RustSetupParityDbConfig(),
                new GlDbConfig(),
                new GlAnalysisDbConfig(),
                new BankDbConfig(),
                new JournalsDbConfig()
            ],
            [new GlImmutabilityInitializer()]);

        await factory.EnsureManagementSchemaAsync();
        await factory.EnsureBookSchemaAsync(schema);

        var seedCtx = new BookSeedContext("fxtest", schema, "FX Test Co", "USD", 0.01m, "KH", "", "", "", "fx@ledgerline.local");
        await factory.WriteBookAsync(schema, lockBook: true, async db =>
        {
            await new FoundationBookSeeder().SeedAsync(db, seedCtx);
            await new RustSetupBookSeeder().SeedAsync(db, seedCtx);
            await new GlBookSeeder().SeedAsync(db, seedCtx);
            return true;
        });

        var caller = new CallerContext(1, "fx@ledgerline.local", "FX Tester", 1, "fxtest", schema, "FX Test Co", "USD", true, "ADMIN", false);
        var acctSvc = new GlAccountService(factory);
        await acctSvc.SeedStandardCoaAsync(caller);
        return (factory, schema, caller, connStr);
    }

    private static async Task DropSchemaAsync(string connStr, string schema)
    {
        await using var conn = new NpgsqlConnection(connStr);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = $"""DROP SCHEMA IF EXISTS "{schema}" CASCADE;""";
        await cmd.ExecuteNonQueryAsync();
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Area", "BackendFX")]
    public async Task Fx_CurrencyRates_ForeignVoucher_And_PeriodEndRevaluation_WorkOnRealPostgres()
    {
        var (factory, schema, caller, connStr) = await CreateIsolatedBookAsync();
        try
        {
            await using var _ = factory;
            var acctSvc = new GlAccountService(factory);
            var curSvc = new CurrencyService(factory);
            var voucherSvc = new VoucherService(factory);
            var opsSvc = new GlOperationsService(factory);
            var reportSvc = new GlReportService(factory);

            var accounts = await acctSvc.ListAccountsAsync(caller, postingOnly: true);
            var rev = accounts.First(a => a.Code.StartsWith("4"));
            var exp = accounts.First(a => a.Code.StartsWith("6") || a.Code.StartsWith("5"));
            // Pick a non-control asset account (or create one for EUR cash holding)
            var eurAsset = await acctSvc.CreateAccountAsync(caller, new CreateGlAccountRequest(
                Code: "1190",
                Name: "EUR Foreign Holding",
                Category: AccountCategory.Assets,
                IncomeBalance: IncomeBalance.BalanceSheet,
                AccountType: AccountType.Posting,
                DirectPosting: true));

            await curSvc.UpsertCurrencyAsync(caller, new SaveCurrencyRequest(
                Code: "EUR",
                Name: "Euro",
                Symbol: "€",
                AmountRoundingPrecision: 0.01m,
                UnitAmountRoundingPrecision: 0.0001m,
                RealizedGainsAccountId: rev.Id,
                RealizedLossesAccountId: exp.Id,
                UnrealizedGainsAccountId: rev.Id,
                UnrealizedLossesAccountId: exp.Id));

            // Opening rate: 1 EUR = 1.10 USD on 2026-01-01
            await curSvc.UpsertExchangeRateAsync(caller, new SaveExchangeRateRequest("EUR", new DateOnly(2026, 1, 1), 1m, 1.10m));

            // Post 1,000 EUR (= 1,100 USD) on 2026-01-10
            var draft = await voucherSvc.CreateDraftAsync(caller, new SaveVoucherRequest(
                null, new DateOnly(2026, 1, 10), new DateOnly(2026, 1, 10),
                "EUR Foreign Deposit", "FX-001", "GENJNL", null,
                [
                    new VoucherLineInput(eurAsset.Id, "EUR Holding", 1100m, SourceCurrencyCode: "EUR", SourceAmount: 1000m),
                    new VoucherLineInput(rev.Id, "EUR Consulting", -1100m, SourceCurrencyCode: "EUR", SourceAmount: -1000m)
                ]));
            await voucherSvc.PostVoucherAsync(caller, draft.Id);

            // Closing rate rises to 1 EUR = 1.15 USD on 2026-01-31 -> +50 USD unrealized gain on EUR asset
            await curSvc.UpsertExchangeRateAsync(caller, new SaveExchangeRateRequest("EUR", new DateOnly(2026, 1, 31), 1m, 1.15m));

            var revalReq = new FxRevaluationRequest(
                AsOfDate: new DateOnly(2026, 1, 31),
                PostingDate: new DateOnly(2026, 1, 31),
                CurrencyCode: "EUR",
                DocumentNo: "FXREV-202601");

            var entriesBefore = await reportSvc.ListEntriesAsync(caller, new GlEntryFilter());
            var preview = await opsSvc.PreviewFxRevaluationAsync(caller, revalReq);
            var entriesAfterPreview = await reportSvc.ListEntriesAsync(caller, new GlEntryFilter());

            // Preview must be strictly read-only (zero entries written)
            Assert.Equal(entriesBefore.Count, entriesAfterPreview.Count);
            Assert.NotNull(preview);

            var posted = await opsSvc.PostFxRevaluationAsync(caller, revalReq);
            Assert.NotNull(posted);

            // Trial Balance must remain 100% balanced after FX revaluation
            var tb = await reportSvc.GetTrialBalanceAsync(caller, new DateOnly(2026, 1, 1), new DateOnly(2026, 1, 31));
            Assert.Equal(tb.TotalClosingDebit, tb.TotalClosingCredit);
            _output.WriteLine($"[FX OK] Preview lines={preview.Lines.Count}, Post delta={posted.TotalNetAdjustment:N2}, TB Dr=Cr={tb.TotalClosingDebit:N2}");
        }
        finally
        {
            await DropSchemaAsync(connStr, schema);
        }
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Area", "BackendClosing")]
    public async Task Periods_ClosedPeriodBlocksPosting_And_IncomeStatementClose_ZeroesPnlIntoRetainedEarnings()
    {
        var (factory, schema, caller, connStr) = await CreateIsolatedBookAsync();
        try
        {
            await using var _ = factory;
            var acctSvc = new GlAccountService(factory);
            var setupSvc = new GlSetupService(factory);
            var voucherSvc = new VoucherService(factory);
            var closingSvc = new GlClosingService(factory);
            var reportSvc = new GlReportService(factory);

            await setupSvc.CreateFiscalYearAsync(caller, 2026, startMonth: 1);
            var periods = await setupSvc.ListPeriodsAsync(caller);
            Assert.True(periods.Count >= 12, $"Expected >= 12 fiscal periods, got {periods.Count}");

            var accounts = await acctSvc.ListAccountsAsync(caller, postingOnly: true);
            var rev = accounts.First(a => a.Code.StartsWith("4"));
            var exp = accounts.First(a => a.Code.StartsWith("6") || a.Code.StartsWith("5"));
            var retained = accounts.FirstOrDefault(a => a.Category == AccountCategory.Equity && a.DirectPosting)
                ?? await acctSvc.CreateAccountAsync(caller, new CreateGlAccountRequest(Code: "3200", Name: "Retained Earnings", Category: AccountCategory.Equity, IncomeBalance: IncomeBalance.BalanceSheet, AccountType: AccountType.Posting, DirectPosting: true));
            var nonControlAsset = await acctSvc.CreateAccountAsync(caller, new CreateGlAccountRequest(Code: "1180", Name: "Clearing Receivable", Category: AccountCategory.Assets, IncomeBalance: IncomeBalance.BalanceSheet, AccountType: AccountType.Posting, DirectPosting: true));

            // Post Revenue = 5,000 and Expense = 2,000 in Jan 2026 -> Net Income = 3,000
            var v1 = await voucherSvc.CreateDraftAsync(caller, new SaveVoucherRequest(
                null, new DateOnly(2026, 1, 15), new DateOnly(2026, 1, 15),
                "Jan Revenue & Expense", "CL-01", "GENJNL", null,
                [
                    new VoucherLineInput(nonControlAsset.Id, "Asset inflow", 3000m),
                    new VoucherLineInput(exp.Id, "Operating expense", 2000m),
                    new VoucherLineInput(rev.Id, "Sales revenue", -5000m)
                ]));
            await voucherSvc.PostVoucherAsync(caller, v1.Id);

            // Close Jan 2026 period -> subsequent posting in Jan 2026 MUST be blocked
            var janPeriod = periods.First(p => p.StartingDate == new DateOnly(2026, 1, 1));
            await setupSvc.SetPeriodClosedAsync(caller, janPeriod.Id, closed: true);

            var blockedDraft = await voucherSvc.CreateDraftAsync(caller, new SaveVoucherRequest(
                null, new DateOnly(2026, 1, 20), new DateOnly(2026, 1, 20),
                "Late Jan Entry", "CL-BLOCK", "GENJNL", null,
                [
                    new VoucherLineInput(exp.Id, "Late expense", 100m),
                    new VoucherLineInput(nonControlAsset.Id, "Offset", -100m)
                ]));
            await Assert.ThrowsAsync<ValidationDomainException>(() => voucherSvc.PostVoucherAsync(caller, blockedDraft.Id));
            await voucherSvc.DeleteDraftAsync(caller, blockedDraft.Id);

            // Close Income Statement for FY2026 (preview first -> zero writes, then real post)
            var closeReq = new CloseIncomeStatementRequest(
                FiscalYearEnd: new DateOnly(2026, 12, 31),
                PostingDate: new DateOnly(2026, 12, 31),
                DocumentNo: "CLOSE-2026",
                RetainedEarningsAccountId: retained.Id);

            var countBefore = (await reportSvc.ListEntriesAsync(caller, new GlEntryFilter())).Count;
            var preview = await closingSvc.PreviewCloseIncomeStatementAsync(caller, closeReq);
            Assert.True(preview.Entries.Count >= 2);
            Assert.Equal(countBefore, (await reportSvc.ListEntriesAsync(caller, new GlEntryFilter())).Count);

            var closed = await closingSvc.CloseIncomeStatementAsync(caller, closeReq);
            Assert.True(closed.Entries.Count >= 2);

            // After closing, including closing entries, Income Statement net income must be 0.00 and Balance Sheet balanced
            var isIncl = await reportSvc.GetIncomeStatementAsync(caller, new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31), excludeClosing: false);
            var bs = await reportSvc.GetBalanceSheetAsync(caller, new DateOnly(2026, 12, 31));
            Assert.Equal(0m, isIncl.SummaryAmount);
            Assert.Equal(0m, bs.BalanceCheckDiff);
            _output.WriteLine($"[CLOSING OK] Closed period blocked posting; FY2026 Close zeroed P&L to {isIncl.SummaryAmount:N2}, BS diff={bs.BalanceCheckDiff:N2}");
        }
        finally
        {
            await DropSchemaAsync(connStr, schema);
        }
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Area", "BackendDimensions")]
    public async Task Dimensions_MandatoryRule_SetDeduplication_And_ReportSlicing_WorkOnRealPostgres()
    {
        var (factory, schema, caller, connStr) = await CreateIsolatedBookAsync();
        try
        {
            await using var _ = factory;
            var acctSvc = new GlAccountService(factory);
            var dimSvc = new DimensionService(factory);
            var voucherSvc = new VoucherService(factory);
            var reportSvc = new GlReportService(factory);

            var accounts = await acctSvc.ListAccountsAsync(caller, postingOnly: true);
            var exp = accounts.First(a => a.Code.StartsWith("6") || a.Code.StartsWith("5"));
            var rev = accounts.First(a => a.Code.StartsWith("4"));

            await dimSvc.UpsertDimensionAsync(caller, "DEPT", "Department", blocked: false);
            await dimSvc.UpsertDimensionValueAsync(caller, "DEPT", "SALES", "Sales Dept", blocked: false);
            await dimSvc.UpsertDimensionValueAsync(caller, "DEPT", "ENG", "Engineering Dept", blocked: false);

            // Enforce CodeMandatory on Expense account
            await dimSvc.UpsertAccountDefaultDimensionAsync(caller, new SaveAccountDefaultDimensionRequest(
                AccountId: exp.Id,
                DimensionCode: "DEPT",
                DimensionValueCode: null,
                ValuePosting: DefaultDimensionPosting.CodeMandatory));

            var today = new DateOnly(2026, 3, 15);

            // 1. Missing mandatory DEPT dimension MUST fail posting
            var missingDimDraft = await voucherSvc.CreateDraftAsync(caller, new SaveVoucherRequest(
                null, today, today, "No Dept Expense", "DIM-BLK", "GENJNL", null,
                [
                    new VoucherLineInput(exp.Id, "Unallocated exp", 400m),
                    new VoucherLineInput(rev.Id, "Offset", -400m)
                ]));
            await Assert.ThrowsAsync<ValidationDomainException>(() => voucherSvc.PostVoucherAsync(caller, missingDimDraft.Id));
            await voucherSvc.DeleteDraftAsync(caller, missingDimDraft.Id);

            // 2. Two separate vouchers with DEPT=SALES (+400, +600) + one with DEPT=ENG (+300)
            var d1 = await voucherSvc.CreateDraftAsync(caller, new SaveVoucherRequest(
                null, today, today, "Sales Exp 1", "DIM-1", "GENJNL", null,
                [
                    new VoucherLineInput(exp.Id, "Sales travel", 400m, Dimensions: new Dictionary<string, string> { ["DEPT"] = "SALES" }),
                    new VoucherLineInput(rev.Id, "Offset", -400m)
                ]));
            var p1 = await voucherSvc.PostVoucherAsync(caller, d1.Id);

            var d2 = await voucherSvc.CreateDraftAsync(caller, new SaveVoucherRequest(
                null, today, today, "Sales Exp 2", "DIM-2", "GENJNL", null,
                [
                    new VoucherLineInput(exp.Id, "Sales ads", 600m, Dimensions: new Dictionary<string, string> { ["DEPT"] = "SALES" }),
                    new VoucherLineInput(rev.Id, "Offset", -600m)
                ]));
            var p2 = await voucherSvc.PostVoucherAsync(caller, d2.Id);

            var d3 = await voucherSvc.CreateDraftAsync(caller, new SaveVoucherRequest(
                null, today, today, "Eng Exp 1", "DIM-3", "GENJNL", null,
                [
                    new VoucherLineInput(exp.Id, "Cloud hosting", 300m, Dimensions: new Dictionary<string, string> { ["DEPT"] = "ENG" }),
                    new VoucherLineInput(rev.Id, "Offset", -300m)
                ]));
            await voucherSvc.PostVoucherAsync(caller, d3.Id);

            // 3. DimensionSet deduplication: both SALES entries MUST share the same DimensionSetId
            var salesSet1 = p1.Entries.First(e => e.AccountId == exp.Id).DimensionSetId;
            var salesSet2 = p2.Entries.First(e => e.AccountId == exp.Id).DimensionSetId;
            Assert.NotNull(salesSet1);
            Assert.Equal(salesSet1, salesSet2);

            // 4. Dimension slicing report accurately sums SALES=1000 and ENG=300
            var sliced = await reportSvc.GetBalanceByDimensionAsync(caller, "DEPT", new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31));
            var salesRow = sliced.Single(r => r.AccountId == exp.Id && r.DimensionValueCode == "SALES");
            var engRow = sliced.Single(r => r.AccountId == exp.Id && r.DimensionValueCode == "ENG");
            Assert.Equal(1000m, salesRow.NetAmount);
            Assert.Equal(300m, engRow.NetAmount);
            _output.WriteLine($"[DIMENSIONS OK] Mandatory guard enforced, DimensionSetId={salesSet1} deduplicated, SALES={salesRow.NetAmount:N2}, ENG={engRow.NetAmount:N2}");
        }
        finally
        {
            await DropSchemaAsync(connStr, schema);
        }
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Area", "BackendFinReportEngine")]
    public async Task FinReportDesigner_RowAndColumnEvaluation_WorksOnRealPostgres()
    {
        var (factory, schema, caller, connStr) = await CreateIsolatedBookAsync();
        try
        {
            await using var _ = factory;
            var acctSvc = new GlAccountService(factory);
            var voucherSvc = new VoucherService(factory);
            var analysisSvc = new GlAnalysisService(factory);

            var accounts = await acctSvc.ListAccountsAsync(caller, postingOnly: true);
            var rev = accounts.First(a => a.Code.StartsWith("4"));
            var exp = accounts.First(a => a.Code.StartsWith("6") || a.Code.StartsWith("5"));
            var asset = await acctSvc.CreateAccountAsync(caller, new CreateGlAccountRequest(Code: "1185", Name: "Report Test Asset", Category: AccountCategory.Assets, IncomeBalance: IncomeBalance.BalanceSheet, AccountType: AccountType.Posting, DirectPosting: true));

            var v = await voucherSvc.CreateDraftAsync(caller, new SaveVoucherRequest(
                null, new DateOnly(2026, 2, 10), new DateOnly(2026, 2, 10),
                "Feb Activity", "RPT-01", "GENJNL", null,
                [
                    new VoucherLineInput(asset.Id, "Cash inflow", 3200m),
                    new VoucherLineInput(exp.Id, "OpEx", 1800m),
                    new VoucherLineInput(rev.Id, "Revenue", -5000m)
                ]));
            await voucherSvc.PostVoucherAsync(caller, v.Id);

            await analysisSvc.UpsertFinReportAsync(caller, new UpsertFinReportRequest(
                Code: "MGMT_PNL",
                Name: "Management P&L",
                Description: "Structured Row/Col Report Engine Verification",
                Rows:
                [
                    new FinReportRowInput("H1", "PROFIT & LOSS", FinReportRowType.Heading, "", Bold: true),
                    new FinReportRowInput("R10", "Total Revenue", FinReportRowType.Posting, "4000..4999", InvertSign: true),
                    new FinReportRowInput("R20", "Operating Expenses", FinReportRowType.Posting, "5000..6999", InvertSign: false),
                    new FinReportRowInput("R30", "Net Operating Profit", FinReportRowType.Formula, "R10-R20", Bold: true)
                ],
                Columns:
                [
                    new FinReportColInput("Current Period", FinReportColType.NetChange, PeriodOffsetMonths: 0)
                ]));

            var eval = await analysisSvc.EvaluateFinReportAsync(caller, "MGMT_PNL", new DateOnly(2026, 2, 1), new DateOnly(2026, 2, 28));
            var r10 = eval.Rows.Single(r => r.RowNo == "R10").Values[0];
            var r20 = eval.Rows.Single(r => r.RowNo == "R20").Values[0];
            var r30 = eval.Rows.Single(r => r.RowNo == "R30").Values[0];

            Assert.Equal(5000m, r10);
            Assert.Equal(1800m, r20);
            Assert.Equal(3200m, r30);
            _output.WriteLine($"[FIN REPORT ENGINE OK] R10(Rev)={r10:N2}, R20(Exp)={r20:N2}, R30(R10-R20)={r30:N2}");
        }
        finally
        {
            await DropSchemaAsync(connStr, schema);
        }
    }
}
