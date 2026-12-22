using System.Security.Claims;
using Ledgerline.Modules.Iam;
using Microsoft.AspNetCore.Components.Authorization;

namespace Ledgerline.Web.Shell;

public sealed class SessionState(AuthenticationStateProvider authState, IamService iam)
{
    public SignedInUser? User { get; private set; }
    public CallerContext? Caller { get; private set; }
    public bool Loaded { get; private set; }
    public bool NeedsBookOnboarding => User != null && User.Books.Count == 0;
    public event Action? Changed;

    public async Task<bool> EnsureLoadedAsync(bool force = false)
    {
        if (Loaded && !force && Caller != null) return true;

        var state = await authState.GetAuthenticationStateAsync();
        var rawId = state.User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!int.TryParse(rawId, out var userId) || userId <= 0)
        {
            User = null;
            Caller = null;
            Loaded = true;
            return false;
        }

        User = await iam.GetSignedInUserAsync(userId);
        if (User == null)
        {
            Caller = null;
            Loaded = true;
            return false;
        }

        if (User.Books.Count == 0)
        {
            Caller = null;
            Loaded = true;
            return false;
        }

        Caller = await iam.ResolveCallerAsync(userId, Caller?.BookId ?? User.LastBookId);
        Loaded = true;
        return true;
    }

    public async Task SwitchBookAsync(int bookId)
    {
        if (User == null) return;
        Caller = await iam.ResolveCallerAsync(User.UserId, bookId);
        await iam.SetLastBookAsync(User.UserId, bookId);
        User = await iam.GetSignedInUserAsync(User.UserId);
        Changed?.Invoke();
    }

    public async Task RefreshBooksAsync()
    {
        if (User == null) return;
        User = await iam.GetSignedInUserAsync(User.UserId);
        if (User != null && User.Books.Count > 0)
            Caller = await iam.ResolveCallerAsync(User.UserId, Caller?.BookId ?? User.LastBookId);
        Changed?.Invoke();
    }
}
