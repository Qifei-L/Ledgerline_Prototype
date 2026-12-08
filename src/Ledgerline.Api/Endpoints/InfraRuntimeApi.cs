using Ledgerline.Application.Platform;
using Ledgerline.Domain.Abstractions;
using Ledgerline.Domain.Platform;
using Ledgerline.Prototypes.GeneralLedger;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;

namespace Ledgerline.Api.Endpoints;

public sealed record SetSecretReq(string Value);

public sealed record CreateBackupReq(bool Automatic = false, string? Notes = null);

public sealed record RestoreBackupReq(string Code, string Name);

public sealed record AssignBookRegionReq(string RegionCode, string? Shard = null, string? Notes = null);

public sealed record UpgradeDryRunReq(int? BookId = null, int? SimulatedFormat = null, GlSnapshot? Snapshot = null);

/// Minimal API endpoints for Data & Runtime Infrastructure management:
/// config, secrets, rolling logs, book time zones, snapshot backups, data residency, embedded PG, and upgrade codeunits.
public static class InfraRuntimeApi
{
    public static void MapInfraRuntimeApi(this WebApplication app)
    {
        var infra = app.MapGroup("/api/infra");

        // ============================================================
        // 1. Runtime Configuration (/api/infra/config)
        // ============================================================
        infra.MapGet("/config", (
            HttpContext http,
            IOptions<LedgerlineRuntimeOptions> options,
            AccessControlService access) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, PlatformHttp.ReadBookId(http), Permissions.SettingsRead);
                return options.Value.ToSafeSnapshot();
            }));

        // ============================================================
        // 2. Secrets Management (/api/infra/secrets)
        // ============================================================
        infra.MapGet("/secrets", (
            HttpContext http,
            ISecretProvider secrets,
            AccessControlService access) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                RequireSecretsAccess(access, uid);
                return secrets.ListMetadata();
            }));

        infra.MapPut("/secrets/{key}", (
            HttpContext http,
            string key,
            SetSecretReq req,
            ISecretProvider secrets,
            AccessControlService access) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                var actor = RequireSecretsAccess(access, uid);
                var meta = secrets.SetSecret(key, req.Value);
                access.Log(
                    actor,
                    null,
                    "secret.updated",
                    meta.Key,
                    $"更新运行时密钥 {meta.Key}（来源：{meta.Source}）",
                    true,
                    PlatformHttp.ClientIp(http));
                return meta;
            }));

        infra.MapDelete("/secrets/{key}", (
            HttpContext http,
            string key,
            ISecretProvider secrets,
            AccessControlService access) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                var actor = RequireSecretsAccess(access, uid);
                var deleted = secrets.DeleteSecret(key);
                if (deleted)
                {
                    access.Log(
                        actor,
                        null,
                        "secret.deleted",
                        key.Trim().ToUpperInvariant(),
                        $"删除加密内存库密钥 {key.Trim().ToUpperInvariant()}",
                        true,
                        PlatformHttp.ClientIp(http));
                }
                return new { ok = true, key = key.Trim().ToUpperInvariant(), deleted };
            }));

        // ============================================================
        // 3. Rolling Structured Logs (/api/infra/logs)
        // ============================================================
        infra.MapGet("/logs", (
            HttpContext http,
            IRuntimeLogStore logStore,
            AccessControlService access,
            string? level,
            string? category,
            int? limit) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, PlatformHttp.ReadBookId(http), Permissions.AuditRead);
                return logStore.Query(minLevel: level, categoryPrefix: category, limit: limit ?? 100);
            }));

        // ============================================================
        // 4. TimeZones & Book-Scoped Clock
        // ============================================================
        infra.MapGet("/timezones", (
            HttpContext http,
            IBookClock clock,
            AccessControlService access) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequireActiveUser(uid);
                return clock.ListCommonTimeZones();
            }));

        app.MapGet("/api/books/{bookId:int}/clock", (
            HttpContext http,
            int bookId,
            IBookClock clock,
            AccessControlService access) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.BooksRead);
                return clock.GetContext(bookId);
            }));

        // ============================================================
        // 5. Book Snapshot Backups & Isolated Restore
        // ============================================================
        app.MapGet("/api/books/{bookId:int}/backups", (
            HttpContext http,
            int bookId,
            IBackupService backups,
            AccessControlService access) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.BooksRead);
                return backups.ListBackups(bookId);
            }));

        app.MapPost("/api/books/{bookId:int}/backups", (
            HttpContext http,
            int bookId,
            CreateBackupReq? req,
            IBackupService backups) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return backups.CreateBackup(uid, bookId, req?.Automatic ?? false, req?.Notes);
            }, StatusCodes.Status201Created));

        infra.MapPost("/backups/{backupId}/restore", (
            HttpContext http,
            string backupId,
            RestoreBackupReq req,
            IBackupService backups) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return backups.RestoreAsNewBook(uid, backupId, req.Code, req.Name);
            }, StatusCodes.Status201Created));

        infra.MapDelete("/backups/{backupId}", (
            HttpContext http,
            string backupId,
            IBackupService backups) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                var deleted = backups.DeleteBackup(uid, backupId);
                if (!deleted)
                    throw new NotFoundDomainException($"备份不存在：{backupId}");
                return new { ok = true, backupId };
            }));

        // ============================================================
        // 6. Data Residency (/api/infra/residency + /api/books/{id}/residency)
        // ============================================================
        infra.MapGet("/residency/regions", (
            HttpContext http,
            IDataResidencyService residency,
            AccessControlService access) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequireActiveUser(uid);
                return residency.ListRegions();
            }));

        infra.MapGet("/residency/books", (
            HttpContext http,
            IDataResidencyService residency,
            AccessControlService access) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, null, Permissions.BooksRead);
                return residency.ListAssignments()
                    .Where(a => access.CanAccessBook(uid, a.BookId))
                    .ToList();
            }));

        app.MapPut("/api/books/{bookId:int}/residency", (
            HttpContext http,
            int bookId,
            AssignBookRegionReq req,
            IDataResidencyService residency) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return residency.AssignBookRegion(uid, bookId, req.RegionCode, req.Shard, req.Notes);
            }));

        // ============================================================
        // 7. Embedded PostgreSQL Status (/api/infra/embedded-pg/status)
        // ============================================================
        infra.MapGet("/embedded-pg/status", (
            HttpContext http,
            IEmbeddedDatabaseManager embeddedDb,
            AccessControlService access) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, PlatformHttp.ReadBookId(http), Permissions.SettingsRead);
                return embeddedDb.GetStatus();
            }));

        // ============================================================
        // 8. Data Upgrade Codeunits (/api/infra/upgrades)
        // ============================================================
        infra.MapGet("/upgrades/steps", (
            HttpContext http,
            ISnapshotUpgradeRunner upgrades,
            AccessControlService access) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequireActiveUser(uid);
                return new
                {
                    currentFormat = GlSnapshot.CurrentFormat,
                    steps = upgrades.ListSteps()
                };
            }));

        infra.MapPost("/upgrades/dry-run", (
            HttpContext http,
            UpgradeDryRunReq? req,
            ISnapshotUpgradeRunner upgrades,
            MultiBookManager books,
            AccessControlService access) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);

                if (req?.Snapshot != null)
                {
                    access.RequirePermission(uid, PlatformHttp.ReadBookId(http), Permissions.SettingsManage);
                    var provided = req.Snapshot;
                    if (req.SimulatedFormat is int simFmt)
                        provided.Format = simFmt;
                    return upgrades.Upgrade(provided, dryRun: true);
                }

                var (rec, gl) = books.ResolveBook(
                    req?.BookId ?? PlatformHttp.ReadBookId(http),
                    PlatformHttp.ReadBookCode(http));
                access.RequirePermission(uid, rec.Id, Permissions.SettingsManage);

                GlSnapshot snap;
                lock (gl)
                {
                    snap = gl.ToSnapshot();
                }

                if (req?.SimulatedFormat is int targetSimFmt)
                    snap.Format = targetSimFmt;

                return upgrades.Upgrade(snap, dryRun: true);
            }));
    }

    static UserAccount RequireSecretsAccess(AccessControlService access, int userId)
    {
        var user = access.RequireActiveUser(userId);
        if (!user.IsSuperAdmin && !access.HasPermission(userId, null, Permissions.SettingsManage))
            throw new ForbiddenDomainException("访问或修改运行时密钥需要超级管理员或 settings:manage 权限", Permissions.SettingsManage);
        return user;
    }
}
