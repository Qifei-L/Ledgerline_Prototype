namespace Ledgerline.Core.Security;

public sealed record CallerContext(
    int UserId,
    string Email,
    string DisplayName,
    int BookId,
    string BookSlug,
    string BookSchema,
    string BookName,
    string BaseCurrency,
    bool IsOrgAdmin,
    string RoleCode,
    bool ReadOnly,
    string UserNo = "",
    Guid UserSystemId = default);

public sealed record UserBookSummary(
    int BookId,
    string Slug,
    string SchemaName,
    string Name,
    string BaseCurrency,
    string CountryCode,
    string RoleCode,
    bool ReadOnly,
    Guid BookSystemId = default);

public sealed record SignedInUser(
    int UserId,
    string Email,
    string DisplayName,
    bool IsOrgAdmin,
    string PreferredLanguage,
    int? LastBookId,
    IReadOnlyList<UserBookSummary> Books,
    string UserNo = "",
    Guid UserSystemId = default);
