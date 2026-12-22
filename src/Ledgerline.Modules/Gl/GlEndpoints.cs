using Ledgerline.Core.Primitives;
using Ledgerline.Modules.Foundation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Ledgerline.Modules.Gl;

public sealed record UpsertDimensionApiRequest(string Code, string Name, bool Blocked = false);
public sealed record UpsertDimensionValueApiRequest(string DimensionCode, string Code, string Name, bool Blocked = false);
public sealed record CreateFiscalYearApiRequest(int Year, int StartMonth = 1);
public sealed record ReverseApiRequest(DateOnly? ReversalDate = null, string? ReasonCode = null, bool NegativeReversal = true);

public static class GlEndpoints
{
    public static RouteGroupBuilder MapGlEndpoints(this RouteGroupBuilder bookGroup, BookCallerResolver resolveCaller)
    {
        var gl = bookGroup.MapGroup("/gl").WithTags("General Ledger");

        gl.MapGet("/setup", async (HttpContext ctx, string bookSlug, GlSetupService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetSetupAsync(await resolveCaller(ctx, bookSlug, ct), ct)));

        gl.MapPut("/setup", async (HttpContext ctx, string bookSlug, UpdateGlSetupRequest req, GlSetupService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpdateSetupAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        gl.MapGet("/periods", async (HttpContext ctx, string bookSlug, GlSetupService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListPeriodsAsync(await resolveCaller(ctx, bookSlug, ct), ct)));

        gl.MapPost("/periods/fiscal-year", async (HttpContext ctx, string bookSlug, CreateFiscalYearApiRequest req, GlSetupService svc, CancellationToken ct) =>
            Results.Ok(await svc.CreateFiscalYearAsync(await resolveCaller(ctx, bookSlug, ct), req.Year, req.StartMonth, ct)));

        gl.MapPost("/periods/{id:int}/close", async (HttpContext ctx, string bookSlug, int id, GlSetupService svc, CancellationToken ct) =>
            Results.Ok(await svc.SetPeriodClosedAsync(await resolveCaller(ctx, bookSlug, ct), id, true, ct)));

        gl.MapPost("/periods/{id:int}/reopen", async (HttpContext ctx, string bookSlug, int id, GlSetupService svc, CancellationToken ct) =>
            Results.Ok(await svc.SetPeriodClosedAsync(await resolveCaller(ctx, bookSlug, ct), id, false, ct)));

        gl.MapGet("/accounts", async (HttpContext ctx, string bookSlug, string? search, bool? postingOnly, GlAccountService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListAccountsAsync(await resolveCaller(ctx, bookSlug, ct), search, postingOnly ?? false, ct)));

        gl.MapGet("/accounts/{id:int}", async (HttpContext ctx, string bookSlug, int id, GlAccountService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetAccountAsync(await resolveCaller(ctx, bookSlug, ct), id, ct)));

        gl.MapGet("/accounts/by-code/{code}", async (HttpContext ctx, string bookSlug, string code, GlReadStore store, CancellationToken ct) =>
        {
            var acct = await store.FindAccountByCodeAsync(await resolveCaller(ctx, bookSlug, ct), code, ct)
                ?? throw new NotFoundDomainException($"GL account '{code}' not found.");
            return Results.Ok(acct);
        });

        gl.MapPost("/accounts/seed-standard", async (HttpContext ctx, string bookSlug, GlAccountService svc, CancellationToken ct) =>
            Results.Ok(new { seeded = await svc.SeedStandardCoaAsync(await resolveCaller(ctx, bookSlug, ct), ct) }));

        gl.MapPost("/accounts", async (HttpContext ctx, string bookSlug, CreateGlAccountRequest req, GlAccountService svc, CancellationToken ct) =>
            Results.Created($"/api/v1/books/{bookSlug}/gl/accounts", await svc.CreateAccountAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        gl.MapPut("/accounts/{id:int}", async (HttpContext ctx, string bookSlug, int id, UpdateGlAccountRequest req, GlAccountService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpdateAccountAsync(await resolveCaller(ctx, bookSlug, ct), id, req, ct)));

        gl.MapDelete("/accounts/{id:int}", async (HttpContext ctx, string bookSlug, int id, GlAccountService svc, CancellationToken ct) =>
        {
            await svc.DeleteAccountAsync(await resolveCaller(ctx, bookSlug, ct), id, ct);
            return Results.NoContent();
        });

        gl.MapGet("/currencies", async (HttpContext ctx, string bookSlug, CurrencyService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListCurrenciesAsync(await resolveCaller(ctx, bookSlug, ct), ct)));

        gl.MapPost("/currencies", async (HttpContext ctx, string bookSlug, SaveCurrencyRequest req, CurrencyService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertCurrencyAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        gl.MapGet("/exchange-rates", async (HttpContext ctx, string bookSlug, string? currency, CurrencyService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListExchangeRatesAsync(await resolveCaller(ctx, bookSlug, ct), currency, ct)));

        gl.MapPost("/exchange-rates", async (HttpContext ctx, string bookSlug, SaveExchangeRateRequest req, CurrencyService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertExchangeRateAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        gl.MapGet("/dimensions", async (HttpContext ctx, string bookSlug, DimensionService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListDimensionsAsync(await resolveCaller(ctx, bookSlug, ct), ct)));

        gl.MapPost("/dimensions", async (HttpContext ctx, string bookSlug, UpsertDimensionApiRequest req, DimensionService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertDimensionAsync(await resolveCaller(ctx, bookSlug, ct), req.Code, req.Name, req.Blocked, ct)));

        gl.MapPost("/dimension-values", async (HttpContext ctx, string bookSlug, UpsertDimensionValueApiRequest req, DimensionService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertDimensionValueAsync(await resolveCaller(ctx, bookSlug, ct), req.DimensionCode, req.Code, req.Name, req.Blocked, ct)));

        gl.MapGet("/dimensions/account-defaults", async (HttpContext ctx, string bookSlug, int? accountId, DimensionService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListAccountDefaultDimensionsAsync(await resolveCaller(ctx, bookSlug, ct), accountId, ct)));

        gl.MapPost("/dimensions/account-defaults", async (HttpContext ctx, string bookSlug, SaveAccountDefaultDimensionRequest req, DimensionService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertAccountDefaultDimensionAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        gl.MapDelete("/dimensions/account-defaults/{id:int}", async (HttpContext ctx, string bookSlug, int id, DimensionService svc, CancellationToken ct) =>
        {
            await svc.DeleteAccountDefaultDimensionAsync(await resolveCaller(ctx, bookSlug, ct), id, ct);
            return Results.NoContent();
        });

        gl.MapGet("/entries", async (HttpContext ctx, string bookSlug, int? accountId, DateOnly? from, DateOnly? to, string? docNo, int? txNo, bool? hideReversed, GlReportService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListEntriesAsync(await resolveCaller(ctx, bookSlug, ct), new GlEntryFilter(accountId, from, to, docNo, txNo, hideReversed ?? false), ct)));

        gl.MapGet("/registers", async (HttpContext ctx, string bookSlug, GlReportService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListRegistersAsync(await resolveCaller(ctx, bookSlug, ct), 200, ct)));

        gl.MapPost("/close/preview", async (HttpContext ctx, string bookSlug, CloseIncomeStatementRequest req, GlClosingService svc, CancellationToken ct) =>
            Results.Ok(await svc.PreviewCloseIncomeStatementAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        gl.MapPost("/close", async (HttpContext ctx, string bookSlug, CloseIncomeStatementRequest req, GlClosingService svc, CancellationToken ct) =>
            Results.Ok(await svc.CloseIncomeStatementAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));


        gl.MapPost("/fx-revaluation/preview", async (HttpContext ctx, string bookSlug, FxRevaluationRequest req, GlOperationsService svc, CancellationToken ct) =>
            Results.Ok(await svc.PreviewFxRevaluationAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        gl.MapPost("/fx-revaluation/post", async (HttpContext ctx, string bookSlug, FxRevaluationRequest req, GlOperationsService svc, CancellationToken ct) =>
            Results.Ok(await svc.PostFxRevaluationAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        gl.MapGet("/recurring-templates", async (HttpContext ctx, string bookSlug, GlOperationsService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListRecurringTemplatesAsync(await resolveCaller(ctx, bookSlug, ct), ct)));

        gl.MapPost("/recurring-templates", async (HttpContext ctx, string bookSlug, SaveRecurringTemplateRequest req, GlOperationsService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertRecurringTemplateAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        gl.MapPost("/recurring-templates/{id:int}/execute", async (HttpContext ctx, string bookSlug, int id, ExecuteRecurringRequest req, GlOperationsService svc, CancellationToken ct) =>
            Results.Ok(await svc.ExecuteRecurringTemplateAsync(await resolveCaller(ctx, bookSlug, ct), id, req, ct)));

        gl.MapGet("/budgets", async (HttpContext ctx, string bookSlug, GlOperationsService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListBudgetsAsync(await resolveCaller(ctx, bookSlug, ct), ct)));

        gl.MapPost("/budgets", async (HttpContext ctx, string bookSlug, SaveGlBudgetRequest req, GlOperationsService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertBudgetAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        gl.MapGet("/budgets/{code}/entries", async (HttpContext ctx, string bookSlug, string code, GlOperationsService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListBudgetEntriesAsync(await resolveCaller(ctx, bookSlug, ct), code, ct)));

        gl.MapPost("/budgets/{code}/entries", async (HttpContext ctx, string bookSlug, string code, List<SaveGlBudgetEntryInput> entries, GlOperationsService svc, CancellationToken ct) =>
            Results.Ok(new { updated = await svc.UpsertBudgetEntriesAsync(await resolveCaller(ctx, bookSlug, ct), code, entries, ct) }));

        var rep = bookGroup.MapGroup("/reports").WithTags("Reports");
        rep.MapGet("/trial-balance", async (HttpContext ctx, string bookSlug, DateOnly? from, DateOnly? to, bool? showZero, bool? excludeClosing, GlReportService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetTrialBalanceAsync(await resolveCaller(ctx, bookSlug, ct), from, to, showZero ?? false, excludeClosing ?? false, ct)));

        rep.MapGet("/detail-ledger/{accountId:int}", async (HttpContext ctx, string bookSlug, int accountId, DateOnly? from, DateOnly? to, GlReportService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetAccountDetailLedgerAsync(await resolveCaller(ctx, bookSlug, ct), accountId, from, to, ct)));

        rep.MapGet("/income-statement", async (HttpContext ctx, string bookSlug, DateOnly from, DateOnly to, bool? showZero, bool? excludeClosing, GlReportService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetIncomeStatementAsync(await resolveCaller(ctx, bookSlug, ct), from, to, showZero ?? false, excludeClosing ?? true, ct)));

        rep.MapGet("/balance-sheet", async (HttpContext ctx, string bookSlug, DateOnly asOf, bool? showZero, GlReportService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetBalanceSheetAsync(await resolveCaller(ctx, bookSlug, ct), asOf, showZero ?? false, ct)));

        rep.MapGet("/by-dimension", async (HttpContext ctx, string bookSlug, string dimensionCode, DateOnly? from, DateOnly? to, GlReportService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetBalanceByDimensionAsync(await resolveCaller(ctx, bookSlug, ct), dimensionCode, from, to, ct)));

        rep.MapGet("/budget-vs-actual", async (HttpContext ctx, string bookSlug, string budgetCode, DateOnly from, DateOnly to, GlOperationsService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetBudgetVsActualAsync(await resolveCaller(ctx, bookSlug, ct), budgetCode, from, to, ct)));

        return bookGroup;
    }
}
