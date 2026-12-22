using Ledgerline.Core.Persistence;
using Ledgerline.Core.Security;
using Ledgerline.Modules;
using Ledgerline.Modules.Assets;
using Ledgerline.Modules.Bank;
using Ledgerline.Modules.Foundation;
using Ledgerline.Modules.Gl;
using Ledgerline.Modules.Inventory;
using Ledgerline.Modules.Journals;
using Ledgerline.Modules.Purchases;
using Ledgerline.Modules.Sales;
using Ledgerline.Modules.Tax;
using Microsoft.EntityFrameworkCore;

namespace Ledgerline.Web.Shell;

/// <summary>
/// Idempotently seeds realistic operational demo data into <c>book_demo</c> exclusively through
/// real domain services when the demo book has no accounts or customers yet.
/// </summary>
public static class DemoBookOperationalSeeder
{
    public static async Task EnsureDemoOperationalDataAsync(IServiceProvider services, CancellationToken ct = default)
    {
        var factory = services.GetRequiredService<IBookContextFactory>();
        var caller = new CallerContext(
            1, "admin@ledgerline.local", "Ledgerline Admin",
            1, "demo", "book_demo", "Demo Book", "USD", true, "ADMIN", false);

        await factory.EnsureBookSchemaAsync(caller.BookSchema, ct);

        var hasOperationalData = await factory.ReadBookAsync(caller.BookSchema, async db =>
            await db.Set<Customer>().AnyAsync(ct) && await db.Set<JournalVoucher>().AnyAsync(ct), ct);
        if (hasOperationalData)
            return;

        var bookSeeders = services.GetServices<IBookDataSeeder>();
        var seedCtx = new BookSeedContext("demo", caller.BookSchema, "Demo Book", "USD", 2, "US", "", "", "", caller.Email);
        await factory.WriteBookAsync(caller.BookSchema, lockBook: true, async bdb =>
        {
            if (!await bdb.Set<CompanyInfo>().AnyAsync(ct))
            {
                foreach (var seeder in bookSeeders.OrderBy(s => s.Order))
                    await seeder.SeedAsync(bdb, seedCtx, ct);
            }
            return true;
        }, ct);

        var acctSvc = services.GetRequiredService<GlAccountService>();
        var accounts = await acctSvc.ListAccountsAsync(caller, postingOnly: true, ct: ct);
        if (accounts.Count == 0)
        {
            await acctSvc.SeedStandardCoaAsync(caller, ct);
            accounts = await acctSvc.ListAccountsAsync(caller, postingOnly: true, ct: ct);
        }

        var pgBoot = services.GetRequiredService<PostingGroupBootstrapService>();
        await pgBoot.BootstrapDefaultsAsync(caller, ct);

        var fnd = services.GetRequiredService<FoundationService>();
        foreach (var (code, prefix) in new[]
        {
            ("CUST", "CUST-"), ("VEND", "VEND-"), ("ITEM", "ITEM-"), ("FA", "FA-"),
            ("S-QT", "SQ-"), ("S-ORD", "SO-"), ("S-SHP", "SHP-"), ("S-INV", "SI-"), ("S-CM", "SCM-"), ("S-RCPT", "SR-"),
            ("P-QT", "PQ-"), ("P-ORD", "PO-"), ("P-RCP", "PR-"), ("P-INV", "PI-"), ("P-CM", "PCM-"), ("P-PMT", "PP-"),
            ("BANK", "BNK-"), ("JV", "JV-"),
            ("INV-ADJ", "IADJ-"), ("INV-CADJ", "ICADJ-"), ("INV-TRF", "ITRF-"), ("INV-LC", "ILC-")
        })
        {
            await fnd.UpsertNoSeriesAsync(caller, new SaveNoSeriesRequest(
                code, $"Series {code}", prefix, 4, 1, ManualAllowed: true, DefaultNos: true, Active: true), ct);
        }

        GlAccount PickAcct(string preferredPrefix, AccountCategory fallbackCat) =>
            accounts.FirstOrDefault(a => a.Code.StartsWith(preferredPrefix, StringComparison.Ordinal))
            ?? accounts.First(a => a.Category == fallbackCat);

        var cashAcct = PickAcct("1000", AccountCategory.Assets);
        var bankGlAcct = PickAcct("1010", AccountCategory.Assets);
        var arAcct = PickAcct("1100", AccountCategory.Assets);
        var invAcct = PickAcct("1200", AccountCategory.Assets);
        var apAcct = PickAcct("2000", AccountCategory.Liabilities);
        var vatOutAcct = PickAcct("2100", AccountCategory.Liabilities);
        var equityAcct = PickAcct("3000", AccountCategory.Equity);
        var revAcct = PickAcct("4000", AccountCategory.Income);
        var cogsAcct = PickAcct("5000", AccountCategory.Expense);
        var expAcct = PickAcct("6000", AccountCategory.Expense);

        var taxSvc = services.GetRequiredService<TaxService>();
        await taxSvc.UpsertBusGroupAsync(caller, new UpsertTaxGroupRequest("DOMESTIC", "Domestic Counterparties"), ct);
        await taxSvc.UpsertProdGroupAsync(caller, new UpsertTaxGroupRequest("VAT10", "Standard VAT 10%"), ct);
        await taxSvc.UpsertTaxTypeAsync(caller, new UpsertTaxTypeRequest(
            "VAT10", "Standard VAT 10%", TaxKind.Vat, 10m, TaxCalcType.Normal,
            Allocations:
            [
                new TaxAllocationInput(TaxDirection.Sales, 100m, TaxAccountSource.Fixed, vatOutAcct.Id),
                new TaxAllocationInput(TaxDirection.Purchase, 100m, TaxAccountSource.Fixed, vatOutAcct.Id)
            ]), ct);
        await taxSvc.UpsertPostingSetupAsync(caller, new UpsertVatPostingSetupRequest(
            "DOMESTIC", "VAT10", "Domestic Standard VAT 10%", Taxes: [new VatPostingSetupTaxInput("VAT10")]), ct);

        var salesSvc = services.GetRequiredService<SalesService>();
        var custPg = await salesSvc.UpsertPostingGroupAsync(caller, new UpsertCustomerPostingGroupRequest(
            "DOMESTIC", "Domestic Customers", arAcct.Id, revAcct.Id), ct);
        var cust = await salesSvc.UpsertCustomerAsync(caller, new UpsertCustomerRequest(
            Name: "Mekong Retail Group Co., Ltd.", PostingGroupCode: custPg.Code, CustomerNo: "CUST-001",
            VatBusGroupCode: "DOMESTIC", PaymentTermsDays: 30), ct);

        var purchSvc = services.GetRequiredService<PurchasesService>();
        var vendPg = await purchSvc.UpsertPostingGroupAsync(caller, new UpsertVendorPostingGroupRequest(
            "DOMESTIC", "Domestic Vendors", apAcct.Id, expAcct.Id), ct);
        var vend = await purchSvc.UpsertVendorAsync(caller, new UpsertVendorRequest(
            Name: "Phnom Penh Logistics Co., Ltd.", PostingGroupCode: vendPg.Code, VendorNo: "VEND-001",
            VatBusGroupCode: "DOMESTIC", PaymentTermsDays: 30), ct);

        var bankSvc = services.GetRequiredService<BankService>();
        await bankSvc.UpsertPostingGroupAsync(caller, new UpsertBankPostingGroupRequest("DOMESTIC", "Domestic Banks", bankGlAcct.Id), ct);
        await bankSvc.UpsertBankAccountAsync(caller, new UpsertBankAccountRequest(
            Code: "ABA-USD", Name: "ABA Bank Operating (USD)", PostingGroupCode: "DOMESTIC", CurrencyCode: "USD"), ct);

        var invSvc = services.GetRequiredService<InventoryService>();
        await invSvc.UpsertLocationAsync(caller, new UpsertLocationRequest("MAIN", "Phnom Penh Main Warehouse"), ct);
        await invSvc.UpsertPostingGroupAsync(caller, new UpsertInvPostingGroupRequest("DEFAULT", "Default Inventory"), ct);
        await invSvc.UpsertPostingSetupAsync(caller, new UpsertInvPostingSetupRequest(
            "MAIN", "DEFAULT", InventoryAccountId: invAcct.Id, CogsAccountId: cogsAcct.Id, AdjustmentAccountId: expAcct.Id), ct);
        await invSvc.UpsertItemAsync(caller, new UpsertItemRequest(
            ItemNo: "ITEM-001", Description: "Commercial Inverter AC Unit", Type: ItemType.Inventory,
            CostingMethod: CostingMethod.Fifo, BaseUnitOfMeasure: "PCS", InventoryPostingGroupCode: "DEFAULT",
            VatProdGroupCode: "VAT10", StandardCost: 450m, UnitPrice: 750m), ct);

        var d0 = new DateOnly(2026, 2, 10);
        var voucherSvc = services.GetRequiredService<VoucherService>();
        var jvPosted = await voucherSvc.CreateDraftAsync(caller, new SaveVoucherRequest(
            VoucherNo: "JV-DEMO-001", PostingDate: d0, DocumentDate: d0, Description: "Initial Share Capital Deposit",
            ExternalDocumentNo: "CAP-001", SourceCode: "GENJNL", ReasonCode: null,
            Lines:
            [
                new VoucherLineInput(cashAcct.Id, "Cash injection", 50000m),
                new VoucherLineInput(equityAcct.Id, "Paid-in capital", -50000m)
            ]), ct);
        await voucherSvc.PostVoucherAsync(caller, jvPosted.Id, ct);

        var sInv = await salesSvc.CreateDocumentAsync(caller, new CreateSalesDocumentRequest(
            DocumentType: SalesDocType.Invoice, CustomerId: cust.Id, PostingDate: d0.AddDays(2),
            Lines: [new SalesLineInput(SalesLineType.GlAccount, 1m, 2500m, GlAccountId: revAcct.Id, Description: "Q1 Consulting Retainer", VatProdGroupCode: "VAT10")],
            Description: "Demo Posted Sales Invoice"), ct);
        await salesSvc.PostDocumentAsync(caller, sInv.Id, ct);

        var pInv = await purchSvc.CreateDocumentAsync(caller, new CreatePurchaseDocumentRequest(
            DocumentType: PurchaseDocType.Invoice, VendorId: vend.Id, PostingDate: d0.AddDays(3),
            Lines: [new PurchaseLineInput(PurchaseLineType.GlAccount, 1m, 800m, GlAccountId: expAcct.Id, Description: "Warehouse Freight", VatProdGroupCode: "VAT10")],
            Description: "Demo Posted Purchase Invoice", VendorInvoiceNo: "VINV-DEMO-01"), ct);
        await purchSvc.PostDocumentAsync(caller, pInv.Id, ct);
    }
}
