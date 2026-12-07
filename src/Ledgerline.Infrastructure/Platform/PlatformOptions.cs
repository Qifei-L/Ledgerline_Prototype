namespace Ledgerline.Infrastructure.Platform;

public sealed class JwtOptions
{
    public const string SectionName = "Jwt";
    public string Issuer { get; set; } = "Ledgerline.Erp";
    public string Audience { get; set; } = "Ledgerline.Clients";
    /// Symmetric HMAC-SHA256 signing secret (at least 32 bytes; override via config/env in production).
    public string SigningKey { get; set; } = "Ledgerline-Dev-Signing-Key-Change-In-Prod-2026-0123456789ABCDEF";
    public int AccessTokenMinutes { get; set; } = 60;
    public int RefreshTokenDays { get; set; } = 14;
}

public sealed class PlatformOptions
{
    public const string SectionName = "Platform";
    /// When true, all legacy business /api/* routes also require Bearer JWT + book access.
    /// Platform routes (/api/auth/me, /api/books/*, /api/users/*, /api/roles/*, /api/preferences/*) ALWAYS require JWT.
    public bool EnforceAuthOnBusinessApis { get; set; } = false;
    public bool SeedDemoAccounts { get; set; } = true;
}
