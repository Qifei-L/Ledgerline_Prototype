using Ledgerline.Domain.Abstractions;
using Ledgerline.Domain.Platform;
using Ledgerline.Prototypes.GeneralLedger;

namespace Ledgerline.Application.Platform;

// ---------- Request DTOs（原在 API 里，挪到应用层，API 只转发） ----------

public sealed record SetSecretReq(string Value);

public sealed record CreateBackupReq(bool Automatic = false, string? Notes = null);

public sealed record RestoreBackupReq(string Code, string Name);

public sealed record AssignBookRegionReq(string RegionCode, string? Shard = null, string? Notes = null);

public sealed record UpgradeDryRunReq(int? BookId = null, int? SimulatedFormat = null, GlSnapshot? Snapshot = null);

/// 运行配置、密钥、运行日志、时区、备份、数据驻留、内嵌 PG、升级预演的应用层入口：授权和审计在这里做，API 只转发。
/// 这些多数不属于某一个账套（账套可选），在这里直接查用户和权限；要读账套内容的（升级预演）经统一入口。
public sealed class InfraRuntimeApp(
    AccessControlService access,
    BookCommandExecutor exec,
    MultiBookManager books,
    LedgerlineRuntimeOptions runtimeOptions,
    ISecretProvider secrets,
    IRuntimeLogStore logStore,
    IBookClock clock,
    IBackupService backups,
    IDataResidencyService residency,
    IEmbeddedDatabaseManager embeddedDb,
    ISnapshotUpgradeRunner upgrades)
{
    // ---------- 运行配置 ----------

    public RuntimeConfigSnapshot Config(int userId, int? bookId)
    {
        access.RequirePermission(userId, bookId, Permissions.SettingsRead);
        return runtimeOptions.ToSafeSnapshot();
    }

    // ---------- 运行时密钥 ----------

    public IReadOnlyList<SecretMetadata> Secrets(int userId)
    {
        RequireSecretsAccess(userId);
        return secrets.ListMetadata();
    }

    public SecretMetadata SetSecret(int userId, string key, SetSecretReq req, string? ip)
    {
        var actor = RequireSecretsAccess(userId);
        var meta = secrets.SetSecret(key, req.Value);
        access.Log(
            actor,
            null,
            "secret.updated",
            meta.Key,
            $"更新运行时密钥 {meta.Key}（来源：{meta.Source}）",
            true,
            ip);
        return meta;
    }

    public object DeleteSecret(int userId, string key, string? ip)
    {
        var actor = RequireSecretsAccess(userId);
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
                ip);
        }
        return new { ok = true, key = key.Trim().ToUpperInvariant(), deleted };
    }

    UserAccount RequireSecretsAccess(int userId)
    {
        var user = access.RequireActiveUser(userId);
        if (!user.IsSuperAdmin && !access.HasPermission(userId, null, Permissions.SettingsManage))
            throw new ForbiddenDomainException("访问或修改运行时密钥需要超级管理员或 settings:manage 权限", Permissions.SettingsManage);
        return user;
    }

    // ---------- 运行日志 ----------

    public IReadOnlyList<LogRecordEntry> Logs(int userId, int? bookId, string? level, string? category, int? limit)
    {
        access.RequirePermission(userId, bookId, Permissions.AuditRead);
        return logStore.Query(minLevel: level, categoryPrefix: category, limit: limit ?? 100);
    }

    // ---------- 时区与账套时钟 ----------

    public IReadOnlyList<TimeZoneOption> TimeZones(int userId)
    {
        access.RequireActiveUser(userId);
        return clock.ListCommonTimeZones();
    }

    public BookDateContext Clock(int userId, int bookId)
    {
        access.RequirePermission(userId, bookId, Permissions.BooksRead);
        return clock.GetContext(bookId);
    }

    // ---------- 备份与恢复（权限在备份服务里按用户查） ----------

    public IReadOnlyList<BookBackupRecord> Backups(int userId, int bookId)
    {
        access.RequirePermission(userId, bookId, Permissions.BooksRead);
        return backups.ListBackups(bookId);
    }

    public BookBackupRecord CreateBackup(int userId, int bookId, CreateBackupReq? req) =>
        backups.CreateBackup(userId, bookId, req?.Automatic ?? false, req?.Notes);

    public BackupRestoreResult RestoreBackup(int userId, string backupId, RestoreBackupReq req) =>
        backups.RestoreAsNewBook(userId, backupId, req.Code, req.Name);

    public object DeleteBackup(int userId, string backupId)
    {
        var deleted = backups.DeleteBackup(userId, backupId);
        if (!deleted)
            throw new NotFoundDomainException($"备份不存在：{backupId}");
        return new { ok = true, backupId };
    }

    // ---------- 数据驻留 ----------

    public IReadOnlyList<DataRegionDef> ResidencyRegions(int userId)
    {
        access.RequireActiveUser(userId);
        return residency.ListRegions();
    }

    public List<BookResidencyAssignment> ResidencyBooks(int userId)
    {
        access.RequirePermission(userId, null, Permissions.BooksRead);
        return residency.ListAssignments()
            .Where(a => access.CanAccessBook(userId, a.BookId))
            .ToList();
    }

    public BookResidencyAssignment AssignBookRegion(int userId, int bookId, AssignBookRegionReq req) =>
        residency.AssignBookRegion(userId, bookId, req.RegionCode, req.Shard, req.Notes);

    // ---------- 内嵌 PostgreSQL ----------

    public EmbeddedPgStatus EmbeddedPg(int userId, int? bookId)
    {
        access.RequirePermission(userId, bookId, Permissions.SettingsRead);
        return embeddedDb.GetStatus();
    }

    // ---------- 数据升级 ----------

    public object UpgradeSteps(int userId)
    {
        access.RequireActiveUser(userId);
        return new
        {
            currentFormat = GlSnapshot.CurrentFormat,
            steps = upgrades.ListSteps()
        };
    }

    public UpgradeRunResult UpgradeDryRun(int userId, int? routeBookId, string? bookCode, UpgradeDryRunReq? req, string? ip)
    {
        if (req?.Snapshot != null)
        {
            access.RequirePermission(userId, routeBookId, Permissions.SettingsManage);
            var provided = req.Snapshot;
            if (req.SimulatedFormat is int simFmt)
                provided.Format = simFmt;
            return upgrades.Upgrade(provided, dryRun: true);
        }

        var rec = books.ResolveBook(req?.BookId ?? routeBookId, bookCode).Record;
        var snap = exec.Read(new Caller(userId, rec.Id, ip), Permissions.SettingsManage, gl => gl.ToSnapshot());

        if (req?.SimulatedFormat is int targetSimFmt)
            snap.Format = targetSimFmt;

        return upgrades.Upgrade(snap, dryRun: true);
    }
}
