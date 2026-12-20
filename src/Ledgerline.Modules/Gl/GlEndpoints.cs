using Ledgerline.Core.Primitives;
using Ledgerline.Modules.Foundation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Ledgerline.Modules.Gl;

public sealed record UpsertDimensionApiRequest(string Code, string Name, bool Blocked = false);
public sealed record UpsertDimensionValueApiRequest(string DimensionCode, string Code, string Name, bool Blocked = false);
public sealed record CreateFiscalYearApiRequest(int Year, int StartMonth = 1);
public sealed record ReverseApiRequest(DateOnly? ReversalDate = null, string? ReasonCode = null);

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

        gl.MapGet("/vouchers", async (HttpContext ctx, string bookSlug, DocumentStatus? status, string? search, VoucherService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListVouchersAsync(await resolveCaller(ctx, bookSlug, ct), status, search, ct)));

        gl.MapGet("/vouchers/{id:int}", async (HttpContext ctx, string bookSlug, int id, VoucherService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetVoucherAsync(await resolveCaller(ctx, bookSlug, ct), id, ct)));

        gl.MapPost("/vouchers", async (HttpContext ctx, string bookSlug, SaveVoucherRequest req, VoucherService svc, CancellationToken ct) =>
            Results.Created($"/api/v1/books/{bookSlug}/gl/vouchers", await svc.CreateDraftAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        gl.MapPut("/vouchers/{id:int}", async (HttpContext ctx, string bookSlug, int id, SaveVoucherRequest req, VoucherService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpdateDraftAsync(await resolveCaller(ctx, bookSlug, ct), id, req, ct)));

        gl.MapDelete("/vouchers/{id:int}", async (HttpContext ctx, string bookSlug, int id, VoucherService svc, CancellationToken ct) =>
        {
            await svc.DeleteDraftAsync(await resolveCaller(ctx, bookSlug, ct), id, ct);
            return Results.NoContent();
        });

        gl.MapPost("/vouchers/{id:int}/preview", async (HttpContext ctx, string bookSlug, int id, VoucherService svc, CancellationToken ct) =>
            Results.Ok(await svc.PreviewPostVoucherAsync(await resolveCaller(ctx, bookSlug, ct), id, ct)));

        gl.MapPost("/vouchers/{id:int}/post", async (HttpContext ctx, string bookSlug, int id, VoucherService svc, CancellationToken ct) =>
            Results.Ok(await svc.PostVoucherAsync(await resolveCaller(ctx, bookSlug, ct), id, ct)));

        gl.MapPost("/vouchers/{id:int}/reverse", async (HttpContext ctx, string bookSlug, int id, ReverseApiRequest? req, VoucherService svc, CancellationToken ct) =>
            Results.Ok(await svc.ReverseVoucherAsync(await resolveCaller(ctx, bookSlug, ct), id, req?.ReversalDate, req?.ReasonCode, ct)));

        gl.MapGet("/entries", async (HttpContext ctx, string bookSlug, int? accountId, DateOnly? from, DateOnly? to, string? docNo, int? txNo, bool? hideReversed, GlReportService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListEntriesAsync(await resolveCaller(ctx, bookSlug, ct), new GlEntryFilter(accountId, from, to, docNo, txNo, hideReversed ?? false), ct)));

        gl.MapGet("/registers", async (HttpContext ctx, string bookSlug, GlReportService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListRegistersAsync(await resolveCaller(ctx, bookSlug, ct), 200, ct)));

        gl.MapPost("/transactions/{txNo:int}/reverse", async (HttpContext ctx, string bookSlug, int txNo, ReverseApiRequest? req, GlReversalService svc, CancellationToken ct) =>
            Results.Ok(await svc.ReverseTransactionAsync(await resolveCaller(ctx, bookSlug, ct), txNo, req?.ReversalDate, req?.ReasonCode, ct)));

        gl.MapPost("/close/preview", async (HttpContext ctx, string bookSlug, CloseIncomeStatementRequest req, GlClosingService svc, CancellationToken ct) =>
            Results.Ok(await svc.PreviewCloseIncomeStatementAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        gl.MapPost("/close", async (HttpContext ctx, string bookSlug, CloseIncomeStatementRequest req, GlClosingService svc, CancellationToken ct) =>
            Results.Ok(await svc.CloseIncomeStatementAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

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

        return bookGroup;
    }
}
