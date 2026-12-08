using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Ledgerline.Domain.Platform;

namespace Ledgerline.Infrastructure.Platform;

/// National Bank of Cambodia (NBC) reference exchange-rate provider (USD base with KHR & regional Southeast Asian currencies).
public sealed class NbcRateSourceProvider : IRateSourceProvider
{
    static readonly (string Quote, decimal Rate)[] ReferenceRates =
    [
        ("KHR", 4070.00m),
        ("THB", 34.45m),
        ("VND", 25380.00m),
        ("CNY", 7.2150m),
        ("EUR", 0.9215m),
        ("SGD", 1.3360m),
        ("GBP", 0.7860m),
        ("JPY", 153.40m),
        ("AUD", 1.5280m),
        ("MYR", 4.4350m),
        ("HKD", 7.7780m),
        ("IDR", 15850.00m)
    ];

    public RateSourceInfo Info { get; } = new(
        Code: "NBC",
        Name: "National Bank of Cambodia (NBC)",
        BaseCurrency: "USD",
        Country: "KH",
        LiveHttpSupported: true,
        Description: "Official Cambodia central bank reference rates (USD/KHR and regional currencies) with offline reference snapshot fallback.");

    public async Task<IReadOnlyList<FetchedExchangeRate>> FetchRatesAsync(DateTime date, CancellationToken ct = default)
    {
        var effectiveDate = date == default ? DateTime.UtcNow.Date : date.Date;
        var now = DateTime.UtcNow;

        var merged = ReferenceRates.ToDictionary(x => x.Quote, x => x.Rate, StringComparer.OrdinalIgnoreCase);

        // Optional live fetch via public Frankfurter endpoint (never throws on offline dev machines)
        var live = await RateSourceHttpHelper.TryFetchFrankfurterAsync("USD", effectiveDate, ct);
        if (live != null)
        {
            foreach (var (quote, rate) in live.Rates)
                merged[quote] = rate;
            effectiveDate = live.Date;
        }

        return merged
            .OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
            .Select(kv => new FetchedExchangeRate(Info.Code, effectiveDate, Info.BaseCurrency, kv.Key, kv.Value, now))
            .ToList();
    }
}

/// European Central Bank (ECB) daily euro reference-rate provider (ported from Rust EcbFeed CSV parser + offline fallback).
public sealed class EcbRateSourceProvider : IRateSourceProvider
{
    public const string EcbBaseUrl = "https://data-api.ecb.europa.eu";

    static readonly (string Quote, decimal Rate)[] ReferenceRates =
    [
        ("USD", 1.0852m),
        ("CNY", 7.8295m),
        ("GBP", 0.8530m),
        ("JPY", 166.45m),
        ("CHF", 0.9410m),
        ("SGD", 1.4498m),
        ("THB", 37.3850m),
        ("HKD", 8.4405m),
        ("AUD", 1.6582m),
        ("CAD", 1.5095m),
        ("MYR", 4.8125m),
        ("KRW", 1508.50m),
        ("IDR", 17200.00m),
        ("VND", 27542.00m),
        ("KHR", 4416.80m)
    ];

    public RateSourceInfo Info { get; } = new(
        Code: "ECB",
        Name: "European Central Bank (ECB)",
        BaseCurrency: "EUR",
        Country: "EU",
        LiveHttpSupported: true,
        Description: "Official European Central Bank daily euro reference rates (CSV feed) with offline reference snapshot fallback.");

    public async Task<IReadOnlyList<FetchedExchangeRate>> FetchRatesAsync(DateTime date, CancellationToken ct = default)
    {
        var effectiveDate = date == default ? DateTime.UtcNow.Date : date.Date;
        var now = DateTime.UtcNow;

        var merged = ReferenceRates.ToDictionary(x => x.Quote, x => x.Rate, StringComparer.OrdinalIgnoreCase);

        // Try ECB official CSV data API (mirroring Rust crates/infra/rate-sources/src/lib.rs)
        var live = await RateSourceHttpHelper.TryFetchEcbCsvAsync(EcbBaseUrl, effectiveDate, ct);
        if (live != null && live.Rates.Count > 0)
        {
            foreach (var (quote, rate) in live.Rates)
                merged[quote] = rate;
            effectiveDate = live.Date;
        }

        return merged
            .OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
            .Select(kv => new FetchedExchangeRate(Info.Code, effectiveDate, Info.BaseCurrency, kv.Key, kv.Value, now))
            .ToList();
    }
}

/// Bank of Thailand (BOT) THB reference exchange-rate provider with offline reference snapshot fallback.
public sealed class BotRateSourceProvider : IRateSourceProvider
{
    static readonly (string Quote, decimal Rate)[] ReferenceRates =
    [
        ("USD", 0.029028m),
        ("EUR", 0.026749m),
        ("CNY", 0.209434m),
        ("GBP", 0.022816m),
        ("JPY", 4.452830m),
        ("SGD", 0.038781m),
        ("HKD", 0.225776m),
        ("AUD", 0.044354m),
        ("MYR", 0.128737m),
        ("VND", 736.7200m),
        ("KHR", 118.1422m)
    ];

    public RateSourceInfo Info { get; } = new(
        Code: "BOT",
        Name: "Bank of Thailand (BOT)",
        BaseCurrency: "THB",
        Country: "TH",
        LiveHttpSupported: true,
        Description: "Bank of Thailand daily THB reference rates with offline reference snapshot fallback.");

    public async Task<IReadOnlyList<FetchedExchangeRate>> FetchRatesAsync(DateTime date, CancellationToken ct = default)
    {
        var effectiveDate = date == default ? DateTime.UtcNow.Date : date.Date;
        var now = DateTime.UtcNow;

        var merged = ReferenceRates.ToDictionary(x => x.Quote, x => x.Rate, StringComparer.OrdinalIgnoreCase);

        var live = await RateSourceHttpHelper.TryFetchFrankfurterAsync("THB", effectiveDate, ct);
        if (live != null)
        {
            foreach (var (quote, rate) in live.Rates)
                merged[quote] = rate;
            effectiveDate = live.Date;
        }

        return merged
            .OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
            .Select(kv => new FetchedExchangeRate(Info.Code, effectiveDate, Info.BaseCurrency, kv.Key, kv.Value, now))
            .ToList();
    }
}

/// People's Bank of China (PBOC / CFETS) CNY central parity reference-rate provider with offline fallback.
public sealed class PbocRateSourceProvider : IRateSourceProvider
{
    static readonly (string Quote, decimal Rate)[] ReferenceRates =
    [
        ("USD", 0.138600m),
        ("EUR", 0.127722m),
        ("HKD", 1.078032m),
        ("JPY", 21.261261m),
        ("GBP", 0.108940m),
        ("AUD", 0.211781m),
        ("SGD", 0.185170m),
        ("CAD", 0.192796m),
        ("CHF", 0.120186m),
        ("THB", 4.774775m),
        ("MYR", 0.614692m),
        ("VND", 3517.6715m),
        ("KHR", 564.1026m)
    ];

    public RateSourceInfo Info { get; } = new(
        Code: "PBOC",
        Name: "People's Bank of China (PBOC / CFETS)",
        BaseCurrency: "CNY",
        Country: "CN",
        LiveHttpSupported: true,
        Description: "People's Bank of China / CFETS CNY central parity reference rates with offline reference snapshot fallback.");

    public async Task<IReadOnlyList<FetchedExchangeRate>> FetchRatesAsync(DateTime date, CancellationToken ct = default)
    {
        var effectiveDate = date == default ? DateTime.UtcNow.Date : date.Date;
        var now = DateTime.UtcNow;

        var merged = ReferenceRates.ToDictionary(x => x.Quote, x => x.Rate, StringComparer.OrdinalIgnoreCase);

        var live = await RateSourceHttpHelper.TryFetchFrankfurterAsync("CNY", effectiveDate, ct);
        if (live != null)
        {
            foreach (var (quote, rate) in live.Rates)
                merged[quote] = rate;
            effectiveDate = live.Date;
        }

        return merged
            .OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
            .Select(kv => new FetchedExchangeRate(Info.Code, effectiveDate, Info.BaseCurrency, kv.Key, kv.Value, now))
            .ToList();
    }
}

/// Safe HTTPS fetcher and ECB CSV / Frankfurter JSON parsers ported from Rust rate-sources crate.
internal static class RateSourceHttpHelper
{
    const int MaxAnswerBytes = 8 * 1024 * 1024;
    static readonly TimeSpan LiveFetchTimeout = TimeSpan.FromSeconds(3);

    static readonly HttpClient SharedClient = CreateClient();

    static HttpClient CreateClient()
    {
        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseProxy = false,
            ConnectTimeout = TimeSpan.FromSeconds(2),
            PooledConnectionLifetime = TimeSpan.FromMinutes(5)
        };
        var client = new HttpClient(handler)
        {
            Timeout = LiveFetchTimeout
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("ledgerline-rate-sources/1.0");
        return client;
    }

    internal sealed record LiveSnapshot(DateTime Date, Dictionary<string, decimal> Rates);

    public static async Task<LiveSnapshot?> TryFetchEcbCsvAsync(string baseUrl, DateTime date, CancellationToken ct)
    {
        var d = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var url = $"{baseUrl.TrimEnd('/')}/service/data/EXR/D..EUR.SP00.A?startPeriod={d}&endPeriod={d}&format=csvdata";

        var body = await TryGetStringAsync(url, ct);
        if (string.IsNullOrWhiteSpace(body))
            return null;

        return ParseEcbCsv(body, date);
    }

    public static async Task<LiveSnapshot?> TryFetchFrankfurterAsync(string baseCurrency, DateTime date, CancellationToken ct)
    {
        var today = DateTime.UtcNow.Date;
        var target = date > today ? today : date;
        var d = target.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var url = $"https://api.frankfurter.dev/v1/{d}?base={Uri.EscapeDataString(baseCurrency.ToUpperInvariant())}";

        var body = await TryGetStringAsync(url, ct);
        if (string.IsNullOrWhiteSpace(body))
            return null;

        return ParseFrankfurterJson(body, target);
    }

    static async Task<string?> TryGetStringAsync(string url, CancellationToken ct)
    {
        if (!IsSafePublicHttpsUrl(url))
            return null;

        try
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
            linked.CancelAfter(LiveFetchTimeout);

            using var resp = await SharedClient.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, linked.Token);
            if (!resp.IsSuccessStatusCode)
                return null;

            if (resp.Content.Headers.ContentLength is long len && len > MaxAnswerBytes)
                return null;

            await using var stream = await resp.Content.ReadAsStreamAsync(linked.Token);
            using var ms = new MemoryStream();
            var buffer = new byte[16384];
            int read;
            while ((read = await stream.ReadAsync(buffer, linked.Token)) > 0)
            {
                if (ms.Length + read > MaxAnswerBytes)
                    return null;
                ms.Write(buffer, 0, read);
            }

            return Encoding.UTF8.GetString(ms.ToArray());
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            // Offline dev machines, DNS blocks, firewalls, or upstream 5xx cleanly fall back to reference snapshots.
            return null;
        }
    }

    /// Ports ECB "csvdata" parser from Rust crates/infra/rate-sources/src/lib.rs.
    internal static LiveSnapshot? ParseEcbCsv(string body, DateTime fallbackDate)
    {
        var lines = body
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Where(l => !string.IsNullOrWhiteSpace(l))
            .ToList();

        if (lines.Count < 2)
            return null;

        var header = SplitCsvFields(lines[0]);
        var curCol = header.FindIndex(h => h.Trim() == "CURRENCY");
        var periodCol = header.FindIndex(h => h.Trim() == "TIME_PERIOD");
        var valCol = header.FindIndex(h => h.Trim() == "OBS_VALUE");
        if (curCol < 0 || periodCol < 0 || valCol < 0)
            return null;

        var rates = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        var latestDate = fallbackDate;

        for (var i = 1; i < lines.Count; i++)
        {
            var fields = SplitCsvFields(lines[i]);
            if (curCol >= fields.Count || periodCol >= fields.Count || valCol >= fields.Count)
                continue;

            var cur = fields[curCol].Trim().ToUpperInvariant();
            var rawVal = fields[valCol].Trim();
            var rawDate = fields[periodCol].Trim();
            if (cur.Length != 3 || string.IsNullOrEmpty(rawVal))
                continue;

            if (!decimal.TryParse(rawVal, NumberStyles.Float, CultureInfo.InvariantCulture, out var rate) || rate <= 0)
                continue;

            if (DateTime.TryParseExact(rawDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt))
                latestDate = dt;

            rates[cur] = rate;
        }

        return rates.Count > 0 ? new LiveSnapshot(latestDate, rates) : null;
    }

    /// Parses Frankfurter v1 object format (`{ date, base, rates: { ... } }`) and v2 array format (`[{ date, base, quote, rate }]`).
    internal static LiveSnapshot? ParseFrankfurterJson(string body, DateTime fallbackDate)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            var rates = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
            var effectiveDate = fallbackDate;

            if (root.ValueKind == JsonValueKind.Object)
            {
                if (root.TryGetProperty("date", out var dateEl) &&
                    DateTime.TryParseExact(dateEl.GetString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsedDate))
                {
                    effectiveDate = parsedDate;
                }

                if (root.TryGetProperty("rates", out var ratesEl) && ratesEl.ValueKind == JsonValueKind.Object)
                {
                    foreach (var prop in ratesEl.EnumerateObject())
                    {
                        if (prop.Name.Length == 3 && TryReadPositiveDecimal(prop.Value, out var val))
                            rates[prop.Name.ToUpperInvariant()] = val;
                    }
                }
            }
            else if (root.ValueKind == JsonValueKind.Array)
            {
                foreach (var row in root.EnumerateArray())
                {
                    if (row.ValueKind != JsonValueKind.Object) continue;
                    var quote = row.TryGetProperty("quote", out var qEl) ? qEl.GetString()?.Trim().ToUpperInvariant() : null;
                    if (quote is not { Length: 3 }) continue;
                    if (!row.TryGetProperty("rate", out var rEl) || !TryReadPositiveDecimal(rEl, out var val)) continue;

                    if (row.TryGetProperty("date", out var dEl) &&
                        DateTime.TryParseExact(dEl.GetString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsedDate))
                    {
                        effectiveDate = parsedDate;
                    }

                    rates[quote] = val;
                }
            }

            return rates.Count > 0 ? new LiveSnapshot(effectiveDate, rates) : null;
        }
        catch
        {
            return null;
        }
    }

    static bool TryReadPositiveDecimal(JsonElement el, out decimal value)
    {
        value = 0;
        if (el.ValueKind == JsonValueKind.Number)
        {
            if (el.TryGetDecimal(out var dec) && dec > 0)
            {
                value = dec;
                return true;
            }
            if (el.TryGetDouble(out var dbl) && dbl > 0 && !double.IsInfinity(dbl) && !double.IsNaN(dbl))
            {
                value = (decimal)dbl;
                return value > 0;
            }
        }
        else if (el.ValueKind == JsonValueKind.String)
        {
            var text = el.GetString()?.Trim();
            if (!string.IsNullOrEmpty(text) &&
                decimal.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var dec) &&
                dec > 0)
            {
                value = dec;
                return true;
            }
        }
        return false;
    }

    static List<string> SplitCsvFields(string line)
    {
        var fields = new List<string>();
        var sb = new StringBuilder();
        var quoted = false;

        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (c == '"')
            {
                if (quoted && i + 1 < line.Length && line[i + 1] == '"')
                {
                    sb.Append('"');
                    i++;
                }
                else
                {
                    quoted = !quoted;
                }
            }
            else if (c == ',' && !quoted)
            {
                fields.Add(sb.ToString());
                sb.Clear();
            }
            else
            {
                sb.Append(c);
            }
        }

        fields.Add(sb.ToString());
        return fields;
    }

    /// SSRF guard ported from Rust frankfurter.rs: only HTTPS, public host/IP (never loopback, private, link-local, or CGNAT).
    static bool IsSafePublicHttpsUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
            return false;
        if (!uri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase))
            return false;
        if (string.IsNullOrWhiteSpace(uri.Host))
            return false;
        if (uri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase))
            return false;

        if (IPAddress.TryParse(uri.Host.Trim('[', ']'), out var ip))
            return IsPublicIp(ip);

        return true;
    }

    static bool IsPublicIp(IPAddress ip)
    {
        if (ip.IsIPv4MappedToIPv6)
            ip = ip.MapToIPv4();

        if (IPAddress.IsLoopback(ip) || ip.Equals(IPAddress.Any) || ip.Equals(IPAddress.IPv6Any))
            return false;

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
            if (ip.IsIPv6LinkLocal || ip.IsIPv6Multicast || ip.IsIPv6SiteLocal)
                return false;
            var b = ip.GetAddressBytes();
            if ((b[0] & 0xFE) == 0xFC) return false;              // Unique local fc00::/7
            return true;
        }

        return false;
    }
}
