using System.Text.Json;
using Ledgerline.Core.Persistence;
using Ledgerline.Core.Primitives;
using Ledgerline.Core.Security;
using Ledgerline.Modules;
using Ledgerline.Modules.Assets;
using Ledgerline.Modules.Bank;
using Ledgerline.Modules.Foundation;
using Ledgerline.Modules.Gateway;
using Ledgerline.Modules.Gl;
using Ledgerline.Modules.Iam;
using Ledgerline.Modules.Inventory;
using Ledgerline.Modules.Journals;
using Ledgerline.Modules.Purchases;
using Ledgerline.Modules.Reporting;
using Ledgerline.Modules.Sales;
using Ledgerline.Modules.Tax;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;
using Xunit.Abstractions;

namespace Ledgerline.Tests;

/// <summary>
/// Hardened, adversarial, exact-invariant audit tests added alongside the 11 untouched
/// passing backend/unit test suites to eliminate weak assertions (NotNull, JSON substring
/// matches, happy-path-only checks, missing UPDATE trigger / double-post / FX-loss tests).
/// </summary>
[Collection("Postgres")]
public sealed class HardenedBackendAuditTests
{
    private readonly ITestOutputHelper _output;

    public HardenedBackendAuditTests(ITestOutputHelper output) => _output = output;

    private static string ResolveConnStr() =>
        Environment.GetEnvironmentVariable("DATABASE_URL") is { Length: > 0 } dbUrl
            ? ConvertUriIfNeeded(dbUrl)
            : Environment.GetEnvironmentVariable("LEDGERLINE_TEST_PG")
              ?? Environment.GetEnvironmentVariable("LEDGERLINE_PG")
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

    private static PostgresBookContextFactory BuildFactory(string connStr) =>
        new(
            new PersistenceOptions { ConnectionString = connStr },
            [new IamDbConfig(), new IamApiKeyDbConfig(), new GatewayManagementDbConfig()],
            [
                new FoundationDbConfig(),
                new RustSetupParityDbConfig(),
                new FoundationParityDbConfig(),
                new GlDbConfig(),
                new GlAnalysisDbConfig(),
                new BankDbConfig(),
                new JournalsDbConfig(),
                new TaxDbConfig(),
                new TaxParityDbConfig(),
                new InventoryDbConfig(),
                new AssetsDbConfig(),
                new SalesDbConfig(),
                new PurchasesDbConfig()
            ],
            [new GlImmutabilityInitializer()]);

    private static async Task<(PostgresBookContextFactory Factory, string Schema, CallerContext Caller, string ConnStr)> CreateIsolatedBookAsync(bool seedNoSeries = false)
    {
        var connStr = ResolveConnStr();
        var schema = $"book_aud_{Guid.NewGuid():N}"[..24];
        var factory = BuildFactory(connStr);

        await factory.EnsureManagementSchemaAsync();
        await factory.EnsureBookSchemaAsync(schema);

        var seedCtx = new BookSeedContext("audtest", schema, "Audit Hardening Co", "USD", 0.01m, "KH", "", "", "", "audit@ledgerline.local");
        await factory.WriteBookAsync(schema, lockBook: true, async db =>
        {
            await new FoundationBookSeeder().SeedAsync(db, seedCtx);
            await new RustSetupBookSeeder().SeedAsync(db, seedCtx);
            await new GlBookSeeder().SeedAsync(db, seedCtx);
            return true;
        });

        var caller = new CallerContext(1, "audit@ledgerline.local", "Audit Tester", 1, "audtest", schema, "Audit Hardening Co", "USD", true, "ADMIN", false);
        var acctSvc = new GlAccountService(factory);
        await acctSvc.SeedStandardCoaAsync(caller);

        if (seedNoSeries)
        {
            var fnd = new FoundationService(factory);
            foreach (var (code, prefix) in new[]
            {
                ("CUST", "CUST-"), ("VEND", "VEND-"),
                ("S-ORD", "SO-"), ("S-SHP", "SHP-"), ("S-INV", "SI-"), ("S-CM", "SCM-"), ("S-RCPT", "SR-"),
                ("P-ORD", "PO-"), ("P-RCP", "PR-"), ("P-INV", "PI-"), ("P-CM", "PCM-"), ("P-PMT", "PP-")
            })
            {
                await fnd.UpsertNoSeriesAsync(caller, new SaveNoSeriesRequest(
                    code, $"Series {code}", prefix, 4, 1, ManualAllowed: true, DefaultNos: true, Active: true));
            }
        }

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
    [Trait("Source", "TestAuditHardening")]
    [Trait("Severity", "Fail")]
    [Trait("Area", "BackendFX")]
    public async Task Fx_Revaluation_ExactGain_IdempotentReRun_And_LossRouting_VerifiedOnRealPostgres()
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
            var exp = accounts.FirstOrDefault(a => a.Code.StartsWith("6")) ?? accounts.First(a => a.Code.StartsWith("5"));
            var eurAsset = await acctSvc.CreateAccountAsync(caller, new CreateGlAccountRequest(
                Code: "1191", Name: "EUR Audit Holding", Category: AccountCategory.Assets,
                IncomeBalance: IncomeBalance.BalanceSheet, AccountType: AccountType.Posting, DirectPosting: true));

            await curSvc.UpsertCurrencyAsync(caller, new SaveCurrencyRequest(
                Code: "EUR", Name: "Euro", Symbol: "€",
                AmountRoundingPrecision: 0.01m, UnitAmountRoundingPrecision: 0.0001m,
                RealizedGainsAccountId: rev.Id, RealizedLossesAccountId: exp.Id,
                UnrealizedGainsAccountId: rev.Id, UnrealizedLossesAccountId: exp.Id));

            // 1,000 EUR @ 1.10 = 1,100 USD
            await curSvc.UpsertExchangeRateAsync(caller, new SaveExchangeRateRequest("EUR", new DateOnly(2026, 1, 1), 1m, 1.10m));
            var draft = await voucherSvc.CreateDraftAsync(caller, new SaveVoucherRequest(
                null, new DateOnly(2026, 1, 10), new DateOnly(2026, 1, 10),
                "EUR Foreign Deposit", "FXA-001", "GENJNL", null,
                [
                    new VoucherLineInput(eurAsset.Id, "EUR Holding", 1100m, SourceCurrencyCode: "EUR", SourceAmount: 1000m),
                    new VoucherLineInput(rev.Id, "EUR Consulting", -1100m, SourceCurrencyCode: "EUR", SourceAmount: -1000m)
                ]));
            await voucherSvc.PostVoucherAsync(caller, draft.Id);

            // Rate rises to 1.15 -> exact +50.00 unrealized gain to rev
            await curSvc.UpsertExchangeRateAsync(caller, new SaveExchangeRateRequest("EUR", new DateOnly(2026, 1, 31), 1m, 1.15m));
            var gainReq = new FxRevaluationRequest(new DateOnly(2026, 1, 31), new DateOnly(2026, 1, 31), CurrencyCode: "EUR", DocumentNo: "FXA-GAIN");

            var entriesBefore = await reportSvc.ListEntriesAsync(caller, new GlEntryFilter());
            var preview = await opsSvc.PreviewFxRevaluationAsync(caller, gainReq);
            Assert.Equal(entriesBefore.Count, (await reportSvc.ListEntriesAsync(caller, new GlEntryFilter())).Count);
            Assert.Single(preview.Lines);
            var pl = preview.Lines[0];
            Assert.Equal(eurAsset.Id, pl.AccountId);
            Assert.Equal(1000m, pl.SourceBalance);
            Assert.Equal(1100m, pl.CurrentLcyBalance);
            Assert.Equal(1.15m, pl.ExchangeRate);
            Assert.Equal(1150m, pl.RevaluedLcyBalance);
            Assert.Equal(50m, pl.AdjustmentLcy);
            Assert.Equal(rev.Id, pl.OffsetAccountId);
            Assert.Equal(50m, preview.TotalNetAdjustment);

            var postedGain = await opsSvc.PostFxRevaluationAsync(caller, gainReq);
            Assert.NotNull(postedGain.PostedTransactionNo);
            Assert.Equal(50m, postedGain.TotalNetAdjustment);
            Assert.Equal(1150m, (await reportSvc.ListEntriesAsync(caller, new GlEntryFilter(AccountId: eurAsset.Id))).Sum(e => e.Amount));
            Assert.Equal(-1150m, (await reportSvc.ListEntriesAsync(caller, new GlEntryFilter(AccountId: rev.Id))).Sum(e => e.Amount));

            // Idempotent re-run at same rate produces zero adjustment
            var reRun = await opsSvc.PreviewFxRevaluationAsync(caller, gainReq);
            Assert.Empty(reRun.Lines);
            Assert.Equal(0m, reRun.TotalNetAdjustment);

            // Rate drops 1.15 -> 1.05 -> exact -100.00 unrealized loss to exp
            await curSvc.UpsertExchangeRateAsync(caller, new SaveExchangeRateRequest("EUR", new DateOnly(2026, 2, 28), 1m, 1.05m));
            var lossReq = new FxRevaluationRequest(new DateOnly(2026, 2, 28), new DateOnly(2026, 2, 28), CurrencyCode: "EUR", DocumentNo: "FXA-LOSS");
            var postedLoss = await opsSvc.PostFxRevaluationAsync(caller, lossReq);
            Assert.Single(postedLoss.Lines);
            Assert.Equal(-100m, postedLoss.Lines[0].AdjustmentLcy);
            Assert.Equal(exp.Id, postedLoss.Lines[0].OffsetAccountId);
            Assert.Equal(-100m, postedLoss.TotalNetAdjustment);
            Assert.Equal(1050m, (await reportSvc.ListEntriesAsync(caller, new GlEntryFilter(AccountId: eurAsset.Id))).Sum(e => e.Amount));
            Assert.Equal(100m, (await reportSvc.ListEntriesAsync(caller, new GlEntryFilter(AccountId: exp.Id))).Sum(e => e.Amount));

            var tb = await reportSvc.GetTrialBalanceAsync(caller, new DateOnly(2026, 1, 1), new DateOnly(2026, 2, 28));
            Assert.Equal(tb.TotalClosingDebit, tb.TotalClosingCredit);
            Assert.Equal(1150m, tb.TotalClosingDebit);
            _output.WriteLine($"[AUDIT FX OK] Gain=+50.00, ReRun=0.00, Loss=-100.00, EUR=1050.00, TB Dr=Cr={tb.TotalClosingDebit:N2}");
        }
        finally
        {
            await DropSchemaAsync(connStr, schema);
        }
    }

    [Fact]
    [Trait("Source", "TestAuditHardening")]
    [Trait("Severity", "Fail")]
    [Trait("Area", "BackendClosing")]
    public async Task YearEndClose_TransfersExactNetIncomeToRetainedEarnings_And_PreservesExclClosingPnl()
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
            var accounts = await acctSvc.ListAccountsAsync(caller, postingOnly: true);
            var rev = accounts.First(a => a.Code.StartsWith("4"));
            var exp = accounts.FirstOrDefault(a => a.Code.StartsWith("6")) ?? accounts.First(a => a.Code.StartsWith("5"));
            var retained = accounts.FirstOrDefault(a => a.Category == AccountCategory.Equity && a.DirectPosting)
                ?? await acctSvc.CreateAccountAsync(caller, new CreateGlAccountRequest(
                    Code: "3201", Name: "Retained Earnings Audit", Category: AccountCategory.Equity,
                    IncomeBalance: IncomeBalance.BalanceSheet, AccountType: AccountType.Posting, DirectPosting: true));
            var asset = await acctSvc.CreateAccountAsync(caller, new CreateGlAccountRequest(
                Code: "1181", Name: "Audit Asset", Category: AccountCategory.Assets,
                IncomeBalance: IncomeBalance.BalanceSheet, AccountType: AccountType.Posting, DirectPosting: true));

            var v = await voucherSvc.CreateDraftAsync(caller, new SaveVoucherRequest(
                null, new DateOnly(2026, 3, 15), new DateOnly(2026, 3, 15),
                "Net Income 3000", "CLA-01", "GENJNL", null,
                [
                    new VoucherLineInput(asset.Id, "Asset inflow", 3000m),
                    new VoucherLineInput(exp.Id, "Expense", 2000m),
                    new VoucherLineInput(rev.Id, "Revenue", -5000m)
                ]));
            await voucherSvc.PostVoucherAsync(caller, v.Id);

            await closingSvc.CloseIncomeStatementAsync(caller, new CloseIncomeStatementRequest(
                FiscalYearEnd: new DateOnly(2026, 12, 31),
                PostingDate: new DateOnly(2026, 12, 31),
                DocumentNo: "CLOSE-AUD-2026",
                RetainedEarningsAccountId: retained.Id));

            var isIncl = await reportSvc.GetIncomeStatementAsync(caller, new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31), excludeClosing: false);
            var isExcl = await reportSvc.GetIncomeStatementAsync(caller, new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31), excludeClosing: true);
            var retainedBal = (await reportSvc.ListEntriesAsync(caller, new GlEntryFilter(AccountId: retained.Id))).Sum(e => e.Amount);
            var assetBal = (await reportSvc.ListEntriesAsync(caller, new GlEntryFilter(AccountId: asset.Id))).Sum(e => e.Amount);
            var bs = await reportSvc.GetBalanceSheetAsync(caller, new DateOnly(2026, 12, 31));

            Assert.Equal(0m, isIncl.SummaryAmount);
            Assert.Equal(3000m, isExcl.SummaryAmount);
            Assert.Equal(-3000m, retainedBal);
            Assert.Equal(3000m, assetBal);
            Assert.Equal(0m, bs.BalanceCheckDiff);
        }
        finally
        {
            await DropSchemaAsync(connStr, schema);
        }
    }

    [Fact]
    [Trait("Source", "TestAuditHardening")]
    [Trait("Severity", "Fail")]
    [Trait("Area", "BackendTrade")]
    public async Task Trade_PreviewBalance_DoublePostRejection_And_PartialOrderLineQty_VerifiedOnRealPostgres()
    {
        var (factory, schema, caller, connStr) = await CreateIsolatedBookAsync(seedNoSeries: true);
        try
        {
            await using var _ = factory;
            var acctSvc = new GlAccountService(factory);
            var salesSvc = new SalesService(factory);
            var purchSvc = new PurchasesService(factory);
            var reportSvc = new GlReportService(factory);

            var ar = await acctSvc.CreateAccountAsync(caller, new CreateGlAccountRequest(
                Code: "1292", Name: "AR Audit", Category: AccountCategory.Assets,
                IncomeBalance: IncomeBalance.BalanceSheet, AccountType: AccountType.Posting, DirectPosting: false));
            var rev = await acctSvc.CreateAccountAsync(caller, new CreateGlAccountRequest(
                Code: "4192", Name: "Rev Audit", Category: AccountCategory.Income,
                IncomeBalance: IncomeBalance.IncomeStatement, AccountType: AccountType.Posting, DirectPosting: true));
            var ap = await acctSvc.CreateAccountAsync(caller, new CreateGlAccountRequest(
                Code: "2192", Name: "AP Audit", Category: AccountCategory.Liabilities,
                IncomeBalance: IncomeBalance.BalanceSheet, AccountType: AccountType.Posting, DirectPosting: false));
            var exp = await acctSvc.CreateAccountAsync(caller, new CreateGlAccountRequest(
                Code: "6192", Name: "Exp Audit", Category: AccountCategory.Expense,
                IncomeBalance: IncomeBalance.IncomeStatement, AccountType: AccountType.Posting, DirectPosting: true));

            await salesSvc.UpsertPostingGroupAsync(caller, new UpsertCustomerPostingGroupRequest("AUDC", "Audit Customers", ar.Id, rev.Id));
            var cust = await salesSvc.UpsertCustomerAsync(caller, new UpsertCustomerRequest("Audit Customer", "AUDC", "CAUD-1"));
            await purchSvc.UpsertPostingGroupAsync(caller, new UpsertVendorPostingGroupRequest("AUDV", "Audit Vendors", ap.Id, exp.Id));
            var vend = await purchSvc.UpsertVendorAsync(caller, new UpsertVendorRequest("Audit Vendor", "AUDV", "VAUD-1"));

            var d = new DateOnly(2026, 4, 15);

            // Sales preview exact balance + double-post rejection
            var sDraft = await salesSvc.CreateDocumentAsync(caller, new CreateSalesDocumentRequest(
                SalesDocType.Invoice, cust.Id, d,
                [new SalesLineInput(SalesLineType.GlAccount, 2m, 500m, GlAccountId: rev.Id, Description: "Audit Fee")]));
            var sPreview = await salesSvc.PreviewPostDocumentAsync(caller, sDraft.Id);
            Assert.Equal(2, sPreview.Entries.Count);
            Assert.Equal(1000m, sPreview.TotalDebit);
            Assert.Equal(1000m, sPreview.TotalCredit);
            Assert.Empty(await reportSvc.ListEntriesAsync(caller, new GlEntryFilter()));

            await salesSvc.PostDocumentAsync(caller, sDraft.Id);
            await Assert.ThrowsAsync<ConflictDomainException>(() => salesSvc.PostDocumentAsync(caller, sDraft.Id));

            // Purchase preview exact balance + double-post rejection
            var pDraft = await purchSvc.CreateDocumentAsync(caller, new CreatePurchaseDocumentRequest(
                PurchaseDocType.Invoice, vend.Id, d,
                [new PurchaseLineInput(PurchaseLineType.GlAccount, 4m, 200m, GlAccountId: exp.Id, Description: "Supplies")]));
            var pPreview = await purchSvc.PreviewPostDocumentAsync(caller, pDraft.Id);
            Assert.Equal(2, pPreview.Entries.Count);
            Assert.Equal(800m, pPreview.TotalDebit);
            Assert.Equal(800m, pPreview.TotalCredit);

            await purchSvc.PostDocumentAsync(caller, pDraft.Id);
            await Assert.ThrowsAsync<ConflictDomainException>(() => purchSvc.PostDocumentAsync(caller, pDraft.Id));

            // Partial SO ship & PO receive verify exact line quantities
            var so = await salesSvc.CreateDocumentAsync(caller, new CreateSalesDocumentRequest(
                SalesDocType.Order, cust.Id, d,
                [new SalesLineInput(SalesLineType.GlAccount, 10m, 40m, GlAccountId: rev.Id, Description: "Units")]));
            var ship = await salesSvc.ShipOrderAsync(caller, so.Id, new ShipSalesOrderRequest(PostingDate: d, Lines: [new OrderLineQuantityInput(so.Lines[0].Id, 4m)]));
            Assert.Single(ship.Lines);
            Assert.Equal(4m, ship.Lines[0].Quantity);

            var po = await purchSvc.CreateDocumentAsync(caller, new CreatePurchaseDocumentRequest(
                PurchaseDocType.Order, vend.Id, d,
                [new PurchaseLineInput(PurchaseLineType.GlAccount, 5m, 50m, GlAccountId: exp.Id, Description: "Parts")]));
            var rcpt = await purchSvc.ReceiveOrderAsync(caller, po.Id, new ReceivePurchaseOrderRequest(PostingDate: d, Lines: [new PurchaseOrderLineQtyInput(po.Lines[0].Id, 2m)]));
            Assert.Single(rcpt.Lines);
            Assert.Equal(2m, rcpt.Lines[0].Quantity);
        }
        finally
        {
            await DropSchemaAsync(connStr, schema);
        }
    }

    [Fact]
    [Trait("Source", "TestAuditHardening")]
    [Trait("Severity", "Fail")]
    [Trait("Area", "BackendSubledger")]
    public async Task Subledger_ApDuplicateUnapplyRejection_And_ArApControlAccountTieOut()
    {
        var (factory, schema, caller, connStr) = await CreateIsolatedBookAsync(seedNoSeries: true);
        try
        {
            await using var _ = factory;
            var acctSvc = new GlAccountService(factory);
            var bankSvc = new BankService(factory);
            var salesSvc = new SalesService(factory);
            var purchSvc = new PurchasesService(factory);
            var reportSvc = new GlReportService(factory);

            var accounts = await acctSvc.ListAccountsAsync(caller, postingOnly: true);
            var arAcct = accounts.First(a => a.Code == "1100");
            var apAcct = accounts.First(a => a.Code == "2000");
            var revAcct = accounts.First(a => a.Code == "4000");
            var expAcct = accounts.First(a => a.Code == "6100");

            var bank = (await bankSvc.QuickCreateBankAccountAsync(caller, new QuickCreateBankAccountRequest(
                Code: "BNK-AUD", Name: "Audit Bank", AccountingMode: BankGlAccountingMode.OneToOne))).BankAccount;

            await salesSvc.UpsertPostingGroupAsync(caller, new UpsertCustomerPostingGroupRequest("CDOM", "Domestic", arAcct.Id, revAcct.Id));
            var cust = await salesSvc.UpsertCustomerAsync(caller, new UpsertCustomerRequest("AR Audit Co", "CDOM"));
            await purchSvc.UpsertPostingGroupAsync(caller, new UpsertVendorPostingGroupRequest("VDOM", "Domestic", apAcct.Id, expAcct.Id));
            var vend = await purchSvc.UpsertVendorAsync(caller, new UpsertVendorRequest("AP Audit Co", "VDOM"));

            var d = new DateOnly(2026, 4, 10);
            var sInv = await salesSvc.CreateDocumentAsync(caller, new CreateSalesDocumentRequest(
                SalesDocType.Invoice, cust.Id, d, [new SalesLineInput(SalesLineType.GlAccount, 1m, 600m, GlAccountId: revAcct.Id)]));
            await salesSvc.PostDocumentAsync(caller, sInv.Id);
            var arOpen = (await salesSvc.ListCustomerEntriesAsync(caller, cust.Id, openOnly: true)).Single();
            await salesSvc.PostReceiptAsync(caller, new PostCustomerReceiptRequest(cust.Id, bank.Id, d.AddDays(1), 250m, ApplyToInvoiceEntryId: arOpen.Id));

            var pInv = await purchSvc.CreateDocumentAsync(caller, new CreatePurchaseDocumentRequest(
                PurchaseDocType.Invoice, vend.Id, d, [new PurchaseLineInput(PurchaseLineType.GlAccount, 1m, 800m, GlAccountId: expAcct.Id)]));
            await purchSvc.PostDocumentAsync(caller, pInv.Id);
            var apOpen = (await purchSvc.ListVendorEntriesAsync(caller, vend.Id, openOnly: true)).Single();
            await purchSvc.PostPaymentAsync(caller, new PostVendorPaymentRequest(vend.Id, bank.Id, d.AddDays(2), 800m, ApplyToInvoiceEntryId: apOpen.Id));

            var apApp = (await purchSvc.ListApplicationsAsync(caller, vend.Id, apOpen.Id)).Single();
            Assert.True((await purchSvc.UnapplyVendorEntryAsync(caller, apApp.Id)).Unapplied);
            await Assert.ThrowsAsync<ConflictDomainException>(() => purchSvc.UnapplyVendorEntryAsync(caller, apApp.Id));

            // Exact GL-to-subledger tie-out
            var arSub = (await salesSvc.ListCustomerEntriesAsync(caller, cust.Id)).Sum(e => e.Amount);
            var arGl = (await reportSvc.ListEntriesAsync(caller, new GlEntryFilter(AccountId: arAcct.Id))).Sum(e => e.Amount);
            Assert.Equal(350m, arSub);
            Assert.Equal(arSub, arGl);

            var apSub = (await purchSvc.ListVendorEntriesAsync(caller, vend.Id)).Sum(e => e.Amount);
            var apGl = (await reportSvc.ListEntriesAsync(caller, new GlEntryFilter(AccountId: apAcct.Id))).Sum(e => e.Amount);
            Assert.Equal(0m, apSub);
            Assert.Equal(apSub, apGl);
        }
        finally
        {
            await DropSchemaAsync(connStr, schema);
        }
    }

    [Fact]
    [Trait("Source", "TestAuditHardening")]
    [Trait("Severity", "Fail")]
    [Trait("Area", "BackendIAM")]
    public async Task Iam_TamperedApiKey_Rejected_EvenBeforeRevocation()
    {
        var connStr = ResolveConnStr();
        var factory = BuildFactory(connStr);
        var tag = Guid.NewGuid().ToString("N")[..8];
        int? userId = null;

        await using var _ = factory;
        try
        {
            var hasher = new Pbkdf2PasswordHashService();
            var iamSvc = new IamService(factory, hasher, [new FoundationBookSeeder(), new RustSetupBookSeeder(), new GlBookSeeder()]);
            var apiKeySvc = new IamApiKeyService(factory);
            await iamSvc.EnsureInitializedAsync();

            var boot = new CallerContext(0, $"boot-{tag}@ledgerline.local", "Boot", 0, "", "", "", "USD", true, "ADMIN", false);
            var user = await iamSvc.CreateUserAsync(boot, new CreateUserRequest($"key-{tag}@ledgerline.local", "Key Tester", "KeyPass!1", IsOrgAdmin: false));
            userId = user.Id;

            var created = await apiKeySvc.CreateAsync(user.Id, new CreateApiKeyRequest($"aud-key-{tag}", ReadOnly: true, ExpiresInDays: 7));
            Assert.NotNull(await apiKeySvc.ValidateAsync(created.PlaintextKey));

            var tampered = created.PlaintextKey[..^1] + (created.PlaintextKey[^1] == 'a' ? 'b' : 'a');
            Assert.Null(await apiKeySvc.ValidateAsync(tampered));

            await apiKeySvc.RevokeAsync(user.Id, created.Id);
            Assert.Null(await apiKeySvc.ValidateAsync(created.PlaintextKey));
        }
        finally
        {
            if (userId.HasValue)
            {
                await using var db = factory.CreateManagementDb();
                var u = await db.Set<IamUser>().FirstOrDefaultAsync(x => x.Id == userId.Value);
                if (u != null)
                {
                    db.Set<IamUser>().Remove(u);
                    await db.SaveChangesAsync();
                }
            }
        }
    }

    [Fact]
    [Trait("Source", "TestAuditHardening")]
    [Trait("Severity", "Fail")]
    [Trait("Area", "BackendGL")]
    public async Task Gl_ImmutabilityTrigger_BlocksFinancialUpdate_And_ReversalZeroesAccountBalances()
    {
        var (factory, schema, caller, connStr) = await CreateIsolatedBookAsync();
        try
        {
            await using var _ = factory;
            var acctSvc = new GlAccountService(factory);
            var voucherSvc = new VoucherService(factory);
            var reportSvc = new GlReportService(factory);

            var accounts = await acctSvc.ListAccountsAsync(caller, postingOnly: true);
            var rev = accounts.First(a => a.Code == "4000");
            var asset = await acctSvc.CreateAccountAsync(caller, new CreateGlAccountRequest(
                Code: "1189", Name: "Trigger Audit Asset", Category: AccountCategory.Assets,
                IncomeBalance: IncomeBalance.BalanceSheet, AccountType: AccountType.Posting, DirectPosting: true));
            var today = new DateOnly(2026, 5, 1);

            var draft = await voucherSvc.CreateDraftAsync(caller, new SaveVoucherRequest(
                null, today, today, "Immutability Audit", "IMM-01", "GENJNL", null,
                [
                    new VoucherLineInput(asset.Id, "Asset Dr", 1000m),
                    new VoucherLineInput(rev.Id, "Rev Cr", -1000m)
                ]));
            var posted = await voucherSvc.PostVoucherAsync(caller, draft.Id);

            await using (var conn = new NpgsqlConnection(connStr))
            {
                await conn.OpenAsync();
                await using var updCmd = conn.CreateCommand();
                updCmd.CommandText = $"UPDATE \"{schema}\".gl_entry SET \"Amount\" = \"Amount\" + 1 WHERE \"EntryNo\" = {posted.FromEntryNo}";
                var updEx = await Assert.ThrowsAsync<PostgresException>(() => updCmd.ExecuteNonQueryAsync());
                Assert.Contains("immutable", updEx.Message, StringComparison.OrdinalIgnoreCase);

                await using var delCmd = conn.CreateCommand();
                delCmd.CommandText = $"DELETE FROM \"{schema}\".gl_entry WHERE \"EntryNo\" = {posted.FromEntryNo}";
                var delEx = await Assert.ThrowsAsync<PostgresException>(() => delCmd.ExecuteNonQueryAsync());
                Assert.Contains("append-only", delEx.Message, StringComparison.OrdinalIgnoreCase);
            }

            var reversed = await voucherSvc.ReverseVoucherAsync(caller, draft.Id);
            Assert.Equal(2, reversed.Entries.Count);
            Assert.Equal(0m, reversed.Entries.Sum(e => e.Amount));

            var all = await reportSvc.ListEntriesAsync(caller, new GlEntryFilter());
            Assert.Equal(0m, all.Where(e => e.AccountId == asset.Id).Sum(e => e.Amount));
            Assert.Equal(0m, all.Where(e => e.AccountId == rev.Id).Sum(e => e.Amount));
        }
        finally
        {
            await DropSchemaAsync(connStr, schema);
        }
    }

    [Fact]
    [Trait("Source", "TestAuditHardening")]
    [Trait("Severity", "Fail")]
    [Trait("Area", "BackendAssets")]
    public async Task Assets_DisposalGainAndLoss_RouteToExactConfiguredAccounts_VerifiedOnRealPostgres()
    {
        var (factory, schema, caller, connStr) = await CreateIsolatedBookAsync();
        try
        {
            await using var _ = factory;
            var acctSvc = new GlAccountService(factory);
            var assetsSvc = new AssetsService(factory);
            var today = new DateOnly(2026, 5, 10);

            var accounts = await acctSvc.ListAccountsAsync(caller, postingOnly: true);
            var faAcct = accounts.First(a => a.Code.StartsWith("15") || a.Code.StartsWith("1"));
            var accumAcct = accounts.First(a => a.Code.StartsWith("2"));
            var deprExp = accounts.First(a => a.Code.StartsWith("6") || a.Code.StartsWith("5"));
            var gainAcct = await acctSvc.CreateAccountAsync(caller, new CreateGlAccountRequest(
                Code: "4890", Name: "FA Disposal Gain", Category: AccountCategory.Income,
                IncomeBalance: IncomeBalance.IncomeStatement, AccountType: AccountType.Posting, DirectPosting: true));
            var lossAcct = await acctSvc.CreateAccountAsync(caller, new CreateGlAccountRequest(
                Code: "6890", Name: "FA Disposal Loss", Category: AccountCategory.Expense,
                IncomeBalance: IncomeBalance.IncomeStatement, AccountType: AccountType.Posting, DirectPosting: true));
            var offsetAcct = accounts.First(a => a.Code.StartsWith("6") || a.Code.StartsWith("5"));

            await assetsSvc.UpsertClassAsync(caller, new UpsertFaClassRequest("EQUIP", "Equipment"));
            await assetsSvc.UpsertBookAsync(caller, new UpsertDepreciationBookRequest("CORP", "Corporate Book", true));
            await assetsSvc.UpsertPostingGroupAsync(caller, new UpsertFaPostingGroupRequest(
                "EQ-AUD", "Equipment Audit PG", faAcct.Id, accumAcct.Id, deprExp.Id,
                DisposalGainLossAccountId: null,
                DisposalGainAccountId: gainAcct.Id,
                DisposalLossAccountId: lossAcct.Id));
            await assetsSvc.UpsertSubclassAsync(caller, new UpsertFaSubclassRequest("LAPTOP", "Laptops", "EQUIP", "EQ-AUD", 36, DepreciationMethod.StraightLine));

            // Asset 1: Cost 1000, Proceeds 1200 -> exact -200 gain credit on DisposalGainAccountId
            var faGain = await assetsSvc.CreateAssetAsync(caller, new CreateFixedAssetRequest(
                "Laptop Gain", "EQUIP", "LAPTOP", AssetNo: "FA-G1", BookCode: "CORP", DeprStartingDate: today));
            await assetsSvc.AcquireAsync(caller, new AcquireAssetRequest(faGain.Id, "CORP", today, 1000m, offsetAcct.Id, DocumentNo: "ACQ-G1"));
            var gainBatch = await assetsSvc.DisposeAsync(caller, new DisposeAssetRequest(faGain.Id, "CORP", today, 1200m, offsetAcct.Id, DocumentNo: "DSP-G1"));
            Assert.NotNull(gainBatch);
            Assert.Equal(gainBatch!.TotalDebit, gainBatch.TotalCredit);
            Assert.Equal(-200m, gainBatch.Entries.Single(e => e.AccountId == gainAcct.Id).Amount);

            // Asset 2: Cost 1000, Proceeds 700 -> exact +300 loss debit on DisposalLossAccountId
            var faLoss = await assetsSvc.CreateAssetAsync(caller, new CreateFixedAssetRequest(
                "Laptop Loss", "EQUIP", "LAPTOP", AssetNo: "FA-L1", BookCode: "CORP", DeprStartingDate: today));
            await assetsSvc.AcquireAsync(caller, new AcquireAssetRequest(faLoss.Id, "CORP", today, 1000m, offsetAcct.Id, DocumentNo: "ACQ-L1"));
            var lossBatch = await assetsSvc.DisposeAsync(caller, new DisposeAssetRequest(faLoss.Id, "CORP", today, 700m, offsetAcct.Id, DocumentNo: "DSP-L1"));
            Assert.NotNull(lossBatch);
            Assert.Equal(lossBatch!.TotalDebit, lossBatch.TotalCredit);
            Assert.Equal(300m, lossBatch.Entries.Single(e => e.AccountId == lossAcct.Id).Amount);
        }
        finally
        {
            await DropSchemaAsync(connStr, schema);
        }
    }

    [Fact]
    [Trait("Source", "TestAuditHardening")]
    [Trait("Severity", "Fail")]
    [Trait("Area", "BackendParity")]
    public async Task Parity_UomConversion_BackupVerify_SalesStatsPreview_And_ReportRunCsv_ExactAssertions()
    {
        var (factory, schema, caller, connStr) = await CreateIsolatedBookAsync(seedNoSeries: true);
        try
        {
            await using var _ = factory;
            var pgOpts = new PersistenceOptions { ConnectionString = connStr };
            var fndParity = new FoundationParityService(factory, pgOpts);

            await fndParity.SeedStandardUomsAsync(caller);
            var conv = await fndParity.ConvertUomAsync(caller, new ConvertUomRequest("BOX", "PCS", 3m));
            using (var doc = JsonDocument.Parse(JsonSerializer.Serialize(conv)))
            {
                Assert.Equal(72m, doc.RootElement.GetProperty("convertedQuantity").GetDecimal());
                Assert.Equal(24m, doc.RootElement.GetProperty("factor").GetDecimal());
            }

            var backup = await fndParity.CreateBackupAsync(caller, new CreateBackupRequest("audit-snap"));
            var backupRec = await fndParity.GetBackupAsync(caller, backup.Id);
            var verify = await fndParity.VerifyBackupRestoreAsync(caller, backupRec.SnapshotJson);
            using (var doc = JsonDocument.Parse(JsonSerializer.Serialize(verify)))
            {
                Assert.True(doc.RootElement.GetProperty("verified").GetBoolean());
                Assert.True(doc.RootElement.GetProperty("tableCount").GetInt32() > 0);
                Assert.True(doc.RootElement.GetProperty("rowCount").GetInt32() > 0);
            }

            var acctSvc = new GlAccountService(factory);
            var accounts = await acctSvc.ListAccountsAsync(caller, postingOnly: true);
            var ar = accounts.First(a => a.Code == "1200");
            var rev = accounts.First(a => a.Code == "4000");
            var exp = accounts.FirstOrDefault(a => a.Code.StartsWith("6")) ?? accounts.First(a => a.Code.StartsWith("5"));
            var today = new DateOnly(2026, 6, 1);

            var salesSvc = new SalesService(factory);
            var invSvc = new InventoryService(factory);
            var salesParity = new SalesParityService(factory, salesSvc, invSvc);
            await salesSvc.UpsertPostingGroupAsync(caller, new UpsertCustomerPostingGroupRequest("PAR", "Parity AR", ar.Id));
            var cust = await salesSvc.UpsertCustomerAsync(caller, new UpsertCustomerRequest("Parity Cust", "PAR", "CPAR"));
            var inv = await salesSvc.CreateDocumentAsync(caller, new CreateSalesDocumentRequest(
                SalesDocType.Invoice, cust.Id, today,
                [new SalesLineInput(SalesLineType.GlAccount, 2m, 250m, GlAccountId: rev.Id, Description: "Service")]));

            var stats = await salesParity.GetStatisticsAsync(caller, inv.Id);
            using (var doc = JsonDocument.Parse(JsonSerializer.Serialize(stats)))
            {
                Assert.Equal(500m, doc.RootElement.GetProperty("grossAmount").GetDecimal());
                Assert.Equal(500m, doc.RootElement.GetProperty("netAmount").GetDecimal());
                Assert.Equal(2m, doc.RootElement.GetProperty("totalQuantity").GetDecimal());
            }

            var preview = await salesParity.PreviewPostingAsync(caller, inv.Id);
            using (var doc = JsonDocument.Parse(JsonSerializer.Serialize(preview)))
            {
                Assert.Equal(500m, doc.RootElement.GetProperty("grossAmount").GetDecimal());
                Assert.Equal(2, doc.RootElement.GetProperty("previewLines").GetArrayLength());
            }

            var voucherSvc = new VoucherService(factory);
            var v = await voucherSvc.CreateDraftAsync(caller, new SaveVoucherRequest(
                null, today, today, "Report Audit Entry", "RPA-1", "GENJNL", null,
                [
                    new VoucherLineInput(exp.Id, "Expense", 200m),
                    new VoucherLineInput(rev.Id, "Revenue", -200m)
                ]));
            await voucherSvc.PostVoucherAsync(caller, v.Id);

            var reportingSvc = new ReportingService(factory);
            var reportingParity = new ReportingParityService(factory, reportingSvc, pgOpts);
            await reportingParity.UpsertDefinitionAsync(caller, new UpsertReportDefinitionRequest(
                "AUD_PNL", "Audit Mini P&L", "INCOME_STATEMENT",
                [new ReportRowSpec("10", "Revenue", "4", -1), new ReportRowSpec("20", "Expenses", "6", 1)]));

            var run = await reportingParity.RunDefinitionAsync(caller, "AUD_PNL", today.AddDays(-1), today.AddDays(1));
            Assert.Equal(200m, run.Rows.Single(r => r.RowNo == "10").Amount);
            Assert.Equal(200m, run.Rows.Single(r => r.RowNo == "20").Amount);

            var csv = await reportingParity.ExportRunCsvAsync(caller, "AUD_PNL", today.AddDays(-1), today.AddDays(1));
            Assert.Contains("RowNo,Label,AccountCodePrefix,Amount", csv);
            Assert.Contains("200.00", csv);
        }
        finally
        {
            await DropSchemaAsync(connStr, schema);
        }
    }

    [Fact]
    [Trait("Source", "TestAuditHardening")]
    [Trait("Severity", "Fail")]
    [Trait("Area", "UnitEngines")]
    public void Engines_TaxAllocationRemainder_NegativeBase_And_FaBoundarySkipReasons()
    {
        // Tax allocation legs must actually absorb rounding remainder on the last positive leg
        var vat = new TaxType
        {
            Code = "VAT-SPLIT",
            Kind = TaxKind.Vat,
            CalcType = TaxCalcType.Normal,
            RatePct = 10m,
            Allocations =
            [
                new TaxTypeAllocation { LineNo = 10, Direction = TaxDirection.Sales, AccountSource = TaxAccountSource.Fixed, AccountId = 1, Pct = 33.33m },
                new TaxTypeAllocation { LineNo = 20, Direction = TaxDirection.Sales, AccountSource = TaxAccountSource.Fixed, AccountId = 2, Pct = 33.33m },
                new TaxTypeAllocation { LineNo = 30, Direction = TaxDirection.Sales, AccountSource = TaxAccountSource.Fixed, AccountId = 3, Pct = 33.34m },
            ]
        };

        var res = TaxEngine.Calculate(100.10m, pricesIncludeTax: false, TaxDirection.Sales, [(vat, false)]);
        Assert.Equal(10.01m, res.TotalTaxAmount);
        var legs = res.Taxes[0].Legs;
        Assert.Equal(3.34m, legs[0].Amount);
        Assert.Equal(3.34m, legs[1].Amount);
        Assert.Equal(3.33m, legs[2].Amount);
        Assert.Equal(10.01m, legs.Sum(l => l.Amount));

        // Zero base & negative base (credit memo) symmetry
        var zero = TaxEngine.Calculate(0m, pricesIncludeTax: false, TaxDirection.Sales, [(vat, false)]);
        Assert.Equal(0m, zero.TotalTaxAmount);
        Assert.All(zero.Taxes[0].Legs, l => Assert.Equal(0m, l.Amount));

        var neg = TaxEngine.Calculate(-100.10m, pricesIncludeTax: false, TaxDirection.Sales, [(vat, false)]);
        Assert.Equal(-10.01m, neg.TotalTaxAmount);
        Assert.Equal(-10.01m, neg.Taxes[0].Legs.Sum(l => l.Amount));

        // FA boundary skip reasons: salvage >= cost & AlreadyDepreciatedInPeriod
        var asset = new FixedAsset { Id = 1, AssetNo = "FA-AUD", Description = "Boundary", Status = FaStatus.Active };
        var setup = new FaDepreciationBookSetup
        {
            BookCode = "COMPANY", Method = DepreciationMethod.StraightLine, UsefulLifeMonths = 12,
            SalvageValue = 100m, DeprStartingDate = new DateOnly(2026, 3, 1), LastDepreciationDate = new DateOnly(2026, 3, 31)
        };
        var values = new FaBookValues(1000m, 0m, 0m, 0m, 1000m);

        Assert.Equal(DeprSkipReason.FullyDepreciated, FaDepreciationEngine.CalculateForPeriod(asset, setup, new FaBookValues(50m, 0m, 0m, 0m, 50m), new DateOnly(2026, 4, 30)).SkipReason);
        Assert.Equal(DeprSkipReason.AlreadyDepreciatedInPeriod, FaDepreciationEngine.CalculateForPeriod(asset, setup, values, new DateOnly(2026, 3, 31)).SkipReason);
        Assert.Equal(DeprSkipReason.AlreadyDepreciatedInPeriod, FaDepreciationEngine.CalculateForPeriod(asset, setup, values, new DateOnly(2026, 3, 15)).SkipReason);
    }
}
