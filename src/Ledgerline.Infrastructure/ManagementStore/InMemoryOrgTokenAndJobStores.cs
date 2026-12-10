using System.Collections.Concurrent;
using Ledgerline.Domain.Platform;
using Ledgerline.Domain.Abstractions.ManagementStore;
using Ledgerline.Infrastructure.Platform;

namespace Ledgerline.Infrastructure.ManagementStore;

/// Thread-safe in-memory implementation of IOrgStore with defensive cloning.
public sealed class InMemoryOrgStore : IOrgStore
{
    readonly object _lock = new();
    readonly Dictionary<int, Organization> _byId = new();
    readonly Dictionary<(int OrgId, int UserId), OrgMembership> _memberships = new();
    int _nextId = 1;

    public IReadOnlyList<Organization> List()
    {
        lock (_lock)
            return _byId.Values.OrderBy(o => o.Id).Select(o => o.Clone()).ToList();
    }

    public Organization? FindById(int id)
    {
        lock (_lock)
            return _byId.TryGetValue(id, out var org) ? org.Clone() : null;
    }

    public Organization? FindByCode(string code)
    {
        lock (_lock)
        {
            var found = _byId.Values.FirstOrDefault(o => o.Code.Equals(code, StringComparison.OrdinalIgnoreCase));
            return found?.Clone();
        }
    }

    public Organization Add(Organization org)
    {
        lock (_lock)
        {
            var copy = org.Clone();
            copy.Id = copy.Id > 0 && !_byId.ContainsKey(copy.Id) ? copy.Id : _nextId++;
            if (copy.Id >= _nextId) _nextId = copy.Id + 1;
            _byId[copy.Id] = copy;
            return copy.Clone();
        }
    }

    public Organization Update(Organization org)
    {
        lock (_lock)
        {
            if (!_byId.ContainsKey(org.Id))
                throw new NotFoundDomainException(L.T("Organization does not exist: #{0}", org.Id));
            var copy = org.Clone();
            _byId[copy.Id] = copy;
            return copy.Clone();
        }
    }

    public bool CodeExists(string code, int excludeId = 0)
    {
        lock (_lock)
            return _byId.Values.Any(o => o.Id != excludeId && o.Code.Equals(code, StringComparison.OrdinalIgnoreCase));
    }

    public IReadOnlyList<OrgMembership> ListMembers(int orgId)
    {
        lock (_lock)
            return _memberships.Values.Where(m => m.OrgId == orgId).OrderBy(m => m.UserId).Select(m => m.Clone()).ToList();
    }

    public IReadOnlyList<OrgMembership> ListMembershipsByUser(int userId)
    {
        lock (_lock)
            return _memberships.Values.Where(m => m.UserId == userId).OrderBy(m => m.OrgId).Select(m => m.Clone()).ToList();
    }

    public OrgMembership? FindMembership(int orgId, int userId)
    {
        lock (_lock)
            return _memberships.TryGetValue((orgId, userId), out var mem) ? mem.Clone() : null;
    }

    public OrgMembership UpsertMembership(OrgMembership membership)
    {
        lock (_lock)
        {
            var copy = membership.Clone();
            _memberships[(copy.OrgId, copy.UserId)] = copy;
            return copy.Clone();
        }
    }

    public bool RemoveMembership(int orgId, int userId)
    {
        lock (_lock)
            return _memberships.Remove((orgId, userId));
    }
}

/// Thread-safe in-memory implementation of IApiTokenStore indexed by ID and SHA-256 hash.
public sealed class InMemoryApiTokenStore : IApiTokenStore
{
    readonly object _lock = new();
    readonly Dictionary<int, PersonalApiToken> _byId = new();
    readonly Dictionary<string, int> _idByHash = new(StringComparer.Ordinal);
    int _nextId = 1;

    public PersonalApiToken Add(PersonalApiToken token)
    {
        lock (_lock)
        {
            var copy = token.Clone();
            copy.Id = copy.Id > 0 && !_byId.ContainsKey(copy.Id) ? copy.Id : _nextId++;
            if (copy.Id >= _nextId) _nextId = copy.Id + 1;
            _byId[copy.Id] = copy;
            if (!string.IsNullOrEmpty(copy.TokenHash))
                _idByHash[copy.TokenHash] = copy.Id;
            return copy.Clone();
        }
    }

    public PersonalApiToken? FindById(int id)
    {
        lock (_lock)
            return _byId.TryGetValue(id, out var t) ? t.Clone() : null;
    }

    public PersonalApiToken? FindByHash(string tokenHash)
    {
        lock (_lock)
            return _idByHash.TryGetValue(tokenHash, out var id) && _byId.TryGetValue(id, out var t) ? t.Clone() : null;
    }

    public IReadOnlyList<PersonalApiToken> ListByUser(int userId)
    {
        lock (_lock)
        {
            return _byId.Values
                .Where(t => t.UserId == userId)
                .OrderByDescending(t => t.CreatedAtUtc)
                .ThenByDescending(t => t.Id)
                .Select(t => t.Clone())
                .ToList();
        }
    }

    public PersonalApiToken Update(PersonalApiToken token)
    {
        lock (_lock)
        {
            if (!_byId.TryGetValue(token.Id, out var existing))
                throw new NotFoundDomainException(L.T("API token does not exist: #{0}", token.Id));

            if (!string.Equals(existing.TokenHash, token.TokenHash, StringComparison.Ordinal))
            {
                if (!string.IsNullOrEmpty(existing.TokenHash))
                    _idByHash.Remove(existing.TokenHash);
                if (!string.IsNullOrEmpty(token.TokenHash))
                    _idByHash[token.TokenHash] = token.Id;
            }

            var copy = token.Clone();
            _byId[copy.Id] = copy;
            return copy.Clone();
        }
    }
}

/// Thread-safe in-memory implementation of ISyncDeviceStore.
public sealed class InMemorySyncDeviceStore : ISyncDeviceStore
{
    readonly object _lock = new();
    readonly Dictionary<int, SyncDevice> _byId = new();
    int _nextId = 1;

    public SyncDevice Add(SyncDevice device)
    {
        lock (_lock)
        {
            var copy = device.Clone();
            copy.Id = copy.Id > 0 && !_byId.ContainsKey(copy.Id) ? copy.Id : _nextId++;
            if (copy.Id >= _nextId) _nextId = copy.Id + 1;
            _byId[copy.Id] = copy;
            return copy.Clone();
        }
    }

    public SyncDevice? FindById(int id)
    {
        lock (_lock)
            return _byId.TryGetValue(id, out var d) ? d.Clone() : null;
    }

    public SyncDevice? FindByUserAndKey(int userId, string deviceKey)
    {
        var key = deviceKey.Trim();
        lock (_lock)
        {
            var found = _byId.Values.FirstOrDefault(d =>
                d.UserId == userId &&
                d.DeviceKey.Equals(key, StringComparison.OrdinalIgnoreCase));
            return found?.Clone();
        }
    }

    public IReadOnlyList<SyncDevice> ListByUser(int userId)
    {
        lock (_lock)
        {
            return _byId.Values
                .Where(d => d.UserId == userId)
                .OrderByDescending(d => d.LastSyncAtUtc)
                .ThenByDescending(d => d.Id)
                .Select(d => d.Clone())
                .ToList();
        }
    }

    public SyncDevice Update(SyncDevice device)
    {
        lock (_lock)
        {
            if (!_byId.ContainsKey(device.Id))
                throw new NotFoundDomainException(L.T("Sync device does not exist: #{0}", device.Id));
            var copy = device.Clone();
            _byId[copy.Id] = copy;
            return copy.Clone();
        }
    }
}

/// Thread-safe in-memory implementation of IJobQueueStore with atomic dequeue claiming.
public sealed class InMemoryJobQueueStore : IJobQueueStore
{
    readonly object _lock = new();
    readonly Dictionary<long, BackgroundJob> _byId = new();
    long _nextId = 1;

    public BackgroundJob Add(BackgroundJob job)
    {
        lock (_lock)
        {
            var copy = job.Clone();
            copy.Id = copy.Id > 0 && !_byId.ContainsKey(copy.Id) ? copy.Id : _nextId++;
            if (copy.Id >= _nextId) _nextId = copy.Id + 1;
            _byId[copy.Id] = copy;
            return copy.Clone();
        }
    }

    public BackgroundJob? FindById(long id)
    {
        lock (_lock)
            return _byId.TryGetValue(id, out var job) ? job.Clone() : null;
    }

    public BackgroundJob Update(BackgroundJob job)
    {
        lock (_lock)
        {
            if (!_byId.ContainsKey(job.Id))
                throw new NotFoundDomainException(L.T("Background job does not exist: #{0}", job.Id));
            var copy = job.Clone();
            _byId[copy.Id] = copy;
            return copy.Clone();
        }
    }

    public IReadOnlyList<BackgroundJob> List(int? bookId = null, JobStatus? status = null, int limit = 100)
    {
        var take = Math.Clamp(limit, 1, 500);
        lock (_lock)
        {
            IEnumerable<BackgroundJob> q = _byId.Values;
            if (bookId is int bid) q = q.Where(j => j.BookId == bid);
            if (status is JobStatus st) q = q.Where(j => j.Status == st);
            return q.OrderByDescending(j => j.Id).Take(take).Select(j => j.Clone()).ToList();
        }
    }

    public IReadOnlyList<BackgroundJob> DequeueReady(DateTime nowUtc, int maxCount = 10)
    {
        var count = Math.Clamp(maxCount, 1, 100);
        lock (_lock)
        {
            var due = _byId.Values
                .Where(j => j.Status == JobStatus.Queued && j.RunAfterUtc <= nowUtc)
                .OrderBy(j => j.RunAfterUtc)
                .ThenBy(j => j.Id)
                .Take(count)
                .ToList();

            var claimed = new List<BackgroundJob>(due.Count);
            foreach (var job in due)
            {
                job.Status = JobStatus.Running;
                job.StartedAtUtc = nowUtc;
                claimed.Add(job.Clone());
            }

            return claimed;
        }
    }
}
