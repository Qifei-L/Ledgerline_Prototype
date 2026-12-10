using Ledgerline.Domain.Abstractions;
using Ledgerline.Domain.Abstractions.BookStore;
using Ledgerline.Domain.Platform;
using Ledgerline.Domain.GeneralLedger;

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
    ISnapshotUpgradeRunner upgrades,
    IBookLifecycleStore? lifecycle = null)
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
            AuditAction.SecretUpdated,
            meta.Key,
            L.T("Updated runtime secret {0} (source: {1})", meta.Key, meta.Source),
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
                AuditAction.SecretDeleted,
                key.Trim().ToUpperInvariant(),
                L.T("Deleted encrypted in-memory secret {0}", key.Trim().ToUpperInvariant()),
                true,
                ip);
        }
        return new { ok = true, key = key.Trim().ToUpperInvariant(), deleted };
    }

    UserAccount RequireSecretsAccess(int userId)
    {
        var user = access.RequireActiveUser(userId);
        if (!user.IsSuperAdmin && !access.HasPermission(userId, null, Permissions.SettingsManage))
            throw new ForbiddenDomainException(L.T("Accessing or changing runtime secrets needs a super administrator or the settings:manage permission"), Permissions.SettingsManage);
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

    // ---------- 备份与恢复 ----------

    public IReadOnlyList<BookBackupRecord> Backups(int userId, int bookId)
    {
        access.RequirePermission(userId, bookId, Permissions.BooksRead);
        return backups.ListBackups(bookId);
    }

    public BookBackupRecord CreateBackup(int userId, int bookId, CreateBackupReq? req, string? ip)
    {
        var actor = access.RequireActiveUser(userId);
        access.RequirePermission(userId, bookId, Permissions.BooksManage);
        var meta = backups.CreateBackup(bookId, req?.Automatic ?? false, req?.Notes);
        access.Log(
            actor,
            meta.SourceBookId,
            AuditAction.BackupCreated,
            meta.BackupId,
            L.T("Created snapshot backup of book {0} ({1} bytes, automatic={2})", meta.SourceBookCode, meta.SizeBytes, meta.IsAutomatic),
            true,
            ip);
        return meta;
    }

    /// 恢复为新账套：先按备份里的账套信息新建一个空账套（建账套本身也查权限、记审计），再把快照装进去。
    public BackupRestoreResult RestoreBackup(int userId, string backupId, RestoreBackupReq req, string? ip)
    {
        var actor = access.RequireActiveUser(userId);
        access.RequirePermission(userId, null, Permissions.BooksManage);

        var source = backups.OpenForRestore(backupId);
        var meta = source.Meta;
        var src = source.SourceBook;
        var created = books.CreateBook(
            userId,
            new CreateBookReq(
                Code: req.Code,
                Name: req.Name,
                TemplateCode: "EMPTY",
                Country: src.Country,
                Currency: src.Currency,
                AmountDecimals: src.AmountDecimals,
                VatDueDay: src.VatDueDay,
                TimeZone: src.TimeZone,
                Locale: src.Locale,
                SeedDemoData: false,
                Notes: L.T("Restored from backup {0} (source book {1})", meta.BackupId, meta.SourceBookCode)),
            ip);

        int postedDocs, entries;
        // 新账套登记之后任何一步失败，都要把这个半成品账套清掉（数据库模式），再抛原来的异常。
        try
        {
        postedDocs = 0; entries = 0;
        books.Write(created.Id, targetGl =>
        {
            // 数据库模式的备份带着模块表内容：在新账套里一个事务装回去（账本快照下面照旧装）。
            if (source.ModuleData != null) lifecycle?.ImportModuleData(created.Id, source.ModuleData);
            targetGl.FromSnapshot(source.Snapshot);
            targetGl.M.Company.Code = created.Code;
            targetGl.M.Company.Name = created.Name;
            targetGl.M.Company.Country = created.Country;
            targetGl.M.Company.Currency = created.Currency;
            targetGl.M.Company.AmountDecimals = created.AmountDecimals;
            targetGl.M.Company.VatDueDay = created.VatDueDay;
            // 变更日志随账套原样带过来；再加一行：谁、何时、从哪个备份恢复。
            var prevActor = targetGl.M.Actor;
            targetGl.M.Actor = new BookActor(actor.Id, actor.DisplayName != "" ? actor.DisplayName : actor.Username, ActorChannel.Api);
            try
            {
                targetGl.M.AppendChange(L.T("Book"), created.Code, L.T("Restore from backup"), null,
                    L.T("Backup {0} (source book {1}, backed up at {2:yyyy-MM-dd HH:mm} UTC)", meta.BackupId, meta.SourceBookCode, meta.CreatedAtUtc), L.T("Added"));
            }
            finally { targetGl.M.Actor = prevActor; }
            books.Save(created.Id, targetGl);

            postedDocs = targetGl.Docs.CountPosted();
            entries = targetGl.Entries.Count;
            return 0;
        });

        access.Log(
            actor,
            created.Id,
            AuditAction.BackupRestored,
            meta.BackupId,
            L.T("Restored backup {0} as new book #{1} {2} ({3})", meta.BackupId, created.Id, created.Code, created.Name),
            true,
            ip);
        }
        catch
        {
            books.DiscardNewBook(created.Id);
            throw;
        }

        return new BackupRestoreResult(
            BackupId: meta.BackupId,
            SourceBookId: meta.SourceBookId,
            NewBookId: created.Id,
            NewBookCode: created.Code,
            NewBookName: created.Name,
            RestoredAtUtc: DateTime.UtcNow,
            PostedDocCount: postedDocs,
            GlEntryCount: entries);
    }

    public object DeleteBackup(int userId, string backupId, string? ip)
    {
        var actor = access.RequireActiveUser(userId);
        var meta = backups.FindBackup(backupId);
        if (meta == null)
        {
            access.RequirePermission(userId, null, Permissions.BooksManage);
            throw new NotFoundDomainException(L.T("Backup does not exist: {0}", backupId));
        }

        access.RequirePermission(userId, meta.SourceBookId, Permissions.BooksManage);
        if (!backups.DeleteBackup(meta.BackupId))
            throw new NotFoundDomainException(L.T("Backup does not exist: {0}", backupId));

        access.Log(
            actor,
            meta.SourceBookId,
            AuditAction.BackupDeleted,
            meta.BackupId,
            L.T("Deleted backup {1} of book {0}", meta.SourceBookCode, meta.BackupId),
            true,
            ip);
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

    public BookResidencyAssignment AssignBookRegion(int userId, int bookId, AssignBookRegionReq req, string? ip)
    {
        var actor = access.RequireActiveUser(userId);
        access.RequirePermission(userId, bookId, Permissions.BooksManage);
        var a = residency.AssignBookRegion(bookId, req.RegionCode, req.Shard, req.Notes);
        access.Log(
            actor,
            a.BookId,
            AuditAction.ResidencyAssigned,
            a.BookCode,
            L.T("Changed the data residency region of book {0} to {1} (shard {2})", a.BookCode, a.RegionCode, a.DatabaseShard),
            true,
            ip);
        return a;
    }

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

        var rec = books.ResolveRecord(req?.BookId ?? routeBookId, bookCode);
        var snap = exec.Read(new Caller(userId, rec.Id, ActorChannel.Api, ip), Permissions.SettingsManage, gl => gl.ToSnapshot());

        if (req?.SimulatedFormat is int targetSimFmt)
            snap.Format = targetSimFmt;

        return upgrades.Upgrade(snap, dryRun: true);
    }
}
