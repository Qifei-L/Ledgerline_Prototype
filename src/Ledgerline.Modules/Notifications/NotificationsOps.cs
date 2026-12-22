using System.Text;
using System.Text.Json;
using Ledgerline.Core.Events;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Ledgerline.Modules.Notifications;

public static class NotificationsEndpoints
{
    public static IEndpointRouteBuilder MapNotificationsEndpoints(this IEndpointRouteBuilder api)
    {
        var grp = api.MapGroup("/events").RequireAuthorization().WithTags("Events & Notifications");

        grp.MapGet("/recent", (string? eventType, string? domain, int? limit, IEventBus bus) =>
            Results.Ok(bus.GetRecentEvents(eventType, domain, limit ?? 50)));

        grp.MapGet("/stream", async (
            HttpContext ctx,
            IEventBus bus,
            string? eventType,
            int? maxEvents,
            double? heartbeatSeconds,
            CancellationToken ct) =>
        {
            var hb = TimeSpan.FromSeconds(Math.Clamp(heartbeatSeconds ?? 15.0, 0.05, 60.0));
            ctx.Response.StatusCode = StatusCodes.Status200OK;
            ctx.Response.ContentType = "text/event-stream; charset=utf-8";
            ctx.Response.Headers.CacheControl = "no-cache";
            ctx.Response.Headers["X-Accel-Buffering"] = "no";

            var (subId, reader) = bus.SubscribeStream();
            try
            {
                await ctx.Response.WriteAsync(": connected\n\n", Encoding.UTF8, ct);
                await ctx.Response.Body.FlushAsync(ct);

                var sent = 0;
                while (!ct.IsCancellationRequested)
                {
                    using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    timeoutCts.CancelAfter(hb);
                    EventEnvelope ev;
                    try
                    {
                        ev = await reader.ReadAsync(timeoutCts.Token);
                    }
                    catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                    {
                        await ctx.Response.WriteAsync(": keepalive\n\n", Encoding.UTF8, ct);
                        await ctx.Response.Body.FlushAsync(ct);
                        if (maxEvents.HasValue) break;
                        continue;
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }

                    if (!string.IsNullOrWhiteSpace(eventType) &&
                        !string.Equals(ev.EventType, eventType.Trim(), StringComparison.OrdinalIgnoreCase))
                        continue;

                    var json = JsonSerializer.Serialize(ev);
                    await ctx.Response.WriteAsync($"id: {ev.EventId}\nevent: {ev.EventType}\ndata: {json}\n\n", Encoding.UTF8, ct);
                    await ctx.Response.Body.FlushAsync(ct);
                    sent++;
                    if (maxEvents.HasValue && sent >= maxEvents.Value)
                        break;
                }
            }
            finally
            {
                bus.UnsubscribeStream(subId);
            }
        });

        return api;
    }
}
