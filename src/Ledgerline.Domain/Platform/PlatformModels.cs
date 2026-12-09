using Ledgerline.Domain.GeneralLedger;

namespace Ledgerline.Domain.Platform;

public enum BookStatus
{
    Active = 0,
    Archived = 1
}

/// Multi-tenant accounting book metadata. System Id is immutable; business Code can be safely renamed.
public sealed class BookRecord : IMasterEntity
{
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string Country { get; set; } = "CN";
    public string Currency { get; set; } = "CNY";
    public int AmountDecimals { get; set; } = 2;
    public int VatDueDay { get; set; } = 15;
    public string ReturnCurrency { get; set; } = "";
    public string TemplateCode { get; set; } = "DEMO";
    public string TimeZone { get; set; } = "Asia/Shanghai";
    public string Locale { get; set; } = "zh-CN";
    public BookStatus Status { get; set; } = BookStatus.Active;
    public string Notes { get; set; } = "";
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public int? CreatedByUserId { get; set; }
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;

    public BookRecord Clone() => new()
    {
        Id = Id,
        Code = Code,
        Name = Name,
        Country = Country,
        Currency = Currency,
        AmountDecimals = AmountDecimals,
        VatDueDay = VatDueDay,
        ReturnCurrency = ReturnCurrency,
        TemplateCode = TemplateCode,
        TimeZone = TimeZone,
        Locale = Locale,
        Status = Status,
        Notes = Notes,
        CreatedAtUtc = CreatedAtUtc,
        CreatedByUserId = CreatedByUserId,
        UpdatedAtUtc = UpdatedAtUtc
    };
}

/// Platform user account. System Id is immutable; TokenVersion invalidates active JWTs immediately on security events.
public sealed class UserAccount
{
    public int Id { get; set; }
    public string Username { get; set; } = "";
    public string Email { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    public bool IsSuperAdmin { get; set; }
    public bool IsActive { get; set; } = true;
    public int TokenVersion { get; set; } = 1;
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? LastLoginAtUtc { get; set; }

    public UserAccount Clone() => new()
    {
        Id = Id,
        Username = Username,
        Email = Email,
        DisplayName = DisplayName,
        PasswordHash = PasswordHash,
        IsSuperAdmin = IsSuperAdmin,
        IsActive = IsActive,
        TokenVersion = TokenVersion,
        CreatedAtUtc = CreatedAtUtc,
        LastLoginAtUtc = LastLoginAtUtc
    };
}

/// Role definition combining a set of module:action permission codes.
public sealed class RoleDefinition : IMasterEntity
{
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public bool IsSystem { get; set; }
    public HashSet<string> Permissions { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public RoleDefinition Clone() => new()
    {
        Id = Id,
        Code = Code,
        Name = Name,
        Description = Description,
        IsSystem = IsSystem,
        Permissions = new HashSet<string>(Permissions, StringComparer.OrdinalIgnoreCase)
    };
}

/// Grants a user a role within a specific accounting book (book-scoped RBAC).
public sealed class BookMembership
{
    public int UserId { get; set; }
    public int BookId { get; set; }
    public int RoleId { get; set; }
    public bool IsDefault { get; set; }
    public DateTime AssignedAtUtc { get; set; } = DateTime.UtcNow;
    public int? AssignedByUserId { get; set; }

    public BookMembership Clone() => new()
    {
        UserId = UserId,
        BookId = BookId,
        RoleId = RoleId,
        IsDefault = IsDefault,
        AssignedAtUtc = AssignedAtUtc,
        AssignedByUserId = AssignedByUserId
    };
}

/// Stored refresh token record (only the cryptographic hash of the opaque token is retained).
public sealed class RefreshTokenRecord
{
    public string Id { get; set; } = "";
    public int UserId { get; set; }
    /// The organization the session was opened in (login picks it; refresh keeps it).
    public int OrgId { get; set; }
    public string TokenHash { get; set; } = "";
    public string DeviceInfo { get; set; } = "";
    public DateTime IssuedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime ExpiresAtUtc { get; set; }
    public DateTime? RevokedAtUtc { get; set; }
    public string? ReplacedByTokenId { get; set; }

    public bool IsActive => RevokedAtUtc == null && DateTime.UtcNow < ExpiresAtUtc;

    public RefreshTokenRecord Clone() => new()
    {
        Id = Id,
        UserId = UserId,
        OrgId = OrgId,
        TokenHash = TokenHash,
        DeviceInfo = DeviceInfo,
        IssuedAtUtc = IssuedAtUtc,
        ExpiresAtUtc = ExpiresAtUtc,
        RevokedAtUtc = RevokedAtUtc,
        ReplacedByTokenId = ReplacedByTokenId
    };
}

/// Global user preferences across all books.
public sealed class UserPreferences
{
    public int UserId { get; set; }
    public string Language { get; set; } = "zh-CN";
    public string Theme { get; set; } = "standard";
    public string TimeZone { get; set; } = "Asia/Shanghai";
    public string DateFormat { get; set; } = "yyyy-MM-dd";
    public string NumberFormat { get; set; } = "N2";
    public int? DefaultBookId { get; set; }
    public int PageSize { get; set; } = 25;
    public bool SidebarExpanded { get; set; } = true;
    public bool CompactTables { get; set; } = true;
    public List<string> PinnedRoutes { get; set; } = ["/", "/gl/documents", "/tax/taxes"];
    public Dictionary<string, string> Extra { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;

    public UserPreferences Clone() => new()
    {
        UserId = UserId,
        Language = Language,
        Theme = Theme,
        TimeZone = TimeZone,
        DateFormat = DateFormat,
        NumberFormat = NumberFormat,
        DefaultBookId = DefaultBookId,
        PageSize = PageSize,
        SidebarExpanded = SidebarExpanded,
        CompactTables = CompactTables,
        PinnedRoutes = [.. PinnedRoutes],
        Extra = new Dictionary<string, string>(Extra, StringComparer.OrdinalIgnoreCase),
        UpdatedAtUtc = UpdatedAtUtc
    };
}

/// Per-user, per-book operational defaults and saved table filter/column presets.
public sealed class BookUserPreferences
{
    public int UserId { get; set; }
    public int BookId { get; set; }
    public string? DefaultLocationCode { get; set; }
    public string? DefaultDept { get; set; }
    public string? DefaultProject { get; set; }
    public DateTime? LastWorkDate { get; set; }
    public Dictionary<string, string> SavedFilters { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;

    public BookUserPreferences Clone() => new()
    {
        UserId = UserId,
        BookId = BookId,
        DefaultLocationCode = DefaultLocationCode,
        DefaultDept = DefaultDept,
        DefaultProject = DefaultProject,
        LastWorkDate = LastWorkDate,
        SavedFilters = new Dictionary<string, string>(SavedFilters, StringComparer.OrdinalIgnoreCase),
        UpdatedAtUtc = UpdatedAtUtc
    };
}

/// Security and platform governance audit entry.
public sealed class AuthAuditEntry
{
    public long Id { get; set; }
    public DateTime TimestampUtc { get; set; } = DateTime.UtcNow;
    public int? UserId { get; set; }
    public string Actor { get; set; } = "";
    public int? BookId { get; set; }
    public AuditAction Action { get; set; }
    public string Target { get; set; } = "";
    public string Detail { get; set; } = "";
    public bool Success { get; set; } = true;
    public string? IpAddress { get; set; }
}
