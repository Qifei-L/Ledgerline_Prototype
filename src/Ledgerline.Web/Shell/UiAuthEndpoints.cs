using System.Security.Claims;
using Ledgerline.Modules.Iam;
using Microsoft.AspNetCore.Authentication;

namespace Ledgerline.Web.Shell;

public static class UiAuthEndpoints
{
    public static void MapUiAuthEndpoints(this WebApplication app)
    {
        app.MapPost("/ui/login", async (HttpContext ctx, IamService iam, CancellationToken ct) =>
        {
            var form = await ctx.Request.ReadFormAsync(ct);
            var email = form["email"].ToString();
            var password = form["password"].ToString();
            try
            {
                var user = await iam.SignInAsync(email, password, ct);
                await SignInCookieAsync(ctx, user);
                return Results.Redirect("/");
            }
            catch (Exception ex)
            {
                return Results.Redirect($"/login?error={Uri.EscapeDataString(ex.Message)}");
            }
        }).DisableAntiforgery();

        app.MapPost("/ui/bootstrap", async (HttpContext ctx, IamService iam, CancellationToken ct) =>
        {
            var form = await ctx.Request.ReadFormAsync(ct);
            try
            {
                var user = await iam.BootstrapAsync(
                    form["email"].ToString(),
                    form["displayName"].ToString(),
                    form["password"].ToString(),
                    form["bookSlug"].ToString(),
                    form["bookName"].ToString(),
                    form["baseCurrency"].ToString(),
                    ct);
                await SignInCookieAsync(ctx, user);
                return Results.Redirect("/");
            }
            catch (Exception ex)
            {
                return Results.Redirect($"/login?error={Uri.EscapeDataString(ex.Message)}");
            }
        }).DisableAntiforgery();

        app.MapPost("/ui/logout", async (HttpContext ctx) =>
        {
            await ctx.SignOutAsync(AuthSchemes.Cookie);
            return Results.Redirect("/login");
        }).DisableAntiforgery();

        app.MapPost("/ui/lang", (HttpContext ctx) =>
        {
            var lang = ctx.Request.Form["lang"].ToString() == "zh" ? "zh" : "en";
            var back = ctx.Request.Form["returnUrl"].ToString();
            if (string.IsNullOrWhiteSpace(back) || !back.StartsWith('/')) back = "/";
            ctx.Response.Cookies.Append("ll.lang", lang, new CookieOptions
            {
                HttpOnly = false,
                SameSite = SameSiteMode.Lax,
                Expires = DateTimeOffset.UtcNow.AddYears(1)
            });
            return Results.Redirect(back);
        }).DisableAntiforgery();
    }

    private static Task SignInCookieAsync(HttpContext ctx, SignedInUser user)
    {
        var claims = new[]
        {
            new Claim(ClaimTypes.NameIdentifier, user.UserId.ToString()),
            new Claim(ClaimTypes.Email, user.Email),
            new Claim(ClaimTypes.Name, user.DisplayName),
            new Claim("org_admin", user.IsOrgAdmin ? "1" : "0")
        };
        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, AuthSchemes.Cookie));
        return ctx.SignInAsync(AuthSchemes.Cookie, principal, new AuthenticationProperties { IsPersistent = true });
    }
}
