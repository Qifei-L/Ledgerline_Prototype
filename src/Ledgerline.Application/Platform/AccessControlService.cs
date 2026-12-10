using Ledgerline.Domain.Abstractions;
using Ledgerline.Domain.Platform;
using Ledgerline.Domain.Abstractions.ManagementStore;

namespace Ledgerline.Application.Platform;

/// Manages users, roles, book-scoped memberships, permission evaluation, and security audit logging.
/// Users sign in to an organization; an organization owns books; user management (create, change, disable, reset password, assign book roles) uses the organization administrator's identity (Owner / Admin) and does not look at book permissions.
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
        users.FindById(userId) ?? throw new UnauthorizedDomainException(L.T("User does not exist or is no longer valid"));

    public UserAccount RequireActiveUser(int userId)
    {
        var user = RequireUser(userId);
        if (!user.IsActive) throw new UnauthorizedDomainException(L.T("The account has been disabled"));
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
            throw new ForbiddenDomainException(L.T("Missing required permission: {0}", permission), permission);
    }

    // ---------- Organizations ----------

    /// Which organization to sign in to: if an organization code is given, that one (the user must be a member; a super administrator can enter any organization); if none is given and the user is in only one organization, that one;
    /// when in no organization or in several it is refused, and the system does not pick for the user.
    public Organization ResolveLoginOrg(UserAccount user, string? orgCode)
    {
        var mine = orgs.ListMembershipsByUser(user.Id).Select(m => orgs.FindById(m.OrgId)).OfType<Organization>().ToList();
        if (!string.IsNullOrWhiteSpace(orgCode))
        {
            var org = orgs.FindByCode(orgCode.Trim()) ?? throw new UnauthorizedDomainException(L.T("Organization does not exist: {0}", orgCode.Trim()));
            if (!user.IsSuperAdmin && mine.All(o => o.Id != org.Id))
                throw new UnauthorizedDomainException(L.T("You are not a member of organization {0}", org.Name));
            return org;
        }
        return mine.Count switch
        {
            1 => mine[0],
            0 => throw new UnauthorizedDomainException(L.T("You have not joined any organization yet; contact the organization administrator")),
            _ => throw new UnauthorizedDomainException(L.T("You belong to several organizations; state which one to enter"))
        };
    }

    /// The organizations this user is a member of (the choices offered at sign-in when there are several).
    public IReadOnlyList<Organization> OrgsOfUser(UserAccount user) =>
        orgs.ListMembershipsByUser(user.Id).Select(m => orgs.FindById(m.OrgId)).OfType<Organization>().ToList();

    /// Whether the installation has any user at all (false only before the first account is created).
    public bool UsersExist() => users.List().Count > 0;

    object _firstAccountLock = new();

    /// First run of an installation with no user yet: the first account becomes the installation owner (super administrator) and the Owner of the organization,
    /// which is created if it does not exist and takes every book that exists; the new owner also gets the book owner role in each of them.
    internal UserAccount CreateFirstAccount(string username, string email, string password, string? displayName, string organizationName, string? ip)
    {
        lock (_firstAccountLock)
        {
            if (users.List().Count > 0)
                throw new ForbiddenDomainException(L.T("This installation already has users; sign in instead"));
            username = NormalizeRequired(username, L.T("Username"));
            email = NormalizeRequired(email, L.T("Email address")).ToLowerInvariant();
            var orgName = NormalizeRequired(organizationName, L.T("Organization name"));
            ValidatePassword(password);

            var now = DateTime.UtcNow;
            var created = users.Add(new UserAccount
            {
                Username = username,
                Email = email,
                DisplayName = string.IsNullOrWhiteSpace(displayName) ? username : displayName.Trim(),
                PasswordHash = passwordHasher.Hash(password),
                IsSuperAdmin = true,
                IsActive = true,
                TokenVersion = 1,
                CreatedAtUtc = now
            });

            var allBooks = books.List(includeArchived: true).Select(b => b.Id).OrderBy(id => id).ToList();
            var org = orgs.FindByCode(OrgAndTokenService.DefaultOrgCode);
            if (org == null)
                org = orgs.Add(new Organization { Code = OrgAndTokenService.DefaultOrgCode, Name = orgName, BookIds = allBooks, CreatedAtUtc = now, UpdatedAtUtc = now });
            else
            {
                org.Name = orgName;
                foreach (var id in allBooks.Where(id => !org.BookIds.Contains(id))) org.BookIds.Add(id);
                org.BookIds.Sort();
                org.UpdatedAtUtc = now;
                org = orgs.Update(org);
            }
            orgs.UpsertMembership(new OrgMembership { OrgId = org.Id, UserId = created.Id, Role = OrgRole.Owner, JoinedAtUtc = now });

            var ownerRole = roles.FindByCode("owner");
            if (ownerRole != null)
                foreach (var bookId in org.BookIds)
                    memberships.Upsert(new BookMembership
                    {
                        UserId = created.Id, BookId = bookId, RoleId = ownerRole.Id,
                        IsDefault = bookId == org.BookIds[0], AssignedAtUtc = now, AssignedByUserId = created.Id
                    });

            Log(created, null, AuditAction.UserCreated, created.Username, L.T("First account created; organization {0} set up", org.Code), true, ip);
            return created;
        }
    }

    /// Whether the organization in the session can still be used: the organization still exists and the user is still its member (a super administrator does not need to be a member).
    public Organization RequireSessionOrg(int userId, int orgId)
    {
        var user = RequireActiveUser(userId);
        var org = orgs.FindById(orgId) ?? throw new UnauthorizedDomainException(L.T("The organization does not exist; sign in again"));
        if (!user.IsSuperAdmin && orgs.FindMembership(orgId, userId) == null)
            throw new UnauthorizedDomainException(L.T("You are no longer a member of organization {0}; sign in again", org.Name));
        return org;
    }

    public bool IsOrgMember(int userId, int orgId) =>
        users.FindById(userId) is { IsActive: true } u && orgs.FindById(orgId) != null && (u.IsSuperAdmin || orgs.FindMembership(orgId, userId) != null);

    /// Organization administrator: an Owner / Admin member of the organization; a super administrator counts too.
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
            throw new ForbiddenDomainException(L.T("Only organization administrators can manage users"));
        return user;
    }

    public OrgSessionView OrgSession(int userId, Organization org) => new(org.Id, org.Code, org.Name, IsOrgAdmin(userId, org.Id));

    /// Which organization a book belongs to (a book belongs to at most one organization); returns null when it belongs to none.
    public Organization? OrgOfBook(int bookId) => orgs.List().FirstOrDefault(o => o.BookIds.Contains(bookId));

    /// The books of this organization that the organization administrator sees (archived ones excluded).
    public IReadOnlyList<OrgBookView> OrgBooks(int actorUserId, int orgId)
    {
        RequireOrgAdmin(actorUserId, orgId);
        var org = orgs.FindById(orgId)!;
        return books.List(includeArchived: false).Where(b => org.BookIds.Contains(b.Id))
            .Select(b => new OrgBookView(b.Id, b.Code, b.Name)).ToList();
    }

    /// The members of this organization that the organization administrator sees, and their roles in each book of this organization.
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

    /// On self-registration, add the new user as an ordinary member of the organization.
    internal void AddOrgMember(int orgId, int userId) =>
        orgs.UpsertMembership(new OrgMembership { OrgId = orgId, UserId = userId, Role = OrgRole.Member, JoinedAtUtc = DateTime.UtcNow });

    /// The managed user must be a member of this organization.
    void RequireInOrg(int orgId, UserAccount target)
    {
        if (orgs.FindMembership(orgId, target.Id) == null)
            throw new ForbiddenDomainException(L.T("User {0} is not in this organization", target.Username));
    }

    /// Managing book members requires being an administrator of the organization the book belongs to; returns that organization.
    Organization RequireBookOrgAdmin(int actorUserId, BookRecord book)
    {
        var org = OrgOfBook(book.Id) ?? throw new ForbiddenDomainException(L.T("Book {0} does not belong to any organization", book.Code));
        RequireOrgAdmin(actorUserId, org.Id);
        return org;
    }

    /// The books this user can open; when an organization is given only the books of that organization are counted.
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
                    ownerRole?.Id ?? 0, "superadmin", L.T("Super administrator"), false,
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

    /// An organization administrator creates a user in this organization: the new user becomes a member of this organization; if an initial book is given it must be a book of this organization.
    public UserView CreateUser(int actorUserId, int orgId, CreateUserReq req, string? ip = null)
    {
        var actor = RequireOrgAdmin(actorUserId, orgId);
        var org = orgs.FindById(orgId)!;
        if (req.InitialBookId is int ib && !org.BookIds.Contains(ib))
            throw new ForbiddenDomainException(L.T("Book #{0} does not belong to this organization", ib));

        var username = NormalizeRequired(req.Username, L.T("Username"));
        var email = NormalizeRequired(req.Email, L.T("Email address")).ToLowerInvariant();
        ValidatePassword(req.Password);
        if (users.UsernameExists(username)) throw new ConflictDomainException(L.T("The username already exists: {0}", username));
        if (users.EmailExists(email)) throw new ConflictDomainException(L.T("The email address already exists: {0}", email));
        if (req.IsSuperAdmin && !actor.IsSuperAdmin)
            throw new ForbiddenDomainException(L.T("Only a super administrator can grant super administrator status"));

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
            var book = books.FindById(bid) ?? throw new NotFoundDomainException(L.T("Book does not exist: #{0}", bid));
            var role = roles.FindByCode(req.InitialRoleCode.Trim()) ?? throw new NotFoundDomainException(L.T("Role does not exist: {0}", req.InitialRoleCode));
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

        Log(actor, null, AuditAction.UserCreated, created.Username, L.T("Created user #{0} ({1}), added to organization {2}", created.Id, created.Email, org.Code), true, ip);
        return ToView(created);
    }

    /// An organization administrator changes a member of this organization (including disabling).
    public UserView UpdateUser(int actorUserId, int orgId, int targetUserId, UpdateUserReq req, string? ip = null)
    {
        var actor = RequireOrgAdmin(actorUserId, orgId);

        var target = users.FindById(targetUserId) ?? throw new NotFoundDomainException(L.T("User does not exist: #{0}", targetUserId));
        RequireInOrg(orgId, target);
        if (req.Email != null)
        {
            var email = NormalizeRequired(req.Email, L.T("Email address")).ToLowerInvariant();
            if (users.EmailExists(email, target.Id)) throw new ConflictDomainException(L.T("The email address already exists: {0}", email));
            target.Email = email;
        }
        if (req.DisplayName != null)
            target.DisplayName = NormalizeRequired(req.DisplayName, L.T("Display name"));

        if (req.IsSuperAdmin is bool sa && sa != target.IsSuperAdmin)
        {
            if (!actor.IsSuperAdmin) throw new ForbiddenDomainException(L.T("Only a super administrator can change the super administrator flag"));
            if (!sa && users.List().Count(u => u.IsSuperAdmin && u.IsActive) <= 1)
                throw new ArgumentException(L.T("The system must keep at least one active super administrator"));
            target.IsSuperAdmin = sa;
            target.TokenVersion++;
        }

        if (req.IsActive is bool active && active != target.IsActive)
        {
            if (target.Id == actor.Id && !active)
                throw new ArgumentException(L.T("The currently signed-in account cannot be disabled"));
            if (!active && target.IsSuperAdmin && users.List().Count(u => u.IsSuperAdmin && u.IsActive) <= 1)
                throw new ArgumentException(L.T("The last super administrator cannot be disabled"));
            target.IsActive = active;
            if (!active)
            {
                target.TokenVersion++;
                refreshTokens.RevokeAllForUser(target.Id, DateTime.UtcNow);
            }
        }

        var updated = users.Update(target);
        Log(actor, null, AuditAction.UserUpdated, updated.Username,
            L.T("Updated user #{0} (Active={1}, SuperAdmin={2})", updated.Id, updated.IsActive, updated.IsSuperAdmin), true, ip);
        return ToView(updated);
    }

    /// A user changes their own display name and e-mail address (nobody else's, and nothing else: no status or administrator flags).
    public UserView UpdateOwnProfile(int userId, string? displayName, string? email, string? ip = null)
    {
        var user = RequireActiveUser(userId);
        if (email != null)
        {
            var mail = NormalizeRequired(email, L.T("Email address")).ToLowerInvariant();
            if (users.EmailExists(mail, user.Id)) throw new ConflictDomainException(L.T("The email address already exists: {0}", mail));
            user.Email = mail;
        }
        if (displayName != null)
            user.DisplayName = NormalizeRequired(displayName, L.T("Display name"));
        var updated = users.Update(user);
        Log(updated, null, AuditAction.UserUpdated, updated.Username, L.T("Changed own name and e-mail address"), true, ip);
        return ToView(updated);
    }

    /// An organization administrator resets the password of a member of this organization.
    public void AdminResetPassword(int actorUserId, int orgId, int targetUserId, string newPassword, string? ip = null)
    {
        var actor = RequireOrgAdmin(actorUserId, orgId);
        ValidatePassword(newPassword);

        var target = users.FindById(targetUserId) ?? throw new NotFoundDomainException(L.T("User does not exist: #{0}", targetUserId));
        RequireInOrg(orgId, target);
        target.PasswordHash = passwordHasher.Hash(newPassword);
        target.TokenVersion++;
        users.Update(target);
        refreshTokens.RevokeAllForUser(target.Id, DateTime.UtcNow);
        Log(actor, null, AuditAction.UserPasswordReset, target.Username, L.T("An administrator reset the password and revoked all sessions"), true, ip);
    }

    // ---------- Roles ----------

    public IReadOnlyList<RoleDefinition> ListRoles() => roles.List();

    public RoleDefinition CreateRole(int actorUserId, int? activeBookId, CreateRoleReq req, string? ip = null)
    {
        var actor = RequireActiveUser(actorUserId);
        RequirePermission(actorUserId, activeBookId, Permissions.RolesManage);

        var code = NormalizeRequired(req.Code, L.T("Role code")).ToLowerInvariant();
        var name = NormalizeRequired(req.Name, L.T("Role name"));
        if (roles.CodeExists(code)) throw new ConflictDomainException(L.T("The role code already exists: {0}", code));
        var perms = ValidatePermissions(req.Permissions);

        var created = roles.Add(new RoleDefinition
        {
            Code = code,
            Name = name,
            Description = req.Description?.Trim() ?? "",
            IsSystem = false,
            Permissions = perms
        });
        Log(actor, activeBookId, AuditAction.RoleCreated, created.Code, L.T("Created custom role {0} ({1} permissions)", created.Name, created.Permissions.Count), true, ip);
        return created;
    }

    public RoleDefinition UpdateRole(int actorUserId, int? activeBookId, int roleId, UpdateRoleReq req, string? ip = null)
    {
        var actor = RequireActiveUser(actorUserId);
        RequirePermission(actorUserId, activeBookId, Permissions.RolesManage);

        var role = roles.FindById(roleId) ?? throw new NotFoundDomainException(L.T("Role does not exist: #{0}", roleId));
        if (role.Code.Equals("owner", StringComparison.OrdinalIgnoreCase) && req.Permissions != null)
            throw new ArgumentException(L.T("The permission set of the built-in owner role cannot be reduced"));

        if (req.Name != null) role.Name = NormalizeRequired(req.Name, L.T("Role name"));
        if (req.Description != null) role.Description = req.Description.Trim();
        if (req.Permissions != null) role.Permissions = ValidatePermissions(req.Permissions);

        var updated = roles.Update(role);
        Log(actor, activeBookId, AuditAction.RoleUpdated, updated.Code, L.T("Updated role {0} ({1} permissions)", updated.Name, updated.Permissions.Count), true, ip);
        return updated;
    }

    public void DeleteRole(int actorUserId, int? activeBookId, int roleId, string? ip = null)
    {
        var actor = RequireActiveUser(actorUserId);
        RequirePermission(actorUserId, activeBookId, Permissions.RolesManage);

        var role = roles.FindById(roleId) ?? throw new NotFoundDomainException(L.T("Role does not exist: #{0}", roleId));
        if (role.IsSystem) throw new ArgumentException(L.T("The built-in role {0} cannot be deleted", role.Code));

        // Ensure no book membership references this role
        foreach (var b in books.List(includeArchived: true))
        {
            if (memberships.ListByBook(b.Id).Any(m => m.RoleId == roleId))
                throw new ConflictDomainException(L.T("Role {0} is still used by members of book {1}; change the member roles first", role.Code, b.Code));
        }

        roles.Delete(roleId);
        Log(actor, activeBookId, AuditAction.RoleDeleted, role.Code, L.T("Deleted custom role {0}", role.Name), true, ip);
    }

    // ---------- Book Memberships ----------

    /// Book members: administrators of the organization the book belongs to can see them, and so can people with the "view users" permission in the book.
    public IReadOnlyList<BookMemberView> ListBookMembers(int actorUserId, int bookId)
    {
        RequireActiveUser(actorUserId);
        if (books.FindById(bookId) == null) throw new NotFoundDomainException(L.T("Book does not exist: #{0}", bookId));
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

    /// Assign a book role: an administrator of the organization the book belongs to, to a member of this organization.
    public BookMemberView AssignBookMember(int actorUserId, int bookId, int targetUserId, AssignMemberReq req, string? ip = null)
    {
        var actor = RequireActiveUser(actorUserId);
        var book = books.FindById(bookId) ?? throw new NotFoundDomainException(L.T("Book does not exist: #{0}", bookId));
        var org = RequireBookOrgAdmin(actorUserId, book);
        var target = users.FindById(targetUserId) ?? throw new NotFoundDomainException(L.T("User does not exist: #{0}", targetUserId));
        RequireInOrg(org.Id, target);
        var role = roles.FindByCode(NormalizeRequired(req.RoleCode, L.T("Role code")))
            ?? throw new NotFoundDomainException(L.T("Role does not exist: {0}", req.RoleCode));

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
            L.T("Assigned role {0} ({1})", role.Code, role.Name), true, ip);

        return new BookMemberView(
            target.Id, target.Username, target.DisplayName, target.Email, target.IsActive, target.IsSuperAdmin,
            role.Id, role.Code, role.Name, saved.IsDefault, saved.AssignedAtUtc);
    }

    /// Remove a book member: an administrator of the organization the book belongs to.
    public void RemoveBookMember(int actorUserId, int bookId, int targetUserId, string? ip = null)
    {
        var actor = RequireActiveUser(actorUserId);
        var book = books.FindById(bookId) ?? throw new NotFoundDomainException(L.T("Book does not exist: #{0}", bookId));
        RequireBookOrgAdmin(actorUserId, book);
        var target = users.FindById(targetUserId) ?? throw new NotFoundDomainException(L.T("User does not exist: #{0}", targetUserId));
        var current = memberships.Find(targetUserId, bookId)
            ?? throw new NotFoundDomainException(L.T("User {0} is not a member of book {1}", target.Username, book.Code));

        var ownerRole = roles.FindByCode("owner");
        if (ownerRole != null && current.RoleId == ownerRole.Id)
        {
            var ownerCount = memberships.ListByBook(bookId).Count(m => m.RoleId == ownerRole.Id);
            if (ownerCount <= 1)
                throw new ArgumentException(L.T("Book {0} must keep at least one book owner (owner)", book.Code));
        }

        memberships.Remove(targetUserId, bookId);
        Log(actor, book.Id, AuditAction.MemberRemoved, $"{book.Code}:{target.Username}", L.T("Removed from book members"), true, ip);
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
            throw new ArgumentException(L.T("The password must be at least 6 characters long"));
    }

    public static string NormalizeRequired(string? value, string label)
    {
        var v = value?.Trim() ?? "";
        if (v == "") throw new ArgumentException(L.T("{0} cannot be empty", label));
        return v;
    }

    static HashSet<string> ValidatePermissions(IEnumerable<string> codes)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in codes)
        {
            var c = raw?.Trim() ?? "";
            if (c == "") continue;
            if (!Permissions.IsValid(c)) throw new ArgumentException(L.T("Unknown permission code: {0}", c));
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
