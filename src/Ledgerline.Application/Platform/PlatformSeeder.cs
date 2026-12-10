using Ledgerline.Domain.Abstractions;
using Ledgerline.Domain.Platform;
using Ledgerline.Domain.Abstractions.ManagementStore;
using Ledgerline.Domain.GeneralLedger;

namespace Ledgerline.Application.Platform;

/// Seeds built-in roles, starter multi-company books, and demo accounts into the in-memory stores.
public sealed class PlatformSeeder(
    IRoleStore roles,
    IUserStore users,
    IMembershipStore memberships,
    IUserPreferenceStore preferences,
    IPasswordHasher passwordHasher,
    ICompanyCatalog companies,
    MultiBookManager bookManager,
    OrgAndTokenService orgService,
    Microsoft.Extensions.Configuration.IConfiguration? config = null)
{
    int _seeded;

    public void EnsureSeeded()
    {
        if (Interlocked.Exchange(ref _seeded, 1) == 1) return;
        // starter data (books, demo names) is written in the seed language: Ledgerline:SeedLanguage ("zh" / "en"), default the current language
        var lang = config?["Ledgerline:SeedLanguage"] is { Length: > 0 } c ? c : L.Language;
        L.In(lang, () => { Seed(); return 0; });
    }

    void Seed()
    {

        // 1. Seed built-in RBAC roles
        foreach (var role in Permissions.CreateBuiltInRoles())
        {
            if (roles.FindByCode(role.Code) == null)
                roles.Add(role);
        }

        // 2. Seed starter books from ICompanyCatalog (DEMO shares the default GlBook instance for seamless interop)
        var seededBooks = new Dictionary<string, BookRecord>(StringComparer.OrdinalIgnoreCase);
        var legacyDefaultBook = bookManager.LoadDefaultBook();
        foreach (var company in companies.All)
        {
            var existingGl = company.Code.Equals(legacyDefaultBook.Company.Code, StringComparison.OrdinalIgnoreCase)
                ? legacyDefaultBook
                : null;
            seededBooks[company.Code] = bookManager.EnsureSeedBook(company, existingGl);
        }

        // Platform:SeedDemoAccounts=false: a clean installation. Books and roles exist, but no user does: the sign-in page then offers to create the first account (AuthService.RegisterFirstAccount).
        if (string.Equals(config?["Platform:SeedDemoAccounts"], "false", StringComparison.OrdinalIgnoreCase))
        {
            orgService.EnsureDefaultOrgSeeded();
            return;
        }

        // 3. Seed demo accounts (admin / accountant / viewer)
        var ownerRole = roles.FindByCode("owner")!;
        var acctRole = roles.FindByCode("accountant")!;
        var viewerRole = roles.FindByCode("viewer")!;

        var admin = EnsureUser("admin", "admin@ledgerline.local", L.T("System administrator"), "Admin123!", isSuperAdmin: true);
        var accountant = EnsureUser("accountant", "acct@ledgerline.local", L.T("Zhang (accounting manager)"), "Acct123!", isSuperAdmin: false);
        var viewer = EnsureUser("viewer", "viewer@ledgerline.local", L.T("Read-only audit account"), "View123!", isSuperAdmin: false);

        // 4. Book memberships
        foreach (var (code, book) in seededBooks)
        {
            EnsureMembership(admin.Id, book.Id, ownerRole.Id, isDefault: code == "DEMO", assignedBy: admin.Id);
        }

        if (seededBooks.TryGetValue("DEMO", out var demoBook))
        {
            EnsureMembership(accountant.Id, demoBook.Id, acctRole.Id, isDefault: true, assignedBy: admin.Id);
            EnsureMembership(viewer.Id, demoBook.Id, viewerRole.Id, isDefault: true, assignedBy: admin.Id);
            SaveDefaultBookPref(admin.Id, demoBook.Id, "zh-CN", "standard", "Asia/Shanghai");
            SaveDefaultBookPref(accountant.Id, demoBook.Id, "zh-CN", "standard", "Asia/Shanghai");
            SaveDefaultBookPref(viewer.Id, demoBook.Id, "zh-CN", "standard", "Asia/Shanghai");
        }
        if (seededBooks.TryGetValue("TH", out var thBook))
            EnsureMembership(accountant.Id, thBook.Id, acctRole.Id, isDefault: false, assignedBy: admin.Id);
        if (seededBooks.TryGetValue("VN", out var vnBook))
            EnsureMembership(accountant.Id, vnBook.Id, viewerRole.Id, isDefault: false, assignedBy: admin.Id);

        // 5. Default organization: owns all the initial books; the super administrator is its Owner (organization administrator), the other demo accounts are ordinary members. Sign-in must land in an organization.
        orgService.EnsureDefaultOrgSeeded();
    }

    UserAccount EnsureUser(string username, string email, string displayName, string password, bool isSuperAdmin)
    {
        var existing = users.FindByUsernameOrEmail(username);
        if (existing != null) return existing;
        return users.Add(new UserAccount
        {
            Username = username,
            Email = email,
            DisplayName = displayName,
            PasswordHash = passwordHasher.Hash(password),
            IsSuperAdmin = isSuperAdmin,
            IsActive = true,
            TokenVersion = 1,
            CreatedAtUtc = DateTime.UtcNow
        });
    }

    void EnsureMembership(int userId, int bookId, int roleId, bool isDefault, int assignedBy)
    {
        if (memberships.Find(userId, bookId) != null) return;
        memberships.Upsert(new BookMembership
        {
            UserId = userId,
            BookId = bookId,
            RoleId = roleId,
            IsDefault = isDefault,
            AssignedAtUtc = DateTime.UtcNow,
            AssignedByUserId = assignedBy
        });
    }

    void SaveDefaultBookPref(int userId, int defaultBookId, string language, string theme, string timeZone)
    {
        var prefs = preferences.GetGlobal(userId);
        prefs.DefaultBookId = defaultBookId;
        prefs.Language = language;
        prefs.Theme = theme;
        prefs.TimeZone = timeZone;
        preferences.SaveGlobal(prefs);
    }
}
