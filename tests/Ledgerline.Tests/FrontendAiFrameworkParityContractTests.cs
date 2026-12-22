using System.Text.RegularExpressions;
using Xunit;
using Xunit.Abstractions;

namespace Ledgerline.Tests;

/// <summary>
/// Strict Red-Light Contract &amp; TDD Tests benchmarking Ledgerline's MudBlazor + .NET 10 AI assistant
/// against mature 2025-2026 frontend AI frameworks:
///   - CopilotKit &amp; AG-UI 1.0 protocol (typed streaming events, shared context, HITL interrupt/edit/resume, client actions)
///   - Vercel AI SDK v6 UI (streamText/useChat incremental streaming, abort/stop, reload/retry, needsApproval)
///   - assistant-ui (thread branching/edit-and-fork, attachment adapter, feedback adapter, history export/import)
///   - Ant Design X &amp; Dynamics 365 Business Central Copilot (ThoughtChain, Conversations manager, Sources citations, Suggestion/slash menu)
///
/// One [Fact] per missing capability so each item can be implemented, tracked, or triaged independently.
/// Every missing-capability [Fact] MUST fail red until genuinely implemented in src/Ledgerline.Web/ and/or src/Ledgerline.Modules/.
/// </summary>
public sealed class FrontendAiFrameworkParityContractTests
{
    private readonly ITestOutputHelper _output;

    public FrontendAiFrameworkParityContractTests(ITestOutputHelper output) => _output = output;

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Ledgerline.slnx")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new InvalidOperationException("Could not locate Ledgerline.slnx from test base directory.");
    }

    private static string WebRoot => Path.Combine(FindRepoRoot(), "src", "Ledgerline.Web");
    private static string ModulesRoot => Path.Combine(FindRepoRoot(), "src", "Ledgerline.Modules");

    private static string ReadWebFile(params string[] relParts) =>
        File.ReadAllText(Path.Combine([WebRoot, .. relParts]));

    private static string ReadModuleFile(params string[] relParts) =>
        File.ReadAllText(Path.Combine([ModulesRoot, .. relParts]));

    private static IEnumerable<(string RelPath, string Text)> ReadAiRelatedFiles()
    {
        var webDirs = new[]
        {
            Path.Combine(WebRoot, "Shared"),
            Path.Combine(WebRoot, "Shell"),
            Path.Combine(WebRoot, "Features", "Foundation"),
            Path.Combine(WebRoot, "wwwroot"),
        };

        foreach (var dir in webDirs.Where(Directory.Exists))
        {
            foreach (var file in Directory.EnumerateFiles(dir, "*.*", SearchOption.AllDirectories)
                         .Where(p => p.EndsWith(".razor", StringComparison.OrdinalIgnoreCase)
                                     || p.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)
                                     || p.EndsWith(".js", StringComparison.OrdinalIgnoreCase))
                         .OrderBy(p => p, StringComparer.Ordinal))
            {
                yield return ("Web/" + Path.GetRelativePath(WebRoot, file), File.ReadAllText(file));
            }
        }

        var gatewayDir = Path.Combine(ModulesRoot, "Gateway");
        if (Directory.Exists(gatewayDir))
        {
            foreach (var file in Directory.EnumerateFiles(gatewayDir, "*.cs", SearchOption.AllDirectories)
                         .OrderBy(p => p, StringComparer.Ordinal))
            {
                yield return ("Modules/" + Path.GetRelativePath(ModulesRoot, file), File.ReadAllText(file));
            }
        }
    }

    private static string ReadDrawer() => ReadWebFile("Shared", "AiAssistantDrawer.razor");
    private static string ReadGatewayOps() => ReadModuleFile("Gateway", "GatewayOps.cs");

    private static bool MatchesAny(string text, params string[] patterns) =>
        patterns.Any(p => Regex.IsMatch(text, p, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant));

    private static string ExtractRecordDefinition(string text, string recordName)
    {
        var match = Regex.Match(
            text,
            $@"record\s+{Regex.Escape(recordName)}\s*\([^;]*\)",
            RegexOptions.Singleline | RegexOptions.CultureInvariant);
        return match.Success ? match.Value : string.Empty;
    }

    // ════════════════════════════════════════════════════════════════════════
    // BASELINE REGRESSION GUARD (Already Implemented)
    // ════════════════════════════════════════════════════════════════════════

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "FrontendAiBenchmark")]
    [Trait("Tier", "Existing")]
    [Trait("Area", "Baseline")]
    public void Existing_GatewayFiveToolAndTwoPhaseConfirm_ShouldRemainPresent()
    {
        var gateway = ReadGatewayOps();
        var drawer = ReadDrawer();

        Assert.True(
            gateway.Contains("list_books", StringComparison.Ordinal)
            && gateway.Contains("get_skill", StringComparison.Ordinal)
            && gateway.Contains("find_api_operation", StringComparison.Ordinal)
            && gateway.Contains("call_api_read", StringComparison.Ordinal)
            && gateway.Contains("call_api_write", StringComparison.Ordinal),
            "Existing 5-tool gateway definitions must remain present in GatewayOps.cs.");

        Assert.True(
            gateway.Contains("gw_confirmation_token", StringComparison.Ordinal)
            && gateway.Contains("MapPost(\"/ai-chat\"", StringComparison.Ordinal)
            && gateway.Contains("MapPost(\"/mcp\"", StringComparison.Ordinal),
            "Existing PostgreSQL confirmation tokens, /ai-chat, and /mcp endpoints must remain intact.");

        Assert.True(
            drawer.Contains("ApprovePendingWriteAsync", StringComparison.Ordinal)
            && drawer.Contains("QuickPrompts", StringComparison.Ordinal),
            "Existing AiAssistantDrawer.razor approval execution and quick prompt chips must remain intact.");

        _output.WriteLine("Verified existing 5-tool gateway, 2-phase PG confirmation, MCP JSON-RPC endpoint, and AiAssistantDrawer baseline.");
    }

    // ════════════════════════════════════════════════════════════════════════
    // TIER 1 — MUST-HAVE ERP COPILOT CORE
    // ════════════════════════════════════════════════════════════════════════

    // ── Streaming & Lifecycle ───────────────────────────────────────────────

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "FrontendAiBenchmark")]
    [Trait("Tier", "Tier1")]
    [Trait("Area", "Streaming")]
    public void Tier1_Streaming_ShouldExposeSseOrAgUiStreamingChatEndpoint()
    {
        var gateway = ReadGatewayOps();
        var hasStreaming = MatchesAny(
            gateway,
            @"text/event-stream",
            @"IAsyncEnumerable<",
            @"StreamChatAsync",
            @"MapPost\s*\(\s*""/ai-chat/stream""",
            @"""stream""\s*=\s*true",
            @"stream\s*=\s*true");

        Assert.True(
            hasStreaming,
            "[Benchmark: AG-UI 1.0 SSE event stream / Vercel AI SDK v6 streamText] " +
            "GatewayOps.cs only exposes synchronous request/response POST /api/v1/gateway/ai-chat. " +
            "Expected an SSE streaming endpoint (e.g. POST /api/v1/gateway/ai-chat/stream returning text/event-stream) " +
            "or an IAsyncEnumerable<T> StreamChatAsync method that forwards incremental LLM deltas.");
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "FrontendAiBenchmark")]
    [Trait("Tier", "Tier1")]
    [Trait("Area", "Streaming")]
    public void Tier1_Streaming_DrawerShouldStreamIncrementalTokensInsteadOfBlockingPost()
    {
        var drawer = ReadDrawer();
        var hasClientStreaming = MatchesAny(
            drawer,
            @"await\s+foreach",
            @"StreamChatAsync",
            @"IAsyncEnumerable",
            @"EventSource",
            @"ReadAsStreamAsync",
            @"HubConnection",
            @"StreamReader");

        Assert.True(
            hasClientStreaming,
            "[Benchmark: Vercel AI SDK useChat / CopilotKit HttpAgent] " +
            "AiAssistantDrawer.razor awaits a single blocking GatewaySvc.ChatAsync(...) call before rendering any text. " +
            "Expected incremental token streaming via await foreach / StreamChatAsync / SSE EventSource / SignalR HubConnection.");
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "FrontendAiBenchmark")]
    [Trait("Tier", "Tier1")]
    [Trait("Area", "Streaming")]
    public void Tier1_Streaming_ShouldEmitTypedToolProgressAndLifecycleEvents()
    {
        var gateway = ReadGatewayOps();
        var hasTypedEvents = MatchesAny(
            gateway,
            @"RunStartedEvent|ToolCallStartEvent|ToolCallResultEvent|TextMessageContentEvent|StepStartedEvent",
            @"enum\s+AiStreamEventType|record\s+AiStreamEvent|record\s+AiLifecycleEvent",
            @"ThoughtStep|ReasoningStep|ProgressEvent");

        Assert.True(
            hasTypedEvents,
            "[Benchmark: AG-UI 1.0 typed events / Ant Design X ThoughtChain] " +
            "GatewayOps.cs only returns final AiToolTrace(Tool, Summary, Ok) after the entire loop completes. " +
            "Expected typed lifecycle/progress events (RunStarted, TextMessageContent, ToolCallStart, ToolCallResult, Step/Reasoning) emitted in real time.");
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "FrontendAiBenchmark")]
    [Trait("Tier", "Tier1")]
    [Trait("Area", "Streaming")]
    public void Tier1_Streaming_DrawerShouldSupportAbortCancelActiveRun()
    {
        var drawer = ReadDrawer();
        var hasAbort = MatchesAny(
            drawer,
            @"CancellationTokenSource",
            @"AbortAsync|CancelRunAsync|StopGenerationAsync|StopAsync",
            @"_cts\s*\.?\s*Cancel\s*\(");

        Assert.True(
            hasAbort,
            "[Benchmark: Vercel AI SDK useChat stop() / assistant-ui cancelRun] " +
            "AiAssistantDrawer.razor has no CancellationTokenSource or Stop/Cancel button to abort an in-flight LLM run. " +
            "Expected a CancellationTokenSource passed into chat/stream calls and a visible Stop button while _busy is true.");
    }

    // ── App Context Awareness ───────────────────────────────────────────────

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "FrontendAiBenchmark")]
    [Trait("Tier", "Tier1")]
    [Trait("Area", "ContextAwareness")]
    public void Tier1_ContextAwareness_ChatRequestShouldAcceptPageRouteAndActiveEntityContext()
    {
        var reqDef = ExtractRecordDefinition(ReadGatewayOps(), "AiChatRequest");
        var hasRouteAndEntity = MatchesAny(reqDef, @"PageRoute|CurrentPath|ActiveRoute|Route")
                                && MatchesAny(reqDef, @"EntityId|RecordSystemId|VoucherId|ActiveEntity");

        Assert.True(
            hasRouteAndEntity,
            "[Benchmark: CopilotKit useCopilotReadable / Dynamics 365 BC Copilot context] " +
            $"AiChatRequest currently lacks active page route and entity context: '{reqDef}'. " +
            "Expected fields such as PageRoute/CurrentPath and ActiveEntity/RecordSystemId/EntityId so the model knows what record the user is viewing.");
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "FrontendAiBenchmark")]
    [Trait("Tier", "Tier1")]
    [Trait("Area", "ContextAwareness")]
    public void Tier1_ContextAwareness_DrawerShouldPassCurrentRouteAndEntityContextToGateway()
    {
        var drawer = ReadDrawer();
        var passesContext = MatchesAny(
            drawer,
            @"PageContext|UiContext|AiPageContext|ActiveEntityContext",
            @"CurrentPath\s*[:=]|PageRoute\s*[:=]|ToBaseRelativePath\s*\(");

        Assert.True(
            passesContext,
            "[Benchmark: CopilotKit useCopilotReadable] " +
            "AiAssistantDrawer.razor only passes Session.Caller.BookSlug in AiChatRequest and does not pass the active route/page or open document ID. " +
            "Expected Nav.ToBaseRelativePath(Nav.Uri) / cascading page context forwarded to GatewaySvc.");
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "FrontendAiBenchmark")]
    [Trait("Tier", "Tier1")]
    [Trait("Area", "ContextAwareness")]
    public void Tier1_ContextAwareness_ShouldIncludeSelectedRowsFiltersAndActivePeriodInContext()
    {
        var combined = ReadDrawer() + "\n" + ExtractRecordDefinition(ReadGatewayOps(), "AiChatRequest");
        var hasRichContext = MatchesAny(
            combined,
            @"SelectedRow|SelectedIds|ActiveFilter|TableFilters|FiscalPeriod|AccountingPeriod|ActivePeriod");

        Assert.True(
            hasRichContext,
            "[Benchmark: CopilotKit shared state / Enterprise ERP Copilot context] " +
            "Neither AiChatRequest nor AiAssistantDrawer.razor captures selected grid rows, active table filters, or active fiscal period. " +
            "Expected structured context fields for SelectedIds/SelectedRows, ActiveFilters, and FiscalPeriod.");
    }

    // ── Human-in-the-Loop (HITL) Approval Cards ─────────────────────────────

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "FrontendAiBenchmark")]
    [Trait("Tier", "Tier1")]
    [Trait("Area", "HitlApproval")]
    public void Tier1_HitlApproval_ShouldSupportRejectAndSendDecisionBackToAgent()
    {
        var drawer = ReadDrawer();
        var gateway = ReadGatewayOps();
        var hasRejectCallback = MatchesAny(
            drawer,
            @"RejectPendingWriteAsync|DeclinePendingWriteAsync|OnReject|RejectReason")
            && MatchesAny(
                gateway,
                @"RejectConfirmation|RejectionReason|approval_decision|Decision");

        Assert.True(
            hasRejectCallback,
            "[Benchmark: AG-UI 1.0 HITL interrupt resume / Vercel AI SDK v6 needsApproval] " +
            "Clicking Cancel in AiAssistantDrawer.razor only sets _pendingConfirm = null locally without notifying the backend or recording the rejection. " +
            "Expected a RejectPendingWriteAsync flow with optional reason that revokes the confirmation token and feeds the decision back to the agent.");
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "FrontendAiBenchmark")]
    [Trait("Tier", "Tier1")]
    [Trait("Area", "HitlApproval")]
    public void Tier1_HitlApproval_ShouldSupportInlinePayloadEditingBeforeApproval()
    {
        var drawer = ReadDrawer();
        var hasEditablePayload = MatchesAny(
            drawer,
            @"_editingConfirm|EditableBody|_editedBodyJson|EditPayload|ModifyAndApprove|MudTextField[^>]*BodyJson|textarea[^>]*BodyJson");

        Assert.True(
            hasEditablePayload,
            "[Benchmark: AG-UI 1.0 HITL approve/edit/reject / CopilotKit renderAndWaitForResponse] " +
            "AiAssistantDrawer.razor renders pc.BodyJson inside a read-only <pre> block. " +
            "Expected an Edit/Modify mode allowing accountants to adjust draft payload fields before requesting a refreshed confirmation token and executing.");
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "FrontendAiBenchmark")]
    [Trait("Tier", "Tier1")]
    [Trait("Area", "HitlApproval")]
    public void Tier1_HitlApproval_ShouldRenderStructuredAccountingPreviewCardInsteadOfRawJson()
    {
        var drawer = ReadDrawer();
        var hasStructuredPreview = MatchesAny(
            drawer,
            @"ApprovalPreviewCard|WritePreviewCard|Debit|Credit|PostingImpact|JournalPreview|SummaryLines|PreviewRows");

        Assert.True(
            hasStructuredPreview,
            "[Benchmark: Enterprise ERP HITL Card / Business Central Copilot review dialog] " +
            "AiAssistantDrawer.razor displays write confirmations as raw HTTP method/path + raw JSON <pre>. " +
            "Expected a structured preview card showing human-readable accounting fields (e.g., voucher lines, Debit/Credit totals, entity, or posting impact).");
    }

    // ── Enterprise Auditability & Security ──────────────────────────────────

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "FrontendAiBenchmark")]
    [Trait("Tier", "Tier1")]
    [Trait("Area", "AuditSecurity")]
    public void Tier1_AuditSecurity_ShouldPersistAiToolCallAuditLogTable()
    {
        var gateway = ReadGatewayOps();
        var hasAuditTable = MatchesAny(
            gateway,
            @"ToTable\s*\(\s*""gw_ai_audit|ToTable\s*\(\s*""gw_tool_call_log|ToTable\s*\(\s*""ai_tool_call_log|ToTable\s*\(\s*""ai_audit_log",
            @"class\s+AiToolCallLog|class\s+AiAuditLog|class\s+GatewayAuditLog");

        Assert.True(
            hasAuditTable,
            "[Benchmark: Enterprise Copilot observability / OWASP LLM audit trail] " +
            "GatewayOps.cs has no persisted PostgreSQL audit table for AI tool calls (actor, tool name, method, path, body hash, status, timestamp). " +
            "Expected an EF Core entity (e.g., AiToolCallLog mapped to gw_ai_audit_log) written on every tool execution and confirmation decision.");
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "FrontendAiBenchmark")]
    [Trait("Tier", "Tier1")]
    [Trait("Area", "AuditSecurity")]
    public void Tier1_AuditSecurity_ShouldRecordTokenLatencyAndCostTelemetry()
    {
        var gateway = ReadGatewayOps();
        var hasTelemetry = MatchesAny(
            gateway,
            @"PromptTokens|CompletionTokens|TotalTokens|InputTokens|OutputTokens",
            @"EstimatedCost|CostUsd|LatencyMs|ElapsedMs|Stopwatch");

        Assert.True(
            hasTelemetry,
            "[Benchmark: Langfuse/Helicone/Agent 365 observability for GenUI] " +
            "GatewayOps.cs discards LLM usage/token metadata and does not measure tool/LLM latency or estimated cost. " +
            "Expected parsing OpenAI-compatible usage (prompt_tokens/completion_tokens), Stopwatch latency tracking, and cost/usage telemetry.");
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "FrontendAiBenchmark")]
    [Trait("Tier", "Tier1")]
    [Trait("Area", "AuditSecurity")]
    public void Tier1_AuditSecurity_DrawerShouldExposeReadOnlyAuditModeToggle()
    {
        var drawer = ReadDrawer();
        var hasToggle = MatchesAny(
            drawer,
            @"<MudSwitch[^>]*ReadOnly|<MudCheckBox[^>]*ReadOnly|ToggleReadOnly|_auditMode|_readOnlyMode|Audit Mode");

        Assert.True(
            hasToggle,
            "[Benchmark: Enterprise ERP Audit Mode / RBAC least-privilege toggle] " +
            "AiAssistantDrawer.razor only passes immutable Session.Caller.ReadOnly with no user-facing Read-Only / Audit Mode toggle. " +
            "Expected a visible MudSwitch/toggle allowing any user to temporarily restrict the assistant to read-only inspection.");
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "FrontendAiBenchmark")]
    [Trait("Tier", "Tier1")]
    [Trait("Area", "AuditSecurity")]
    public void Tier1_AuditSecurity_ShouldEnforceInputAndOutputGuardrails()
    {
        var gateway = ReadGatewayOps();
        var hasGuardrails = MatchesAny(
            gateway,
            @"Guardrail|SanitizePrompt|PromptInjection|RedactSensitive|RedactPii|BlockedPatterns|MaxMessageLength|OutputFilter");

        Assert.True(
            hasGuardrails,
            "[Benchmark: OWASP LLM01 Prompt Injection & Output Guardrails] " +
            "GatewayOps.cs forwards user messages and raw tool payloads straight to the LLM without max-length guardrails, injection screening, or sensitive-field redaction. " +
            "Expected explicit input/output guardrail checks (e.g., MaxMessageLength, secret/API-key/PII redaction).");
    }

    // ── Persistent Multi-Session History ────────────────────────────────────

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "FrontendAiBenchmark")]
    [Trait("Tier", "Tier1")]
    [Trait("Area", "SessionHistory")]
    public void Tier1_SessionHistory_ShouldPersistChatThreadsAndMessagesInDatabase()
    {
        var gateway = ReadGatewayOps();
        var hasThreadTables = MatchesAny(
            gateway,
            @"ToTable\s*\(\s*""gw_ai_session|ToTable\s*\(\s*""gw_ai_thread|ToTable\s*\(\s*""gw_ai_conversation|ToTable\s*\(\s*""ai_chat_thread")
            && MatchesAny(
                gateway,
                @"ToTable\s*\(\s*""gw_ai_message|ToTable\s*\(\s*""ai_chat_message");

        Assert.True(
            hasThreadTables,
            "[Benchmark: assistant-ui thread persistence / Ant Design X Conversations] " +
            "Chat history only lives in the in-memory List<ChatBubble> inside AiAssistantDrawer.razor and is lost on refresh or drawer unmount. " +
            "Expected PostgreSQL-backed conversation/thread and message tables in GatewayManagementDbConfig (or book DB).");
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "FrontendAiBenchmark")]
    [Trait("Tier", "Tier1")]
    [Trait("Area", "SessionHistory")]
    public void Tier1_SessionHistory_DrawerShouldSupportMultiSessionSwitchRenameSearchDelete()
    {
        var drawer = ReadDrawer();
        var hasSessionControls = MatchesAny(drawer, @"NewChat|NewSession|NewThread|CreateSession")
                                 && MatchesAny(drawer, @"RenameSession|RenameThread|DeleteSession|DeleteThread")
                                 && MatchesAny(drawer, @"_sessions|_threads|SearchSessions|SessionList");

        Assert.True(
            hasSessionControls,
            "[Benchmark: Ant Design X Conversations / assistant-ui thread list] " +
            "AiAssistantDrawer.razor supports only a single ephemeral conversation with no New/Switch/Rename/Search/Delete session controls. " +
            "Expected multi-session management UI backed by persisted thread endpoints.");
    }

    // ── Multimodal Input ────────────────────────────────────────────────────

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "FrontendAiBenchmark")]
    [Trait("Tier", "Tier1")]
    [Trait("Area", "Multimodal")]
    public void Tier1_Multimodal_DrawerShouldSupportFileUploadInChat()
    {
        var drawer = ReadDrawer();
        var hasUpload = MatchesAny(
            drawer,
            @"<InputFile",
            @"<MudFileUpload",
            @"AttachFile|UploadReceipt|UploadInvoice|OnFileSelected");

        Assert.True(
            hasUpload,
            "[Benchmark: assistant-ui Attachments adapter / Ant Design X Attachments / BC Payables Agent] " +
            "AiAssistantDrawer.razor only accepts plain text input with no file upload control. " +
            "Expected <InputFile> or <MudFileUpload> inside the composer for uploading receipt/invoice images, PDFs, or CSVs.");
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "FrontendAiBenchmark")]
    [Trait("Tier", "Tier1")]
    [Trait("Area", "Multimodal")]
    public void Tier1_Multimodal_GatewayShouldAcceptAttachmentsForDocumentExtraction()
    {
        var reqDef = ExtractRecordDefinition(ReadGatewayOps(), "AiChatRequest");
        var hasAttachments = MatchesAny(
            reqDef,
            @"Attachments|Files|ImageBase64|DocumentId|MediaItems|ContentParts");

        Assert.True(
            hasAttachments,
            "[Benchmark: OpenAI/Gemini multimodal content parts / ERP receipt OCR extraction] " +
            $"AiChatRequest has no attachment or document field: '{reqDef}'. " +
            "Expected an Attachments collection (filename, mimeType, base64/storage key) for vision/PDF/CSV extraction and voucher drafting.");
    }

    // ════════════════════════════════════════════════════════════════════════
    // TIER 2 — GENERATIVE UI, CO-NAVIGATION, LIFECYCLE & CITATIONS
    // ════════════════════════════════════════════════════════════════════════

    // ── Generative UI / Rich Interactive Cards ──────────────────────────────

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "FrontendAiBenchmark")]
    [Trait("Tier", "Tier2")]
    [Trait("Area", "GenerativeUi")]
    public void Tier2_GenerativeUi_ShouldRenderInteractiveDataTableCardsInsideChat()
    {
        var drawer = ReadDrawer();
        var hasTableCard = MatchesAny(
            drawer,
            @"<MudTable|<MudSimpleTable|<MudDataGrid|<table\b|AiDataTableCard|DataTableCard");

        Assert.True(
            hasTableCard,
            "[Benchmark: Vercel AI SDK tool-UI / CopilotKit Open Generative UI / Google A2UI] " +
            "Direct Gateway and LLM responses return raw JSON/text inside chat bubbles instead of interactive table cards. " +
            "Expected a structured data-table card component (<MudTable>/<MudSimpleTable>/AiDataTableCard) for tabular ledger results.");
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "FrontendAiBenchmark")]
    [Trait("Tier", "Tier2")]
    [Trait("Area", "GenerativeUi")]
    public void Tier2_GenerativeUi_ShouldRenderEntityDeepLinkCardsForVouchersAndDocuments()
    {
        var drawer = ReadDrawer();
        var hasDeepLinkCard = MatchesAny(
            drawer,
            @"EntityLinkCard|VoucherCard|DocumentCard|AiEntityCard|/gl/vouchers/|/sales/|/purchases/");

        Assert.True(
            hasDeepLinkCard,
            "[Benchmark: CopilotKit generative UI cards / Dynamics 365 BC linked record cards] " +
            "AiAssistantDrawer.razor only links to /setup/gateway/ai and does not render clickable entity deep-link cards for vouchers, invoices, or accounts. " +
            "Expected structured EntityCard/VoucherCard components linking straight to the ERP document route.");
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "FrontendAiBenchmark")]
    [Trait("Tier", "Tier2")]
    [Trait("Area", "GenerativeUi")]
    public void Tier2_GenerativeUi_ShouldRenderKpiAndReconciliationSummaryCards()
    {
        var drawer = ReadDrawer();
        var hasKpiCard = MatchesAny(
            drawer,
            @"KpiCard|AiKpiCard|ReconciliationCard|VarianceCard|MetricCard|SummaryMetric");

        Assert.True(
            hasKpiCard,
            "[Benchmark: Ant Design X XCard / Thesys C1 generative financial cards] " +
            "AiAssistantDrawer.razor lacks structured KPI/reconciliation summary cards (e.g., Debit vs Credit parity, unmatched bank lines, cash balance). " +
            "Expected dedicated KPI or reconciliation card rendering for structured tool payloads.");
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "FrontendAiBenchmark")]
    [Trait("Tier", "Tier2")]
    [Trait("Area", "GenerativeUi")]
    public void Tier2_GenerativeUi_ShouldRenderInlineChartsForFinancialQueries()
    {
        var drawer = ReadDrawer();
        var hasChart = MatchesAny(
            drawer,
            @"<MudChart|AiChartCard|ChartCard|<svg\b|ECharts|VegaLite|Mermaid");

        Assert.True(
            hasChart,
            "[Benchmark: CopilotKit charts / Ant Design X Mermaid / Thesys Vega-Lite] " +
            "AiAssistantDrawer.razor has no chart rendering capability for trend, aging, or variance responses. " +
            "Expected <MudChart> or a structured SVG/chart card component rendered from chart-typed tool payloads.");
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "FrontendAiBenchmark")]
    [Trait("Tier", "Tier2")]
    [Trait("Area", "GenerativeUi")]
    public void Tier2_GenerativeUi_ShouldRenderClickableSourceCitationsAndChips()
    {
        var gateway = ReadGatewayOps();
        var drawer = ReadDrawer();
        var hasCitations = MatchesAny(gateway, @"Citation|SourceRef|AiSource")
                           && MatchesAny(drawer, @"Citation|SourceChip|Sources|ReferenceChip");

        Assert.True(
            hasCitations,
            "[Benchmark: Ant Design X Sources / Business Central Copilot inline citations] " +
            "Neither GatewayOps.cs nor AiAssistantDrawer.razor attaches clickable source citation chips pointing to ledger entries, vouchers, or reports. " +
            "Expected structured Citation/SourceRef metadata returned in AiChatResponse and rendered as clickable chips.");
    }

    // ── Safe Frontend Actions / Co-Navigation ───────────────────────────────

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "FrontendAiBenchmark")]
    [Trait("Tier", "Tier2")]
    [Trait("Area", "FrontendActions")]
    public void Tier2_FrontendActions_ShouldSupportAgentTriggeredNavigation()
    {
        var gateway = ReadGatewayOps();
        var drawer = ReadDrawer();
        var hasNavAction = MatchesAny(gateway, @"navigate_to|FrontendAction|ClientAction|UiAction")
                           && MatchesAny(drawer, @"Nav\.NavigateTo\s*\(");

        Assert.True(
            hasNavAction,
            "[Benchmark: CopilotKit useCopilotAction / AG-UI client-side tools] " +
            "GatewayOps.cs only executes backend HTTP tools and cannot emit a safe frontend navigation action. " +
            "Expected a FrontendAction/navigate_to payload handled safely by AiAssistantDrawer.razor via Nav.NavigateTo(...).");
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "FrontendAiBenchmark")]
    [Trait("Tier", "Tier2")]
    [Trait("Area", "FrontendActions")]
    public void Tier2_FrontendActions_ShouldSupportPreFillingDraftFormsAndApplyingFilters()
    {
        var gateway = ReadGatewayOps();
        var drawer = ReadDrawer();
        var hasFormOrFilterAction = MatchesAny(
            gateway + "\n" + drawer,
            @"prefill_form|PrefillDraft|apply_filter|ApplyTableFilter|open_dialog|OpenDialogAction");

        Assert.True(
            hasFormOrFilterAction,
            "[Benchmark: CopilotKit client-side actions / Co-navigation in ERP forms] " +
            "The AI assistant cannot pre-fill a draft voucher form, apply table filters, or open a dialog on the active page. " +
            "Expected registered safe frontend action handlers (e.g., prefill_form, apply_filter, open_dialog).");
    }

    // ── Retry / Regenerate ──────────────────────────────────────────────────

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "FrontendAiBenchmark")]
    [Trait("Tier", "Tier2")]
    [Trait("Area", "Streaming")]
    public void Tier2_Streaming_DrawerShouldSupportRetryRegenerateLastResponse()
    {
        var drawer = ReadDrawer();
        var hasRetry = MatchesAny(
            drawer,
            @"RegenerateAsync|RetryAsync|ReloadAsync|Icons\.Material\.Outlined\.Refresh|Icons\.Material\.Outlined\.Replay");

        Assert.True(
            hasRetry,
            "[Benchmark: Vercel AI SDK useChat reload() / assistant-ui onReload] " +
            "AiAssistantDrawer.razor offers no Retry/Regenerate button on assistant messages. " +
            "Expected a Regenerate/Retry action that re-runs the previous prompt and replaces or branches the assistant turn.");
    }

    // ── Rich Markdown & Copy UX ─────────────────────────────────────────────

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "FrontendAiBenchmark")]
    [Trait("Tier", "Tier2")]
    [Trait("Area", "UxRendering")]
    public void Tier2_UxRendering_DrawerShouldRenderMarkdownUsingMarkdig()
    {
        var drawer = ReadDrawer();
        var usesMarkdig = MatchesAny(
            drawer,
            @"using\s+Markdig",
            @"Markdown\.ToHtml",
            @"MarkupString",
            @"MarkdownPipeline");

        Assert.True(
            usesMarkdig,
            "[Benchmark: Ant Design X XMarkdown / assistant-ui markdown renderer] " +
            "Markdig 1.6.0 is already referenced in Ledgerline.Web.csproj, yet AiAssistantDrawer.razor renders @m.Text as plain white-space:pre-wrap text. " +
            "Expected safe Markdig rendering (with HTML sanitization/escaping) for headings, bold, tables, and fenced code blocks.");
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "FrontendAiBenchmark")]
    [Trait("Tier", "Tier2")]
    [Trait("Area", "UxRendering")]
    public void Tier2_UxRendering_DrawerShouldProvideCopyMessageAndCodeBlockActions()
    {
        var drawer = ReadDrawer();
        var hasCopy = MatchesAny(
            drawer,
            @"clipboard|CopyMessage|CopyAsync|ContentCopy|IJSRuntime");

        Assert.True(
            hasCopy,
            "[Benchmark: Ant Design X Actions / assistant-ui ActionBar copy] " +
            "AiAssistantDrawer.razor has no copy-to-clipboard button on assistant messages or code/JSON blocks. " +
            "Expected a ContentCopy button invoking clipboard JS interop with confirmation snackbar.");
    }

    // ════════════════════════════════════════════════════════════════════════
    // TIER 3 — POLISH & POWER-USER WORKFLOWS
    // ════════════════════════════════════════════════════════════════════════

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "FrontendAiBenchmark")]
    [Trait("Tier", "Tier3")]
    [Trait("Area", "ConversationUx")]
    public void Tier3_ConversationUx_ShouldSupportEditMessageAndForkBranch()
    {
        var combined = ReadDrawer() + "\n" + ReadGatewayOps();
        var hasBranching = MatchesAny(
            combined,
            @"ParentMessageId|BranchIndex|ForkThread|ForkSession|EditMessageAsync|MessageBranch|onEdit");

        Assert.True(
            hasBranching,
            "[Benchmark: assistant-ui MessageBranch / ExportedMessageRepository edit-and-fork] " +
            "Messages in Ledgerline AI are strictly append-only with no edit-and-fork or branch switching. " +
            "Expected ParentMessageId/branch metadata and UI controls to edit a prior user prompt and fork a new branch.");
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "FrontendAiBenchmark")]
    [Trait("Tier", "Tier3")]
    [Trait("Area", "ConversationUx")]
    public void Tier3_ConversationUx_ShouldSupportThumbsUpDownFeedbackPersistence()
    {
        var drawer = ReadDrawer();
        var gateway = ReadGatewayOps();
        var hasFeedback = MatchesAny(drawer, @"ThumbUp|ThumbDown|SubmitFeedback|RateMessage")
                          && MatchesAny(gateway, @"AiFeedback|MessageFeedback|feedback|Rating");

        Assert.True(
            hasFeedback,
            "[Benchmark: assistant-ui feedback adapter / Ant Design X Actions feedback] " +
            "AiAssistantDrawer.razor lacks thumbs up/down feedback controls and GatewayOps.cs has no feedback persistence endpoint. " +
            "Expected ThumbUp/ThumbDown actions persisted against message IDs for quality evaluation.");
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "FrontendAiBenchmark")]
    [Trait("Tier", "Tier3")]
    [Trait("Area", "ConversationUx")]
    public void Tier3_ConversationUx_ShouldSupportEntityAtMentionAutocomplete()
    {
        var drawer = ReadDrawer();
        var hasMentions = MatchesAny(
            drawer,
            @"MentionPicker|AtMention|_showMentions|SearchMentions|MentionItem|entity-mention");

        Assert.True(
            hasMentions,
            "[Benchmark: Modern ERP Copilot @mention entity references] " +
            "AiAssistantDrawer.razor has no @mention autocomplete inside the chat composer to reference specific vouchers, accounts, customers, or vendors. " +
            "Expected an @ trigger opening a searchable entity picker that inserts structured references.");
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "FrontendAiBenchmark")]
    [Trait("Tier", "Tier3")]
    [Trait("Area", "ConversationUx")]
    public void Tier3_ConversationUx_ShouldSupportSlashCommandMenu()
    {
        var drawer = ReadDrawer();
        var hasSlashMenu = MatchesAny(
            drawer,
            @"SlashCommand|_showSlash|CommandMenu|SkillSuggestions|StartsWith\s*\(\s*""/""");

        Assert.True(
            hasSlashMenu,
            "[Benchmark: Ant Design X Suggestion quick command menu] " +
            "AiAssistantDrawer.razor only shows 4 hardcoded prompt chips and has no '/' slash-command menu exposing the 7 Gateway skills. " +
            "Expected a '/' trigger showing searchable skill/command suggestions inside the composer.");
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "FrontendAiBenchmark")]
    [Trait("Tier", "Tier3")]
    [Trait("Area", "ConversationUx")]
    public void Tier3_ConversationUx_ShouldSupportVoiceInputOrDictation()
    {
        var combined = ReadDrawer() + "\n" + string.Join("\n", ReadAiRelatedFiles().Where(f => f.RelPath.EndsWith(".js", StringComparison.OrdinalIgnoreCase)).Select(f => f.Text));
        var hasVoice = MatchesAny(
            combined,
            @"SpeechRecognition|webkitSpeechRecognition|StartDictation|ToggleVoice|Icons\.Material\.Outlined\.Mic");

        Assert.True(
            hasVoice,
            "[Benchmark: assistant-ui Speech adapter / modern multimodal chat composer] " +
            "AiAssistantDrawer.razor has no microphone/dictation input button or Web Speech API integration. " +
            "Expected an optional Mic toggle wired to SpeechRecognition/dictation JS interop.");
    }
}
