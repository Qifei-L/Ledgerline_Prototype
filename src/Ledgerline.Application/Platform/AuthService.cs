using Ledgerline.Domain.Abstractions;
using Ledgerline.Domain.Platform;
using Ledgerline.Domain.Abstractions.ManagementStore;

namespace Ledgerline.Application.Platform;

/// Handles login, self-registration, JWT issuance, refresh token rotation + reuse detection, logout, and password changes.
public sealed class AuthService(
    IUserStore users,
    IRoleStore roles,
    IMembershipStore memberships,
    IRefreshTokenStore refreshTokens,
    IPasswordHasher passwordHasher,
    IJwtTokenService jwt,
    MultiBookManager bookManager,
    AccessControlService access,
    UserPreferenceService preferences)
{
    public AuthSessionResponse Login(LoginReq req, string? ip = null)
    {
        var login = AccessControlService.NormalizeRequired(req.Login, L.T("Username or email"));
        if (string.IsNullOrEmpty(req.Password))
            throw new UnauthorizedDomainException(L.T("Wrong username or password"));

        var user = users.FindByUsernameOrEmail(login);
        if (user == null || !passwordHasher.Verify(req.Password, user.PasswordHash))
        {
            access.Log(user, null, AuditAction.AuthLoginFailed, login, L.T("Wrong username or password"), false, ip);
            throw new UnauthorizedDomainException(L.T("Wrong username or password"));
        }

        if (!user.IsActive)
        {
            access.Log(user, null, AuditAction.AuthLoginFailed, user.Username, L.T("The account is disabled"), false, ip);
            throw new UnauthorizedDomainException(L.T("The account has been disabled; contact the administrator"));
        }

        Organization org;
        try { org = access.ResolveLoginOrg(user, req.Org); }
        catch (UnauthorizedDomainException e)
        {
            access.Log(user, null, AuditAction.AuthLoginFailed, user.Username, e.Message, false, ip);
            throw;
        }

        user.LastLoginAtUtc = DateTime.UtcNow;
        users.Update(user);

        var session = IssueSession(user, org.Id, req.DeviceInfo, ip);
        access.Log(user, session.Preferences.Global.DefaultBookId, AuditAction.AuthLogin, user.Username,
            L.T("Signed in (organization: {0}, device: {1})", org.Code, req.DeviceInfo ?? "web"), true, ip);
        return session;
    }

    /// Sign-in for a page that can ask for the organization: the password is checked as in Login; if no organization is named and the user belongs to
    /// several, nothing is issued and the choices come back instead, so the page can ask which one (the same call, with Org set, then signs in).
    public LoginOutcome LoginOrChoose(LoginReq req, string? ip = null)
    {
        if (string.IsNullOrWhiteSpace(req.Org))
        {
            var login = AccessControlService.NormalizeRequired(req.Login, L.T("Username or email"));
            var user = string.IsNullOrEmpty(req.Password) ? null : users.FindByUsernameOrEmail(login);
            if (user != null && passwordHasher.Verify(req.Password, user.PasswordHash) && user.IsActive)
            {
                var mine = access.OrgsOfUser(user);
                if (mine.Count > 1) return new LoginOutcome(null, mine.Select(o => new OrgChoice(o.Code, o.Name)).ToList());
            }
        }
        return new LoginOutcome(Login(req, ip), null);
    }

    /// Whether the installation has no user yet, so the sign-in page offers to create the first account.
    public bool NeedsFirstAccount() => !access.UsersExist();

    /// Creates the first account of an empty installation (it becomes the organization administrator) and signs it in.
    public AuthSessionResponse RegisterFirstAccount(FirstAccountReq req, string? ip = null)
    {
        var user = access.CreateFirstAccount(req.Username, req.Email, req.Password, req.DisplayName, req.OrganizationName, ip);
        return Login(new LoginReq(user.Username, req.Password, "web"), ip);
    }

    public AuthSessionResponse Register(RegisterReq req, string? ip = null)
    {
        var username = AccessControlService.NormalizeRequired(req.Username, L.T("Username"));
        var email = AccessControlService.NormalizeRequired(req.Email, L.T("Email address")).ToLowerInvariant();
        AccessControlService.ValidatePassword(req.Password);

        if (users.UsernameExists(username)) throw new ConflictDomainException(L.T("The username already exists: {0}", username));
        if (users.EmailExists(email)) throw new ConflictDomainException(L.T("The email address already exists: {0}", email));

        // A self-registered person only enters the default book with read-only access, so they also become an ordinary member of the organization the default book belongs to (sign-in must land in an organization).
        var defaultBook = bookManager.GetDefaultBookRecord();
        var org = access.OrgOfBook(defaultBook.Id)
            ?? throw new ValidationDomainException(L.T("The default book {0} does not belong to any organization; self-registration is not possible", defaultBook.Code));

        var created = users.Add(new UserAccount
        {
            Username = username,
            Email = email,
            DisplayName = string.IsNullOrWhiteSpace(req.DisplayName) ? username : req.DisplayName.Trim(),
            PasswordHash = passwordHasher.Hash(req.Password),
            IsSuperAdmin = false,
            IsActive = true,
            TokenVersion = 1,
            CreatedAtUtc = DateTime.UtcNow,
            LastLoginAtUtc = DateTime.UtcNow
        });

        access.AddOrgMember(org.Id, created.Id);

        // Grant default read-only access to the default DEMO book so newly registered users have a landing workspace
        var viewerRole = roles.FindByCode("viewer");
        if (viewerRole != null)
        {
            memberships.Upsert(new BookMembership
            {
                UserId = created.Id,
                BookId = defaultBook.Id,
                RoleId = viewerRole.Id,
                IsDefault = true,
                AssignedAtUtc = DateTime.UtcNow
            });
        }

        var session = IssueSession(created, org.Id, req.DeviceInfo, ip);
        access.Log(created, defaultBook.Id, AuditAction.AuthRegister, created.Username,
            L.T("Self-registered and added by default to organization {0}, book {1} (viewer)", org.Code, defaultBook.Code), true, ip);
        return session;
    }

    public AuthSessionResponse Refresh(RefreshReq req, string? ip = null)
    {
        var raw = AccessControlService.NormalizeRequired(req.RefreshToken, "RefreshToken");
        var hash = jwt.HashToken(raw);
        var record = refreshTokens.FindByHash(hash)
            ?? throw new UnauthorizedDomainException(L.T("The refresh token is invalid or has expired"));

        var user = users.FindById(record.UserId)
            ?? throw new UnauthorizedDomainException(L.T("The linked user does not exist"));

        // Reuse detection: if an already-revoked refresh token is presented again, revoke ALL active sessions for that user
        if (record.RevokedAtUtc != null)
        {
            refreshTokens.RevokeAllForUser(user.Id, DateTime.UtcNow);
            user.TokenVersion++;
            users.Update(user);
            access.Log(user, null, AuditAction.AuthRefreshReuseDetected, user.Username,
                L.T("Replay of a revoked RefreshToken detected ({0}); all sessions of the user were revoked", record.Id), false, ip);
            throw new UnauthorizedDomainException(L.T("Abnormal reuse of a refresh token was detected; for security all devices were signed out, sign in again"));
        }

        if (DateTime.UtcNow >= record.ExpiresAtUtc)
            throw new UnauthorizedDomainException(L.T("The refresh token has expired; sign in again"));

        if (!user.IsActive)
            throw new UnauthorizedDomainException(L.T("The account has been disabled"));

        // Refresh stays in the organization signed in to, provided the user is still its member
        access.RequireSessionOrg(user.Id, record.OrgId);
        var nextSession = IssueSession(user, record.OrgId, req.DeviceInfo ?? record.DeviceInfo, ip, out var nextRecordId);
        record.RevokedAtUtc = DateTime.UtcNow;
        record.ReplacedByTokenId = nextRecordId;
        refreshTokens.Update(record);

        access.Log(user, null, AuditAction.AuthRefresh, user.Username, L.T("Refreshed the session token (rotation {0} → {1})", record.Id, nextRecordId), true, ip);
        return nextSession;
    }

    public void Logout(int userId, LogoutReq? req, string? ip = null)
    {
        var user = access.RequireUser(userId);
        var now = DateTime.UtcNow;

        if (req?.AllDevices == true)
        {
            refreshTokens.RevokeAllForUser(user.Id, now);
            user.TokenVersion++;
            users.Update(user);
            access.Log(user, null, AuditAction.AuthLogoutAll, user.Username, L.T("Signed out of all devices and incremented TokenVersion"), true, ip);
            return;
        }

        if (!string.IsNullOrWhiteSpace(req?.RefreshToken))
        {
            var rec = refreshTokens.FindByHash(jwt.HashToken(req.RefreshToken.Trim()));
            if (rec != null && rec.UserId == user.Id && rec.RevokedAtUtc == null)
            {
                rec.RevokedAtUtc = now;
                refreshTokens.Update(rec);
            }
        }

        access.Log(user, null, AuditAction.AuthLogout, user.Username, L.T("Signed out of the current session"), true, ip);
    }

    public AuthSessionResponse ChangePassword(int userId, int orgId, ChangePasswordReq req, string? deviceInfo = null, string? ip = null)
    {
        var user = access.RequireActiveUser(userId);
        access.RequireSessionOrg(userId, orgId);
        if (!passwordHasher.Verify(req.CurrentPassword ?? "", user.PasswordHash))
            throw new UnauthorizedDomainException(L.T("The current password is incorrect"));

        AccessControlService.ValidatePassword(req.NewPassword);
        user.PasswordHash = passwordHasher.Hash(req.NewPassword);
        user.TokenVersion++;
        users.Update(user);
        refreshTokens.RevokeAllForUser(user.Id, DateTime.UtcNow);

        access.Log(user, null, AuditAction.AuthPasswordChanged, user.Username, L.T("The user changed the password and refreshed all tokens"), true, ip);
        return IssueSession(user, orgId, deviceInfo, ip);
    }

    /// The current user, their organization, and the books they can open in this organization.
    public MeResponse GetMe(int userId, int orgId, int? requestedBookId = null)
    {
        var user = access.RequireActiveUser(userId);
        var org = access.RequireSessionOrg(userId, orgId);
        var accessible = access.GetUserBookAccess(userId, includeArchived: false, orgId: org.Id);
        var prefs = preferences.GetEffective(userId, requestedBookId);

        int? activeBookId = requestedBookId ?? prefs.Global.DefaultBookId ?? accessible.FirstOrDefault(b => b.IsDefault)?.BookId ?? accessible.FirstOrDefault()?.BookId;
        var activeBook = activeBookId is int bid ? accessible.FirstOrDefault(b => b.BookId == bid) : null;
        if (activeBook == null && accessible.Count > 0)
        {
            activeBook = accessible[0];
            activeBookId = activeBook.BookId;
        }

        var activePerms = activeBookId is int abid ? access.GetEffectivePermissions(userId, abid) : [];
        var effectivePrefs = preferences.GetEffective(userId, activeBookId);

        return new MeResponse(
            AccessControlService.ToView(user),
            activeBookId,
            activeBook?.BookCode,
            activePerms,
            accessible,
            effectivePrefs,
            access.OrgSession(userId, org));
    }

    AuthSessionResponse IssueSession(UserAccount user, int orgId, string? deviceInfo, string? ip) =>
        IssueSession(user, orgId, deviceInfo, ip, out _);

    AuthSessionResponse IssueSession(UserAccount user, int orgId, string? deviceInfo, string? ip, out string refreshRecordId)
    {
        var org = access.RequireSessionOrg(user.Id, orgId);
        var issuedAccess = jwt.IssueAccessToken(user, org.Id);
        var rawRefresh = jwt.GenerateRefreshToken();
        var now = DateTime.UtcNow;
        var refreshExp = now.Add(jwt.RefreshTokenLifetime);
        refreshRecordId = Guid.NewGuid().ToString("N")[..16];

        refreshTokens.Add(new RefreshTokenRecord
        {
            Id = refreshRecordId,
            UserId = user.Id,
            OrgId = org.Id,
            TokenHash = jwt.HashToken(rawRefresh),
            DeviceInfo = string.IsNullOrWhiteSpace(deviceInfo) ? (ip ?? "web") : deviceInfo.Trim(),
            IssuedAtUtc = now,
            ExpiresAtUtc = refreshExp
        });

        var books = access.GetUserBookAccess(user.Id, includeArchived: false, orgId: org.Id);
        var prefs = preferences.GetEffective(user.Id);

        return new AuthSessionResponse(
            issuedAccess.Token,
            "Bearer",
            issuedAccess.ExpiresAtUtc,
            rawRefresh,
            refreshExp,
            AccessControlService.ToView(user),
            books,
            prefs,
            access.OrgSession(user.Id, org));
    }
}
