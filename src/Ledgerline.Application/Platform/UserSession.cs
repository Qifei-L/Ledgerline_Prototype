using Ledgerline.Domain.Platform;

namespace Ledgerline.Application.Platform;

/// The UI's sign-in session: who is in this browser connection and which book they use. One per Blazor connection (scoped),
/// and when the UI calls the application layer it carries it with Caller; without signing in or without picking a book it is refused and never falls onto some default user or the global book.
public sealed class UserSession(AuthService auth, AccessControlService access)
{
    int _userId;
    int _bookId;
    string? _refreshToken;
    string? _ip;

    public bool SignedIn => _userId > 0;

    public int UserId => _userId > 0 ? _userId : throw new UnauthorizedDomainException(L.T("Sign in first"));

    public int BookId => _bookId > 0 ? _bookId : throw new ValidationDomainException(L.T("Select a book first"));

    /// The current caller; refused when not signed in or no book is picked.
    public Caller Caller => new(UserId, BookId, Ledgerline.Domain.GeneralLedger.ActorChannel.Page, _ip);

    /// The books this user can open.
    public IReadOnlyList<UserBookAccessView> Books => access.GetUserBookAccess(UserId);

    /// Sign in with user name or email + password; after signing in the default book is opened first (the one in personal preferences, then the one marked default in the memberships, then the first).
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

    /// Switch book: only to a book the user has a membership in.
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
