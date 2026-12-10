using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Ledgerline.Domain.Abstractions;
using Ledgerline.Domain.Platform;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Hosting;

namespace Ledgerline.Infrastructure.Governance;

// ============================================================
// 1. Webhooks (HMAC-SHA256 Signed Delivery + Event Bus Subscriber)
// ============================================================

/// Thread-safe in-memory webhook subscription registry and HMAC-SHA256 delivery engine
/// with wildcard event pattern matching, URL safety validation, 5-second timeout, and delivery logs.
public sealed class InMemoryWebhookService : IWebhookService, IDisposable
{
    public const string SignatureHeaderName = "X-Ledgerline-Signature";
    public const string EventHeaderName = "X-Ledgerline-Event";
    public const string DeliveryHeaderName = "X-Ledgerline-Delivery";
    public const string TimestampHeaderName = "X-Ledgerline-Timestamp";
    public const int MaxDeliveryLogs = 2000;

    static readonly TimeSpan DeliveryTimeout = TimeSpan.FromSeconds(5);
    static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    readonly object _lock = new();
    /// Where subscriptions and delivery records are kept: in memory by default; in postgres mode replaced by tables of the management database.
    readonly IWebhookStore _store;

    readonly HttpClient _httpClient;
    readonly bool _ownsHttpClient;
    readonly ILogger<InMemoryWebhookService>? _logger;
    readonly IDisposable? _eventSubscription;

    int _disposed;

    public InMemoryWebhookService(
        IDomainEventBus? eventBus = null,
        HttpClient? httpClient = null,
        ILogger<InMemoryWebhookService>? logger = null,
        IWebhookStore? store = null)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _logger = logger;

        if (httpClient != null)
        {
            _httpClient = httpClient;
            _ownsHttpClient = false;
        }
        else
        {
            _httpClient = new HttpClient { Timeout = DeliveryTimeout };
            _ownsHttpClient = true;
        }

        if (eventBus != null)
            _eventSubscription = eventBus.Subscribe(HandleDomainEventAsync);
    }

    public IReadOnlyList<WebhookSubscription> ListSubscriptions(int bookId)
    {
        ValidateBookId(bookId);
        lock (_lock)
            return _store.ListSubscriptions(bookId);
    }

    public WebhookSubscription CreateSubscription(
        int bookId,
        int actorUserId,
        string name,
        string targetUrl,
        IEnumerable<string> eventPatterns,
        string? secret = null,
        bool active = true)
    {
        ValidateBookId(bookId);
        var normalizedName = NormalizeRequired(name, L.T("Webhook name"));
        var normalizedUrl = ValidateTargetUrl(targetUrl);
        var patterns = NormalizePatterns(eventPatterns);
        var resolvedSecret = string.IsNullOrWhiteSpace(secret)
            ? GenerateSecret()
            : secret.Trim();

        lock (_lock)
        {
            var model = new WebhookSubscription
            {
                BookId = bookId,
                Name = normalizedName,
                TargetUrl = normalizedUrl,
                EventPatterns = patterns,
                SecretMasked = MaskSecret(resolvedSecret),
                Active = active,
                CreatedAtUtc = DateTime.UtcNow,
                CreatedByUserId = actorUserId > 0 ? actorUserId : null
            };

            return _store.AddSubscription(model, resolvedSecret);
        }
    }

    public WebhookSubscription UpdateSubscription(
        int bookId,
        int subscriptionId,
        string? name = null,
        string? targetUrl = null,
        IEnumerable<string>? eventPatterns = null,
        string? secret = null,
        bool? active = null)
    {
        ValidateBookId(bookId);

        lock (_lock)
        {
            if (_store.FindSubscription(subscriptionId) is not { } stored || stored.Model.BookId != bookId)
                throw new NotFoundDomainException(L.T("Webhook subscription does not exist: #{0}", subscriptionId));

            var model = stored.Model;
            var rawSecret = stored.RawSecret;

            if (name != null)
                model.Name = NormalizeRequired(name, L.T("Webhook name"));

            if (targetUrl != null)
                model.TargetUrl = ValidateTargetUrl(targetUrl);

            if (eventPatterns != null)
                model.EventPatterns = NormalizePatterns(eventPatterns);

            if (secret != null)
            {
                var trimmed = secret.Trim();
                if (trimmed.Length < 8)
                    throw new ArgumentException(L.T("The webhook signing secret must be at least 8 characters long"));
                rawSecret = trimmed;
                model.SecretMasked = MaskSecret(trimmed);
            }

            if (active.HasValue)
                model.Active = active.Value;

            _store.SaveSubscription(model, rawSecret);
            return model.Clone();
        }
    }

    public bool DeleteSubscription(int bookId, int subscriptionId)
    {
        ValidateBookId(bookId);
        lock (_lock)
        {
            if (_store.FindSubscription(subscriptionId) is not { } stored || stored.Model.BookId != bookId)
                return false;
            return _store.DeleteSubscription(subscriptionId);
        }
    }

    public async Task<IReadOnlyList<WebhookDeliveryLog>> DispatchEventAsync(DomainEvent domainEvent, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(domainEvent);

        var eventType = domainEvent.EventType?.Trim() ?? "";
        if (eventType.Length == 0)
            return [];

        List<(WebhookSubscription Model, string Secret)> matched;
        lock (_lock)
        {
            matched = _store.ActiveSubscriptions(domainEvent.BookId)
                .Where(s => s.Model.EventPatterns.Any(p => MatchesPattern(eventType, p)))
                .Select(s => (s.Model, s.RawSecret))
                .ToList();
        }

        if (matched.Count == 0)
            return [];

        var tasks = matched.Select(target =>
            DeliverOneAsync(target.Model, target.Secret, domainEvent, dryRun: false, ct));

        var results = await Task.WhenAll(tasks).ConfigureAwait(false);
        return results;
    }

    public async Task<WebhookDeliveryLog> SendTestAsync(
        int bookId,
        int subscriptionId,
        bool dryRun = false,
        CancellationToken ct = default)
    {
        ValidateBookId(bookId);

        WebhookSubscription model;
        string secret;
        lock (_lock)
        {
            if (_store.FindSubscription(subscriptionId) is not { } stored || stored.Model.BookId != bookId)
                throw new NotFoundDomainException(L.T("Webhook subscription does not exist: #{0}", subscriptionId));

            model = stored.Model;
            secret = stored.RawSecret;
        }

        var testEvent = new DomainEvent
        {
            Id = 0,
            EventType = "webhook.test",
            BookId = bookId,
            EntityType = nameof(WebhookSubscription),
            EntityId = subscriptionId.ToString(),
            PayloadJson = JsonSerializer.Serialize(new
            {
                ping = true,
                subscriptionId,
                subscriptionName = model.Name,
                dryRun,
                sentAtUtc = DateTime.UtcNow
            }, JsonOpts),
            OccurredAtUtc = DateTime.UtcNow
        };

        return await DeliverOneAsync(model, secret, testEvent, dryRun, ct).ConfigureAwait(false);
    }

    public IReadOnlyList<WebhookDeliveryLog> ListDeliveries(int bookId, int? subscriptionId = null, int limit = 100)
    {
        ValidateBookId(bookId);
        var take = Math.Clamp(limit, 1, 500);

        lock (_lock)
            return _store.ListDeliveries(bookId, subscriptionId, take);
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
            return;

        _eventSubscription?.Dispose();
        if (_ownsHttpClient)
            _httpClient.Dispose();
    }

    // ---------- Delivery & Signing Helpers ----------

    async Task HandleDomainEventAsync(DomainEvent ev, CancellationToken ct)
    {
        // Guard against recursive dispatch on webhook internal events
        if (ev.EventType.StartsWith("webhook.", StringComparison.OrdinalIgnoreCase))
            return;

        try
        {
            await DispatchEventAsync(ev, ct).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "Unhandled exception dispatching webhooks for event {EventType} (#{EventId})",
                ev.EventType, ev.Id);
        }
    }

    async Task<WebhookDeliveryLog> DeliverOneAsync(
        WebhookSubscription sub,
        string rawSecret,
        DomainEvent ev,
        bool dryRun,
        CancellationToken ct)
    {
        var deliveryId = _store.NextDeliveryId();
        var attemptedAtUtc = DateTime.UtcNow;
        var timestampUnix = new DateTimeOffset(attemptedAtUtc).ToUnixTimeSeconds();

        object? parsedData = null;
        if (!string.IsNullOrWhiteSpace(ev.PayloadJson))
        {
            try
            {
                parsedData = JsonSerializer.Deserialize<JsonElement>(ev.PayloadJson);
            }
            catch
            {
                parsedData = ev.PayloadJson;
            }
        }

        var bodyJson = JsonSerializer.Serialize(new
        {
            deliveryId,
            eventId = ev.Id,
            eventType = ev.EventType,
            bookId = ev.BookId,
            entityType = ev.EntityType,
            entityId = ev.EntityId,
            occurredAtUtc = ev.OccurredAtUtc,
            data = parsedData
        }, JsonOpts);

        var signature = ComputeSignature(rawSecret, bodyJson);

        if (dryRun)
        {
            var simulated = new WebhookDeliveryLog
            {
                Id = deliveryId,
                SubscriptionId = sub.Id,
                BookId = sub.BookId,
                EventId = ev.Id,
                EventType = ev.EventType,
                TargetUrl = sub.TargetUrl,
                RequestSignature = signature,
                StatusCode = (int)HttpStatusCode.OK,
                Success = true,
                DurationMs = 0,
                Error = null,
                AttemptedAtUtc = attemptedAtUtc
            };
            RecordDelivery(simulated);
            return simulated.Clone();
        }

        var startTs = Stopwatch.GetTimestamp();
        int? statusCode = null;
        var success = false;
        string? error = null;

        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, sub.TargetUrl)
            {
                Content = new StringContent(bodyJson, Encoding.UTF8, "application/json")
            };
            req.Headers.TryAddWithoutValidation(SignatureHeaderName, signature);
            req.Headers.TryAddWithoutValidation(EventHeaderName, ev.EventType);
            req.Headers.TryAddWithoutValidation(DeliveryHeaderName, deliveryId.ToString());
            req.Headers.TryAddWithoutValidation(TimestampHeaderName, timestampUnix.ToString());

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(DeliveryTimeout);

            using var resp = await _httpClient.SendAsync(req, timeoutCts.Token).ConfigureAwait(false);
            statusCode = (int)resp.StatusCode;
            success = statusCode is >= 200 and < 300;
            if (!success)
                error = $"HTTP {statusCode} {resp.ReasonPhrase}";
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            error = L.T("Request timed out (more than {0:0} seconds)", DeliveryTimeout.TotalSeconds);
        }
        catch (HttpRequestException ex)
        {
            error = L.T("Network request failed: {0}", ex.Message);
        }
        catch (Exception ex)
        {
            error = $"{ex.GetType().Name}: {ex.Message}";
        }

        var elapsedMs = Math.Round(Stopwatch.GetElapsedTime(startTs).TotalMilliseconds, 2);
        var entry = new WebhookDeliveryLog
        {
            Id = deliveryId,
            SubscriptionId = sub.Id,
            BookId = sub.BookId,
            EventId = ev.Id,
            EventType = ev.EventType,
            TargetUrl = sub.TargetUrl,
            RequestSignature = signature,
            StatusCode = statusCode,
            Success = success,
            DurationMs = elapsedMs,
            Error = error,
            AttemptedAtUtc = attemptedAtUtc
        };

        RecordDelivery(entry);
        return entry.Clone();
    }

    void RecordDelivery(WebhookDeliveryLog log)
    {
        lock (_lock)
            _store.AddDelivery(log, MaxDeliveryLogs);
    }

    public static string ComputeSignature(string secret, string payload)
    {
        var keyBytes = Encoding.UTF8.GetBytes(secret);
        var payloadBytes = Encoding.UTF8.GetBytes(payload);
        var mac = HMACSHA256.HashData(keyBytes, payloadBytes);
        return "sha256=" + Convert.ToHexString(mac).ToLowerInvariant();
    }

    /// Wildcard event pattern matcher supporting '*' (e.g., "*", "book.*", "approval.*", "doc.posted").
    public static bool MatchesPattern(string eventType, string pattern)
    {
        if (string.IsNullOrWhiteSpace(eventType) || string.IsNullOrWhiteSpace(pattern))
            return false;

        var text = eventType.Trim().ToLowerInvariant();
        var pat = pattern.Trim().ToLowerInvariant();
        if (pat == "*")
            return true;

        int ti = 0, pi = 0, starIdx = -1, matchIdx = 0;
        while (ti < text.Length)
        {
            if (pi < pat.Length && (pat[pi] == '?' || pat[pi] == text[ti]))
            {
                ti++;
                pi++;
            }
            else if (pi < pat.Length && pat[pi] == '*')
            {
                starIdx = pi;
                matchIdx = ti;
                pi++;
            }
            else if (starIdx != -1)
            {
                pi = starIdx + 1;
                matchIdx++;
                ti = matchIdx;
            }
            else
            {
                return false;
            }
        }

        while (pi < pat.Length && pat[pi] == '*')
            pi++;

        return pi == pat.Length;
    }

    public static string ValidateTargetUrl(string targetUrl)
    {
        var raw = NormalizeRequired(targetUrl, L.T("Target callback address (TargetUrl)"));
        if (!Uri.TryCreate(raw, UriKind.Absolute, out var uri))
            throw new ArgumentException(L.T("Invalid webhook URL: {0}", raw));

        if (!uri.Scheme.Equals(Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
            && !uri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException(L.T("The webhook URL only supports the http or https protocol"));
        }

        if (!string.IsNullOrEmpty(uri.UserInfo))
            throw new ArgumentException(L.T("The webhook URL cannot contain plain-text credentials (userinfo)"));

        var host = uri.DnsSafeHost.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(host))
            throw new ArgumentException(L.T("The webhook URL has no valid host name"));

        // Block cloud metadata & link-local SSRF addresses while permitting localhost/dev endpoints
        if (host is "metadata.google.internal" or "metadata.azure.internal" or "169.254.169.254" or "0.0.0.0" or "::")
            throw new ArgumentException(L.T("For security reasons, webhooks cannot be registered for reserved addresses: {0}", host));

        if (IPAddress.TryParse(host, out var ip))
        {
            if (ip.Equals(IPAddress.Any) || ip.Equals(IPAddress.IPv6Any))
                throw new ArgumentException(L.T("For security reasons, webhooks cannot be registered for unspecified addresses: {0}", host));

            if (ip.IsIPv6LinkLocal)
                throw new ArgumentException(L.T("For security reasons, webhooks cannot be registered for link-local addresses: {0}", host));

            var bytes = ip.GetAddressBytes();
            if (bytes.Length == 4 && bytes[0] == 169 && bytes[1] == 254)
                throw new ArgumentException(L.T("For security reasons, webhooks cannot be registered for link-local/metadata addresses: {0}", host));
        }

        return uri.ToString();
    }

    static List<string> NormalizePatterns(IEnumerable<string> patterns)
    {
        ArgumentNullException.ThrowIfNull(patterns);
        var normalized = patterns
            .Select(p => p?.Trim() ?? "")
            .Where(p => p.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (normalized.Count == 0)
            throw new ArgumentException(L.T("At least one event subscription pattern is required (such as book.*, doc.posted, approval.* or *)"));

        return normalized;
    }

    static string GenerateSecret()
    {
        var bytes = RandomNumberGenerator.GetBytes(24);
        return "whsec_" + Convert.ToHexString(bytes).ToLowerInvariant();
    }

    static string MaskSecret(string secret)
    {
        if (string.IsNullOrEmpty(secret))
            return "";
        if (secret.Length <= 8)
            return "****";
        return $"{secret[..4]}****{secret[^4..]}";
    }

    static string NormalizeRequired(string? value, string label)
    {
        var v = value?.Trim() ?? "";
        if (v.Length == 0)
            throw new ArgumentException(L.T("{0} cannot be empty", label));
        return v;
    }

    static void ValidateBookId(int bookId)
    {
        if (bookId <= 0)
            throw new ArgumentException(L.T("The book identifier (BookId) must be a positive integer"));
    }
}

// ============================================================
// 2. Telemetry Collector (Lock-Free Counters + Per-Route Window + Slow Ops Ring)
// ============================================================

/// Low-overhead in-memory telemetry collector computing per-route Avg/P95/Max latency
/// using bounded circular sample windows and tracking slow (>= 500ms) or failing (5xx / error) operations.
public sealed class InMemoryTelemetryCollector : ITelemetryCollector
{
    public const double SlowThresholdMs = 500.0;
    public const int SampleWindowSize = 512;
    public const int MaxSlowOperations = 500;

    readonly ConcurrentDictionary<string, RouteBucket> _buckets = new(StringComparer.OrdinalIgnoreCase);

    readonly object _slowLock = new();
    readonly SlowOperationEntry?[] _slowRing = new SlowOperationEntry?[MaxSlowOperations];
    int _slowHead;
    int _slowCount;

    long _startedAtTicks = NowUtc().Ticks;
    long _totalRequests;
    long _totalErrors;
    long _totalDurationMicros;
    int _inFlight;
    long _nextSlowId;

    /// Where the state is kept: the request path only updates memory; it is read once at startup, and after that the background timer (TelemetryFlushWorker) calls Flush to write the whole thing back.
    readonly ITelemetryStore _store;
    readonly ILogger<InMemoryTelemetryCollector>? _logger;
    readonly object _flushLock = new();
    string? _lastFlushedSignature;

    public InMemoryTelemetryCollector(ITelemetryStore? store = null, ILogger<InMemoryTelemetryCollector>? logger = null)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _logger = logger;
        if (!_store.IsPersistent) return;
        try
        {
            if (_store.Load() is { } saved)
            {
                Restore(saved);
                _lastFlushedSignature = Signature(saved);
            }
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "Telemetry state could not be loaded; starting empty");
        }
    }

    /// Time is taken to the microsecond: the database's timestamptz only has microseconds, so what is stored and read back is exactly the same as in memory.
    static DateTime NowUtc() => new(DateTime.UtcNow.Ticks / 10 * 10, DateTimeKind.Utc);

    public void RecordRequest(string method, string route, int statusCode, double durationMs, string? errorDetail = null)
    {
        var safeDuration = double.IsFinite(durationMs) && durationMs >= 0 ? durationMs : 0;
        var isError = statusCode >= 500;
        var now = NowUtc();

        var normalizedMethod = string.IsNullOrWhiteSpace(method) ? "UNKNOWN" : method.Trim().ToUpperInvariant();
        var normalizedRoute = NormalizeRoute(route);
        var routeKey = $"{normalizedMethod} {normalizedRoute}";

        Interlocked.Increment(ref _totalRequests);
        if (isError)
            Interlocked.Increment(ref _totalErrors);
        Interlocked.Add(ref _totalDurationMicros, (long)(safeDuration * 1000.0));

        var bucket = _buckets.GetOrAdd(routeKey, _ => new RouteBucket());
        bucket.Record(safeDuration, isError, now);

        if (safeDuration >= SlowThresholdMs || isError)
        {
            AppendSlowOperation(new SlowOperationEntry(
                Id: Interlocked.Increment(ref _nextSlowId),
                Operation: routeKey,
                Route: normalizedRoute,
                StatusCode: statusCode,
                DurationMs: Math.Round(safeDuration, 2),
                IsError: isError,
                Detail: string.IsNullOrWhiteSpace(errorDetail)
                    ? (isError ? $"HTTP {statusCode}" : $"Slow request (>= {SlowThresholdMs:0}ms)")
                    : errorDetail.Trim(),
                TimestampUtc: now));
        }
    }

    public void RecordOperation(string operation, double durationMs, bool isError = false, string? route = null, string? detail = null)
    {
        var opName = string.IsNullOrWhiteSpace(operation) ? "unnamed" : operation.Trim();
        var safeDuration = double.IsFinite(durationMs) && durationMs >= 0 ? durationMs : 0;
        var now = NowUtc();

        var bucketKey = $"OP {opName}";
        var bucket = _buckets.GetOrAdd(bucketKey, _ => new RouteBucket());
        bucket.Record(safeDuration, isError, now);

        if (safeDuration >= SlowThresholdMs || isError)
        {
            AppendSlowOperation(new SlowOperationEntry(
                Id: Interlocked.Increment(ref _nextSlowId),
                Operation: opName,
                Route: string.IsNullOrWhiteSpace(route) ? null : route.Trim(),
                StatusCode: null,
                DurationMs: Math.Round(safeDuration, 2),
                IsError: isError,
                Detail: string.IsNullOrWhiteSpace(detail)
                    ? (isError ? "Operation failed" : $"Slow operation (>= {SlowThresholdMs:0}ms)")
                    : detail.Trim(),
                TimestampUtc: now));
        }
    }

    public void IncrementInFlight() => Interlocked.Increment(ref _inFlight);

    public void DecrementInFlight()
    {
        while (true)
        {
            var current = Volatile.Read(ref _inFlight);
            if (current <= 0)
                return;
            if (Interlocked.CompareExchange(ref _inFlight, current - 1, current) == current)
                return;
        }
    }

    public TelemetryOverview GetOverview()
    {
        var startedAtUtc = new DateTime(Interlocked.Read(ref _startedAtTicks), DateTimeKind.Utc);
        var totalReq = Interlocked.Read(ref _totalRequests);
        var totalErr = Interlocked.Read(ref _totalErrors);
        var totalMicros = Interlocked.Read(ref _totalDurationMicros);
        var inFlight = Volatile.Read(ref _inFlight);
        var overallAvgMs = totalReq > 0
            ? Math.Round(totalMicros / 1000.0 / totalReq, 2)
            : 0.0;

        var endpoints = _buckets
            .Select(kv => kv.Value.Snapshot(kv.Key))
            .OrderByDescending(e => e.TotalCount)
            .ThenBy(e => e.RouteKey, StringComparer.OrdinalIgnoreCase)
            .ToList();

        List<SlowOperationEntry> slowOps;
        lock (_slowLock)
        {
            slowOps = new List<SlowOperationEntry>(_slowCount);
            for (var i = 0; i < _slowCount; i++)
            {
                var idx = (_slowHead - 1 - i + MaxSlowOperations) % MaxSlowOperations;
                var item = _slowRing[idx];
                if (item != null)
                    slowOps.Add(item);
            }
        }

        return new TelemetryOverview(
            startedAtUtc,
            totalReq,
            totalErr,
            inFlight,
            overallAvgMs,
            endpoints,
            slowOps);
    }

    public void Reset()
    {
        Interlocked.Exchange(ref _startedAtTicks, NowUtc().Ticks);
        Interlocked.Exchange(ref _totalRequests, 0);
        Interlocked.Exchange(ref _totalErrors, 0);
        Interlocked.Exchange(ref _totalDurationMicros, 0);
        _buckets.Clear();

        lock (_slowLock)
        {
            Array.Clear(_slowRing, 0, _slowRing.Length);
            _slowHead = 0;
            _slowCount = 0;
        }
    }

    /// Write the current state to the store (when the store does not persist, nothing is done). If there has been no new request / operation since the last save it is skipped;
    /// a failed write is only logged and tried again in the next round, never thrown outward - it never runs on the request path.
    public void Flush()
    {
        if (!_store.IsPersistent) return;
        lock (_flushLock)
        {
            try
            {
                var state = Snapshot();
                var signature = Signature(state);
                if (signature == _lastFlushedSignature) return;
                _store.Save(state);
                _lastFlushedSignature = signature;
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex, "Telemetry state could not be saved; will retry at the next flush");
            }
        }
    }

    /// A copy of the whole current state (each route and the slow-operation ring are read under their own lock, without blocking requests).
    TelemetryState Snapshot()
    {
        var routes = _buckets.Select(kv => kv.Value.Export(kv.Key)).ToList();

        List<SlowOperationEntry> slowOps;
        lock (_slowLock)
        {
            slowOps = new List<SlowOperationEntry>(_slowCount);
            for (var i = _slowCount - 1; i >= 0; i--)
            {
                var item = _slowRing[(_slowHead - 1 - i + MaxSlowOperations) % MaxSlowOperations];
                if (item != null)
                    slowOps.Add(item);
            }
        }

        return new TelemetryState(
            new DateTime(Interlocked.Read(ref _startedAtTicks), DateTimeKind.Utc),
            Interlocked.Read(ref _totalRequests),
            Interlocked.Read(ref _totalErrors),
            Interlocked.Read(ref _totalDurationMicros),
            Interlocked.Read(ref _nextSlowId),
            routes,
            slowOps);
    }

    /// The fingerprint used to judge "whether it has changed since the last save": start time, total, slow operation number, sum of the accumulated counts of all routes.
    static string Signature(TelemetryState s) =>
        $"{s.StartedAtUtc.Ticks}|{s.TotalRequests}|{s.TotalErrors}|{s.NextSlowId}|{s.Routes.Count}|{s.Routes.Sum(r => r.TotalCount)}|{s.SlowOperations.Count}";

    /// At startup load the state read back into memory (only called in the constructor, when there are no requests yet).
    void Restore(TelemetryState s)
    {
        Interlocked.Exchange(ref _startedAtTicks, s.StartedAtUtc.Ticks);
        Interlocked.Exchange(ref _totalRequests, s.TotalRequests);
        Interlocked.Exchange(ref _totalErrors, s.TotalErrors);
        Interlocked.Exchange(ref _totalDurationMicros, s.TotalDurationMicros);
        Interlocked.Exchange(ref _nextSlowId, s.NextSlowId);

        foreach (var r in s.Routes)
            _buckets[r.RouteKey] = RouteBucket.From(r);
        foreach (var entry in s.SlowOperations.TakeLast(MaxSlowOperations))
            AppendSlowOperation(entry);
    }

    void AppendSlowOperation(SlowOperationEntry entry)
    {
        lock (_slowLock)
        {
            _slowRing[_slowHead] = entry;
            _slowHead = (_slowHead + 1) % MaxSlowOperations;
            if (_slowCount < MaxSlowOperations)
                _slowCount++;
        }
    }

    static string NormalizeRoute(string? route)
    {
        var r = route?.Trim() ?? "";
        if (r.Length == 0)
            return "/";
        return r.StartsWith('/') ? r : "/" + r;
    }

    sealed class RouteBucket
    {
        readonly object _lock = new();
        readonly double[] _samples = new double[SampleWindowSize];
        int _sampleHead;
        int _sampleCount;
        long _totalCount;
        long _errorCount;
        double _totalDurationMs;
        double _maxMs;
        DateTime _lastSeenUtc = DateTime.UtcNow;

        /// Rebuild from the saved state (samples from old to new, put at the front of the ring window, and the next one is written after them).
        public static RouteBucket From(TelemetryRouteState s)
        {
            var b = new RouteBucket
            {
                _totalCount = s.TotalCount,
                _errorCount = s.ErrorCount,
                _totalDurationMs = s.TotalDurationMs,
                _maxMs = s.MaxMs,
                _lastSeenUtc = s.LastSeenUtc
            };
            var samples = s.Samples.Length > SampleWindowSize ? s.Samples[^SampleWindowSize..] : s.Samples;
            Array.Copy(samples, b._samples, samples.Length);
            b._sampleCount = samples.Length;
            b._sampleHead = samples.Length % SampleWindowSize;
            return b;
        }

        /// A copy of the accumulated numbers and samples (from old to new).
        public TelemetryRouteState Export(string routeKey)
        {
            lock (_lock)
            {
                var samples = new double[_sampleCount];
                var first = (_sampleHead - _sampleCount + SampleWindowSize) % SampleWindowSize;
                for (var i = 0; i < _sampleCount; i++)
                    samples[i] = _samples[(first + i) % SampleWindowSize];
                return new TelemetryRouteState(routeKey, _totalCount, _errorCount, _totalDurationMs, _maxMs, _lastSeenUtc, samples);
            }
        }

        public void Record(double durationMs, bool isError, DateTime timestampUtc)
        {
            lock (_lock)
            {
                _totalCount++;
                if (isError)
                    _errorCount++;
                _totalDurationMs += durationMs;
                if (durationMs > _maxMs)
                    _maxMs = durationMs;
                _lastSeenUtc = timestampUtc;

                _samples[_sampleHead] = durationMs;
                _sampleHead = (_sampleHead + 1) % SampleWindowSize;
                if (_sampleCount < SampleWindowSize)
                    _sampleCount++;
            }
        }

        public EndpointMetricSnapshot Snapshot(string routeKey)
        {
            long total;
            long errors;
            double totalMs;
            double maxMs;
            DateTime lastSeen;
            double[] copy;

            lock (_lock)
            {
                total = _totalCount;
                errors = _errorCount;
                totalMs = _totalDurationMs;
                maxMs = _maxMs;
                lastSeen = _lastSeenUtc;
                copy = new double[_sampleCount];
                Array.Copy(_samples, copy, _sampleCount);
            }

            var avgMs = total > 0 ? Math.Round(totalMs / total, 2) : 0.0;
            var p95Ms = Math.Round(ComputePercentile(copy, 0.95), 2);
            return new EndpointMetricSnapshot(
                routeKey,
                total,
                errors,
                avgMs,
                p95Ms,
                Math.Round(maxMs, 2),
                lastSeen);
        }

        static double ComputePercentile(double[] values, double percentile)
        {
            if (values.Length == 0)
                return 0.0;

            Array.Sort(values);
            if (values.Length == 1)
                return values[0];

            var rank = percentile * (values.Length - 1);
            var lower = (int)Math.Floor(rank);
            var upper = (int)Math.Ceiling(rank);
            if (lower == upper)
                return values[lower];

            var weight = rank - lower;
            return values[lower] + (values[upper] - values[lower]) * weight;
        }
    }
}

/// Hosted worker that writes the telemetry collector's state to its store every 60 seconds (write-behind),
/// and once more on graceful shutdown. A failed flush is logged by the collector and retried at the next tick.
public sealed class TelemetryFlushWorker(InMemoryTelemetryCollector collector) : BackgroundService
{
    public static readonly TimeSpan FlushInterval = TimeSpan.FromSeconds(60);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(FlushInterval);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
                collector.Flush();
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normal graceful shutdown
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken).ConfigureAwait(false);
        collector.Flush();
    }
}
