namespace Ledgerline.Domain.Ai;

// =========================================================================
// LLM Port (ported from Rust crates/infra/llm)
// =========================================================================

public sealed record LlmMessage(string Role, string Content);

public sealed record LlmRequest(
    List<LlmMessage> Messages,
    string? Model = null,
    decimal Temperature = 0.2m);

public sealed record LlmResponse(
    string Provider,
    string Model,
    string Content,
    int PromptTokens,
    int CompletionTokens);

public interface ILlmClient
{
    string ProviderName { get; }
    Task<LlmResponse> CompleteAsync(LlmRequest request, CancellationToken ct = default);
}

// =========================================================================
// Receipt / Document Text Extraction Port (ported from Rust crates/infra/text-extract)
// =========================================================================

public sealed record ExtractedDocumentText(
    string FileName,
    string RawText,
    decimal Confidence,
    string? DetectedInvoiceNo,
    DateTime? DetectedDate,
    decimal? DetectedTotalAmount,
    string? DetectedCurrency,
    List<string> Warnings);

public interface ITextExtractor
{
    ExtractedDocumentText Extract(string fileName, string contentType, byte[] bytes);
}

// =========================================================================
// Declarative Accounting Skills (ported from Rust skills/ & mcp/skills.rs)
// =========================================================================

public sealed record AccountingSkillSummary(
    string Id,
    string Category,
    string Title,
    int CharCount);

public sealed record AccountingSkillDetail(
    string Id,
    string Category,
    string Title,
    string Content);

// =========================================================================
// MCP Tool Dispatcher & Two-Phase Confirmation Gate (ported from Rust mcp/confirm.rs & dispatch.rs)
// =========================================================================

public sealed record McpToolDefinition(
    string Name,
    string Description,
    string Category,
    bool RequiresConfirmation,
    string RequiredPermission,
    Dictionary<string, string> Parameters);

public sealed record McpConfirmationTicket(
    string Token,
    int UserId,
    int BookId,
    string ToolName,
    string ArgsJson,
    string PreviewSummary,
    DateTime CreatedAtUtc,
    DateTime ExpiresAtUtc,
    bool Consumed);

public sealed record McpInvokeResult(
    bool Ok,
    bool NeedsConfirmation,
    string? ConfirmationToken,
    string? PreviewSummary,
    object? Data,
    string? Error);
