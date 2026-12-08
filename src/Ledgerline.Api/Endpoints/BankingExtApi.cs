using Ledgerline.Application.Banking;
using Ledgerline.Application.Platform;
using Ledgerline.Domain.Platform;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace Ledgerline.Api.Endpoints;

/// Book-scoped Minimal APIs for multi-format bank statement import (MT940 / OFX / CAMT.053 / CSV + SHA-256 dedup)
/// and automatic payment matching rules, scoring sessions, and G/L + AR/AP voucher application.
public static class BankingExtApi
{
    public static void MapBankingExtApi(this WebApplication app)
    {
        var bank = app.MapGroup("/api/books/{bookId:int}/bank");

        bank.MapPost("/import", (HttpContext http, BankImportAndMatchService svc, int bookId, ImportBankStatementReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return svc.ImportStatement(uid, bookId, req);
            }, StatusCodes.Status201Created));

        bank.MapGet("/imports", (HttpContext http, BankImportAndMatchService svc, AccessControlService access, int bookId, string? bankCode, string? bankAccountCode) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.BankRead);
                return svc.ListBatches(bookId, bankCode ?? bankAccountCode);
            }));

        bank.MapGet("/imported-lines", (HttpContext http, BankImportAndMatchService svc, AccessControlService access, int bookId, string? bankCode, string? bankAccountCode, bool? unmatchedOnly) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.BankRead);
                return svc.ListLines(bookId, bankCode ?? bankAccountCode, unmatchedOnly ?? false);
            }));

        bank.MapGet("/match-rules", (HttpContext http, BankImportAndMatchService svc, AccessControlService access, int bookId) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.BankRead);
                return svc.ListRules(bookId);
            }));

        bank.MapPost("/match-rules", (HttpContext http, BankImportAndMatchService svc, int bookId, UpsertMatchRuleReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return svc.UpsertRule(uid, bookId, req);
            }));

        bank.MapDelete("/match-rules/{ruleId:int}", (HttpContext http, BankImportAndMatchService svc, AccessControlService access, int bookId, int ruleId) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.BankReconcile);
                if (!svc.DeleteRule(bookId, ruleId))
                    throw new NotFoundDomainException($"匹配规则不存在：#{ruleId}");
                return new { ok = true, ruleId };
            }));

        bank.MapPost("/match/run", (HttpContext http, BankImportAndMatchService svc, int bookId, RunPaymentMatchReq? req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return svc.RunMatch(uid, bookId, req ?? new RunPaymentMatchReq());
            }));

        bank.MapPost("/match/{sessionId:int}/apply", (HttpContext http, BankImportAndMatchService svc, int bookId, int sessionId, ApplyProposalsReq? req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return svc.ApplyProposals(uid, bookId, sessionId, req?.LineIds);
            }));
    }
}
