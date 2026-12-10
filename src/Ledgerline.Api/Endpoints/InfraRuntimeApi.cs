using Ledgerline.Application.Platform;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace Ledgerline.Api.Endpoints;

/// Minimal API endpoints for Data & Runtime Infrastructure management:
/// config, secrets, rolling logs, book time zones, snapshot backups, data residency, embedded PG, and upgrade codeunits.
/// Authorization and audit are in InfraRuntimeApp; this only forwards.
public static class InfraRuntimeApi
{
    public static void MapInfraRuntimeApi(this WebApplication app)
    {
        var infra = app.MapGroup("/api/infra");

        // ============================================================
        // 1. Runtime Configuration (/api/infra/config)
        // ============================================================
        infra.MapGet("/config", (HttpContext http, InfraRuntimeApp rt) =>
            PlatformHttp.Run(() => rt.Config(PlatformHttp.RequireUserId(http), PlatformHttp.ReadBookId(http))));

        // ============================================================
        // 2. Secrets Management (/api/infra/secrets)
        // ============================================================
        infra.MapGet("/secrets", (HttpContext http, InfraRuntimeApp rt) =>
            PlatformHttp.Run(() => rt.Secrets(PlatformHttp.RequireUserId(http))));

        infra.MapPut("/secrets/{key}", (HttpContext http, string key, SetSecretReq req, InfraRuntimeApp rt) =>
            PlatformHttp.Run(() => rt.SetSecret(PlatformHttp.RequireUserId(http), key, req, PlatformHttp.ClientIp(http))));

        infra.MapDelete("/secrets/{key}", (HttpContext http, string key, InfraRuntimeApp rt) =>
            PlatformHttp.Run(() => rt.DeleteSecret(PlatformHttp.RequireUserId(http), key, PlatformHttp.ClientIp(http))));

        // ============================================================
        // 3. Rolling Structured Logs (/api/infra/logs)
        // ============================================================
        infra.MapGet("/logs", (HttpContext http, InfraRuntimeApp rt, string? level, string? category, int? limit) =>
            PlatformHttp.Run(() => rt.Logs(PlatformHttp.RequireUserId(http), PlatformHttp.ReadBookId(http), level, category, limit)));

        // ============================================================
        // 4. TimeZones & Book-Scoped Clock
        // ============================================================
        infra.MapGet("/timezones", (HttpContext http, InfraRuntimeApp rt) =>
            PlatformHttp.Run(() => rt.TimeZones(PlatformHttp.RequireUserId(http))));

        app.MapGet("/api/books/{bookId:int}/clock", (HttpContext http, int bookId, InfraRuntimeApp rt) =>
            PlatformHttp.Run(() => rt.Clock(PlatformHttp.RequireUserId(http), bookId)));

        // ============================================================
        // 5. Book Snapshot Backups & Isolated Restore
        // ============================================================
        app.MapGet("/api/books/{bookId:int}/backups", (HttpContext http, int bookId, InfraRuntimeApp rt) =>
            PlatformHttp.Run(() => rt.Backups(PlatformHttp.RequireUserId(http), bookId)));

        app.MapPost("/api/books/{bookId:int}/backups", (HttpContext http, int bookId, CreateBackupReq? req, InfraRuntimeApp rt) =>
            PlatformHttp.Run(() => rt.CreateBackup(PlatformHttp.RequireUserId(http), bookId, req, PlatformHttp.ClientIp(http)), StatusCodes.Status201Created));

        infra.MapPost("/backups/{backupId}/restore", (HttpContext http, string backupId, RestoreBackupReq req, InfraRuntimeApp rt) =>
            PlatformHttp.Run(() => rt.RestoreBackup(PlatformHttp.RequireUserId(http), backupId, req, PlatformHttp.ClientIp(http)), StatusCodes.Status201Created));

        infra.MapDelete("/backups/{backupId}", (HttpContext http, string backupId, InfraRuntimeApp rt) =>
            PlatformHttp.Run(() => rt.DeleteBackup(PlatformHttp.RequireUserId(http), backupId, PlatformHttp.ClientIp(http))));

        // ============================================================
        // 6. Data Residency (/api/infra/residency + /api/books/{id}/residency)
        // ============================================================
        infra.MapGet("/residency/regions", (HttpContext http, InfraRuntimeApp rt) =>
            PlatformHttp.Run(() => rt.ResidencyRegions(PlatformHttp.RequireUserId(http))));

        infra.MapGet("/residency/books", (HttpContext http, InfraRuntimeApp rt) =>
            PlatformHttp.Run(() => rt.ResidencyBooks(PlatformHttp.RequireUserId(http))));

        app.MapPut("/api/books/{bookId:int}/residency", (HttpContext http, int bookId, AssignBookRegionReq req, InfraRuntimeApp rt) =>
            PlatformHttp.Run(() => rt.AssignBookRegion(PlatformHttp.RequireUserId(http), bookId, req, PlatformHttp.ClientIp(http))));

        // ============================================================
        // 7. Embedded PostgreSQL Status (/api/infra/embedded-pg/status)
        // ============================================================
        infra.MapGet("/embedded-pg/status", (HttpContext http, InfraRuntimeApp rt) =>
            PlatformHttp.Run(() => rt.EmbeddedPg(PlatformHttp.RequireUserId(http), PlatformHttp.ReadBookId(http))));

        // ============================================================
        // 8. Data Upgrade Codeunits (/api/infra/upgrades)
        // ============================================================
        infra.MapGet("/upgrades/steps", (HttpContext http, InfraRuntimeApp rt) =>
            PlatformHttp.Run(() => rt.UpgradeSteps(PlatformHttp.RequireUserId(http))));

        infra.MapPost("/upgrades/dry-run", (HttpContext http, UpgradeDryRunReq? req, InfraRuntimeApp rt) =>
            PlatformHttp.Run(() => rt.UpgradeDryRun(
                PlatformHttp.RequireUserId(http),
                PlatformHttp.ReadBookId(http),
                PlatformHttp.ReadBookCode(http),
                req,
                PlatformHttp.ClientIp(http))));
    }
}
