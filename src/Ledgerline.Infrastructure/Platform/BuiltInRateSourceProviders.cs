using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Ledgerline.Domain.Platform;

namespace Ledgerline.Infrastructure.Platform;

// Rate sources: each class corresponds to an online rate interface, with one registration line each in DependencyInjection. To add a source just write a class in the same way.
// If it cannot be fetched (can't connect, the source reports an error, no data for this day) always throw RateFetchException, and never substitute any built-in numbers.

/// Frankfurter (v2, https://frankfurter.dev): the rates published by national central banks, no key needed, historical dates available. Which central bank is used is decided by the book, and the accountant does not choose:
/// books related to the riel (local currency KHR, with KHR as a foreign or parallel currency, or country KH) first take the National Bank of Cambodia (NBC, official rate), and currencies NBC does not have are taken from
/// the European Central Bank (ECB); other books only take ECB. For each currency the figure of the requested day or the nearest earlier day is taken (looking back 14 days: there are no figures on weekends and holidays).
public sealed class FrankfurterRateSourceProvider : IRateSourceProvider
{
    const string Api = "https://api.frankfurter.dev/v2";
    const int DaysBack = 14;

    public RateSourceInfo Info => new(
        Code: "FRANKFURTER",
        Name: "Frankfurter",
        BaseCurrency: "",
        Country: "",
        LiveHttpSupported: true,
        Description: L.T("Exchange rates published by central banks: books related to the riel use the National Bank of Cambodia (NBC); currencies NBC does not publish, and all other books, use the European Central Bank (ECB)"));

    /// Which currencies each central bank publishes (/v2/providers), fetched once a day.
    static (DateTime At, Dictionary<string, HashSet<string>> Map)? _providers;
    static readonly SemaphoreSlim ProvidersLock = new(1, 1);

    /// q.From empty: one per currency (q.Date or the nearest earlier day). q.From set: one for every publication day in q.From ~ q.Date, plus the nearest
    /// publication day before q.From (used for those days when q.From is a weekend or holiday); fetched in segments by year.
    public async Task<IReadOnlyList<FetchedExchangeRate>> FetchRatesAsync(RateQuery q, CancellationToken ct = default)
    {
        var to = RateHttp.NotAfterToday(q.Date);
        var range = q.From is { } f0 && f0.Date <= to;
        var start = range ? q.From!.Value.Date : to;
        var from = start.AddDays(-DaysBack);
        var baseCur = q.BaseCurrency.Trim().ToUpperInvariant();
        var book = (q.BookCurrencies ?? q.Currencies).Select(c => c.Trim().ToUpperInvariant());
        var khr = baseCur == "KHR" || q.Country.Trim().Equals("KH", StringComparison.OrdinalIgnoreCase) || book.Contains("KHR");
        var providers = await Providers(ct);
        var result = new List<FetchedExchangeRate>();
        var got = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { baseCur };
        var now = DateTime.UtcNow;
        foreach (var key in khr ? new[] { "NBC", "ECB" } : ["ECB"])
        {
            if (!providers.TryGetValue(key, out var has) || !has.Contains(baseCur)) continue;
            var wanted = (q.Currencies.Count == 0 ? has : q.Currencies.Select(c => c.Trim().ToUpperInvariant()))
                .Where(c => has.Contains(c) && !got.Contains(c)).Distinct().Order(StringComparer.Ordinal).ToList();
            if (wanted.Count == 0) continue;
            var rows = new List<RateHttp.RateRow>();
            for (var a = from; a <= to; a = a.AddYears(1))
            {
                var b = a.AddYears(1).AddDays(-1) < to ? a.AddYears(1).AddDays(-1) : to;
                var url = $"{Api}/providers/{key.ToLowerInvariant()}/rates?base={baseCur}&quotes={string.Join(',', wanted)}&from={a:yyyy-MM-dd}&to={b:yyyy-MM-dd}";
                var body = await RateHttp.GetStringAsync(L.T("{0} ({1})", Info.Name, key), url, ct);
                rows.AddRange(RateHttp.ParseRateRows(body) ?? throw new RateFetchException(L.T("The response from {0} ({1}) could not be understood", Info.Name, key)));
            }
            foreach (var g in rows.Where(r => r.Base == baseCur && r.Date <= to && wanted.Contains(r.Quote)).GroupBy(r => r.Quote))
            {
                if (range)
                {
                    // Before q.From only the nearest day is kept; after it every day is needed (one is taken when the same day is repeated).
                    var before = g.Where(r => r.Date < start).MaxBy(r => r.Date);
                    var days = g.Where(r => r.Date >= start).GroupBy(r => r.Date).Select(d => d.First());
                    foreach (var r in before is null ? days : days.Prepend(before))
                        result.Add(new FetchedExchangeRate(Info.Code, r.Date, baseCur, g.Key, r.Rate, now, key));
                }
                else
                {
                    var last = g.MaxBy(r => r.Date)!;
                    result.Add(new FetchedExchangeRate(Info.Code, last.Date, baseCur, g.Key, last.Rate, now, key));
                }
                got.Add(g.Key);
            }
        }
        return result;
    }

    static async Task<Dictionary<string, HashSet<string>>> Providers(CancellationToken ct)
    {
        await ProvidersLock.WaitAsync(ct);
        try
        {
            if (_providers is { } c && c.At > DateTime.UtcNow.AddDays(-1)) return c.Map;
            var body = await RateHttp.GetStringAsync("Frankfurter", $"{Api}/providers", ct);
            var map = RateHttp.ParseProviders(body) ?? throw new RateFetchException(L.T("The Frankfurter central bank list could not be understood"));
            _providers = (DateTime.UtcNow, map);
            return map;
        }
        finally { ProvidersLock.Release(); }
    }
}

/// HTTPS fetching and parsing shared by the rate sources.
internal static class RateHttp
{
    const int MaxAnswerBytes = 8 * 1024 * 1024;
    static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);

    static readonly HttpClient Client = CreateClient();

    static HttpClient CreateClient()
    {
        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = true,
            MaxAutomaticRedirections = 3,
            ConnectTimeout = TimeSpan.FromSeconds(8),
            PooledConnectionLifetime = TimeSpan.FromMinutes(5)
        };
        var client = new HttpClient(handler) { Timeout = Timeout };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("ledgerline-rate-sources/1.0");
        return client;
    }

    /// One rate of Frankfurter v2: 1 Base = Rate Quote, on the day Date.
    internal sealed record RateRow(DateTime Date, string Base, string Quote, decimal Rate);

    internal static DateTime NotAfterToday(DateTime date) => date.Date > DateTime.UtcNow.Date ? DateTime.UtcNow.Date : date.Date;

    /// Fetch the text of a URL; any failure becomes one sentence for the accountant.
    internal static async Task<string> GetStringAsync(string source, string url, CancellationToken ct)
    {
        if (!IsSafePublicHttpsUrl(url)) throw new RateFetchException(L.T("The address of {0} is not a public HTTPS address", source));
        var host = new Uri(url).Host;
        try
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
            linked.CancelAfter(Timeout);
            using var resp = await Client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, linked.Token);
            if (resp.StatusCode == HttpStatusCode.NotFound) throw new RateFetchException(L.T("{0} has no exchange rate for that day", source));
            if (!resp.IsSuccessStatusCode) throw new RateFetchException(L.T("{0} returned error {1}", source, (int)resp.StatusCode));
            if (resp.Content.Headers.ContentLength is long len && len > MaxAnswerBytes) throw new RateFetchException(L.T("The response from {0} is too large", source));

            await using var stream = await resp.Content.ReadAsStreamAsync(linked.Token);
            using var ms = new MemoryStream();
            var buffer = new byte[16384];
            int read;
            while ((read = await stream.ReadAsync(buffer, linked.Token)) > 0)
            {
                if (ms.Length + read > MaxAnswerBytes) throw new RateFetchException(L.T("The response from {0} is too large", source));
                ms.Write(buffer, 0, read);
            }
            return Encoding.UTF8.GetString(ms.ToArray());
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (OperationCanceledException) { throw new RateFetchException(L.T("Connecting to {0} timed out", host)); }
        catch (HttpRequestException e) { throw new RateFetchException(L.T("Cannot connect to {0} ({1})", host, e.HttpRequestError)); }
    }

    internal static bool TryDate(string? s, out DateTime d) =>
        DateTime.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out d);

    /// Frankfurter v2 rates: `[{ "date", "base", "quote", "rate" }]` (an empty array when there is no data); null when it cannot be understood.
    internal static List<RateRow>? ParseRateRows(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Array) return null;
            var rows = new List<RateRow>();
            foreach (var row in root.EnumerateArray())
            {
                if (row.ValueKind != JsonValueKind.Object) continue;
                var quote = row.TryGetProperty("quote", out var qEl) ? qEl.GetString()?.Trim().ToUpperInvariant() : null;
                var bas = row.TryGetProperty("base", out var bEl) ? bEl.GetString()?.Trim().ToUpperInvariant() : null;
                if (quote is not { Length: 3 } || bas is not { Length: 3 }) continue;
                if (!row.TryGetProperty("rate", out var rEl) || !TryReadPositiveDecimal(rEl, out var val)) continue;
                if (!row.TryGetProperty("date", out var dEl) || !TryDate(dEl.GetString(), out var date)) continue;
                rows.Add(new RateRow(date, bas, quote, val));
            }
            return rows;
        }
        catch (JsonException) { return null; }
    }

    /// Frankfurter v2 list of central banks `[{ "key", "pivot_currency", "currencies": [...] }]`: the currencies each (key upper-case) publishes, including its pivot currency.
    internal static Dictionary<string, HashSet<string>>? ParseProviders(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Array) return null;
            var map = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in root.EnumerateArray())
            {
                if (p.ValueKind != JsonValueKind.Object || !p.TryGetProperty("key", out var kEl) || kEl.GetString() is not { Length: > 0 } key) continue;
                var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (p.TryGetProperty("pivot_currency", out var pv) && pv.GetString() is { Length: 3 } pivot) set.Add(pivot.ToUpperInvariant());
                if (p.TryGetProperty("currencies", out var cs) && cs.ValueKind == JsonValueKind.Array)
                    foreach (var c in cs.EnumerateArray())
                        if (c.GetString() is { Length: 3 } code) set.Add(code.ToUpperInvariant());
                map[key.Trim().ToUpperInvariant()] = set;
            }
            return map.Count > 0 ? map : null;
        }
        catch (JsonException) { return null; }
    }

    internal static bool TryReadPositiveDecimal(JsonElement el, out decimal value)
    {
        value = 0;
        if (el.ValueKind == JsonValueKind.Number)
        {
            if (el.TryGetDecimal(out var dec) && dec > 0) { value = dec; return true; }
            if (el.TryGetDouble(out var dbl) && dbl > 0 && !double.IsInfinity(dbl) && !double.IsNaN(dbl) && dbl < (double)decimal.MaxValue)
            {
                value = (decimal)dbl;
                return value > 0;
            }
        }
        else if (el.ValueKind == JsonValueKind.String)
        {
            var text = el.GetString()?.Trim();
            if (!string.IsNullOrEmpty(text) && decimal.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var dec) && dec > 0)
            {
                value = dec;
                return true;
            }
        }
        return false;
    }

    /// Only public HTTPS is allowed (no localhost, intranet, link-local or CGNAT addresses).
    static bool IsSafePublicHttpsUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return false;
        if (!uri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase)) return false;
        if (string.IsNullOrWhiteSpace(uri.Host)) return false;
        if (uri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase)) return false;
        if (IPAddress.TryParse(uri.Host.Trim('[', ']'), out var ip)) return IsPublicIp(ip);
        return true;
    }

    static bool IsPublicIp(IPAddress ip)
    {
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        if (IPAddress.IsLoopback(ip) || ip.Equals(IPAddress.Any) || ip.Equals(IPAddress.IPv6Any)) return false;

        if (ip.AddressFamily == AddressFamily.InterNetwork)
        {
            var b = ip.GetAddressBytes();
            if (b[0] == 0 || b[0] == 10 || b[0] == 127) return false;
            if (b[0] == 100 && (b[1] & 0xC0) == 64) return false; // CGNAT 100.64.0.0/10
            if (b[0] == 169 && b[1] == 254) return false;         // Link-local
            if (b[0] == 172 && b[1] >= 16 && b[1] <= 31) return false;
            if (b[0] == 192 && b[1] == 168) return false;
            if (b[0] == 192 && b[1] == 0 && b[2] == 0) return false;
            if (b[0] == 198 && (b[1] & 0xFE) == 18) return false;
            if (b[0] >= 224) return false;                        // Multicast / reserved
            return true;
        }

        if (ip.AddressFamily == AddressFamily.InterNetworkV6)
        {
            if (ip.IsIPv6LinkLocal || ip.IsIPv6Multicast || ip.IsIPv6SiteLocal) return false;
            var b = ip.GetAddressBytes();
            if ((b[0] & 0xFE) == 0xFC) return false;              // Unique local fc00::/7
            return true;
        }

        return false;
    }
}
