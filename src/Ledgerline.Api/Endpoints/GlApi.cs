using Ledgerline.Api;
using Ledgerline.Application.Inventory;
using Ledgerline.Application.Ledger;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Ledgerline.Application.Bulk;
using Ledgerline.Domain.GeneralLedger;
namespace Ledgerline.Api.Endpoints;

/// Local JSON API for the append-only G/L: only forwards to the app layer (LedgerApp, SetupApp, TaxApp, AnalysisApp, InventoryApp).
public static class GlApi
{
    public static void MapGlApi(this WebApplication app)
    {
        var api = app.MapGroup("/api");

        // ---------- companies (BC: one company per country) ----------
        api.MapGet("/companies", (HttpContext http, LedgerApp gl) => ApiExecutor.App(http, c => gl.Companies(c)));
        api.MapGet("/company", (HttpContext http, LedgerApp gl) => ApiExecutor.App(http, c => gl.Company(c)));
        api.MapPost("/companies/{code}/open", (HttpContext http, string code, LedgerApp gl) => ApiExecutor.App(http, c => gl.OpenCompany(c, code)));

        // ---------- Purely configurable taxes (Taxes) and tax mapping rules (Fiscal Positions) ----------
        api.MapGet("/taxes", (HttpContext http, string? category, TaxApp tax) => ApiExecutor.App(http, c => tax.Taxes(c, CodeEnum.ParseOptional<TaxCategory>(category))));
        api.MapPut("/taxes", (HttpContext http, TaxReq r, TaxApp tax) => ApiExecutor.App(http, c => tax.PutTax(c, r)));
        api.MapPut("/taxes/{id:int}/code", (HttpContext http, int id, RenameCodeReq r, TaxApp tax) => ApiExecutor.App(http, c => tax.RenameTaxCode(c, id, r)));
        api.MapGet("/fiscal-positions", (HttpContext http, TaxApp tax) => ApiExecutor.App(http, c => tax.FiscalPositions(c)));
        api.MapPut("/fiscal-positions", (HttpContext http, FiscalPositionReq r, TaxApp tax) => ApiExecutor.App(http, c => tax.PutFiscalPosition(c, r)));
        api.MapPut("/fiscal-positions/{id:int}/code", (HttpContext http, int id, RenameCodeReq r, TaxApp tax) => ApiExecutor.App(http, c => tax.RenameFiscalPositionCode(c, id, r)));

        // ---------- Withholding tax (WHT) ----------
        api.MapGet("/wht/setup", (HttpContext http, TaxApp tax) => ApiExecutor.App(http, c => tax.WhtSetup(c)));
        api.MapPost("/wht/payments", (HttpContext http, WhtPaymentReq r, TaxApp tax) => ApiExecutor.App(http, c => tax.Payment(c, r)));
        api.MapPost("/payments", (HttpContext http, WhtPaymentReq r, TaxApp tax) => ApiExecutor.App(http, c => tax.Payment(c, r)));
        api.MapGet("/wht/entries", (HttpContext http, string? form, DateTime? from, DateTime? to, TaxApp tax) => ApiExecutor.App(http, c => tax.WhtEntries(c, form, from, to)));
        api.MapGet("/wht/report", (HttpContext http, string? form, DateTime from, DateTime to, TaxApp tax) => ApiExecutor.App(http, c => tax.WhtReport(c, form, from, to)));

        // ---------- write ----------
        api.MapPost("/reset", (HttpContext http, ResetReq? r, LedgerApp gl) => ApiExecutor.App(http, c => gl.Reset(c, r)));
        api.MapPost("/accounts", (HttpContext http, AccountReq r, LedgerApp gl) => ApiExecutor.App(http, c => gl.AddAccount(c, r)));
        api.MapPut("/accounts/{code}", (HttpContext http, string code, RenameReq r, LedgerApp gl) => ApiExecutor.App(http, c => gl.RenameAccount(c, code, r)));
        api.MapPut("/accounts/{code}/settings", (HttpContext http, string code, AccountSettingsReq r, LedgerApp gl) => ApiExecutor.App(http, c => gl.SetAccountSettings(c, code, r)));
        api.MapPut("/accounts/{id:int}/code", (HttpContext http, int id, RenameCodeReq r, LedgerApp gl) => ApiExecutor.App(http, c => gl.RenameAccountCode(c, id, r)));
        // Delete account: refused when it has entries, or (with check account usage on) when a setup still points to it.
        api.MapDelete("/accounts/{code}", (HttpContext http, string code, LedgerApp gl) => ApiExecutor.App(http, c => gl.DeleteAccount(c, code)));
        // Module switches (per book): G/L, tax, receivables and payables, and bank are always on; the rest can be turned off.
        api.MapGet("/setup/modules", (HttpContext http, LedgerApp gl) => ApiExecutor.App(http, c => gl.Modules(c)));
        api.MapPut("/setup/modules", (HttpContext http, ModuleSwitchReq r, LedgerApp gl) => ApiExecutor.App(http, c => gl.SetModule(c, r)));
        // User posting time registration (G/L setup / user setup - registration time).
        api.MapGet("/setup/time-register", (HttpContext http, string? user, LedgerApp gl) => ApiExecutor.App(http, c => gl.TimeRegister(c, user)));
        api.MapPost("/locations", (HttpContext http, LocationReq r, InventoryApp inv) => ApiExecutor.App(http, c => inv.AddLocation(c, r)));
        api.MapPut("/locations/{id:int}", (HttpContext http, int id, LocationReq r, InventoryApp inv) => ApiExecutor.App(http, c => inv.SetLocation(c, id, r)));
        api.MapPut("/locations/{id:int}/code", (HttpContext http, int id, RenameCodeReq r, InventoryApp inv) => ApiExecutor.App(http, c => inv.RenameLocationCode(c, id, r)));
        api.MapPost("/contacts", (HttpContext http, ContactReq r, SetupApp setup) => ApiExecutor.App(http, c => setup.AddContact(c, r)));
        api.MapPut("/contacts/{id:int}/code", (HttpContext http, int id, RenameCodeReq r, SetupApp setup) => ApiExecutor.App(http, c => setup.RenameContactCode(c, id, r)));
        api.MapPut("/contacts/{name}", (HttpContext http, string name, ContactReq r, SetupApp setup) => ApiExecutor.App(http, c => setup.SetContact(c, name, r)));
        api.MapPost("/item-categories", (HttpContext http, CategoryReq r, InventoryApp inv) => ApiExecutor.App(http, c => inv.AddCategory(c, r)));
        api.MapPut("/item-categories/{id:int}", (HttpContext http, int id, CategoryReq r, InventoryApp inv) => ApiExecutor.App(http, c => inv.SetCategory(c, id, r)));
        api.MapDelete("/item-categories/{id:int}", (HttpContext http, int id, InventoryApp inv) => ApiExecutor.App(http, c => inv.DeleteCategory(c, id)));
        api.MapGet("/item-categories", (HttpContext http, InventoryApp inv) => ApiExecutor.App(http, c => inv.Categories(c)));
        api.MapPost("/item-templates", (HttpContext http, TemplateReq r, InventoryApp inv) => ApiExecutor.App(http, c => inv.PutTemplate(c, r)));
        api.MapDelete("/item-templates/{id:int}", (HttpContext http, int id, InventoryApp inv) => ApiExecutor.App(http, c => inv.DeleteTemplate(c, id)));
        api.MapPost("/items", (HttpContext http, ItemReq r, InventoryApp inv) => ApiExecutor.App(http, c => inv.AddItem(c, r)));
        api.MapPut("/items/{id:int}/code", (HttpContext http, int id, RenameCodeReq r, InventoryApp inv) => ApiExecutor.App(http, c => inv.RenameItemCode(c, id, r)));
        api.MapDelete("/items/{id:int}", (HttpContext http, int id, InventoryApp inv) => ApiExecutor.App(http, c => inv.DeleteItem(c, id)));
        api.MapGet("/items/{name}", (HttpContext http, string name, InventoryApp inv) => ApiExecutor.App(http, c => inv.Item(c, name)));
        api.MapPut("/items/{name}", (HttpContext http, string name, ItemReq r, InventoryApp inv) => ApiExecutor.App(http, c => inv.SetItem(c, name, r)));
        // Posting setup tables (one row per exact combination; PUT creates or replaces the row)
        api.MapGet("/setup/general", (HttpContext http, SetupApp setup) => ApiExecutor.App(http, c => setup.GeneralSetups(c)));
        api.MapPut("/setup/general", (HttpContext http, GeneralSetupReq r, SetupApp setup) => ApiExecutor.App(http, c => setup.PutGeneralSetup(c, r)));
        api.MapPut("/setup/inventory", (HttpContext http, InventorySetupReq r, InventoryApp inv) => ApiExecutor.App(http, c => inv.PutInventorySetup(c, r)));
        api.MapPut("/posting-groups", (HttpContext http, GroupReq r, SetupApp setup) => ApiExecutor.App(http, c => setup.PutGroup(c, r)));
        // kind = gen-bus / gen-prod / inventory; the list carries where each group is used, delete refuses a used group.
        api.MapGet("/posting-groups/{kind}", (HttpContext http, string kind, SetupApp setup) => ApiExecutor.App(http, c => setup.PostingGroups(c, GlOps.GroupKind(kind))));
        api.MapDelete("/posting-groups/{kind}/{code}", (HttpContext http, string kind, string code, SetupApp setup) =>
            ApiExecutor.App(http, c => setup.DeletePostingGroup(c, GlOps.GroupKind(kind), code)));
        api.MapPut("/setup/customer-groups", (HttpContext http, PartyGroupReq r, SetupApp setup) => ApiExecutor.App(http, c => setup.PutCustomerGroup(c, r)));
        api.MapPut("/setup/vendor-groups", (HttpContext http, PartyGroupReq r, SetupApp setup) => ApiExecutor.App(http, c => setup.PutVendorGroup(c, r)));
        api.MapPost("/documents", (HttpContext http, DocReq r, LedgerApp gl) => ApiExecutor.App(http, c => gl.Post(c, r)));
        api.MapPost("/documents/{no}/reverse", (HttpContext http, string no, ReverseReq? r, LedgerApp gl) => ApiExecutor.App(http, c => gl.Reverse(c, no, r)));
        // Reversal / correction (of any posted document or posted application document): chain plan, reversal (the chain together; becomes pending approval when approval is needed), creating the correction draft
        api.MapGet("/documents/{no}/reversal-plan", (HttpContext http, string no, DateTime? date, PostedDocApp p) => ApiExecutor.App(http, c => p.Plan(c, no, date)));
        api.MapPost("/documents/{no}/reversal", (HttpContext http, string no, PostedReverseReq? r, PostedDocApp p) => ApiExecutor.App(http, c => p.Reverse(c, no, r)));
        api.MapPost("/documents/{no}/correction", (HttpContext http, string no, PostedDocApp p) => ApiExecutor.App(http, c => p.StartCorrection(c, no)));
        api.MapGet("/documents/{no}/actions", (HttpContext http, string no, PostedDocApp p) => ApiExecutor.App(http, c => p.State(c, no)));
        api.MapPost("/adjust-cost", (HttpContext http, AdjustCostReq? r, InventoryApp inv) => ApiExecutor.App(http, c => inv.AdjustCost(c, r)));

        // Voucher documents: draft save and delete, posting as an ordinary voucher
        api.MapGet("/vouchers", (HttpContext http, LedgerApp gl) => ApiExecutor.App(http, c => gl.Vouchers(c)));
        api.MapGet("/vouchers/{no}", (HttpContext http, string no, LedgerApp gl) => ApiExecutor.App(http, c => gl.Voucher(c, no)));
        api.MapPost("/vouchers", (HttpContext http, VoucherReq r, LedgerApp gl) => ApiExecutor.App(http, c => gl.SaveVoucher(c, null, r)));
        api.MapPut("/vouchers/{no}", (HttpContext http, string no, VoucherReq r, LedgerApp gl) => ApiExecutor.App(http, c => gl.SaveVoucher(c, no, r)));
        api.MapDelete("/vouchers/{no}", (HttpContext http, string no, LedgerApp gl) => ApiExecutor.App(http, c => gl.DeleteVoucher(c, no)));
        api.MapPost("/vouchers/{no}/post", (HttpContext http, string no, LedgerApp gl) => ApiExecutor.App(http, c => gl.PostVoucher(c, no)));

        api.MapGet("/settings", (HttpContext http, LedgerApp gl) => ApiExecutor.App(http, c => gl.Settings(c)));
        api.MapPut("/settings", (HttpContext http, SettingsReq r, LedgerApp gl) => ApiExecutor.App(http, c => gl.SetSettings(c, r)));
        api.MapGet("/change-log", (HttpContext http, string? table, string? record, DateTime? from, DateTime? to, LedgerApp gl) =>
            ApiExecutor.App(http, c => gl.ChangeLog(c, table, record, from, to)));

        // ---------- G/L features ----------
        api.MapPut("/dimensions/defaults", (HttpContext http, DimDefaultReq r, LedgerApp gl) => ApiExecutor.App(http, c => gl.SetDefaultDims(c, r)));
        api.MapPost("/gl-entries/{no:int}/reverse-transaction", (HttpContext http, int no, ReverseReq? r, LedgerApp gl) => ApiExecutor.App(http, c => gl.ReverseTransaction(c, no, r)));
        api.MapPost("/registers/{no:int}/reverse", (HttpContext http, int no, ReverseReq? r, LedgerApp gl) => ApiExecutor.App(http, c => gl.ReverseRegister(c, no, r)));
        api.MapPost("/close-year", (HttpContext http, CloseYearReq r, LedgerApp gl) => ApiExecutor.App(http, c => gl.CloseYear(c, r)));
        api.MapPut("/budget", (HttpContext http, List<BudgetReq> rows, LedgerApp gl) => ApiExecutor.App(http, c => gl.SetBudget(c, rows)));
        api.MapGet("/chart", (HttpContext http, DateTime? from, DateTime? to, LedgerApp gl) => ApiExecutor.App(http, c => gl.Chart(c, from, to)));
        api.MapGet("/navigate", (HttpContext http, string doc, DateTime? date, LedgerApp gl) => ApiExecutor.App(http, c => gl.Navigate(c, doc, date)));

        // ---------- Tax (Purely Configurable Taxes) ----------
        api.MapGet("/vat/setup", (HttpContext http, TaxApp tax) => ApiExecutor.App(http, c => tax.VatSetup(c)));
        api.MapPut("/vat/settings", (HttpContext http, VatSettingsReq r, TaxApp tax) => ApiExecutor.App(http, c => tax.SetVatSettings(c, r)));
        api.MapPost("/vat/compute", (HttpContext http, TaxCalcReq r, TaxApp tax) => ApiExecutor.App(http, c => tax.Compute(c, r)));
        api.MapPost("/vat/tax-payments", (HttpContext http, TaxPaymentReq r, TaxApp tax) => ApiExecutor.App(http, c => tax.TaxPayment(c, r)));
        api.MapGet("/vat/entries", (HttpContext http, DateTime? from, DateTime? to, string? type, string? taxCode, bool? closed, string? doc, string? tag, TaxApp tax) =>
            ApiExecutor.App(http, c => tax.VatEntries(c, from, to, type, taxCode, closed, doc, tag)));
        api.MapGet("/vat/statements", (HttpContext http, TaxApp tax) => ApiExecutor.App(http, c => tax.Statements(c)));
        api.MapPut("/vat/statements/{template}/{name}", (HttpContext http, string template, string name, VatStatementReq r, TaxApp tax) =>
            ApiExecutor.App(http, c => tax.PutStatement(c, template, name, r)));
        api.MapGet("/vat/statements/{template}/{name}/preview", (HttpContext http, string template, string name, DateTime from, DateTime to, string? selection, string? currency, TaxApp tax) =>
            ApiExecutor.App(http, c => tax.StatementPreview(c, template, name, from, to, selection, currency)));
        api.MapGet("/vat/statements/{template}/{name}/lines/{lineNo:int}/entries", (HttpContext http, string template, string name, int lineNo, DateTime from, DateTime to, string? selection, TaxApp tax) =>
            ApiExecutor.App(http, c => tax.StatementEntries(c, template, name, lineNo, from, to, selection)));
        api.MapGet("/vat/periods", (HttpContext http, TaxApp tax) => ApiExecutor.App(http, c => tax.Periods(c)));
        api.MapPost("/vat/periods", (HttpContext http, VatPeriodsReq r, TaxApp tax) => ApiExecutor.App(http, c => tax.CreatePeriods(c, r)));
        api.MapGet("/vat/returns", (HttpContext http, TaxApp tax) => ApiExecutor.App(http, c => tax.Returns(c)));
        api.MapGet("/vat/returns/{no}", (HttpContext http, string no, TaxApp tax) => ApiExecutor.App(http, c => tax.Return(c, no)));
        api.MapPost("/vat/returns", (HttpContext http, VatReturnReq r, TaxApp tax) => ApiExecutor.App(http, c => tax.CreateReturn(c, r)));
        api.MapPost("/vat/returns/{no}/{action}", (HttpContext http, string no, string action, TaxApp tax) => ApiExecutor.App(http, c => tax.ReturnAction(c, no, action)));
        api.MapGet("/vat/returns/{no}/boxes/{box}/entries", (HttpContext http, string no, string box, TaxApp tax) => ApiExecutor.App(http, c => tax.BoxEntries(c, no, box)));
        api.MapPost("/vat/settlement", (HttpContext http, VatSettleReq r, TaxApp tax) => ApiExecutor.App(http, c => tax.Settle(c, r)));
        api.MapGet("/vat/settlements", (HttpContext http, TaxApp tax) => ApiExecutor.App(http, c => tax.Settlements(c)));

        // ---------- many items, list views, analysis mode ----------
        api.MapPost("/bulk-items", (HttpContext http, BulkItemsReq? r, InventoryApp inv) => ApiExecutor.App(http, c => inv.BulkItems(c, r)));
        api.MapGet("/items", (HttpContext http, string? search, string? category, string? type, string? blocked, bool? hasStock, string? costing,
            string? genProd, string? invGroup, string? tax, string? view, string? sort, bool? desc, int? page, int? pageSize, InventoryApp inv) =>
            ApiExecutor.App(http, c => inv.Items(c, new ItemFilter
            {
                Search = search, Category = category, Type = type, Blocked = blocked, HasStock = hasStock, Costing = costing,
                GenProd = genProd, InvGroup = invGroup, Tax = tax
            }, view, sort, desc, page, pageSize)));
        api.MapGet("/views", (HttpContext http, string? page, AnalysisApp ana) => ApiExecutor.App(http, c => ana.Views(c, page)));
        api.MapPost("/views", (HttpContext http, ViewReq r, AnalysisApp ana) => ApiExecutor.App(http, c => ana.SaveView(c, r)));
        api.MapDelete("/views/{page}/{name}", (HttpContext http, string page, string name, AnalysisApp ana) => ApiExecutor.App(http, c => ana.DeleteView(c, page, name)));
        api.MapGet("/analysis/fields", (HttpContext http, string page, AnalysisApp ana) => ApiExecutor.App(http, c => ana.Fields(c, page)));
        api.MapPost("/analysis", (HttpContext http, AnalysisReq r, AnalysisApp ana) => ApiExecutor.App(http, c => ana.Analyse(c, r)));
        api.MapGet("/analyses", (HttpContext http, string? page, AnalysisApp ana) => ApiExecutor.App(http, c => ana.Analyses(c, page)));
        api.MapPost("/analyses", (HttpContext http, SaveAnalysisReq r, AnalysisApp ana) => ApiExecutor.App(http, c => ana.SaveAnalysis(c, r)));
        api.MapDelete("/analyses/{page}/{name}", (HttpContext http, string page, string name, AnalysisApp ana) => ApiExecutor.App(http, c => ana.DeleteAnalysis(c, page, name)));

        // ---------- bulk & periods ----------
        api.MapPost("/bulk", (HttpContext http, BulkReq? r, LedgerApp gl) => ApiExecutor.App(http, c => gl.Bulk(c, r)));
        api.MapPut("/periods", (HttpContext http, PeriodReq r, LedgerApp gl) => ApiExecutor.App(http, c => gl.SetPeriod(c, r)));
        api.MapGet("/periods/closed", (HttpContext http, LedgerApp gl) => ApiExecutor.App(http, c => gl.ClosedPeriods(c)));
        api.MapPost("/periods/{year:int}/{month:int}/close", (HttpContext http, int year, int month, LedgerApp gl) => ApiExecutor.App(http, c => gl.CloseMonth(c, year, month)));
        api.MapPost("/periods/{year:int}/{month:int}/reopen", (HttpContext http, int year, int month, LedgerApp gl) => ApiExecutor.App(http, c => gl.ReopenMonth(c, year, month)));

        // ---------- read ----------
        api.MapGet("/gl-entries", (HttpContext http, string? account, string? doc, DateTime? from, DateTime? to, string? dept, string? project, LedgerApp gl) =>
            ApiExecutor.App(http, c => gl.Entries(c, account, doc, from, to, dept, project)));
        api.MapGet("/trial-balance", (HttpContext http, DateTime? asOf, DateTime? from, DateTime? to, bool? withClosing, bool? includeZero, LedgerApp gl) =>
            ApiExecutor.App(http, c => gl.TrialBalance(c, asOf, from, to, withClosing, includeZero)));
        api.MapGet("/item-ledger", (HttpContext http, string item, InventoryApp inv) => ApiExecutor.App(http, c => inv.ItemLedger(c, item)));
        api.MapGet("/documents", (HttpContext http, LedgerApp gl) => ApiExecutor.App(http, c => gl.Documents(c)));
        api.MapGet("/documents/{no}", (HttpContext http, string no, LedgerApp gl) => ApiExecutor.App(http, c => gl.Document(c, no)));
        api.MapGet("/registers", (HttpContext http, LedgerApp gl) => ApiExecutor.App(http, c => gl.Registers(c)));
    }
}
