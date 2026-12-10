using Ledgerline.Application.Governance;
using Ledgerline.Application.Platform;
using Ledgerline.Domain.Abstractions;
using Ledgerline.Domain.Platform;
using Ledgerline.Domain.GeneralLedger;

namespace Ledgerline.Prototypes.Components.Shared;

/// The page's identity and book selection: who (the signed-in user, their organization), which book (Me), plus a few small helpers.
/// Pages always read and write the book through named methods of the application layer (LedgerApp, FinanceApp ..., passing Me), and never take a GlBook.
/// Who: the signed-in user (cookie). Which book: the company this user picked (stored in his "default book" preference),
/// or, when none was picked or he can no longer open it, the first one he can open. Each user has his own book open, with no effect on others.
public sealed class UiBook(Ledgerline.Application.Ledger.LedgerApp ledger, Ledgerline.Application.Ledger.AnalysisApp analysis,
    AccessControlService access, UserPreferenceService prefs,
    Microsoft.AspNetCore.Components.Authorization.AuthenticationStateProvider auth)
{
    Caller? _me;
    int? _uid;
    bool _uidRead;

    /// The signed-in user id; null when not signed in.
    public int? UserId
    {
        get
        {
            if (!_uidRead) { _uid = UiAuth.UserId(auth.GetAuthenticationStateAsync().GetAwaiter().GetResult().User); _uidRead = true; }
            return _uid;
        }
    }

    public bool SignedIn => UserId != null && access.FindUser(UserId.Value) is { IsActive: true };

    /// The id of the organization signed in to; null when not signed in.
    public int? OrgId => UiAuth.OrgId(auth.GetAuthenticationStateAsync().GetAwaiter().GetResult().User);

    /// The id of the organization signed in to; refuse if there is none.
    public int Org => OrgId ?? throw new UnauthorizedDomainException(L.T("Sign in first"));

    /// Whether the current user is an administrator of his organization (managing users needs this identity).
    public bool IsOrgAdmin => SignedIn && OrgId is int org && access.IsOrgAdmin(UserId!.Value, org);

    /// The name for display: the full name, or the user name if there is none.
    public string UserName() => UserId is int uid && access.FindUser(uid) is { } u ? (u.DisplayName != "" ? u.DisplayName : u.Username) : "";

    /// The companies (books) this user can open in his organization, not including archived ones.
    public IReadOnlyList<UserBookAccessView> Books() =>
        UserId is int uid && OrgId is int org
            ? access.GetUserBookAccess(uid, orgId: org).Where(b => b.Status == nameof(BookStatus.Active)).ToList()
            : [];

    /// The caller of the page: who, which book. Also used to call application-layer methods directly (LedgerApp, FinanceApp ...).
    public Caller Me => _me ??= ResolveMe();

    Caller ResolveMe()
    {
        var uid = UserId ?? throw new UnauthorizedDomainException(L.T("Sign in first"));
        var mine = Books();
        var pick = prefs.GetEffective(uid).Global.DefaultBookId;
        var book = mine.FirstOrDefault(b => b.BookId == pick) ?? mine.FirstOrDefault(b => b.IsDefault) ?? mine.FirstOrDefault()
            ?? throw new ForbiddenDomainException(L.T("You do not have a company to open yet. Ask the administrator."));
        return new Caller(uid, book.BookId, Ledgerline.Domain.GeneralLedger.ActorChannel.Page);
    }

    /// Switch company: recorded as this user's default book; it takes effect after the whole page refreshes.
    public void OpenBook(int bookId)
    {
        var uid = UserId ?? throw new UnauthorizedDomainException(L.T("Sign in first"));
        if (!access.CanAccessBook(uid, bookId) || Books().All(b => b.BookId != bookId)) throw new ForbiddenDomainException(L.T("You have no access to this company."));
        prefs.UpdateGlobal(uid, new UpdatePreferencesReq(DefaultBookId: bookId));
        _me = null;
    }

    /// Whether the current user has this permission in the current book (menus and buttons use it to decide whether to show).
    public bool Can(string permission) => SignedIn && access.HasPermission(Me.UserId, Me.BookId, permission);

    // ---------- Small things many pages need (all through application-layer methods) ----------

    /// Report heading: company name, code, country, local currency.
    public sealed record CompanyHead(string Name, string Code, string Country, string Currency);

    public CompanyHead Company()
    {
        var c = ledger.Company(Me);
        return new CompanyHead(c.Name, c.Code, c.Country, c.Currency);
    }

    /// Work date.
    public DateTime WorkDate() => ledger.WorkDate(Me);

    // ---------- UI preferences (which columns a list shows, row spacing; stored in the ledger) ----------

    /// Read one UI preference; returns null if there is none.
    public List<string>? Pref(string key) => analysis.UiPref(Me, key);

    /// Change one UI preference (null = delete). It is only a UI preference, not accounting data, and no audit is written.
    public void SetPref(string key, List<string>? value) => analysis.SetUiPref(Me, key, value);
}
