using Ledgerline.Application.Governance;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace Ledgerline.Api.Endpoints;

/// Minimal APIs for book-scoped Document Number Series and Multi-Level Approval Workflows — forward to GovernanceApp.
public static class GovernanceApi
{
    public static void MapGovernanceApi(this WebApplication app)
    {
        // ============================================================
        // 1. Number Series (/api/books/{bookId:int}/no-series)
        // ============================================================
        var noSeries = app.MapGroup("/api/books/{bookId:int}/no-series");

        noSeries.MapGet("", (HttpContext http, GovernanceApp gov) =>
            ApiExecutor.App(http, c => gov.NoSeries(c)));

        noSeries.MapPost("", (HttpContext http, GovernanceApp gov, CreateNoSeriesReq req) =>
            ApiExecutor.App(http, c => gov.CreateNoSeries(c, req), StatusCodes.Status201Created));

        noSeries.MapPut("/{code}", (HttpContext http, GovernanceApp gov, string code, UpdateNoSeriesReq req) =>
            ApiExecutor.App(http, c => gov.UpdateNoSeries(c, code, req)));

        noSeries.MapPost("/{code}/next", (HttpContext http, GovernanceApp gov, string code, AllocateNextNoReq? req) =>
            ApiExecutor.App(http, c => gov.AllocateNextNo(c, code, req?.Date)));

        noSeries.MapGet("/{code}/preview", (HttpContext http, GovernanceApp gov, string code, DateTime? date) =>
            ApiExecutor.App(http, c => gov.PreviewNextNo(c, code, date)));

        noSeries.MapPost("/{code}/validate", (HttpContext http, GovernanceApp gov, string code, ValidateManualNoReq req) =>
            ApiExecutor.App(http, c => gov.ValidateManualNo(c, code, req.Number, req.Reserve)));

        // ============================================================
        // 2. Approval Rules (/api/books/{bookId:int}/approvals/rules)
        // ============================================================
        var rules = app.MapGroup("/api/books/{bookId:int}/approvals/rules");

        rules.MapGet("", (HttpContext http, GovernanceApp gov) =>
            ApiExecutor.App(http, c => gov.ApprovalRules(c)));

        rules.MapPost("", (HttpContext http, GovernanceApp gov, CreateApprovalRuleReq req) =>
            ApiExecutor.App(http, c => gov.CreateApprovalRule(c, req), StatusCodes.Status201Created));

        rules.MapPut("/{id:int}", (HttpContext http, GovernanceApp gov, int id, UpdateApprovalRuleReq req) =>
            ApiExecutor.App(http, c => gov.UpdateApprovalRule(c, id, req)));

        rules.MapDelete("/{id:int}", (HttpContext http, GovernanceApp gov, int id) =>
            ApiExecutor.App(http, c =>
            {
                gov.DeleteApprovalRule(c, id);
                return new { ok = true };
            }));

        // ============================================================
        // 3. Approval Delegates (/api/books/{bookId:int}/approvals/delegates)
        // ============================================================
        var delegates = app.MapGroup("/api/books/{bookId:int}/approvals/delegates");

        delegates.MapGet("", (HttpContext http, GovernanceApp gov) =>
            ApiExecutor.App(http, c => gov.ApprovalDelegates(c)));

        delegates.MapPost("", (HttpContext http, GovernanceApp gov, CreateApprovalDelegateReq req) =>
            ApiExecutor.App(http, c => gov.CreateApprovalDelegate(c, req), StatusCodes.Status201Created));

        delegates.MapDelete("/{id:int}", (HttpContext http, GovernanceApp gov, int id) =>
            ApiExecutor.App(http, c =>
            {
                gov.DeleteApprovalDelegate(c, id);
                return new { ok = true };
            }));

        // ============================================================
        // 4. Approval Requests (/api/books/{bookId:int}/approvals/requests)
        // ============================================================
        var requests = app.MapGroup("/api/books/{bookId:int}/approvals/requests");

        requests.MapGet("", (HttpContext http, GovernanceApp gov, string? status) =>
            ApiExecutor.App(http, c => gov.ApprovalRequests(c, status)));

        requests.MapPost("", (HttpContext http, GovernanceApp gov, SubmitApprovalReq req) =>
            ApiExecutor.App(http, c => gov.SubmitApproval(c, req), StatusCodes.Status201Created));

        requests.MapGet("/pending", (HttpContext http, GovernanceApp gov) =>
            ApiExecutor.App(http, c => gov.PendingApprovals(c)));

        requests.MapGet("/overdue", (HttpContext http, GovernanceApp gov, DateTime? asOfUtc) =>
            ApiExecutor.App(http, c => gov.OverdueApprovals(c, asOfUtc)));

        requests.MapPost("/{id:int}/approve", (HttpContext http, GovernanceApp gov, int id, ApprovalDecisionReq? req) =>
            ApiExecutor.App(http, c => gov.Approve(c, id, req?.Comment)));

        requests.MapPost("/{id:int}/reject", (HttpContext http, GovernanceApp gov, int id, ApprovalDecisionReq? req) =>
            ApiExecutor.App(http, c => gov.Reject(c, id, req?.Comment)));

        requests.MapPost("/{id:int}/cancel", (HttpContext http, GovernanceApp gov, int id, ApprovalDecisionReq? req) =>
            ApiExecutor.App(http, c => gov.CancelApproval(c, id, req?.Comment)));
    }
}
