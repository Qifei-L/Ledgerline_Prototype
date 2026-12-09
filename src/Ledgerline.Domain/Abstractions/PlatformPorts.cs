using Ledgerline.Domain.Platform;

namespace Ledgerline.Domain.Abstractions;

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
    DateTime ExpiresAtUtc,
    int OrgId);

/// JWT signing & validation + opaque refresh token generator port.
public interface IJwtTokenService
{
    /// The token carries the organization the user logged in to.
    IssuedAccessToken IssueAccessToken(UserAccount user, int orgId);
    ValidatedAccessToken? ValidateAccessToken(string token);
    string GenerateRefreshToken();
    string HashToken(string rawToken);
    TimeSpan RefreshTokenLifetime { get; }
}
