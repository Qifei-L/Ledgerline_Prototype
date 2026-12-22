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
using Npgsql;
using Xunit;
using Xunit.Abstractions;

namespace Ledgerline.Tests;

/// <summary>
/// Permanent Seed Data Contract &amp; Operational Coverage Suite.
/// Ensures that rich, realistic operational seed data — created exclusively through real domain
/// posting services (zero raw SQL shortcuts) — populates ALL 14 Tier-1 SQL datasets, ALL 6 core
/// financial master cards, foreign currencies/FX rates, VAT &amp; WHT registers, and maintains a
/// strictly balanced Trial Balance.
/// </summary>
[Collection("Postgres")]
public sealed class SeedDataCoverageContractTests
{
    private readonly ITestOutputHelper _output;

    public SeedDataCoverageContractTests(ITestOutputHelper output) => _output = output;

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

    public static async Task<(PostgresBookContextFactory Factory, string Schema, CallerContext Caller, string ConnStr)> CreateAndSeedFullBookAsync()
    {
        var connStr = ResolveConnStr();
        var schema = $"book_seed_{Guid.NewGuid():N}"[..24];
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

        var seedCtx = new BookSeedContext("seedtest", schema, "Angkor Heritage Trading Co., Ltd.", "USD", 0.01m, "KH", "", "", "", "seed@ledgerline.local");
        await factory.WriteBookAsync(schema, lockBook: true, async db =>
        {
            await new FoundationBookSeeder().SeedAsync(db, seedCtx);
            await new RustSetupBookSeeder().SeedAsync(db, seedCtx);
            await new GlBookSeeder().SeedAsync(db, seedCtx);
            return true;
        });

        var caller = new CallerContext(1, "seed@ledgerline.local", "Seed Verifier", 1, "seedtest", schema, "Angkor Heritage Trading Co., Ltd.", "USD", true, "ADMIN", false);

        // 1. Standard COA + Posting Groups + NoSeries
        var acctSvc = new GlAccountService(factory);
        await acctSvc.SeedStandardCoaAsync(caller);

        var pgBoot = new PostingGroupBootstrapService(factory);
        await pgBoot.BootstrapDefaultsAsync(caller);

        var fnd = new FoundationService(factory);
        foreach (var (code, prefix) in new[]
        {
            ("CUST", "CUST-"), ("VEND", "VEND-"), ("ITEM", "ITEM-"), ("FA", "FA-"),
            ("S-QT", "SQ-"), ("S-ORD", "SO-"), ("S-SHP", "SHP-"), ("S-INV", "SI-"), ("S-CM", "SCM-"), ("S-RCPT", "SR-"),
            ("P-QT", "PQ-"), ("P-ORD", "PO-"), ("P-RCP", "PR-"), ("P-INV", "PI-"), ("P-CM", "PCM-"), ("P-PMT", "PP-"),
            ("BANK", "BNK-"), ("JV", "JV-")
        })
        {
            await fnd.UpsertNoSeriesAsync(caller, new SaveNoSeriesRequest(
                code, $"Series {code}", prefix, 4, 1, ManualAllowed: true, DefaultNos: true, Active: true));
        }

        var accounts = await acctSvc.ListAccountsAsync(caller, postingOnly: true);
        GlAccount PickAcct(string preferredPrefix, AccountCategory fallbackCat) =>
            accounts.FirstOrDefault(a => a.Code.StartsWith(preferredPrefix, StringComparison.Ordinal))
            ?? accounts.First(a => a.Category == fallbackCat);

        var cashAcct = PickAcct("1000", AccountCategory.Assets);
        var bankGlAcct = PickAcct("1010", AccountCategory.Assets);
        var arAcct = PickAcct("1100", AccountCategory.Assets);
        var invAcct = PickAcct("1200", AccountCategory.Assets);
        var apAcct = PickAcct("2000", AccountCategory.Liabilities);
        var vatOutAcct = PickAcct("2100", AccountCategory.Liabilities);
        var whtPayAcct = PickAcct("2110", AccountCategory.Liabilities);
        var equityAcct = PickAcct("3000", AccountCategory.Equity);
        var revAcct = PickAcct("4000", AccountCategory.Income);
        var cogsAcct = PickAcct("5000", AccountCategory.Expense);
        var expAcct = PickAcct("6000", AccountCategory.Expense);

        // 2. Foreign Currencies & Exchange Rates
        var fxSvc = new CurrencyService(factory);
        await fxSvc.UpsertCurrencyAsync(caller, new SaveCurrencyRequest("KHR", "Cambodian Riel", "៛", 1m, 0.01m));
        await fxSvc.UpsertCurrencyAsync(caller, new SaveCurrencyRequest("EUR", "Euro", "€", 0.01m, 0.0001m));
        await fxSvc.UpsertExchangeRateAsync(caller, new SaveExchangeRateRequest("KHR", new DateOnly(2026, 1, 1), 4050m, 1m));
        await fxSvc.UpsertExchangeRateAsync(caller, new SaveExchangeRateRequest("EUR", new DateOnly(2026, 1, 1), 0.92m, 1m));

        // 3. Tax Engine (VAT 10% + WHT 15%)
        var taxSvc = new TaxService(factory);
        await taxSvc.UpsertBusGroupAsync(caller, new UpsertTaxGroupRequest("DOMESTIC", "Domestic Counterparties"));
        await taxSvc.UpsertProdGroupAsync(caller, new UpsertTaxGroupRequest("VAT10", "Standard VAT 10%"));
        await taxSvc.UpsertProdGroupAsync(caller, new UpsertTaxGroupRequest("WHT15", "Service WHT 15%"));

        await taxSvc.UpsertTaxTypeAsync(caller, new UpsertTaxTypeRequest(
            "VAT10", "Standard VAT 10%", TaxKind.Vat, 10m, TaxCalcType.Normal,
            Allocations:
            [
                new TaxAllocationInput(TaxDirection.Sales, 100m, TaxAccountSource.Fixed, vatOutAcct.Id),
                new TaxAllocationInput(TaxDirection.Purchase, 100m, TaxAccountSource.Fixed, vatOutAcct.Id)
            ]));
        await taxSvc.UpsertTaxTypeAsync(caller, new UpsertTaxTypeRequest(
            "WHT15", "Withholding Tax 15%", TaxKind.Wht, 15m, TaxCalcType.Normal,
            Allocations:
            [
                new TaxAllocationInput(TaxDirection.Purchase, 100m, TaxAccountSource.Fixed, whtPayAcct.Id),
                new TaxAllocationInput(TaxDirection.Sales, 100m, TaxAccountSource.Fixed, whtPayAcct.Id)
            ]));

        await taxSvc.UpsertPostingSetupAsync(caller, new UpsertVatPostingSetupRequest(
            "DOMESTIC", "VAT10", "Domestic Standard VAT 10%", Taxes: [new VatPostingSetupTaxInput("VAT10")]));
        await taxSvc.UpsertPostingSetupAsync(caller, new UpsertVatPostingSetupRequest(
            "DOMESTIC", "WHT15", "Domestic Service WHT 15%", Taxes: [new VatPostingSetupTaxInput("WHT15")]));

        // 4. Master Data Cards (Customer, Vendor, Bank, Inventory Item, Fixed Asset)
        var salesSvc = new SalesService(factory);
        var custPg = await salesSvc.UpsertPostingGroupAsync(caller, new UpsertCustomerPostingGroupRequest(
            "DOMESTIC", "Domestic Customers", arAcct.Id, revAcct.Id));
        var cust = await salesSvc.UpsertCustomerAsync(caller, new UpsertCustomerRequest(
            Name: "Mekong Retail Group Co., Ltd.", PostingGroupCode: custPg.Code, CustomerNo: "CUST-001",
            VatBusGroupCode: "DOMESTIC", PaymentTermsDays: 30));

        var purchSvc = new PurchasesService(factory);
        var vendPg = await purchSvc.UpsertPostingGroupAsync(caller, new UpsertVendorPostingGroupRequest(
            "DOMESTIC", "Domestic Vendors", apAcct.Id, expAcct.Id));
        var vend = await purchSvc.UpsertVendorAsync(caller, new UpsertVendorRequest(
            Name: "Phnom Penh Logistics Co., Ltd.", PostingGroupCode: vendPg.Code, VendorNo: "VEND-001",
            VatBusGroupCode: "DOMESTIC", PaymentTermsDays: 30));

        var bankSvc = new BankService(factory);
        await bankSvc.UpsertPostingGroupAsync(caller, new UpsertBankPostingGroupRequest("DOMESTIC", "Domestic Banks", bankGlAcct.Id));
        var bank = await bankSvc.UpsertBankAccountAsync(caller, new UpsertBankAccountRequest(
            Code: "ABA-USD", Name: "ABA Bank Operating (USD)", PostingGroupCode: "DOMESTIC", CurrencyCode: "USD"));

        var invSvc = new InventoryService(factory);
        await invSvc.UpsertLocationAsync(caller, new UpsertLocationRequest("MAIN", "Phnom Penh Main Warehouse"));
        await invSvc.UpsertPostingGroupAsync(caller, new UpsertInvPostingGroupRequest("DEFAULT", "Default Inventory"));
        await invSvc.UpsertPostingSetupAsync(caller, new UpsertInvPostingSetupRequest(
            "MAIN", "DEFAULT", InventoryAccountId: invAcct.Id, CogsAccountId: cogsAcct.Id, AdjustmentAccountId: expAcct.Id));
        var item = await invSvc.UpsertItemAsync(caller, new UpsertItemRequest(
            ItemNo: "ITEM-001", Description: "Commercial Inverter AC Unit", Type: ItemType.Inventory,
            CostingMethod: CostingMethod.Fifo, BaseUnitOfMeasure: "PCS", InventoryPostingGroupCode: "DEFAULT",
            VatProdGroupCode: "VAT10", StandardCost: 450m, UnitPrice: 750m));

        var faSvc = new AssetsService(factory);
        var faBooks = await faSvc.ListBooksAsync(caller);
        var bookCode = faBooks.FirstOrDefault()?.Code ?? "COMPANY";
        if (faBooks.Count == 0)
            await faSvc.UpsertBookAsync(caller, new UpsertDepreciationBookRequest(bookCode, "Company Book", true));
        var faClasses = await faSvc.ListClassesAsync(caller);
        var faClassCode = faClasses.FirstOrDefault()?.Code ?? "IT";
        var faSubclasses = await faSvc.ListSubclassesAsync(caller);
        var faSubCode = faSubclasses.FirstOrDefault()?.Code ?? "SERVER";
        if (faClasses.Count == 0)
            await faSvc.UpsertClassAsync(caller, new UpsertFaClassRequest(faClassCode, "IT Equipment"));
        if (faSubclasses.Count == 0)
        {
            var faPgs = await faSvc.ListPostingGroupsAsync(caller);
            var faPgCode = faPgs.FirstOrDefault()?.Code ?? "IT";
            if (faPgs.Count == 0)
                await faSvc.UpsertPostingGroupAsync(caller, new UpsertFaPostingGroupRequest(faPgCode, "IT Assets", invAcct.Id, apAcct.Id, expAcct.Id));
            await faSvc.UpsertSubclassAsync(caller, new UpsertFaSubclassRequest(faSubCode, "Servers", faClassCode, faPgCode, 60));
        }
        var asset = await faSvc.CreateAssetAsync(caller, new CreateFixedAssetRequest(
            Description: "Dell PowerEdge HQ Server Rack", FaClassCode: faClassCode, FaSubclassCode: faSubCode,
            AssetNo: "FA-0001", BookCode: bookCode, UsefulLifeMonths: 60, DeprStartingDate: new DateOnly(2026, 1, 1)));

        // 5. Real Transactional Documents & Postings across ALL modules
        var d0 = new DateOnly(2026, 2, 10);

        // 5a. Opening Capital Journal Voucher (Posted + Draft) -> gl_entries, gl_registers, journal_vouchers
        var voucherSvc = new VoucherService(factory);
        var jvPosted = await voucherSvc.CreateDraftAsync(caller, new SaveVoucherRequest(
            VoucherNo: "JV-SEED-001", PostingDate: d0, DocumentDate: d0, Description: "Initial Share Capital Deposit",
            ExternalDocumentNo: "CAP-001", SourceCode: "GENJNL", ReasonCode: null,
            Lines:
            [
                new VoucherLineInput(cashAcct.Id, "Cash injection", 50000m),
                new VoucherLineInput(equityAcct.Id, "Paid-in capital", -50000m)
            ]));
        await voucherSvc.PostVoucherAsync(caller, jvPosted.Id);

        await voucherSvc.CreateDraftAsync(caller, new SaveVoucherRequest(
            VoucherNo: "JV-SEED-DRAFT", PostingDate: d0.AddDays(1), DocumentDate: d0.AddDays(1), Description: "Accrual Draft",
            ExternalDocumentNo: null, SourceCode: "GENJNL", ReasonCode: null,
            Lines:
            [
                new VoucherLineInput(expAcct.Id, "Utility accrual", 250m),
                new VoucherLineInput(apAcct.Id, "Accrued utilities", -250m)
            ]));

        // 5b. Sales Quote (Draft) + Sales Invoice (Posted with VAT10) -> sales_documents, ar_ledger, vat_entries
        await salesSvc.CreateDocumentAsync(caller, new CreateSalesDocumentRequest(
            DocumentType: SalesDocType.Quote, CustomerId: cust.Id, PostingDate: d0.AddDays(1),
            Lines: [new SalesLineInput(SalesLineType.GlAccount, 1m, 1200m, GlAccountId: revAcct.Id, Description: "Q1 Service Quote", VatProdGroupCode: "VAT10")],
            Description: "Seed Sales Quote"));

        var sInv = await salesSvc.CreateDocumentAsync(caller, new CreateSalesDocumentRequest(
            DocumentType: SalesDocType.Invoice, CustomerId: cust.Id, PostingDate: d0.AddDays(2),
            Lines: [new SalesLineInput(SalesLineType.GlAccount, 2m, 1000m, GlAccountId: revAcct.Id, Description: "Enterprise License", VatProdGroupCode: "VAT10")],
            Description: "Seed Sales Invoice with 10% VAT"));
        await salesSvc.PostDocumentAsync(caller, sInv.Id);

        // 5c. Purchase Quote (Draft) + Purchase Bill (Posted with WHT15) -> purchase_documents, ap_ledger, wht_entries
        await purchSvc.CreateDocumentAsync(caller, new CreatePurchaseDocumentRequest(
            DocumentType: PurchaseDocType.Quote, VendorId: vend.Id, PostingDate: d0.AddDays(2),
            Lines: [new PurchaseLineInput(PurchaseLineType.GlAccount, 1m, 600m, GlAccountId: expAcct.Id, Description: "Freight Quote", VatProdGroupCode: "WHT15")],
            Description: "Seed Purchase Quote"));

        var pBill = await purchSvc.CreateDocumentAsync(caller, new CreatePurchaseDocumentRequest(
            DocumentType: PurchaseDocType.Invoice, VendorId: vend.Id, PostingDate: d0.AddDays(3),
            Lines: [new PurchaseLineInput(PurchaseLineType.GlAccount, 1m, 1000m, GlAccountId: expAcct.Id, Description: "Consulting Service with 15% WHT", VatProdGroupCode: "WHT15")],
            Description: "Seed Purchase Bill with 15% WHT", VendorInvoiceNo: "VINV-2026-01"));
        await purchSvc.PostDocumentAsync(caller, pBill.Id);

        // 5d. Bank Payment (Posted) + Bank Receipt (Draft) -> bank_documents, bank_ledger
        var bPay = await bankSvc.CreateDocumentAsync(caller, new CreateBankDocumentRequest(
            BankAccountId: bank.Id, DocumentType: BankDocumentType.Payment, PostingDate: d0.AddDays(4),
            Lines: [new BankDocumentLineInput(expAcct.Id, 320m, "Office internet & telecom")],
            Description: "Seed Bank Payment"));
        await bankSvc.PostDocumentAsync(caller, bPay.Id);

        await bankSvc.CreateDocumentAsync(caller, new CreateBankDocumentRequest(
            BankAccountId: bank.Id, DocumentType: BankDocumentType.Receipt, PostingDate: d0.AddDays(4),
            Lines: [new BankDocumentLineInput(revAcct.Id, -500m, "Advance deposit draft")],
            Description: "Seed Bank Receipt Draft"));

        // 5e. Inventory Positive Adjustment -> item_ledger, value_entries
        await invSvc.PostAdjustmentAsync(caller, new PostInventoryAdjustmentRequest(
            ItemId: item.Id, LocationCode: "MAIN", PostingDate: d0.AddDays(5),
            Quantity: 10m, UnitCost: 450m, DocumentNo: "INV-ADJ-001", Description: "Initial AC stock receipt"));

        // 5f. Fixed Asset Acquisition -> fa_ledger
        await faSvc.AcquireAsync(caller, new AcquireAssetRequest(
            FixedAssetId: asset.Id, BookCode: bookCode, PostingDate: d0.AddDays(5),
            Cost: 2400m, OffsetAccountId: cashAcct.Id, DocumentNo: "FA-ACQ-001", Description: "HQ Server Acquisition"));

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
    [Trait("Area", "SeedData")]
    public async Task Fail_SeedData_All14Tier1SqlDatasetsMustReturnPopulatedRows()
    {
        var (factory, schema, caller, connStr) = await CreateAndSeedFullBookAsync();
        try
        {
            await using var _ = factory;
            var reportingSvc = new ReportingService(factory);
            string[] requiredDatasets =
            [
                "gl_entries",
                "gl_registers",
                "ar_ledger",
                "ap_ledger",
                "bank_ledger",
                "item_ledger",
                "value_entries",
                "fa_ledger",
                "vat_entries",
                "wht_entries",
                "journal_vouchers",
                "sales_documents",
                "purchase_documents",
                "bank_documents"
            ];

            var emptyDatasets = new List<string>();
            foreach (var code in requiredDatasets)
            {
                var page = await reportingSvc.QueryDatasetAsync(caller, code, new DatasetQuery(Page: 1, PageSize: 20));
                _output.WriteLine($"  [SEED DATASET] {code,-20} -> Total={page.Total}, PageItems={page.Items.Count}");
                if (page.Total < 1 || page.Items.Count < 1)
                    emptyDatasets.Add($"{code} (Total={page.Total})");
            }

            Assert.True(emptyDatasets.Count == 0,
                $"Seed data coverage gap — {emptyDatasets.Count}/14 Tier-1 SQL datasets returned 0 rows:\n" + string.Join("\n", emptyDatasets));
        }
        finally
        {
            await DropSchemaAsync(connStr, schema);
        }
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Area", "SeedData")]
    public async Task Fail_SeedData_All6CoreMasterCardsAndCurrenciesMustExist()
    {
        var (factory, schema, caller, connStr) = await CreateAndSeedFullBookAsync();
        try
        {
            await using var _ = factory;
            var glAccts = await new GlAccountService(factory).ListAccountsAsync(caller);
            var custs = await new SalesService(factory).ListCustomersAsync(caller);
            var vends = await new PurchasesService(factory).ListVendorsAsync(caller);
            var banks = await new BankService(factory).ListBankAccountsAsync(caller);
            var items = await new InventoryService(factory).ListItemsAsync(caller);
            var assets = await new AssetsService(factory).ListAssetsAsync(caller);
            var fxSvc = new CurrencyService(factory);
            var currencies = await fxSvc.ListCurrenciesAsync(caller);
            var rates = await fxSvc.ListExchangeRatesAsync(caller);

            Assert.NotEmpty(glAccts);
            Assert.NotEmpty(custs);
            Assert.NotEmpty(vends);
            Assert.NotEmpty(banks);
            Assert.NotEmpty(items);
            Assert.NotEmpty(assets);
            Assert.True(currencies.Count >= 2, $"Expected >= 2 foreign currencies, got {currencies.Count}");
            Assert.True(rates.Count >= 2, $"Expected >= 2 exchange rates, got {rates.Count}");

            _output.WriteLine($"[SEED MASTERS OK] COA={glAccts.Count}, Cust={custs.Count}, Vend={vends.Count}, Bank={banks.Count}, Item={items.Count}, FA={assets.Count}, CCY={currencies.Count}, FX={rates.Count}");
        }
        finally
        {
            await DropSchemaAsync(connStr, schema);
        }
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Area", "SeedData")]
    public async Task Fail_SeedData_TrialBalanceMustStayBalancedAfterFullOperationalSeed()
    {
        var (factory, schema, caller, connStr) = await CreateAndSeedFullBookAsync();
        try
        {
            await using var _ = factory;
            var reportSvc = new GlReportService(factory);
            var tb = await reportSvc.GetTrialBalanceAsync(caller, new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31));

            Assert.True(tb.TotalClosingDebit > 0m, "Seeded Trial Balance closing debit must be > 0");
            Assert.Equal(tb.TotalClosingDebit, tb.TotalClosingCredit);
            Assert.Equal(tb.TotalPeriodDebit, tb.TotalPeriodCredit);

            _output.WriteLine($"[SEED TB OK] Period Dr=Cr={tb.TotalPeriodDebit:N2}, Closing Dr=Cr={tb.TotalClosingDebit:N2}, Rows={tb.Rows.Count}");
        }
        finally
        {
            await DropSchemaAsync(connStr, schema);
        }
    }
}
