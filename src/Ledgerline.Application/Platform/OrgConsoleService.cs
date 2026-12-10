using Ledgerline.Domain.Abstractions;
using Ledgerline.Domain.Abstractions.ManagementStore;
using Ledgerline.Domain.Platform;

namespace Ledgerline.Application.Platform;

/// One of the organization's books as the console lists it (archived ones included).
public sealed record OrgBookRow(int Id, string Code, string Name, string Country, string Currency, string TemplateCode, bool Archived, DateTime CreatedAtUtc);

/// What the organization administrator's console needs on top of the existing services. It only composes them: it checks nothing of its own beyond "is an organization administrator",
/// and every change goes through MultiBookManager / OrgAndTokenService / AccessControlService, which apply their own rules and write the security log.
public sealed class OrgConsoleService(
    IOrgStore orgs,
    IBookRegistryStore books,
    IMembershipStore memberships,
    IRoleStore roles,
    AccessControlService access,
    OrgAndTokenService orgService,
    MultiBookManager bookManager)
{
    /// The organization's books, archived ones included (AccessControlService.OrgBooks lists active ones only).
    public IReadOnlyList<OrgBookRow> ListBooks(int actorUserId, int orgId)
    {
        access.RequireOrgAdmin(actorUserId, orgId);
        var org = orgs.FindById(orgId) ?? throw new NotFoundDomainException(L.T("Organization does not exist: #{0}", orgId));
        return books.List(includeArchived: true).Where(b => org.BookIds.Contains(b.Id))
            .Select(ToRow).OrderBy(b => b.Archived).ThenBy(b => b.Code, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// Creates a book for the organization: the book is made (MultiBookManager.CreateBook), linked to the organization, and the organization administrators get access to it.
    public BookSummaryView CreateBook(int actorUserId, int orgId, CreateBookReq req, string? ip = null)
    {
        access.RequireOrgAdmin(actorUserId, orgId);
        var created = bookManager.CreateBook(actorUserId, req, ip);
        orgService.AttachBook(actorUserId, orgId, created.Id, ip);
        GrantOrgAdminsAccess(actorUserId, orgId, ip);
        return created;
    }

    /// Copies a book of the organization into a new book of the same organization.
    public BookSummaryView CopyBook(int actorUserId, int orgId, int sourceBookId, CopyBookReq req, string? ip = null)
    {
        access.RequireOrgAdmin(actorUserId, orgId);
        var org = orgs.FindById(orgId)!;
        if (!org.BookIds.Contains(sourceBookId))
            throw new ForbiddenDomainException(L.T("Book #{0} does not belong to this organization", sourceBookId));
        var created = bookManager.CopyBook(actorUserId, sourceBookId, req, ip);
        orgService.AttachBook(actorUserId, orgId, created.Id, ip);
        GrantOrgAdminsAccess(actorUserId, orgId, ip);
        return created;
    }

    /// Makes a member an organization administrator (Admin) or an ordinary member, and keeps the owner decision that organization administrators
    /// administer every book of their organization: an administrator without a role in a book gets the book owner role there.
    public void SetOrganizationAdmin(int actorUserId, int orgId, int targetUserId, bool admin, string? ip = null)
    {
        access.RequireOrgAdmin(actorUserId, orgId);
        var current = orgs.FindMembership(orgId, targetUserId)
            ?? throw new NotFoundDomainException(L.T("User #{0} is not in this organization", targetUserId));
        if (current.Role == OrgRole.Owner)
        {
            // An Owner stays an organization administrator; changing an Owner is the organization owner's own business (OrgAndTokenService enforces who may).
            if (admin) return;
            orgService.UpsertMember(actorUserId, orgId, new UpsertOrgMemberReq(targetUserId, OrgRole.Member), ip);
            return;
        }
        orgService.UpsertMember(actorUserId, orgId, new UpsertOrgMemberReq(targetUserId, admin ? OrgRole.Admin : OrgRole.Member), ip);
        if (admin) GrantOrgAdminsAccess(actorUserId, orgId, ip);
    }

    /// Every organization administrator (Owner / Admin) who has no role in one of the organization's books becomes its book owner. Returns how many roles were added.
    public int GrantOrgAdminsAccess(int actorUserId, int orgId, string? ip = null)
    {
        access.RequireOrgAdmin(actorUserId, orgId);
        var org = orgs.FindById(orgId)!;
        var added = 0;
        foreach (var m in orgs.ListMembers(orgId).Where(m => m.Role is OrgRole.Owner or OrgRole.Admin))
        {
            if (access.FindUser(m.UserId) is not { IsActive: true, IsSuperAdmin: false }) continue;
            foreach (var bookId in org.BookIds)
            {
                if (books.FindById(bookId) is not { Status: BookStatus.Active }) continue;
                if (memberships.Find(m.UserId, bookId) != null) continue;
                access.AssignBookMember(actorUserId, bookId, m.UserId, new AssignMemberReq("owner"), ip);
                added++;
            }
        }
        return added;
    }

    /// The organization's own record for the console (name, code, billing e-mail).
    public OrgDetailView GetOrganization(int actorUserId, int orgId)
    {
        access.RequireOrgAdmin(actorUserId, orgId);
        return orgService.GetOrganization(actorUserId, orgId);
    }

    static OrgBookRow ToRow(BookRecord b) =>
        new(b.Id, b.Code, b.Name, b.Country, b.Currency, b.TemplateCode, b.Status == BookStatus.Archived, b.CreatedAtUtc);
}
