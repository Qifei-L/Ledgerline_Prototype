using Ledgerline.Domain.Platform;

namespace Ledgerline.Application.Platform;

/// 界面的登录会话：这个浏览器连接里是谁、在用哪本账。Blazor 每个连接一份（scoped），
/// 界面调用应用层时用 Caller 带上它；没登录、没选账套就拒绝，不会落到某个默认用户或全局那本账上。
public sealed class UserSession(AuthService auth, AccessControlService access)
{
    int _userId;
    int _bookId;
    string? _refreshToken;
    string? _ip;

    public bool SignedIn => _userId > 0;

    public int UserId => _userId > 0 ? _userId : throw new UnauthorizedDomainException(L.T("Sign in first"));

    public int BookId => _bookId > 0 ? _bookId : throw new ValidationDomainException(L.T("Select a book first"));

    /// 当前调用方；没登录或没选账套时拒绝。
    public Caller Caller => new(UserId, BookId, Ledgerline.Domain.GeneralLedger.ActorChannel.Page, _ip);

    /// 这个用户能打开的账套。
    public IReadOnlyList<UserBookAccessView> Books => access.GetUserBookAccess(UserId);

    /// 用户名或邮箱 + 密码登录；登录后先打开默认账套（个人偏好里的，其次成员关系里标为默认的，再其次第一本）。
    public UserView SignIn(string login, string password, string? ip = null)
    {
        var s = auth.Login(new LoginReq(login, password, "web"), ip);
        _userId = s.User.Id;
        _refreshToken = s.RefreshToken;
        _ip = ip;
        _bookId = 0;
        var pick = s.Preferences.Global.DefaultBookId is int d && s.Books.Any(b => b.BookId == d)
            ? d
            : (s.Books.FirstOrDefault(b => b.IsDefault) ?? s.Books.FirstOrDefault())?.BookId ?? 0;
        if (pick > 0) _bookId = pick;
        return s.User;
    }

    /// 换账套：只能换到这个用户有成员关系的账套。
    public void SelectBook(int bookId)
    {
        if (!access.CanAccessBook(UserId, bookId))
            throw new ForbiddenDomainException(L.T("No access permission for book #{0}", bookId));
        _bookId = bookId;
    }

    public void SignOut()
    {
        if (_userId > 0)
            auth.Logout(_userId, new LogoutReq(_refreshToken), _ip);
        _userId = 0;
        _bookId = 0;
        _refreshToken = null;
    }
}
