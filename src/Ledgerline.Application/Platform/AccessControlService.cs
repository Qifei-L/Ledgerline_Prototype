using Ledgerline.Domain.Abstractions;
using Ledgerline.Domain.Platform;
using Ledgerline.Domain.Abstractions.ManagementStore;

namespace Ledgerline.Application.Platform;

/// Manages users, roles, book-scoped memberships, permission evaluation, and security audit logging.
/// 用户在组织里登录；组织拥有账套；用户管理（新建、修改、停用、重置密码、分配账套角色）凭组织管理员身份（Owner / Admin），不看账套权限。
public sealed class AccessControlService(
    IUserStore users,
    IRoleStore roles,
    IMembershipStore memberships,
    IBookRegistryStore books,
    IRefreshTokenStore refreshTokens,
    IPasswordHasher passwordHasher,
    IAuthAuditStore audit,
    IOrgStore orgs)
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

    // ---------- Organizations ----------

    /// 登录进哪个组织：写了组织代码就进那个（要是它的成员；超级管理员可进任何组织）；没写时只在一个组织里就进它，
    /// 不在任何组织或在多个组织里都拒绝，不替用户挑。
    public Organization ResolveLoginOrg(UserAccount user, string? orgCode)
    {
        var mine = orgs.ListMembershipsByUser(user.Id).Select(m => orgs.FindById(m.OrgId)).OfType<Organization>().ToList();
        if (!string.IsNullOrWhiteSpace(orgCode))
        {
            var org = orgs.FindByCode(orgCode.Trim()) ?? throw new UnauthorizedDomainException($"组织不存在：{orgCode.Trim()}");
            if (!user.IsSuperAdmin && mine.All(o => o.Id != org.Id))
                throw new UnauthorizedDomainException($"你不是组织 {org.Name} 的成员");
            return org;
        }
        return mine.Count switch
        {
            1 => mine[0],
            0 => throw new UnauthorizedDomainException("你还没有加入任何组织，请联系组织管理员"),
            _ => throw new UnauthorizedDomainException("你在多个组织里，请写明要进入哪个组织")
        };
    }

    /// 会话里的组织还能不能用：组织还在，用户还是它的成员（超级管理员不要求成员关系）。
    public Organization RequireSessionOrg(int userId, int orgId)
    {
        var user = RequireActiveUser(userId);
        var org = orgs.FindById(orgId) ?? throw new UnauthorizedDomainException("组织不存在，请重新登录");
        if (!user.IsSuperAdmin && orgs.FindMembership(orgId, userId) == null)
            throw new UnauthorizedDomainException($"你已不是组织 {org.Name} 的成员，请重新登录");
        return org;
    }

    public bool IsOrgMember(int userId, int orgId) =>
        users.FindById(userId) is { IsActive: true } u && orgs.FindById(orgId) != null && (u.IsSuperAdmin || orgs.FindMembership(orgId, userId) != null);

    /// 组织管理员：组织的 Owner / Admin 成员；超级管理员也算。
    public bool IsOrgAdmin(int userId, int orgId)
    {
        var user = users.FindById(userId);
        if (user == null || !user.IsActive || orgs.FindById(orgId) == null) return false;
        if (user.IsSuperAdmin) return true;
        return orgs.FindMembership(orgId, userId)?.Role is OrgRole.Owner or OrgRole.Admin;
    }

    public UserAccount RequireOrgAdmin(int userId, int orgId)
    {
        var user = RequireActiveUser(userId);
        if (!IsOrgAdmin(userId, orgId))
            throw new ForbiddenDomainException("只有组织管理员可以管理用户");
        return user;
    }

    public OrgSessionView OrgSession(int userId, Organization org) => new(org.Id, org.Code, org.Name, IsOrgAdmin(userId, org.Id));

    /// 账套属于哪个组织（一本账套最多属于一个组织）；不属于任何组织返回 null。
    public Organization? OrgOfBook(int bookId) => orgs.List().FirstOrDefault(o => o.BookIds.Contains(bookId));

    /// 组织管理员看的本组织账套（不含已归档的）。
    public IReadOnlyList<OrgBookView> OrgBooks(int actorUserId, int orgId)
    {
        RequireOrgAdmin(actorUserId, orgId);
        var org = orgs.FindById(orgId)!;
        return books.List(includeArchived: false).Where(b => org.BookIds.Contains(b.Id))
            .Select(b => new OrgBookView(b.Id, b.Code, b.Name)).ToList();
    }

    /// 组织管理员看的本组织成员，以及他们在本组织各账套里的角色。
    public IReadOnlyList<OrgUserView> ListOrgUsers(int actorUserId, int orgId)
    {
        RequireOrgAdmin(actorUserId, orgId);
        var org = orgs.FindById(orgId)!;
        var allRoles = roles.List().ToDictionary(r => r.Id);
        var result = new List<OrgUserView>();
        foreach (var m in orgs.ListMembers(orgId))
        {
            var u = users.FindById(m.UserId);
            if (u == null) continue;
            var bookRoles = memberships.ListByUser(u.Id)
                .Where(bm => org.BookIds.Contains(bm.BookId) && allRoles.ContainsKey(bm.RoleId))
                .Select(bm => new OrgBookRoleView(bm.BookId, allRoles[bm.RoleId].Code, allRoles[bm.RoleId].Name))
                .ToList();
            result.Add(new OrgUserView(ToView(u), bookRoles));
        }
        return result.OrderBy(x => x.User.Id).ToList();
    }

    /// 自助注册时把新用户加为组织的普通成员。
    internal void AddOrgMember(int orgId, int userId) =>
        orgs.UpsertMembership(new OrgMembership { OrgId = orgId, UserId = userId, Role = OrgRole.Member, JoinedAtUtc = DateTime.UtcNow });

    /// 被管理的用户要是本组织成员。
    void RequireInOrg(int orgId, UserAccount target)
    {
        if (orgs.FindMembership(orgId, target.Id) == null)
            throw new ForbiddenDomainException($"用户 {target.Username} 不在本组织");
    }

    /// 管账套成员要是这本账套所属组织的管理员；返回那个组织。
    Organization RequireBookOrgAdmin(int actorUserId, BookRecord book)
    {
        var org = OrgOfBook(book.Id) ?? throw new ForbiddenDomainException($"账套 {book.Code} 不属于任何组织");
        RequireOrgAdmin(actorUserId, org.Id);
        return org;
    }

    /// 这个用户能打开的账套；给了组织就只算这个组织的账套。
    public IReadOnlyList<UserBookAccessView> GetUserBookAccess(int userId, bool includeArchived = false, int? orgId = null)
    {
        var user = RequireActiveUser(userId);
        var orgBooks = orgId is int oid ? (orgs.FindById(oid)?.BookIds ?? []) : null;
        var allBooks = books.List(includeArchived).Where(b => orgBooks == null || orgBooks.Contains(b.Id)).ToList();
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

    /// 组织管理员在本组织里新建用户：新用户成为本组织成员；给了初始账套就要是本组织的账套。
    public UserView CreateUser(int actorUserId, int orgId, CreateUserReq req, string? ip = null)
    {
        var actor = RequireOrgAdmin(actorUserId, orgId);
        var org = orgs.FindById(orgId)!;
        if (req.InitialBookId is int ib && !org.BookIds.Contains(ib))
            throw new ForbiddenDomainException($"账套 #{ib} 不属于本组织");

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

        orgs.UpsertMembership(new OrgMembership
        {
            OrgId = orgId,
            UserId = created.Id,
            Role = OrgRole.Member,
            JoinedAtUtc = DateTime.UtcNow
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

        Log(actor, null, AuditAction.UserCreated, created.Username, $"创建用户 #{created.Id}（{created.Email}），加入组织 {org.Code}", true, ip);
        return ToView(created);
    }

    /// 组织管理员修改本组织成员（含停用）。
    public UserView UpdateUser(int actorUserId, int orgId, int targetUserId, UpdateUserReq req, string? ip = null)
    {
        var actor = RequireOrgAdmin(actorUserId, orgId);

        var target = users.FindById(targetUserId) ?? throw new NotFoundDomainException($"用户不存在：#{targetUserId}");
        RequireInOrg(orgId, target);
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
        Log(actor, null, AuditAction.UserUpdated, updated.Username,
            $"更新用户 #{updated.Id}（Active={updated.IsActive}, SuperAdmin={updated.IsSuperAdmin}）", true, ip);
        return ToView(updated);
    }

    /// 组织管理员给本组织成员重设密码。
    public void AdminResetPassword(int actorUserId, int orgId, int targetUserId, string newPassword, string? ip = null)
    {
        var actor = RequireOrgAdmin(actorUserId, orgId);
        ValidatePassword(newPassword);

        var target = users.FindById(targetUserId) ?? throw new NotFoundDomainException($"用户不存在：#{targetUserId}");
        RequireInOrg(orgId, target);
        target.PasswordHash = passwordHasher.Hash(newPassword);
        target.TokenVersion++;
        users.Update(target);
        refreshTokens.RevokeAllForUser(target.Id, DateTime.UtcNow);
        Log(actor, null, AuditAction.UserPasswordReset, target.Username, $"管理员重置密码并吊销所有会话", true, ip);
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

    /// 账套成员：账套所属组织的管理员可以看，账套里有「查看用户」权限的人也可以看。
    public IReadOnlyList<BookMemberView> ListBookMembers(int actorUserId, int bookId)
    {
        RequireActiveUser(actorUserId);
        if (books.FindById(bookId) == null) throw new NotFoundDomainException($"账套不存在：#{bookId}");
        if (!(OrgOfBook(bookId) is { } org && IsOrgAdmin(actorUserId, org.Id)))
            RequirePermission(actorUserId, bookId, Permissions.UsersRead);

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

    /// 分配账套角色：账套所属组织的管理员，给本组织成员。
    public BookMemberView AssignBookMember(int actorUserId, int bookId, int targetUserId, AssignMemberReq req, string? ip = null)
    {
        var actor = RequireActiveUser(actorUserId);
        var book = books.FindById(bookId) ?? throw new NotFoundDomainException($"账套不存在：#{bookId}");
        var org = RequireBookOrgAdmin(actorUserId, book);
        var target = users.FindById(targetUserId) ?? throw new NotFoundDomainException($"用户不存在：#{targetUserId}");
        RequireInOrg(org.Id, target);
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

    /// 移出账套成员：账套所属组织的管理员。
    public void RemoveBookMember(int actorUserId, int bookId, int targetUserId, string? ip = null)
    {
        var actor = RequireActiveUser(actorUserId);
        var book = books.FindById(bookId) ?? throw new NotFoundDomainException($"账套不存在：#{bookId}");
        RequireBookOrgAdmin(actorUserId, book);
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
