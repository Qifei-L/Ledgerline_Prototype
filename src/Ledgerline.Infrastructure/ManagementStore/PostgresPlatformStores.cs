using Ledgerline.Domain.Abstractions;
using Ledgerline.Domain.Abstractions.ManagementStore;
using Ledgerline.Domain.GeneralLedger;
using Ledgerline.Domain.Platform;
using Ledgerline.Infrastructure.Postgres;

namespace Ledgerline.Infrastructure.ManagementStore;

// The PostgreSQL implementation of the management database (schema mgmt): the behavior of the methods corresponds one to one to InMemory* (ordering, id assignment, reaction when not found);
// each method queries the table directly and keeps no working set in memory.

public sealed class PostgresBookRegistryStore(PgDatabase db) : IBookRegistryStore
{
    readonly PgEntity<BookRecord> _t = new(db, "book", b => b.Id, (b, id) => b.Id = (int)id);

    public IReadOnlyList<BookRecord> List(bool includeArchived = false) =>
        _t.Many(includeArchived ? null : "status = 'Active'", "id");

    public BookRecord? FindById(int id) => _t.One("id = $1", id);

    public BookRecord? FindByCode(string code) => _t.One("lower(code) = lower($1)", code);

    public BookRecord Add(BookRecord book)
    {
        var copy = book.Clone();
        _t.Insert(copy);
        return copy.Clone();
    }

    public BookRecord Update(BookRecord book)
    {
        var copy = book.Clone();
        if (!_t.Update(copy)) throw new NotFoundDomainException(L.T("Book does not exist: #{0}", book.Id));
        return copy.Clone();
    }

    public bool CodeExists(string code, int excludeId = 0) => _t.Exists("id <> $1 and lower(code) = lower($2)", excludeId, code);
}

public sealed class PostgresUserStore(PgDatabase db) : IUserStore
{
    readonly PgEntity<UserAccount> _t = new(db, "app_user", u => u.Id, (u, id) => u.Id = (int)id);

    public IReadOnlyList<UserAccount> List() => _t.Many(null, "id");

    public UserAccount? FindById(int id) => _t.One("id = $1", id);

    public UserAccount? FindByUsernameOrEmail(string login)
    {
        var key = login.Trim();
        return _t.Many("lower(username) = lower($1) or lower(email) = lower($1)", "id", 1, key).FirstOrDefault();
    }

    public UserAccount Add(UserAccount user)
    {
        var copy = user.Clone();
        _t.Insert(copy);
        return copy.Clone();
    }

    public UserAccount Update(UserAccount user)
    {
        var copy = user.Clone();
        if (!_t.Update(copy)) throw new NotFoundDomainException(L.T("User does not exist: #{0}", user.Id));
        return copy.Clone();
    }

    public bool UsernameExists(string username, int excludeId = 0) => _t.Exists("id <> $1 and lower(username) = lower($2)", excludeId, username);

    public bool EmailExists(string email, int excludeId = 0) => _t.Exists("id <> $1 and lower(email) = lower($2)", excludeId, email);
}

public sealed class PostgresRoleStore(PgDatabase db) : IRoleStore
{
    readonly PgEntity<RoleDefinition> _t = new(db, "role", r => r.Id, (r, id) => r.Id = (int)id);

    public IReadOnlyList<RoleDefinition> List() => _t.Many(null, "id");

    public RoleDefinition? FindById(int id) => _t.One("id = $1", id);

    public RoleDefinition? FindByCode(string code) => _t.One("lower(code) = lower($1)", code);

    public RoleDefinition Add(RoleDefinition role)
    {
        var copy = role.Clone();
        _t.Insert(copy);
        return copy.Clone();
    }

    public RoleDefinition Update(RoleDefinition role)
    {
        var copy = role.Clone();
        if (!_t.Update(copy)) throw new NotFoundDomainException(L.T("Role does not exist: #{0}", role.Id));
        return copy.Clone();
    }

    public bool Delete(int id) => _t.Delete("id = $1", id) > 0;

    public bool CodeExists(string code, int excludeId = 0) => _t.Exists("id <> $1 and lower(code) = lower($2)", excludeId, code);
}

public sealed class PostgresMembershipStore(PgDatabase db) : IMembershipStore
{
    readonly PgEntity<BookMembership> _t = new(db, "book_membership");

    public IReadOnlyList<BookMembership> ListByUser(int userId) => _t.Many("user_id = $1", "book_id", null, userId);

    public IReadOnlyList<BookMembership> ListByBook(int bookId) => _t.Many("book_id = $1", "user_id", null, bookId);

    public BookMembership? Find(int userId, int bookId) => _t.One("user_id = $1 and book_id = $2", userId, bookId);

    public BookMembership Upsert(BookMembership membership)
    {
        var copy = membership.Clone();
        _t.Upsert(copy);
        return copy.Clone();
    }

    public bool Remove(int userId, int bookId) => _t.Delete("user_id = $1 and book_id = $2", userId, bookId) > 0;
}

public sealed class PostgresRefreshTokenStore(PgDatabase db) : IRefreshTokenStore
{
    readonly PgEntity<RefreshTokenRecord> _t = new(db, "refresh_token");

    public void Add(RefreshTokenRecord record) => _t.Upsert(record.Clone());

    public RefreshTokenRecord? FindByHash(string tokenHash) => _t.One("token_hash = $1", tokenHash);

    public void Update(RefreshTokenRecord record) => _t.Update(record.Clone());

    public void RevokeAllForUser(int userId, DateTime revokedAtUtc) =>
        _t.Execute("update mgmt.refresh_token set revoked_at_utc = $2 where user_id = $1 and revoked_at_utc is null", userId, DateTime.SpecifyKind(revokedAtUtc, DateTimeKind.Utc));

    public IReadOnlyList<RefreshTokenRecord> ListActiveForUser(int userId) =>
        _t.Many("user_id = $1 and revoked_at_utc is null and expires_at_utc > $2", "issued_at_utc desc", null, userId, DateTime.UtcNow);
}

public sealed class PostgresUserPreferenceStore(PgDatabase db) : IUserPreferenceStore
{
    readonly PgEntity<UserPreferences> _global = new(db, "user_preference");
    readonly PgEntity<BookUserPreferences> _book = new(db, "book_user_preference");

    // Free key-values in the database are read back as an ordinary dictionary; the program always uses them case-insensitively.
    static UserPreferences Fix(UserPreferences p)
    {
        p.Extra = new Dictionary<string, string>(p.Extra ?? [], StringComparer.OrdinalIgnoreCase);
        return p;
    }

    static BookUserPreferences Fix(BookUserPreferences p)
    {
        p.SavedFilters = new Dictionary<string, string>(p.SavedFilters ?? [], StringComparer.OrdinalIgnoreCase);
        return p;
    }

    public UserPreferences GetGlobal(int userId)
    {
        var found = _global.One("user_id = $1", userId);
        if (found != null) return Fix(found);
        var fresh = new UserPreferences { UserId = userId };
        _global.Upsert(fresh);
        return fresh.Clone();
    }

    public UserPreferences SaveGlobal(UserPreferences preferences)
    {
        var copy = preferences.Clone();
        _global.Upsert(copy);
        return copy.Clone();
    }

    public BookUserPreferences GetBook(int userId, int bookId)
    {
        var found = _book.One("user_id = $1 and book_id = $2", userId, bookId);
        if (found != null) return Fix(found);
        var fresh = new BookUserPreferences { UserId = userId, BookId = bookId };
        _book.Upsert(fresh);
        return fresh.Clone();
    }

    public BookUserPreferences SaveBook(BookUserPreferences preferences)
    {
        var copy = preferences.Clone();
        _book.Upsert(copy);
        return copy.Clone();
    }

    public void ResetGlobal(int userId) => _global.Upsert(new UserPreferences { UserId = userId, UpdatedAtUtc = DateTime.UtcNow });
}

public sealed class PostgresAuthAuditStore(PgDatabase db) : IAuthAuditStore
{
    readonly PgEntity<AuthAuditEntry> _t = new(db, "auth_audit", e => e.Id, (e, id) => e.Id = id);

    public AuthAuditEntry Append(AuthAuditEntry entry)
    {
        entry.Id = 0; // The auto-increment id is given by the database
        _t.Insert(entry);
        return entry;
    }

    public IReadOnlyList<AuthAuditEntry> Query(int? userId = null, int? bookId = null, string? actionPrefix = null, int limit = 100)
    {
        var where = new List<string>();
        var ps = new List<object?>();
        if (userId is int uid) { ps.Add(uid); where.Add($"user_id = ${ps.Count}"); }
        if (bookId is int bid) { ps.Add(bid); where.Add($"book_id = ${ps.Count}"); }
        if (!string.IsNullOrWhiteSpace(actionPrefix)) { ps.Add(actionPrefix.Trim()); where.Add($"starts_with(lower(action), lower(${ps.Count}))"); }
        return _t.Many(where.Count == 0 ? null : string.Join(" and ", where), "id desc", Math.Max(limit, 0), ps.ToArray());
    }
}

public sealed class PostgresOrgStore(PgDatabase db) : IOrgStore
{
    readonly PgEntity<Organization> _t = new(db, "organization", o => o.Id, (o, id) => o.Id = (int)id);
    readonly PgEntity<OrgMembership> _m = new(db, "org_membership");

    public IReadOnlyList<Organization> List() => _t.Many(null, "id");

    public Organization? FindById(int id) => _t.One("id = $1", id);

    public Organization? FindByCode(string code) => _t.One("lower(code) = lower($1)", code);

    public Organization Add(Organization org)
    {
        var copy = org.Clone();
        _t.Insert(copy);
        return copy.Clone();
    }

    public Organization Update(Organization org)
    {
        var copy = org.Clone();
        if (!_t.Update(copy)) throw new NotFoundDomainException(L.T("Organization does not exist: #{0}", org.Id));
        return copy.Clone();
    }

    public bool CodeExists(string code, int excludeId = 0) => _t.Exists("id <> $1 and lower(code) = lower($2)", excludeId, code);

    public IReadOnlyList<OrgMembership> ListMembers(int orgId) => _m.Many("org_id = $1", "user_id", null, orgId);

    public IReadOnlyList<OrgMembership> ListMembershipsByUser(int userId) => _m.Many("user_id = $1", "org_id", null, userId);

    public OrgMembership? FindMembership(int orgId, int userId) => _m.One("org_id = $1 and user_id = $2", orgId, userId);

    public OrgMembership UpsertMembership(OrgMembership membership)
    {
        var copy = membership.Clone();
        _m.Upsert(copy);
        return copy.Clone();
    }

    public bool RemoveMembership(int orgId, int userId) => _m.Delete("org_id = $1 and user_id = $2", orgId, userId) > 0;
}

public sealed class PostgresApiTokenStore(PgDatabase db) : IApiTokenStore
{
    // TokenHash is not output in the interface's JSON, but the database must store it (tokens are found by hash).
    readonly PgEntity<PersonalApiToken> _t = new(db, "api_token", t => t.Id, (t, id) => t.Id = (int)id, honorJsonIgnore: false);

    public PersonalApiToken Add(PersonalApiToken token)
    {
        var copy = token.Clone();
        _t.Insert(copy);
        return copy.Clone();
    }

    public PersonalApiToken? FindById(int id) => _t.One("id = $1", id);

    public PersonalApiToken? FindByHash(string tokenHash) =>
        string.IsNullOrEmpty(tokenHash) ? null : _t.One("token_hash = $1", tokenHash);

    public IReadOnlyList<PersonalApiToken> ListByUser(int userId) =>
        _t.Many("user_id = $1", "created_at_utc desc, id desc", null, userId);

    public PersonalApiToken Update(PersonalApiToken token)
    {
        var copy = token.Clone();
        if (!_t.Update(copy)) throw new NotFoundDomainException(L.T("API token does not exist: #{0}", token.Id));
        return copy.Clone();
    }
}

public sealed class PostgresSyncDeviceStore(PgDatabase db) : ISyncDeviceStore
{
    readonly PgEntity<SyncDevice> _t = new(db, "sync_device", d => d.Id, (d, id) => d.Id = (int)id);

    public SyncDevice Add(SyncDevice device)
    {
        var copy = device.Clone();
        _t.Insert(copy);
        return copy.Clone();
    }

    public SyncDevice? FindById(int id) => _t.One("id = $1", id);

    public SyncDevice? FindByUserAndKey(int userId, string deviceKey) =>
        _t.Many("user_id = $1 and lower(device_key) = lower($2)", "id", 1, userId, deviceKey.Trim()).FirstOrDefault();

    public IReadOnlyList<SyncDevice> ListByUser(int userId) =>
        _t.Many("user_id = $1", "last_sync_at_utc desc, id desc", null, userId);

    public SyncDevice Update(SyncDevice device)
    {
        var copy = device.Clone();
        if (!_t.Update(copy)) throw new NotFoundDomainException(L.T("Sync device does not exist: #{0}", device.Id));
        return copy.Clone();
    }
}

public sealed class PostgresJobQueueStore(PgDatabase db) : IJobQueueStore
{
    readonly PgEntity<BackgroundJob> _t = new(db, "background_job", j => j.Id, (j, id) => j.Id = id);

    public BackgroundJob Add(BackgroundJob job)
    {
        var copy = job.Clone();
        _t.Insert(copy);
        return copy.Clone();
    }

    public BackgroundJob? FindById(long id) => _t.One("id = $1", id);

    public BackgroundJob Update(BackgroundJob job)
    {
        var copy = job.Clone();
        if (!_t.Update(copy)) throw new NotFoundDomainException(L.T("Background job does not exist: #{0}", job.Id));
        return copy.Clone();
    }

    public IReadOnlyList<BackgroundJob> List(int? bookId = null, JobStatus? status = null, int limit = 100)
    {
        var where = new List<string>();
        var ps = new List<object?>();
        if (bookId is int bid) { ps.Add(bid); where.Add($"book_id = ${ps.Count}"); }
        if (status is JobStatus st) { ps.Add(st.ToString()); where.Add($"status = ${ps.Count}"); }
        return _t.Many(where.Count == 0 ? null : string.Join(" and ", where), "id desc", Math.Clamp(limit, 1, 500), ps.ToArray());
    }

    /// Claim due jobs atomically: one statement selects and changes them to Running, so several instances fetching at the same time never get the same one.
    public IReadOnlyList<BackgroundJob> DequeueReady(DateTime nowUtc, int maxCount = 10)
    {
        var now = DateTime.SpecifyKind(nowUtc, DateTimeKind.Utc);
        var claimed = _t.Raw(
            "update mgmt.background_job set status = 'Running', started_at_utc = $1 where id in (" +
            "select id from mgmt.background_job where status = 'Queued' and run_after_utc <= $1 " +
            "order by run_after_utc, id limit $2 for update skip locked) returning " + _t.Table.ColumnList,
            now, Math.Clamp(maxCount, 1, 100));
        return claimed.OrderBy(j => j.RunAfterUtc).ThenBy(j => j.Id).ToList();
    }
}

/// The company the default ledger currently has open (the company.txt of the earlier file store).
public sealed class PgAppSettings(PgDatabase db)
{
    public string? Get(string key)
    {
        using var c = db.Source.OpenConnection();
        using var cmd = new Npgsql.NpgsqlCommand("select value from mgmt.app_setting where key = $1", c);
        cmd.Parameters.Add(new Npgsql.NpgsqlParameter { Value = key });
        return cmd.ExecuteScalar() as string;
    }

    public void Set(string key, string value)
    {
        using var c = db.Source.OpenConnection();
        using var cmd = new Npgsql.NpgsqlCommand("insert into mgmt.app_setting (key, value) values ($1, $2) on conflict (key) do update set value = excluded.value", c);
        cmd.Parameters.Add(new Npgsql.NpgsqlParameter { Value = key });
        cmd.Parameters.Add(new Npgsql.NpgsqlParameter { Value = value });
        cmd.ExecuteNonQuery();
    }
}
