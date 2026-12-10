using System.Text;
using Ledgerline.Domain.Ai;
using Microsoft.Extensions.Configuration;

namespace Ledgerline.Application.Ai;

/// The local answers used when Ai:Endpoint / Ai:ApiKey are not configured: lists the loaded accounting skills, so the AI interface also works in local development.
public sealed class LocalDevLlmClient(IConfiguration configuration, AccountingSkillsService skills) : ILlmClient
{
    readonly AccountingSkillsService _skills = skills;
    readonly string? _defaultModel = TrimOrNull(configuration["Ai:Model"]);

    public string ProviderName => "local-dev";

    public Task<LlmResponse> CompleteAsync(LlmRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Messages.Count == 0)
            throw new ArgumentException(L.T("An LLM request must contain at least one message"));
        return Task.FromResult(BuildLocalDevResponse(request));
    }

    LlmResponse BuildLocalDevResponse(LlmRequest request)
    {
        var model = TrimOrNull(request.Model) ?? _defaultModel ?? "local-dev-assistant";
        var loadedSkills = _skills.ListSkills();
        var lastUser = request.Messages.LastOrDefault(m => m.Role.Equals("user", StringComparison.OrdinalIgnoreCase))?.Content ?? "";
        var systemText = string.Join("\n", request.Messages
            .Where(m => m.Role.Equals("system", StringComparison.OrdinalIgnoreCase))
            .Select(m => m.Content));

        var matchedSkills = loadedSkills
            .Where(s => !s.Id.Equals("system", StringComparison.OrdinalIgnoreCase))
            .Where(s => MatchesPrompt(s, lastUser) || systemText.Contains(s.Id, StringComparison.OrdinalIgnoreCase))
            .Take(4)
            .ToList();

        if (matchedSkills.Count == 0)
            matchedSkills = loadedSkills.Where(s => !s.Id.Equals("system", StringComparison.OrdinalIgnoreCase)).Take(4).ToList();

        var sb = new StringBuilder();
        sb.AppendLine("[Local Dev Assistant — Ai:Endpoint / Ai:ApiKey not configured]");
        sb.AppendLine();
        sb.AppendLine($"Received prompt: {Truncate(lastUser.Trim(), 280)}");
        sb.AppendLine();
        sb.AppendLine($"Loaded accounting skills: {loadedSkills.Count} playbook(s).");
        if (matchedSkills.Count > 0)
        {
            sb.AppendLine("Relevant skills:");
            foreach (var s in matchedSkills)
                sb.AppendLine($"- `{s.Id}` ({s.Category}): {s.Title} [{s.CharCount} chars]");
        }
        sb.AppendLine();
        sb.Append("Tip: Use `GET /api/mcp/tools` and `POST /api/books/{bookId}/mcp/invoke` to query live ledger data or preview/confirm postings, or configure `Ai:Endpoint`, `Ai:ApiKey`, and `Ai:Model` to connect an external LLM provider.");

        var content = sb.ToString();
        var promptTokens = EstimateTokens(string.Join("\n", request.Messages.Select(m => m.Content)));
        var completionTokens = EstimateTokens(content);

        return new LlmResponse(
            Provider: ProviderName,
            Model: model,
            Content: content,
            PromptTokens: promptTokens,
            CompletionTokens: completionTokens);
    }

    static bool MatchesPrompt(AccountingSkillSummary skill, string prompt)
    {
        if (string.IsNullOrWhiteSpace(prompt)) return false;
        var p = prompt.ToLowerInvariant();
        var tokens = skill.Id.Split(['/', '-', '_'], StringSplitOptions.RemoveEmptyEntries);
        return tokens.Any(t => t.Length >= 3 && p.Contains(t.ToLowerInvariant()))
               || (!string.IsNullOrWhiteSpace(skill.Title) && p.Contains(skill.Title.ToLowerInvariant()));
    }

    static int EstimateTokens(string text) =>
        string.IsNullOrEmpty(text) ? 0 : Math.Max(1, (text.Length + 3) / 4);

    static string? TrimOrNull(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    static string Truncate(string s, int maxLen) =>
        s.Length <= maxLen ? s : s[..maxLen] + "...";
}
