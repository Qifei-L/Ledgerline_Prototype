using System.Diagnostics;
using Ledgerline.Domain.Abstractions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Ledgerline.Api.Platform;

// ============================================================
// ASP.NET Core Telemetry Middleware
// ============================================================

/// ASP.NET Core middleware measuring every HTTP request with Stopwatch, maintaining in-flight gauge,
/// and feeding normalized route metrics into ITelemetryCollector.
public sealed class TelemetryMiddleware(RequestDelegate next, ITelemetryCollector telemetry)
{
    public async Task InvokeAsync(HttpContext context)
    {
        telemetry.IncrementInFlight();
        var startTs = Stopwatch.GetTimestamp();
        var statusCode = StatusCodes.Status200OK;
        string? errorDetail = null;

        try
        {
            await next(context);
            statusCode = context.Response.StatusCode;
        }
        catch (Exception ex)
        {
            statusCode = StatusCodes.Status500InternalServerError;
            errorDetail = $"{ex.GetType().Name}: {ex.Message}";
            throw;
        }
        finally
        {
            var elapsedMs = Stopwatch.GetElapsedTime(startTs).TotalMilliseconds;
            telemetry.DecrementInFlight();
            var route = ResolveRouteTemplate(context);
            telemetry.RecordRequest(context.Request.Method, route, statusCode, elapsedMs, errorDetail);
        }
    }

    static string ResolveRouteTemplate(HttpContext context)
    {
        if (context.GetEndpoint() is RouteEndpoint routeEndpoint
            && !string.IsNullOrWhiteSpace(routeEndpoint.RoutePattern.RawText))
        {
            return "/" + routeEndpoint.RoutePattern.RawText.TrimStart('/');
        }

        var path = context.Request.Path.Value;
        return string.IsNullOrWhiteSpace(path) ? "/" : path;
    }
}

/// Extension method for registering TelemetryMiddleware in the ASP.NET Core request pipeline.
public static class TelemetryMiddlewareExtensions
{
    public static IApplicationBuilder UseLedgerlineTelemetry(this IApplicationBuilder app) =>
        app.UseMiddleware<TelemetryMiddleware>();
}
