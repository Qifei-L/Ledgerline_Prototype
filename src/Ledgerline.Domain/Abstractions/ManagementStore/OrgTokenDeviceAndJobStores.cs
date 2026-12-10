using Ledgerline.Domain.Platform;

namespace Ledgerline.Domain.Abstractions.ManagementStore;

// Management database: organizations, personal API tokens, sync devices, background job queue.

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

/// Storage port for persistent/in-memory background job queue entries.
public interface IJobQueueStore
{
    BackgroundJob Add(BackgroundJob job);
    BackgroundJob? FindById(long id);
    BackgroundJob Update(BackgroundJob job);
    IReadOnlyList<BackgroundJob> List(int? bookId = null, JobStatus? status = null, int limit = 100);
    IReadOnlyList<BackgroundJob> DequeueReady(DateTime nowUtc, int maxCount = 10);
}
