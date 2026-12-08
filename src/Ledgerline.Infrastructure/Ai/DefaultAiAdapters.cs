using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Ledgerline.Application.Ai;
using Ledgerline.Domain.Ai;
using Microsoft.Extensions.Configuration;

namespace Ledgerline.Infrastructure.Ai;

/// Configurable LLM client adapter (ported from Rust crates/infra/llm).
/// Reads optional Ai:Endpoint / Ai:ApiKey / Ai:Model / Ai:Provider from IConfiguration.
/// When unconfigured in local development, returns a deterministic, structured local assistant response
/// referencing loaded accounting skills so all AI endpoints work out-of-the-box without external API keys.
public sealed class ConfigurableLlmClient : ILlmClient, IDisposable
{
    readonly string? _endpoint;
    readonly string? _apiKey;
    readonly string? _defaultModel;
    readonly string? _configuredProvider;
    readonly AccountingSkillsService _skills;
    readonly HttpClient _http;

    public ConfigurableLlmClient(IConfiguration configuration, AccountingSkillsService skills)
    {
        _skills = skills;
        _endpoint = TrimOrNull(configuration["Ai:Endpoint"]);
        _apiKey = TrimOrNull(configuration["Ai:ApiKey"]);
        _defaultModel = TrimOrNull(configuration["Ai:Model"]);
        _configuredProvider = TrimOrNull(configuration["Ai:Provider"]);
        _http = new HttpClient { Timeout = TimeSpan.FromSeconds(90) };
    }

    bool IsConfigured => !string.IsNullOrWhiteSpace(_endpoint) && !string.IsNullOrWhiteSpace(_apiKey);

    bool IsAnthropic =>
        string.Equals(_configuredProvider, "anthropic", StringComparison.OrdinalIgnoreCase)
        || (_endpoint != null && _endpoint.Contains("anthropic", StringComparison.OrdinalIgnoreCase));

    public string ProviderName =>
        !IsConfigured ? "local-dev"
        : IsAnthropic ? "anthropic"
        : _configuredProvider ?? "openai-compatible";

    public async Task<LlmResponse> CompleteAsync(LlmRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Messages.Count == 0)
            throw new ArgumentException("LLM 请求必须至少包含一条消息");

        if (!IsConfigured)
            return BuildLocalDevResponse(request);

        return IsAnthropic
            ? await CompleteAnthropicAsync(request, ct)
            : await CompleteOpenAiCompatibleAsync(request, ct);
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

    async Task<LlmResponse> CompleteOpenAiCompatibleAsync(LlmRequest request, CancellationToken ct)
    {
        var model = TrimOrNull(request.Model) ?? _defaultModel ?? "gpt-4o-mini";
        var baseUrl = _endpoint!.TrimEnd('/');
        var url = baseUrl.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase)
            ? baseUrl
            : $"{baseUrl}/chat/completions";

        var payload = new
        {
            model,
            temperature = (double)Math.Clamp(request.Temperature, 0m, 2m),
            messages = request.Messages.Select(m => new { role = m.Role, content = m.Content }).ToList()
        };

        using var httpReq = new HttpRequestMessage(HttpMethod.Post, url);
        httpReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _apiKey!);
        httpReq.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");

        using var resp = await _http.SendAsync(httpReq, ct);
        var raw = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
            throw new InvalidOperationException($"LLM provider HTTP {(int)resp.StatusCode}: {ExtractErrorMessage(raw)}");

        using var doc = JsonDocument.Parse(raw);
        var root = doc.RootElement;
        var text = "";
        if (root.TryGetProperty("choices", out var choices) && choices.ValueKind == JsonValueKind.Array && choices.GetArrayLength() > 0)
        {
            var first = choices[0];
            if (first.TryGetProperty("message", out var msg) && msg.TryGetProperty("content", out var contentEl))
                text = contentEl.GetString() ?? "";
        }

        int promptTokens = 0, completionTokens = 0;
        if (root.TryGetProperty("usage", out var usage) && usage.ValueKind == JsonValueKind.Object)
        {
            if (usage.TryGetProperty("prompt_tokens", out var pt) && pt.TryGetInt32(out var p)) promptTokens = p;
            if (usage.TryGetProperty("completion_tokens", out var ctEl) && ctEl.TryGetInt32(out var c)) completionTokens = c;
        }

        return new LlmResponse(ProviderName, model, text, promptTokens, completionTokens);
    }

    async Task<LlmResponse> CompleteAnthropicAsync(LlmRequest request, CancellationToken ct)
    {
        var model = TrimOrNull(request.Model) ?? _defaultModel ?? "claude-sonnet-4-20250514";
        var baseUrl = _endpoint!.TrimEnd('/');
        var url = baseUrl.EndsWith("/messages", StringComparison.OrdinalIgnoreCase)
            ? baseUrl
            : baseUrl.EndsWith("/v1", StringComparison.OrdinalIgnoreCase)
                ? $"{baseUrl}/messages"
                : $"{baseUrl}/v1/messages";

        var systemPrompt = string.Join("\n\n", request.Messages
            .Where(m => m.Role.Equals("system", StringComparison.OrdinalIgnoreCase))
            .Select(m => m.Content));

        var nonSystem = request.Messages
            .Where(m => !m.Role.Equals("system", StringComparison.OrdinalIgnoreCase))
            .Select(m => new
            {
                role = m.Role.Equals("assistant", StringComparison.OrdinalIgnoreCase) ? "assistant" : "user",
                content = m.Content
            })
            .ToList();

        if (nonSystem.Count == 0)
            nonSystem.Add(new { role = "user", content = "Hello" });

        var payload = new Dictionary<string, object?>
        {
            ["model"] = model,
            ["max_tokens"] = 4096,
            ["temperature"] = (double)Math.Clamp(request.Temperature, 0m, 1m),
            ["messages"] = nonSystem
        };
        if (!string.IsNullOrWhiteSpace(systemPrompt))
            payload["system"] = systemPrompt;

        using var httpReq = new HttpRequestMessage(HttpMethod.Post, url);
        httpReq.Headers.Add("x-api-key", _apiKey!);
        httpReq.Headers.Add("anthropic-version", "2023-06-01");
        httpReq.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");

        using var resp = await _http.SendAsync(httpReq, ct);
        var raw = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
            throw new InvalidOperationException($"Anthropic API HTTP {(int)resp.StatusCode}: {ExtractErrorMessage(raw)}");

        using var doc = JsonDocument.Parse(raw);
        var root = doc.RootElement;
        var sb = new StringBuilder();
        if (root.TryGetProperty("content", out var blocks) && blocks.ValueKind == JsonValueKind.Array)
        {
            foreach (var b in blocks.EnumerateArray())
            {
                if (b.TryGetProperty("type", out var t) && t.GetString() == "text" &&
                    b.TryGetProperty("text", out var txt))
                {
                    sb.Append(txt.GetString());
                }
            }
        }

        int promptTokens = 0, completionTokens = 0;
        if (root.TryGetProperty("usage", out var usage) && usage.ValueKind == JsonValueKind.Object)
        {
            if (usage.TryGetProperty("input_tokens", out var it) && it.TryGetInt32(out var i)) promptTokens = i;
            if (usage.TryGetProperty("output_tokens", out var ot) && ot.TryGetInt32(out var o)) completionTokens = o;
        }

        return new LlmResponse(ProviderName, model, sb.ToString(), promptTokens, completionTokens);
    }

    static bool MatchesPrompt(AccountingSkillSummary skill, string prompt)
    {
        if (string.IsNullOrWhiteSpace(prompt)) return false;
        var p = prompt.ToLowerInvariant();
        var tokens = skill.Id.Split(['/', '-', '_'], StringSplitOptions.RemoveEmptyEntries);
        return tokens.Any(t => t.Length >= 3 && p.Contains(t.ToLowerInvariant()))
               || (!string.IsNullOrWhiteSpace(skill.Title) && p.Contains(skill.Title.ToLowerInvariant()));
    }

    static string ExtractErrorMessage(string raw)
    {
        try
        {
            using var doc = JsonDocument.Parse(raw);
            if (doc.RootElement.TryGetProperty("error", out var err))
            {
                if (err.ValueKind == JsonValueKind.Object && err.TryGetProperty("message", out var msg))
                    return msg.GetString() ?? Truncate(raw, 240);
                if (err.ValueKind == JsonValueKind.String)
                    return err.GetString() ?? Truncate(raw, 240);
            }
        }
        catch
        {
            // Ignore non-JSON error payloads.
        }
        return Truncate(raw, 240);
    }

    static int EstimateTokens(string text) =>
        string.IsNullOrEmpty(text) ? 0 : Math.Max(1, (text.Length + 3) / 4);

    static string? TrimOrNull(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    static string Truncate(string s, int maxLen) =>
        s.Length <= maxLen ? s : s[..maxLen] + "...";

    public void Dispose() => _http.Dispose();
}

/// Heuristic text & receipt/invoice field extractor (ported from Rust crates/infra/text-extract).
/// Decodes UTF-8 text formats directly, extracts text strings from PDF/binary payloads, and applies regex
/// heuristics to detect invoice numbers, ISO dates, currency codes, and grand total amounts.
public sealed partial class HeuristicTextExtractor : ITextExtractor
{
    static readonly HashSet<string> PlainTextExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".txt", ".csv", ".tsv", ".json", ".xml", ".html", ".htm", ".md", ".log", ".yaml", ".yml"
    };

    static readonly Dictionary<string, string> CurrencySymbols = new(StringComparer.Ordinal)
    {
        ["$"] = "USD",
        ["US$"] = "USD",
        ["¥"] = "CNY",
        ["￥"] = "CNY",
        ["฿"] = "THB",
        ["₫"] = "VND",
        ["៛"] = "KHR",
        ["€"] = "EUR",
        ["£"] = "GBP"
    };

    public ExtractedDocumentText Extract(string fileName, string contentType, byte[] bytes)
    {
        var safeName = string.IsNullOrWhiteSpace(fileName) ? "unknown" : fileName.Trim();
        var mime = (contentType ?? "").Trim().Split(';')[0].Trim().ToLowerInvariant();
        var ext = Path.GetExtension(safeName).ToLowerInvariant();
        var warnings = new List<string>();

        if (bytes == null || bytes.Length == 0)
        {
            warnings.Add("File content is empty.");
            return new ExtractedDocumentText(safeName, "", 0m, null, null, null, null, warnings);
        }

        string rawText;
        decimal baseConfidence;

        if (IsTextFormat(mime, ext))
        {
            rawText = DecodeUtf8Text(bytes);
            if (mime is "text/html" or "application/xhtml+xml" or "text/xml" or "application/xml" || ext is ".html" or ".htm" or ".xml")
            {
                rawText = StripMarkup(rawText);
                baseConfidence = 0.90m;
            }
            else
            {
                baseConfidence = 0.95m;
            }
        }
        else if (mime == "application/pdf" || ext == ".pdf")
        {
            rawText = ExtractPdfHeuristicText(bytes, warnings);
            baseConfidence = rawText.Length >= 30 ? 0.72m : 0.25m;
        }
        else
        {
            rawText = ExtractPrintableRuns(bytes);
            baseConfidence = rawText.Length >= 40 ? 0.35m : 0.15m;
            warnings.Add(mime.StartsWith("image/", StringComparison.OrdinalIgnoreCase)
                ? $"Image file ({mime}) requires an OCR engine for reliable text extraction; only embedded metadata strings were scanned."
                : $"Binary file ({(string.IsNullOrEmpty(mime) ? ext : mime)}) was scanned heuristically for printable UTF-8/ASCII strings.");
        }

        rawText = NormalizeWhitespace(rawText);
        if (rawText.Length == 0)
            warnings.Add("No readable text could be extracted from the file.");

        var invoiceNo = DetectInvoiceNo(rawText);
        var date = DetectDate(rawText);
        var currency = DetectCurrency(rawText);
        var totalAmount = DetectTotalAmount(rawText);

        var detectedCount = (invoiceNo != null ? 1 : 0)
                          + (date != null ? 1 : 0)
                          + (currency != null ? 1 : 0)
                          + (totalAmount != null ? 1 : 0);

        var confidence = rawText.Length == 0
            ? 0m
            : Math.Min(0.99m, Math.Round(baseConfidence + (detectedCount * 0.01m), 2));

        return new ExtractedDocumentText(
            FileName: safeName,
            RawText: rawText,
            Confidence: confidence,
            DetectedInvoiceNo: invoiceNo,
            DetectedDate: date,
            DetectedTotalAmount: totalAmount,
            DetectedCurrency: currency,
            Warnings: warnings);
    }

    static bool IsTextFormat(string mime, string ext) =>
        mime.StartsWith("text/", StringComparison.OrdinalIgnoreCase)
        || mime is "application/json" or "application/xml" or "application/csv" or "application/xhtml+xml"
        || PlainTextExtensions.Contains(ext);

    static string DecodeUtf8Text(byte[] bytes)
    {
        var span = bytes.AsSpan();
        if (span.Length >= 3 && span[0] == 0xEF && span[1] == 0xBB && span[2] == 0xBF)
            span = span[3..];
        return Encoding.UTF8.GetString(span);
    }

    static string StripMarkup(string markup)
    {
        var withoutScripts = ScriptStyleRegex().Replace(markup, " ");
        var plain = HtmlTagRegex().Replace(withoutScripts, "\n");
        return System.Net.WebUtility.HtmlDecode(plain);
    }

    static string ExtractPdfHeuristicText(byte[] bytes, List<string> warnings)
    {
        var latin1 = Encoding.Latin1.GetString(bytes);
        var sb = new StringBuilder();

        // Extract literal text operands inside PDF BT ... ET blocks: (Hello World) Tj or [(Hello) -20 (World)] TJ
        foreach (Match bt in PdfTextBlockRegex().Matches(latin1))
        {
            var block = bt.Value;
            foreach (Match lit in PdfLiteralStringRegex().Matches(block))
            {
                var unescaped = UnescapePdfLiteral(lit.Groups[1].Value);
                if (!string.IsNullOrWhiteSpace(unescaped))
                {
                    sb.Append(unescaped);
                    sb.Append(' ');
                }
            }
            sb.AppendLine();
        }

        var extracted = sb.ToString().Trim();
        if (extracted.Length >= 20)
            return extracted;

        // Fallback: scan printable runs outside PDF structural keywords
        var fallback = ExtractPrintableRuns(bytes);
        if (fallback.Length < 30)
            warnings.Add("PDF appears to use compressed streams or scanned images; configure a PDF text-layer/OCR worker for full extraction.");
        else
            warnings.Add("PDF text layer could not be parsed directly; heuristic string scan was used.");
        return fallback;
    }

    static string UnescapePdfLiteral(string raw)
    {
        if (!raw.Contains('\\')) return raw;
        var sb = new StringBuilder(raw.Length);
        for (var i = 0; i < raw.Length; i++)
        {
            if (raw[i] == '\\' && i + 1 < raw.Length)
            {
                i++;
                sb.Append(raw[i] switch
                {
                    'n' => '\n',
                    'r' => '\r',
                    't' => '\t',
                    '(' => '(',
                    ')' => ')',
                    '\\' => '\\',
                    _ => raw[i]
                });
            }
            else
            {
                sb.Append(raw[i]);
            }
        }
        return sb.ToString();
    }

    static string ExtractPrintableRuns(byte[] bytes)
    {
        var decoded = Encoding.UTF8.GetString(bytes);
        var sb = new StringBuilder();
        var run = new StringBuilder();

        void Flush()
        {
            if (run.Length >= 4)
            {
                var s = run.ToString().Trim();
                if (s.Length >= 4 && s.Any(char.IsLetterOrDigit))
                    sb.AppendLine(s);
            }
            run.Clear();
        }

        foreach (var ch in decoded)
        {
            if (ch is '\t' or ' ' || (ch >= 0x20 && ch <= 0x7E) || (ch >= 0x4E00 && ch <= 0x9FFF))
            {
                run.Append(ch);
            }
            else
            {
                Flush();
            }
        }
        Flush();
        return sb.ToString();
    }

    static string NormalizeWhitespace(string input)
    {
        if (string.IsNullOrWhiteSpace(input)) return "";
        var lines = input.Replace("\r\n", "\n").Replace('\r', '\n')
            .Split('\n')
            .Select(l => MultiSpaceRegex().Replace(l.Trim(), " "))
            .Where(l => l.Length > 0);
        return string.Join("\n", lines);
    }

    static string? DetectInvoiceNo(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var m = LabeledInvoiceNoRegex().Match(text);
        if (m.Success) return m.Groups[1].Value.Trim();

        var prefix = PrefixedInvoiceNoRegex().Match(text);
        return prefix.Success ? prefix.Groups[1].Value.Trim() : null;
    }

    static DateTime? DetectDate(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;

        var labeled = LabeledIsoDateRegex().Match(text);
        if (labeled.Success && TryParseIsoDate(labeled.Groups[1].Value, out var labeledDt))
            return labeledDt;

        foreach (Match m in IsoDateRegex().Matches(text))
        {
            if (TryParseIsoDate(m.Value, out var dt))
                return dt;
        }

        foreach (Match m in SlashDateRegex().Matches(text))
        {
            if (DateTime.TryParseExact(m.Value, ["dd/MM/yyyy", "MM/dd/yyyy", "dd-MM-yyyy"],
                CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt)
                && dt.Year is >= 2000 and <= 2100)
            {
                return dt.Date;
            }
        }

        return null;
    }

    static bool TryParseIsoDate(string raw, out DateTime dt)
    {
        if (DateTime.TryParseExact(raw.Replace('/', '-'), "yyyy-MM-dd",
            CultureInfo.InvariantCulture, DateTimeStyles.None, out dt)
            && dt.Year is >= 2000 and <= 2100)
        {
            dt = dt.Date;
            return true;
        }
        dt = default;
        return false;
    }

    static string? DetectCurrency(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var iso = CurrencyCodeRegex().Match(text);
        if (iso.Success)
        {
            var code = iso.Groups[1].Value.ToUpperInvariant();
            return code == "RMB" ? "CNY" : code;
        }

        foreach (var (sym, code) in CurrencySymbols)
        {
            if (text.Contains(sym, StringComparison.Ordinal))
                return code;
        }
        return null;
    }

    static decimal? DetectTotalAmount(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;

        // Prioritize explicit grand total / amount due / net payable labels first.
        var matches = GrandTotalRegex().Matches(text);
        decimal? preferred = null;
        foreach (Match m in matches)
        {
            if (TryParseAmount(m.Groups[2].Value, out var val))
            {
                var label = m.Groups[1].Value.ToLowerInvariant();
                if (label.Contains("grand") || label.Contains("due") || label.Contains("payable") || label.Contains("价税合计"))
                    preferred = val;
                else
                    preferred ??= val;
            }
        }
        if (preferred != null) return preferred;

        // Secondary: generic "Total" line (take the last match, which is typically the bottom grand total).
        decimal? lastTotal = null;
        foreach (Match m in GenericTotalRegex().Matches(text))
        {
            if (TryParseAmount(m.Groups[1].Value, out var val))
                lastTotal = val;
        }
        return lastTotal;
    }

    static bool TryParseAmount(string raw, out decimal value)
    {
        var cleaned = raw.Replace(",", "").Trim();
        return decimal.TryParse(cleaned, NumberStyles.Number, CultureInfo.InvariantCulture, out value) && value >= 0m;
    }

    [GeneratedRegex(@"<(script|style)[^>]*>[\s\S]*?</\1>", RegexOptions.IgnoreCase)]
    private static partial Regex ScriptStyleRegex();

    [GeneratedRegex(@"<[^>]+>")]
    private static partial Regex HtmlTagRegex();

    [GeneratedRegex(@"BT[\s\S]*?ET")]
    private static partial Regex PdfTextBlockRegex();

    [GeneratedRegex(@"\(([^()\\]*(?:\\.[^()\\]*)*)\)")]
    private static partial Regex PdfLiteralStringRegex();

    [GeneratedRegex(@"[ \t]{2,}")]
    private static partial Regex MultiSpaceRegex();

    [GeneratedRegex(@"(?:Invoice|Inv\.?|Receipt|Bill|Voucher|Doc(?:ument)?|发票号|单据号)\s*(?:No\.?|Number|#)?\s*[:#：]\s*([A-Z0-9][A-Z0-9\-/_]{2,31})", RegexOptions.IgnoreCase)]
    private static partial Regex LabeledInvoiceNoRegex();

    [GeneratedRegex(@"\b((?:INV|SI|PI|BILL|REC|RCPT|JV|PV|RV|PO|SO)-[A-Z0-9\-]{2,20})\b", RegexOptions.IgnoreCase)]
    private static partial Regex PrefixedInvoiceNoRegex();

    [GeneratedRegex(@"(?:Invoice\s*Date|Date|Issued|Posting\s*Date|日期|开票日期)\s*[:：]?\s*(\d{4}[-/]\d{2}[-/]\d{2})", RegexOptions.IgnoreCase)]
    private static partial Regex LabeledIsoDateRegex();

    [GeneratedRegex(@"\b(\d{4}[-/]\d{2}[-/]\d{2})\b")]
    private static partial Regex IsoDateRegex();

    [GeneratedRegex(@"\b(\d{2}[/-]\d{2}[/-]\d{4})\b")]
    private static partial Regex SlashDateRegex();

    [GeneratedRegex(@"\b(USD|KHR|THB|VND|CNY|RMB|EUR|GBP|SGD|JPY|HKD|AUD|CAD|MYR|IDR|PHP)\b", RegexOptions.IgnoreCase)]
    private static partial Regex CurrencyCodeRegex();

    [GeneratedRegex(@"(Grand\s*Total|Total\s*Due|Amount\s*Due|Balance\s*Due|Net\s*Payable|Total\s*Amount|Total\s*Payable|价税合计|应付金额|实付金额)\s*[:：]?\s*(?:USD|KHR|THB|VND|CNY|RMB|EUR|GBP|SGD|US\$|\$|¥|￥|฿|₫|៛|€|£)?\s*([0-9]{1,3}(?:,[0-9]{3})*(?:\.[0-9]{1,4})?|[0-9]+(?:\.[0-9]{1,4})?)", RegexOptions.IgnoreCase)]
    private static partial Regex GrandTotalRegex();

    [GeneratedRegex(@"(?:^|[\n\r\t ])(?:Total|合计|总计)\s*[:：]?\s*(?:USD|KHR|THB|VND|CNY|RMB|EUR|GBP|SGD|US\$|\$|¥|￥|฿|₫|៛|€|£)?\s*([0-9]{1,3}(?:,[0-9]{3})*(?:\.[0-9]{1,4})?|[0-9]+(?:\.[0-9]{1,4})?)", RegexOptions.IgnoreCase)]
    private static partial Regex GenericTotalRegex();
}
