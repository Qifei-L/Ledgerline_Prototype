using System.Text;
using System.Text.RegularExpressions;
using Markdig;

namespace Ledgerline.Prototypes.Components.Shared;

/// An AI answer (Markdown) as HTML for the chat: tables, lists, bold, code. HTML written in the answer shows as text and never runs;
/// links go only to web addresses or pages of this site. Document numbers of the book become links to their document card.
public static partial class AiMarkdown
{
    static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder()
        .UsePipeTables()
        .UseEmphasisExtras()
        .UseAutoLinks()
        .UseSoftlineBreakAsHardlineBreak()
        .DisableHtml()
        .Build();

    /// A pattern that finds any of these document numbers as a whole (not inside a longer number or code);
    /// null when there are none. Numbers can hold Chinese text and dashes ("BOC USD account-2026-11-1"), so the real list is matched.
    public static Regex? DocPattern(IEnumerable<string> docNos)
    {
        var nos = docNos.Where(n => n != "").Distinct().OrderByDescending(n => n.Length).Select(Regex.Escape).ToList();
        return nos.Count == 0 ? null : new Regex(@"(?<![A-Za-z0-9\-])(?:" + string.Join("|", nos) + @")(?![A-Za-z0-9\-])", RegexOptions.CultureInvariant);
    }

    public static string ToHtml(string text, Regex? docPattern)
    {
        var html = Markdown.ToHtml(text, Pipeline);
        var sb = new StringBuilder(html.Length + 64);
        var inside = 0; // inside <a>, <code> or <pre>: leave the text alone
        foreach (Match part in Parts().Matches(html))
        {
            var s = part.Value;
            if (s[0] == '<')
            {
                if (OpenSkip().IsMatch(s)) inside++;
                else if (CloseSkip().IsMatch(s)) inside = Math.Max(0, inside - 1);
                sb.Append(s.StartsWith("<a ", StringComparison.Ordinal) ? SafeLink(s) : s);
            }
            else if (inside > 0 || docPattern == null) sb.Append(s);
            else sb.Append(docPattern.Replace(s, m =>
                $"<a class=\"ll-ai-doc\" href=\"/gl/doc/{Uri.EscapeDataString(m.Value)}\">{m.Value}</a>"));
        }
        return sb.ToString();
    }

    /// Web addresses open in a new tab; this site's pages open in place; anything else (javascript:, data:) loses its link.
    static string SafeLink(string tag)
    {
        var href = Href().Match(tag);
        if (!href.Success) return "<a>";
        var url = href.Groups[1].Value;
        if (url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            return $"<a href=\"{url}\" target=\"_blank\" rel=\"noopener noreferrer\">";
        if (url.StartsWith('/') && !url.StartsWith("//", StringComparison.Ordinal))
            return $"<a href=\"{url}\">";
        return "<a>";
    }

    [GeneratedRegex(@"<[^>]*>|[^<]+")] private static partial Regex Parts();
    [GeneratedRegex(@"^<(a|code|pre)[\s>]")] private static partial Regex OpenSkip();
    [GeneratedRegex(@"^</(a|code|pre)>")] private static partial Regex CloseSkip();
    [GeneratedRegex(@"href=""([^""]*)""")] private static partial Regex Href();
}
