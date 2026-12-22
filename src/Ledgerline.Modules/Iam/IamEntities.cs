using Ledgerline.Core.Primitives;

namespace Ledgerline.Modules.Iam;

public sealed class IamRole : IHasSystemId
{
    public int Id { get; set; }
    public Guid SystemId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public bool IsOrgAdmin { get; set; }
    public string PermissionsCsv { get; set; } = string.Empty;
}

public sealed class IamUser : IHasSystemId
{
    public int Id { get; set; }
    public Guid SystemId { get; set; }
    /// <summary>Human-readable user number (e.g., USR-0001), distinct from immutable SystemId.</summary>
    public string UserNo { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string PasswordHash { get; set; } = string.Empty;
    public bool IsOrgAdmin { get; set; }
    public bool Active { get; set; } = true;
    public string PreferredLanguage { get; set; } = "en";
    public int? LastBookId { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

public sealed class IamBook : IHasSystemId
{
    public int Id { get; set; }
    public Guid SystemId { get; set; }
    public string Slug { get; set; } = string.Empty;
    public string SchemaName { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string BaseCurrency { get; set; } = "USD";
    public string CountryCode { get; set; } = "KH";
    public bool Active { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public sealed class IamBookMembership
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public int BookId { get; set; }
    public int RoleId { get; set; }
    public bool Active { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public IamUser User { get; set; } = null!;
    public IamBook Book { get; set; } = null!;
    public IamRole Role { get; set; } = null!;
}

public sealed class IamRefreshToken
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public string TokenHash { get; set; } = string.Empty;
    public DateTime ExpiresAt { get; set; }
    public bool Revoked { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public sealed class AuthAuditEntry
{
    public long Id { get; set; }
    public int? UserId { get; set; }
    public string ActorEmail { get; set; } = string.Empty;
    public string Action { get; set; } = string.Empty;
    public string Detail { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
