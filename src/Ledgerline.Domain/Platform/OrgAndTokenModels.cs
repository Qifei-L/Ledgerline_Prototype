using System.Text.Json.Serialization;
using Ledgerline.Prototypes.GeneralLedger;

namespace Ledgerline.Domain.Platform;

/// Organization-scoped governance role.
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum OrgRole
{
    Owner = 0,
    Admin = 1,
    Member = 2
}

/// Multi-tenant organization grouping accounting books, billing metadata, and organization administrators.
/// System Id is immutable; business Code can be configured independently.
public sealed class Organization : IMasterEntity
{
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string Plan { get; set; } = "standard";
    public string BillingEmail { get; set; } = "";
    public List<int> BookIds { get; set; } = [];
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;

    public Organization Clone() => new()
    {
        Id = Id,
        Code = Code,
        Name = Name,
        Plan = Plan,
        BillingEmail = BillingEmail,
        BookIds = [.. BookIds],
        CreatedAtUtc = CreatedAtUtc,
        UpdatedAtUtc = UpdatedAtUtc
    };
}

/// Grants a user an organization-level role (Owner / Admin / Member).
public sealed class OrgMembership
{
    public int OrgId { get; set; }
    public int UserId { get; set; }
    public OrgRole Role { get; set; } = OrgRole.Member;
    public DateTime JoinedAtUtc { get; set; } = DateTime.UtcNow;

    public OrgMembership Clone() => new()
    {
        OrgId = OrgId,
        UserId = UserId,
        Role = Role,
        JoinedAtUtc = JoinedAtUtc
    };
}

/// Personal API Token (PAT) for scripts, integrations, and MCP clients.
/// The raw secret (`ll_pat_<random>`) is shown once on creation and never stored; only its SHA-256 hash is kept.
public sealed class PersonalApiToken
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public string Name { get; set; } = "";
    public string Prefix { get; set; } = "";

    [JsonIgnore]
    public string TokenHash { get; set; } = "";

    public List<string> Scopes { get; set; } = [];
    public DateTime? ExpiresAtUtc { get; set; }
    public DateTime? LastUsedAtUtc { get; set; }
    public DateTime? RevokedAtUtc { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public bool IsActive =>
        RevokedAtUtc == null && (!ExpiresAtUtc.HasValue || ExpiresAtUtc.Value > DateTime.UtcNow);

    public PersonalApiToken Clone() => new()
    {
        Id = Id,
        UserId = UserId,
        Name = Name,
        Prefix = Prefix,
        TokenHash = TokenHash,
        Scopes = [.. Scopes],
        ExpiresAtUtc = ExpiresAtUtc,
        LastUsedAtUtc = LastUsedAtUtc,
        RevokedAtUtc = RevokedAtUtc,
        CreatedAtUtc = CreatedAtUtc
    };
}

/// Registered sync device (desktop/mobile/folder sync client) belonging to a user.
public sealed class SyncDevice
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public string DeviceKey { get; set; } = "";
    public string DeviceName { get; set; } = "";
    public string Platform { get; set; } = "";
    public string AppVersion { get; set; } = "";
    public DateTime LastSyncAtUtc { get; set; } = DateTime.UtcNow;
    public string? LastCursor { get; set; }
    public bool Revoked { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public SyncDevice Clone() => new()
    {
        Id = Id,
        UserId = UserId,
        DeviceKey = DeviceKey,
        DeviceName = DeviceName,
        Platform = Platform,
        AppVersion = AppVersion,
        LastSyncAtUtc = LastSyncAtUtc,
        LastCursor = LastCursor,
        Revoked = Revoked,
        CreatedAtUtc = CreatedAtUtc
    };
}

/// Storage port for organizations and organization memberships.
public interface IOrgStore
{
    IReadOnlyList<Organization> List();
    Organization? FindById(int id);
    Organization? FindByCode(string code);
    Organization Add(Organization org);
    Organization Update(Organization org);
    bool CodeExists(string code, int excludeId = 0);

    IReadOnlyList<OrgMembership> ListMembers(int orgId);
    IReadOnlyList<OrgMembership> ListMembershipsByUser(int userId);
    OrgMembership? FindMembership(int orgId, int userId);
    OrgMembership UpsertMembership(OrgMembership membership);
    bool RemoveMembership(int orgId, int userId);
}

/// Storage port for personal API tokens (indexed by SHA-256 hash).
public interface IApiTokenStore
{
    PersonalApiToken Add(PersonalApiToken token);
    PersonalApiToken? FindById(int id);
    PersonalApiToken? FindByHash(string tokenHash);
    IReadOnlyList<PersonalApiToken> ListByUser(int userId);
    PersonalApiToken Update(PersonalApiToken token);
}

/// Storage port for per-user sync devices.
public interface ISyncDeviceStore
{
    SyncDevice Add(SyncDevice device);
    SyncDevice? FindById(int id);
    SyncDevice? FindByUserAndKey(int userId, string deviceKey);
    IReadOnlyList<SyncDevice> ListByUser(int userId);
    SyncDevice Update(SyncDevice device);
}
