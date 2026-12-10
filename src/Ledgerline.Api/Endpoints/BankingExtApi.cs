using Ledgerline.Application.Banking;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace Ledgerline.Api.Endpoints;

/// Book-scoped Minimal APIs for multi-format bank statement import (MT940 / OFX / CAMT.053 / CSV + SHA-256 dedup)
/// and automatic payment matching rules, scoring sessions, and G/L + AR/AP voucher application.
/// Only forwards: permissions, lock, saving and audit are all done in the service through the unified entry.
public static class BankingExtApi
{
    public static void MapBankingExtApi(this WebApplication app)
    {
        var bank = app.MapGroup("/api/books/{bookId:int}/bank");

        bank.MapPost("/import", (HttpContext http, BankImportAndMatchService svc, ImportBankStatementReq req) =>
            ApiExecutor.App(http, c => svc.ImportStatement(c, req), StatusCodes.Status201Created));

        bank.MapGet("/imports", (HttpContext http, BankImportAndMatchService svc, string? bankCode, string? bankAccountCode) =>
            ApiExecutor.App(http, c => svc.ListBatches(c, bankCode ?? bankAccountCode)));

        bank.MapGet("/imported-lines", (HttpContext http, BankImportAndMatchService svc, string? bankCode, string? bankAccountCode, bool? unmatchedOnly) =>
            ApiExecutor.App(http, c => svc.ListLines(c, bankCode ?? bankAccountCode, unmatchedOnly ?? false)));

        bank.MapGet("/match-rules", (HttpContext http, BankImportAndMatchService svc) =>
            ApiExecutor.App(http, c => svc.ListRules(c)));

        bank.MapPost("/match-rules", (HttpContext http, BankImportAndMatchService svc, UpsertMatchRuleReq req) =>
            ApiExecutor.App(http, c => svc.UpsertRule(c, req)));

        bank.MapDelete("/match-rules/{ruleId:int}", (HttpContext http, BankImportAndMatchService svc, int ruleId) =>
            ApiExecutor.App(http, c =>
            {
                svc.DeleteRule(c, ruleId);
                return new { ok = true, ruleId };
            }));

        bank.MapPost("/match/run", (HttpContext http, BankImportAndMatchService svc, RunPaymentMatchReq? req) =>
            ApiExecutor.App(http, c => svc.RunMatch(c, req ?? new RunPaymentMatchReq())));

        bank.MapPost("/match/{sessionId:int}/apply", (HttpContext http, BankImportAndMatchService svc, int sessionId, ApplyProposalsReq? req) =>
            ApiExecutor.App(http, c => svc.ApplyProposals(c, sessionId, req?.LineIds)));
    }
}
