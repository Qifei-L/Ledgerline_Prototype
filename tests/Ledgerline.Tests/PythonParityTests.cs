using Ledgerline.Core.Events;
using Ledgerline.Core.Persistence;
using Ledgerline.Core.Primitives;
using Ledgerline.Core.Security;
using Ledgerline.Modules.Assets;
using Ledgerline.Modules.Bank;
using Ledgerline.Modules.Foundation;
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

namespace Ledgerline.Tests;

/// <summary>
/// Real PostgreSQL 15 integration tests verifying all Python-backend parity features:
/// - L1: EventBus recent ring buffer + SSE stream subscription;
///       Foundation document templates (seed/clone), UoM seed & conversion, book backup create & verify
/// - L3: Tax rate schedules CRUD + direct VAT entry posting (including L3 control-account guard)
/// - L4: Sales Quote -> Release -> Reopen -> ConvertToOrder -> Copy -> Statistics -> Preview -> Void
/// - L5: Journals copy, batch post, CSV export, void; Reporting pure-SQL custom definitions CRUD/clone/run/CSV & TB CSV
/// </summary>
[Collection("Postgres")]
public sealed class PythonParityTests
{
    private sealed record TestGlPostedEvent(string VoucherNo, DateTime OccurredAtUtc) : IDomainEvent;
    private sealed record TestInvoicePostedEvent(string InvoiceNo, DateTime OccurredAtUtc) : IDomainEvent;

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
        catch
        {
            return false;
        }
    }

    [Fact]
    public async Task EventBus_RingBuffer_And_StreamSubscription_Work()
    {
        var bus = new InProcessEventBus();
        var (subId, reader) = bus.SubscribeStream();

        try
        {
            await bus.PublishAsync(new TestGlPostedEvent("JV-001", DateTime.UtcNow));
            await bus.PublishAsync(new TestInvoicePostedEvent("INV-001", DateTime.UtcNow));

            var recentAll = bus.GetRecentEvents(limit: 10);
            Assert.Equal(2, recentAll.Count);

            var recentInv = bus.GetRecentEvents(eventType: nameof(TestInvoicePostedEvent), limit: 10);
            Assert.Single(recentInv);
            Assert.Equal(nameof(TestInvoicePostedEvent), recentInv[0].EventType);

            Assert.True(reader.TryRead(out var e1));
            Assert.Equal(nameof(TestGlPostedEvent), e1!.EventType);
            Assert.True(reader.TryRead(out var e2));
            Assert.Equal(nameof(TestInvoicePostedEvent), e2!.EventType);
            Assert.False(reader.TryRead(out _));
        }
        finally
        {
            bus.UnsubscribeStream(subId);
        }
    }

    [Fact]
    public async Task All_Parity_Slices_Work_EndToEnd_On_Real_Postgres()
    {
        var connStr = ResolveConnStr();
        if (!await IsPostgresAvailableAsync(connStr))
            return;

        var schema = $"book_par_{Guid.NewGuid():N}"[..24];
        var pgOpts = new PersistenceOptions { ConnectionString = connStr };
        await using var factory = new PostgresBookContextFactory(
            pgOpts,
            [new IamDbConfig(), new IamApiKeyDbConfig()],
            [
                new FoundationDbConfig(),
                new RustSetupParityDbConfig(),
                new FoundationParityDbConfig(),
                new GlDbConfig(),
                new BankDbConfig(),
                new InventoryDbConfig(),
                new TaxDbConfig(),
                new TaxParityDbConfig(),
                new AssetsDbConfig(),
                new SalesDbConfig(),
                new PurchasesDbConfig(),
                new JournalsDbConfig()
            ],
            [new GlImmutabilityInitializer()]);

        try
        {
            await factory.EnsureManagementSchemaAsync();
            await factory.EnsureBookSchemaAsync(schema);

            var seedCtx = new BookSeedContext("parity", schema, "Parity Co", "USD", 0.01m, "KH", "", "", "", "parity@ledgerline.local");
            await factory.WriteBookAsync(schema, lockBook: true, async db =>
            {
                await new FoundationBookSeeder().SeedAsync(db, seedCtx);
                await new RustSetupBookSeeder().SeedAsync(db, seedCtx);
                await new GlBookSeeder().SeedAsync(db, seedCtx);
                return true;
            });

            var caller = new CallerContext(1, "parity@ledgerline.local", "Parity Tester", 1, "parity", schema, "Parity Co", "USD", true, "ADMIN", false);
            var today = DateOnly.FromDateTime(DateTime.UtcNow);

            // --- 1. L1 Foundation Parity: Templates, UoM Seed/Convert, Book Backup ---
            var foundationParity = new FoundationParityService(factory, pgOpts);
            var seededTpl = await foundationParity.SeedDefaultTemplatesAsync(caller);
            Assert.True(seededTpl >= 3);

            var clonedTpl = await foundationParity.CloneTemplateAsync(caller, "INV-STD", new CloneTemplateRequest("SALES_INV_CUSTOM", "Custom Sales Invoice"));
            Assert.Equal("SALES_INV_CUSTOM", clonedTpl.Code);

            await foundationParity.SeedStandardUomsAsync(caller);
            var conv = await foundationParity.ConvertUomAsync(caller, new ConvertUomRequest("BOX", "PCS", 3m));
            Assert.Contains("72", System.Text.Json.JsonSerializer.Serialize(conv));

            var backup = await foundationParity.CreateBackupAsync(caller, new CreateBackupRequest("pre-test"));
            Assert.True(backup.SizeBytes > 10);
            var backupRec = await foundationParity.GetBackupAsync(caller, backup.Id);
            var verify = await foundationParity.VerifyBackupRestoreAsync(caller, backupRec.SnapshotJson);
            Assert.Contains("true", System.Text.Json.JsonSerializer.Serialize(verify).ToLowerInvariant());

            // --- 2. Setup Standard COA ---
            var accountsSvc = new GlAccountService(factory);
            await accountsSvc.SeedStandardCoaAsync(caller);
            var accounts = await accountsSvc.ListAccountsAsync(caller, postingOnly: true);
            var cash1010 = accounts.First(a => a.Code == "1010");
            var ar1200 = accounts.First(a => a.Code == "1200");
            var vatOut2110 = accounts.FirstOrDefault(a => a.Code.StartsWith("21")) ?? accounts.First(a => a.Code.StartsWith("2"));
            var rev4000 = accounts.First(a => a.Code == "4000");
            var exp6000 = accounts.First(a => a.Code.StartsWith("6") || a.Code.StartsWith("5"));

            // --- 3. L3 Tax Parity: Rate Schedule + Direct VAT Entry (with L3 control-account guard) ---
            var taxSvc = new TaxService(factory);
            await taxSvc.UpsertBusGroupAsync(caller, new UpsertTaxGroupRequest("DOMESTIC", "Domestic"));
            await taxSvc.UpsertProdGroupAsync(caller, new UpsertTaxGroupRequest("STANDARD", "Standard"));
            await taxSvc.UpsertTaxTypeAsync(caller, new UpsertTaxTypeRequest(
                "VAT", "Value Added Tax 10%", TaxKind.Vat, 10m,
                Allocations: [
                    new TaxAllocationInput(TaxDirection.Sales, 100m, TaxAccountSource.Fixed, vatOut2110.Id),
                    new TaxAllocationInput(TaxDirection.Purchase, 100m, TaxAccountSource.Fixed, vatOut2110.Id)
                ]));
            await taxSvc.UpsertPostingSetupAsync(caller, new UpsertVatPostingSetupRequest(
                BusCode: "DOMESTIC",
                ProdCode: "STANDARD",
                Description: "Domestic Standard VAT",
                Taxes: [new VatPostingSetupTaxInput("VAT")]));

            var taxParity = new TaxParityService(factory);
            var rate = await taxParity.AddRateAsync(caller, "VAT", new CreateTaxRateRequest(new DateOnly(2026, 1, 1), 10m, null, "Standard 10%"));
            var rates = await taxParity.ListRatesAsync(caller, "VAT");
            Assert.Contains(rates, r => r.Id == rate.Id && r.RatePct == 10m);

            // OffsetAccountId hitting control account 1010 MUST be rejected (SystemCreated = false)
            await Assert.ThrowsAsync<ValidationDomainException>(() => taxParity.PostDirectVatEntryAsync(caller, new DirectVatEntryPostRequest(
                PostingDate: today,
                DocumentNo: "VAT-BLOCK-1",
                EntryType: TaxEntryType.Sale,
                TaxTypeCode: "VAT",
                BusCode: "DOMESTIC",
                ProdCode: "STANDARD",
                BaseAmount: 1000m,
                OffsetAccountId: cash1010.Id)));

            // OffsetAccountId hitting non-control revenue account 4000 succeeds
            var vatEntry = await taxParity.PostDirectVatEntryAsync(caller, new DirectVatEntryPostRequest(
                PostingDate: today,
                DocumentNo: "VAT-OK-1",
                EntryType: TaxEntryType.Sale,
                TaxTypeCode: "VAT",
                BusCode: "DOMESTIC",
                ProdCode: "STANDARD",
                BaseAmount: 1000m,
                OffsetAccountId: rev4000.Id));
            Assert.Equal(-100m, vatEntry.VatAmount);

            // --- 4. L4 Sales Parity: Quote -> Release -> Reopen -> ConvertToOrder -> Copy -> Statistics -> Preview -> Void ---
            var invSvc = new InventoryService(factory);
            await factory.WriteBookAsync(schema, false, async db =>
            {
                db.Set<NoSeries>().AddRange(
                    new NoSeries { Code = "S-INV", Description = "Sales Invoices", Prefix = "SINV-", PadLength = 4, Active = true },
                    new NoSeries { Code = "S-ORD", Description = "Sales Orders", Prefix = "SO-", PadLength = 4, Active = true });
                await db.SaveChangesAsync();
                return true;
            });
            var salesSvc = new SalesService(factory);
            var salesParity = new SalesParityService(factory, salesSvc, invSvc);
            await salesSvc.UpsertPostingGroupAsync(caller, new UpsertCustomerPostingGroupRequest("DOMESTIC", "Domestic AR", ar1200.Id));
            var customer = await salesSvc.UpsertCustomerAsync(caller, new UpsertCustomerRequest("Parity Customer", "DOMESTIC", "CUST-PAR"));

            var quote = await salesSvc.CreateDocumentAsync(caller, new CreateSalesDocumentRequest(
                DocumentType: SalesDocType.Quote,
                CustomerId: customer.Id,
                PostingDate: today,
                Lines: [new SalesLineInput(SalesLineType.GlAccount, 2m, 250m, GlAccountId: rev4000.Id, Description: "Consulting")],
                Description: "Parity Quote",
                ExternalDocumentNo: "Q-EXT-1"));

            var released = await salesParity.ReleaseAsync(caller, quote.Id);
            Assert.Equal(SalesDocStatus.Released, released.Status);

            var reopened = await salesParity.ReopenAsync(caller, quote.Id);
            Assert.Equal(SalesDocStatus.Draft, reopened.Status);

            var order = await salesParity.ConvertQuoteToOrderAsync(caller, quote.Id);
            Assert.Equal(SalesDocType.Order, order.DocumentType);

            var copied = await salesParity.CopyDocumentAsync(caller, new CopySalesDocumentRequest(order.Id, SalesDocType.Invoice, today));
            Assert.Equal(SalesDocType.Invoice, copied.DocumentType);

            var stats = await salesParity.GetStatisticsAsync(caller, copied.Id);
            Assert.Contains("500", System.Text.Json.JsonSerializer.Serialize(stats));

            var preview = await salesParity.PreviewPostingAsync(caller, copied.Id);
            Assert.NotNull(preview);

            var voided = await salesParity.VoidAsync(caller, copied.Id);
            Assert.Equal(SalesDocStatus.Voided, voided.Status);

            // --- 5. L5 Journals Parity: Copy, Batch Post, CSV Export, Void ---
            var voucherSvc = new VoucherService(factory);
            var journalsParity = new JournalsParityService(factory, voucherSvc);

            var draftV = await voucherSvc.CreateDraftAsync(caller, new SaveVoucherRequest(
                null, today, today, "Parity Batch Entry", "EXT-B1", "BATCH01", null,
                [
                    new VoucherLineInput(exp6000.Id, "Office Expense", 200m),
                    new VoucherLineInput(rev4000.Id, "Offset Income", -200m),
                ]));

            var copyV = await journalsParity.CopyVoucherAsync(caller, draftV.Id);
            Assert.Equal(DocumentStatus.Draft, copyV.Status);

            var voidV = await journalsParity.VoidVoucherAsync(caller, copyV.Id);
            Assert.Equal(DocumentStatus.Voided, voidV.Status);

            var batchRes = await journalsParity.PostBatchAsync(caller, "BATCH01");
            Assert.Equal(1, batchRes.PostedCount);

            var voucherCsv = await journalsParity.ExportVoucherCsvAsync(caller, draftV.Id);
            Assert.Contains("VoucherNo,PostingDate", voucherCsv);
            Assert.Contains("200.00", voucherCsv);

            // --- 6. L5 Reporting Parity: Pure SQL Custom Report Definitions CRUD/Clone/Run/CSV + TB CSV ---
            var reportingSvc = new ReportingService(factory);
            var reportingParity = new ReportingParityService(factory, reportingSvc, pgOpts);
            var def = await reportingParity.UpsertDefinitionAsync(caller, new UpsertReportDefinitionRequest(
                Code: "EXEC_MINI",
                Name: "Executive Mini P&L",
                ReportKind: "INCOME_STATEMENT",
                Rows: [
                    new ReportRowSpec("10", "Revenue", "4", -1),
                    new ReportRowSpec("20", "Expenses", "6", 1),
                ]));
            Assert.Equal("EXEC_MINI", def.Code);

            var clonedDef = await reportingParity.CloneDefinitionAsync(caller, "EXEC_MINI", new CloneReportDefinitionRequest("EXEC_MINI_V2", "Executive Mini v2"));
            Assert.Equal("EXEC_MINI_V2", clonedDef.Code);

            var run = await reportingParity.RunDefinitionAsync(caller, "EXEC_MINI_V2", today.AddDays(-7), today.AddDays(7));
            Assert.Equal(2, run.Rows.Count);
            Assert.True(run.Rows[0].Amount != 0m);

            var runCsv = await reportingParity.ExportRunCsvAsync(caller, "EXEC_MINI_V2", today.AddDays(-7), today.AddDays(7));
            Assert.Contains("RowNo,Label,AccountCodePrefix,Amount", runCsv);

            var tbCsv = await reportingParity.ExportTrialBalanceCsvAsync(caller, today.AddDays(-7), today.AddDays(7));
            Assert.Contains("Code,Name,Opening,PeriodDebit,PeriodCredit,Closing", tbCsv);
        }
        finally
        {
            await using var conn = new NpgsqlConnection(connStr);
            await conn.OpenAsync();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = $"""DROP SCHEMA IF EXISTS "{schema}" CASCADE;""";
            await cmd.ExecuteNonQueryAsync();
        }
    }
}
