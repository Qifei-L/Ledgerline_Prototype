using Ledgerline.Core.Persistence;
using Ledgerline.Core.Primitives;
using Ledgerline.Core.Security;
using Ledgerline.Modules.Assets;
using Ledgerline.Modules.Bank;
using Ledgerline.Modules.Foundation;
using Ledgerline.Modules.Gl;
using Ledgerline.Modules.Gateway;
using Ledgerline.Modules.Iam;
using Ledgerline.Modules.Inventory;
using Ledgerline.Modules.Journals;
using Ledgerline.Modules.Purchases;
using Ledgerline.Modules.Sales;
using Ledgerline.Modules.Tax;
using Npgsql;
using Xunit;
using Xunit.Abstractions;

namespace Ledgerline.Tests;

/// <summary>
/// Real PostgreSQL 15 backend accounting integration tests for Trade &amp; Inventory:
///   1. Sales full cycle: Customer + PostingGroup -> Invoice -> Post -> AR Ledger + GL Control tie -> Credit Memo + Reversal tie
///   2. Purchases full cycle: Vendor + PostingGroup -> Invoice -> Post -> AP Ledger + GL Control tie -> Credit Memo + Reversal tie
///   3. Inventory full cycle: Item + PostingGroup + Location -> Positive/Negative Adjustment + Transfer -> ILE/VE + GL Inventory tie
///   4. Trade advanced invariants: Credit Limit block + Partial Ship/Invoice (SO) &amp; Partial Receive/Invoice (PO)
/// </summary>
[Collection("Postgres")]
public sealed class BackendTradeAndInventoryTests
{
    private readonly ITestOutputHelper _output;

    public BackendTradeAndInventoryTests(ITestOutputHelper output) => _output = output;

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
        var schema = $"book_ti_{Guid.NewGuid():N}"[..24];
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

        var seedCtx = new BookSeedContext("titest", schema, "Trade & Inv Test Co", "USD", 0.01m, "KH", "", "", "", "ti@ledgerline.local");
        await factory.WriteBookAsync(schema, lockBook: true, async db =>
        {
            await new FoundationBookSeeder().SeedAsync(db, seedCtx);
            await new RustSetupBookSeeder().SeedAsync(db, seedCtx);
            await new GlBookSeeder().SeedAsync(db, seedCtx);
            return true;
        });

        var caller = new CallerContext(1, "ti@ledgerline.local", "TI Tester", 1, "titest", schema, "Trade & Inv Test Co", "USD", true, "ADMIN", false);
        var acctSvc = new GlAccountService(factory);
        await acctSvc.SeedStandardCoaAsync(caller);
        var fnd = new FoundationService(factory);
        foreach (var (code, prefix) in new[]
        {
            ("CUST", "CUST-"), ("VEND", "VEND-"),
            ("S-ORD", "SO-"), ("S-SHP", "SHP-"), ("S-INV", "SI-"), ("S-CM", "SCM-"), ("S-RCPT", "SR-"),
            ("P-ORD", "PO-"), ("P-RCP", "PR-"), ("P-INV", "PI-"), ("P-CM", "PCM-"), ("P-PMT", "PP-"),
            ("INV-ADJ", "IADJ-"), ("INV-CADJ", "ICADJ-"), ("INV-TRF", "ITRF-"), ("INV-LC", "ILC-")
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
    [Trait("Area", "BackendSales")]
    public async Task Sales_FullCycle_Invoice_CreditMemo_Reversal_And_ArGlControlTie_WorkOnRealPostgres()
    {
        var (factory, schema, caller, connStr) = await CreateIsolatedBookAsync();
        try
        {
            await using var _ = factory;
            var acctSvc = new GlAccountService(factory);
            var salesSvc = new SalesService(factory);
            var reportSvc = new GlReportService(factory);

            var arControl = await acctSvc.CreateAccountAsync(caller, new CreateGlAccountRequest(
                Code: "1290", Name: "AR Control TI", Category: AccountCategory.Assets,
                IncomeBalance: IncomeBalance.BalanceSheet, AccountType: AccountType.Posting, DirectPosting: false));

            var revenue = await acctSvc.CreateAccountAsync(caller, new CreateGlAccountRequest(
                Code: "4190", Name: "Sales Revenue TI", Category: AccountCategory.Income,
                IncomeBalance: IncomeBalance.IncomeStatement, AccountType: AccountType.Posting, DirectPosting: true));

            var pg = await salesSvc.UpsertPostingGroupAsync(caller, new UpsertCustomerPostingGroupRequest(
                Code: "DOMESTIC", Description: "Domestic Customers",
                ReceivablesAccountId: arControl.Id, SalesRevenueAccountId: revenue.Id));

            var cust = await salesSvc.UpsertCustomerAsync(caller, new UpsertCustomerRequest(
                Name: "Acme Retail Co.", PostingGroupCode: pg.Code, CustomerNo: "CUST-001", PaymentTermsDays: 30));

            var postingDate = new DateOnly(2026, 4, 10);

            // 1. Create Sales Invoice (2 x 500 = 1,000), preview (read-only), then post
            var invDraft = await salesSvc.CreateDocumentAsync(caller, new CreateSalesDocumentRequest(
                DocumentType: SalesDocType.Invoice, CustomerId: cust.Id, PostingDate: postingDate,
                Lines: [new SalesLineInput(SalesLineType.GlAccount, 2m, 500m, GlAccountId: revenue.Id, Description: "Consulting Package")],
                Description: "April Consulting", ExternalDocumentNo: "PO-ACME-100"));

            var entriesBeforePreview = await reportSvc.ListEntriesAsync(caller, new GlEntryFilter());
            var preview = await salesSvc.PreviewPostDocumentAsync(caller, invDraft.Id);
            Assert.NotNull(preview);
            Assert.Equal(entriesBeforePreview.Count, (await reportSvc.ListEntriesAsync(caller, new GlEntryFilter())).Count);

            var invPosted = await salesSvc.PostDocumentAsync(caller, invDraft.Id);
            Assert.Equal(SalesDocStatus.Posted, invPosted.Status);
            Assert.NotNull(invPosted.TransactionNo);
            Assert.Equal(1000m, invPosted.GrossAmount);

            var custEntries = await salesSvc.ListCustomerEntriesAsync(caller, customerId: cust.Id);
            Assert.Single(custEntries);
            Assert.Equal(CustLedgerDocType.Invoice, custEntries[0].DocumentType);
            Assert.Equal(1000m, custEntries[0].Amount);
            Assert.True(custEntries[0].Open);

            var arGlAfterInv = (await reportSvc.ListEntriesAsync(caller, new GlEntryFilter(AccountId: arControl.Id))).Sum(e => e.Amount);
            Assert.Equal(1000m, arGlAfterInv);
            Assert.Equal(custEntries.Sum(e => e.Amount), arGlAfterInv);

            // 2. Post Sales Credit Memo (250) -> AR drops to +750
            var cmDraft = await salesSvc.CreateDocumentAsync(caller, new CreateSalesDocumentRequest(
                DocumentType: SalesDocType.CreditMemo, CustomerId: cust.Id, PostingDate: postingDate.AddDays(2),
                Lines: [new SalesLineInput(SalesLineType.GlAccount, 1m, 250m, GlAccountId: revenue.Id, Description: "Partial service credit")],
                Description: "Credit memo for PO-ACME-100", ExternalDocumentNo: "CM-ACME-100"));

            var cmPosted = await salesSvc.PostDocumentAsync(caller, cmDraft.Id);
            Assert.Equal(SalesDocStatus.Posted, cmPosted.Status);

            var arSubSumAfterCm = (await salesSvc.ListCustomerEntriesAsync(caller, customerId: cust.Id)).Sum(e => e.Amount);
            var arGlAfterCm = (await reportSvc.ListEntriesAsync(caller, new GlEntryFilter(AccountId: arControl.Id))).Sum(e => e.Amount);
            Assert.Equal(750m, arSubSumAfterCm);
            Assert.Equal(arSubSumAfterCm, arGlAfterCm);

            // 3. Reverse the Credit Memo -> AR returns to +1,000 and Trial Balance stays balanced
            var cmReversed = await salesSvc.ReverseDocumentAsync(caller, cmPosted.Id, new ReverseSalesDocumentRequest(
                ReversalDate: postingDate.AddDays(3), ReasonCode: "CORRECTION", NegativeReversal: true));
            Assert.Equal(SalesDocStatus.Reversed, cmReversed.Status);
            Assert.NotNull(cmReversed.ReversalTransactionNo);

            var custEntriesFinal = await salesSvc.ListCustomerEntriesAsync(caller, customerId: cust.Id);
            Assert.Contains(custEntriesFinal, e => e.DocumentType == CustLedgerDocType.CreditMemo && e.Reversed && !e.Open && e.RemainingAmount == 0m);
            var arSubFinal = custEntriesFinal.Where(e => !e.Reversed).Sum(e => e.Amount);
            var arGlFinal = (await reportSvc.ListEntriesAsync(caller, new GlEntryFilter(AccountId: arControl.Id))).Sum(e => e.Amount);
            Assert.Equal(1000m, arSubFinal);
            Assert.Equal(arSubFinal, arGlFinal);

            var tb = await reportSvc.GetTrialBalanceAsync(caller, new DateOnly(2026, 4, 1), new DateOnly(2026, 4, 30));
            Assert.Equal(tb.TotalClosingDebit, tb.TotalClosingCredit);
            _output.WriteLine($"[SALES OK] AR Subledger={arSubFinal:N2}, GL Control={arGlFinal:N2}, TB Dr=Cr={tb.TotalClosingDebit:N2}");
        }
        finally
        {
            await DropSchemaAsync(connStr, schema);
        }
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Area", "BackendPurchases")]
    public async Task Purchases_FullCycle_Invoice_CreditMemo_Reversal_And_ApGlControlTie_WorkOnRealPostgres()
    {
        var (factory, schema, caller, connStr) = await CreateIsolatedBookAsync();
        try
        {
            await using var _ = factory;
            var acctSvc = new GlAccountService(factory);
            var purchSvc = new PurchasesService(factory);
            var reportSvc = new GlReportService(factory);

            var apControl = await acctSvc.CreateAccountAsync(caller, new CreateGlAccountRequest(
                Code: "2190", Name: "AP Control TI", Category: AccountCategory.Liabilities,
                IncomeBalance: IncomeBalance.BalanceSheet, AccountType: AccountType.Posting, DirectPosting: false));

            var expense = await acctSvc.CreateAccountAsync(caller, new CreateGlAccountRequest(
                Code: "6190", Name: "Operating Expense TI", Category: AccountCategory.Expense,
                IncomeBalance: IncomeBalance.IncomeStatement, AccountType: AccountType.Posting, DirectPosting: true));

            var pg = await purchSvc.UpsertPostingGroupAsync(caller, new UpsertVendorPostingGroupRequest(
                Code: "DOMESTIC", Description: "Domestic Vendors",
                PayablesAccountId: apControl.Id, DefaultExpenseAccountId: expense.Id));

            var vend = await purchSvc.UpsertVendorAsync(caller, new UpsertVendorRequest(
                Name: "Global Supplies Ltd.", PostingGroupCode: pg.Code, VendorNo: "VEND-001", PaymentTermsDays: 30));

            var postingDate = new DateOnly(2026, 4, 12);

            // 1. Purchase Invoice (4 x 200 = 800), preview (read-only), then post
            var invDraft = await purchSvc.CreateDocumentAsync(caller, new CreatePurchaseDocumentRequest(
                DocumentType: PurchaseDocType.Invoice, VendorId: vend.Id, PostingDate: postingDate,
                Lines: [new PurchaseLineInput(PurchaseLineType.GlAccount, 4m, 200m, GlAccountId: expense.Id, Description: "Office Supplies")],
                Description: "April Supplies", VendorInvoiceNo: "VSUP-800"));

            var entriesBeforePreview = await reportSvc.ListEntriesAsync(caller, new GlEntryFilter());
            var preview = await purchSvc.PreviewPostDocumentAsync(caller, invDraft.Id);
            Assert.NotNull(preview);
            Assert.Equal(entriesBeforePreview.Count, (await reportSvc.ListEntriesAsync(caller, new GlEntryFilter())).Count);

            var invPosted = await purchSvc.PostDocumentAsync(caller, invDraft.Id);
            Assert.Equal(PurchaseDocStatus.Posted, invPosted.Status);
            Assert.Equal(800m, invPosted.GrossAmount);

            var vendEntries = await purchSvc.ListVendorEntriesAsync(caller, vendorId: vend.Id);
            Assert.Single(vendEntries);
            Assert.Equal(-800m, vendEntries[0].Amount);
            Assert.True(vendEntries[0].Open);

            var apGlAfterInv = (await reportSvc.ListEntriesAsync(caller, new GlEntryFilter(AccountId: apControl.Id))).Sum(e => e.Amount);
            Assert.Equal(-800m, apGlAfterInv);
            Assert.Equal(vendEntries.Sum(e => e.Amount), apGlAfterInv);

            // 2. Purchase Credit Memo (150) -> AP moves from -800 to -650
            var cmDraft = await purchSvc.CreateDocumentAsync(caller, new CreatePurchaseDocumentRequest(
                DocumentType: PurchaseDocType.CreditMemo, VendorId: vend.Id, PostingDate: postingDate.AddDays(2),
                Lines: [new PurchaseLineInput(PurchaseLineType.GlAccount, 1m, 150m, GlAccountId: expense.Id, Description: "Damaged goods allowance")],
                Description: "Vendor credit VSUP-800", VendorInvoiceNo: "VCM-150"));

            var cmPosted = await purchSvc.PostDocumentAsync(caller, cmDraft.Id);
            Assert.Equal(PurchaseDocStatus.Posted, cmPosted.Status);

            var apSubAfterCm = (await purchSvc.ListVendorEntriesAsync(caller, vendorId: vend.Id)).Sum(e => e.Amount);
            var apGlAfterCm = (await reportSvc.ListEntriesAsync(caller, new GlEntryFilter(AccountId: apControl.Id))).Sum(e => e.Amount);
            Assert.Equal(-650m, apSubAfterCm);
            Assert.Equal(apSubAfterCm, apGlAfterCm);

            // 3. Reverse Credit Memo -> AP returns to -800 and Trial Balance balanced
            var cmReversed = await purchSvc.ReverseDocumentAsync(caller, cmPosted.Id, new ReversePurchaseDocumentRequest(
                ReversalDate: postingDate.AddDays(3), ReasonCode: "CORRECTION", NegativeReversal: true));
            Assert.Equal(PurchaseDocStatus.Reversed, cmReversed.Status);

            var vendEntriesFinal = await purchSvc.ListVendorEntriesAsync(caller, vendorId: vend.Id);
            Assert.Contains(vendEntriesFinal, e => e.DocumentType == VendLedgerDocType.CreditMemo && e.Reversed && !e.Open && e.RemainingAmount == 0m);
            var apSubFinal = vendEntriesFinal.Where(e => !e.Reversed).Sum(e => e.Amount);
            var apGlFinal = (await reportSvc.ListEntriesAsync(caller, new GlEntryFilter(AccountId: apControl.Id))).Sum(e => e.Amount);
            Assert.Equal(-800m, apSubFinal);
            Assert.Equal(apSubFinal, apGlFinal);

            var tb = await reportSvc.GetTrialBalanceAsync(caller, new DateOnly(2026, 4, 1), new DateOnly(2026, 4, 30));
            Assert.Equal(tb.TotalClosingDebit, tb.TotalClosingCredit);
            _output.WriteLine($"[PURCHASES OK] AP Subledger={apSubFinal:N2}, GL Control={apGlFinal:N2}, TB Dr=Cr={tb.TotalClosingDebit:N2}");
        }
        finally
        {
            await DropSchemaAsync(connStr, schema);
        }
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Area", "BackendInventory")]
    public async Task Inventory_FullCycle_Adjustments_Transfer_ValueEntries_And_GlTie_WorkOnRealPostgres()
    {
        var (factory, schema, caller, connStr) = await CreateIsolatedBookAsync();
        try
        {
            await using var _ = factory;
            var acctSvc = new GlAccountService(factory);
            var invSvc = new InventoryService(factory);
            var invParitySvc = new InventoryParityService(factory, invSvc);
            var reportSvc = new GlReportService(factory);

            var invAsset = await acctSvc.CreateAccountAsync(caller, new CreateGlAccountRequest(
                Code: "1490", Name: "Inventory Asset TI", Category: AccountCategory.Assets,
                IncomeBalance: IncomeBalance.BalanceSheet, AccountType: AccountType.Posting, DirectPosting: false));

            var cogs = await acctSvc.CreateAccountAsync(caller, new CreateGlAccountRequest(
                Code: "5190", Name: "COGS TI", Category: AccountCategory.CostOfGoodsSold,
                IncomeBalance: IncomeBalance.IncomeStatement, AccountType: AccountType.Posting, DirectPosting: true));

            var invAdj = await acctSvc.CreateAccountAsync(caller, new CreateGlAccountRequest(
                Code: "5195", Name: "Inventory Adjustment TI", Category: AccountCategory.CostOfGoodsSold,
                IncomeBalance: IncomeBalance.IncomeStatement, AccountType: AccountType.Posting, DirectPosting: true));

            var locMain = await invSvc.UpsertLocationAsync(caller, new UpsertLocationRequest("MAIN", "Main Warehouse"));
            var locBranch = await invSvc.UpsertLocationAsync(caller, new UpsertLocationRequest("BRCH", "Branch Warehouse"));
            var invPg = await invSvc.UpsertPostingGroupAsync(caller, new UpsertInvPostingGroupRequest("MERCH", "Merchandise"));

            await invSvc.UpsertPostingSetupAsync(caller, new UpsertInvPostingSetupRequest(
                LocationCode: locMain.Code, InventoryPostingGroupCode: invPg.Code,
                InventoryAccountId: invAsset.Id, CogsAccountId: cogs.Id, AdjustmentAccountId: invAdj.Id));

            await invSvc.UpsertPostingSetupAsync(caller, new UpsertInvPostingSetupRequest(
                LocationCode: locBranch.Code, InventoryPostingGroupCode: invPg.Code,
                InventoryAccountId: invAsset.Id, CogsAccountId: cogs.Id, AdjustmentAccountId: invAdj.Id));

            var item = await invSvc.UpsertItemAsync(caller, new UpsertItemRequest(
                ItemNo: "SKU-100", Description: "Widget Pro", Type: ItemType.Inventory,
                CostingMethod: CostingMethod.Fifo, TrackingPolicy: TrackingPolicy.None,
                BaseUnitOfMeasure: "PCS", InventoryPostingGroupCode: invPg.Code,
                StandardCost: 25m, UnitPrice: 60m, PreventNegativeInventory: true));

            var d = new DateOnly(2026, 4, 15);

            // 1. Positive Adjustment: +10 @ $25 = $250 in MAIN
            var posAdj = await invSvc.PostAdjustmentAsync(caller, new PostInventoryAdjustmentRequest(
                ItemId: item.Id, LocationCode: locMain.Code, PostingDate: d,
                Quantity: 10m, UnitCost: 25m, DocumentNo: "ADJ-POS-1", Description: "Opening stock"));
            Assert.Equal(ItemLedgerEntryType.PositiveAdjmt, posAdj.EntryType);

            // 2. Negative Adjustment: -4 from MAIN (@ FIFO $25 = -$100) -> 6 left ($150)
            var negAdj = await invSvc.PostAdjustmentAsync(caller, new PostInventoryAdjustmentRequest(
                ItemId: item.Id, LocationCode: locMain.Code, PostingDate: d.AddDays(1),
                Quantity: -4m, DocumentNo: "ADJ-NEG-1", Description: "Damaged write-off"));
            Assert.Equal(ItemLedgerEntryType.NegativeAdjmt, negAdj.EntryType);

            // 3. Transfer: 2 units MAIN -> BRCH (MAIN=4, BRCH=2, total=6 @ $25 = $150)
            var transfer = await invParitySvc.PostTransferAsync(caller, new PostInventoryTransferRequest(
                ItemId: item.Id, FromLocationCode: locMain.Code, ToLocationCode: locBranch.Code,
                PostingDate: d.AddDays(2), Quantity: 2m, DocumentNo: "TRF-001", Description: "Branch replenishment"));
            Assert.Equal(2m, transfer.Quantity);

            // 4. PreventNegativeInventory must reject issuing 100 units from MAIN
            await Assert.ThrowsAsync<ValidationDomainException>(() => invSvc.PostAdjustmentAsync(caller, new PostInventoryAdjustmentRequest(
                ItemId: item.Id, LocationCode: locMain.Code, PostingDate: d.AddDays(3),
                Quantity: -100m, DocumentNo: "ADJ-OVER", Description: "Illegal negative stock")));

            // 5. Verify ILE, Value Entries, and GL Inventory Asset exact tie ($150.00)
            var balances = (await invSvc.GetBalancesAsync(caller)).Where(b => b.ItemId == item.Id).ToList();
            Assert.Equal(4m, balances.Single(b => b.LocationCode == "MAIN").QuantityOnHand);
            Assert.Equal(2m, balances.Single(b => b.LocationCode == "BRCH").QuantityOnHand);

            var valueEntries = await invSvc.ListValueEntriesAsync(caller, itemId: item.Id);
            var veCostSum = valueEntries.Sum(v => v.CostAmountActual);
            var glInvBalance = (await reportSvc.ListEntriesAsync(caller, new GlEntryFilter(AccountId: invAsset.Id))).Sum(e => e.Amount);

            Assert.Equal(150m, veCostSum);
            Assert.Equal(veCostSum, glInvBalance);
            _output.WriteLine($"[INVENTORY OK] MAIN=4, BRCH=2, ValueEntries={veCostSum:N2}, GL Inventory={glInvBalance:N2}");
        }
        finally
        {
            await DropSchemaAsync(connStr, schema);
        }
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Area", "BackendTradeAdvanced")]
    public async Task Trade_CreditLimitGuard_And_PartialOrderFulfillment_WorkOnRealPostgres()
    {
        var (factory, schema, caller, connStr) = await CreateIsolatedBookAsync();
        try
        {
            await using var _ = factory;
            var acctSvc = new GlAccountService(factory);
            var salesSvc = new SalesService(factory);
            var purchSvc = new PurchasesService(factory);
            var setupParity = new RustSetupParityService(factory);

            var arControl = await acctSvc.CreateAccountAsync(caller, new CreateGlAccountRequest(
                Code: "1291", Name: "AR Control Adv", Category: AccountCategory.Assets,
                IncomeBalance: IncomeBalance.BalanceSheet, AccountType: AccountType.Posting, DirectPosting: false));
            var rev = await acctSvc.CreateAccountAsync(caller, new CreateGlAccountRequest(
                Code: "4191", Name: "Revenue Adv", Category: AccountCategory.Income,
                IncomeBalance: IncomeBalance.IncomeStatement, AccountType: AccountType.Posting, DirectPosting: true));

            await salesSvc.UpsertPostingGroupAsync(caller, new UpsertCustomerPostingGroupRequest("ADV", "Advanced AR", arControl.Id, rev.Id));

            // Enable CreditLimit blocking via Sales Setup
            var curSalesSetup = await setupParity.GetSalesSetupAsync(caller);
            await setupParity.UpdateSalesSetupAsync(caller, new UpsertSalesModuleSetupRequest(
                AllowInvoiceDisc: curSalesSetup.AllowInvoiceDisc,
                CalcInvDiscPerVatId: curSalesSetup.CalcInvDiscPerVatId,
                ExactCostReversingMandatory: curSalesSetup.ExactCostReversingMandatory,
                CreditWarnings: "CreditLimit",
                CreditLimitAction: "Block",
                StockoutWarning: curSalesSetup.StockoutWarning,
                CheckPrepmtWhenPosting: curSalesSetup.CheckPrepmtWhenPosting,
                DefaultPostingDatePolicy: curSalesSetup.DefaultPostingDatePolicy,
                ShipmentOnInvoice: curSalesSetup.ShipmentOnInvoice,
                ReturnReceiptOnCreditMemo: curSalesSetup.ReturnReceiptOnCreditMemo,
                ExtDocNoMandatory: false,
                AllowVatDifference: curSalesSetup.AllowVatDifference,
                AutoPostNonInvtViaWhse: curSalesSetup.AutoPostNonInvtViaWhse,
                DiscountPosting: curSalesSetup.DiscountPosting,
                InvoiceRounding: curSalesSetup.InvoiceRounding,
                InvoiceRoundingRulesJson: curSalesSetup.InvoiceRoundingRulesJson,
                InvoiceRoundingVatProdGroup: curSalesSetup.InvoiceRoundingVatProdGroup));

            var cust = await salesSvc.UpsertCustomerAsync(caller, new UpsertCustomerRequest(
                Name: "Capped Customer", PostingGroupCode: "ADV", CustomerNo: "CUST-CAP", CreditLimit: 500m));

            var d = new DateOnly(2026, 4, 20);

            // Invoice exceeding $500 credit limit MUST be blocked on post
            var overDraft = await salesSvc.CreateDocumentAsync(caller, new CreateSalesDocumentRequest(
                SalesDocType.Invoice, cust.Id, d,
                [new SalesLineInput(SalesLineType.GlAccount, 1m, 750m, GlAccountId: rev.Id, Description: "Over limit")],
                Description: "Over credit limit"));
            await Assert.ThrowsAsync<ValidationDomainException>(() => salesSvc.PostDocumentAsync(caller, overDraft.Id));

            // Sales Order within limit: qty 10 @ $40 = $400 -> partial ship 4 -> invoice 4
            var so = await salesSvc.CreateDocumentAsync(caller, new CreateSalesDocumentRequest(
                SalesDocType.Order, cust.Id, d,
                [new SalesLineInput(SalesLineType.GlAccount, 10m, 40m, GlAccountId: rev.Id, Description: "Service units")],
                Description: "Partial SO"));

            var ship = await salesSvc.ShipOrderAsync(caller, so.Id, new ShipSalesOrderRequest(
                PostingDate: d, Lines: [new OrderLineQuantityInput(so.Lines[0].Id, 4m)]));
            Assert.NotNull(ship);

            var invFromSo = await salesSvc.InvoiceOrderAsync(caller, so.Id, new InvoiceSalesOrderRequest(
                PostingDate: d, Lines: [new OrderLineQuantityInput(so.Lines[0].Id, 4m)]));
            Assert.Equal(SalesDocStatus.Posted, invFromSo.Status);
            Assert.Equal(160m, invFromSo.GrossAmount);

            // Purchase Order: qty 5 @ $50 = $250 -> partial receive 2 -> invoice 2
            var apControl = await acctSvc.CreateAccountAsync(caller, new CreateGlAccountRequest(
                Code: "2191", Name: "AP Control Adv", Category: AccountCategory.Liabilities,
                IncomeBalance: IncomeBalance.BalanceSheet, AccountType: AccountType.Posting, DirectPosting: false));
            var exp = await acctSvc.CreateAccountAsync(caller, new CreateGlAccountRequest(
                Code: "6191", Name: "Expense Adv", Category: AccountCategory.Expense,
                IncomeBalance: IncomeBalance.IncomeStatement, AccountType: AccountType.Posting, DirectPosting: true));

            await purchSvc.UpsertPostingGroupAsync(caller, new UpsertVendorPostingGroupRequest("VADV", "Advanced AP", apControl.Id, exp.Id));
            var vend = await purchSvc.UpsertVendorAsync(caller, new UpsertVendorRequest("Partial Vendor", "VADV", "VEND-P"));

            var po = await purchSvc.CreateDocumentAsync(caller, new CreatePurchaseDocumentRequest(
                PurchaseDocType.Order, vend.Id, d,
                [new PurchaseLineInput(PurchaseLineType.GlAccount, 5m, 50m, GlAccountId: exp.Id, Description: "Supplies")],
                Description: "Partial PO"));

            var rcpt = await purchSvc.ReceiveOrderAsync(caller, po.Id, new ReceivePurchaseOrderRequest(
                PostingDate: d, Lines: [new PurchaseOrderLineQtyInput(po.Lines[0].Id, 2m)]));
            Assert.NotNull(rcpt);

            var pInvFromPo = await purchSvc.InvoiceOrderAsync(caller, po.Id, new InvoicePurchaseOrderRequest(
                PostingDate: d, Lines: [new PurchaseOrderLineQtyInput(po.Lines[0].Id, 2m)]));
            Assert.Equal(PurchaseDocStatus.Posted, pInvFromPo.Status);
            Assert.Equal(100m, pInvFromPo.GrossAmount);

            _output.WriteLine($"[TRADE ADV OK] Credit limit blocked $750 > $500; SO partial invoiced={invFromSo.GrossAmount:N2}; PO partial invoiced={pInvFromPo.GrossAmount:N2}");
        }
        finally
        {
            await DropSchemaAsync(connStr, schema);
        }
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Area", "BackendPurchases")]
    public async Task Purchases_ItemCharge_CambodiaVehicleImport_AllocatesLandedCost_AdjustsCogs_AndReversesCleanly()
    {
        var (factory, schema, caller, connStr) = await CreateIsolatedBookAsync();
        try
        {
            await using var _ = factory;
            var acctSvc = new GlAccountService(factory);
            var invSvc = new InventoryService(factory);
            var purchSvc = new PurchasesService(factory);
            var salesSvc = new SalesService(factory);
            var reportSvc = new GlReportService(factory);

            var invAcct = await acctSvc.CreateAccountAsync(caller, new CreateGlAccountRequest(
                Code: "1210", Name: "Vehicle Inventory", Category: AccountCategory.Assets,
                IncomeBalance: IncomeBalance.BalanceSheet, AccountType: AccountType.Posting, DirectPosting: false));
            var cogsAcct = await acctSvc.CreateAccountAsync(caller, new CreateGlAccountRequest(
                Code: "5010", Name: "Vehicle COGS", Category: AccountCategory.Expense,
                IncomeBalance: IncomeBalance.IncomeStatement, AccountType: AccountType.Posting, DirectPosting: false));
            var adjAcct = await acctSvc.CreateAccountAsync(caller, new CreateGlAccountRequest(
                Code: "5090", Name: "Inventory Adjustment", Category: AccountCategory.Expense,
                IncomeBalance: IncomeBalance.IncomeStatement, AccountType: AccountType.Posting, DirectPosting: true));
            var apAcct = await acctSvc.CreateAccountAsync(caller, new CreateGlAccountRequest(
                Code: "2110", Name: "AP Control", Category: AccountCategory.Liabilities,
                IncomeBalance: IncomeBalance.BalanceSheet, AccountType: AccountType.Posting, DirectPosting: false));
            var arAcct = await acctSvc.CreateAccountAsync(caller, new CreateGlAccountRequest(
                Code: "1120", Name: "AR Control", Category: AccountCategory.Assets,
                IncomeBalance: IncomeBalance.BalanceSheet, AccountType: AccountType.Posting, DirectPosting: false));
            var revAcct = await acctSvc.CreateAccountAsync(caller, new CreateGlAccountRequest(
                Code: "4110", Name: "Vehicle Sales", Category: AccountCategory.Income,
                IncomeBalance: IncomeBalance.IncomeStatement, AccountType: AccountType.Posting, DirectPosting: true));

            await invSvc.UpsertLocationAsync(caller, new UpsertLocationRequest("PP-PORT", "Phnom Penh Port"));
            await invSvc.UpsertPostingGroupAsync(caller, new UpsertInvPostingGroupRequest("VEH", "Vehicles"));
            await invSvc.UpsertPostingSetupAsync(caller, new UpsertInvPostingSetupRequest(
                LocationCode: "PP-PORT", InventoryPostingGroupCode: "VEH",
                InventoryAccountId: invAcct.Id, CogsAccountId: cogsAcct.Id, AdjustmentAccountId: adjAcct.Id));

            var hilux = await invSvc.UpsertItemAsync(caller, new UpsertItemRequest(
                ItemNo: "VEH-HILUX", Description: "Toyota Hilux", Type: ItemType.Inventory,
                CostingMethod: CostingMethod.Fifo, TrackingPolicy: TrackingPolicy.None,
                BaseUnitOfMeasure: "UNIT", InventoryPostingGroupCode: "VEH", StandardCost: 30000m, UnitPrice: 45000m));
            var landCruiser = await invSvc.UpsertItemAsync(caller, new UpsertItemRequest(
                ItemNo: "VEH-LC300", Description: "Toyota Land Cruiser", Type: ItemType.Inventory,
                CostingMethod: CostingMethod.Fifo, TrackingPolicy: TrackingPolicy.None,
                BaseUnitOfMeasure: "UNIT", InventoryPostingGroupCode: "VEH", StandardCost: 60000m, UnitPrice: 85000m));

            await purchSvc.UpsertPostingGroupAsync(caller, new UpsertVendorPostingGroupRequest("AP-IMP", "Import AP", apAcct.Id));
            var toyotaTh = await purchSvc.UpsertVendorAsync(caller, new UpsertVendorRequest(
                Name: "Toyota Tsusho Thailand", PostingGroupCode: "AP-IMP", VendorNo: "V-TOYOTA", CurrencyCode: "USD"));
            var forwarder = await purchSvc.UpsertVendorAsync(caller, new UpsertVendorRequest(
                Name: "Sihanoukville Freight & Customs", PostingGroupCode: "AP-IMP", VendorNo: "V-FREIGHT", CurrencyCode: "USD"));

            await salesSvc.UpsertPostingGroupAsync(caller, new UpsertCustomerPostingGroupRequest("AR-DOM", "Domestic AR", arAcct.Id, revAcct.Id));
            var buyer = await salesSvc.UpsertCustomerAsync(caller, new UpsertCustomerRequest(Name: "PP Buyer", PostingGroupCode: "AR-DOM", CustomerNo: "C-BUYER", CurrencyCode: "USD"));

            var d0 = new DateOnly(2026, 5, 1);

            // 1. Overseas vehicle purchase invoice: 1 Hilux ($30,000) + 1 LC300 ($60,000) = $90,000 FOB
            var vehDraft = await purchSvc.CreateDocumentAsync(caller, new CreatePurchaseDocumentRequest(
                PurchaseDocType.Invoice, toyotaTh.Id, d0,
                Lines:
                [
                    new PurchaseLineInput(PurchaseLineType.Item, 1m, 30000m, ItemId: hilux.Id, LocationCode: "PP-PORT", Description: "Hilux FOB"),
                    new PurchaseLineInput(PurchaseLineType.Item, 1m, 60000m, ItemId: landCruiser.Id, LocationCode: "PP-PORT", Description: "LC300 FOB"),
                ],
                VendorInvoiceNo: "TH-FOB-001"));
            var vehPosted = await purchSvc.PostDocumentAsync(caller, vehDraft.Id);
            Assert.Equal(PurchaseDocStatus.Posted, vehPosted.Status);

            var inboundEntries = (await invSvc.ListEntriesAsync(caller))
                .Where(e => e.Quantity > 0m && !e.Reversed)
                .OrderBy(e => e.EntryNo)
                .ToList();
            Assert.Equal(2, inboundEntries.Count);

            // 2. Unassigned ItemCharge must be rejected before posting
            var badCharge = await purchSvc.CreateDocumentAsync(caller, new CreatePurchaseDocumentRequest(
                PurchaseDocType.Invoice, forwarder.Id, d0.AddDays(2),
                Lines:
                [
                    new PurchaseLineInput(PurchaseLineType.ItemCharge, 1m, 9000m, ItemChargeCode: "FREIGHT", Description: "Unassigned Ocean Freight")
                ],
                VendorInvoiceNo: "FRT-BAD"));
            await Assert.ThrowsAsync<ValidationDomainException>(() => purchSvc.PostDocumentAsync(caller, badCharge.Id));

            // 3. Freight & Customs invoice ($9,000) allocated by Amount (30k:60k -> $3,000 Hilux, $6,000 LC300)
            var freightDraft = await purchSvc.CreateDocumentAsync(caller, new CreatePurchaseDocumentRequest(
                PurchaseDocType.Invoice, forwarder.Id, d0.AddDays(2),
                Lines:
                [
                    new PurchaseLineInput(
                        PurchaseLineType.ItemCharge, 1m, 9000m,
                        ItemChargeCode: "FREIGHT",
                        ChargeAllocationMethod: LandedCostAllocationMethod.Amount,
                        ChargeTargetEntryIds: inboundEntries.Select(e => e.Id).ToList(),
                        Description: "Ocean Freight & Customs Duty")
                ],
                VendorInvoiceNo: "FRT-001"));
            var freightPosted = await purchSvc.PostDocumentAsync(caller, freightDraft.Id);
            Assert.Equal(PurchaseDocStatus.Posted, freightPosted.Status);

            // Verify landed unit costs: Hilux = 33,000, LC300 = 66,000; Inventory GL = 99,000; AP GL = -99,000
            var afterEntries = (await invSvc.ListEntriesAsync(caller)).Where(e => !e.Reversed).OrderBy(e => e.EntryNo).ToList();
            Assert.Equal(33000m, afterEntries[0].UnitCost);
            Assert.Equal(66000m, afterEntries[1].UnitCost);
            var invGlAfterFreight = (await reportSvc.ListEntriesAsync(caller, new GlEntryFilter(AccountId: invAcct.Id))).Sum(e => e.Amount);
            var apGlAfterFreight = (await reportSvc.ListEntriesAsync(caller, new GlEntryFilter(AccountId: apAcct.Id))).Sum(e => e.Amount);
            Assert.Equal(99000m, invGlAfterFreight);
            Assert.Equal(-99000m, apGlAfterFreight);

            // 4. Sell the Hilux -> COGS must reflect full landed cost ($33,000, not $30,000)
            var saleDraft = await salesSvc.CreateDocumentAsync(caller, new CreateSalesDocumentRequest(
                SalesDocType.Invoice, buyer.Id, d0.AddDays(5),
                Lines: [new SalesLineInput(SalesLineType.Item, 1m, 45000m, ItemId: hilux.Id, LocationCode: "PP-PORT", Description: "Hilux Sale")]));
            await salesSvc.PostDocumentAsync(caller, saleDraft.Id);
            var cogsGl = (await reportSvc.ListEntriesAsync(caller, new GlEntryFilter(AccountId: cogsAcct.Id))).Sum(e => e.Amount);
            Assert.Equal(33000m, cogsGl);

            // 5. Additional post-sale customs adjustment ($900) allocated to both -> Hilux COGS adjusts by +$300 to $33,300
            var dutyDraft = await purchSvc.CreateDocumentAsync(caller, new CreatePurchaseDocumentRequest(
                PurchaseDocType.Invoice, forwarder.Id, d0.AddDays(6),
                Lines:
                [
                    new PurchaseLineInput(
                        PurchaseLineType.ItemCharge, 1m, 900m,
                        ItemChargeCode: "CUSTOMS",
                        ChargeAllocationMethod: LandedCostAllocationMethod.Amount,
                        ChargeTargetEntryIds: inboundEntries.Select(e => e.Id).ToList(),
                        Description: "Post-sale Customs Adjustment")
                ],
                VendorInvoiceNo: "CUST-002"));
            var dutyPosted = await purchSvc.PostDocumentAsync(caller, dutyDraft.Id);
            var cogsAfterDuty = (await reportSvc.ListEntriesAsync(caller, new GlEntryFilter(AccountId: cogsAcct.Id))).Sum(e => e.Amount);
            Assert.Equal(33300m, cogsAfterDuty);

            // 6. Reversing the freight invoice cleanly reverses its GL, AP, and Value Entries
            var freightRev = await purchSvc.ReverseDocumentAsync(caller, freightPosted.Id, new ReversePurchaseDocumentRequest(
                ReversalDate: d0.AddDays(7), ReasonCode: "CORRECTION"));
            Assert.Equal(PurchaseDocStatus.Reversed, freightRev.Status);

            // Verify inbound unit costs & outbound COGS automatically roll back (-$3,000 Hilux, -$6,000 LC300)
            var afterRevEntries = (await invSvc.ListEntriesAsync(caller)).Where(e => e.Quantity > 0m && !e.Reversed).OrderBy(e => e.EntryNo).ToList();
            Assert.Equal(30300m, afterRevEntries[0].UnitCost);
            Assert.Equal(60600m, afterRevEntries[1].UnitCost);
            var cogsAfterRev = (await reportSvc.ListEntriesAsync(caller, new GlEntryFilter(AccountId: cogsAcct.Id))).Sum(e => e.Amount);
            Assert.Equal(30300m, cogsAfterRev);

            var tb = await reportSvc.GetTrialBalanceAsync(caller, new DateOnly(2026, 5, 1), new DateOnly(2026, 5, 31));
            Assert.Equal(tb.TotalClosingDebit, tb.TotalClosingCredit);
            _output.WriteLine($"[KH VEHICLE IMPORT OK] Landed Hilux COGS={cogsAfterDuty:N2}, TB Dr=Cr={tb.TotalClosingDebit:N2}");
        }
        finally
        {
            await DropSchemaAsync(connStr, schema);
        }
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Area", "BackendPurchases")]
    public async Task Purchases_ItemCharge_EdgeCases_StandardCostVariance_CreditMemoGuard_AndDateValidation()
    {
        var (factory, schema, caller, connStr) = await CreateIsolatedBookAsync();
        try
        {
            await using var _ = factory;
            var acctSvc = new GlAccountService(factory);
            var invSvc = new InventoryService(factory);
            var purchSvc = new PurchasesService(factory);
            var reportSvc = new GlReportService(factory);

            var invAcct = await acctSvc.CreateAccountAsync(caller, new CreateGlAccountRequest(
                Code: "1210", Name: "Inventory", Category: AccountCategory.Assets,
                IncomeBalance: IncomeBalance.BalanceSheet, AccountType: AccountType.Posting, DirectPosting: false));
            var cogsAcct = await acctSvc.CreateAccountAsync(caller, new CreateGlAccountRequest(
                Code: "5010", Name: "COGS", Category: AccountCategory.Expense,
                IncomeBalance: IncomeBalance.IncomeStatement, AccountType: AccountType.Posting, DirectPosting: false));
            var adjAcct = await acctSvc.CreateAccountAsync(caller, new CreateGlAccountRequest(
                Code: "5090", Name: "Inv Adj", Category: AccountCategory.Expense,
                IncomeBalance: IncomeBalance.IncomeStatement, AccountType: AccountType.Posting, DirectPosting: true));
            var varAcct = await acctSvc.CreateAccountAsync(caller, new CreateGlAccountRequest(
                Code: "5095", Name: "Purchase Variance", Category: AccountCategory.Expense,
                IncomeBalance: IncomeBalance.IncomeStatement, AccountType: AccountType.Posting, DirectPosting: true));
            var apAcct = await acctSvc.CreateAccountAsync(caller, new CreateGlAccountRequest(
                Code: "2110", Name: "AP Control", Category: AccountCategory.Liabilities,
                IncomeBalance: IncomeBalance.BalanceSheet, AccountType: AccountType.Posting, DirectPosting: false));

            await invSvc.UpsertLocationAsync(caller, new UpsertLocationRequest("MAIN", "Main Warehouse"));
            await invSvc.UpsertPostingGroupAsync(caller, new UpsertInvPostingGroupRequest("STD", "Standard Parts"));
            await invSvc.UpsertPostingSetupAsync(caller, new UpsertInvPostingSetupRequest(
                LocationCode: "MAIN", InventoryPostingGroupCode: "STD",
                InventoryAccountId: invAcct.Id, CogsAccountId: cogsAcct.Id,
                AdjustmentAccountId: adjAcct.Id, VarianceAccountId: varAcct.Id));

            var stdItem = await invSvc.UpsertItemAsync(caller, new UpsertItemRequest(
                ItemNo: "PART-STD", Description: "Standard Cost Part", Type: ItemType.Inventory,
                CostingMethod: CostingMethod.Standard, TrackingPolicy: TrackingPolicy.None,
                BaseUnitOfMeasure: "PCS", InventoryPostingGroupCode: "STD", StandardCost: 100m, UnitPrice: 150m));
            var fifoItem = await invSvc.UpsertItemAsync(caller, new UpsertItemRequest(
                ItemNo: "PART-FIFO", Description: "FIFO Part", Type: ItemType.Inventory,
                CostingMethod: CostingMethod.Fifo, TrackingPolicy: TrackingPolicy.None,
                BaseUnitOfMeasure: "PCS", InventoryPostingGroupCode: "STD", StandardCost: 100m, UnitPrice: 150m));

            await purchSvc.UpsertPostingGroupAsync(caller, new UpsertVendorPostingGroupRequest("AP", "AP", apAcct.Id));
            var vend = await purchSvc.UpsertVendorAsync(caller, new UpsertVendorRequest(Name: "Supplier", PostingGroupCode: "AP", VendorNo: "V1", CurrencyCode: "USD"));

            var d0 = new DateOnly(2026, 6, 10);
            var invDoc = await purchSvc.CreateDocumentAsync(caller, new CreatePurchaseDocumentRequest(
                PurchaseDocType.Invoice, vend.Id, d0,
                Lines:
                [
                    new PurchaseLineInput(PurchaseLineType.Item, 2m, 100m, ItemId: stdItem.Id, LocationCode: "MAIN"),
                    new PurchaseLineInput(PurchaseLineType.Item, 2m, 100m, ItemId: fifoItem.Id, LocationCode: "MAIN"),
                ]));
            await purchSvc.PostDocumentAsync(caller, invDoc.Id);

            var entries = (await invSvc.ListEntriesAsync(caller)).OrderBy(e => e.EntryNo).ToList();
            var stdEntry = entries.Single(e => e.ItemId == stdItem.Id);
            var fifoEntry = entries.Single(e => e.ItemId == fifoItem.Id);

            // 1. PostingDate earlier than target entry must be rejected
            var earlyDoc = await purchSvc.CreateDocumentAsync(caller, new CreatePurchaseDocumentRequest(
                PurchaseDocType.Invoice, vend.Id, d0.AddDays(-1),
                Lines: [new PurchaseLineInput(PurchaseLineType.ItemCharge, 1m, 20m, ItemChargeCode: "FREIGHT", ChargeTargetEntryIds: [fifoEntry.Id])]));
            await Assert.ThrowsAsync<ValidationDomainException>(() => purchSvc.PostDocumentAsync(caller, earlyDoc.Id));

            // 2. Empty ItemChargeCode must be rejected
            var noCodeDoc = await purchSvc.CreateDocumentAsync(caller, new CreatePurchaseDocumentRequest(
                PurchaseDocType.Invoice, vend.Id, d0,
                Lines: [new PurchaseLineInput(PurchaseLineType.ItemCharge, 1m, 20m, ItemChargeCode: "", ChargeTargetEntryIds: [fifoEntry.Id])]));
            await Assert.ThrowsAsync<ValidationDomainException>(() => purchSvc.PostDocumentAsync(caller, noCodeDoc.Id));

            // 3. Standard-cost item charge routes to Variance GL & does NOT mutate UnitCost
            var stdCharge = await purchSvc.CreateDocumentAsync(caller, new CreatePurchaseDocumentRequest(
                PurchaseDocType.Invoice, vend.Id, d0.AddDays(1),
                Lines: [new PurchaseLineInput(PurchaseLineType.ItemCharge, 1m, 50m, ItemChargeCode: "FREIGHT", ChargeTargetEntryIds: [stdEntry.Id])]));
            await purchSvc.PostDocumentAsync(caller, stdCharge.Id);

            var stdAfter = (await invSvc.ListEntriesAsync(caller)).Single(e => e.Id == stdEntry.Id);
            Assert.Equal(100m, stdAfter.UnitCost); // Standard cost unchanged!
            var varGl = (await reportSvc.ListEntriesAsync(caller, new GlEntryFilter(AccountId: varAcct.Id))).Sum(e => e.Amount);
            Assert.Equal(50m, varGl);

            // 4. CreditMemo reducing FIFO item cost works within bounds, and over-credit below zero is rejected
            var okCredit = await purchSvc.CreateDocumentAsync(caller, new CreatePurchaseDocumentRequest(
                PurchaseDocType.CreditMemo, vend.Id, d0.AddDays(2),
                Lines: [new PurchaseLineInput(PurchaseLineType.ItemCharge, 1m, 40m, ItemChargeCode: "REBATE", ChargeTargetEntryIds: [fifoEntry.Id])]));
            await purchSvc.PostDocumentAsync(caller, okCredit.Id);
            var fifoAfterCredit = (await invSvc.ListEntriesAsync(caller)).Single(e => e.Id == fifoEntry.Id);
            Assert.Equal(80m, fifoAfterCredit.UnitCost); // (200 - 40) / 2 = 80

            var badCredit = await purchSvc.CreateDocumentAsync(caller, new CreatePurchaseDocumentRequest(
                PurchaseDocType.CreditMemo, vend.Id, d0.AddDays(3),
                Lines: [new PurchaseLineInput(PurchaseLineType.ItemCharge, 1m, 200m, ItemChargeCode: "REBATE", ChargeTargetEntryIds: [fifoEntry.Id])]));
            await Assert.ThrowsAsync<ValidationDomainException>(() => purchSvc.PostDocumentAsync(caller, badCredit.Id));

            var tb = await reportSvc.GetTrialBalanceAsync(caller, new DateOnly(2026, 6, 1), new DateOnly(2026, 6, 30));
            Assert.Equal(tb.TotalClosingDebit, tb.TotalClosingCredit);
        }
        finally
        {
            await DropSchemaAsync(connStr, schema);
        }
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Area", "BackendPurchases")]
    public async Task Purchases_ItemCharge_SameInvoice_AllocatesToCurrentItemLines_AndReversesCleanly()
    {
        var (factory, schema, caller, connStr) = await CreateIsolatedBookAsync();
        try
        {
            await using var _ = factory;
            var acctSvc = new GlAccountService(factory);
            var invSvc = new InventoryService(factory);
            var purchSvc = new PurchasesService(factory);
            var reportSvc = new GlReportService(factory);

            var invAcct = await acctSvc.CreateAccountAsync(caller, new CreateGlAccountRequest(
                Code: "1210", Name: "Vehicle Inventory", Category: AccountCategory.Assets,
                IncomeBalance: IncomeBalance.BalanceSheet, AccountType: AccountType.Posting, DirectPosting: false));
            var cogsAcct = await acctSvc.CreateAccountAsync(caller, new CreateGlAccountRequest(
                Code: "5010", Name: "Vehicle COGS", Category: AccountCategory.Expense,
                IncomeBalance: IncomeBalance.IncomeStatement, AccountType: AccountType.Posting, DirectPosting: false));
            var adjAcct = await acctSvc.CreateAccountAsync(caller, new CreateGlAccountRequest(
                Code: "5090", Name: "Inventory Adjustment", Category: AccountCategory.Expense,
                IncomeBalance: IncomeBalance.IncomeStatement, AccountType: AccountType.Posting, DirectPosting: true));
            var apAcct = await acctSvc.CreateAccountAsync(caller, new CreateGlAccountRequest(
                Code: "2110", Name: "AP Control", Category: AccountCategory.Liabilities,
                IncomeBalance: IncomeBalance.BalanceSheet, AccountType: AccountType.Posting, DirectPosting: false));

            await invSvc.UpsertLocationAsync(caller, new UpsertLocationRequest("PP-PORT", "Phnom Penh Port"));
            await invSvc.UpsertPostingGroupAsync(caller, new UpsertInvPostingGroupRequest("VEH", "Vehicles"));
            await invSvc.UpsertPostingSetupAsync(caller, new UpsertInvPostingSetupRequest(
                LocationCode: "PP-PORT", InventoryPostingGroupCode: "VEH",
                InventoryAccountId: invAcct.Id, CogsAccountId: cogsAcct.Id, AdjustmentAccountId: adjAcct.Id));

            var hilux = await invSvc.UpsertItemAsync(caller, new UpsertItemRequest(
                ItemNo: "VEH-HILUX", Description: "Toyota Hilux", Type: ItemType.Inventory,
                CostingMethod: CostingMethod.Fifo, TrackingPolicy: TrackingPolicy.None,
                BaseUnitOfMeasure: "UNIT", InventoryPostingGroupCode: "VEH", StandardCost: 30000m, UnitPrice: 45000m));
            var lc300 = await invSvc.UpsertItemAsync(caller, new UpsertItemRequest(
                ItemNo: "VEH-LC300", Description: "Toyota LC300", Type: ItemType.Inventory,
                CostingMethod: CostingMethod.Fifo, TrackingPolicy: TrackingPolicy.None,
                BaseUnitOfMeasure: "UNIT", InventoryPostingGroupCode: "VEH", StandardCost: 60000m, UnitPrice: 85000m));

            await purchSvc.UpsertPostingGroupAsync(caller, new UpsertVendorPostingGroupRequest("AP-IMP", "Import AP", apAcct.Id));
            var cifVendor = await purchSvc.UpsertVendorAsync(caller, new UpsertVendorRequest(
                Name: "Toyota CIF Supplier", PostingGroupCode: "AP-IMP", VendorNo: "V-CIF", CurrencyCode: "USD"));

            var d0 = new DateOnly(2026, 7, 1);

            // Single CIF invoice: Line 10 = Hilux ($30,000), Line 20 = LC300 ($60,000), Line 30 = Freight ($9,000) assigned to Lines [10, 20]
            var cifDraft = await purchSvc.CreateDocumentAsync(caller, new CreatePurchaseDocumentRequest(
                PurchaseDocType.Invoice, cifVendor.Id, d0,
                Lines:
                [
                    new PurchaseLineInput(PurchaseLineType.Item, 1m, 30000m, ItemId: hilux.Id, LocationCode: "PP-PORT", Description: "Hilux"),
                    new PurchaseLineInput(PurchaseLineType.Item, 1m, 60000m, ItemId: lc300.Id, LocationCode: "PP-PORT", Description: "LC300"),
                    new PurchaseLineInput(
                        PurchaseLineType.ItemCharge, 1m, 9000m,
                        ItemChargeCode: "FREIGHT",
                        ChargeAllocationMethod: LandedCostAllocationMethod.Amount,
                        ChargeTargetDocLineNos: [10, 20],
                        Description: "CIF Ocean Freight (same invoice)"),
                ],
                VendorInvoiceNo: "CIF-2026-001"));

            var cifPosted = await purchSvc.PostDocumentAsync(caller, cifDraft.Id);
            Assert.Equal(PurchaseDocStatus.Posted, cifPosted.Status);

            var entries = (await invSvc.ListEntriesAsync(caller)).Where(e => !e.Reversed).OrderBy(e => e.EntryNo).ToList();
            Assert.Equal(2, entries.Count);
            Assert.Equal(33000m, entries[0].UnitCost);
            Assert.Equal(66000m, entries[1].UnitCost);

            var invGl = (await reportSvc.ListEntriesAsync(caller, new GlEntryFilter(AccountId: invAcct.Id))).Sum(e => e.Amount);
            var apGl = (await reportSvc.ListEntriesAsync(caller, new GlEntryFilter(AccountId: apAcct.Id))).Sum(e => e.Amount);
            Assert.Equal(99000m, invGl);
            Assert.Equal(-99000m, apGl);

            // Reversing the combined CIF invoice must reverse both ILEs and all VEs cleanly to 0
            var rev = await purchSvc.ReverseDocumentAsync(caller, cifPosted.Id, new ReversePurchaseDocumentRequest(
                ReversalDate: d0.AddDays(1), ReasonCode: "VOID"));
            Assert.Equal(PurchaseDocStatus.Reversed, rev.Status);
            var invGlAfterRev = (await reportSvc.ListEntriesAsync(caller, new GlEntryFilter(AccountId: invAcct.Id))).Sum(e => e.Amount);
            Assert.Equal(0m, invGlAfterRev);
            var activeEntries = (await invSvc.ListEntriesAsync(caller)).Where(e => !e.Reversed).ToList();
            Assert.Empty(activeEntries);
        }
        finally
        {
            await DropSchemaAsync(connStr, schema);
        }
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Area", "BackendInventory")]
    public async Task LandedCost_Preview_ShowsEntriesWithoutPosting_AndPostMatchesPreview()
    {
        var (factory, schema, caller, connStr) = await CreateIsolatedBookAsync();
        try
        {
            await using var _ = factory;
            var acctSvc = new GlAccountService(factory);
            var invSvc = new InventoryService(factory);
            var reportSvc = new GlReportService(factory);

            async Task<int> AcctAsync(string code, AccountCategory cat) => (await acctSvc.CreateAccountAsync(caller, new CreateGlAccountRequest(
                Code: code, Name: code, Category: cat, IncomeBalance: cat == AccountCategory.Expense ? IncomeBalance.IncomeStatement : IncomeBalance.BalanceSheet,
                AccountType: AccountType.Posting, DirectPosting: true))).Id;
            var inv = await AcctAsync("91210", AccountCategory.Assets);
            var cogs = await AcctAsync("95010", AccountCategory.Expense);
            var adj = await AcctAsync("95090", AccountCategory.Expense);
            var clearing = await AcctAsync("92190", AccountCategory.Liabilities);

            await invSvc.UpsertLocationAsync(caller, new UpsertLocationRequest("MAIN", "Main"));
            await invSvc.UpsertPostingGroupAsync(caller, new UpsertInvPostingGroupRequest("G", "Goods"));
            await invSvc.UpsertPostingSetupAsync(caller, new UpsertInvPostingSetupRequest(
                LocationCode: "MAIN", InventoryPostingGroupCode: "G", InventoryAccountId: inv, CogsAccountId: cogs, AdjustmentAccountId: adj));
            var item = await invSvc.UpsertItemAsync(caller, new UpsertItemRequest(
                ItemNo: "LC-1", Description: "Item", Type: ItemType.Inventory, CostingMethod: CostingMethod.Fifo, TrackingPolicy: TrackingPolicy.None,
                BaseUnitOfMeasure: "PCS", InventoryPostingGroupCode: "G", StandardCost: 0m, UnitPrice: 0m));
            var day = new DateOnly(2026, 6, 10);
            var receipt = await invSvc.PostReceiptAsync(caller, new PostInventoryReceiptRequest(item.Id, "MAIN", day, 2m, 100m, adj, DocumentNo: "R1"));

            async Task<decimal> GlAsync(int id) => (await reportSvc.ListEntriesAsync(caller, new GlEntryFilter(AccountId: id))).Sum(e => e.Amount);
            var req = new AllocateLandedCostRequest(day, 20m, clearing, LandedCostAllocationMethod.Amount, [receipt.Id]);

            var preview = await invSvc.PreviewAllocateLandedCostAsync(caller, req);
            Assert.Equal(20m, preview.Entries.Single(e => e.AccountId == inv).Amount);
            Assert.Equal(-20m, preview.Entries.Single(e => e.AccountId == clearing).Amount);
            Assert.Equal(200m, await GlAsync(inv));
            Assert.Equal(100m, (await invSvc.ListEntriesAsync(caller, item.Id)).Single().UnitCost);

            var posted = await invSvc.AllocateLandedCostAsync(caller, req);
            Assert.Equal(preview.Entries[0].DocumentNo, posted.DocumentNo);
            Assert.Equal(220m, await GlAsync(inv));
            Assert.Equal(-20m, await GlAsync(clearing));
            Assert.Equal(110m, (await invSvc.ListEntriesAsync(caller, item.Id)).Single().UnitCost);
        }
        finally
        {
            await DropSchemaAsync(connStr, schema);
        }
    }
}
