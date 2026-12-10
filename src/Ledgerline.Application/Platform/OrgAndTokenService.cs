using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Ledgerline.Domain.Abstractions;
using Ledgerline.Domain.Platform;
using Ledgerline.Domain.Abstractions.ManagementStore;

namespace Ledgerline.Application.Platform;

// ---------- DTOs ----------

public sealed record CreateOrgReq(
    string Code,
    string Name,
    string? Plan = "standard",
    string? BillingEmail = null);

public sealed record UpdateOrgReq(
    string? Name = null,
    string? Plan = null,
    string? BillingEmail = null);

public sealed record UpsertOrgMemberReq(
    int UserId,
    OrgRole Role = OrgRole.Member);

public sealed record OrgDetailView(
    int Id,
    string Code,
    string Name,
    string Plan,
    string BillingEmail,
    IReadOnlyList<int> BookIds,
    int MemberCount,
    OrgRole? MyRole,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc);

public sealed record OrgMemberView(
    int OrgId,
    int UserId,
    string Username,
    string DisplayName,
    string Email,
    bool IsActive,
    OrgRole Role,
    DateTime JoinedAtUtc);

public sealed record CreateApiTokenReq(
    string Name,
    List<string>? Scopes = null,
    int? ExpiresInDays = 90);

public sealed record CreatedApiTokenView(
    PersonalApiToken Token,
    string RawToken);

public sealed record ValidatedApiTokenResult(
    PersonalApiToken Token,
    UserAccount User);

public sealed record SyncDeviceReq(
    string DeviceKey,
    string DeviceName,
    string? Platform = null,
    string? AppVersion = null,
    string? LastCursor = null);

/// Application service for Multi-Tenant Organizations, Personal API Tokens (SHA-256 hashed, shown once),
/// and Per-User Sync Devices (registration, heartbeat, and revocation).
public sealed class OrgAndTokenService(
    IOrgStore orgs,
    IApiTokenStore tokens,
    ISyncDeviceStore devices,
    IBookRegistryStore books,
    IUserStore users,
    AccessControlService access,
    IDomainEventBus? eventBus = null)
{
    public const string DefaultOrgCode = "DEFAULT";
    public const string ApiTokenPrefix = "ll_pat_";
    public const int MaxActiveTokensPerUser = 20;

    static readonly HashSet<string> ValidPlans = new(StringComparer.OrdinalIgnoreCase)
    {
        "free", "starter", "standard", "pro", "enterprise"
    };

    readonly object _seedLock = new();
    readonly object _orgWriteLock = new();
    bool _defaultOrgSeeded;

    // ============================================================
    // 1. Default Organization Seeding
    // ============================================================

    /// Lazily ensures the default organization `DEFAULT` exists and owns all starter books.
    public Organization EnsureDefaultOrgSeeded()
    {
        if (_defaultOrgSeeded)
        {
            var existingFast = orgs.FindByCode(DefaultOrgCode);
            if (existingFast != null) return existingFast;
        }

        lock (_seedLock)
        {
            var existing = orgs.FindByCode(DefaultOrgCode);
            var starterBookIds = books.List(includeArchived: true).Select(b => b.Id).Distinct().OrderBy(id => id).ToList();

            if (existing == null)
            {
                var now = DateTime.UtcNow;
                existing = orgs.Add(new Organization
                {
                    Code = DefaultOrgCode,
                    Name = L.T("Default organization"),
                    Plan = "enterprise",
                    BillingEmail = "billing@ledgerline.local",
                    BookIds = starterBookIds,
                    CreatedAtUtc = now,
                    UpdatedAtUtc = now
                });
            }
            else if (existing.BookIds.Count == 0 && starterBookIds.Count > 0)
            {
                existing.BookIds = starterBookIds;
                existing.UpdatedAtUtc = DateTime.UtcNow;
                existing = orgs.Update(existing);
            }

            // Seed default org memberships if none exist yet
            if (orgs.ListMembers(existing.Id).Count == 0)
            {
                var now = DateTime.UtcNow;
                foreach (var u in users.List())
                {
                    orgs.UpsertMembership(new OrgMembership
                    {
                        OrgId = existing.Id,
                        UserId = u.Id,
                        Role = u.IsSuperAdmin ? OrgRole.Owner : OrgRole.Member,
                        JoinedAtUtc = now
                    });
                }
            }

            _defaultOrgSeeded = true;
            return existing;
        }
    }

    // ============================================================
    // 2. Organizations CRUD, Book Attachment & Members
    // ============================================================

    public IReadOnlyList<OrgDetailView> ListOrganizations(int actorUserId)
    {
        var actor = access.RequireActiveUser(actorUserId);
        EnsureDefaultOrgSeeded();

        var myMemberships = orgs.ListMembershipsByUser(actorUserId).ToDictionary(m => m.OrgId);
        var result = new List<OrgDetailView>();

        foreach (var org in orgs.List())
        {
            var hasMembership = myMemberships.TryGetValue(org.Id, out var mem);
            if (!actor.IsSuperAdmin && !hasMembership) continue;

            result.Add(ToOrgDetailView(org, mem?.Role ?? (actor.IsSuperAdmin ? OrgRole.Owner : null)));
        }

        return result;
    }

    public OrgDetailView GetOrganization(int actorUserId, int orgId)
    {
        var actor = access.RequireActiveUser(actorUserId);
        EnsureDefaultOrgSeeded();

        var org = orgs.FindById(orgId) ?? throw new NotFoundDomainException(L.T("Organization does not exist: #{0}", orgId));
        var mem = orgs.FindMembership(orgId, actorUserId);
        if (!actor.IsSuperAdmin && mem == null)
            throw new ForbiddenDomainException(L.T("No permission to view organization {0}", org.Code));

        return ToOrgDetailView(org, mem?.Role ?? (actor.IsSuperAdmin ? OrgRole.Owner : null));
    }

    public OrgDetailView CreateOrganization(int actorUserId, CreateOrgReq req, string? ip = null)
    {
        var actor = access.RequireActiveUser(actorUserId);
        EnsureDefaultOrgSeeded();
        access.RequirePermission(actorUserId, null, Permissions.BooksManage);

        var code = NormalizeOrgCode(req.Code);
        var name = AccessControlService.NormalizeRequired(req.Name, L.T("Organization name"));
        var plan = NormalizePlan(req.Plan);
        var billingEmail = NormalizeOptionalEmail(req.BillingEmail);

        Organization created;
        lock (_orgWriteLock)
        {
            if (orgs.CodeExists(code))
                throw new ConflictDomainException(L.T("The organization code already exists: {0}", code));

            var now = DateTime.UtcNow;
            created = orgs.Add(new Organization
            {
                Code = code,
                Name = name,
                Plan = plan,
                BillingEmail = billingEmail,
                BookIds = [],
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            });

            orgs.UpsertMembership(new OrgMembership
            {
                OrgId = created.Id,
                UserId = actorUserId,
                Role = OrgRole.Owner,
                JoinedAtUtc = now
            });
        }

        access.Log(actor, null, AuditAction.OrgCreated, created.Code, L.T("Created organization #{0} {1} (plan {2})", created.Id, created.Name, created.Plan), true, ip);
        PublishEvent("org.created", null, "Organization", created.Id.ToString(), actorUserId, new { created.Id, created.Code, created.Name, created.Plan });

        return ToOrgDetailView(created, OrgRole.Owner);
    }

    public OrgDetailView UpdateOrganization(int actorUserId, int orgId, UpdateOrgReq req, string? ip = null)
    {
        var actor = access.RequireActiveUser(actorUserId);
        EnsureDefaultOrgSeeded();

        Organization saved;
        OrgRole? myRole;
        lock (_orgWriteLock)
        {
            var org = orgs.FindById(orgId) ?? throw new NotFoundDomainException(L.T("Organization does not exist: #{0}", orgId));
            myRole = RequireOrgAdmin(actor, orgId);

            if (req.Name != null)
                org.Name = AccessControlService.NormalizeRequired(req.Name, L.T("Organization name"));
            if (req.Plan != null)
                org.Plan = NormalizePlan(req.Plan);
            if (req.BillingEmail != null)
                org.BillingEmail = NormalizeOptionalEmail(req.BillingEmail);

            org.UpdatedAtUtc = DateTime.UtcNow;
            saved = orgs.Update(org);
        }

        access.Log(actor, null, AuditAction.OrgUpdated, saved.Code, L.T("Updated organization #{0} {1} (plan {2})", saved.Id, saved.Name, saved.Plan), true, ip);
        PublishEvent("org.updated", null, "Organization", saved.Id.ToString(), actorUserId, new { saved.Id, saved.Code, saved.Name, saved.Plan });

        return ToOrgDetailView(saved, myRole);
    }

    public OrgDetailView AttachBook(int actorUserId, int orgId, int bookId, string? ip = null)
    {
        var actor = access.RequireActiveUser(actorUserId);
        EnsureDefaultOrgSeeded();

        var book = books.FindById(bookId) ?? throw new NotFoundDomainException(L.T("Book does not exist: #{0}", bookId));

        Organization saved;
        OrgRole? myRole;
        lock (_orgWriteLock)
        {
            var org = orgs.FindById(orgId) ?? throw new NotFoundDomainException(L.T("Organization does not exist: #{0}", orgId));
            myRole = RequireOrgAdmin(actor, orgId);

            // Detach from any previous organization so a book belongs to at most one organization cleanly
            foreach (var other in orgs.List().Where(o => o.Id != orgId && o.BookIds.Contains(bookId)))
            {
                other.BookIds.RemoveAll(id => id == bookId);
                other.UpdatedAtUtc = DateTime.UtcNow;
                orgs.Update(other);
            }

            if (!org.BookIds.Contains(bookId))
            {
                org.BookIds.Add(bookId);
                org.BookIds.Sort();
                org.UpdatedAtUtc = DateTime.UtcNow;
                saved = orgs.Update(org);
            }
            else
            {
                saved = org;
            }
        }

        access.Log(actor, bookId, AuditAction.OrgBookAttached, $"{saved.Code}:{book.Code}", L.T("Assigned book #{0} ({1}) to organization {2}", book.Id, book.Code, saved.Code), true, ip);
        PublishEvent("org.book_attached", bookId, "Organization", saved.Id.ToString(), actorUserId, new { orgId = saved.Id, orgCode = saved.Code, bookId, bookCode = book.Code });

        return ToOrgDetailView(saved, myRole);
    }

    public OrgDetailView DetachBook(int actorUserId, int orgId, int bookId, string? ip = null)
    {
        var actor = access.RequireActiveUser(actorUserId);
        EnsureDefaultOrgSeeded();

        Organization saved;
        OrgRole? myRole;
        lock (_orgWriteLock)
        {
            var org = orgs.FindById(orgId) ?? throw new NotFoundDomainException(L.T("Organization does not exist: #{0}", orgId));
            myRole = RequireOrgAdmin(actor, orgId);

            if (!org.BookIds.Remove(bookId))
                throw new NotFoundDomainException(L.T("Organization {0} is not linked to book #{1}", org.Code, bookId));

            org.UpdatedAtUtc = DateTime.UtcNow;
            saved = orgs.Update(org);
        }

        access.Log(actor, bookId, AuditAction.OrgBookDetached, $"{saved.Code}:#{bookId}", L.T("Unlinked book #{1} from organization {0}", saved.Code, bookId), true, ip);
        PublishEvent("org.book_detached", bookId, "Organization", saved.Id.ToString(), actorUserId, new { orgId = saved.Id, orgCode = saved.Code, bookId });

        return ToOrgDetailView(saved, myRole);
    }

    public IReadOnlyList<OrgMemberView> ListMembers(int actorUserId, int orgId)
    {
        var actor = access.RequireActiveUser(actorUserId);
        EnsureDefaultOrgSeeded();

        var org = orgs.FindById(orgId) ?? throw new NotFoundDomainException(L.T("Organization does not exist: #{0}", orgId));
        if (!actor.IsSuperAdmin && orgs.FindMembership(orgId, actorUserId) == null)
            throw new ForbiddenDomainException(L.T("No permission to view the member list of organization {0}", org.Code));

        var result = new List<OrgMemberView>();
        foreach (var m in orgs.ListMembers(orgId))
        {
            var u = users.FindById(m.UserId);
            if (u == null) continue;
            result.Add(new OrgMemberView(
                m.OrgId, u.Id, u.Username, u.DisplayName, u.Email, u.IsActive, m.Role, m.JoinedAtUtc));
        }

        return result.OrderBy(x => x.Role).ThenBy(x => x.Username, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public OrgMemberView UpsertMember(int actorUserId, int orgId, UpsertOrgMemberReq req, string? ip = null)
    {
        var actor = access.RequireActiveUser(actorUserId);
        EnsureDefaultOrgSeeded();

        var target = users.FindById(req.UserId) ?? throw new NotFoundDomainException(L.T("User does not exist: #{0}", req.UserId));
        if (!Enum.IsDefined(req.Role))
            throw new ArgumentException(L.T("Invalid organization role: {0}", req.Role));

        OrgMembership saved;
        Organization org;
        lock (_orgWriteLock)
        {
            org = orgs.FindById(orgId) ?? throw new NotFoundDomainException(L.T("Organization does not exist: #{0}", orgId));
            var actorRole = RequireOrgAdmin(actor, orgId);
            var existing = orgs.FindMembership(orgId, target.Id);

            // Only SuperAdmin or Org Owner can promote to Owner or demote an existing Owner
            var touchesOwner = req.Role == OrgRole.Owner || existing?.Role == OrgRole.Owner;
            if (touchesOwner && !actor.IsSuperAdmin && actorRole != OrgRole.Owner)
                throw new ForbiddenDomainException(L.T("Only the organization owner (Owner) or a super administrator can grant or change the Owner role"));

            if (existing?.Role == OrgRole.Owner && req.Role != OrgRole.Owner)
            {
                var ownerCount = orgs.ListMembers(orgId).Count(m => m.Role == OrgRole.Owner);
                if (ownerCount <= 1)
                    throw new ArgumentException(L.T("Organization {0} must keep at least one Owner", org.Code));
            }

            saved = orgs.UpsertMembership(new OrgMembership
            {
                OrgId = orgId,
                UserId = target.Id,
                Role = req.Role,
                JoinedAtUtc = existing?.JoinedAtUtc ?? DateTime.UtcNow
            });
        }

        access.Log(actor, null, AuditAction.OrgMemberUpdated, $"{org.Code}:{target.Username}", L.T("Set the organization member role to {0}", saved.Role), true, ip);
        PublishEvent("org.member_updated", null, "Organization", org.Id.ToString(), actorUserId, new { orgId, userId = target.Id, role = saved.Role.ToString() });

        return new OrgMemberView(
            saved.OrgId, target.Id, target.Username, target.DisplayName, target.Email, target.IsActive, saved.Role, saved.JoinedAtUtc);
    }

    public void RemoveMember(int actorUserId, int orgId, int targetUserId, string? ip = null)
    {
        var actor = access.RequireActiveUser(actorUserId);
        EnsureDefaultOrgSeeded();

        var target = users.FindById(targetUserId) ?? throw new NotFoundDomainException(L.T("User does not exist: #{0}", targetUserId));
        Organization org;
        lock (_orgWriteLock)
        {
            org = orgs.FindById(orgId) ?? throw new NotFoundDomainException(L.T("Organization does not exist: #{0}", orgId));
            var actorRole = RequireOrgAdmin(actor, orgId);
            var existing = orgs.FindMembership(orgId, targetUserId)
                ?? throw new NotFoundDomainException(L.T("User {0} is not a member of organization {1}", target.Username, org.Code));

            if (existing.Role == OrgRole.Owner)
            {
                if (!actor.IsSuperAdmin && actorRole != OrgRole.Owner)
                    throw new ForbiddenDomainException(L.T("Only the organization owner (Owner) or a super administrator can remove an Owner member"));

                var ownerCount = orgs.ListMembers(orgId).Count(m => m.Role == OrgRole.Owner);
                if (ownerCount <= 1)
                    throw new ArgumentException(L.T("Organization {0} must keep at least one Owner", org.Code));
            }

            orgs.RemoveMembership(orgId, targetUserId);
        }

        access.Log(actor, null, AuditAction.OrgMemberRemoved, $"{org.Code}:{target.Username}", L.T("Removed from organization members"), true, ip);
        PublishEvent("org.member_removed", null, "Organization", org.Id.ToString(), actorUserId, new { orgId, userId = targetUserId });
    }

    // ============================================================
    // 3. Personal API Tokens (`ll_pat_<random>`, SHA-256 only)
    // ============================================================

    public CreatedApiTokenView CreateToken(int userId, CreateApiTokenReq req, string? ip = null)
    {
        var actor = access.RequireActiveUser(userId);
        var name = AccessControlService.NormalizeRequired(req.Name, L.T("Token name"));
        if (name.Length > 120)
            throw new ArgumentException(L.T("The token name cannot be longer than 120 characters"));

        var now = DateTime.UtcNow;
        var activeCount = tokens.ListByUser(userId).Count(t => t.RevokedAtUtc == null && (!t.ExpiresAtUtc.HasValue || t.ExpiresAtUtc.Value > now));
        if (activeCount >= MaxActiveTokensPerUser)
            throw new ConflictDomainException(L.T("Each user can keep at most {0} active personal API tokens", MaxActiveTokensPerUser));

        DateTime? expiresAtUtc = null;
        if (req.ExpiresInDays is int days)
        {
            if (days <= 0 || days > 3650)
                throw new ArgumentException(L.T("The token validity in days (ExpiresInDays) must be between 1 and 3650"));
            expiresAtUtc = now.AddDays(days);
        }

        var scopes = NormalizeScopes(req.Scopes);
        var rawToken = $"{ApiTokenPrefix}{Base64UrlEncode(RandomNumberGenerator.GetBytes(32))}";
        var prefix = rawToken[..Math.Min(14, rawToken.Length)];
        var tokenHash = ComputeSha256Hex(rawToken);

        var saved = tokens.Add(new PersonalApiToken
        {
            UserId = userId,
            Name = name,
            Prefix = prefix,
            TokenHash = tokenHash,
            Scopes = scopes,
            ExpiresAtUtc = expiresAtUtc,
            LastUsedAtUtc = null,
            RevokedAtUtc = null,
            CreatedAtUtc = now
        });

        access.Log(actor, null, AuditAction.ApiTokenCreated, saved.Prefix, L.T("Created personal API token #{0} ({1}, scope {2})", saved.Id, saved.Name, string.Join(",", saved.Scopes)), true, ip);
        PublishEvent("token.created", null, "PersonalApiToken", saved.Id.ToString(), userId, new { saved.Id, saved.Name, saved.Prefix, saved.Scopes, saved.ExpiresAtUtc });

        return new CreatedApiTokenView(saved, rawToken);
    }

    public IReadOnlyList<PersonalApiToken> ListTokens(int userId)
    {
        access.RequireActiveUser(userId);
        return tokens.ListByUser(userId);
    }

    public void RevokeToken(int userId, int tokenId, string? ip = null)
    {
        var actor = access.RequireActiveUser(userId);
        var token = tokens.FindById(tokenId) ?? throw new NotFoundDomainException(L.T("API token does not exist: #{0}", tokenId));
        if (token.UserId != userId && !actor.IsSuperAdmin)
            throw new ForbiddenDomainException(L.T("No permission to revoke the API tokens of other users"));

        if (token.RevokedAtUtc == null)
        {
            token.RevokedAtUtc = DateTime.UtcNow;
            tokens.Update(token);
        }

        access.Log(actor, null, AuditAction.ApiTokenRevoked, token.Prefix, L.T("Revoked personal API token #{0} ({1})", token.Id, token.Name), true, ip);
        PublishEvent("token.revoked", null, "PersonalApiToken", token.Id.ToString(), userId, new { token.Id, token.Prefix, token.Name });
    }

    /// Validates a raw Personal API Token (`ll_pat_...`), checks active user & expiry/revocation, and updates `LastUsedAtUtc`.
    public ValidatedApiTokenResult? ValidateToken(string rawToken)
    {
        if (string.IsNullOrWhiteSpace(rawToken)) return null;
        var trimmed = rawToken.Trim();
        if (!trimmed.StartsWith(ApiTokenPrefix, StringComparison.Ordinal)) return null;

        var hash = ComputeSha256Hex(trimmed);
        var token = tokens.FindByHash(hash);
        if (token == null) return null;

        var now = DateTime.UtcNow;
        if (token.RevokedAtUtc != null) return null;
        if (token.ExpiresAtUtc.HasValue && token.ExpiresAtUtc.Value <= now) return null;

        var user = users.FindById(token.UserId);
        if (user == null || !user.IsActive) return null;

        token.LastUsedAtUtc = now;
        var updated = tokens.Update(token);
        return new ValidatedApiTokenResult(updated, user);
    }

    // ============================================================
    // 4. Sync Devices
    // ============================================================

    public SyncDevice RegisterOrHeartbeat(int userId, SyncDeviceReq req, string? ip = null)
    {
        var actor = access.RequireActiveUser(userId);
        var deviceKey = AccessControlService.NormalizeRequired(req.DeviceKey, L.T("Device identifier (DeviceKey)"));
        var deviceName = AccessControlService.NormalizeRequired(req.DeviceName, L.T("Device name (DeviceName)"));
        if (deviceKey.Length > 128)
            throw new ArgumentException(L.T("The device identifier (DeviceKey) cannot be longer than 128 characters"));
        if (deviceName.Length > 160)
            throw new ArgumentException(L.T("The device name (DeviceName) cannot be longer than 160 characters"));

        var now = DateTime.UtcNow;
        var existing = devices.FindByUserAndKey(userId, deviceKey);
        if (existing != null)
        {
            if (existing.Revoked)
                throw new ForbiddenDomainException(L.T("Sync device {0} ({1}) has been revoked; register a new device", existing.DeviceName, existing.DeviceKey));

            existing.DeviceName = deviceName;
            if (req.Platform != null) existing.Platform = req.Platform.Trim();
            if (req.AppVersion != null) existing.AppVersion = req.AppVersion.Trim();
            if (req.LastCursor != null) existing.LastCursor = req.LastCursor.Trim();
            existing.LastSyncAtUtc = now;

            return devices.Update(existing);
        }

        var created = devices.Add(new SyncDevice
        {
            UserId = userId,
            DeviceKey = deviceKey,
            DeviceName = deviceName,
            Platform = string.IsNullOrWhiteSpace(req.Platform) ? "unknown" : req.Platform.Trim(),
            AppVersion = string.IsNullOrWhiteSpace(req.AppVersion) ? "1.0.0" : req.AppVersion.Trim(),
            LastSyncAtUtc = now,
            LastCursor = string.IsNullOrWhiteSpace(req.LastCursor) ? null : req.LastCursor.Trim(),
            Revoked = false,
            CreatedAtUtc = now
        });

        access.Log(actor, null, AuditAction.SyncDeviceRegistered, created.DeviceKey, L.T("Registered sync device #{0} {1} ({2} {3})", created.Id, created.DeviceName, created.Platform, created.AppVersion), true, ip);
        PublishEvent("device.registered", null, "SyncDevice", created.Id.ToString(), userId, new { created.Id, created.DeviceKey, created.DeviceName, created.Platform, created.AppVersion });

        return created;
    }

    public IReadOnlyList<SyncDevice> ListDevices(int userId)
    {
        access.RequireActiveUser(userId);
        return devices.ListByUser(userId);
    }

    public void RevokeDevice(int userId, int deviceId, string? ip = null)
    {
        var actor = access.RequireActiveUser(userId);
        var device = devices.FindById(deviceId) ?? throw new NotFoundDomainException(L.T("Sync device does not exist: #{0}", deviceId));
        if (device.UserId != userId && !actor.IsSuperAdmin)
            throw new ForbiddenDomainException(L.T("No permission to revoke the sync devices of other users"));

        if (!device.Revoked)
        {
            device.Revoked = true;
            devices.Update(device);
        }

        access.Log(actor, null, AuditAction.SyncDeviceRevoked, device.DeviceKey, L.T("Revoked sync device #{0} {1}", device.Id, device.DeviceName), true, ip);
        PublishEvent("device.revoked", null, "SyncDevice", device.Id.ToString(), userId, new { device.Id, device.DeviceKey, device.DeviceName });
    }

    // ============================================================
    // Helpers
    // ============================================================

    OrgRole RequireOrgAdmin(UserAccount actor, int orgId)
    {
        var mem = orgs.FindMembership(orgId, actor.Id);
        if (actor.IsSuperAdmin) return mem?.Role ?? OrgRole.Owner;
        if (mem == null || mem.Role is not (OrgRole.Owner or OrgRole.Admin))
            throw new ForbiddenDomainException(L.T("Organization administrator (Owner / Admin) permission is needed for this action"));
        return mem.Role;
    }

    OrgDetailView ToOrgDetailView(Organization org, OrgRole? myRole) => new(
        org.Id,
        org.Code,
        org.Name,
        org.Plan,
        org.BillingEmail,
        org.BookIds,
        orgs.ListMembers(org.Id).Count,
        myRole,
        org.CreatedAtUtc,
        org.UpdatedAtUtc);

    void PublishEvent(string eventType, int? bookId, string entityType, string entityId, int? actorUserId, object payload)
    {
        if (eventBus == null) return;
        eventBus.Publish(new DomainEvent
        {
            EventType = eventType,
            BookId = bookId,
            EntityType = entityType,
            EntityId = entityId,
            PayloadJson = JsonSerializer.Serialize(payload),
            ActorUserId = actorUserId,
            OccurredAtUtc = DateTime.UtcNow
        });
    }

    static string NormalizeOrgCode(string? raw)
    {
        var code = AccessControlService.NormalizeRequired(raw, L.T("Organization code")).ToUpperInvariant();
        if (code.Length > 24 || code.Any(c => !(char.IsLetterOrDigit(c) || c == '-' || c == '_')))
            throw new ArgumentException(L.T("The organization code only allows 1-24 letters, digits, hyphens or underscores"));
        return code;
    }

    static string NormalizePlan(string? raw)
    {
        var plan = string.IsNullOrWhiteSpace(raw) ? "standard" : raw.Trim().ToLowerInvariant();
        if (!ValidPlans.Contains(plan))
            throw new ArgumentException(L.T("Unknown organization plan: {0} (available: free / starter / standard / pro / enterprise)", plan));
        return plan;
    }

    static string NormalizeOptionalEmail(string? raw)
    {
        var email = raw?.Trim().ToLowerInvariant() ?? "";
        if (email.Length > 0 && (!email.Contains('@') || email.Length > 200))
            throw new ArgumentException(L.T("Invalid billing email format: {0}", raw));
        return email;
    }

    static List<string> NormalizeScopes(List<string>? raw)
    {
        if (raw == null || raw.Count == 0)
            return ["read", "write"];

        var list = raw
            .Select(s => s?.Trim().ToLowerInvariant() ?? "")
            .Where(s => s.Length > 0 && s.Length <= 64)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        return list.Count == 0 ? ["read"] : list;
    }

    public static string ComputeSha256Hex(string input)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(input));
        return Convert.ToHexString(hash);
    }

    static string Base64UrlEncode(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
