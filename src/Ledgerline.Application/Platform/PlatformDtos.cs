using Ledgerline.Domain.Platform;

namespace Ledgerline.Application.Platform;

// ---------- Auth DTOs ----------

/// Org: the organization's code. Needed only when the user is in more than one organization.
public sealed record LoginReq(string Login, string Password, string? DeviceInfo = null, string? Org = null);

/// The organization a session works in, and whether the user is one of its administrators (Owner / Admin).
public sealed record OrgSessionView(int Id, string Code, string Name, bool IsAdmin);

/// An organization's book, for the organization administrator's user management.
public sealed record OrgBookView(int Id, string Code, string Name);

/// A user's role in one of the organization's books.
public sealed record OrgBookRoleView(int BookId, string RoleCode, string RoleName);

/// An organization member with their roles in the organization's books.
public sealed record OrgUserView(UserView User, IReadOnlyList<OrgBookRoleView> Roles);

/// An organization the user can sign in to (code and name).
public sealed record OrgChoice(string Code, string Name);

/// Result of LoginOrChoose: a session, or (when the user belongs to several organizations and named none) the organizations to choose from.
public sealed record LoginOutcome(AuthSessionResponse? Session, IReadOnlyList<OrgChoice>? Choose);

/// The first account of an empty installation, and the name of its organization.
public sealed record FirstAccountReq(string Username, string Email, string Password, string OrganizationName, string? DisplayName = null);

public sealed record RegisterReq(
    string Username,
    string Email,
    string Password,
    string? DisplayName = null,
    string? DeviceInfo = null);

public sealed record RefreshReq(string RefreshToken, string? DeviceInfo = null);

public sealed record LogoutReq(string? RefreshToken = null, bool AllDevices = false);

public sealed record ChangePasswordReq(string CurrentPassword, string NewPassword);

public sealed record UserView(
    int Id,
    string Username,
    string Email,
    string DisplayName,
    bool IsSuperAdmin,
    bool IsActive,
    int TokenVersion,
    DateTime CreatedAtUtc,
    DateTime? LastLoginAtUtc);

public sealed record UserBookAccessView(
    int BookId,
    string BookCode,
    string BookName,
    string Country,
    string Currency,
    string Status,
    int RoleId,
    string RoleCode,
    string RoleName,
    bool IsDefault,
    IReadOnlyList<string> Permissions);

public sealed record AuthSessionResponse(
    string AccessToken,
    string TokenType,
    DateTime AccessExpiresAtUtc,
    string RefreshToken,
    DateTime RefreshExpiresAtUtc,
    UserView User,
    IReadOnlyList<UserBookAccessView> Books,
    EffectivePreferencesView Preferences,
    OrgSessionView Org);

public sealed record MeResponse(
    UserView User,
    int? ActiveBookId,
    string? ActiveBookCode,
    IReadOnlyList<string> ActivePermissions,
    IReadOnlyList<UserBookAccessView> Books,
    EffectivePreferencesView Preferences,
    OrgSessionView Org);

// ---------- Multi-Book DTOs ----------

public sealed record CreateBookReq(
    string Code,
    string Name,
    string TemplateCode = "DEMO",
    string? Country = null,
    string? Currency = null,
    int? AmountDecimals = null,
    int? VatDueDay = null,
    string? TimeZone = null,
    string? Locale = null,
    bool SeedDemoData = false,
    string? Notes = null);

public sealed record UpdateBookReq(
    string? Name = null,
    string? Country = null,
    int? VatDueDay = null,
    string? TimeZone = null,
    string? Locale = null,
    string? Notes = null);

public sealed record RenameBookCodeReq(string Code);

public sealed record CopyBookReq(
    string Code,
    string Name,
    bool IncludeTransactions = true,
    string? Notes = null);

public sealed record ResetBookReq(bool Empty = false);

public sealed record BookSummaryView(
    int Id,
    string Code,
    string Name,
    string Country,
    string Currency,
    int AmountDecimals,
    int VatDueDay,
    string TemplateCode,
    string TimeZone,
    string Locale,
    string Status,
    string Notes,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc,
    int MemberCount,
    int PostedDocCount,
    int GlEntryCount,
    int TaxCount,
    int ContactCount,
    int ItemCount,
    decimal TotalDebit,
    string? CurrentUserRoleCode = null,
    string? CurrentUserRoleName = null);

// ---------- Users / Roles / Memberships DTOs ----------

public sealed record CreateUserReq(
    string Username,
    string Email,
    string Password,
    string? DisplayName = null,
    bool IsSuperAdmin = false,
    int? InitialBookId = null,
    string? InitialRoleCode = null);

public sealed record UpdateUserReq(
    string? DisplayName = null,
    string? Email = null,
    bool? IsActive = null,
    bool? IsSuperAdmin = null);

public sealed record AdminResetPasswordReq(string NewPassword);

public sealed record CreateRoleReq(
    string Code,
    string Name,
    string? Description,
    List<string> Permissions);

public sealed record UpdateRoleReq(
    string? Name,
    string? Description,
    List<string>? Permissions);

public sealed record AssignMemberReq(string RoleCode, bool IsDefault = false);

public sealed record BookMemberView(
    int UserId,
    string Username,
    string DisplayName,
    string Email,
    bool IsActive,
    bool IsSuperAdmin,
    int RoleId,
    string RoleCode,
    string RoleName,
    bool IsDefault,
    DateTime AssignedAtUtc);

// ---------- Preferences DTOs ----------

public sealed record UpdatePreferencesReq(
    string? Language = null,
    string? Theme = null,
    string? TimeZone = null,
    string? DateFormat = null,
    string? NumberFormat = null,
    int? DefaultBookId = null,
    bool ClearDefaultBook = false,
    int? PageSize = null,
    bool? SidebarExpanded = null,
    bool? CompactTables = null,
    List<string>? PinnedRoutes = null,
    Dictionary<string, string>? Extra = null);

public sealed record UpdateBookPreferencesReq(
    string? DefaultLocationCode = null,
    string? DefaultDept = null,
    string? DefaultProject = null,
    DateTime? LastWorkDate = null,
    Dictionary<string, string>? SavedFilters = null);

public sealed record EffectivePreferencesView(
    UserPreferences Global,
    BookUserPreferences? Book,
    string EffectiveTimeZone,
    string EffectiveLanguage);
