using Ledgerline.Api;
using Ledgerline.Application.Inventory;
using Ledgerline.Application.Ledger;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Ledgerline.Domain.GeneralLedger;
namespace Ledgerline.Api.Endpoints;

/// Local JSON API for receivables, payables, bank and currencies: only forwards to FinanceApp.
public static partial class FinanceApi
{
    public static void MapFinanceApi(this WebApplication app)
    {
        var api = app.MapGroup("/api");

        // ---------- Currencies / exchange rates ----------
        api.MapGet("/currencies", (HttpContext http, FinanceApp fin) => ApiExecutor.App(http, c => fin.Currencies(c)));
        api.MapPut("/currencies/{code}", (HttpContext http, string code, CurrencyReq r, FinanceApp fin) => ApiExecutor.App(http, c => fin.PutCurrency(c, code, r)));
        api.MapPut("/currencies/{code}/rates", (HttpContext http, string code, List<ExchRateReq> r, FinanceApp fin) => ApiExecutor.App(http, c => fin.PutRates(c, code, r)));

        // ---------- Parallel currencies ----------
        api.MapGet("/parallel-currencies", (HttpContext http, FinanceApp fin) => ApiExecutor.App(http, c => fin.ParallelCurrencies(c)));
        // Adding one gives the whole history its amounts in it (translated, rounding lines, closings): it cannot be taken out again.
        api.MapPost("/parallel-currencies", (HttpContext http, ParallelCurrencyReq r, FinanceApp fin) => ApiExecutor.App(http, c => fin.AddParallelCurrency(c, r)));
        api.MapGet("/parallel-currencies/{currency}/trial-balance", (HttpContext http, string currency, DateTime? from, DateTime? to, FinanceApp fin) =>
            ApiExecutor.App(http, c => fin.ParallelTrialBalance(c, currency, from, to)));

        // ---------- Terms / setup ----------
        api.MapGet("/payment-terms", (HttpContext http, FinanceApp fin) => ApiExecutor.App(http, c => fin.PaymentTerms(c)));
        api.MapPut("/payment-terms/{code}", (HttpContext http, string code, PaymentTermsReq r, FinanceApp fin) => ApiExecutor.App(http, c => fin.PutPaymentTerms(c, code, r)));
        api.MapGet("/reminder-terms", (HttpContext http, FinanceApp fin) => ApiExecutor.App(http, c => fin.ReminderTerms(c)));
        api.MapPut("/reminder-terms/{code}", (HttpContext http, string code, ReminderTermsReq r, FinanceApp fin) => ApiExecutor.App(http, c => fin.PutReminderTerms(c, code, r)));
        api.MapGet("/finance-charge-terms", (HttpContext http, FinanceApp fin) => ApiExecutor.App(http, c => fin.FinChargeTerms(c)));
        api.MapPut("/finance-charge-terms/{code}", (HttpContext http, string code, FinChargeTermsReq r, FinanceApp fin) => ApiExecutor.App(http, c => fin.PutFinChargeTerms(c, code, r)));
        api.MapPut("/setup/payment-tolerance", (HttpContext http, PaymentToleranceReq r, FinanceApp fin) => ApiExecutor.App(http, c => fin.SetPaymentTolerance(c, r)));
        api.MapPut("/setup/customer-posting-groups", (HttpContext http, PartyGroupFullReq r, FinanceApp fin) => ApiExecutor.App(http, c => fin.PutCustomerPostingGroup(c, r)));
        api.MapPut("/setup/vendor-posting-groups", (HttpContext http, PartyGroupFullReq r, FinanceApp fin) => ApiExecutor.App(http, c => fin.PutVendorPostingGroup(c, r)));
        api.MapPut("/contacts/{name}/finance", (HttpContext http, string name, PartyFinanceReq r, FinanceApp fin) => ApiExecutor.App(http, c => fin.SetPartyFinance(c, name, r)));

        // ---------- Customers / vendors ----------
        foreach (var (side, path) in new[] { (CvSide.Customer, "customer"), (CvSide.Vendor, "vendor") })
        {
            api.MapGet($"/{path}s", (HttpContext http, FinanceApp fin) => ApiExecutor.App(http, c => fin.Parties(c, side)));
            api.MapGet($"/{path}-ledger-entries", (HttpContext http, string? name, bool? open, DateTime? from, DateTime? to, FinanceApp fin) =>
                ApiExecutor.App(http, c => fin.LedgerEntries(c, side, name, open, from, to)));
            api.MapGet($"/{path}-ledger-entries/{{no:int}}", (HttpContext http, int no, FinanceApp fin) => ApiExecutor.App(http, c => fin.LedgerEntry(c, side, no)));
            api.MapGet($"/detailed-{path}-ledger-entries", (HttpContext http, int? entry, FinanceApp fin) => ApiExecutor.App(http, c => fin.DetailedEntries(c, side, entry)));
            api.MapPost($"/{path}-ledger-entries/{{no:int}}/unapply", (HttpContext http, int no, UnapplyReq? r, FinanceApp fin) => ApiExecutor.App(http, c => fin.Unapply(c, side, no, r)));
            api.MapPost($"/{path}-ledger-entries/{{no:int}}/unapply/preview", (HttpContext http, int no, UnapplyReq? r, FinanceApp fin) =>
                ApiExecutor.App(http, c => fin.UnapplyPreview(c, side, no, r)));
            api.MapGet($"/aged-{(side == CvSide.Customer ? "receivables" : "payables")}", (HttpContext http, DateTime? asOf, int? periodDays, FinanceApp fin) =>
                ApiExecutor.App(http, c => fin.Aging(c, side, asOf, periodDays)));
            api.MapGet($"/{path}s/{{name}}/statement", (HttpContext http, string name, DateTime from, DateTime to, FinanceApp fin) =>
                ApiExecutor.App(http, c => fin.Statements(c, side, name, from, to)));
        }
        // Credit limit check: the customer's balance + an amount about to be invoiced (LCY) against the card's credit limit, and the overdue
        // balance on the date (default today).
        api.MapGet("/customers/{name}/credit-check", (HttpContext http, string name, decimal? amount, DateTime? date, FinanceApp fin) =>
            ApiExecutor.App(http, c => fin.CreditCheck(c, name, amount, date)));
        // Stock-out check: an item's stock at a warehouse against a quantity about to be sold; warn = the Sales Setup stock-out warning applies.
        api.MapGet("/items/{name}/stock-check", (HttpContext http, string name, decimal? qty, string? location, InventoryApp inv) =>
            ApiExecutor.App(http, c => inv.StockCheck(c, name, qty, location)));
        api.MapPost("/applications", (HttpContext http, ApplyReq r, FinanceApp fin) => ApiExecutor.App(http, c => fin.Apply(c, r)));
        api.MapPost("/applications/preview", (HttpContext http, ApplyReq r, FinanceApp fin) => ApiExecutor.App(http, c => fin.ApplyPreview(c, r)));
        api.MapPost("/payments/preview", (HttpContext http, WhtPaymentReq r, FinanceApp fin) => ApiExecutor.App(http, c => fin.PaymentPreview(c, r)));

        // ---------- Reminders / finance charge memos ----------
        api.MapGet("/reminders", (HttpContext http, FinanceApp fin) => ApiExecutor.App(http, c => fin.Reminders(c)));
        api.MapPost("/reminders/create", (HttpContext http, CreateRemindersReq r, FinanceApp fin) => ApiExecutor.App(http, c => fin.CreateReminders(c, r)));
        api.MapGet("/finance-charge-memos", (HttpContext http, FinanceApp fin) => ApiExecutor.App(http, c => fin.FinChargeMemos(c)));
        api.MapPost("/finance-charge-memos/create", (HttpContext http, CreateRemindersReq r, FinanceApp fin) => ApiExecutor.App(http, c => fin.CreateFinChargeMemos(c, r)));
        api.MapPost("/reminders/{no}/issue", (HttpContext http, string no, IssueReq? r, FinanceApp fin) => ApiExecutor.App(http, c => fin.Issue(c, no, r)));
        api.MapPost("/finance-charge-memos/{no}/issue", (HttpContext http, string no, IssueReq? r, FinanceApp fin) => ApiExecutor.App(http, c => fin.Issue(c, no, r)));

        // ---------- Direct receipts and payments / expense bills ----------
        api.MapPost("/payments/direct", (HttpContext http, DirectPaymentReq r, FinanceApp fin) => ApiExecutor.App(http, c => fin.DirectPayment(c, r)));
        api.MapPost("/payments/direct/preview", (HttpContext http, DirectPaymentReq r, FinanceApp fin) => ApiExecutor.App(http, c => fin.DirectPaymentPreview(c, r)));
        api.MapPost("/bills/direct", (HttpContext http, DirectBillReq r, FinanceApp fin) => ApiExecutor.App(http, c => fin.DirectBill(c, r)));

        // ---------- Bank ----------
        api.MapGet("/bank-accounts", (HttpContext http, FinanceApp fin) => ApiExecutor.App(http, c => fin.BankAccounts(c)));
        api.MapPut("/bank-accounts/{code}", (HttpContext http, string code, BankReq r, FinanceApp fin) => ApiExecutor.App(http, c => fin.PutBank(c, code, r)));
        api.MapPut("/bank-accounts/{id:int}/code", (HttpContext http, int id, RenameCodeReq r, FinanceApp fin) => ApiExecutor.App(http, c => fin.RenameBankCode(c, id, r)));
        api.MapPut("/setup/bank-posting-groups", (HttpContext http, BankGroupReq r, FinanceApp fin) => ApiExecutor.App(http, c => fin.PutBankGroup(c, r)));
        api.MapGet("/bank-ledger-entries", (HttpContext http, string? bank, bool? open, FinanceApp fin) => ApiExecutor.App(http, c => fin.BankEntries(c, bank, open)));
        api.MapGet("/bank-reconciliations", (HttpContext http, FinanceApp fin) => ApiExecutor.App(http, c => fin.BankRecs(c)));
        api.MapPost("/bank-reconciliations", (HttpContext http, BankRecReq r, FinanceApp fin) => ApiExecutor.App(http, c => fin.NewRec(c, r)));
        api.MapGet("/bank-reconciliations/{bank}/{no}", (HttpContext http, string bank, string no, FinanceApp fin) => ApiExecutor.App(http, c => fin.BankRec(c, bank, no)));
        api.MapPut("/bank-reconciliations/{bank}/{no}", (HttpContext http, string bank, string no, BankRecReq r, FinanceApp fin) => ApiExecutor.App(http, c => fin.UpdateRec(c, bank, no, r)));
        api.MapPost("/bank-reconciliations/{bank}/{no}/import", async (HttpContext http, string bank, string no, FinanceApp fin) =>
        {
            var body = await new StreamReader(http.Request.Body).ReadToEndAsync();
            return ApiExecutor.App(http, c => fin.ImportStatement(c, bank, no, body));
        });
        api.MapPost("/bank-reconciliations/{bank}/{no}/match", (HttpContext http, string bank, string no, MatchReq? r, FinanceApp fin) => ApiExecutor.App(http, c => fin.Match(c, bank, no, r)));
        api.MapPost("/bank-reconciliations/{bank}/{no}/lines/{line:int}/match", (HttpContext http, string bank, string no, int line, ManualMatchReq r, FinanceApp fin) =>
            ApiExecutor.App(http, c => fin.MatchLine(c, bank, no, line, r)));
        api.MapPost("/bank-reconciliations/{bank}/{no}/preview", (HttpContext http, string bank, string no, FinanceApp fin) => ApiExecutor.App(http, c => fin.RecPreview(c, bank, no)));
        api.MapPost("/bank-reconciliations/{bank}/{no}/post", (HttpContext http, string bank, string no, FinanceApp fin) => ApiExecutor.App(http, c => fin.PostRec(c, bank, no)));

        // ---------- Exchange rate adjustment ----------
        api.MapPost("/exch-rate-adjustments/preview", (HttpContext http, ExchAdjReq r, FinanceApp fin) => ApiExecutor.App(http, c => fin.ExchAdjPreview(c, r)));
        api.MapPost("/exch-rate-adjustments", (HttpContext http, ExchAdjReq r, FinanceApp fin) => ApiExecutor.App(http, c => fin.AdjustExchRates(c, r)));
        api.MapGet("/exch-rate-adjustment-registers", (HttpContext http, FinanceApp fin) => ApiExecutor.App(http, c => fin.ExchAdjRegisters(c)));
    }
}
