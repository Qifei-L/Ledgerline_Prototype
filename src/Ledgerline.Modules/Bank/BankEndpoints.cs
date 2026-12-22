using Ledgerline.Modules.Foundation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Ledgerline.Modules.Bank;

public static class BankEndpoints
{
    public static RouteGroupBuilder MapBankEndpoints(this RouteGroupBuilder bookGroup, BookCallerResolver resolveCaller)
    {
        var bank = bookGroup.MapGroup("/bank").WithTags("Bank");

        bank.MapGet("/posting-groups", async (HttpContext ctx, string bookSlug, BankService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListPostingGroupsAsync(await resolveCaller(ctx, bookSlug, ct), ct)));

        bank.MapPost("/posting-groups", async (HttpContext ctx, string bookSlug, UpsertBankPostingGroupRequest req, BankService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertPostingGroupAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        bank.MapGet("/accounts", async (HttpContext ctx, string bookSlug, BankService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListBankAccountsAsync(await resolveCaller(ctx, bookSlug, ct), ct)));

        bank.MapGet("/accounts/{id:int}", async (HttpContext ctx, string bookSlug, int id, BankService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetBankAccountAsync(await resolveCaller(ctx, bookSlug, ct), id, ct)));

        bank.MapPost("/accounts", async (HttpContext ctx, string bookSlug, UpsertBankAccountRequest req, BankService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertBankAccountAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        bank.MapPost("/accounts/quick-create", async (HttpContext ctx, string bookSlug, QuickCreateBankAccountRequest req, BankService svc, CancellationToken ct) =>
            Results.Ok(await svc.QuickCreateBankAccountAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        bank.MapGet("/payment-methods", async (HttpContext ctx, string bookSlug, BankService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListPaymentMethodsAsync(await resolveCaller(ctx, bookSlug, ct), ct)));

        bank.MapPost("/payment-methods", async (HttpContext ctx, string bookSlug, UpsertPaymentMethodRequest req, BankService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertPaymentMethodAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        bank.MapGet("/entries", async (HttpContext ctx, string bookSlug, int? bankAccountId, DateOnly? from, DateOnly? to, bool? includeReversed, BankService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListEntriesAsync(await resolveCaller(ctx, bookSlug, ct), bankAccountId, from, to, includeReversed ?? false, ct)));

        bank.MapGet("/gl-reconciliation", async (HttpContext ctx, string bookSlug, DateOnly? asOf, BankService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetGlReconciliationAsync(await resolveCaller(ctx, bookSlug, ct), asOf, ct)));

        bank.MapPost("/transactions", async (HttpContext ctx, string bookSlug, PostBankTransactionRequest req, BankService svc, CancellationToken ct) =>
            Results.Ok(await svc.PostTransactionAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        bank.MapPost("/transfers", async (HttpContext ctx, string bookSlug, PostBankTransferRequest req, BankService svc, CancellationToken ct) =>
            Results.Ok(await svc.PostTransferAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        bank.MapPost("/transactions/{txNo:int}/reverse", async (HttpContext ctx, string bookSlug, int txNo, ReverseBankTransactionRequest req, BankService svc, CancellationToken ct) =>
            Results.Ok(await svc.ReverseTransactionAsync(await resolveCaller(ctx, bookSlug, ct), txNo, req, ct)));

        bank.MapGet("/reconciliations", async (HttpContext ctx, string bookSlug, int? bankAccountId, BankService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListReconciliationsAsync(await resolveCaller(ctx, bookSlug, ct), bankAccountId, ct)));

        bank.MapGet("/reconciliations/{id:int}", async (HttpContext ctx, string bookSlug, int id, BankService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetReconciliationAsync(await resolveCaller(ctx, bookSlug, ct), id, ct)));

        bank.MapPost("/reconciliations", async (HttpContext ctx, string bookSlug, CreateReconciliationRequest req, BankService svc, CancellationToken ct) =>
            Results.Ok(await svc.CreateReconciliationAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        bank.MapPost("/reconciliations/{id:int}/match", async (HttpContext ctx, string bookSlug, int id, MatchReconciliationLineRequest req, BankService svc, CancellationToken ct) =>
            Results.Ok(await svc.MatchLineAsync(await resolveCaller(ctx, bookSlug, ct), id, req, ct)));

        bank.MapPost("/reconciliations/{id:int}/post", async (HttpContext ctx, string bookSlug, int id, BankService svc, CancellationToken ct) =>
            Results.Ok(await svc.PostReconciliationAsync(await resolveCaller(ctx, bookSlug, ct), id, ct)));

        bank.MapGet("/documents", async (HttpContext ctx, string bookSlug, int? bankAccountId, BankDocStatus? status, BankService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListDocumentsAsync(await resolveCaller(ctx, bookSlug, ct), bankAccountId, status, ct)));

        bank.MapGet("/documents/{id:int}", async (HttpContext ctx, string bookSlug, int id, BankService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetDocumentAsync(await resolveCaller(ctx, bookSlug, ct), id, ct)));

        bank.MapPost("/documents", async (HttpContext ctx, string bookSlug, CreateBankDocumentRequest req, BankService svc, CancellationToken ct) =>
            Results.Ok(await svc.CreateDocumentAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));

        bank.MapDelete("/documents/{id:int}", async (HttpContext ctx, string bookSlug, int id, BankService svc, CancellationToken ct) =>
        {
            await svc.DeleteDraftDocumentAsync(await resolveCaller(ctx, bookSlug, ct), id, ct);
            return Results.NoContent();
        });

        bank.MapPost("/documents/{id:int}/post", async (HttpContext ctx, string bookSlug, int id, BankService svc, CancellationToken ct) =>
            Results.Ok(await svc.PostDocumentAsync(await resolveCaller(ctx, bookSlug, ct), id, ct)));

        bank.MapPost("/documents/{id:int}/reverse", async (HttpContext ctx, string bookSlug, int id, ReverseBankTransactionRequest req, BankService svc, CancellationToken ct) =>
            Results.Ok(await svc.ReverseDocumentAsync(await resolveCaller(ctx, bookSlug, ct), id, req, ct)));

        return bookGroup;
    }
}
