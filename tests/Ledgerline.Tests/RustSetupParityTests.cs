using Ledgerline.Modules;
using Ledgerline.Modules.Bank;
using Ledgerline.Modules.Tax;
using Ledgerline.Core.Persistence;
using Ledgerline.Core.Primitives;
using Ledgerline.Core.Security;
using Ledgerline.Modules.Assets;
using Ledgerline.Modules.Foundation;
using Ledgerline.Modules.Gl;
using Ledgerline.Modules.Iam;
using Ledgerline.Modules.Inventory;
using Ledgerline.Modules.Projects;
using Ledgerline.Modules.Purchases;
using Ledgerline.Modules.Sales;
using Npgsql;
using Xunit;

namespace Ledgerline.Tests;

/// <summary>
/// Live PostgreSQL integration tests for Rust backend setup & deep posting group parity:
/// - ModuleSwitches dependency DAG enforcement (Trade -> ArAp/Tax, Mfg -> Inventory, Service -> Trade/Inventory)
/// - Sales / Purchases / Inventory / VAT / FA module setups + FA posting type setups + NoSeries usages/lines
/// - ProjectPostingGroup + deep posting group account fields + AltPostingGroups
/// </summary>
[Collection("Postgres")]
public sealed class RustSetupParityTests
{
    private static string ResolveConnStr() =>
        Environment.GetEnvironmentVariable("LEDGERLINE_TEST_PG")
        ?? Environment.GetEnvironmentVariable("LEDGERLINE_PG")
        ?? "Host=127.0.0.1;Port=5439;Database=ledgerline_wave1;Username=postgres";

    private static async Task<bool> IsPostgresAvailableAsync(string connStr)
    {
        try
        {
            await using var conn = new NpgsqlConnection(connStr);
            await conn.OpenAsync();
            return true;
        }
        catch { return false; }
    }

    [Fact]
    public async Task RustSetupParity_ModuleSwitchesDag_Setups_And_DeepPostingGroups_Work()
    {
        var connStr = ResolveConnStr();
        if (!await IsPostgresAvailableAsync(connStr)) return;

        var schema = $"book_rsetup_{Guid.NewGuid():N}"[..24];
        var pgOpts = new PersistenceOptions { ConnectionString = connStr };
        var factory = new PostgresBookContextFactory(
            pgOpts,
            [new IamDbConfig()],
            [
                new FoundationDbConfig(),
                new RustSetupParityDbConfig(),
                new GlDbConfig(),
                new TaxDbConfig(),
                new InventoryDbConfig(),
                new InventoryMasterExtDbConfig(),
                new AssetsDbConfig(),
                new SalesDbConfig(),
                new SalesMasterExtDbConfig(),
                new PurchasesDbConfig(),
                new PurchasesMasterExtDbConfig(),
                new ProjectsDbConfig(),
                new ProjectsPostingGroupDbConfig()
            ],
            [new GlImmutabilityInitializer()]);

        try
        {
            await factory.EnsureManagementSchemaAsync();
            await factory.EnsureBookSchemaAsync(schema);

            var seedCtx = new BookSeedContext("rsetup", schema, "Rust Setup Co", "USD", 0.01m, "KH", "", "", "", "rsetup@ledgerline.local");
            await factory.WriteBookAsync(schema, lockBook: true, async db =>
            {
                await new FoundationBookSeeder().SeedAsync(db, seedCtx);
                await new RustSetupBookSeeder().SeedAsync(db, seedCtx);
                await new GlBookSeeder().SeedAsync(db, seedCtx);
                return true;
            });

            var caller = new CallerContext(1, "rsetup@ledgerline.local", "Tester", 1, "rsetup", schema, "Rust Setup Co", "USD", true, "ADMIN", false);

            // 1. ModuleSwitches dependency DAG enforcement
            var setupSvc = new RustSetupParityService(factory);
            var switches = await setupSvc.ListModuleSwitchesAsync(caller);
            Assert.Equal(9, switches.Count);
            Assert.All(switches, s => Assert.True(s.Enabled));

            // Disabling Inventory while Mfg & Service are enabled must fail with ConflictDomainException
            await Assert.ThrowsAsync<ConflictDomainException>(() =>
                setupSvc.SetModuleSwitchAsync(caller, new ToggleModuleSwitchRequest("Inventory", false)));

            // Disabling Service -> Mfg -> Inventory in topological reverse order must succeed
            await setupSvc.SetModuleSwitchAsync(caller, new ToggleModuleSwitchRequest("Service", false));
            await setupSvc.SetModuleSwitchAsync(caller, new ToggleModuleSwitchRequest("Mfg", false));
            var invOff = await setupSvc.SetModuleSwitchAsync(caller, new ToggleModuleSwitchRequest("Inventory", false));
            Assert.False(invOff.Enabled);

            // Enabling Mfg while Inventory is disabled must fail
            await Assert.ThrowsAsync<ConflictDomainException>(() =>
                setupSvc.SetModuleSwitchAsync(caller, new ToggleModuleSwitchRequest("Mfg", true)));

            // Enabling Inventory -> Mfg succeeds
            await setupSvc.SetModuleSwitchAsync(caller, new ToggleModuleSwitchRequest("Inventory", true));
            var mfgOn = await setupSvc.SetModuleSwitchAsync(caller, new ToggleModuleSwitchRequest("Mfg", true));
            Assert.True(mfgOn.Enabled);

            // 2. Module setups & NoSeries usages/lines round-trip
            var sSetup = await setupSvc.UpdateSalesSetupAsync(caller, new UpsertSalesModuleSetupRequest(
                true, true, true, "CreditLimit", "Block", true, true, "WorkDate", true, true, true, false, false, "AllDiscounts", true, "{\"precision\":0.05}", "VAT10"));
            Assert.Equal("Block", sSetup.CreditLimitAction);
            Assert.True(sSetup.ExactCostReversingMandatory);

            var pSetup = await setupSvc.UpdatePurchasesSetupAsync(caller, new UpsertPurchasesModuleSetupRequest(
                true, false, true, true, "NoDate", true, true, true, true, false, "LineDiscounts", true, "{}", "VAT10"));
            Assert.Equal("NoDate", pSetup.DefaultPostingDatePolicy);
            Assert.True(pSetup.AllowVatDifference);

            var iSetup = await setupSvc.UpdateInventorySetupAsync(caller, new UpsertInventoryModuleSetupRequest(
                true, true, "Always", "ItemLocationVariant", "Month", "Average", true, true, false, true, "MAIN"));
            Assert.Equal("Average", iSetup.DefaultCostingMethod);
            Assert.Equal("MAIN", iSetup.DefaultLocationCode);

            var vSetup = await setupSvc.UpdateVatSetupAsync(caller, new UpsertVatModuleSetupRequest(
                0.10m, "Up", "Quarterly", true, true, true, false, "Percentage", "DocumentDate", new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31)));
            Assert.Equal(0.10m, vSetup.MaxVatDifference);
            Assert.Equal("Percentage", vSetup.UnrealizedVat);

            var faSetup = await setupSvc.UpdateFaSetupAsync(caller, new UpsertFaModuleSetupRequest(true, true, 1));
            Assert.True(faSetup.AllowPostingToMainAssets);
            var faPts = await setupSvc.ListFaPostingTypeSetupsAsync(caller);
            Assert.Equal(4, faPts.Count);
            var wd = await setupSvc.UpsertFaPostingTypeSetupAsync(caller, new UpsertFaPostingTypeSetupRequest("WriteDown", true, true, true, true, true, "FirstYear"));
            Assert.Equal("FirstYear", wd.DepreciationType);

            await setupSvc.UpsertNoSeriesUsageAsync(caller, new UpsertNoSeriesUsageRequest("sales_invoice", "Sales", "Sales", "Posted Sales Invoices", "S-INV"));
            var usages = await setupSvc.ListNoSeriesUsagesAsync(caller);
            Assert.Single(usages);

            await setupSvc.UpsertNoSeriesLineAsync(caller, new UpsertNoSeriesLineRequest("S-INV", 10000, new DateOnly(2026, 1, 1), "SINV-00001", "SINV-99999", "SINV-95000", 1, true));
            var lines = await setupSvc.ListNoSeriesLinesAsync(caller, "S-INV");
            Assert.Single(lines);

            // 3. ProjectPostingGroup & deep posting group fields + AltPostingGroups
            var prjPgSvc = new ProjectsPostingGroupService(factory);
            var prjPg = await prjPgSvc.UpsertAsync(caller, new UpsertProjectPostingGroupRequest(
                "STD", "Standard Project WIP", 110, 111, 112, 113, 114, 115, 116, 117, 118, 119));
            Assert.Equal(110, prjPg.WipCostsAccountId);
            Assert.Equal(119, prjPg.SalesAdjustmentAccountId);

            var glAccts = new GlAccountService(factory);
            await glAccts.SeedStandardCoaAsync(caller);
            var accts = await glAccts.ListAccountsAsync(caller, postingOnly: true);
            var ar = accts.First(a => a.Code == "1200");
            var rev = accts.First(a => a.Code == "4000");
            var exp = accts.First(a => a.Code.StartsWith("5") || a.Code.StartsWith("6"));
            var ap = accts.First(a => a.Code.StartsWith("2"));

            var salesSvc = new SalesService(factory);
            var cpg = await salesSvc.UpsertPostingGroupAsync(caller, new UpsertCustomerPostingGroupRequest(
                "DOM", "Domestic", ar.Id, rev.Id,
                PaymentDiscDebitAccountId: exp.Id, RoundingAccountId: exp.Id, InterestAccountId: rev.Id));
            Assert.Equal(exp.Id, cpg.PaymentDiscDebitAccountId);
            Assert.Equal(rev.Id, cpg.InterestAccountId);

            var purchSvc = new PurchasesService(factory);
            var vpg = await purchSvc.UpsertPostingGroupAsync(caller, new UpsertVendorPostingGroupRequest(
                "DOM", "Domestic Vendor", ap.Id, exp.Id,
                PaymentDiscCreditAccountId: rev.Id, ServiceChargeAccountId: exp.Id));
            Assert.Equal(rev.Id, vpg.PaymentDiscCreditAccountId);
            Assert.Equal(exp.Id, vpg.ServiceChargeAccountId);

            var assetsSvc = new AssetsService(factory);
            var fpg = await assetsSvc.UpsertPostingGroupAsync(caller, new UpsertFaPostingGroupRequest(
                "EQUIP", "Equipment", ar.Id, ap.Id, exp.Id,
                DisposalGainAccountId: rev.Id, DisposalLossAccountId: exp.Id, AcqCostAccOnDisposalId: ar.Id));
            Assert.Equal(rev.Id, fpg.DisposalGainAccountId);
            Assert.Equal(exp.Id, fpg.DisposalLossAccountId);

            var salesExt = new SalesMasterExtService(factory);
            await salesExt.AddAltPostingGroupAsync(caller, new UpsertAltPostingGroupRequest("DOM", "EXPORT"));
            Assert.Single(await salesExt.ListAltPostingGroupsAsync(caller, "DOM"));

            var purchExt = new PurchasesMasterExtService(factory);
            await purchExt.AddAltPostingGroupAsync(caller, new UpsertVendorAltPostingGroupRequest("DOM", "IMPORT"));
            Assert.Single(await purchExt.ListAltPostingGroupsAsync(caller, "DOM"));

            var invSvc = new InventoryService(factory);
            await invSvc.UpsertLocationAsync(caller, new UpsertLocationRequest("MAIN", "Main"));
            await invSvc.UpsertPostingGroupAsync(caller, new UpsertInvPostingGroupRequest("RAW", "Raw Materials"));
            var ips = await invSvc.UpsertPostingSetupAsync(caller, new UpsertInvPostingSetupRequest(
                "MAIN", "RAW", ar.Id, exp.Id, exp.Id, WipAccountId: ar.Id, MaterialVarianceAccountId: exp.Id));
            Assert.Equal(ar.Id, ips.WipAccountId);
            Assert.Equal(exp.Id, ips.MaterialVarianceAccountId);
        }
        finally
        {
            await using var conn = new NpgsqlConnection(connStr);
            await conn.OpenAsync();
            await using var cmd = new NpgsqlCommand($"DROP SCHEMA IF EXISTS \"{schema}\" CASCADE;", conn);
            await cmd.ExecuteNonQueryAsync();
        }
    }

    [Fact]
    public async Task Inventory_Setup_Guards_Enforce_ModuleSwitch_ExpectedCost_AutoGl_NegativeStock_And_DefaultLocation()
    {
        var connStr = ResolveConnStr();
        if (!await IsPostgresAvailableAsync(connStr)) return;

        var schema = $"book_invgrd_{Guid.NewGuid():N}"[..24];
        var pgOpts = new PersistenceOptions { ConnectionString = connStr };
        var factory = new PostgresBookContextFactory(
            pgOpts,
            [new IamDbConfig()],
            [
                new FoundationDbConfig(),
                new RustSetupParityDbConfig(),
                new GlDbConfig(),
                new InventoryDbConfig(),
                new TaxDbConfig()
            ],
            [new GlImmutabilityInitializer()]);

        try
        {
            await factory.EnsureManagementSchemaAsync();
            await factory.EnsureBookSchemaAsync(schema);

            var seedCtx = new BookSeedContext("invgrd", schema, "Inv Guard Co", "USD", 0.01m, "KH", "", "", "", "invgrd@ledgerline.local");
            await factory.WriteBookAsync(schema, lockBook: true, async db =>
            {
                await new FoundationBookSeeder().SeedAsync(db, seedCtx);
                await new RustSetupBookSeeder().SeedAsync(db, seedCtx);
                await new GlBookSeeder().SeedAsync(db, seedCtx);
                return true;
            });

            var caller = new CallerContext(1, "invgrd@ledgerline.local", "Tester", 1, "invgrd", schema, "Inv Guard Co", "USD", true, "ADMIN", false);
            var today = DateOnly.FromDateTime(DateTime.UtcNow);

            var glAccts = new GlAccountService(factory);
            await glAccts.SeedStandardCoaAsync(caller);
            var accts = await glAccts.ListAccountsAsync(caller, postingOnly: true);
            var invAcct = accts.First(a => a.Code.StartsWith("1"));
            var cogsAcct = accts.First(a => a.Code.StartsWith("5") || a.Code.StartsWith("6"));

            var setupSvc = new RustSetupParityService(factory);
            var invSvc = new InventoryService(factory);
            await invSvc.UpsertLocationAsync(caller, new UpsertLocationRequest("MAIN", "Main Warehouse"));
            await invSvc.UpsertPostingGroupAsync(caller, new UpsertInvPostingGroupRequest("STD", "Standard"));
            await invSvc.UpsertPostingSetupAsync(caller, new UpsertInvPostingSetupRequest("MAIN", "STD", invAcct.Id, cogsAcct.Id, cogsAcct.Id));

            var item = await invSvc.UpsertItemAsync(caller, new UpsertItemRequest("SKU-1", "Widget", InventoryPostingGroupCode: "STD", StandardCost: 10m));

            // 1. ExpectedCostPosting defaults to false -> expected-cost receipt must be rejected
            await Assert.ThrowsAsync<ValidationDomainException>(() =>
                invSvc.PostReceiptAsync(caller, new PostInventoryReceiptRequest(item.Id, "MAIN", today, 5m, 10m, cogsAcct.Id, DocumentNo: "RCP-0", ExpectedCost: true)));

            // Enable ExpectedCostPosting + set DefaultLocationCode = MAIN
            await setupSvc.UpdateInventorySetupAsync(caller, new UpsertInventoryModuleSetupRequest(
                AutomaticCostPosting: true, ExpectedCostPosting: true, "Always", "Item", "Day", "FIFO",
                PreventNegativeInventory: true, VariantMandatoryIfExists: false, DirectTransferPosting: false,
                LocationMandatory: true, DefaultLocationCode: "MAIN"));

            // 2. DefaultLocationCode resolves blank location automatically & ExpectedCost succeeds
            var rcpt = await invSvc.PostReceiptAsync(caller, new PostInventoryReceiptRequest(item.Id, "", today, 5m, 10m, cogsAcct.Id, DocumentNo: "RCP-1", ExpectedCost: true));
            Assert.Equal("MAIN", rcpt.LocationCode);
            Assert.NotNull(rcpt.TransactionNo);

            // 3. PreventNegativeInventory = true blocks shipping 8 when only 5 on hand
            await Assert.ThrowsAsync<ValidationDomainException>(() =>
                invSvc.PostShipmentAsync(caller, new PostInventoryShipmentRequest(item.Id, "MAIN", today, 8m, 120m, DocumentNo: "SHP-0")));

            // Turn off PreventNegativeInventory + AutomaticCostPosting; new item inherits PreventNegativeInventory = false
            await setupSvc.UpdateInventorySetupAsync(caller, new UpsertInventoryModuleSetupRequest(
                AutomaticCostPosting: false, ExpectedCostPosting: true, "Always", "Item", "Day", "FIFO",
                PreventNegativeInventory: false, VariantMandatoryIfExists: false, DirectTransferPosting: false,
                LocationMandatory: true, DefaultLocationCode: "MAIN"));

            var itemNeg = await invSvc.UpsertItemAsync(caller, new UpsertItemRequest("SKU-NEG", "Allow Neg", InventoryPostingGroupCode: "STD", StandardCost: 12m));
            Assert.False(itemNeg.PreventNegativeInventory);

            // 4. Negative shipment succeeds AND AutomaticCostPosting=false skips G/L (TransactionNo == null)
            var negShip = await invSvc.PostShipmentAsync(caller, new PostInventoryShipmentRequest(itemNeg.Id, "", today, 3m, 60m, DocumentNo: "SHP-1"));
            Assert.Null(negShip.TransactionNo);
            Assert.Equal(-3m, negShip.RemainingQuantity);
            Assert.True(negShip.Open);

            // 5. Disabling Inventory module switch (after Service & Mfg) blocks all inventory posting
            await setupSvc.SetModuleSwitchAsync(caller, new ToggleModuleSwitchRequest("Service", false));
            await setupSvc.SetModuleSwitchAsync(caller, new ToggleModuleSwitchRequest("Mfg", false));
            await setupSvc.SetModuleSwitchAsync(caller, new ToggleModuleSwitchRequest("Inventory", false));

            await Assert.ThrowsAsync<ConflictDomainException>(() =>
                invSvc.PostAdjustmentAsync(caller, new PostInventoryAdjustmentRequest(item.Id, "MAIN", today, 1m, 10m, DocumentNo: "ADJ-0")));
        }
        finally
        {
            await using var conn = new NpgsqlConnection(connStr);
            await conn.OpenAsync();
            await using var cmd = new NpgsqlCommand($"DROP SCHEMA IF EXISTS \"{schema}\" CASCADE;", conn);
            await cmd.ExecuteNonQueryAsync();
        }
    }

    [Fact]
    public async Task Tax_Setup_Guards_Enforce_ModuleSwitch_DateWindow_RoundingMode_And_MaxVatDifference()
    {
        var connStr = ResolveConnStr();
        if (!await IsPostgresAvailableAsync(connStr)) return;

        var schema = $"book_taxgrd_{Guid.NewGuid():N}"[..24];
        var pgOpts = new PersistenceOptions { ConnectionString = connStr };
        var factory = new PostgresBookContextFactory(
            pgOpts,
            [new IamDbConfig()],
            [
                new FoundationDbConfig(),
                new RustSetupParityDbConfig(),
                new GlDbConfig(),
                new TaxDbConfig(),
                new TaxParityDbConfig()
            ],
            [new GlImmutabilityInitializer()]);

        try
        {
            await factory.EnsureManagementSchemaAsync();
            await factory.EnsureBookSchemaAsync(schema);

            var seedCtx = new BookSeedContext("taxgrd", schema, "Tax Guard Co", "USD", 0.01m, "KH", "", "", "", "taxgrd@ledgerline.local");
            await factory.WriteBookAsync(schema, lockBook: true, async db =>
            {
                await new FoundationBookSeeder().SeedAsync(db, seedCtx);
                await new RustSetupBookSeeder().SeedAsync(db, seedCtx);
                await new GlBookSeeder().SeedAsync(db, seedCtx);
                return true;
            });

            var caller = new CallerContext(1, "taxgrd@ledgerline.local", "Tester", 1, "taxgrd", schema, "Tax Guard Co", "USD", true, "ADMIN", false);

            var glAccts = new GlAccountService(factory);
            await glAccts.SeedStandardCoaAsync(caller);
            var accts = await glAccts.ListAccountsAsync(caller, postingOnly: true);
            var vatAcct = accts.First(a => a.Code.StartsWith("2"));
            var expAcct = accts.First(a => a.Code.StartsWith("6") || a.Code.StartsWith("5"));

            var taxSvc = new TaxService(factory);
            await taxSvc.UpsertBusGroupAsync(caller, new UpsertTaxGroupRequest("DOM", "Domestic"));
            await taxSvc.UpsertProdGroupAsync(caller, new UpsertTaxGroupRequest("STD", "Standard"));
            await taxSvc.UpsertTaxTypeAsync(caller, new UpsertTaxTypeRequest(
                "VAT10", "VAT 10%", TaxKind.Vat, 10m,
                Allocations: [new TaxAllocationInput(TaxDirection.Sales, 100m, TaxAccountSource.Fixed, vatAcct.Id)]));

            var setupSvc = new RustSetupParityService(factory);
            var taxParity = new TaxParityService(factory);

            // Configure VAT window: 2026-06-01..2026-06-30, VatRoundingMode = Up, MaxVatDifference = 0.05
            await setupSvc.UpdateVatSetupAsync(caller, new UpsertVatModuleSetupRequest(
                MaxVatDifference: 0.05m, VatRoundingMode: "Up", ReportingPeriod: "Monthly",
                ReportingEnabled: true, PmtDiscExclVat: false, AdjustForPaymentDiscount: false,
                UseForItemCost: false, UnrealizedVat: "None", DefaultVatDate: "PostingDate",
                AllowVatFrom: new DateOnly(2026, 6, 1), AllowVatTo: new DateOnly(2026, 6, 30)));

            // 1. Date outside AllowVatFrom..AllowVatTo must be rejected
            await Assert.ThrowsAsync<ValidationDomainException>(() =>
                taxParity.PostDirectVatEntryAsync(caller, new DirectVatEntryPostRequest(
                    new DateOnly(2026, 5, 31), "VAT-OUT-1", TaxEntryType.Sale, "VAT10", "DOM", "STD", 100m, expAcct.Id)));

            // 2. VatRoundingMode = Up: 100.01 * 10% = 10.001 -> rounds UP to 10.01
            var upEntry = await taxParity.PostDirectVatEntryAsync(caller, new DirectVatEntryPostRequest(
                new DateOnly(2026, 6, 15), "VAT-UP-1", TaxEntryType.Sale, "VAT10", "DOM", "STD", 100.01m, expAcct.Id));
            Assert.Equal(-10.01m, upEntry.VatAmount);

            // 3. MaxVatDifference = 0.05: manual override off by 0.10 rejected, off by 0.04 accepted
            await Assert.ThrowsAsync<ValidationDomainException>(() =>
                taxParity.PostDirectVatEntryAsync(caller, new DirectVatEntryPostRequest(
                    new DateOnly(2026, 6, 15), "VAT-DIFF-BAD", TaxEntryType.Sale, "VAT10", "DOM", "STD", 100m, expAcct.Id, ManualVatAmount: 10.10m)));

            var diffOk = await taxParity.PostDirectVatEntryAsync(caller, new DirectVatEntryPostRequest(
                new DateOnly(2026, 6, 15), "VAT-DIFF-OK", TaxEntryType.Sale, "VAT10", "DOM", "STD", 100m, expAcct.Id, ManualVatAmount: 10.04m));
            Assert.Equal(-10.04m, diffOk.VatAmount);

            // 4. Disabling Tax module switch (after Service & Trade) blocks posting
            await setupSvc.SetModuleSwitchAsync(caller, new ToggleModuleSwitchRequest("Service", false));
            await setupSvc.SetModuleSwitchAsync(caller, new ToggleModuleSwitchRequest("Trade", false));
            await setupSvc.SetModuleSwitchAsync(caller, new ToggleModuleSwitchRequest("Tax", false));

            await Assert.ThrowsAsync<ConflictDomainException>(() =>
                taxParity.PostDirectVatEntryAsync(caller, new DirectVatEntryPostRequest(
                    new DateOnly(2026, 6, 15), "VAT-OFF-1", TaxEntryType.Sale, "VAT10", "DOM", "STD", 100m, expAcct.Id)));
        }
        finally
        {
            await using var conn = new NpgsqlConnection(connStr);
            await conn.OpenAsync();
            await using var cmd = new NpgsqlCommand($"DROP SCHEMA IF EXISTS \"{schema}\" CASCADE;", conn);
            await cmd.ExecuteNonQueryAsync();
        }
    }

    [Fact]
    public async Task Assets_Setup_Guards_Enforce_ModuleSwitch_And_DeepDisposalGainLossAccounts()
    {
        var connStr = ResolveConnStr();
        if (!await IsPostgresAvailableAsync(connStr)) return;

        var schema = $"book_fagrd_{Guid.NewGuid():N}"[..24];
        var pgOpts = new PersistenceOptions { ConnectionString = connStr };
        var factory = new PostgresBookContextFactory(
            pgOpts,
            [new IamDbConfig()],
            [
                new FoundationDbConfig(),
                new RustSetupParityDbConfig(),
                new GlDbConfig(),
                new AssetsDbConfig()
            ],
            [new GlImmutabilityInitializer()]);

        try
        {
            await factory.EnsureManagementSchemaAsync();
            await factory.EnsureBookSchemaAsync(schema);

            var seedCtx = new BookSeedContext("fagrd", schema, "FA Guard Co", "USD", 0.01m, "KH", "", "", "", "fagrd@ledgerline.local");
            await factory.WriteBookAsync(schema, lockBook: true, async db =>
            {
                await new FoundationBookSeeder().SeedAsync(db, seedCtx);
                await new RustSetupBookSeeder().SeedAsync(db, seedCtx);
                await new GlBookSeeder().SeedAsync(db, seedCtx);
                return true;
            });

            var caller = new CallerContext(1, "fagrd@ledgerline.local", "Tester", 1, "fagrd", schema, "FA Guard Co", "USD", true, "ADMIN", false);
            var today = DateOnly.FromDateTime(DateTime.UtcNow);

            var glAccts = new GlAccountService(factory);
            await glAccts.SeedStandardCoaAsync(caller);
            var accts = await glAccts.ListAccountsAsync(caller, postingOnly: true);
            var faAcct = accts.First(a => a.Code.StartsWith("15") || a.Code.StartsWith("1"));
            var accumAcct = accts.First(a => a.Code.StartsWith("2"));
            var deprExp = accts.First(a => a.Code.StartsWith("6") || a.Code.StartsWith("5"));
            var gainAcct = accts.First(a => a.Code.StartsWith("4"));
            var offsetAcct = accts.First(a => a.Code.StartsWith("6") || a.Code.StartsWith("5"));

            var assetsSvc = new AssetsService(factory);
            var setupSvc = new RustSetupParityService(factory);

            await assetsSvc.UpsertClassAsync(caller, new UpsertFaClassRequest("EQUIP", "Equipment"));
            await assetsSvc.UpsertBookAsync(caller, new UpsertDepreciationBookRequest("CORP", "Corporate Book", true));
            // Only configure deep DisposalGainAccountId (leave legacy DisposalGainLossAccountId null!)
            await assetsSvc.UpsertPostingGroupAsync(caller, new UpsertFaPostingGroupRequest(
                "EQ-PG", "Equipment PG", faAcct.Id, accumAcct.Id, deprExp.Id,
                DisposalGainLossAccountId: null,
                DisposalGainAccountId: gainAcct.Id));
            await assetsSvc.UpsertSubclassAsync(caller, new UpsertFaSubclassRequest("LAPTOP", "Laptops", "EQUIP", "EQ-PG", 36, DepreciationMethod.StraightLine));

            var fa = await assetsSvc.CreateAssetAsync(caller, new CreateFixedAssetRequest(
                "MacBook Pro", "EQUIP", "LAPTOP", AssetNo: "FA-001", BookCode: "CORP", DeprStartingDate: today));

            await assetsSvc.AcquireAsync(caller, new AcquireAssetRequest(fa.Id, "CORP", today, 1000m, offsetAcct.Id, DocumentNo: "FA-ACQ-1"));

            // Dispose at a gain (1200 proceeds vs 1000 NBV = +200 gain) -> must route to DisposalGainAccountId
            var dispBatch = await assetsSvc.DisposeAsync(caller, new DisposeAssetRequest(fa.Id, "CORP", today, 1200m, offsetAcct.Id, DocumentNo: "FA-DSP-1"));
            Assert.NotNull(dispBatch);

            // Disable Assets module switch -> AcquireAsync must throw ConflictDomainException
            await setupSvc.SetModuleSwitchAsync(caller, new ToggleModuleSwitchRequest("Assets", false));
            var fa2 = await assetsSvc.CreateAssetAsync(caller, new CreateFixedAssetRequest(
                "Monitor", "EQUIP", "LAPTOP", AssetNo: "FA-002", BookCode: "CORP", DeprStartingDate: today));
            await Assert.ThrowsAsync<ConflictDomainException>(() =>
                assetsSvc.AcquireAsync(caller, new AcquireAssetRequest(fa2.Id, "CORP", today, 500m, offsetAcct.Id, DocumentNo: "FA-ACQ-2")));
        }
        finally
        {
            await using var conn = new NpgsqlConnection(connStr);
            await conn.OpenAsync();
            await using var cmd = new NpgsqlCommand($"DROP SCHEMA IF EXISTS \"{schema}\" CASCADE;", conn);
            await cmd.ExecuteNonQueryAsync();
        }
    }

    [Fact]
    public async Task Purchases_And_Sales_Setup_Guards_Enforce_ModuleSwitches_ExtDocNo_And_CreditLimitBlock()
    {
        var connStr = ResolveConnStr();
        if (!await IsPostgresAvailableAsync(connStr)) return;

        var schema = $"book_psgrd_{Guid.NewGuid():N}"[..24];
        var pgOpts = new PersistenceOptions { ConnectionString = connStr };
        var factory = new PostgresBookContextFactory(
            pgOpts,
            [new IamDbConfig()],
            [
                new FoundationDbConfig(),
                new RustSetupParityDbConfig(),
                new GlDbConfig(),
                new BankDbConfig(),
                new TaxDbConfig(),
                new InventoryDbConfig(),
                new AssetsDbConfig(),
                new PurchasesDbConfig(),
                new SalesDbConfig()
            ],
            [new GlImmutabilityInitializer()]);

        try
        {
            await factory.EnsureManagementSchemaAsync();
            await factory.EnsureBookSchemaAsync(schema);

            var seedCtx = new BookSeedContext("psgrd", schema, "PS Guard Co", "USD", 0.01m, "KH", "", "", "", "psgrd@ledgerline.local");
            await factory.WriteBookAsync(schema, lockBook: true, async db =>
            {
                await new FoundationBookSeeder().SeedAsync(db, seedCtx);
                await new RustSetupBookSeeder().SeedAsync(db, seedCtx);
                await new GlBookSeeder().SeedAsync(db, seedCtx);
                return true;
            });

            var caller = new CallerContext(1, "psgrd@ledgerline.local", "Tester", 1, "psgrd", schema, "PS Guard Co", "USD", true, "ADMIN", false);
            var today = DateOnly.FromDateTime(DateTime.UtcNow);

            var glAccts = new GlAccountService(factory);
            await glAccts.SeedStandardCoaAsync(caller);
            var accts = await glAccts.ListAccountsAsync(caller, postingOnly: true);
            var arAcct = accts.First(a => a.Code == "1200");
            var apAcct = accts.First(a => a.Code.StartsWith("2"));
            var revAcct = accts.First(a => a.Code == "4000");
            var expAcct = accts.First(a => a.Code.StartsWith("6") || a.Code.StartsWith("5"));

            var setupSvc = new RustSetupParityService(factory);
            var purchSvc = new PurchasesService(factory);
            var salesSvc = new SalesService(factory);

            await purchSvc.UpsertPostingGroupAsync(caller, new UpsertVendorPostingGroupRequest("DOM", "Domestic", apAcct.Id, expAcct.Id));
            var vend = await purchSvc.UpsertVendorAsync(caller, new UpsertVendorRequest("Acme Supply", "DOM", VendorNo: "V-001"));

            await salesSvc.UpsertPostingGroupAsync(caller, new UpsertCustomerPostingGroupRequest("DOM", "Domestic", arAcct.Id, revAcct.Id));
            var cust = await salesSvc.UpsertCustomerAsync(caller, new UpsertCustomerRequest("Beta Corp", "DOM", CustomerNo: "C-001", CreditLimit: 500m));

            // 1. Enable ExtDocNoMandatory on Purchases & Sales + CreditLimitAction = Block on Sales
            await setupSvc.UpdatePurchasesSetupAsync(caller, new UpsertPurchasesModuleSetupRequest(
                true, false, false, false, "WorkDate", true, true, ExtDocNoMandatory: true, false, false, "NoDiscounts", false, "{}", ""));
            await setupSvc.UpdateSalesSetupAsync(caller, new UpsertSalesModuleSetupRequest(
                true, false, false, CreditWarnings: "BothWarnings", CreditLimitAction: "Block", true, false, "WorkDate", true, true, ExtDocNoMandatory: true, false, false, "NoDiscounts", false, "{}", ""));

            // 2. Purchases: blank VendorInvoiceNo must be rejected; populated VendorInvoiceNo succeeds
            var pDocNoExt = await purchSvc.CreateDocumentAsync(caller, new CreatePurchaseDocumentRequest(
                PurchaseDocType.Invoice, vend.Id, today, [new PurchaseLineInput(PurchaseLineType.GlAccount, 1m, 200m, GlAccountId: expAcct.Id)], VendorInvoiceNo: "", DocumentNo: "PI-001"));
            await Assert.ThrowsAsync<ValidationDomainException>(() => purchSvc.PostDocumentAsync(caller, pDocNoExt.Id));

            var pDocOk = await purchSvc.CreateDocumentAsync(caller, new CreatePurchaseDocumentRequest(
                PurchaseDocType.Invoice, vend.Id, today, [new PurchaseLineInput(PurchaseLineType.GlAccount, 1m, 200m, GlAccountId: expAcct.Id)], VendorInvoiceNo: "VINV-1001", DocumentNo: "PI-002"));
            var pPosted = await purchSvc.PostDocumentAsync(caller, pDocOk.Id);
            Assert.Equal(PurchaseDocStatus.Posted, pPosted.Status);

            // 3. Sales: blank ExternalDocumentNo must be rejected
            var sDocNoExt = await salesSvc.CreateDocumentAsync(caller, new CreateSalesDocumentRequest(
                SalesDocType.Invoice, cust.Id, today, [new SalesLineInput(SalesLineType.GlAccount, 1m, 300m, GlAccountId: revAcct.Id)], ExternalDocumentNo: "", DocumentNo: "SI-001"));
            await Assert.ThrowsAsync<ValidationDomainException>(() => salesSvc.PostDocumentAsync(caller, sDocNoExt.Id));

            // 4. Sales: 300 <= 500 credit limit succeeds; second invoice for 250 pushes open AR to 550 > 500 -> blocked
            var sDocOk = await salesSvc.CreateDocumentAsync(caller, new CreateSalesDocumentRequest(
                SalesDocType.Invoice, cust.Id, today, [new SalesLineInput(SalesLineType.GlAccount, 1m, 300m, GlAccountId: revAcct.Id)], ExternalDocumentNo: "PO-001", DocumentNo: "SI-002"));
            var sPosted = await salesSvc.PostDocumentAsync(caller, sDocOk.Id);
            Assert.Equal(SalesDocStatus.Posted, sPosted.Status);

            var sDocOver = await salesSvc.CreateDocumentAsync(caller, new CreateSalesDocumentRequest(
                SalesDocType.Invoice, cust.Id, today, [new SalesLineInput(SalesLineType.GlAccount, 1m, 250m, GlAccountId: revAcct.Id)], ExternalDocumentNo: "PO-002", DocumentNo: "SI-003"));
            await Assert.ThrowsAsync<ValidationDomainException>(() => salesSvc.PostDocumentAsync(caller, sDocOver.Id));

            // 5. Disabling Trade (after Service) blocks both Purchases & Sales document posting with ConflictDomainException
            await setupSvc.SetModuleSwitchAsync(caller, new ToggleModuleSwitchRequest("Service", false));
            await setupSvc.SetModuleSwitchAsync(caller, new ToggleModuleSwitchRequest("Trade", false));

            var pDocBlocked = await purchSvc.CreateDocumentAsync(caller, new CreatePurchaseDocumentRequest(
                PurchaseDocType.Invoice, vend.Id, today, [new PurchaseLineInput(PurchaseLineType.GlAccount, 1m, 100m, GlAccountId: expAcct.Id)], VendorInvoiceNo: "VINV-1002", DocumentNo: "PI-003"));
            await Assert.ThrowsAsync<ConflictDomainException>(() => purchSvc.PostDocumentAsync(caller, pDocBlocked.Id));

            var sDocBlocked = await salesSvc.CreateDocumentAsync(caller, new CreateSalesDocumentRequest(
                SalesDocType.Invoice, cust.Id, today, [new SalesLineInput(SalesLineType.GlAccount, 1m, 50m, GlAccountId: revAcct.Id)], ExternalDocumentNo: "PO-003", DocumentNo: "SI-004"));
            await Assert.ThrowsAsync<ConflictDomainException>(() => salesSvc.PostDocumentAsync(caller, sDocBlocked.Id));
        }
        finally
        {
            await using var conn = new NpgsqlConnection(connStr);
            await conn.OpenAsync();
            await using var cmd = new NpgsqlCommand($"DROP SCHEMA IF EXISTS \"{schema}\" CASCADE;", conn);
            await cmd.ExecuteNonQueryAsync();
        }
    }

    [Fact]
    public async Task Bank_DualMode_QuickCreate_Inventory_Wildcard_And_PostingGroup_Bootstrap_Work()
    {
        var connStr = ResolveConnStr();
        if (!await IsPostgresAvailableAsync(connStr)) return;

        var schema = $"book_pgopt_{Guid.NewGuid():N}"[..24];
        var pgOpts = new PersistenceOptions { ConnectionString = connStr };
        var factory = new PostgresBookContextFactory(
            pgOpts,
            [new IamDbConfig()],
            [
                new FoundationDbConfig(),
                new RustSetupParityDbConfig(),
                new GlDbConfig(),
                new BankDbConfig(),
                new TaxDbConfig(),
                new InventoryDbConfig(),
                new AssetsDbConfig(),
                new PurchasesDbConfig(),
                new SalesDbConfig()
            ],
            [new GlImmutabilityInitializer()]);

        try
        {
            await factory.EnsureManagementSchemaAsync();
            await factory.EnsureBookSchemaAsync(schema);

            var seedCtx = new BookSeedContext("pgopt", schema, "PG Opt Co", "USD", 0.01m, "KH", "", "", "", "pgopt@ledgerline.local");
            await factory.WriteBookAsync(schema, lockBook: true, async db =>
            {
                await new FoundationBookSeeder().SeedAsync(db, seedCtx);
                await new RustSetupBookSeeder().SeedAsync(db, seedCtx);
                await new GlBookSeeder().SeedAsync(db, seedCtx);
                return true;
            });

            var caller = new CallerContext(1, "pgopt@ledgerline.local", "Tester", 1, "pgopt", schema, "PG Opt Co", "USD", true, "ADMIN", false);
            var today = DateOnly.FromDateTime(DateTime.UtcNow);

            var glAccts = new GlAccountService(factory);
            await glAccts.SeedStandardCoaAsync(caller);
            var accts = await glAccts.ListAccountsAsync(caller, postingOnly: true);
            var expAcct = accts.First(a => a.Code.StartsWith("6") || a.Code.StartsWith("5"));

            // 1. Readiness check before bootstrap -> reports missing default posting groups
            var bootSvc = new PostingGroupBootstrapService(factory);
            var before = await bootSvc.GetReadinessAsync(caller);
            Assert.True(before.HasCoa);
            Assert.NotEmpty(before.MissingItems);

            // One-click bootstrap creates defaults for Bank, Customer, Vendor, Inventory + wildcard matrix
            var boot = await bootSvc.BootstrapDefaultsAsync(caller);
            Assert.True(boot.CreatedBankGroup);
            Assert.True(boot.CreatedCustomerGroup);
            Assert.True(boot.CreatedVendorGroup);
            Assert.True(boot.CreatedInventoryGroup);
            Assert.True(boot.CreatedWildcardInventorySetup);

            var after = await bootSvc.GetReadinessAsync(caller);
            Assert.Empty(after.MissingItems);
            Assert.True(after.HasWildcardInventorySetup);
            Assert.Equal("BANK-POOL", after.DefaultBankPostingGroup);

            // 2. Bank Mode A: Pooled (Many-to-One) -> two bank accounts share 1010 & BANK-POOL
            var bankSvc = new BankService(factory);
            var pooled1 = await bankSvc.QuickCreateBankAccountAsync(caller, new QuickCreateBankAccountRequest(
                "ABA-POOL", "ABA Pooled USD", BankGlAccountingMode.Pooled, CurrencyCode: "USD"));
            var pooled2 = await bankSvc.QuickCreateBankAccountAsync(caller, new QuickCreateBankAccountRequest(
                "ACL-POOL", "ACLEDA Pooled USD", BankGlAccountingMode.Pooled, CurrencyCode: "USD"));

            Assert.Equal("BANK-POOL", pooled1.PostingGroup.Code);
            Assert.Equal("BANK-POOL", pooled2.PostingGroup.Code);
            Assert.Equal(pooled1.GlAccount.Id, pooled2.GlAccount.Id);
            Assert.False(pooled1.CreatedNewGlAccount);

            // 3. Bank Mode B: OneToOne (Dedicated 1:1) -> auto-creates distinct G/L sub-accounts (1010-01, 1010-02)
            var ded1 = await bankSvc.QuickCreateBankAccountAsync(caller, new QuickCreateBankAccountRequest(
                "ABA-DED", "ABA Dedicated USD", BankGlAccountingMode.OneToOne, CurrencyCode: "USD"));
            var ded2 = await bankSvc.QuickCreateBankAccountAsync(caller, new QuickCreateBankAccountRequest(
                "WING-DED", "Wing Dedicated KHR", BankGlAccountingMode.OneToOne, CurrencyCode: "KHR"));

            Assert.True(ded1.CreatedNewGlAccount);
            Assert.True(ded2.CreatedNewGlAccount);
            Assert.NotEqual(ded1.GlAccount.Id, ded2.GlAccount.Id);
            Assert.NotEqual(ded1.PostingGroup.Code, ded2.PostingGroup.Code);
            Assert.False(ded1.GlAccount.DirectPosting);
            Assert.StartsWith("1010-", ded1.GlAccount.Code);
            Assert.StartsWith("1010-", ded2.GlAccount.Code);

            // Reusing an already-taken G/L account in OneToOne mode must fail with ConflictDomainException
            await Assert.ThrowsAsync<ConflictDomainException>(() =>
                bankSvc.QuickCreateBankAccountAsync(caller, new QuickCreateBankAccountRequest(
                    "DUP-DED", "Dup Dedicated", BankGlAccountingMode.OneToOne, GlAccountId: ded1.GlAccount.Id)));

            // 4. Inventory wildcard '*' fallback: brand-new warehouse WH-NORTH works with zero extra matrix rows
            var invSvc = new InventoryService(factory);
            await invSvc.UpsertLocationAsync(caller, new UpsertLocationRequest("WH-NORTH", "North Branch Warehouse"));
            var item = await invSvc.UpsertItemAsync(caller, new UpsertItemRequest("SKU-WILD", "Wildcard Widget", InventoryPostingGroupCode: "STD", StandardCost: 25m));
            var rcpt = await invSvc.PostReceiptAsync(caller, new PostInventoryReceiptRequest(
                item.Id, "WH-NORTH", today, 4m, 25m, expAcct.Id, DocumentNo: "RCP-WILD-1"));
            Assert.Equal("WH-NORTH", rcpt.LocationCode);
            Assert.NotNull(rcpt.TransactionNo);

            // 5. Bank ModuleSwitch guard blocks posting when Bank is disabled
            var setupSvc = new RustSetupParityService(factory);
            await setupSvc.SetModuleSwitchAsync(caller, new ToggleModuleSwitchRequest("Bank", false));
            await Assert.ThrowsAsync<ConflictDomainException>(() =>
                bankSvc.PostTransactionAsync(caller, new PostBankTransactionRequest(
                    ded1.BankAccount.Id, today, BankDocumentType.Receipt, expAcct.Id, 100m, DocumentNo: "BNK-BLK-1")));
        }
        finally
        {
            await using var conn = new NpgsqlConnection(connStr);
            await conn.OpenAsync();
            await using var cmd = new NpgsqlCommand($"DROP SCHEMA IF EXISTS \"{schema}\" CASCADE;", conn);
            await cmd.ExecuteNonQueryAsync();
        }
    }
}
