using System.Text;
using System.Text.Json;
using Ledgerline.Application.Ai;
using Ledgerline.Domain.GeneralLedger;
using Ledgerline.Application.Files;
using Ledgerline.Application.Platform;
using Ledgerline.Domain.Ai;
using Ledgerline.Domain.Platform;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace Ledgerline.Api.Endpoints;

public sealed record AiChatReq(
    string Prompt,
    string? SkillId = null,
    int? BookId = null,
    string? Model = null,
    decimal? Temperature = null);

public sealed record McpInvokeReq(
    string Tool,
    JsonElement? Args = null);

/// Minimal APIs for Declarative Accounting Skills, AI Assistant Chat, MCP Tool Dispatch + Two-Phase Confirmation,
/// and File Center Receipt/Document Text Extraction.
public static class AiAndMcpApi
{
    public static void MapAiAndMcpApi(this WebApplication app)
    {
        // ============================================================
        // 1. Declarative Accounting Skills (/api/ai/skills)
        // ============================================================
        app.MapGet("/api/ai/skills", (
            HttpContext http,
            AccountingSkillsService skills,
            string? category) =>
            PlatformHttp.Run(() =>
            {
                PlatformHttp.RequireUserId(http);
                var list = skills.ListSkills();
                if (!string.IsNullOrWhiteSpace(category))
                {
                    var cat = category.Trim();
                    list = list.Where(s =>
                        s.Category.Equals(cat, StringComparison.OrdinalIgnoreCase)
                        || s.Category.StartsWith(cat, StringComparison.OrdinalIgnoreCase)).ToList();
                }
                return list;
            }));

        app.MapGet("/api/ai/skills/{*id}", (
            HttpContext http,
            AccountingSkillsService skills,
            string id) =>
            PlatformHttp.Run(() =>
            {
                PlatformHttp.RequireUserId(http);
                return skills.GetSkill(id)
                    ?? throw new NotFoundDomainException(L.T("Accounting skill not found: {0}", id));
            }));

        // ============================================================
        // 2. AI Assistant Chat (/api/ai/chat)
        // ============================================================
        app.MapPost("/api/ai/chat", (
            HttpContext http,
            ILlmClient llm,
            AccountingSkillsService skills,
            MultiBookManager books,
            BookCommandExecutor exec,
            AiChatReq req,
            CancellationToken ct) =>
            RunAsync(async () =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                if (string.IsNullOrWhiteSpace(req.Prompt))
                    throw new ArgumentException(L.T("The prompt cannot be empty"));

                var systemBuilder = new StringBuilder();
                var baseSystem = skills.GetSystemPrompt();
                systemBuilder.AppendLine(string.IsNullOrWhiteSpace(baseSystem)
                    ? "You are the Ledgerline ERP AI accounting assistant. Answer concisely and rely on live book data and accounting skills."
                    : baseSystem);

                AccountingSkillDetail? loadedSkill = null;
                if (!string.IsNullOrWhiteSpace(req.SkillId))
                {
                    loadedSkill = skills.GetSkill(req.SkillId)
                        ?? throw new NotFoundDomainException(L.T("Accounting skill not found: {0}", req.SkillId));
                    systemBuilder.AppendLine();
                    systemBuilder.AppendLine($"--- Loaded Skill: {loadedSkill.Id} ({loadedSkill.Title}) ---");
                    systemBuilder.AppendLine(loadedSkill.Content);
                }

                if (req.BookId is int bid && bid > 0)
                {
                    var rec = books.FindRecord(bid)
                        ?? throw new NotFoundDomainException(L.T("Book does not exist: #{0}", bid));
                    exec.Read(new Caller(uid, bid, ActorChannel.Ai, PlatformHttp.ClientIp(http)), Permissions.BooksRead, gl =>
                    {
                        systemBuilder.AppendLine();
                        systemBuilder.AppendLine($"--- Active Book Context (#{rec.Id} {rec.Code}) ---");
                        systemBuilder.AppendLine($"Company: {rec.Name} | Country: {rec.Country} | Base Currency: {rec.Currency}");
                        systemBuilder.AppendLine($"Allowed Posting Period: {gl.AllowFrom:yyyy-MM-dd} .. {gl.AllowTo:yyyy-MM-dd} | Work Date: {gl.WorkDate:yyyy-MM-dd}");
                        systemBuilder.AppendLine($"Accounts: {gl.M.Accounts.Count}, Posted Docs: {gl.Docs.CountPosted()}, G/L Entries: {gl.Entries.Count}, Taxes: {string.Join(", ", gl.M.Taxes.Select(t => t.Code))}");
                        return 0;
                    });
                }

                var llmReq = new LlmRequest(
                    Messages:
                    [
                        new LlmMessage("system", systemBuilder.ToString()),
                        new LlmMessage("user", req.Prompt.Trim())
                    ],
                    Model: req.Model,
                    Temperature: req.Temperature ?? 0.2m);

                var resp = await llm.CompleteAsync(llmReq, ct);
                return new
                {
                    provider = resp.Provider,
                    model = resp.Model,
                    content = resp.Content,
                    promptTokens = resp.PromptTokens,
                    completionTokens = resp.CompletionTokens,
                    skillId = loadedSkill?.Id,
                    bookId = req.BookId
                };
            }));

        // ============================================================
        // 3. MCP Tool Catalog, Dispatch & Two-Phase Confirmation
        // ============================================================
        app.MapGet("/api/mcp/tools", (
            HttpContext http,
            McpDispatcherService mcp) =>
            PlatformHttp.Run(() =>
            {
                PlatformHttp.RequireUserId(http);
                return mcp.ListTools();
            }));

        app.MapPost("/api/books/{bookId:int}/mcp/invoke", (
            HttpContext http,
            McpDispatcherService mcp,
            int bookId,
            McpInvokeReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return mcp.Invoke(new Caller(uid, bookId, ActorChannel.Mcp, PlatformHttp.ClientIp(http)), req.Tool, req.Args);
            }));

        app.MapPost("/api/books/{bookId:int}/mcp/confirm/{token}", (
            HttpContext http,
            McpDispatcherService mcp,
            int bookId,
            string token) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return mcp.ConfirmAndExecute(new Caller(uid, bookId, ActorChannel.Mcp, PlatformHttp.ClientIp(http)), token);
            }));

        // ============================================================
        // 4. Receipt / Document Text Extraction (/api/books/{bookId}/ai/extract-text/{fileId})
        // ============================================================
        app.MapPost("/api/books/{bookId:int}/ai/extract-text/{fileId:int}", (
            HttpContext http,
            FileCenterService files,
            ITextExtractor extractor,
            int bookId,
            int fileId) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                var (meta, bytes) = files.Download(new Caller(uid, bookId, ActorChannel.Api, PlatformHttp.ClientIp(http)), fileId);
                return extractor.Extract(meta.FileName, meta.ContentType, bytes);
            }));
    }

    static async Task<IResult> RunAsync(Func<Task<object?>> action)
    {
        try
        {
            var data = await action();
            return Results.Ok(data);
        }
        catch (UnauthorizedDomainException e)
        {
            return Results.Json(new { error = e.Message, code = "unauthorized" }, statusCode: StatusCodes.Status401Unauthorized);
        }
        catch (ForbiddenDomainException e)
        {
            return Results.Json(new { error = e.Message, code = "forbidden", requiredPermission = e.RequiredPermission }, statusCode: StatusCodes.Status403Forbidden);
        }
        catch (NotFoundDomainException e)
        {
            return Results.Json(new { error = e.Message, code = "not_found" }, statusCode: StatusCodes.Status404NotFound);
        }
        catch (ConflictDomainException e)
        {
            return Results.Json(new { error = e.Message, code = "conflict" }, statusCode: StatusCodes.Status409Conflict);
        }
        catch (ArgumentException e)
        {
            return Results.BadRequest(new { error = e.Message, code = "bad_request" });
        }
        catch (FormatException e)
        {
            return Results.BadRequest(new { error = e.Message, code = "bad_request" });
        }
        catch (InvalidOperationException e)
        {
            return Results.Json(new { error = e.Message, code = "upstream_error" }, statusCode: StatusCodes.Status502BadGateway);
        }
    }
}
