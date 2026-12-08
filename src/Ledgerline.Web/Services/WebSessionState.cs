using Ledgerline.Application.Platform;
using Ledgerline.Domain.Abstractions;
using Ledgerline.Domain.Platform;
using Ledgerline.Prototypes.GeneralLedger;

namespace Ledgerline.Web.Services;

/// Scoped Blazor Server session tracking the signed-in user, live JWT tokens, active book, and preferences.
public sealed class WebSessionState
{
    readonly AuthService _auth;
    readonly AccessControlService _access;
    readonly MultiBookManager _books;
    readonly UserPreferenceService _prefs;
    readonly IUserStore _users;
    readonly IJwtTokenService _jwt;
    readonly BookCommandExecutor _executor;

    public WebSessionState(
        AuthService auth,
        AccessControlService access,
        MultiBookManager books,
        UserPreferenceService prefs,
        IUserStore users,
        IJwtTokenService jwt,
        BookCommandExecutor executor)
    {
        _auth = auth;
        _access = access;
        _books = books;
        _prefs = prefs;
        _users = users;
        _jwt = jwt;
        _executor = executor;

        // Default demo session starts signed in as seeded admin so ERP modules are immediately interactive;
        // users can switch to accountant/viewer or sign out on /platform/login at any time.
        var admin = _users.FindByUsernameOrEmail("admin");
        if (admin != null)
        {
            var token = _jwt.IssueAccessToken(admin);
            AccessToken = token.Token;
            AccessExpiresAtUtc = token.ExpiresAtUtc;
            CurrentUser = AccessControlService.ToView(admin);
            ReloadProfile();
        }
    }

    public event Action? Changed;

    public UserView? CurrentUser { get; private set; }
    public bool IsAuthenticated => CurrentUser != null;
    public string AccessToken { get; private set; } = "";
    public DateTime? AccessExpiresAtUtc { get; private set; }
    public string RefreshToken { get; private set; } = "";
    public DateTime? RefreshExpiresAtUtc { get; private set; }

    public int? ActiveBookId { get; private set; }
    public string ActiveBookCode { get; private set; } = "DEMO";
    public IReadOnlyList<UserBookAccessView> AccessibleBooks { get; private set; } = [];
    public IReadOnlyList<string> ActivePermissions { get; private set; } = [];
    public EffectivePreferencesView? Preferences { get; private set; }

    public GlBook ActiveGlBook =>
        ActiveBookId is int bid && _books.FindRecord(bid) != null
            ? _books.GetLiveBook(bid)
            : _books.GetLiveBook(_books.GetDefaultBookRecord().Id);

    public T Read<T>(string permission, Func<GlBook, T> query) =>
        _executor.Read(RequireActorUserId(), ResolveActiveBookId(), permission, query);

    public T Write<T>(
        string permission,
        ApprovalRequirement approval,
        Func<GlBook, T> command) =>
        _executor.Write(RequireActorUserId(), ResolveActiveBookId(), permission, approval, command);

    int RequireActorUserId() =>
        CurrentUser?.Id ?? throw new UnauthorizedDomainException("请先登录系统后再执行该操作");

    int ResolveActiveBookId() =>
        ActiveBookId is int bid && _books.FindRecord(bid) != null
            ? bid
            : _books.GetDefaultBookRecord().Id;

    public bool HasPermission(string permission) =>
        CurrentUser != null && _access.HasPermission(CurrentUser.Id, ActiveBookId, permission);

    public AuthSessionResponse SignIn(string login, string password)
    {
        var session = _auth.Login(new LoginReq(login, password, "Radzen.Blazor Web"));
        ApplySession(session);
        return session;
    }

    public AuthSessionResponse Register(string username, string email, string password, string? displayName)
    {
        var session = _auth.Register(new RegisterReq(username, email, password, displayName, "Radzen.Blazor Web"));
        ApplySession(session);
        return session;
    }

    public AuthSessionResponse RefreshSession()
    {
        var session = _auth.Refresh(new RefreshReq(RefreshToken, "Radzen.Blazor Web"));
        ApplySession(session);
        return session;
    }

    public void SignOut(bool allDevices = false)
    {
        if (CurrentUser != null)
            _auth.Logout(CurrentUser.Id, new LogoutReq(RefreshToken, allDevices));

        CurrentUser = null;
        AccessToken = "";
        AccessExpiresAtUtc = null;
        RefreshToken = "";
        RefreshExpiresAtUtc = null;
        AccessibleBooks = [];
        ActivePermissions = [];
        Preferences = null;
        Changed?.Invoke();
    }

    public void SwitchBook(int bookId)
    {
        if (CurrentUser == null) return;
        if (!_access.CanAccessBook(CurrentUser.Id, bookId))
            throw new Ledgerline.Domain.Platform.ForbiddenDomainException($"当前账号无权访问账套 #{bookId}");

        ActiveBookId = bookId;
        ReloadProfile();
    }

    public void ReloadProfile()
    {
        if (CurrentUser == null)
        {
            Changed?.Invoke();
            return;
        }

        var me = _auth.GetMe(CurrentUser.Id, ActiveBookId);
        CurrentUser = me.User;
        ActiveBookId = me.ActiveBookId;
        ActiveBookCode = me.ActiveBookCode ?? "DEMO";
        AccessibleBooks = me.Books;
        ActivePermissions = me.ActivePermissions;
        Preferences = me.Preferences;
        Changed?.Invoke();
    }

    void ApplySession(AuthSessionResponse session)
    {
        CurrentUser = session.User;
        AccessToken = session.AccessToken;
        AccessExpiresAtUtc = session.AccessExpiresAtUtc;
        RefreshToken = session.RefreshToken;
        RefreshExpiresAtUtc = session.RefreshExpiresAtUtc;
        ActiveBookId = session.Preferences.Global.DefaultBookId ?? session.Books.FirstOrDefault()?.BookId;
        ReloadProfile();
    }
}
