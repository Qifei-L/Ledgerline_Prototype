using System.Security.Claims;
using Ledgerline.Modules.Iam;
using Microsoft.AspNetCore.Antiforgery;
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
                return Results.Redirect(user.Books.Count == 0 ? "/onboarding/book" : "/");
            }
            catch (Exception ex)
            {
                return Results.Redirect($"/login?error={Uri.EscapeDataString(ex.Message)}");
            }
        });

        app.MapPost("/ui/bootstrap-admin", async (HttpContext ctx, IamService iam, CancellationToken ct) =>
        {
            var form = await ctx.Request.ReadFormAsync(ct);
            try
            {
                var user = await iam.BootstrapAdminOnlyAsync(
                    form["email"].ToString(),
                    form["displayName"].ToString(),
                    form["password"].ToString(),
                    ct);
                await SignInCookieAsync(ctx, user);
                return Results.Redirect("/onboarding/book");
            }
            catch (Exception ex)
            {
                return Results.Redirect($"/login?error={Uri.EscapeDataString(ex.Message)}");
            }
        });

        app.MapPost("/ui/onboarding/create-book", async (HttpContext ctx, IAntiforgery antiforgery, IamService iam, CancellationToken ct) =>
        {
            try
            {
                await antiforgery.ValidateRequestAsync(ctx);
            }
            catch (AntiforgeryValidationException)
            {
                return Results.BadRequest(new { error = "Invalid antiforgery token." });
            }

            var rawId = ctx.User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (!int.TryParse(rawId, out var userId) || userId <= 0)
                return Results.Redirect("/login");

            var form = await ctx.Request.ReadFormAsync(ct);
            try
            {
                var countryCode = form["countryCode"].ToString();
                if (string.IsNullOrWhiteSpace(countryCode)) countryCode = "KH";
                await iam.CreateBookForAdminUserAsync(
                    userId,
                    new CreateBookRequest(
                        form["bookSlug"].ToString(),
                        form["bookName"].ToString(),
                        form["baseCurrency"].ToString(),
                        countryCode,
                        VatTin: form["vatTin"].ToString()),
                    ct);
                return Results.Redirect("/");
            }
            catch (Exception ex)
            {
                return Results.Redirect($"/onboarding/book?error={Uri.EscapeDataString(ex.Message)}");
            }
        });

        app.MapPost("/ui/bootstrap", async (HttpContext ctx, IamService iam, CancellationToken ct) =>
        {
            var form = await ctx.Request.ReadFormAsync(ct);
            try
            {
                var bookSlug = form["bookSlug"].ToString();
                if (string.IsNullOrWhiteSpace(bookSlug))
                {
                    var adminOnly = await iam.BootstrapAdminOnlyAsync(
                        form["email"].ToString(),
                        form["displayName"].ToString(),
                        form["password"].ToString(),
                        ct);
                    await SignInCookieAsync(ctx, adminOnly);
                    return Results.Redirect("/onboarding/book");
                }

                var user = await iam.BootstrapAsync(
                    form["email"].ToString(),
                    form["displayName"].ToString(),
                    form["password"].ToString(),
                    bookSlug,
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
        });

        app.MapPost("/ui/logout", async (HttpContext ctx, IAntiforgery antiforgery) =>
        {
            try
            {
                await antiforgery.ValidateRequestAsync(ctx);
            }
            catch (AntiforgeryValidationException)
            {
                return Results.BadRequest(new { error = "Invalid antiforgery token." });
            }

            await ctx.SignOutAsync(AuthSchemes.Cookie);
            return Results.Redirect("/login");
        });

        app.MapPost("/ui/lang", async (HttpContext ctx, IAntiforgery antiforgery) =>
        {
            try
            {
                await antiforgery.ValidateRequestAsync(ctx);
            }
            catch (AntiforgeryValidationException)
            {
                return Results.BadRequest(new { error = "Invalid antiforgery token." });
            }

            var form = await ctx.Request.ReadFormAsync();
            var lang = form["lang"].ToString() == "zh" ? "zh" : "en";
            var back = form["returnUrl"].ToString();
            if (string.IsNullOrWhiteSpace(back) || !back.StartsWith('/')) back = "/";
            ctx.Response.Cookies.Append("ll.lang", lang, new CookieOptions
            {
                HttpOnly = false,
                SameSite = SameSiteMode.Lax,
                Expires = DateTimeOffset.UtcNow.AddYears(1)
            });
            return Results.Redirect(back);
        });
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
