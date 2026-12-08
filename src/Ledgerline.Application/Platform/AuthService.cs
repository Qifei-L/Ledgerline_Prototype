using Ledgerline.Domain.Abstractions;
using Ledgerline.Domain.Platform;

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
        var login = AccessControlService.NormalizeRequired(req.Login, "用户名或邮箱");
        if (string.IsNullOrEmpty(req.Password))
            throw new UnauthorizedDomainException("用户名或密码错误");

        var user = users.FindByUsernameOrEmail(login);
        if (user == null || !passwordHasher.Verify(req.Password, user.PasswordHash))
        {
            access.Log(user, null, AuditAction.AuthLoginFailed, login, "用户名或密码错误", false, ip);
            throw new UnauthorizedDomainException("用户名或密码错误");
        }

        if (!user.IsActive)
        {
            access.Log(user, null, AuditAction.AuthLoginFailed, user.Username, "账号已停用", false, ip);
            throw new UnauthorizedDomainException("账号已被停用，请联系管理员");
        }

        user.LastLoginAtUtc = DateTime.UtcNow;
        users.Update(user);

        var session = IssueSession(user, req.DeviceInfo, ip);
        access.Log(user, session.Preferences.Global.DefaultBookId, AuditAction.AuthLogin, user.Username,
            $"登录成功（设备：{req.DeviceInfo ?? "web"}）", true, ip);
        return session;
    }

    public AuthSessionResponse Register(RegisterReq req, string? ip = null)
    {
        var username = AccessControlService.NormalizeRequired(req.Username, "用户名");
        var email = AccessControlService.NormalizeRequired(req.Email, "邮箱").ToLowerInvariant();
        AccessControlService.ValidatePassword(req.Password);

        if (users.UsernameExists(username)) throw new ConflictDomainException($"用户名已存在：{username}");
        if (users.EmailExists(email)) throw new ConflictDomainException($"邮箱已存在：{email}");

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

        // Grant default read-only access to the default DEMO book so newly registered users have a landing workspace
        var defaultBook = bookManager.GetDefaultBookRecord();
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

        var session = IssueSession(created, req.DeviceInfo, ip);
        access.Log(created, defaultBook.Id, AuditAction.AuthRegister, created.Username,
            $"自主注册并默认加入账套 {defaultBook.Code}（viewer）", true, ip);
        return session;
    }

    public AuthSessionResponse Refresh(RefreshReq req, string? ip = null)
    {
        var raw = AccessControlService.NormalizeRequired(req.RefreshToken, "RefreshToken");
        var hash = jwt.HashToken(raw);
        var record = refreshTokens.FindByHash(hash)
            ?? throw new UnauthorizedDomainException("刷新令牌无效或已过期");

        var user = users.FindById(record.UserId)
            ?? throw new UnauthorizedDomainException("关联用户不存在");

        // Reuse detection: if an already-revoked refresh token is presented again, revoke ALL active sessions for that user
        if (record.RevokedAtUtc != null)
        {
            refreshTokens.RevokeAllForUser(user.Id, DateTime.UtcNow);
            user.TokenVersion++;
            users.Update(user);
            access.Log(user, null, AuditAction.AuthRefreshReuseDetected, user.Username,
                $"检测到已吊销 RefreshToken 重放（{record.Id}），已强制吊销该用户全部会话", false, ip);
            throw new UnauthorizedDomainException("检测到刷新令牌异常重用，已出于安全原因退出所有设备，请重新登录");
        }

        if (DateTime.UtcNow >= record.ExpiresAtUtc)
            throw new UnauthorizedDomainException("刷新令牌已过期，请重新登录");

        if (!user.IsActive)
            throw new UnauthorizedDomainException("账号已被停用");

        var nextSession = IssueSession(user, req.DeviceInfo ?? record.DeviceInfo, ip, out var nextRecordId);
        record.RevokedAtUtc = DateTime.UtcNow;
        record.ReplacedByTokenId = nextRecordId;
        refreshTokens.Update(record);

        access.Log(user, null, AuditAction.AuthRefresh, user.Username, $"刷新会话令牌（轮换 {record.Id} → {nextRecordId}）", true, ip);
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
            access.Log(user, null, AuditAction.AuthLogoutAll, user.Username, "退出所有设备并递增 TokenVersion", true, ip);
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

        access.Log(user, null, AuditAction.AuthLogout, user.Username, "退出当前会话", true, ip);
    }

    public AuthSessionResponse ChangePassword(int userId, ChangePasswordReq req, string? deviceInfo = null, string? ip = null)
    {
        var user = access.RequireActiveUser(userId);
        if (!passwordHasher.Verify(req.CurrentPassword ?? "", user.PasswordHash))
            throw new UnauthorizedDomainException("当前密码不正确");

        AccessControlService.ValidatePassword(req.NewPassword);
        user.PasswordHash = passwordHasher.Hash(req.NewPassword);
        user.TokenVersion++;
        users.Update(user);
        refreshTokens.RevokeAllForUser(user.Id, DateTime.UtcNow);

        access.Log(user, null, AuditAction.AuthPasswordChanged, user.Username, "用户修改密码并刷新全部令牌", true, ip);
        return IssueSession(user, deviceInfo, ip);
    }

    public MeResponse GetMe(int userId, int? requestedBookId = null)
    {
        var user = access.RequireActiveUser(userId);
        var accessible = access.GetUserBookAccess(userId, includeArchived: false);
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
            effectivePrefs);
    }

    AuthSessionResponse IssueSession(UserAccount user, string? deviceInfo, string? ip) =>
        IssueSession(user, deviceInfo, ip, out _);

    AuthSessionResponse IssueSession(UserAccount user, string? deviceInfo, string? ip, out string refreshRecordId)
    {
        var issuedAccess = jwt.IssueAccessToken(user);
        var rawRefresh = jwt.GenerateRefreshToken();
        var now = DateTime.UtcNow;
        var refreshExp = now.Add(jwt.RefreshTokenLifetime);
        refreshRecordId = Guid.NewGuid().ToString("N")[..16];

        refreshTokens.Add(new RefreshTokenRecord
        {
            Id = refreshRecordId,
            UserId = user.Id,
            TokenHash = jwt.HashToken(rawRefresh),
            DeviceInfo = string.IsNullOrWhiteSpace(deviceInfo) ? (ip ?? "web") : deviceInfo.Trim(),
            IssuedAtUtc = now,
            ExpiresAtUtc = refreshExp
        });

        var books = access.GetUserBookAccess(user.Id, includeArchived: false);
        var prefs = preferences.GetEffective(user.Id);

        return new AuthSessionResponse(
            issuedAccess.Token,
            "Bearer",
            issuedAccess.ExpiresAtUtc,
            rawRefresh,
            refreshExp,
            AccessControlService.ToView(user),
            books,
            prefs);
    }
}
