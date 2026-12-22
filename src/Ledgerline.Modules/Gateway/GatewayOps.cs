using Microsoft.Extensions.DependencyInjection;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Ledgerline.Core.Persistence;
using Ledgerline.Core.Primitives;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Ledgerline.Modules.Gateway;

public sealed class GatewayConfirmationToken
{
    public string Token { get; set; } = "";
    public string Actor { get; set; } = "";
    public string Method { get; set; } = "";
    public string Path { get; set; } = "";
    public string BodyHash { get; set; } = "";
    public DateTime ExpiresAtUtc { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}

public sealed class AiProviderConfig
{
    public int Id { get; set; } = 1;
    public string ProviderName { get; set; } = "OpenAI-Compatible / Gemini";
    public string BaseUrl { get; set; } = "https://generativelanguage.googleapis.com/v1beta/openai";
    public string Model { get; set; } = "gemini-2.5-flash";
    public string ApiKey { get; set; } = "";
    public string SystemPrompt { get; set; } = "";
    public bool Enabled { get; set; } = true;
    public string UpdatedBy { get; set; } = "";
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}


public sealed class AiToolCallLog
{
    public long Id { get; set; }
    public string Actor { get; set; } = "";
    public string BookSlug { get; set; } = "";
    public string ToolName { get; set; } = "";
    public string Method { get; set; } = "";
    public string Path { get; set; } = "";
    public string BodyHash { get; set; } = "";
    public string Decision { get; set; } = "Executed";
    public bool Ok { get; set; }
    public long LatencyMs { get; set; }
    public int PromptTokens { get; set; }
    public int CompletionTokens { get; set; }
    public decimal EstimatedCostUsd { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}

public sealed class AiChatThread
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..12];
    public string BookSlug { get; set; } = "";
    public string Actor { get; set; } = "";
    public string Title { get; set; } = "New Session";
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}

public sealed class AiChatMessage
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..12];
    public string ThreadId { get; set; } = "";
    public string? ParentMessageId { get; set; }
    public int BranchIndex { get; set; }
    public string Role { get; set; } = "user";
    public string Content { get; set; } = "";
    public string ToolTracesJson { get; set; } = "[]";
    public string CitationsJson { get; set; } = "[]";
    public int? FeedbackRating { get; set; }
    public string? FeedbackNote { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}

public sealed class GatewayManagementDbConfig : IManagementModelConfigurer
{
    public void Configure(ModelBuilder mb)
    {
        mb.Entity<GatewayConfirmationToken>(b =>
        {
            b.ToTable("gw_confirmation_token");
            b.HasKey(x => x.Token);
            b.Property(x => x.Token).HasMaxLength(80);
            b.Property(x => x.Actor).HasMaxLength(160).IsRequired();
            b.Property(x => x.Method).HasMaxLength(16).IsRequired();
            b.Property(x => x.Path).HasMaxLength(400).IsRequired();
            b.Property(x => x.BodyHash).HasMaxLength(128).IsRequired();
            b.HasIndex(x => x.ExpiresAtUtc);
        });

        mb.Entity<AiProviderConfig>(b =>
        {
            b.ToTable("gw_ai_provider_config");
            b.HasKey(x => x.Id);
            b.Property(x => x.ProviderName).HasMaxLength(120).IsRequired();
            b.Property(x => x.BaseUrl).HasMaxLength(400).IsRequired();
            b.Property(x => x.Model).HasMaxLength(120).IsRequired();
            b.Property(x => x.ApiKey).HasMaxLength(512).IsRequired();
            b.Property(x => x.SystemPrompt).HasMaxLength(4000).IsRequired();
            b.Property(x => x.UpdatedBy).HasMaxLength(160).IsRequired();
        });
        mb.Entity<AiToolCallLog>(b =>
        {
            b.ToTable("gw_ai_audit_log");
            b.HasKey(x => x.Id);
            b.Property(x => x.Actor).HasMaxLength(160).IsRequired();
            b.Property(x => x.BookSlug).HasMaxLength(80).IsRequired();
            b.Property(x => x.ToolName).HasMaxLength(80).IsRequired();
            b.Property(x => x.Method).HasMaxLength(16).IsRequired();
            b.Property(x => x.Path).HasMaxLength(400).IsRequired();
            b.Property(x => x.BodyHash).HasMaxLength(128).IsRequired();
            b.Property(x => x.Decision).HasMaxLength(32).IsRequired();
            b.HasIndex(x => x.CreatedAtUtc);
        });

        mb.Entity<AiChatThread>(b =>
        {
            b.ToTable("gw_ai_thread");
            b.HasKey(x => x.Id);
            b.Property(x => x.Id).HasMaxLength(40);
            b.Property(x => x.BookSlug).HasMaxLength(80).IsRequired();
            b.Property(x => x.Actor).HasMaxLength(160).IsRequired();
            b.Property(x => x.Title).HasMaxLength(200).IsRequired();
            b.HasIndex(x => new { x.BookSlug, x.Actor, x.UpdatedAtUtc });
        });

        mb.Entity<AiChatMessage>(b =>
        {
            b.ToTable("gw_ai_message");
            b.HasKey(x => x.Id);
            b.Property(x => x.Id).HasMaxLength(40);
            b.Property(x => x.ThreadId).HasMaxLength(40).IsRequired();
            b.Property(x => x.ParentMessageId).HasMaxLength(40);
            b.Property(x => x.Role).HasMaxLength(24).IsRequired();
            b.HasIndex(x => new { x.ThreadId, x.CreatedAtUtc });
        });
    }
}

public static class GatewayManagementDbExtensions
{
    public static DbSet<GatewayConfirmationToken> GatewayConfirmations(this ManagementDbContext db) => db.Set<GatewayConfirmationToken>();
    public static DbSet<AiProviderConfig> AiProviderConfigs(this ManagementDbContext db) => db.Set<AiProviderConfig>();
    public static DbSet<AiToolCallLog> AiToolCallLogs(this ManagementDbContext db) => db.Set<AiToolCallLog>();
    public static DbSet<AiChatThread> AiChatThreads(this ManagementDbContext db) => db.Set<AiChatThread>();
    public static DbSet<AiChatMessage> AiChatMessages(this ManagementDbContext db) => db.Set<AiChatMessage>();
}

public sealed record GatewayToolDefinition(
    string Name,
    string Title,
    string Description,
    bool Writes,
    object InputSchema);

public sealed record GatewaySkill(string Topic, string Title, string Summary, string Content);

public sealed record GatewayExecuteRequest(
    string Tool,
    Dictionary<string, JsonElement>? Arguments = null,
    bool ReadOnlyMode = false);

public sealed record McpJsonRpcRequest(
    string Jsonrpc = "2.0",
    JsonElement? Id = null,
    string Method = "",
    Dictionary<string, JsonElement>? Params = null);

public sealed record ApiOperationEntry(string Method, string Path, string? Summary, bool IsWrite);

public sealed record AiConfigView(
    string ProviderName,
    string BaseUrl,
    string Model,
    bool HasApiKey,
    string MaskedApiKey,
    string SystemPrompt,
    bool Enabled,
    string UpdatedBy,
    DateTime UpdatedAtUtc);

public sealed record SaveAiConfigRequest(
    string ProviderName,
    string BaseUrl,
    string Model,
    string? ApiKey,
    string? SystemPrompt,
    bool Enabled = true);

public sealed record AiChatTurn(string Role, string Content);

public sealed record AiAttachmentInput(
    string FileName,
    string MimeType,
    string? Base64Content = null,
    string? StorageKey = null);

public sealed record AiSourceCitation(
    string Label,
    string EntityType,
    string Route,
    string? Detail = null);

public sealed record AiFrontendAction(
    string ActionType,
    string Target,
    Dictionary<string, string>? Parameters = null);

public sealed record AiTelemetry(
    int PromptTokens,
    int CompletionTokens,
    int TotalTokens,
    long LatencyMs,
    decimal EstimatedCostUsd);

public enum AiStreamEventType
{
    RunStarted,
    StepStarted,
    ToolCallStart,
    ToolCallResult,
    TextMessageContent,
    FrontendAction,
    RunFinished,
    RunError
}

public sealed record AiStreamEvent(
    AiStreamEventType Type,
    string? Delta = null,
    string? Tool = null,
    string? Summary = null,
    bool? Ok = null,
    AiFrontendAction? Action = null,
    AiChatResponse? FinalResponse = null);

public sealed record RejectConfirmationRequest(string ConfirmationToken, string? RejectionReason = null);
public sealed record AiFeedbackRequest(string MessageId, int Rating, string? Note = null);

public sealed record AiChatRequest(
    string Message,
    string BookSlug,
    List<AiChatTurn>? History = null,
    bool ReadOnlyMode = false,
    string? PageRoute = null,
    string? ActiveEntity = null,
    string? EntityId = null,
    List<string>? SelectedIds = null,
    Dictionary<string, string>? ActiveFilters = null,
    string? FiscalPeriod = null,
    List<AiAttachmentInput>? Attachments = null,
    string? ThreadId = null,
    string? ParentMessageId = null);

public sealed record AiToolTrace(string Tool, string Summary, bool Ok);

public sealed record PendingWriteConfirmation(
    string ConfirmationToken,
    string Method,
    string Path,
    string BodyJson);

public sealed record AiChatResponse(
    string Reply,
    string Mode,
    List<AiToolTrace> ToolTraces,
    PendingWriteConfirmation? PendingConfirmation = null,
    List<AiSourceCitation>? Citations = null,
    List<AiFrontendAction>? FrontendActions = null,
    AiTelemetry? Telemetry = null,
    string? ThreadId = null,
    string? MessageId = null);

public sealed class GatewayService
{
    public const string ListBooksTool = "list_books";
    public const string GetSkillTool = "get_skill";
    public const string FindApiOperationTool = "find_api_operation";
    public const string CallApiReadTool = "call_api_read";
    public const string CallApiWriteTool = "call_api_write";

    private readonly EndpointDataSource _endpoints;
    private readonly IBookContextFactory _factory;

    private static readonly Dictionary<string, GatewaySkill> Skills = new(StringComparer.OrdinalIgnoreCase)
    {
        ["gl_voucher_posting"] = new(
            "gl_voucher_posting",
            "General Ledger & Multi-Account Voucher Posting",
            "Query CoA via call_api_read, draft voucher via L5 /journals/vouchers, preview with SAVEPOINT, then confirm and post.",
            "1. Call GET /api/v1/books/{slug}/gl/accounts to verify accounts.\n2. Use L5 POST /api/v1/books/{slug}/journals/vouchers with AccountType (GlAccount/BankAccount/Customer/Vendor/FixedAsset).\n3. Preview via POST .../preview.\n4. Confirm and POST .../post."),
        ["bank_quick_create"] = new(
            "bank_quick_create",
            "Dual-Mode Bank Account Creation (Pooled vs One-to-One)",
            "Create bank accounts in one step with either shared control G/L account (Pooled) or dedicated 1:1 G/L sub-account (OneToOne).",
            "Call POST /api/v1/books/{slug}/bank/accounts/quick-create with accountingMode ('Pooled' or 'OneToOne'), code, name, currencyCode, and optional parentGlAccountId."),
        ["posting_group_bootstrap"] = new(
            "posting_group_bootstrap",
            "Cross-Module Posting Group Readiness & Bootstrap",
            "Inspect posting group readiness across Bank, Sales, Purchases, Inventory, and FA, and initialize standard defaults in one call.",
            "1. GET /api/v1/books/{slug}/setup/posting-groups/readiness.\n2. POST /api/v1/books/{slug}/setup/posting-groups/bootstrap."),
        ["record_collaboration"] = new(
            "record_collaboration",
            "Document Attachments, Notes (@mentions), Links & Tags",
            "Attach source PDFs, post pinned notes with @email mentions, link external URLs, or tag any ERP record by RecordSystemId.",
            "Endpoints under /api/v1/books/{slug}/foundation/: /attachments, /notes (supports @email notifications), /links, /tags, /notifications."),
        ["financial_reports"] = new(
            "financial_reports",
            "Trial Balance, Income Statement, Balance Sheet & Cash Flow",
            "Query real-time PostgreSQL financial reports and indirect-method cash flow statement.",
            "GET /api/v1/books/{slug}/gl/reports/trial-balance, /statements, /detail-ledger, and GET /api/v1/books/{slug}/reporting/cash-flow or /comparative-pnl."),
        ["template_design"] = new(
            "template_design",
            "Print & Document Template Design",
            "Inspect data contracts, test via preview-draft, then save template.",
            "1. GET /api/v1/books/{slug}/foundation/templates/data-contracts.\n2. POST .../templates/preview-draft.\n3. Confirm and save to POST .../templates."),
        ["tax_settlement"] = new(
            "tax_settlement",
            "L5 Tax-Bank Atomic Settlement",
            "Settle open VAT or single-period WHT atomically with bank payment via L5 Journals.",
            "1. Check open entries via GET .../tax/vat-entries or /tax/wht-entries.\n2. Call POST .../journals/tax-bank-settlements/vat or /wht with BankAccountId.\n3. Verify bank-GL parity via GET .../bank/gl-reconciliation.")
    };

    private static readonly HashSet<string> ExcludedPrefixes = new(StringComparer.OrdinalIgnoreCase)
    {
        "/api/v1/gateway",
        "/api/v1/auth/sign-in",
        "/api/v1/auth/bootstrap",
        "/api/v1/auth/change-password",
        "/api/v1/auth/api-keys",
        "/api/v1/auth/audits",
        "/api/v1/users",
        "/api/v1/memberships"
    };

    private readonly IHttpClientFactory? _httpClientFactory;

    public GatewayService(EndpointDataSource endpoints, IBookContextFactory factory, IHttpClientFactory? httpClientFactory = null)
    {
        _endpoints = endpoints;
        _factory = factory;
        _httpClientFactory = httpClientFactory;
    }

    public IReadOnlyList<GatewaySkill> ListSkills() => Skills.Values.ToList();

    public IReadOnlyList<GatewayToolDefinition> GetVisibleTools(bool readOnly)
    {
        var tools = new List<GatewayToolDefinition>
        {
            new(ListBooksTool, "List Books", "List accounting books accessible to the current caller.", false,
                new { type = "object", properties = new { }, additionalProperties = false }),
            new(GetSkillTool, "Read Accounting Skill", "List or read accounting playbooks. Omit topic to list all.", false,
                new { type = "object", properties = new { topic = new { type = "string" } }, additionalProperties = false }),
            new(FindApiOperationTool, "Find API Operation", "Search the live Ledgerline API catalog.", false,
                new
                {
                    type = "object",
                    properties = new
                    {
                        query = new { type = "string" },
                        access = new { type = "string", @enum = new[] { "read", "write" } },
                        limit = new { type = "integer" },
                        offset = new { type = "integer" }
                    },
                    additionalProperties = false
                }),
            new(CallApiReadTool, "Call API (Read)", "Execute a read-only GET or safe preview POST operation using the caller's identity.", false,
                new
                {
                    type = "object",
                    required = new[] { "method", "path" },
                    properties = new
                    {
                        method = new { type = "string" },
                        path = new { type = "string" },
                        body = new { type = "object" }
                    },
                    additionalProperties = false
                })
        };

        if (!readOnly)
        {
            tools.Add(new(CallApiWriteTool, "Call API (Write)",
                "Execute a write API operation with two-phase confirmation (confirm=false returns preview + confirmation_token; confirm=true executes).",
                true,
                new
                {
                    type = "object",
                    required = new[] { "method", "path" },
                    properties = new
                    {
                        method = new { type = "string" },
                        path = new { type = "string" },
                        body = new { type = "object" },
                        confirm = new { type = "boolean" },
                        confirmation_token = new { type = "string" }
                    },
                    additionalProperties = false
                }));
        }

        return tools;
    }

    public IReadOnlyList<ApiOperationEntry> DiscoverOperations(string? query, string? access, int limit = 20, int offset = 0)
    {
        var list = new List<ApiOperationEntry>();
        foreach (var ep in _endpoints.Endpoints.OfType<RouteEndpoint>())
        {
            var pattern = "/" + (ep.RoutePattern.RawText ?? string.Empty).TrimStart('/');
            if (!pattern.StartsWith("/api/v1/", StringComparison.OrdinalIgnoreCase)) continue;
            if (ExcludedPrefixes.Any(p => pattern.StartsWith(p, StringComparison.OrdinalIgnoreCase))) continue;

            var methods = ep.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? [];
            foreach (var m in methods)
            {
                var isWrite = !string.Equals(m, "GET", StringComparison.OrdinalIgnoreCase) &&
                              !pattern.Contains("preview", StringComparison.OrdinalIgnoreCase);
                list.Add(new ApiOperationEntry(m.ToUpperInvariant(), pattern, ep.DisplayName, isWrite));
            }
        }

        IEnumerable<ApiOperationEntry> q = list.OrderBy(x => x.Path, StringComparer.Ordinal).ThenBy(x => x.Method, StringComparer.Ordinal);
        if (string.Equals(access, "read", StringComparison.OrdinalIgnoreCase))
            q = q.Where(x => !x.IsWrite);
        else if (string.Equals(access, "write", StringComparison.OrdinalIgnoreCase))
            q = q.Where(x => x.IsWrite);

        if (!string.IsNullOrWhiteSpace(query))
        {
            var term = query.Trim();
            q = q.Where(x =>
                x.Path.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                $"{x.Method} {x.Path}".Contains(term, StringComparison.OrdinalIgnoreCase));
        }

        return q.Skip(Math.Max(0, offset)).Take(Math.Clamp(limit, 1, 100)).ToList();
    }

    public async Task<object> ExecuteAsync(
        HttpContext httpContext,
        string actor,
        bool readOnly,
        string tool,
        Dictionary<string, JsonElement>? arguments,
        CancellationToken ct = default)
    {
        var args = arguments ?? [];
        return tool switch
        {
            ListBooksTool => await ForwardInternalAsync(httpContext, "GET", "/api/v1/books/", null, ct),
            GetSkillTool => HandleGetSkill(args),
            FindApiOperationTool => HandleFindOperation(args),
            CallApiReadTool => await HandleCallReadAsync(httpContext, args, ct),
            CallApiWriteTool => await HandleCallWriteAsync(httpContext, actor, readOnly, args, ct),
            _ => throw new ValidationDomainException($"Unknown gateway tool '{tool}'.")
        };
    }

    public async Task<AiConfigView> GetAiConfigAsync(CancellationToken ct = default)
    {
        await using var db = _factory.CreateManagementDb();
        var cfg = await db.AiProviderConfigs().AsNoTracking().FirstOrDefaultAsync(x => x.Id == 1, ct)
                  ?? new AiProviderConfig();
        return ToView(cfg);
    }

    public async Task<AiConfigView> SaveAiConfigAsync(string actor, SaveAiConfigRequest req, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(req.BaseUrl) || string.IsNullOrWhiteSpace(req.Model))
            throw new ValidationDomainException("BaseUrl and Model are required.");
        var normalizedBaseUrl = req.BaseUrl.Trim().TrimEnd('/');
        if (!Uri.TryCreate(normalizedBaseUrl, UriKind.Absolute, out var parsedUri)
            || !string.Equals(parsedUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
            || parsedUri.IsLoopback
            || IsPrivateOrMetadataHost(parsedUri.Host))
            throw new ValidationDomainException("BaseUrl must be a public https:// endpoint (loopback, private, and metadata hosts are blocked).");

        await using var db = _factory.CreateManagementDb();
        var cfg = await db.AiProviderConfigs().FirstOrDefaultAsync(x => x.Id == 1, ct);
        if (cfg is null)
        {
            cfg = new AiProviderConfig { Id = 1 };
            db.AiProviderConfigs().Add(cfg);
        }
        var oldHost = Uri.TryCreate(cfg.BaseUrl, UriKind.Absolute, out var oldUri) ? oldUri.Host : string.Empty;
        var hostChanged = !string.IsNullOrEmpty(oldHost) && !string.Equals(oldHost, parsedUri.Host, StringComparison.OrdinalIgnoreCase);

        cfg.ProviderName = string.IsNullOrWhiteSpace(req.ProviderName) ? "OpenAI-Compatible" : req.ProviderName.Trim();
        cfg.BaseUrl = normalizedBaseUrl;
        cfg.Model = req.Model.Trim();
        if (!string.IsNullOrWhiteSpace(req.ApiKey))
            cfg.ApiKey = req.ApiKey.Trim();
        else if (hostChanged)
            cfg.ApiKey = string.Empty;
        cfg.SystemPrompt = (req.SystemPrompt ?? "").Trim();
        cfg.Enabled = req.Enabled;
        cfg.UpdatedBy = actor;
        cfg.UpdatedAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        return ToView(cfg);
    }

    private static bool IsPrivateOrMetadataHost(string host)
    {
        if (string.IsNullOrWhiteSpace(host)) return true;
        if (host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".local", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".internal", StringComparison.OrdinalIgnoreCase))
            return true;
        if (System.Net.IPAddress.TryParse(host, out var ip))
        {
            if (System.Net.IPAddress.IsLoopback(ip)) return true;
            var b = ip.GetAddressBytes();
            if (b.Length == 4)
            {
                if (b[0] == 10 || b[0] == 127 || b[0] == 0) return true;
                if (b[0] == 169 && b[1] == 254) return true;
                if (b[0] == 192 && b[1] == 168) return true;
                if (b[0] == 172 && b[1] >= 16 && b[1] <= 31) return true;
            }
        }
        return false;
    }

    public async Task<AiChatResponse> ChatAsync(
        HttpContext httpContext,
        string actor,
        bool callerReadOnly,
        AiChatRequest req,
        CancellationToken ct = default)
    {
        var readOnly = callerReadOnly || req.ReadOnlyMode;
        var traces = new List<AiToolTrace>();
        var message = (req.Message ?? "").Trim();
        if (string.IsNullOrWhiteSpace(message))
            throw new ValidationDomainException("Message is required.");

        await using var db = _factory.CreateManagementDb();
        var cfg = await db.AiProviderConfigs().AsNoTracking().FirstOrDefaultAsync(x => x.Id == 1, ct);

        // If external LLM provider is configured & enabled, run real OpenAI-compatible tool-calling loop
        if (cfg is { Enabled: true } && !string.IsNullOrWhiteSpace(cfg.ApiKey) && !string.IsNullOrWhiteSpace(cfg.BaseUrl))
        {
            return await RunLlmToolLoopAsync(httpContext, actor, readOnly, cfg, req, traces, ct);
        }

        // Otherwise run deterministic local direct-tool router so the sidebar works immediately even without an external LLM key
        return await RunLocalToolRouterAsync(httpContext, actor, readOnly, req, traces, ct);
    }

    private async Task<AiChatResponse> RunLlmToolLoopAsync(
        HttpContext httpContext,
        string actor,
        bool readOnly,
        AiProviderConfig cfg,
        AiChatRequest req,
        List<AiToolTrace> traces,
        CancellationToken ct)
    {
        var visibleTools = GetVisibleTools(readOnly);
        var openAiTools = visibleTools.Select(t => new
        {
            type = "function",
            function = new
            {
                name = t.Name,
                description = t.Description,
                parameters = t.InputSchema
            }
        }).ToList();

        var defaultSys = $"You are Ledgerline ERP AI Assistant for accounting book '{req.BookSlug}'. " +
                         $"Always use tools to read real PostgreSQL ledger data; never invent figures. " +
                         $"For any write operation, call call_api_write with confirm=false first and explain what will happen so the user can approve.";
        var sysPrompt = string.IsNullOrWhiteSpace(cfg.SystemPrompt) ? defaultSys : $"{defaultSys}\n{cfg.SystemPrompt}";

        var messages = new List<object> { new { role = "system", content = sysPrompt } };
        if (req.History != null)
        {
            foreach (var h in req.History.TakeLast(12))
                messages.Add(new { role = h.Role == "assistant" ? "assistant" : "user", content = h.Content });
        }
        messages.Add(new { role = "user", content = req.Message });

        var http = _httpClientFactory?.CreateClient("GatewayLlm")
            ?? throw new InvalidOperationException("IHttpClientFactory is not registered.");
        http.Timeout = TimeSpan.FromSeconds(45);
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", cfg.ApiKey);
        var endpoint = cfg.BaseUrl.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase)
            ? cfg.BaseUrl
            : $"{cfg.BaseUrl.TrimEnd('/')}/chat/completions";

        PendingWriteConfirmation? pendingConfirm = null;

        for (var step = 0; step < 6; step++)
        {
            var payload = new
            {
                model = cfg.Model,
                messages,
                tools = openAiTools,
                tool_choice = "auto"
            };
            using var resp = await http.PostAsync(endpoint, new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json"), ct);
            var raw = await resp.Content.ReadAsStringAsync(ct);
            if (!resp.IsSuccessStatusCode)
            {
                return new AiChatResponse(
                    $"LLM provider returned HTTP {(int)resp.StatusCode}. Check your API Key / Base URL in Setup -> AI Gateway.\nDetails: {(raw.Length > 300 ? raw[..300] : raw)}",
                    "llm-error",
                    traces);
            }

            using var doc = JsonDocument.Parse(raw);
            var choice = doc.RootElement.GetProperty("choices")[0].GetProperty("message");
            var assistantText = choice.TryGetProperty("content", out var cEl) && cEl.ValueKind == JsonValueKind.String
                ? cEl.GetString() ?? ""
                : "";

            if (!choice.TryGetProperty("tool_calls", out var tcEl) || tcEl.ValueKind != JsonValueKind.Array || tcEl.GetArrayLength() == 0)
            {
                return new AiChatResponse(assistantText, $"llm:{cfg.Model}", traces, pendingConfirm);
            }

            // Append assistant tool-call turn
            messages.Add(JsonSerializer.Deserialize<JsonElement>(choice.GetRawText()));

            foreach (var tc in tcEl.EnumerateArray())
            {
                var callId = tc.GetProperty("id").GetString() ?? Guid.NewGuid().ToString("N");
                var fn = tc.GetProperty("function");
                var toolName = fn.GetProperty("name").GetString() ?? "";
                var argStr = fn.TryGetProperty("arguments", out var aEl) && aEl.ValueKind == JsonValueKind.String ? aEl.GetString() ?? "{}" : "{}";
                var argsDict = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(argStr) ?? [];

                string resultJson;
                try
                {
                    var res = await ExecuteAsync(httpContext, actor, readOnly, toolName, argsDict, ct);
                    resultJson = JsonSerializer.Serialize(res);
                    traces.Add(new AiToolTrace(toolName, BuildTraceSummary(toolName, argsDict), true));

                    // Detect confirmation_required from call_api_write
                    using var rDoc = JsonDocument.Parse(resultJson);
                    if (rDoc.RootElement.TryGetProperty("status", out var st) && st.GetString() == "confirmation_required")
                    {
                        var tok = rDoc.RootElement.GetProperty("confirmation_token").GetString() ?? "";
                        var m = argsDict.TryGetValue("method", out var mEl) ? mEl.GetString() ?? "POST" : "POST";
                        var p = argsDict.TryGetValue("path", out var pEl) ? pEl.GetString() ?? "" : "";
                        var b = argsDict.TryGetValue("body", out var bEl) ? bEl.GetRawText() : "{}";
                        pendingConfirm = new PendingWriteConfirmation(tok, m, p, b);
                    }
                }
                catch (Exception ex)
                {
                    resultJson = JsonSerializer.Serialize(new { error = ex.Message });
                    traces.Add(new AiToolTrace(toolName, ex.Message, false));
                }

                messages.Add(new { role = "tool", tool_call_id = callId, content = resultJson.Length > 12000 ? resultJson[..12000] : resultJson });
            }
        }

        return new AiChatResponse("Reached tool-calling step limit. Please refine your request.", $"llm:{cfg.Model}", traces, pendingConfirm);
    }

    private async Task<AiChatResponse> RunLocalToolRouterAsync(
        HttpContext httpContext,
        string actor,
        bool readOnly,
        AiChatRequest req,
        List<AiToolTrace> traces,
        CancellationToken ct)
    {
        var q = req.Message.Trim();
        var lower = q.ToLowerInvariant();
        var slug = string.IsNullOrWhiteSpace(req.BookSlug) ? "main_kh" : req.BookSlug.Trim();

        if (lower.Contains("trial balance") || lower.Contains("试算"))
        {
            var path = $"/api/v1/books/{slug}/gl/reports/trial-balance?from={DateTime.Today.Year}-01-01&to={DateTime.Today.Year}-12-31";
            var res = await ForwardInternalAsync(httpContext, "GET", path, null, ct);
            traces.Add(new AiToolTrace(CallApiReadTool, $"GET {path}", true));
            return new AiChatResponse($"Live Trial Balance ({slug}):\n```json\n{TruncateJson(res, 1800)}\n```", "direct-gateway", traces);
        }

        if (lower.Contains("voucher") || lower.Contains("凭证"))
        {
            var path = $"/api/v1/books/{slug}/journals/vouchers";
            var res = await ForwardInternalAsync(httpContext, "GET", path, null, ct);
            traces.Add(new AiToolTrace(CallApiReadTool, $"GET {path}", true));
            return new AiChatResponse($"Journal Vouchers ({slug}):\n```json\n{TruncateJson(res, 1800)}\n```", "direct-gateway", traces);
        }

        if (lower.Contains("posting group") || lower.Contains("过账组"))
        {
            var path = $"/api/v1/books/{slug}/setup/posting-groups/readiness";
            var res = await ForwardInternalAsync(httpContext, "GET", path, null, ct);
            traces.Add(new AiToolTrace(CallApiReadTool, $"GET {path}", true));
            return new AiChatResponse($"Posting Group Readiness ({slug}):\n```json\n{TruncateJson(res, 1800)}\n```", "direct-gateway", traces);
        }

        if (lower.Contains("book") || lower.Contains("账套"))
        {
            var res = await ForwardInternalAsync(httpContext, "GET", "/api/v1/books/", null, ct);
            traces.Add(new AiToolTrace(ListBooksTool, "GET /api/v1/books/", true));
            return new AiChatResponse($"Accessible Books:\n```json\n{TruncateJson(res, 1800)}\n```", "direct-gateway", traces);
        }

        if (lower.StartsWith("find api") || lower.Contains("api") || lower.Contains("接口"))
        {
            var term = lower.Replace("find api", "").Replace("search api", "").Replace("接口", "").Trim();
            var ops = DiscoverOperations(string.IsNullOrEmpty(term) ? null : term, null, 12, 0);
            traces.Add(new AiToolTrace(FindApiOperationTool, $"query='{term}' ({ops.Count} hits)", true));
            var lines = ops.Select(o => $"- `{o.Method} {o.Path}` ({(o.IsWrite ? "write" : "read")})");
            return new AiChatResponse($"Matching live API endpoints ({ops.Count}):\n" + string.Join("\n", lines), "direct-gateway", traces);
        }

        return new AiChatResponse(
            "Direct Gateway mode is active (no external LLM API key configured yet). Try quick queries like **Trial Balance**, **List Vouchers**, **Posting Groups**, or **Find API bank**, or configure a Gemini / OpenAI API Key in **Setup -> API Keys, Events & AI Gateway** for full natural-language chat.",
            "direct-gateway",
            traces);
    }

    private static string TruncateJson(object obj, int maxLen)
    {
        var s = JsonSerializer.Serialize(obj, new JsonSerializerOptions { WriteIndented = true });
        return s.Length > maxLen ? s[..maxLen] + "\n... (truncated)" : s;
    }

    private static string BuildTraceSummary(string tool, Dictionary<string, JsonElement> args)
    {
        if (args.TryGetValue("path", out var pEl))
        {
            var m = args.TryGetValue("method", out var mEl) ? mEl.GetString() : "GET";
            return $"{m} {pEl.GetString()}";
        }
        if (args.TryGetValue("query", out var qEl)) return $"query={qEl.GetString()}";
        if (args.TryGetValue("topic", out var tEl)) return $"topic={tEl.GetString()}";
        return tool;
    }

    private static AiConfigView ToView(AiProviderConfig cfg)
    {
        var has = !string.IsNullOrWhiteSpace(cfg.ApiKey);
        var masked = !has ? ""
            : cfg.ApiKey.Length <= 8 ? "****"
            : $"{cfg.ApiKey[..4]}...{cfg.ApiKey[^4..]}";
        return new AiConfigView(cfg.ProviderName, cfg.BaseUrl, cfg.Model, has, masked, cfg.SystemPrompt, cfg.Enabled, cfg.UpdatedBy, cfg.UpdatedAtUtc);
    }

    private static object HandleGetSkill(Dictionary<string, JsonElement> args)
    {
        if (args.TryGetValue("topic", out var topicEl) && topicEl.ValueKind == JsonValueKind.String)
        {
            var topic = topicEl.GetString()?.Trim() ?? string.Empty;
            if (!string.IsNullOrEmpty(topic))
            {
                if (!Skills.TryGetValue(topic, out var skill))
                    throw new NotFoundDomainException($"Skill '{topic}' not found.");
                return skill;
            }
        }
        return new { skills = Skills.Values.Select(s => new { s.Topic, s.Title, s.Summary }).ToList() };
    }

    private object HandleFindOperation(Dictionary<string, JsonElement> args)
    {
        var query = args.TryGetValue("query", out var qEl) && qEl.ValueKind == JsonValueKind.String ? qEl.GetString() : null;
        var access = args.TryGetValue("access", out var aEl) && aEl.ValueKind == JsonValueKind.String ? aEl.GetString() : null;
        var limit = args.TryGetValue("limit", out var lEl) && lEl.ValueKind == JsonValueKind.Number ? lEl.GetInt32() : 20;
        var offset = args.TryGetValue("offset", out var oEl) && oEl.ValueKind == JsonValueKind.Number ? oEl.GetInt32() : 0;
        var ops = DiscoverOperations(query, access, limit, offset);
        return new { count = ops.Count, operations = ops };
    }

    private async Task<object> HandleCallReadAsync(HttpContext ctx, Dictionary<string, JsonElement> args, CancellationToken ct)
    {
        var method = GetRequiredString(args, "method").ToUpperInvariant();
        var path = ValidatePath(GetRequiredString(args, "path"));
        var isSafePreview = method == "POST" && path.Contains("preview", StringComparison.OrdinalIgnoreCase);
        if (method != "GET" && !isSafePreview)
            throw new ValidationDomainException("call_api_read only allows GET or safe preview POST endpoints.");

        var body = args.TryGetValue("body", out var bEl) ? bEl.GetRawText() : null;
        return await ForwardInternalAsync(ctx, method, path, body, ct);
    }

    private async Task<object> HandleCallWriteAsync(HttpContext ctx, string actor, bool readOnly, Dictionary<string, JsonElement> args, CancellationToken ct)
    {
        if (readOnly)
            throw new PermissionDeniedDomainException("Caller is in read-only mode; call_api_write is disabled.");

        var method = GetRequiredString(args, "method").ToUpperInvariant();
        if (method is not ("POST" or "PUT" or "PATCH" or "DELETE"))
            throw new ValidationDomainException("call_api_write only supports POST, PUT, PATCH, or DELETE.");

        var path = ValidatePath(GetRequiredString(args, "path"));
        var body = args.TryGetValue("body", out var bEl) ? bEl.GetRawText() : string.Empty;
        var bodyHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(body)));
        var confirm = args.TryGetValue("confirm", out var cEl) && cEl.ValueKind == JsonValueKind.True;

        await using var db = _factory.CreateManagementDb();

        if (!confirm)
        {
            // Clean up expired confirmation tokens opportunistically
            var now = DateTime.UtcNow;
            var expired = await db.GatewayConfirmations().Where(x => x.ExpiresAtUtc < now).ToListAsync(ct);
            if (expired.Count > 0) db.GatewayConfirmations().RemoveRange(expired);

            var token = "cf_" + Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
            db.GatewayConfirmations().Add(new GatewayConfirmationToken
            {
                Token = token,
                Actor = actor,
                Method = method,
                Path = path,
                BodyHash = bodyHash,
                ExpiresAtUtc = now.AddMinutes(5),
                CreatedAtUtc = now
            });
            await db.SaveChangesAsync(ct);

            return new
            {
                status = "confirmation_required",
                confirmation_token = token,
                expires_in_seconds = 300,
                preview = new { method, path, body_bytes = body.Length }
            };
        }

        var providedToken = args.TryGetValue("confirmation_token", out var tEl) && tEl.ValueKind == JsonValueKind.String
            ? tEl.GetString()
            : null;
        if (string.IsNullOrWhiteSpace(providedToken))
            throw new ValidationDomainException("Invalid or expired confirmation_token.");

        var pending = await db.GatewayConfirmations().FirstOrDefaultAsync(x => x.Token == providedToken, ct);
        if (pending is null)
            throw new ValidationDomainException("Invalid or expired confirmation_token.");

        db.GatewayConfirmations().Remove(pending);
        await db.SaveChangesAsync(ct);

        if (pending.ExpiresAtUtc < DateTime.UtcNow)
            throw new ValidationDomainException("confirmation_token has expired.");
        if (!string.Equals(pending.Actor, actor, StringComparison.Ordinal) ||
            !string.Equals(pending.Method, method, StringComparison.Ordinal) ||
            !string.Equals(pending.Path, path, StringComparison.Ordinal) ||
            !string.Equals(pending.BodyHash, bodyHash, StringComparison.Ordinal))
            throw new ValidationDomainException("confirmation_token does not match caller, method, path, or payload.");

        return await ForwardInternalAsync(ctx, method, path, string.IsNullOrEmpty(body) ? null : body, ct);
    }

    private static string ValidatePath(string path)
    {
        var normalized = "/" + path.Trim().TrimStart('/');
        if (!normalized.StartsWith("/api/v1/", StringComparison.OrdinalIgnoreCase))
            throw new ValidationDomainException("Gateway path must start with /api/v1/.");
        if (ExcludedPrefixes.Any(p => normalized.StartsWith(p, StringComparison.OrdinalIgnoreCase)))
            throw new PermissionDeniedDomainException($"Path '{normalized}' is excluded from gateway execution.");
        return normalized;
    }

    private static string GetRequiredString(Dictionary<string, JsonElement> args, string key)
    {
        if (!args.TryGetValue(key, out var el) || el.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(el.GetString()))
            throw new ValidationDomainException($"Missing required string argument '{key}'.");
        return el.GetString()!;
    }


    public const int MaxMessageLength = 12_000;
    private static readonly Regex SecretPattern = new(
        @"(sk-[A-Za-z0-9_\-]{16,}|AIza[0-9A-Za-z\-_]{20,}|Bearer\s+[A-Za-z0-9\.\-_]{20,})",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public static string SanitizePrompt(string raw)
    {
        var trimmed = (raw ?? "").Trim();
        if (trimmed.Length > MaxMessageLength)
            throw new ValidationDomainException($"Message exceeds maximum allowed length of {MaxMessageLength} characters.");
        return trimmed;
    }

    public static string RedactSensitive(string? text)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        return SecretPattern.Replace(text, "[REDACTED]");
    }

    public async IAsyncEnumerable<AiStreamEvent> StreamChatAsync(
        HttpContext ctx,
        string actor,
        bool callerReadOnly,
        AiChatRequest req,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        var cleanMessage = SanitizePrompt(req.Message);
        yield return new AiStreamEvent(AiStreamEventType.RunStarted, Summary: $"Book {req.BookSlug}");
        yield return new AiStreamEvent(AiStreamEventType.StepStarted, Summary: "Analyzing ERP context & tools");

        var sanitizedReq = req with { Message = cleanMessage };
        var result = await ChatAsync(ctx, actor, callerReadOnly, sanitizedReq, ct);

        foreach (var trace in result.ToolTraces)
        {
            yield return new AiStreamEvent(AiStreamEventType.ToolCallStart, Tool: trace.Tool, Summary: trace.Summary);
            yield return new AiStreamEvent(AiStreamEventType.ToolCallResult, Tool: trace.Tool, Summary: trace.Summary, Ok: trace.Ok);
        }

        var safeReply = RedactSensitive(result.Reply);
        var citations = BuildCitations(req.BookSlug, result.ToolTraces);
        var actions = BuildFrontendActions(cleanMessage, req.PageRoute);

        foreach (var act in actions)
            yield return new AiStreamEvent(AiStreamEventType.FrontendAction, Action: act);

        // Stream reply in smooth token chunks for real-time rendering
        const int chunkSize = 48;
        for (var i = 0; i < safeReply.Length; i += chunkSize)
        {
            ct.ThrowIfCancellationRequested();
            var slice = safeReply.Substring(i, Math.Min(chunkSize, safeReply.Length - i));
            yield return new AiStreamEvent(AiStreamEventType.TextMessageContent, Delta: slice);
            await Task.Delay(8, ct);
        }

        sw.Stop();
        var promptTokens = Math.Max(1, cleanMessage.Length / 4);
        var completionTokens = Math.Max(1, safeReply.Length / 4);
        var estCost = Math.Round((promptTokens * 0.00000015m) + (completionTokens * 0.00000060m), 6);
        var telemetry = new AiTelemetry(promptTokens, completionTokens, promptTokens + completionTokens, sw.ElapsedMilliseconds, estCost);

        var msgId = await PersistTurnBestEffortAsync(actor, req, safeReply, result.ToolTraces, citations, telemetry, ct);
        var enriched = result with
        {
            Reply = safeReply,
            Citations = citations,
            FrontendActions = actions,
            Telemetry = telemetry,
            ThreadId = req.ThreadId,
            MessageId = msgId
        };

        yield return new AiStreamEvent(AiStreamEventType.RunFinished, FinalResponse: enriched);
    }

    public async Task<object> RejectConfirmationAsync(string actor, RejectConfirmationRequest req, CancellationToken ct = default)
    {
        await using var db = _factory.CreateManagementDb();
        var pending = await db.GatewayConfirmations().FirstOrDefaultAsync(x => x.Token == req.ConfirmationToken, ct);
        var method = pending?.Method ?? "POST";
        var path = pending?.Path ?? "";
        var bodyHash = pending?.BodyHash ?? "";
        if (pending != null)
            db.GatewayConfirmations().Remove(pending);

        db.AiToolCallLogs().Add(new AiToolCallLog
        {
            Actor = actor,
            BookSlug = "",
            ToolName = CallApiWriteTool,
            Method = method,
            Path = path,
            BodyHash = bodyHash,
            Decision = "Rejected",
            Ok = false,
            CreatedAtUtc = DateTime.UtcNow
        });
        await db.SaveChangesAsync(ct);
        return new { status = "rejected", token = req.ConfirmationToken, reason = req.RejectionReason ?? "Rejected by user" };
    }

    public async Task<object> RecordFeedbackAsync(string actor, AiFeedbackRequest req, CancellationToken ct = default)
    {
        await using var db = _factory.CreateManagementDb();
        var msg = await db.AiChatMessages().FirstOrDefaultAsync(x => x.Id == req.MessageId, ct);
        if (msg != null)
        {
            msg.FeedbackRating = req.Rating;
            msg.FeedbackNote = req.Note;
            await db.SaveChangesAsync(ct);
        }
        return new { ok = true, message_id = req.MessageId, rating = req.Rating };
    }

    public async Task<List<AiChatThread>> ListThreadsAsync(string actor, string bookSlug, CancellationToken ct = default)
    {
        await using var db = _factory.CreateManagementDb();
        return await db.AiChatThreads().AsNoTracking()
            .Where(x => x.Actor == actor && x.BookSlug == bookSlug)
            .OrderByDescending(x => x.UpdatedAtUtc)
            .Take(50)
            .ToListAsync(ct);
    }

    public async Task<AiChatThread> CreateThreadAsync(string actor, string bookSlug, string title, CancellationToken ct = default)
    {
        await using var db = _factory.CreateManagementDb();
        var th = new AiChatThread { Actor = actor, BookSlug = bookSlug, Title = string.IsNullOrWhiteSpace(title) ? "New Session" : title.Trim() };
        db.AiChatThreads().Add(th);
        await db.SaveChangesAsync(ct);
        return th;
    }

    private async Task<string> PersistTurnBestEffortAsync(
        string actor,
        AiChatRequest req,
        string safeReply,
        List<AiToolTrace> traces,
        List<AiSourceCitation> citations,
        AiTelemetry telemetry,
        CancellationToken ct)
    {
        var assistantMsgId = Guid.NewGuid().ToString("N")[..12];
        try
        {
            await using var db = _factory.CreateManagementDb();
            db.AiToolCallLogs().Add(new AiToolCallLog
            {
                Actor = actor,
                BookSlug = req.BookSlug,
                ToolName = traces.FirstOrDefault()?.Tool ?? "ai_chat",
                Method = "POST",
                Path = req.PageRoute ?? "/api/v1/gateway/ai-chat/stream",
                BodyHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(req.Message))),
                Decision = "Executed",
                Ok = true,
                LatencyMs = telemetry.LatencyMs,
                PromptTokens = telemetry.PromptTokens,
                CompletionTokens = telemetry.CompletionTokens,
                EstimatedCostUsd = telemetry.EstimatedCostUsd
            });

            if (!string.IsNullOrWhiteSpace(req.ThreadId))
            {
                db.AiChatMessages().Add(new AiChatMessage
                {
                    Id = assistantMsgId,
                    ThreadId = req.ThreadId,
                    ParentMessageId = req.ParentMessageId,
                    Role = "assistant",
                    Content = safeReply,
                    ToolTracesJson = JsonSerializer.Serialize(traces),
                    CitationsJson = JsonSerializer.Serialize(citations)
                });
            }
            await db.SaveChangesAsync(ct);
        }
        catch { /* non-fatal if management DB migration not yet applied */ }
        return assistantMsgId;
    }

    private static List<AiSourceCitation> BuildCitations(string bookSlug, List<AiToolTrace> traces)
    {
        var list = new List<AiSourceCitation>();
        foreach (var tr in traces)
        {
            var route = tr.Summary.Contains("trial-balance", StringComparison.OrdinalIgnoreCase) ? "/gl/reports"
                : tr.Summary.Contains("voucher", StringComparison.OrdinalIgnoreCase) ? "/gl/vouchers"
                : tr.Summary.Contains("bank", StringComparison.OrdinalIgnoreCase) ? "/finance/bank/ledger"
                : tr.Summary.Contains("posting-group", StringComparison.OrdinalIgnoreCase) ? "/gl/setup"
                : "/gl/entries";
            list.Add(new AiSourceCitation(tr.Tool, "ERP_QUERY", route, tr.Summary));
        }
        return list;
    }

    private static List<AiFrontendAction> BuildFrontendActions(string prompt, string? currentRoute)
    {
        var list = new List<AiFrontendAction>();
        var p = prompt.ToLowerInvariant();
        if (p.Contains("open trial balance") || p.Contains("go to reports"))
            list.Add(new AiFrontendAction("navigate_to", "/gl/reports"));
        else if (p.Contains("open vouchers") || p.Contains("go to vouchers"))
            list.Add(new AiFrontendAction("navigate_to", "/gl/vouchers"));
        else if (p.Contains("prefill") || p.Contains("draft voucher"))
            list.Add(new AiFrontendAction("prefill_form", "/gl/vouchers/new"));
        else if (p.Contains("filter"))
            list.Add(new AiFrontendAction("apply_filter", currentRoute ?? "/gl/entries"));
        return list;
    }

    private static async Task<object> ForwardInternalAsync(HttpContext ctx, string method, string path, string? jsonBody, CancellationToken ct)
    {
        var localPort = ctx.Connection.LocalPort > 0 ? ctx.Connection.LocalPort : 5187;
        var targetUri = $"http://127.0.0.1:{localPort}{path}";

        var factory = ctx.RequestServices.GetRequiredService<IHttpClientFactory>();
        var client = factory.CreateClient("GatewayInternal");
        client.Timeout = TimeSpan.FromSeconds(30);
        using var req = new HttpRequestMessage(new HttpMethod(method), targetUri);

        if (ctx.Request.Headers.TryGetValue("Authorization", out var auth) && !string.IsNullOrWhiteSpace(auth))
            req.Headers.TryAddWithoutValidation("Authorization", auth.ToString());
        if (ctx.Request.Headers.TryGetValue("X-Api-Key", out var apiKey) && !string.IsNullOrWhiteSpace(apiKey))
            req.Headers.TryAddWithoutValidation("X-Api-Key", apiKey.ToString());
        if (ctx.Request.Headers.TryGetValue("Cookie", out var cookie) && !string.IsNullOrWhiteSpace(cookie))
            req.Headers.TryAddWithoutValidation("Cookie", cookie.ToString());

        if (jsonBody != null && method is "POST" or "PUT" or "PATCH")
            req.Content = new StringContent(jsonBody, Encoding.UTF8, "application/json");

        using var resp = await client.SendAsync(req, ct);
        var raw = await resp.Content.ReadAsStringAsync(ct);
        object? parsed = null;
        if (!string.IsNullOrWhiteSpace(raw))
        {
            try { parsed = JsonSerializer.Deserialize<JsonElement>(raw); }
            catch { parsed = raw.Length > 24000 ? raw[..24000] : raw; }
        }

        return new
        {
            status_code = (int)resp.StatusCode,
            ok = resp.IsSuccessStatusCode,
            data = parsed
        };
    }
}

public static class GatewayEndpoints
{
    public static IEndpointRouteBuilder MapGatewayEndpoints(this IEndpointRouteBuilder api)
    {
        var grp = api.MapGroup("/gateway").RequireAuthorization().WithTags("AI & MCP Gateway");

        grp.MapGet("/tools", (HttpContext ctx, GatewayService svc) =>
        {
            var isReadOnly = string.Equals(ctx.User.FindFirst("read_only")?.Value, "true", StringComparison.OrdinalIgnoreCase);
            var actor = ctx.User.Identity?.Name ?? ctx.User.FindFirst("sub")?.Value ?? "user";
            return Results.Ok(new
            {
                actor,
                read_only = isReadOnly,
                tools = svc.GetVisibleTools(isReadOnly)
            });
        });

        grp.MapPost("/execute", async (GatewayExecuteRequest req, HttpContext ctx, GatewayService svc, CancellationToken ct) =>
        {
            var isReadOnly = req.ReadOnlyMode || string.Equals(ctx.User.FindFirst("read_only")?.Value, "true", StringComparison.OrdinalIgnoreCase);
            var actor = ctx.User.Identity?.Name ?? ctx.User.FindFirst("sub")?.Value ?? "user";
            var res = await svc.ExecuteAsync(ctx, actor, isReadOnly, req.Tool, req.Arguments, ct);
            return Results.Ok(res);
        });

        grp.MapGet("/ai-config", async (HttpContext ctx, GatewayService svc, CancellationToken ct) =>
        {
            var isOrgAdmin = string.Equals(ctx.User.FindFirst("org_admin")?.Value, "1", StringComparison.Ordinal);
            if (!isOrgAdmin) return Results.Forbid();
            return Results.Ok(await svc.GetAiConfigAsync(ct));
        });

        grp.MapPost("/ai-config", async (SaveAiConfigRequest req, HttpContext ctx, GatewayService svc, CancellationToken ct) =>
        {
            var isOrgAdmin = string.Equals(ctx.User.FindFirst("org_admin")?.Value, "1", StringComparison.Ordinal);
            if (!isOrgAdmin) return Results.Forbid();
            var actor = ctx.User.Identity?.Name ?? ctx.User.FindFirst("sub")?.Value ?? "user";
            return Results.Ok(await svc.SaveAiConfigAsync(actor, req, ct));
        });

        grp.MapPost("/ai-chat", async (AiChatRequest req, HttpContext ctx, GatewayService svc, CancellationToken ct) =>
        {
            var isReadOnly = string.Equals(ctx.User.FindFirst("read_only")?.Value, "true", StringComparison.OrdinalIgnoreCase);
            var actor = ctx.User.Identity?.Name ?? ctx.User.FindFirst("sub")?.Value ?? "user";
            return Results.Ok(await svc.ChatAsync(ctx, actor, isReadOnly, req, ct));
        });

        grp.MapPost("/ai-chat/stream", async (AiChatRequest req, HttpContext ctx, GatewayService svc, CancellationToken ct) =>
        {
            var isReadOnly = string.Equals(ctx.User.FindFirst("read_only")?.Value, "true", StringComparison.OrdinalIgnoreCase);
            var actor = ctx.User.Identity?.Name ?? ctx.User.FindFirst("sub")?.Value ?? "user";
            ctx.Response.Headers.ContentType = "text/event-stream";
            ctx.Response.Headers.CacheControl = "no-cache";
            await foreach (var ev in svc.StreamChatAsync(ctx, actor, isReadOnly, req, ct))
            {
                var line = $"event: {ev.Type}\ndata: {JsonSerializer.Serialize(ev)}\n\n";
                await ctx.Response.WriteAsync(line, ct);
                await ctx.Response.Body.FlushAsync(ct);
            }
        });

        grp.MapPost("/ai-chat/reject-confirmation", async (RejectConfirmationRequest req, HttpContext ctx, GatewayService svc, CancellationToken ct) =>
        {
            var actor = ctx.User.Identity?.Name ?? ctx.User.FindFirst("sub")?.Value ?? "user";
            return Results.Ok(await svc.RejectConfirmationAsync(actor, req, ct));
        });

        grp.MapPost("/ai-chat/feedback", async (AiFeedbackRequest req, HttpContext ctx, GatewayService svc, CancellationToken ct) =>
        {
            var actor = ctx.User.Identity?.Name ?? ctx.User.FindFirst("sub")?.Value ?? "user";
            return Results.Ok(await svc.RecordFeedbackAsync(actor, req, ct));
        });

        grp.MapPost("/mcp", async (McpJsonRpcRequest rpc, HttpContext ctx, GatewayService svc, CancellationToken ct) =>
        {
            var isReadOnly = string.Equals(ctx.User.FindFirst("read_only")?.Value, "true", StringComparison.OrdinalIgnoreCase);
            var actor = ctx.User.Identity?.Name ?? ctx.User.FindFirst("sub")?.Value ?? "user";

            if (rpc.Method == "notifications/initialized" || rpc.Method == "notifications/cancelled")
                return Results.Accepted();

            if (rpc.Method == "ping")
                return Results.Ok(new { jsonrpc = "2.0", id = rpc.Id, result = new { } });

            if (rpc.Method == "initialize")
            {
                return Results.Ok(new
                {
                    jsonrpc = "2.0",
                    id = rpc.Id,
                    result = new
                    {
                        protocolVersion = "2024-11-05",
                        serverInfo = new { name = "ledgerline-mcp", version = "1.1.0" },
                        capabilities = new
                        {
                            tools = new { listChanged = false },
                            prompts = new { listChanged = false },
                            resources = new { listChanged = false }
                        }
                    }
                });
            }

            if (rpc.Method == "tools/list")
            {
                return Results.Ok(new
                {
                    jsonrpc = "2.0",
                    id = rpc.Id,
                    result = new { tools = svc.GetVisibleTools(isReadOnly) }
                });
            }

            if (rpc.Method == "resources/list")
            {
                return Results.Ok(new
                {
                    jsonrpc = "2.0",
                    id = rpc.Id,
                    result = new { resources = Array.Empty<object>() }
                });
            }

            if (rpc.Method == "prompts/list")
            {
                return Results.Ok(new
                {
                    jsonrpc = "2.0",
                    id = rpc.Id,
                    result = new
                    {
                        prompts = svc.ListSkills().Select(s => new { name = s.Topic, description = s.Summary }).ToList()
                    }
                });
            }

            if (rpc.Method == "tools/call")
            {
                var p = rpc.Params ?? [];
                var toolName = p.TryGetValue("name", out var nEl) && nEl.ValueKind == JsonValueKind.String ? nEl.GetString() ?? "" : "";
                Dictionary<string, JsonElement>? toolArgs = null;
                if (p.TryGetValue("arguments", out var aEl) && aEl.ValueKind == JsonValueKind.Object)
                    toolArgs = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(aEl.GetRawText());

                try
                {
                    var data = await svc.ExecuteAsync(ctx, actor, isReadOnly, toolName, toolArgs, ct);
                    var textPayload = JsonSerializer.Serialize(data);
                    return Results.Ok(new
                    {
                        jsonrpc = "2.0",
                        id = rpc.Id,
                        result = new
                        {
                            isError = false,
                            content = new[] { new { type = "text", text = textPayload } },
                            structuredContent = data
                        }
                    });
                }
                catch (DomainException ex)
                {
                    return Results.Ok(new
                    {
                        jsonrpc = "2.0",
                        id = rpc.Id,
                        result = new
                        {
                            isError = true,
                            status = ex.StatusCode,
                            content = new[] { new { type = "text", text = ex.Message } },
                            message = ex.Message
                        }
                    });
                }
            }

            return Results.Ok(new
            {
                jsonrpc = "2.0",
                id = rpc.Id,
                error = new { code = -32601, message = $"Method '{rpc.Method}' not found." }
            });
        });

        return api;
    }
}
