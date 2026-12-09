using Ledgerline.Application.Governance;
using Ledgerline.Application.Platform;
using Ledgerline.Domain.Abstractions;
using Ledgerline.Domain.Platform;
using Ledgerline.Prototypes.GeneralLedger;

namespace Ledgerline.Prototypes.Components.Shared;

/// 页面读写账套的唯一入口：页面不直接拿 GlBook，也不自己 lock / Save，一律经统一入口
/// （有效用户、权限、账套锁、账套时钟、过账期间、审批、保存、审计）。
/// 谁：登录的用户（cookie）。哪本账：这个用户选的公司（存在他的"默认账套"偏好里），
/// 没选或已无权打开时取他能打开的第一本。每个用户各开各的账套，互不影响。
public sealed class UiBook(BookCommandExecutor exec, AccessControlService access, UserPreferenceService prefs,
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

    /// 显示用的名字：姓名，没有就用用户名。
    public string UserName() => UserId is int uid && access.FindUser(uid) is { } u ? (u.DisplayName != "" ? u.DisplayName : u.Username) : "";

    /// 这个用户能打开的公司（账套），不含已归档的。
    public IReadOnlyList<UserBookAccessView> Books() =>
        UserId is int uid ? access.GetUserBookAccess(uid).Where(b => b.Status == nameof(BookStatus.Active)).ToList() : [];

    /// 页面的调用方：谁、哪个账套。也用于直接调应用层方法（LedgerApp、FinanceApp ……）。
    public Caller Me => _me ??= ResolveMe();

    Caller ResolveMe()
    {
        var uid = UserId ?? throw new UnauthorizedDomainException("请先登录");
        var mine = Books();
        var pick = prefs.GetEffective(uid).Global.DefaultBookId;
        var book = mine.FirstOrDefault(b => b.BookId == pick) ?? mine.FirstOrDefault(b => b.IsDefault) ?? mine.FirstOrDefault()
            ?? throw new ForbiddenDomainException("你还没有可以打开的公司，请联系管理员");
        return new Caller(uid, book.BookId);
    }

    /// 换公司：记成这个用户的默认账套，页面整页刷新后生效。
    public void OpenBook(int bookId)
    {
        var uid = UserId ?? throw new UnauthorizedDomainException("请先登录");
        if (!access.CanAccessBook(uid, bookId)) throw new ForbiddenDomainException("没有这个公司的权限");
        prefs.UpdateGlobal(uid, new UpdatePreferencesReq(DefaultBookId: bookId));
        _me = null;
    }

    /// 当前用户在当前账套有没有这项权限（菜单、按钮用来决定显不显示）。
    public bool Can(string permission) => SignedIn && access.HasPermission(Me.UserId, Me.BookId, permission);

    /// 读：在账套锁内取出页面要显示的东西。
    public T Read<T>(string permission, Func<GlBook, T> query) => exec.Read(Me, permission, query);

    /// 写：在账套锁内改，写完保存并记审计（动作名固定，对象由 target 从结果里取）。
    public T Write<T>(string permission, ApprovalRequirement approval, AuditAction auditAction, Func<GlBook, T> command, Func<T, string>? target = null) =>
        exec.Write(Me, permission, approval, auditAction, command, target);

    /// 没有返回值的写。
    public void Write(string permission, ApprovalRequirement approval, AuditAction auditAction, Action<GlBook> command, string? target = null) =>
        exec.Write(Me, permission, approval, auditAction, gl => { command(gl); return 0; }, _ => target ?? "");

    // ---------- 很多页面都要的小东西 ----------

    /// 报表抬头：公司名称、代码、国家、本位币。
    public sealed record CompanyHead(string Name, string Code, string Country, string Currency);

    public CompanyHead Company() => exec.Read(Me, Permissions.BooksRead, gl => new CompanyHead(gl.Company.Name, gl.Company.Code, gl.Company.Country, gl.Company.Currency));

    /// 工作日期。
    public DateTime WorkDate() => exec.Read(Me, Permissions.BooksRead, gl => gl.WorkDate);

    // ---------- 界面偏好（列表显示哪些列、行距；存在账本里） ----------

    /// 读一项界面偏好；没有返回 null。
    public List<string>? Pref(string key) =>
        exec.Read(Me, Permissions.BooksRead, gl => gl.ColumnPrefs.TryGetValue(key, out var v) ? v.ToList() : null);

    /// 改一项界面偏好（null = 删掉）：经统一入口加锁并保存。只是界面偏好，不是账务数据，不记审计。
    public void SetPref(string key, List<string>? value) =>
        exec.Write(Me.UserId, Me.BookId, Permissions.BooksRead, ApprovalRequirement.Exempt("界面偏好，不过账"), gl =>
        {
            if (value == null) gl.ColumnPrefs.Remove(key);
            else gl.ColumnPrefs[key] = value;
            return 0;
        });
}
