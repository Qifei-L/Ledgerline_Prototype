using Ledgerline.Application.Governance;
using Ledgerline.Application.Platform;
using Ledgerline.Domain.Abstractions;
using Ledgerline.Domain.Platform;
using Ledgerline.Domain.GeneralLedger;

namespace Ledgerline.Prototypes.Components.Shared;

/// 页面的身份和账套选择：谁（登录的用户、所在组织）、哪本账（Me），外加几个小帮手。
/// 页面读写账套一律调应用层的具名方法（LedgerApp、FinanceApp ……，传 Me），不拿 GlBook。
/// 谁：登录的用户（cookie）。哪本账：这个用户选的公司（存在他的"默认账套"偏好里），
/// 没选或已无权打开时取他能打开的第一本。每个用户各开各的账套，互不影响。
public sealed class UiBook(Ledgerline.Application.Ledger.LedgerApp ledger, Ledgerline.Application.Ledger.AnalysisApp analysis,
    AccessControlService access, UserPreferenceService prefs,
    Microsoft.AspNetCore.Components.Authorization.AuthenticationStateProvider auth)
{
    Caller? _me;
    int? _uid;
    bool _uidRead;

    /// 登录的用户号；没登录返回 null。
    public int? UserId
    {
        get
        {
            if (!_uidRead) { _uid = UiAuth.UserId(auth.GetAuthenticationStateAsync().GetAwaiter().GetResult().User); _uidRead = true; }
            return _uid;
        }
    }

    public bool SignedIn => UserId != null && access.FindUser(UserId.Value) is { IsActive: true };

    /// 登录进的组织号；没登录返回 null。
    public int? OrgId => UiAuth.OrgId(auth.GetAuthenticationStateAsync().GetAwaiter().GetResult().User);

    /// 登录进的组织号；没有就拒绝。
    public int Org => OrgId ?? throw new UnauthorizedDomainException(L.T("Sign in first"));

    /// 当前用户是不是所在组织的管理员（管用户要这个身份）。
    public bool IsOrgAdmin => SignedIn && OrgId is int org && access.IsOrgAdmin(UserId!.Value, org);

    /// 显示用的名字：姓名，没有就用用户名。
    public string UserName() => UserId is int uid && access.FindUser(uid) is { } u ? (u.DisplayName != "" ? u.DisplayName : u.Username) : "";

    /// 这个用户在所在组织里能打开的公司（账套），不含已归档的。
    public IReadOnlyList<UserBookAccessView> Books() =>
        UserId is int uid && OrgId is int org
            ? access.GetUserBookAccess(uid, orgId: org).Where(b => b.Status == nameof(BookStatus.Active)).ToList()
            : [];

    /// 页面的调用方：谁、哪个账套。也用于直接调应用层方法（LedgerApp、FinanceApp ……）。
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

    /// 换公司：记成这个用户的默认账套，页面整页刷新后生效。
    public void OpenBook(int bookId)
    {
        var uid = UserId ?? throw new UnauthorizedDomainException(L.T("Sign in first"));
        if (!access.CanAccessBook(uid, bookId) || Books().All(b => b.BookId != bookId)) throw new ForbiddenDomainException(L.T("You have no access to this company."));
        prefs.UpdateGlobal(uid, new UpdatePreferencesReq(DefaultBookId: bookId));
        _me = null;
    }

    /// 当前用户在当前账套有没有这项权限（菜单、按钮用来决定显不显示）。
    public bool Can(string permission) => SignedIn && access.HasPermission(Me.UserId, Me.BookId, permission);

    // ---------- 很多页面都要的小东西（都经应用层方法） ----------

    /// 报表抬头：公司名称、代码、国家、本位币。
    public sealed record CompanyHead(string Name, string Code, string Country, string Currency);

    public CompanyHead Company()
    {
        var c = ledger.Company(Me);
        return new CompanyHead(c.Name, c.Code, c.Country, c.Currency);
    }

    /// 工作日期。
    public DateTime WorkDate() => ledger.WorkDate(Me);

    // ---------- 界面偏好（列表显示哪些列、行距；存在账本里） ----------

    /// 读一项界面偏好；没有返回 null。
    public List<string>? Pref(string key) => analysis.UiPref(Me, key);

    /// 改一项界面偏好（null = 删掉）。只是界面偏好，不是账务数据，不记审计。
    public void SetPref(string key, List<string>? value) => analysis.SetUiPref(Me, key, value);
}
