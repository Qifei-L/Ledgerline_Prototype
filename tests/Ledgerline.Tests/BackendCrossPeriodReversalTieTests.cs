using Ledgerline.Core.Persistence;
using Ledgerline.Core.Primitives;
using Ledgerline.Core.Security;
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
using Npgsql;
using Xunit;
using Xunit.Abstractions;

namespace Ledgerline.Tests;

/// <summary>
/// Contract-first xUnit integration tests enforcing append-only cross-period reversal invariants
/// across G/L control accounts, AR/AP subledgers, Bank reconciliation, VAT Returns, and Executive KPIs.
/// </summary>
[Collection("Postgres")]
public sealed class BackendCrossPeriodReversalTieTests
{
    private readonly ITestOutputHelper _output;

    static BackendCrossPeriodReversalTieTests() => System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(typeof(Ledgerline.Modules.ModuleRegistration).TypeHandle);

    public BackendCrossPeriodReversalTieTests(ITestOutputHelper output) => _output = output;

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
        var schema = $"book_xpr_{Guid.NewGuid():N}"[..24];
        var factory = new PostgresBookContextFactory(
            new PersistenceOptions { ConnectionString = connStr },
            [new IamDbConfig(), new IamApiKeyDbConfig(), new GatewayManagementDbConfig()],
            [
                new FoundationDbConfig(),
                new RustSetupParityDbConfig(),
                new GlDbConfig(),
                new GlAnalysisDbConfig(),
                new BankDbConfig(),
                new JournalsDbConfig(),
                new TaxDbConfig(),
                new InventoryDbConfig(),
                new AssetsDbConfig(),
                new SalesDbConfig(),
                new PurchasesDbConfig()
            ],
            [new GlImmutabilityInitializer()]);

        await factory.EnsureManagementSchemaAsync();
        await factory.EnsureBookSchemaAsync(schema);

        var seedCtx = new BookSeedContext("xprtest", schema, "Cross-Period Reversal Co", "USD", 0.01m, "KH", "", "", "", "xpr@ledgerline.local");
        await factory.WriteBookAsync(schema, lockBook: true, async db =>
        {
            await new FoundationBookSeeder().SeedAsync(db, seedCtx);
            await new RustSetupBookSeeder().SeedAsync(db, seedCtx);
            await new GlBookSeeder().SeedAsync(db, seedCtx);
            return true;
        });

        var caller = new CallerContext(1, "xpr@ledgerline.local", "XPR Tester", 1, "xprtest", schema, "Cross-Period Reversal Co", "USD", true, "ADMIN", false);
        var acctSvc = new GlAccountService(factory);
        await acctSvc.SeedStandardCoaAsync(caller);

        var fnd = new FoundationService(factory);
        foreach (var (code, prefix) in new[]
        {
            ("CUST", "CUST-"), ("VEND", "VEND-"),
            ("S-ORD", "SO-"), ("S-SHP", "SHP-"), ("S-INV", "SI-"), ("S-CM", "SCM-"), ("S-RCPT", "SR-"),
            ("P-ORD", "PO-"), ("P-RCP", "PR-"), ("P-INV", "PI-"), ("P-CM", "PCM-"), ("P-PMT", "PP-"),
            ("BANK", "BK-")
        })
        {
            await fnd.UpsertNoSeriesAsync(caller, new SaveNoSeriesRequest(
                code, $"Series {code}", prefix, 4, 1, ManualAllowed: true, DefaultNos: true, Active: true));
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
    [Trait("Severity", "Fail")]
    [Trait("Area", "BackendCrossPeriodReversalTie")]
    [Trait("Source", "AccountingAudit")]
    [Trait("Priority", "P0")]
    public async Task Ar_CrossPeriodReversal_PreservesJan31Cutoff_And_AppendsReversingSubledgerEntry()
    {
        var (factory, schema, caller, connStr) = await CreateIsolatedBookAsync();
        try
        {
            await using var _ = factory;
            var acctSvc = new GlAccountService(factory);
            var salesSvc = new SalesService(factory);
            var glReportSvc = new GlReportService(factory);
            var reportingSvc = new ReportingService(factory);

            var arControl = await acctSvc.CreateAccountAsync(caller, new CreateGlAccountRequest(
                Code: "1290", Name: "AR Control XPR", Category: AccountCategory.Assets,
                IncomeBalance: IncomeBalance.BalanceSheet, AccountType: AccountType.Posting, DirectPosting: false));
            var revenue = await acctSvc.CreateAccountAsync(caller, new CreateGlAccountRequest(
                Code: "4190", Name: "Sales Revenue XPR", Category: AccountCategory.Income,
                IncomeBalance: IncomeBalance.IncomeStatement, AccountType: AccountType.Posting, DirectPosting: true));

            var pg = await salesSvc.UpsertPostingGroupAsync(caller, new UpsertCustomerPostingGroupRequest(
                Code: "DOMESTIC", Description: "Domestic Customers",
                ReceivablesAccountId: arControl.Id, SalesRevenueAccountId: revenue.Id));
            var cust = await salesSvc.UpsertCustomerAsync(caller, new UpsertCustomerRequest(
                Name: "Jan31 Customer Ltd.", PostingGroupCode: pg.Code, CustomerNo: "CUST-XPR-1", PaymentTermsDays: 30));

            var jan31 = new DateOnly(2026, 1, 31);
            var feb05 = new DateOnly(2026, 2, 5);

            var invDraft = await salesSvc.CreateDocumentAsync(caller, new CreateSalesDocumentRequest(
                DocumentType: SalesDocType.Invoice,
                CustomerId: cust.Id,
                PostingDate: jan31,
                Lines: [new SalesLineInput(SalesLineType.GlAccount, 1m, 1000m, GlAccountId: revenue.Id, Description: "Jan consulting")],
                Description: "January Invoice"));

            var posted = await salesSvc.PostDocumentAsync(caller, invDraft.Id);
            Assert.Equal(SalesDocStatus.Posted, posted.Status);
            Assert.Equal(1000m, posted.GrossAmount);

            var reversed = await salesSvc.ReverseDocumentAsync(caller, posted.Id, new ReverseSalesDocumentRequest(
                ReversalDate: feb05, ReasonCode: "CORRECTION", NegativeReversal: true));
            Assert.Equal(SalesDocStatus.Reversed, reversed.Status);
            Assert.NotNull(reversed.ReversalTransactionNo);

            var custEntries = await salesSvc.ListCustomerEntriesAsync(caller, customerId: cust.Id);
            Assert.Contains(custEntries, e =>
                e.PostingDate == feb05 &&
                e.Amount == -1000m &&
                e.TransactionNo == reversed.ReversalTransactionNo);

            // As of 2026-01-31 cutoff
            var glArJan31 = (await glReportSvc.ListEntriesAsync(caller, new GlEntryFilter(AccountId: arControl.Id, ToDate: jan31)))
                .Sum(e => e.Amount);
            var subArJan31 = custEntries.Where(e => e.PostingDate <= jan31).Sum(e => e.Amount);
            var agingJan31 = (await reportingSvc.GetArAgingAsync(caller, jan31)).Sum(r => r.Total);
            Assert.Equal(1000m, glArJan31);
            Assert.Equal(1000m, subArJan31);
            Assert.Equal(1000m, agingJan31);

            // As of 2026-02-05 cutoff
            var glArFeb05 = (await glReportSvc.ListEntriesAsync(caller, new GlEntryFilter(AccountId: arControl.Id, ToDate: feb05)))
                .Sum(e => e.Amount);
            var subArFeb05 = custEntries.Where(e => e.PostingDate <= feb05).Sum(e => e.Amount);
            var agingFeb05 = (await reportingSvc.GetArAgingAsync(caller, feb05)).Sum(r => r.Total);
            Assert.Equal(0m, glArFeb05);
            Assert.Equal(0m, subArFeb05);
            Assert.Equal(0m, agingFeb05);

            _output.WriteLine($"[AR XPR OK] Jan31 GL={glArJan31:N2}/Sub={subArJan31:N2}/Aging={agingJan31:N2}; Feb05 GL={glArFeb05:N2}/Sub={subArFeb05:N2}/Aging={agingFeb05:N2}");
        }
        finally
        {
            await DropSchemaAsync(connStr, schema);
        }
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Area", "BackendCrossPeriodReversalTie")]
    [Trait("Source", "AccountingAudit")]
    [Trait("Priority", "P0")]
    public async Task Ap_CrossPeriodReversal_PreservesJan31Cutoff_And_AppendsReversingSubledgerEntry()
    {
        var (factory, schema, caller, connStr) = await CreateIsolatedBookAsync();
        try
        {
            await using var _ = factory;
            var acctSvc = new GlAccountService(factory);
            var purchSvc = new PurchasesService(factory);
            var glReportSvc = new GlReportService(factory);
            var reportingSvc = new ReportingService(factory);

            var apControl = await acctSvc.CreateAccountAsync(caller, new CreateGlAccountRequest(
                Code: "2190", Name: "AP Control XPR", Category: AccountCategory.Liabilities,
                IncomeBalance: IncomeBalance.BalanceSheet, AccountType: AccountType.Posting, DirectPosting: false));
            var expense = await acctSvc.CreateAccountAsync(caller, new CreateGlAccountRequest(
                Code: "6190", Name: "Operating Expense XPR", Category: AccountCategory.Expense,
                IncomeBalance: IncomeBalance.IncomeStatement, AccountType: AccountType.Posting, DirectPosting: true));

            var pg = await purchSvc.UpsertPostingGroupAsync(caller, new UpsertVendorPostingGroupRequest(
                Code: "DOMESTIC", Description: "Domestic Vendors",
                PayablesAccountId: apControl.Id, DefaultExpenseAccountId: expense.Id));
            var vend = await purchSvc.UpsertVendorAsync(caller, new UpsertVendorRequest(
                Name: "Jan31 Vendor Ltd.", PostingGroupCode: pg.Code, VendorNo: "VEND-XPR-1", PaymentTermsDays: 30));

            var jan31 = new DateOnly(2026, 1, 31);
            var feb05 = new DateOnly(2026, 2, 5);

            var invDraft = await purchSvc.CreateDocumentAsync(caller, new CreatePurchaseDocumentRequest(
                DocumentType: PurchaseDocType.Invoice,
                VendorId: vend.Id,
                PostingDate: jan31,
                Lines: [new PurchaseLineInput(PurchaseLineType.GlAccount, 1m, 800m, GlAccountId: expense.Id, Description: "Jan supplies")],
                Description: "January Purchase Invoice",
                VendorInvoiceNo: "VINV-XPR-800"));

            var posted = await purchSvc.PostDocumentAsync(caller, invDraft.Id);
            Assert.Equal(PurchaseDocStatus.Posted, posted.Status);
            Assert.Equal(800m, posted.GrossAmount);

            var reversed = await purchSvc.ReverseDocumentAsync(caller, posted.Id, new ReversePurchaseDocumentRequest(
                ReversalDate: feb05, ReasonCode: "CORRECTION", NegativeReversal: true));
            Assert.Equal(PurchaseDocStatus.Reversed, reversed.Status);
            Assert.NotNull(reversed.ReversalTransactionNo);

            var vendEntries = await purchSvc.ListVendorEntriesAsync(caller, vendorId: vend.Id);
            Assert.Contains(vendEntries, e =>
                e.PostingDate == feb05 &&
                e.Amount == 800m &&
                e.TransactionNo == reversed.ReversalTransactionNo);

            // As of 2026-01-31 cutoff
            var glApJan31 = (await glReportSvc.ListEntriesAsync(caller, new GlEntryFilter(AccountId: apControl.Id, ToDate: jan31)))
                .Sum(e => e.Amount);
            var subApJan31 = vendEntries.Where(e => e.PostingDate <= jan31).Sum(e => e.Amount);
            var agingJan31 = (await reportingSvc.GetApAgingAsync(caller, jan31)).Sum(r => r.Total);
            Assert.Equal(-800m, glApJan31);
            Assert.Equal(-800m, subApJan31);
            Assert.Equal(800m, agingJan31);

            // As of 2026-02-05 cutoff
            var glApFeb05 = (await glReportSvc.ListEntriesAsync(caller, new GlEntryFilter(AccountId: apControl.Id, ToDate: feb05)))
                .Sum(e => e.Amount);
            var subApFeb05 = vendEntries.Where(e => e.PostingDate <= feb05).Sum(e => e.Amount);
            var agingFeb05 = (await reportingSvc.GetApAgingAsync(caller, feb05)).Sum(r => r.Total);
            Assert.Equal(0m, glApFeb05);
            Assert.Equal(0m, subApFeb05);
            Assert.Equal(0m, agingFeb05);

            _output.WriteLine($"[AP XPR OK] Jan31 GL={glApJan31:N2}/Sub={subApJan31:N2}/Aging={agingJan31:N2}; Feb05 GL={glApFeb05:N2}/Sub={subApFeb05:N2}/Aging={agingFeb05:N2}");
        }
        finally
        {
            await DropSchemaAsync(connStr, schema);
        }
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Area", "BackendCrossPeriodReversalTie")]
    [Trait("Source", "AccountingAudit")]
    [Trait("Priority", "P0")]
    public async Task Bank_CrossPeriodReversal_KeepsBankGlReconciliationInBalance_AtBothCutoffs()
    {
        var (factory, schema, caller, connStr) = await CreateIsolatedBookAsync();
        try
        {
            await using var _ = factory;
            var acctSvc = new GlAccountService(factory);
            var bankSvc = new BankService(factory);

            var revenue = await acctSvc.CreateAccountAsync(caller, new CreateGlAccountRequest(
                Code: "4195", Name: "Bank Receipt Revenue XPR", Category: AccountCategory.Income,
                IncomeBalance: IncomeBalance.IncomeStatement, AccountType: AccountType.Posting, DirectPosting: true));

            var bank = (await bankSvc.QuickCreateBankAccountAsync(caller, new QuickCreateBankAccountRequest(
                Code: "BNK-XPR", Name: "XPR Operating Bank", AccountingMode: BankGlAccountingMode.OneToOne))).BankAccount;

            var jan31 = new DateOnly(2026, 1, 31);
            var feb05 = new DateOnly(2026, 2, 5);

            // Offset line amount is signed G/L offset (-1200 credit revenue -> +1200 debit bank)
            var docDraft = await bankSvc.CreateDocumentAsync(caller, new CreateBankDocumentRequest(
                BankAccountId: bank.Id,
                DocumentType: BankDocumentType.Receipt,
                PostingDate: jan31,
                Lines: [new BankDocumentLineInput(revenue.Id, -1200m, "Jan bank receipt")],
                Description: "January Receipt"));

            var posted = await bankSvc.PostDocumentAsync(caller, docDraft.Id);
            Assert.Equal(BankDocStatus.Posted, posted.Status);
            Assert.Equal(1200m, posted.TotalBankAmount);

            var reversed = await bankSvc.ReverseDocumentAsync(caller, posted.Id, new ReverseBankTransactionRequest(
                ReversalDate: feb05, ReasonCode: "CORRECTION", NegativeReversal: true));
            Assert.Equal(BankDocStatus.Reversed, reversed.Status);
            Assert.NotNull(reversed.ReversalTransactionNo);

            var bankEntries = await bankSvc.ListEntriesAsync(caller, bankAccountId: bank.Id, includeReversed: true);
            Assert.Contains(bankEntries, e =>
                e.PostingDate == feb05 &&
                e.Amount == -1200m &&
                e.TransactionNo == reversed.ReversalTransactionNo);

            var reconJan31 = await bankSvc.GetGlReconciliationAsync(caller, jan31);
            Assert.True(reconJan31.InBalance);
            Assert.Equal(0m, reconJan31.TotalVariance);
            Assert.Equal(1200m, reconJan31.TotalSubledgerBalance);
            Assert.Equal(1200m, reconJan31.TotalGlBalance);

            var reconFeb05 = await bankSvc.GetGlReconciliationAsync(caller, feb05);
            Assert.True(reconFeb05.InBalance);
            Assert.Equal(0m, reconFeb05.TotalVariance);
            Assert.Equal(0m, reconFeb05.TotalSubledgerBalance);
            Assert.Equal(0m, reconFeb05.TotalGlBalance);

            _output.WriteLine($"[BANK XPR OK] Jan31 Sub={reconJan31.TotalSubledgerBalance:N2}/GL={reconJan31.TotalGlBalance:N2}; Feb05 Sub={reconFeb05.TotalSubledgerBalance:N2}/GL={reconFeb05.TotalGlBalance:N2}");
        }
        finally
        {
            await DropSchemaAsync(connStr, schema);
        }
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Area", "BackendCrossPeriodReversalTie")]
    [Trait("Source", "AccountingAudit")]
    [Trait("Priority", "P0")]
    public async Task VatAndExecutiveKpi_CrossPeriodReversal_PreservesHistoricalTaxReturnAndKpis()
    {
        var (factory, schema, caller, connStr) = await CreateIsolatedBookAsync();
        try
        {
            await using var _ = factory;
            var acctSvc = new GlAccountService(factory);
            var taxSvc = new TaxService(factory);
            var salesSvc = new SalesService(factory);
            var reportingSvc = new ReportingService(factory);
            var extReportingSvc = new ExtendedSqlReportingService(factory);

            var arControl = await acctSvc.CreateAccountAsync(caller, new CreateGlAccountRequest(
                Code: "1292", Name: "AR Control VAT XPR", Category: AccountCategory.Assets,
                IncomeBalance: IncomeBalance.BalanceSheet, AccountType: AccountType.Posting, DirectPosting: false));
            var revenue = await acctSvc.CreateAccountAsync(caller, new CreateGlAccountRequest(
                Code: "4192", Name: "Taxable Sales Revenue XPR", Category: AccountCategory.Income,
                IncomeBalance: IncomeBalance.IncomeStatement, AccountType: AccountType.Posting, DirectPosting: true));
            var vatOutput = await acctSvc.CreateAccountAsync(caller, new CreateGlAccountRequest(
                Code: "2152", Name: "Output VAT Payable XPR", Category: AccountCategory.Liabilities,
                IncomeBalance: IncomeBalance.BalanceSheet, AccountType: AccountType.Posting, DirectPosting: false));

            var busGrp = await taxSvc.UpsertBusGroupAsync(caller, new UpsertTaxGroupRequest("DOMESTIC", "Domestic Taxable"));
            var prodGrp = await taxSvc.UpsertProdGroupAsync(caller, new UpsertTaxGroupRequest("STD10", "Standard VAT 10%"));
            var taxType = await taxSvc.UpsertTaxTypeAsync(caller, new UpsertTaxTypeRequest(
                Code: "VAT10",
                Description: "VAT 10%",
                Kind: TaxKind.Vat,
                RatePct: 10m,
                CalcType: TaxCalcType.Normal,
                Unrealized: false,
                InRegister: true,
                Allocations: [new TaxAllocationInput(TaxDirection.Sales, 100m, TaxAccountSource.Fixed, AccountId: vatOutput.Id)]));

            await taxSvc.UpsertPostingSetupAsync(caller, new UpsertVatPostingSetupRequest(
                BusCode: busGrp.Code,
                ProdCode: prodGrp.Code,
                Description: "Domestic Standard 10% VAT",
                Taxes: [new VatPostingSetupTaxInput(taxType.Code)]));

            var pg = await salesSvc.UpsertPostingGroupAsync(caller, new UpsertCustomerPostingGroupRequest(
                Code: "DOMVAT", Description: "Domestic VAT Customers",
                ReceivablesAccountId: arControl.Id, SalesRevenueAccountId: revenue.Id));
            var cust = await salesSvc.UpsertCustomerAsync(caller, new UpsertCustomerRequest(
                Name: "VAT Customer Co.",
                PostingGroupCode: pg.Code,
                CustomerNo: "CUST-VAT-1",
                VatBusGroupCode: busGrp.Code,
                PaymentTermsDays: 30));

            var jan31 = new DateOnly(2026, 1, 31);
            var feb05 = new DateOnly(2026, 2, 5);

            var invDraft = await salesSvc.CreateDocumentAsync(caller, new CreateSalesDocumentRequest(
                DocumentType: SalesDocType.Invoice,
                CustomerId: cust.Id,
                PostingDate: jan31,
                Lines: [new SalesLineInput(
                    SalesLineType.GlAccount, 1m, 1000m,
                    GlAccountId: revenue.Id,
                    Description: "Taxable Consulting",
                    VatProdGroupCode: prodGrp.Code)],
                PricesIncludeTax: false,
                Description: "Jan Taxable Invoice"));

            var posted = await salesSvc.PostDocumentAsync(caller, invDraft.Id);
            Assert.Equal(SalesDocStatus.Posted, posted.Status);
            Assert.Equal(1100m, posted.GrossAmount);

            var reversed = await salesSvc.ReverseDocumentAsync(caller, posted.Id, new ReverseSalesDocumentRequest(
                ReversalDate: feb05, ReasonCode: "CORRECTION", NegativeReversal: true));
            Assert.Equal(SalesDocStatus.Reversed, reversed.Status);
            Assert.NotNull(reversed.ReversalTransactionNo);

            // VAT Return period assertions (append-only cross-period tie)
            var vatJan = await reportingSvc.GetVatReturnReportAsync(caller, new DateOnly(2026, 1, 1), new DateOnly(2026, 1, 31));
            var vatFeb = await reportingSvc.GetVatReturnReportAsync(caller, new DateOnly(2026, 2, 1), new DateOnly(2026, 2, 28));
            var vatJanFeb = await reportingSvc.GetVatReturnReportAsync(caller, new DateOnly(2026, 1, 1), new DateOnly(2026, 2, 28));
            Assert.Equal(100m, vatJan.TotalOutputVat);
            Assert.Equal(-100m, vatFeb.TotalOutputVat);
            Assert.Equal(0m, vatJanFeb.TotalOutputVat);

            // Executive KPI cutoff assertions
            var kpiJan31 = await extReportingSvc.GetExecutiveKpisAsync(caller, jan31);
            Assert.Equal(1000m, kpiJan31.YtdRevenue);
            Assert.Equal(1100m, kpiJan31.AccountsReceivable);

            var kpiFeb05 = await extReportingSvc.GetExecutiveKpisAsync(caller, feb05);
            Assert.Equal(0m, kpiFeb05.YtdRevenue);
            Assert.Equal(0m, kpiFeb05.AccountsReceivable);

            _output.WriteLine($"[VAT/KPI XPR OK] VAT Jan={vatJan.TotalOutputVat:N2}, Feb={vatFeb.TotalOutputVat:N2}, Net={vatJanFeb.TotalOutputVat:N2}; KPI Jan31 Rev={kpiJan31.YtdRevenue:N2}/AR={kpiJan31.AccountsReceivable:N2}");
        }
        finally
        {
            await DropSchemaAsync(connStr, schema);
        }
    }
}
