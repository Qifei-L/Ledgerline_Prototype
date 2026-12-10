using Ledgerline.Domain.Abstractions;
using Ledgerline.Domain.Platform;
using Ledgerline.Domain.Abstractions.ManagementStore;
using Ledgerline.Domain.GeneralLedger;
using Ledgerline.Infrastructure.Platform;

namespace Ledgerline.Infrastructure.ManagementStore;

/// Thread-safe in-memory implementations of all platform stores.
/// Every store returns defensive clones so behavior matches future PostgreSQL repositories.
public sealed class InMemoryBookRegistryStore : IBookRegistryStore
{
    readonly object _lock = new();
    readonly Dictionary<int, BookRecord> _byId = new();
    int _nextId = 1;

    public IReadOnlyList<BookRecord> List(bool includeArchived = false)
    {
        lock (_lock)
        {
            return _byId.Values
                .Where(b => includeArchived || b.Status == BookStatus.Active)
                .OrderBy(b => b.Id)
                .Select(b => b.Clone())
                .ToList();
        }
    }

    public BookRecord? FindById(int id)
    {
        lock (_lock) return _byId.TryGetValue(id, out var b) ? b.Clone() : null;
    }

    public BookRecord? FindByCode(string code)
    {
        lock (_lock)
        {
            var found = _byId.Values.FirstOrDefault(b => b.Code.Equals(code, StringComparison.OrdinalIgnoreCase));
            return found?.Clone();
        }
    }

    public BookRecord Add(BookRecord book)
    {
        lock (_lock)
        {
            var copy = book.Clone();
            copy.Id = copy.Id > 0 && !_byId.ContainsKey(copy.Id) ? copy.Id : _nextId++;
            if (copy.Id >= _nextId) _nextId = copy.Id + 1;
            _byId[copy.Id] = copy;
            return copy.Clone();
        }
    }

    public BookRecord Update(BookRecord book)
    {
        lock (_lock)
        {
            if (!_byId.ContainsKey(book.Id))
                throw new NotFoundDomainException(L.T("Book does not exist: #{0}", book.Id));
            var copy = book.Clone();
            _byId[copy.Id] = copy;
            return copy.Clone();
        }
    }

    public bool CodeExists(string code, int excludeId = 0)
    {
        lock (_lock)
        {
            return _byId.Values.Any(b => b.Id != excludeId && b.Code.Equals(code, StringComparison.OrdinalIgnoreCase));
        }
    }
}

public sealed class InMemoryUserStore : IUserStore
{
    readonly object _lock = new();
    readonly Dictionary<int, UserAccount> _byId = new();
    int _nextId = 1;

    public IReadOnlyList<UserAccount> List()
    {
        lock (_lock) return _byId.Values.OrderBy(u => u.Id).Select(u => u.Clone()).ToList();
    }

    public UserAccount? FindById(int id)
    {
        lock (_lock) return _byId.TryGetValue(id, out var u) ? u.Clone() : null;
    }

    public UserAccount? FindByUsernameOrEmail(string login)
    {
        var key = login.Trim();
        lock (_lock)
        {
            var u = _byId.Values.FirstOrDefault(x =>
                x.Username.Equals(key, StringComparison.OrdinalIgnoreCase) ||
                x.Email.Equals(key, StringComparison.OrdinalIgnoreCase));
            return u?.Clone();
        }
    }

    public UserAccount Add(UserAccount user)
    {
        lock (_lock)
        {
            var copy = user.Clone();
            copy.Id = copy.Id > 0 && !_byId.ContainsKey(copy.Id) ? copy.Id : _nextId++;
            if (copy.Id >= _nextId) _nextId = copy.Id + 1;
            _byId[copy.Id] = copy;
            return copy.Clone();
        }
    }

    public UserAccount Update(UserAccount user)
    {
        lock (_lock)
        {
            if (!_byId.ContainsKey(user.Id))
                throw new NotFoundDomainException(L.T("User does not exist: #{0}", user.Id));
            var copy = user.Clone();
            _byId[copy.Id] = copy;
            return copy.Clone();
        }
    }

    public bool UsernameExists(string username, int excludeId = 0)
    {
        lock (_lock) return _byId.Values.Any(u => u.Id != excludeId && u.Username.Equals(username, StringComparison.OrdinalIgnoreCase));
    }

    public bool EmailExists(string email, int excludeId = 0)
    {
        lock (_lock) return _byId.Values.Any(u => u.Id != excludeId && u.Email.Equals(email, StringComparison.OrdinalIgnoreCase));
    }
}

public sealed class InMemoryRoleStore : IRoleStore
{
    readonly object _lock = new();
    readonly Dictionary<int, RoleDefinition> _byId = new();
    int _nextId = 1;

    public IReadOnlyList<RoleDefinition> List()
    {
        lock (_lock) return _byId.Values.OrderBy(r => r.Id).Select(r => r.Clone()).ToList();
    }

    public RoleDefinition? FindById(int id)
    {
        lock (_lock) return _byId.TryGetValue(id, out var r) ? r.Clone() : null;
    }

    public RoleDefinition? FindByCode(string code)
    {
        lock (_lock)
        {
            var found = _byId.Values.FirstOrDefault(r => r.Code.Equals(code, StringComparison.OrdinalIgnoreCase));
            return found?.Clone();
        }
    }

    public RoleDefinition Add(RoleDefinition role)
    {
        lock (_lock)
        {
            var copy = role.Clone();
            copy.Id = copy.Id > 0 && !_byId.ContainsKey(copy.Id) ? copy.Id : _nextId++;
            if (copy.Id >= _nextId) _nextId = copy.Id + 1;
            _byId[copy.Id] = copy;
            return copy.Clone();
        }
    }

    public RoleDefinition Update(RoleDefinition role)
    {
        lock (_lock)
        {
            if (!_byId.ContainsKey(role.Id))
                throw new NotFoundDomainException(L.T("Role does not exist: #{0}", role.Id));
            var copy = role.Clone();
            _byId[copy.Id] = copy;
            return copy.Clone();
        }
    }

    public bool Delete(int id)
    {
        lock (_lock) return _byId.Remove(id);
    }

    public bool CodeExists(string code, int excludeId = 0)
    {
        lock (_lock) return _byId.Values.Any(r => r.Id != excludeId && r.Code.Equals(code, StringComparison.OrdinalIgnoreCase));
    }
}

public sealed class InMemoryMembershipStore : IMembershipStore
{
    readonly object _lock = new();
    readonly Dictionary<(int UserId, int BookId), BookMembership> _items = new();

    public IReadOnlyList<BookMembership> ListByUser(int userId)
    {
        lock (_lock) return _items.Values.Where(m => m.UserId == userId).OrderBy(m => m.BookId).Select(m => m.Clone()).ToList();
    }

    public IReadOnlyList<BookMembership> ListByBook(int bookId)
    {
        lock (_lock) return _items.Values.Where(m => m.BookId == bookId).OrderBy(m => m.UserId).Select(m => m.Clone()).ToList();
    }

    public BookMembership? Find(int userId, int bookId)
    {
        lock (_lock) return _items.TryGetValue((userId, bookId), out var m) ? m.Clone() : null;
    }

    public BookMembership Upsert(BookMembership membership)
    {
        lock (_lock)
        {
            var copy = membership.Clone();
            _items[(copy.UserId, copy.BookId)] = copy;
            return copy.Clone();
        }
    }

    public bool Remove(int userId, int bookId)
    {
        lock (_lock) return _items.Remove((userId, bookId));
    }
}

public sealed class InMemoryRefreshTokenStore : IRefreshTokenStore
{
    readonly object _lock = new();
    readonly Dictionary<string, RefreshTokenRecord> _byHash = new(StringComparer.Ordinal);

    public void Add(RefreshTokenRecord record)
    {
        lock (_lock) _byHash[record.TokenHash] = record.Clone();
    }

    public RefreshTokenRecord? FindByHash(string tokenHash)
    {
        lock (_lock) return _byHash.TryGetValue(tokenHash, out var r) ? r.Clone() : null;
    }

    public void Update(RefreshTokenRecord record)
    {
        lock (_lock)
        {
            if (_byHash.ContainsKey(record.TokenHash))
                _byHash[record.TokenHash] = record.Clone();
        }
    }

    public void RevokeAllForUser(int userId, DateTime revokedAtUtc)
    {
        lock (_lock)
        {
            foreach (var r in _byHash.Values.Where(x => x.UserId == userId && x.RevokedAtUtc == null))
                r.RevokedAtUtc = revokedAtUtc;
        }
    }

    public IReadOnlyList<RefreshTokenRecord> ListActiveForUser(int userId)
    {
        var now = DateTime.UtcNow;
        lock (_lock)
        {
            return _byHash.Values
                .Where(x => x.UserId == userId && x.RevokedAtUtc == null && x.ExpiresAtUtc > now)
                .OrderByDescending(x => x.IssuedAtUtc)
                .Select(x => x.Clone())
                .ToList();
        }
    }
}

public sealed class InMemoryUserPreferenceStore : IUserPreferenceStore
{
    readonly object _lock = new();
    readonly Dictionary<int, UserPreferences> _global = new();
    readonly Dictionary<(int UserId, int BookId), BookUserPreferences> _book = new();

    public UserPreferences GetGlobal(int userId)
    {
        lock (_lock)
        {
            if (!_global.TryGetValue(userId, out var prefs))
                _global[userId] = prefs = new UserPreferences { UserId = userId };
            return prefs.Clone();
        }
    }

    public UserPreferences SaveGlobal(UserPreferences preferences)
    {
        lock (_lock)
        {
            var copy = preferences.Clone();
            _global[copy.UserId] = copy;
            return copy.Clone();
        }
    }

    public BookUserPreferences GetBook(int userId, int bookId)
    {
        lock (_lock)
        {
            if (!_book.TryGetValue((userId, bookId), out var prefs))
                _book[(userId, bookId)] = prefs = new BookUserPreferences { UserId = userId, BookId = bookId };
            return prefs.Clone();
        }
    }

    public BookUserPreferences SaveBook(BookUserPreferences preferences)
    {
        lock (_lock)
        {
            var copy = preferences.Clone();
            _book[(copy.UserId, copy.BookId)] = copy;
            return copy.Clone();
        }
    }

    public void ResetGlobal(int userId)
    {
        lock (_lock) _global[userId] = new UserPreferences { UserId = userId, UpdatedAtUtc = DateTime.UtcNow };
    }
}

public sealed class InMemoryAuthAuditStore : IAuthAuditStore
{
    readonly object _lock = new();
    readonly List<AuthAuditEntry> _entries = [];
    long _nextId = 1;

    public AuthAuditEntry Append(AuthAuditEntry entry)
    {
        lock (_lock)
        {
            entry.Id = _nextId++;
            _entries.Add(entry);
            // Bound memory usage cleanly for long-running sessions
            if (_entries.Count > 5000) _entries.RemoveRange(0, _entries.Count - 5000);
            return entry;
        }
    }

    public IReadOnlyList<AuthAuditEntry> Query(int? userId = null, int? bookId = null, string? actionPrefix = null, int limit = 100)
    {
        lock (_lock)
        {
            IEnumerable<AuthAuditEntry> q = _entries;
            if (userId is int uid) q = q.Where(e => e.UserId == uid);
            if (bookId is int bid) q = q.Where(e => e.BookId == bid);
            if (!string.IsNullOrWhiteSpace(actionPrefix))
                q = q.Where(e => e.Action.Code().StartsWith(actionPrefix.Trim(), StringComparison.OrdinalIgnoreCase));
            return q.OrderByDescending(e => e.Id).Take(limit).ToList();
        }
    }
}
