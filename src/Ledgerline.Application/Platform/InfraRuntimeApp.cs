using Ledgerline.Domain.Abstractions;
using Ledgerline.Domain.Abstractions.BookStore;
using Ledgerline.Domain.Platform;
using Ledgerline.Domain.GeneralLedger;

namespace Ledgerline.Application.Platform;

// ---------- Request DTOs (originally in the API, moved to the application layer; the API only forwards) ----------

public sealed record SetSecretReq(string Value);

public sealed record CreateBackupReq(bool Automatic = false, string? Notes = null);

public sealed record RestoreBackupReq(string Code, string Name);

public sealed record AssignBookRegionReq(string RegionCode, string? Shard = null, string? Notes = null);

public sealed record UpgradeDryRunReq(int? BookId = null, int? SimulatedFormat = null, GlSnapshot? Snapshot = null);

/// The application-layer entry of runtime configuration, secrets, runtime logs, time zone, backup, data residency, embedded PG and upgrade rehearsal: authorization and audit are done here, and the API only forwards.
/// Most of these do not belong to one book (the book is optional); user and permissions are checked here directly; those that read book content (upgrade rehearsal) go through the unified entry.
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
    // ---------- Runtime configuration ----------

    public RuntimeConfigSnapshot Config(int userId, int? bookId)
    {
        access.RequirePermission(userId, bookId, Permissions.SettingsRead);
        return runtimeOptions.ToSafeSnapshot();
    }

    // ---------- Runtime secrets ----------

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

    // ---------- Runtime logs ----------

    public IReadOnlyList<LogRecordEntry> Logs(int userId, int? bookId, string? level, string? category, int? limit)
    {
        access.RequirePermission(userId, bookId, Permissions.AuditRead);
        return logStore.Query(minLevel: level, categoryPrefix: category, limit: limit ?? 100);
    }

    // ---------- Time zone and the book clock ----------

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

    // ---------- Backup and restore ----------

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

    /// Restore as a new book: first create an empty book from the book information in the backup (creating the book itself also checks permission and writes audit), then load the snapshot into it.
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
        // If any step fails after the new book is registered, this half-finished book must be removed (database mode), and then the original exception is thrown.
        try
        {
        postedDocs = 0; entries = 0;
        books.Write(created.Id, targetGl =>
        {
            // A backup in database mode carries the module table contents: they are loaded back in the new book in one transaction (the ledger snapshot below is loaded as before).
            if (source.ModuleData != null) lifecycle?.ImportModuleData(created.Id, source.ModuleData);
            targetGl.FromSnapshot(source.Snapshot);
            targetGl.M.Company.Code = created.Code;
            targetGl.M.Company.Name = created.Name;
            targetGl.M.Company.Country = created.Country;
            targetGl.M.Company.Currency = created.Currency;
            targetGl.M.Company.AmountDecimals = created.AmountDecimals;
            targetGl.M.Company.VatDueDay = created.VatDueDay;
            // The change log comes over with the book unchanged; then one more line is added: who, when, restored from which backup.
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

    // ---------- Data residency ----------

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

    // ---------- Embedded PostgreSQL ----------

    public EmbeddedPgStatus EmbeddedPg(int userId, int? bookId)
    {
        access.RequirePermission(userId, bookId, Permissions.SettingsRead);
        return embeddedDb.GetStatus();
    }

    // ---------- Data upgrade ----------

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
