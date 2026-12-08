using Ledgerline.Domain.Abstractions;
using Ledgerline.Domain.Platform;

namespace Ledgerline.Application.Platform;

/// Manages users, roles, book-scoped memberships, permission evaluation, and security audit logging.
public sealed class AccessControlService(
    IUserStore users,
    IRoleStore roles,
    IMembershipStore memberships,
    IBookRegistryStore books,
    IRefreshTokenStore refreshTokens,
    IPasswordHasher passwordHasher,
    IAuthAuditStore audit)
{
    public UserAccount? FindUser(int userId) => users.FindById(userId);

    public UserAccount RequireUser(int userId) =>
        users.FindById(userId) ?? throw new UnauthorizedDomainException("用户不存在或已失效");

    public UserAccount RequireActiveUser(int userId)
    {
        var user = RequireUser(userId);
        if (!user.IsActive) throw new UnauthorizedDomainException("账号已被停用");
        return user;
    }

    public bool CanAccessBook(int userId, int bookId)
    {
        var user = users.FindById(userId);
        if (user == null || !user.IsActive) return false;
        if (books.FindById(bookId) == null) return false;
        return user.IsSuperAdmin || memberships.Find(userId, bookId) != null;
    }

    public IReadOnlyList<string> GetEffectivePermissions(int userId, int? bookId)
    {
        var user = users.FindById(userId);
        if (user == null || !user.IsActive) return [];
        if (user.IsSuperAdmin) return Permissions.Catalog.Select(p => p.Code).ToList();

        if (bookId is int bid)
        {
            var m = memberships.Find(userId, bid);
            if (m == null) return [];
            var role = roles.FindById(m.RoleId);
            return role == null ? [] : role.Permissions.OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToList();
        }

        // Across all books when no specific book is selected (e.g. global user/book list)
        var union = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var m in memberships.ListByUser(userId))
        {
            var role = roles.FindById(m.RoleId);
            if (role != null) union.UnionWith(role.Permissions);
        }
        return union.OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public bool HasPermission(int userId, int? bookId, string permission)
    {
        var user = users.FindById(userId);
        if (user == null || !user.IsActive) return false;
        if (user.IsSuperAdmin) return true;

        if (bookId is int bid)
        {
            var m = memberships.Find(userId, bid);
            if (m == null) return false;
            var role = roles.FindById(m.RoleId);
            return role != null && role.Permissions.Contains(permission);
        }

        return memberships.ListByUser(userId)
            .Select(m => roles.FindById(m.RoleId))
            .Any(r => r != null && r.Permissions.Contains(permission));
    }

    public void RequirePermission(int userId, int? bookId, string permission)
    {
        RequireActiveUser(userId);
        if (!HasPermission(userId, bookId, permission))
            throw new ForbiddenDomainException($"缺少所需权限：{permission}", permission);
    }

    public IReadOnlyList<UserBookAccessView> GetUserBookAccess(int userId, bool includeArchived = false)
    {
        var user = RequireActiveUser(userId);
        var allBooks = books.List(includeArchived);
        var allRoles = roles.List().ToDictionary(r => r.Id);
        var userMemberships = memberships.ListByUser(userId).ToDictionary(m => m.BookId);
        var result = new List<UserBookAccessView>();

        foreach (var b in allBooks)
        {
            if (userMemberships.TryGetValue(b.Id, out var mem) && allRoles.TryGetValue(mem.RoleId, out var role))
            {
                var perms = user.IsSuperAdmin
                    ? Permissions.Catalog.Select(p => p.Code).ToList()
                    : role.Permissions.OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToList();
                result.Add(new UserBookAccessView(
                    b.Id, b.Code, b.Name, b.Country, b.Currency, b.Status.ToString(),
                    role.Id, role.Code, role.Name, mem.IsDefault, perms));
            }
            else if (user.IsSuperAdmin)
            {
                var ownerRole = roles.FindByCode("owner");
                result.Add(new UserBookAccessView(
                    b.Id, b.Code, b.Name, b.Country, b.Currency, b.Status.ToString(),
                    ownerRole?.Id ?? 0, "superadmin", "超级管理员", false,
                    Permissions.Catalog.Select(p => p.Code).ToList()));
            }
        }
        return result;
    }

    // ---------- Users ----------

    public IReadOnlyList<UserView> ListUsers(int actorUserId, int? activeBookId)
    {
        RequirePermission(actorUserId, activeBookId, Permissions.UsersRead);
        return users.List().Select(ToView).ToList();
    }

    public UserView CreateUser(int actorUserId, int? activeBookId, CreateUserReq req, string? ip = null)
    {
        var actor = RequireActiveUser(actorUserId);
        RequirePermission(actorUserId, activeBookId, Permissions.UsersManage);

        var username = NormalizeRequired(req.Username, "用户名");
        var email = NormalizeRequired(req.Email, "邮箱").ToLowerInvariant();
        ValidatePassword(req.Password);
        if (users.UsernameExists(username)) throw new ConflictDomainException($"用户名已存在：{username}");
        if (users.EmailExists(email)) throw new ConflictDomainException($"邮箱已存在：{email}");
        if (req.IsSuperAdmin && !actor.IsSuperAdmin)
            throw new ForbiddenDomainException("只有超级管理员可以授予超级管理员身份");

        var created = users.Add(new UserAccount
        {
            Username = username,
            Email = email,
            DisplayName = string.IsNullOrWhiteSpace(req.DisplayName) ? username : req.DisplayName.Trim(),
            PasswordHash = passwordHasher.Hash(req.Password),
            IsSuperAdmin = req.IsSuperAdmin,
            IsActive = true,
            TokenVersion = 1,
            CreatedAtUtc = DateTime.UtcNow
        });

        if (req.InitialBookId is int bid && !string.IsNullOrWhiteSpace(req.InitialRoleCode))
        {
            var book = books.FindById(bid) ?? throw new NotFoundDomainException($"账套不存在：#{bid}");
            var role = roles.FindByCode(req.InitialRoleCode.Trim()) ?? throw new NotFoundDomainException($"角色不存在：{req.InitialRoleCode}");
            memberships.Upsert(new BookMembership
            {
                UserId = created.Id,
                BookId = book.Id,
                RoleId = role.Id,
                IsDefault = true,
                AssignedAtUtc = DateTime.UtcNow,
                AssignedByUserId = actorUserId
            });
        }

        Log(actor, activeBookId, AuditAction.UserCreated, created.Username, $"创建用户 #{created.Id}（{created.Email}）", true, ip);
        return ToView(created);
    }

    public UserView UpdateUser(int actorUserId, int? activeBookId, int targetUserId, UpdateUserReq req, string? ip = null)
    {
        var actor = RequireActiveUser(actorUserId);
        RequirePermission(actorUserId, activeBookId, Permissions.UsersManage);

        var target = users.FindById(targetUserId) ?? throw new NotFoundDomainException($"用户不存在：#{targetUserId}");
        if (req.Email != null)
        {
            var email = NormalizeRequired(req.Email, "邮箱").ToLowerInvariant();
            if (users.EmailExists(email, target.Id)) throw new ConflictDomainException($"邮箱已存在：{email}");
            target.Email = email;
        }
        if (req.DisplayName != null)
            target.DisplayName = NormalizeRequired(req.DisplayName, "显示名称");

        if (req.IsSuperAdmin is bool sa && sa != target.IsSuperAdmin)
        {
            if (!actor.IsSuperAdmin) throw new ForbiddenDomainException("只有超级管理员可以变更超级管理员标识");
            if (!sa && users.List().Count(u => u.IsSuperAdmin && u.IsActive) <= 1)
                throw new ArgumentException("系统至少需要保留一名启用中的超级管理员");
            target.IsSuperAdmin = sa;
            target.TokenVersion++;
        }

        if (req.IsActive is bool active && active != target.IsActive)
        {
            if (target.Id == actor.Id && !active)
                throw new ArgumentException("不能停用当前登录账号");
            if (!active && target.IsSuperAdmin && users.List().Count(u => u.IsSuperAdmin && u.IsActive) <= 1)
                throw new ArgumentException("不能停用最后一名超级管理员");
            target.IsActive = active;
            if (!active)
            {
                target.TokenVersion++;
                refreshTokens.RevokeAllForUser(target.Id, DateTime.UtcNow);
            }
        }

        var updated = users.Update(target);
        Log(actor, activeBookId, AuditAction.UserUpdated, updated.Username,
            $"更新用户 #{updated.Id}（Active={updated.IsActive}, SuperAdmin={updated.IsSuperAdmin}）", true, ip);
        return ToView(updated);
    }

    public void AdminResetPassword(int actorUserId, int? activeBookId, int targetUserId, string newPassword, string? ip = null)
    {
        var actor = RequireActiveUser(actorUserId);
        RequirePermission(actorUserId, activeBookId, Permissions.UsersManage);
        ValidatePassword(newPassword);

        var target = users.FindById(targetUserId) ?? throw new NotFoundDomainException($"用户不存在：#{targetUserId}");
        target.PasswordHash = passwordHasher.Hash(newPassword);
        target.TokenVersion++;
        users.Update(target);
        refreshTokens.RevokeAllForUser(target.Id, DateTime.UtcNow);
        Log(actor, activeBookId, AuditAction.UserPasswordReset, target.Username, $"管理员重置密码并吊销所有会话", true, ip);
    }

    // ---------- Roles ----------

    public IReadOnlyList<RoleDefinition> ListRoles() => roles.List();

    public RoleDefinition CreateRole(int actorUserId, int? activeBookId, CreateRoleReq req, string? ip = null)
    {
        var actor = RequireActiveUser(actorUserId);
        RequirePermission(actorUserId, activeBookId, Permissions.RolesManage);

        var code = NormalizeRequired(req.Code, "角色代码").ToLowerInvariant();
        var name = NormalizeRequired(req.Name, "角色名称");
        if (roles.CodeExists(code)) throw new ConflictDomainException($"角色代码已存在：{code}");
        var perms = ValidatePermissions(req.Permissions);

        var created = roles.Add(new RoleDefinition
        {
            Code = code,
            Name = name,
            Description = req.Description?.Trim() ?? "",
            IsSystem = false,
            Permissions = perms
        });
        Log(actor, activeBookId, AuditAction.RoleCreated, created.Code, $"创建自定义角色 {created.Name}（{created.Permissions.Count} 项权限）", true, ip);
        return created;
    }

    public RoleDefinition UpdateRole(int actorUserId, int? activeBookId, int roleId, UpdateRoleReq req, string? ip = null)
    {
        var actor = RequireActiveUser(actorUserId);
        RequirePermission(actorUserId, activeBookId, Permissions.RolesManage);

        var role = roles.FindById(roleId) ?? throw new NotFoundDomainException($"角色不存在：#{roleId}");
        if (role.Code.Equals("owner", StringComparison.OrdinalIgnoreCase) && req.Permissions != null)
            throw new ArgumentException("内置 owner 角色的权限集合不可削减");

        if (req.Name != null) role.Name = NormalizeRequired(req.Name, "角色名称");
        if (req.Description != null) role.Description = req.Description.Trim();
        if (req.Permissions != null) role.Permissions = ValidatePermissions(req.Permissions);

        var updated = roles.Update(role);
        Log(actor, activeBookId, AuditAction.RoleUpdated, updated.Code, $"更新角色 {updated.Name}（{updated.Permissions.Count} 项权限）", true, ip);
        return updated;
    }

    public void DeleteRole(int actorUserId, int? activeBookId, int roleId, string? ip = null)
    {
        var actor = RequireActiveUser(actorUserId);
        RequirePermission(actorUserId, activeBookId, Permissions.RolesManage);

        var role = roles.FindById(roleId) ?? throw new NotFoundDomainException($"角色不存在：#{roleId}");
        if (role.IsSystem) throw new ArgumentException($"系统内置角色 {role.Code} 不可删除");

        // Ensure no book membership references this role
        foreach (var b in books.List(includeArchived: true))
        {
            if (memberships.ListByBook(b.Id).Any(m => m.RoleId == roleId))
                throw new ConflictDomainException($"角色 {role.Code} 仍被账套 {b.Code} 的成员使用，请先调整成员角色");
        }

        roles.Delete(roleId);
        Log(actor, activeBookId, AuditAction.RoleDeleted, role.Code, $"删除自定义角色 {role.Name}", true, ip);
    }

    // ---------- Book Memberships ----------

    public IReadOnlyList<BookMemberView> ListBookMembers(int actorUserId, int bookId)
    {
        RequirePermission(actorUserId, bookId, Permissions.UsersRead);
        if (books.FindById(bookId) == null) throw new NotFoundDomainException($"账套不存在：#{bookId}");

        var allRoles = roles.List().ToDictionary(r => r.Id);
        var result = new List<BookMemberView>();
        foreach (var m in memberships.ListByBook(bookId))
        {
            var u = users.FindById(m.UserId);
            if (u == null || !allRoles.TryGetValue(m.RoleId, out var r)) continue;
            result.Add(new BookMemberView(
                u.Id, u.Username, u.DisplayName, u.Email, u.IsActive, u.IsSuperAdmin,
                r.Id, r.Code, r.Name, m.IsDefault, m.AssignedAtUtc));
        }
        return result.OrderBy(x => x.RoleId).ThenBy(x => x.Username).ToList();
    }

    public BookMemberView AssignBookMember(int actorUserId, int bookId, int targetUserId, AssignMemberReq req, string? ip = null)
    {
        var actor = RequireActiveUser(actorUserId);
        RequirePermission(actorUserId, bookId, Permissions.UsersManage);

        var book = books.FindById(bookId) ?? throw new NotFoundDomainException($"账套不存在：#{bookId}");
        var target = users.FindById(targetUserId) ?? throw new NotFoundDomainException($"用户不存在：#{targetUserId}");
        var role = roles.FindByCode(NormalizeRequired(req.RoleCode, "角色代码"))
            ?? throw new NotFoundDomainException($"角色不存在：{req.RoleCode}");

        if (req.IsDefault)
        {
            foreach (var existing in memberships.ListByUser(targetUserId).Where(m => m.IsDefault && m.BookId != bookId))
            {
                existing.IsDefault = false;
                memberships.Upsert(existing);
            }
        }

        var saved = memberships.Upsert(new BookMembership
        {
            UserId = target.Id,
            BookId = book.Id,
            RoleId = role.Id,
            IsDefault = req.IsDefault,
            AssignedAtUtc = DateTime.UtcNow,
            AssignedByUserId = actorUserId
        });

        Log(actor, book.Id, AuditAction.MemberAssigned, $"{book.Code}:{target.Username}",
            $"分配角色 {role.Code}（{role.Name}）", true, ip);

        return new BookMemberView(
            target.Id, target.Username, target.DisplayName, target.Email, target.IsActive, target.IsSuperAdmin,
            role.Id, role.Code, role.Name, saved.IsDefault, saved.AssignedAtUtc);
    }

    public void RemoveBookMember(int actorUserId, int bookId, int targetUserId, string? ip = null)
    {
        var actor = RequireActiveUser(actorUserId);
        RequirePermission(actorUserId, bookId, Permissions.UsersManage);

        var book = books.FindById(bookId) ?? throw new NotFoundDomainException($"账套不存在：#{bookId}");
        var target = users.FindById(targetUserId) ?? throw new NotFoundDomainException($"用户不存在：#{targetUserId}");
        var current = memberships.Find(targetUserId, bookId)
            ?? throw new NotFoundDomainException($"用户 {target.Username} 不是账套 {book.Code} 的成员");

        var ownerRole = roles.FindByCode("owner");
        if (ownerRole != null && current.RoleId == ownerRole.Id)
        {
            var ownerCount = memberships.ListByBook(bookId).Count(m => m.RoleId == ownerRole.Id);
            if (ownerCount <= 1)
                throw new ArgumentException($"账套 {book.Code} 至少需要保留一名账套所有者（owner）");
        }

        memberships.Remove(targetUserId, bookId);
        Log(actor, book.Id, AuditAction.MemberRemoved, $"{book.Code}:{target.Username}", "移出账套成员", true, ip);
    }

    public IReadOnlyList<AuthAuditEntry> QueryAudit(int actorUserId, int? activeBookId, int? filterBookId = null, string? actionPrefix = null, int limit = 100)
    {
        RequirePermission(actorUserId, activeBookId, Permissions.AuditRead);
        return audit.Query(bookId: filterBookId, actionPrefix: actionPrefix, limit: Math.Clamp(limit, 1, 500));
    }

    // ---------- Helpers ----------

    public static UserView ToView(UserAccount u) => new(
        u.Id, u.Username, u.Email, u.DisplayName, u.IsSuperAdmin, u.IsActive,
        u.TokenVersion, u.CreatedAtUtc, u.LastLoginAtUtc);

    public static void ValidatePassword(string password)
    {
        if (string.IsNullOrWhiteSpace(password) || password.Length < 6)
            throw new ArgumentException("密码长度不能少于 6 位");
    }

    public static string NormalizeRequired(string? value, string label)
    {
        var v = value?.Trim() ?? "";
        if (v == "") throw new ArgumentException($"{label}不能为空");
        return v;
    }

    static HashSet<string> ValidatePermissions(IEnumerable<string> codes)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in codes)
        {
            var c = raw?.Trim() ?? "";
            if (c == "") continue;
            if (!Permissions.IsValid(c)) throw new ArgumentException($"未知权限代码：{c}");
            set.Add(c);
        }
        return set;
    }

    public void Log(UserAccount? actor, int? bookId, AuditAction action, string target, string detail, bool success, string? ip)
    {
        audit.Append(new AuthAuditEntry
        {
            TimestampUtc = DateTime.UtcNow,
            UserId = actor?.Id,
            Actor = actor?.Username ?? "anonymous",
            BookId = bookId,
            Action = action,
            Target = target,
            Detail = detail,
            Success = success,
            IpAddress = ip
        });
    }
}
