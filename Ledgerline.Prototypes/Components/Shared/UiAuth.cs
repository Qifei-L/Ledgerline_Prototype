using System.Security.Claims;
using Ledgerline.Application.Platform;
using Ledgerline.Domain.Platform;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;

namespace Ledgerline.Prototypes.Components.Shared;

/// 页面登录：用户名或邮箱 + 密码经 AuthService 校验（失败、停用都记安全日志），通过后发一个 cookie，
/// 里面只放用户号、令牌版本和登录进的组织。改密码、停用、"退出所有设备"都会让令牌版本变，旧 cookie 下次请求就失效；
/// 被移出组织后 cookie 也失效。
public static class UiAuth
{
    public const string Cookie = "ll-ui";
    public const string Pick = "ll-pick";
    const string Uid = "ll:uid", Tv = "ll:tv", Org = "ll:org";

    /// 当前登录用户号；没登录返回 null。
    public static int? UserId(ClaimsPrincipal? p) =>
        p?.FindFirst(Uid)?.Value is { } s && int.TryParse(s, out var id) ? id : null;

    /// 登录进的组织；没有返回 null。
    public static int? OrgId(ClaimsPrincipal? p) =>
        p?.FindFirst(Org)?.Value is { } s && int.TryParse(s, out var id) ? id : null;

    /// 只接受本站的相对地址，防止登录后被带去别的网站。
    public static string SafeReturn(string? url) =>
        !string.IsNullOrEmpty(url) && url.StartsWith('/') && !url.StartsWith("//") && !url.StartsWith("/\\") && !url.StartsWith("/login") ? url : "/";

    public static void Map(WebApplication app)
    {
        app.MapPost("/ui/login", async (HttpContext http, AuthService auth, [FromForm] string? login, [FromForm] string? password, [FromForm] string? returnUrl) =>
        {
            var back = SafeReturn(returnUrl);
            try
            {
                var s = auth.Login(new LoginReq(login ?? "", password ?? "", "web"), http.Connection.RemoteIpAddress?.ToString());
                var id = new ClaimsIdentity([new Claim(Uid, s.User.Id.ToString()), new Claim(Tv, s.User.TokenVersion.ToString()),
                    new Claim(Org, s.Org.Id.ToString()), new Claim(ClaimTypes.Name, s.User.DisplayName)], Cookie);
                await http.SignInAsync(Cookie, new ClaimsPrincipal(id));
                return Results.LocalRedirect(back);
            }
            catch (Exception ex) when (ex is UnauthorizedDomainException or ArgumentException or ValidationDomainException)
            {
                var q = $"?error={Uri.EscapeDataString(ex.Message)}&login={Uri.EscapeDataString(login ?? "")}";
                if (back != "/") q += $"&returnUrl={Uri.EscapeDataString(back)}";
                return Results.LocalRedirect("/login" + q);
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

    /// 每个请求核对一次：用户还在、没停用、令牌版本没变、还在登录进的组织里。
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
