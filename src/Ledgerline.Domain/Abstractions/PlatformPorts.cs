using Ledgerline.Domain.Platform;

namespace Ledgerline.Domain.Abstractions;

/// Storage port for multi-book metadata registry (in-memory today; PostgreSQL table later).
public interface IBookRegistryStore
{
    IReadOnlyList<BookRecord> List(bool includeArchived = false);
    BookRecord? FindById(int id);
    BookRecord? FindByCode(string code);
    BookRecord Add(BookRecord book);
    BookRecord Update(BookRecord book);
    bool CodeExists(string code, int excludeId = 0);
}

/// Storage port for platform users.
public interface IUserStore
{
    IReadOnlyList<UserAccount> List();
    UserAccount? FindById(int id);
    UserAccount? FindByUsernameOrEmail(string login);
    UserAccount Add(UserAccount user);
    UserAccount Update(UserAccount user);
    bool UsernameExists(string username, int excludeId = 0);
    bool EmailExists(string email, int excludeId = 0);
}

/// Storage port for RBAC roles.
public interface IRoleStore
{
    IReadOnlyList<RoleDefinition> List();
    RoleDefinition? FindById(int id);
    RoleDefinition? FindByCode(string code);
    RoleDefinition Add(RoleDefinition role);
    RoleDefinition Update(RoleDefinition role);
    bool Delete(int id);
    bool CodeExists(string code, int excludeId = 0);
}

/// Storage port for book-scoped user role memberships.
public interface IMembershipStore
{
    IReadOnlyList<BookMembership> ListByUser(int userId);
    IReadOnlyList<BookMembership> ListByBook(int bookId);
    BookMembership? Find(int userId, int bookId);
    BookMembership Upsert(BookMembership membership);
    bool Remove(int userId, int bookId);
}

/// Storage port for hashed refresh tokens supporting rotation and revocation.
public interface IRefreshTokenStore
{
    void Add(RefreshTokenRecord record);
    RefreshTokenRecord? FindByHash(string tokenHash);
    void Update(RefreshTokenRecord record);
    void RevokeAllForUser(int userId, DateTime revokedAtUtc);
    IReadOnlyList<RefreshTokenRecord> ListActiveForUser(int userId);
}

/// Storage port for global user preferences and per-book user preferences.
public interface IUserPreferenceStore
{
    UserPreferences GetGlobal(int userId);
    UserPreferences SaveGlobal(UserPreferences preferences);
    BookUserPreferences GetBook(int userId, int bookId);
    BookUserPreferences SaveBook(BookUserPreferences preferences);
    void ResetGlobal(int userId);
}

/// Append-only audit store for authentication, multi-book, and permission governance events.
public interface IAuthAuditStore
{
    AuthAuditEntry Append(AuthAuditEntry entry);
    IReadOnlyList<AuthAuditEntry> Query(int? userId = null, int? bookId = null, string? actionPrefix = null, int limit = 100);
}

/// Password hashing port (PBKDF2-SHA256 / Argon2id).
public interface IPasswordHasher
{
    string Hash(string password);
    bool Verify(string password, string storedHash);
}

public sealed record IssuedAccessToken(string Token, string TokenId, DateTime ExpiresAtUtc);

public sealed record ValidatedAccessToken(
    int UserId,
    string Username,
    string DisplayName,
    string Email,
    bool IsSuperAdmin,
    int TokenVersion,
    string TokenId,
    DateTime ExpiresAtUtc);

/// JWT signing & validation + opaque refresh token generator port.
public interface IJwtTokenService
{
    IssuedAccessToken IssueAccessToken(UserAccount user);
    ValidatedAccessToken? ValidateAccessToken(string token);
    string GenerateRefreshToken();
    string HashToken(string rawToken);
    TimeSpan RefreshTokenLifetime { get; }
}
