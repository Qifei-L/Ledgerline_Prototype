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
/// Real PostgreSQL 15 backend integration tests covering:
///   1. AR/AP Apply &amp; Unapply with RemainingAmount &amp; Open status reconciliation (test_p2_ap_ar_operations)
///   2. Composite multi-account-type journal voucher &amp; dual-mode Reverse vs Void (test_p3_composite_journals)
///   3. BC Hardening guards &amp; No. Series sequential allocation (test_gl_bc_hardening / test_foundation_no_series)
///   4. Bank document lifecycle (Receipt/Payment/Transfer) &amp; Bank Reconciliation balance check (test_bank_module)
/// </summary>
[Collection("Postgres")]
public sealed class BackendSubledgerAndHardeningTests
{
    private readonly ITestOutputHelper _output;

    public BackendSubledgerAndHardeningTests(ITestOutputHelper output) => _output = output;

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
        var schema = $"book_sh_{Guid.NewGuid():N}"[..24];
        var factory = new PostgresBookContextFactory(
            new PersistenceOptions { ConnectionString = connStr },
            [new IamDbConfig(), new IamApiKeyDbConfig(), new GatewayManagementDbConfig()],
            [
                new FoundationDbConfig(),
                new RustSetupParityDbConfig(),
                new GlDbConfig(),
                new JournalsDbConfig(),
                new BankDbConfig(),
                new SalesDbConfig(),
                new PurchasesDbConfig(),
                new TaxDbConfig(),
                new InventoryDbConfig(),
                new AssetsDbConfig()
            ],
            [new GlImmutabilityInitializer()]);

        await factory.EnsureManagementSchemaAsync();
        await factory.EnsureBookSchemaAsync(schema);

        var seedCtx = new BookSeedContext("shtest", schema, "Subledger Test Co", "USD", 0.01m, "KH", "", "", "", "sh@ledgerline.local");
        await factory.WriteBookAsync(schema, lockBook: true, async db =>
        {
            await new FoundationBookSeeder().SeedAsync(db, seedCtx);
            await new RustSetupBookSeeder().SeedAsync(db, seedCtx);
            await new GlBookSeeder().SeedAsync(db, seedCtx);
            return true;
        });

        var caller = new CallerContext(1, "sh@ledgerline.local", "SH Tester", 1, "shtest", schema, "Subledger Test Co", "USD", true, "ADMIN", false);
        var acctSvc = new GlAccountService(factory);
        await acctSvc.SeedStandardCoaAsync(caller);

        var foundationSvc = new FoundationService(factory);
        var standardSeries = new (string Code, string Desc, string Prefix)[]
        {
            ("CUST", "Customers", "C-"),
            ("VEND", "Vendors", "V-"),
            ("S-INV", "Sales Invoices", "SI-"),
            ("S-RCPT", "Customer Receipts", "SR-"),
            ("P-INV", "Purchase Invoices", "PI-"),
            ("P-PMT", "Vendor Payments", "PP-"),
            ("BANK", "Bank Documents", "BK-")
        };
        foreach (var (code, desc, prefix) in standardSeries)
        {
            await foundationSvc.UpsertNoSeriesAsync(caller, new SaveNoSeriesRequest(
                Code: code, Description: desc, Prefix: prefix,
                PadLength: 5, IncrementBy: 1, ManualAllowed: true, DefaultNos: true, Active: true));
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
    [Trait("Area", "SubledgerArAp")]
    public async Task ArAp_ApplyAndUnapply_ReconcilesRemainingAmountAndOpenStatus_OnRealPostgres()
    {
        var (factory, schema, caller, connStr) = await CreateIsolatedBookAsync();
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
                Code: "BNK-MAIN", Name: "Operating Bank", AccountingMode: BankGlAccountingMode.OneToOne))).BankAccount;

            await salesSvc.UpsertPostingGroupAsync(caller, new UpsertCustomerPostingGroupRequest("CDOM", "Domestic Customers", arAcct.Id, revAcct.Id));
            var customer = await salesSvc.UpsertCustomerAsync(caller, new UpsertCustomerRequest("Acme Corp", "CDOM"));

            await purchSvc.UpsertPostingGroupAsync(caller, new UpsertVendorPostingGroupRequest("VDOM", "Domestic Vendors", apAcct.Id, expAcct.Id));
            var vendor = await purchSvc.UpsertVendorAsync(caller, new UpsertVendorRequest("SupplyCo Ltd", "VDOM"));

            var postDate = new DateOnly(2026, 4, 10);

            // AR: Post invoice $1,000 -> partial apply $600 -> final apply $400 -> unapply $600
            var sInv = await salesSvc.CreateDocumentAsync(caller, new CreateSalesDocumentRequest(
                SalesDocType.Invoice, customer.Id, postDate,
                [new SalesLineInput(SalesLineType.GlAccount, 1m, 1000m, GlAccountId: revAcct.Id, Description: "Consulting")],
                Description: "AR Invoice 1"));
            await salesSvc.PostDocumentAsync(caller, sInv.Id);

            var arInvOpen = (await salesSvc.ListCustomerEntriesAsync(caller, customer.Id, openOnly: true)).Single();
            Assert.Equal(1000m, arInvOpen.RemainingAmount);
            Assert.True(arInvOpen.Open);

            var arRcpt1 = await salesSvc.PostReceiptAsync(caller, new PostCustomerReceiptRequest(
                customer.Id, bank.Id, postDate.AddDays(2), 600m, Description: "Partial receipt"));

            var arApp1 = Assert.Single(await salesSvc.ApplyCustomerEntriesAsync(caller, new ApplyCustomerEntriesRequest(
                arRcpt1.Id, [new ArApplicationTarget(arInvOpen.Id, 600m)], postDate.AddDays(2))));

            var arAfterPartial = await salesSvc.ListCustomerEntriesAsync(caller, customer.Id);
            Assert.Equal(400m, arAfterPartial.Single(e => e.Id == arInvOpen.Id).RemainingAmount);
            Assert.False(arAfterPartial.Single(e => e.Id == arRcpt1.Id).Open);

            var arRcpt2 = await salesSvc.PostReceiptAsync(caller, new PostCustomerReceiptRequest(
                customer.Id, bank.Id, postDate.AddDays(5), 400m, Description: "Final receipt", ApplyToInvoiceEntryId: arInvOpen.Id));
            var arAfterFull = await salesSvc.ListCustomerEntriesAsync(caller, customer.Id);
            Assert.False(arAfterFull.Single(e => e.Id == arInvOpen.Id).Open);
            Assert.False(arAfterFull.Single(e => e.Id == arRcpt2.Id).Open);

            // Unapply first $600 -> invoice & receipt 1 reopen; duplicate unapply rejected
            var unappliedAr = await salesSvc.UnapplyCustomerEntryAsync(caller, arApp1.Id);
            Assert.True(unappliedAr.Unapplied);
            await Assert.ThrowsAsync<ConflictDomainException>(() => salesSvc.UnapplyCustomerEntryAsync(caller, arApp1.Id));

            var arAfterUnapply = await salesSvc.ListCustomerEntriesAsync(caller, customer.Id);
            Assert.Equal(600m, arAfterUnapply.Single(e => e.Id == arInvOpen.Id).RemainingAmount);
            Assert.True(arAfterUnapply.Single(e => e.Id == arInvOpen.Id).Open);

            // AP: Post invoice $800 -> pay & apply $800 -> unapply $800
            var pInv = await purchSvc.CreateDocumentAsync(caller, new CreatePurchaseDocumentRequest(
                PurchaseDocType.Invoice, vendor.Id, postDate,
                [new PurchaseLineInput(PurchaseLineType.GlAccount, 1m, 800m, GlAccountId: expAcct.Id, Description: "Office Rent")],
                Description: "AP Invoice 1"));
            await purchSvc.PostDocumentAsync(caller, pInv.Id);

            var apInvOpen = (await purchSvc.ListVendorEntriesAsync(caller, vendor.Id, openOnly: true)).Single();
            var apPmt = await purchSvc.PostPaymentAsync(caller, new PostVendorPaymentRequest(
                vendor.Id, bank.Id, postDate.AddDays(3), 800m, Description: "Full vendor payment", ApplyToInvoiceEntryId: apInvOpen.Id));

            var apAfterPay = await purchSvc.ListVendorEntriesAsync(caller, vendor.Id);
            Assert.False(apAfterPay.Single(e => e.Id == apInvOpen.Id).Open);
            Assert.False(apAfterPay.Single(e => e.Id == apPmt.Id).Open);

            var apApp = (await purchSvc.ListApplicationsAsync(caller, vendor.Id, apInvOpen.Id)).Single();
            Assert.True((await purchSvc.UnapplyVendorEntryAsync(caller, apApp.Id)).Unapplied);

            var apAfterUnapply = await purchSvc.ListVendorEntriesAsync(caller, vendor.Id);
            Assert.Equal(-800m, apAfterUnapply.Single(e => e.Id == apInvOpen.Id).RemainingAmount);
            Assert.True(apAfterUnapply.Single(e => e.Id == apInvOpen.Id).Open);

            var tb = await reportSvc.GetTrialBalanceAsync(caller, new DateOnly(2026, 4, 1), new DateOnly(2026, 4, 30));
            Assert.Equal(tb.TotalClosingDebit, tb.TotalClosingCredit);
            _output.WriteLine($"[AR/AP OK] AR reopened=600.00, AP reopened=-800.00, TB Dr=Cr={tb.TotalClosingDebit:N2}");
        }
        finally
        {
            await DropSchemaAsync(connStr, schema);
        }
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Area", "CompositeJournals")]
    public async Task CompositeVoucher_MultiAccountTypes_And_DualModeReverseVsVoid_WorkAtomically()
    {
        var (factory, schema, caller, connStr) = await CreateIsolatedBookAsync();
        try
        {
            await using var _ = factory;
            var acctSvc = new GlAccountService(factory);
            var bankSvc = new BankService(factory);
            var salesSvc = new SalesService(factory);
            var purchSvc = new PurchasesService(factory);
            var voucherSvc = new VoucherService(factory);
            var reportSvc = new GlReportService(factory);

            var accounts = await acctSvc.ListAccountsAsync(caller, postingOnly: true);
            var arAcct = accounts.First(a => a.Code == "1100");
            var apAcct = accounts.First(a => a.Code == "2000");
            var revAcct = accounts.First(a => a.Code == "4000");
            var voidRevAcct = await acctSvc.CreateAccountAsync(caller, new CreateGlAccountRequest(
                Code: "4200", Name: "Void Test Revenue", AccountType: AccountType.Posting,
                IncomeBalance: IncomeBalance.IncomeStatement, Category: AccountCategory.Income, DirectPosting: true));

            var bank = (await bankSvc.QuickCreateBankAccountAsync(caller, new QuickCreateBankAccountRequest(
                Code: "BNK-COMP", Name: "Composite Bank", AccountingMode: BankGlAccountingMode.OneToOne))).BankAccount;

            await salesSvc.UpsertPostingGroupAsync(caller, new UpsertCustomerPostingGroupRequest("CDOM", "Domestic Customers", arAcct.Id));
            var cust = await salesSvc.UpsertCustomerAsync(caller, new UpsertCustomerRequest("Composite Customer", "CDOM"));

            await purchSvc.UpsertPostingGroupAsync(caller, new UpsertVendorPostingGroupRequest("VDOM", "Domestic Vendors", apAcct.Id));
            var vend = await purchSvc.UpsertVendorAsync(caller, new UpsertVendorRequest("Composite Vendor", "VDOM"));

            var postDate = new DateOnly(2026, 5, 10);

            // Composite voucher: Bank (+1500) = Customer (-500) + Vendor (-400) + GL Revenue (-600)
            var v1 = await voucherSvc.CreateDraftAsync(caller, new SaveVoucherRequest(
                null, postDate, postDate, "Atomic composite voucher", "COMP-01", "GENJNL", null,
                [
                    new VoucherLineInput(0, "Bank deposit", 1500m, AccountType: JournalAccountType.BankAccount, SubledgerAccountId: bank.Id),
                    new VoucherLineInput(0, "Customer credit", -500m, AccountType: JournalAccountType.Customer, SubledgerAccountId: cust.Id),
                    new VoucherLineInput(0, "Vendor accrual", -400m, AccountType: JournalAccountType.Vendor, SubledgerAccountId: vend.Id),
                    new VoucherLineInput(revAcct.Id, "Direct revenue", -600m, AccountType: JournalAccountType.GlAccount)
                ]));
            await voucherSvc.PostVoucherAsync(caller, v1.Id);

            Assert.Single(await bankSvc.ListEntriesAsync(caller, bank.Id));
            Assert.Single(await salesSvc.ListCustomerEntriesAsync(caller, cust.Id));
            Assert.Single(await purchSvc.ListVendorEntriesAsync(caller, vend.Id));

            // Mode 1: Reverse (negativeReversal: false) -> keeps gross Dr/Cr turnover
            await voucherSvc.ReverseVoucherAsync(caller, v1.Id, postDate.AddDays(1), "CORR", negativeReversal: false);
            var v1After = await voucherSvc.GetVoucherAsync(caller, v1.Id);
            Assert.Equal(DocumentStatus.Reversed, v1After.Status);
            await Assert.ThrowsAsync<ConflictDomainException>(() =>
                voucherSvc.ReverseVoucherAsync(caller, v1.Id, postDate.AddDays(1), "CORR", negativeReversal: false));

            var revRow = (await reportSvc.GetTrialBalanceAsync(caller, new DateOnly(2026, 5, 1), new DateOnly(2026, 5, 31)))
                .Rows.Single(r => r.AccountId == revAcct.Id);
            Assert.Equal(600m, revRow.PeriodDebit);
            Assert.Equal(600m, revRow.PeriodCredit);
            Assert.Equal(0m, revRow.ClosingBalance);

            // Mode 2: Void / Negative Reversal (negativeReversal: true) -> zeroes turnover completely
            var v2 = await voucherSvc.CreateDraftAsync(caller, new SaveVoucherRequest(
                null, postDate, postDate, "Void mode voucher", "VOID-01", "GENJNL", null,
                [
                    new VoucherLineInput(0, "Bank deposit", 900m, AccountType: JournalAccountType.BankAccount, SubledgerAccountId: bank.Id),
                    new VoucherLineInput(voidRevAcct.Id, "Revenue to void", -900m, AccountType: JournalAccountType.GlAccount)
                ]));
            await voucherSvc.PostVoucherAsync(caller, v2.Id);

            var voidBatch = await voucherSvc.ReverseVoucherAsync(caller, v2.Id, postDate.AddDays(1), "CORR", negativeReversal: true);
            Assert.All(voidBatch.Entries, e => Assert.True(e.Correction));

            var tbAfter = await reportSvc.GetTrialBalanceAsync(caller, new DateOnly(2026, 5, 1), new DateOnly(2026, 5, 31));
            var voidRevRow = tbAfter.Rows.SingleOrDefault(r => r.AccountId == voidRevAcct.Id);
            Assert.Equal(0m, voidRevRow?.PeriodDebit ?? 0m);
            Assert.Equal(0m, voidRevRow?.PeriodCredit ?? 0m);
            Assert.Equal(0m, voidRevRow?.ClosingBalance ?? 0m);
            Assert.Equal(tbAfter.TotalClosingDebit, tbAfter.TotalClosingCredit);

            _output.WriteLine($"[COMPOSITE/DUAL-MODE OK] Reverse(4000) Dr=Cr=600.00, Void(4200) Dr=Cr=0.00");
        }
        finally
        {
            await DropSchemaAsync(connStr, schema);
        }
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Area", "BcHardeningNoSeries")]
    public async Task BcHardening_GlAccountGuards_And_NoSeriesSequentialAllocation_EnforcedOnRealPostgres()
    {
        var (factory, schema, caller, connStr) = await CreateIsolatedBookAsync();
        try
        {
            await using var _ = factory;
            var acctSvc = new GlAccountService(factory);
            var voucherSvc = new VoucherService(factory);
            var foundationSvc = new FoundationService(factory);

            var accounts = await acctSvc.ListAccountsAsync(caller, postingOnly: true);
            var arControl = accounts.First(a => a.Code == "1100");
            var revAcct = accounts.First(a => a.Code == "4000");
            var postDate = new DateOnly(2026, 6, 15);

            // 1. Cannot manually post to non-DirectPosting control account (1100 AR)
            Assert.False(arControl.DirectPosting);
            var ctrlDraft = await voucherSvc.CreateDraftAsync(caller, new SaveVoucherRequest(
                null, postDate, postDate, "Direct AR control hack", "CTRL-BLK", "GENJNL", null,
                [
                    new VoucherLineInput(arControl.Id, "Illegal direct AR", 250m),
                    new VoucherLineInput(revAcct.Id, "Offset", -250m)
                ]));
            await Assert.ThrowsAsync<ValidationDomainException>(() => voucherSvc.PostVoucherAsync(caller, ctrlDraft.Id));
            await voucherSvc.DeleteDraftAsync(caller, ctrlDraft.Id);

            // 2. Cannot post to a Blocked account
            var blockedAcct = await acctSvc.CreateAccountAsync(caller, new CreateGlAccountRequest(
                Code: "6850", Name: "Blocked Expense", AccountType: AccountType.Posting,
                IncomeBalance: IncomeBalance.IncomeStatement, Category: AccountCategory.Expense, DirectPosting: true));
            blockedAcct = await acctSvc.UpdateAccountAsync(caller, blockedAcct.Id, new UpdateGlAccountRequest(
                Name: blockedAcct.Name, AccountType: blockedAcct.AccountType,
                IncomeBalance: blockedAcct.IncomeBalance, Category: blockedAcct.Category,
                DirectPosting: true, Blocked: true,
                DebitCredit: blockedAcct.DebitCredit,
                SourceCurrencyPosting: blockedAcct.SourceCurrencyPosting,
                SourceCurrencyCode: blockedAcct.SourceCurrencyCode,
                Indentation: blockedAcct.Indentation,
                Totaling: blockedAcct.Totaling,
                ExpectedVersion: blockedAcct.Version));

            var blkDraft = await voucherSvc.CreateDraftAsync(caller, new SaveVoucherRequest(
                null, postDate, postDate, "Blocked acct post", "BLK-1", "GENJNL", null,
                [
                    new VoucherLineInput(blockedAcct.Id, "Blocked", 100m),
                    new VoucherLineInput(revAcct.Id, "Offset", -100m)
                ]));
            await Assert.ThrowsAsync<ValidationDomainException>(() => voucherSvc.PostVoucherAsync(caller, blkDraft.Id));
            await voucherSvc.DeleteDraftAsync(caller, blkDraft.Id);

            // 3. Cannot delete a G/L account that has posted entries
            var usedAcct = await acctSvc.CreateAccountAsync(caller, new CreateGlAccountRequest(
                Code: "6860", Name: "Used Expense", AccountType: AccountType.Posting,
                IncomeBalance: IncomeBalance.IncomeStatement, Category: AccountCategory.Expense, DirectPosting: true));
            var v = await voucherSvc.CreateDraftAsync(caller, new SaveVoucherRequest(
                null, postDate, postDate, "Real expense", "USE-1", "GENJNL", null,
                [
                    new VoucherLineInput(usedAcct.Id, "Used", 150m),
                    new VoucherLineInput(revAcct.Id, "Offset", -150m)
                ]));
            await voucherSvc.PostVoucherAsync(caller, v.Id);
            await Assert.ThrowsAsync<ConflictDomainException>(() => acctSvc.DeleteAccountAsync(caller, usedAcct.Id));

            // 4. No. Series sequential allocation produces strictly monotonic, unique numbers
            await foundationSvc.UpsertNoSeriesAsync(caller, new SaveNoSeriesRequest(
                Code: "TST-SEQ", Description: "Test Seq", Prefix: "SEQ-", PadLength: 4, IncrementBy: 1,
                ManualAllowed: true, DefaultNos: true, Active: true));
            var allocated = await factory.WriteBookAsync(schema, lockBook: true, async db =>
            {
                var n1 = await FoundationService.AllocateNextNoAsync(db, "TST-SEQ", postDate);
                var n2 = await FoundationService.AllocateNextNoAsync(db, "TST-SEQ", postDate);
                var n3 = await FoundationService.AllocateNextNoAsync(db, "TST-SEQ", postDate);
                return new[] { n1, n2, n3 };
            });
            Assert.Equal(["SEQ-0001", "SEQ-0002", "SEQ-0003"], allocated);
            _output.WriteLine($"[BC HARDENING OK] Control/Blocked/Delete guards enforced; NoSeries={string.Join(",", allocated)}");
        }
        finally
        {
            await DropSchemaAsync(connStr, schema);
        }
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Area", "BackendBankRecon")]
    public async Task Bank_DocumentLifecycle_Transfer_And_ReconciliationBalanceCheck_WorkOnRealPostgres()
    {
        var (factory, schema, caller, connStr) = await CreateIsolatedBookAsync();
        try
        {
            await using var _ = factory;
            var acctSvc = new GlAccountService(factory);
            var bankSvc = new BankService(factory);

            var accounts = await acctSvc.ListAccountsAsync(caller, postingOnly: true);
            var revAcct = accounts.First(a => a.Code == "4000");
            var expAcct = accounts.First(a => a.Code == "6100");

            var bankA = (await bankSvc.QuickCreateBankAccountAsync(caller, new QuickCreateBankAccountRequest(
                Code: "BNK-A", Name: "Primary USD Bank", AccountingMode: BankGlAccountingMode.OneToOne))).BankAccount;
            var bankB = (await bankSvc.QuickCreateBankAccountAsync(caller, new QuickCreateBankAccountRequest(
                Code: "BNK-B", Name: "Reserve USD Bank", AccountingMode: BankGlAccountingMode.OneToOne))).BankAccount;

            var d = new DateOnly(2026, 6, 10);

            // 1. Bank Receipt (+2,000) & Bank Payment (-500) via BankDocument
            var rcptDoc = await bankSvc.CreateDocumentAsync(caller, new CreateBankDocumentRequest(
                DocumentType: BankDocumentType.Receipt, BankAccountId: bankA.Id, PostingDate: d,
                Lines: [new BankDocumentLineInput(revAcct.Id, -2000m, "Client wire")], Description: "Wire receipt"));
            var rcptPosted = await bankSvc.PostDocumentAsync(caller, rcptDoc.Id);
            Assert.Equal(BankDocStatus.Posted, rcptPosted.Status);

            var pmtDoc = await bankSvc.CreateDocumentAsync(caller, new CreateBankDocumentRequest(
                DocumentType: BankDocumentType.Payment, BankAccountId: bankA.Id, PostingDate: d.AddDays(1),
                Lines: [new BankDocumentLineInput(expAcct.Id, 500m, "Rent wire")], Description: "Rent payment"));
            var pmtPosted = await bankSvc.PostDocumentAsync(caller, pmtDoc.Id);
            Assert.Equal(BankDocStatus.Posted, pmtPosted.Status);

            // 2. Bank Transfer ($300 from Bank A -> Bank B) -> Bank A = $1,200, Bank B = $300
            await bankSvc.PostTransferAsync(caller, new PostBankTransferRequest(
                FromBankAccountId: bankA.Id, ToBankAccountId: bankB.Id,
                PostingDate: d.AddDays(2), Amount: 300m, Description: "Reserve transfer"));

            // 3. Bank-to-GL Reconciliation must tie with zero variance
            var glRecon = await bankSvc.GetGlReconciliationAsync(caller, d.AddDays(5));
            Assert.True(glRecon.InBalance);
            Assert.Equal(0m, glRecon.TotalVariance);
            Assert.Equal(1500m, glRecon.TotalSubledgerBalance);
            Assert.All(glRecon.Groups, g => Assert.Equal(0m, g.Variance));

            // 4. Create & Post Bank Reconciliation on Bank A matching all 3 entries
            var bankAEntries = await bankSvc.ListEntriesAsync(caller, bankA.Id);
            Assert.Equal(3, bankAEntries.Count);
            Assert.Equal(1200m, bankAEntries.Sum(e => e.Amount));

            var csvLines = new List<string> { "Date,Description,Amount" };
            foreach (var e in bankAEntries)
                csvLines.Add($"{e.PostingDate:yyyy-MM-dd},{e.Description.Replace(",", " ")},{e.Amount.ToString(System.Globalization.CultureInfo.InvariantCulture)}");

            var recon = await bankSvc.CreateReconciliationAsync(caller, new CreateReconciliationRequest(
                BankAccountId: bankA.Id,
                StatementNo: "STMT-2026-06",
                StatementDate: d.AddDays(5),
                StatementEndingBalance: 1200m,
                RawStatementContent: string.Join("\n", csvLines),
                Format: BankStatementFormat.Csv,
                FileName: "bank_a_jun.csv"));

            for (var i = 0; i < recon.Lines.Count; i++)
            {
                await bankSvc.MatchLineAsync(caller, recon.Id, new MatchReconciliationLineRequest(
                    recon.Lines[i].Id, bankAEntries[i].Id));
            }

            var postedRecon = await bankSvc.PostReconciliationAsync(caller, recon.Id);
            Assert.Equal(ReconciliationStatus.Posted, postedRecon.Status);
            _output.WriteLine($"[BANK RECON OK] BNK-A=1,200.00 (reconciled), BNK-B=300.00, GL variance=0.00");
        }
        finally
        {
            await DropSchemaAsync(connStr, schema);
        }
    }
}
