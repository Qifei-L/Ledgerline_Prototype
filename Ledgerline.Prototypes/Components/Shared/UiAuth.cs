using System.Security.Claims;
using Ledgerline.Application.Platform;
using Ledgerline.Domain.Platform;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;

namespace Ledgerline.Prototypes.Components.Shared;

/// Page sign-in: user name or email + password checked through AuthService (failures and disabled accounts are written to the security log); once passed a cookie is issued,
/// holding only the user id, the token version and the organization signed in to. Changing the password, disabling, and "sign out of all devices" all change the token version, so the old cookie is invalid on the next request;
/// after being removed from the organization the cookie is invalid too.
public static class UiAuth
{
    public const string Cookie = "ll-ui";
    public const string Pick = "ll-pick";
    const string Uid = "ll:uid", Tv = "ll:tv", Org = "ll:org";

    /// The id of the user currently signed in; null when not signed in.
    public static int? UserId(ClaimsPrincipal? p) =>
        p?.FindFirst(Uid)?.Value is { } s && int.TryParse(s, out var id) ? id : null;

    /// The organization signed in to; null if none.
    public static int? OrgId(ClaimsPrincipal? p) =>
        p?.FindFirst(Org)?.Value is { } s && int.TryParse(s, out var id) ? id : null;

    /// Only accepts relative addresses of this site, to prevent being taken to another website after signing in.
    public static string SafeReturn(string? url) =>
        !string.IsNullOrEmpty(url) && url.StartsWith('/') && !url.StartsWith("//") && !url.StartsWith("/\\") && !url.StartsWith("/login") ? url : "/";

    static async Task<IResult> SignIn(HttpContext http, AuthSessionResponse s, string back)
    {
        var id = new ClaimsIdentity([new Claim(Uid, s.User.Id.ToString()), new Claim(Tv, s.User.TokenVersion.ToString()),
            new Claim(Org, s.Org.Id.ToString()), new Claim(ClaimTypes.Name, s.User.DisplayName)], Cookie);
        await http.SignInAsync(Cookie, new ClaimsPrincipal(id));
        return Results.LocalRedirect(back);
    }

    static IResult ToLogin(string message, string? login, string back, string? extra = null)
    {
        var q = $"?error={Uri.EscapeDataString(message)}&login={Uri.EscapeDataString(login ?? "")}";
        if (back != "/") q += $"&returnUrl={Uri.EscapeDataString(back)}";
        return Results.LocalRedirect("/login" + q + extra);
    }

    public static void Map(WebApplication app)
    {
        // Step 1: user name or email + password. A user of several organizations is asked which one (step 2), the verified pair waiting in a protected cookie.
        app.MapPost("/ui/login", async (HttpContext http, AuthService auth, Microsoft.AspNetCore.DataProtection.IDataProtectionProvider dp,
            [FromForm] string? login, [FromForm] string? password, [FromForm] string? returnUrl) =>
        {
            var back = SafeReturn(returnUrl);
            try
            {
                var o = auth.LoginOrChoose(new LoginReq(login ?? "", password ?? "", "web"), http.Connection.RemoteIpAddress?.ToString());
                if (o.Session is { } s) return await SignIn(http, s, back);
                Ledgerline.Prototypes.Components.Access.SignInPick.Keep(http, dp, login ?? "", password ?? "");
                var q = "?pick=" + Uri.EscapeDataString(System.Text.Json.JsonSerializer.Serialize(o.Choose));
                if (back != "/") q += $"&returnUrl={Uri.EscapeDataString(back)}";
                return Results.LocalRedirect("/login" + q);
            }
            catch (Exception ex) when (ex is UnauthorizedDomainException or ArgumentException or ValidationDomainException)
            {
                return ToLogin(ex.Message, login, back);
            }
        });

        // Step 2: the organization chosen; the pair kept by step 1 signs in to it.
        app.MapPost("/ui/login/org", async (HttpContext http, AuthService auth, Microsoft.AspNetCore.DataProtection.IDataProtectionProvider dp,
            [FromForm] string? org, [FromForm] string? returnUrl) =>
        {
            var back = SafeReturn(returnUrl);
            var held = Ledgerline.Prototypes.Components.Access.SignInPick.Take(http, dp);
            if (held is not { } h) return ToLogin(L.T("The sign-in step has expired; enter your password again"), null, back);
            try
            {
                var s = auth.Login(new LoginReq(h.Login, h.Password, "web", org), http.Connection.RemoteIpAddress?.ToString());
                return await SignIn(http, s, back);
            }
            catch (Exception ex) when (ex is UnauthorizedDomainException or ArgumentException or ValidationDomainException)
            {
                return ToLogin(ex.Message, h.Login, back);
            }
        });

        // First run only: an installation with no user yet creates its first account, the organization administrator.
        app.MapPost("/ui/first-run", async (HttpContext http, AuthService auth,
            [FromForm] string? organization, [FromForm] string? name, [FromForm] string? username, [FromForm] string? email, [FromForm] string? password) =>
        {
            try
            {
                var s = auth.RegisterFirstAccount(new FirstAccountReq(username ?? "", email ?? "", password ?? "", organization ?? "", name),
                    http.Connection.RemoteIpAddress?.ToString());
                return await SignIn(http, s, "/");
            }
            catch (Exception ex) when (ex is DomainException or ArgumentException)
            {
                return Results.LocalRedirect("/login?error=" + Uri.EscapeDataString(ex.Message));
            }
        });

        app.MapPost("/ui/logout", async (HttpContext http, AuthService auth) =>
        {
            if (UserId(http.User) is int uid)
            {
                try { auth.Logout(uid, null, http.Connection.RemoteIpAddress?.ToString()); } catch (UnauthorizedDomainException) { }
            }
            await http.SignOutAsync(Cookie);
            return Results.LocalRedirect("/login");
        });
    }

    /// Checked on every request: the user still exists, is not disabled, the token version has not changed, and is still in the organization signed in to.
    public static async Task Validate(CookieValidatePrincipalContext ctx)
    {
        var users = ctx.HttpContext.RequestServices.GetRequiredService<Ledgerline.Domain.Abstractions.ManagementStore.IUserStore>();
        var access = ctx.HttpContext.RequestServices.GetRequiredService<AccessControlService>();
        var ok = UserId(ctx.Principal) is int uid && users.FindById(uid) is { IsActive: true } u
            && ctx.Principal!.FindFirst(Tv)?.Value == u.TokenVersion.ToString()
            && OrgId(ctx.Principal) is int org && access.IsOrgMember(uid, org);
        if (!ok)
        {
            ctx.RejectPrincipal();
            await ctx.HttpContext.SignOutAsync(Cookie);
        }
    }
}
