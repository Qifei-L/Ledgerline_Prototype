using System.Globalization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Localization;
using Microsoft.AspNetCore.Mvc;

namespace Ledgerline.Prototypes.Components.Shared;

/// Language of the user interface and of the REST API messages: English (default) or Chinese.
/// The choice is kept in the standard ASP.NET culture cookie; the request localization middleware sets the UI culture
/// from it (or from Accept-Language) for every request, and Blazor Server carries it into the circuit.
/// Only the UI culture changes: number and date formats stay those of the server culture.
public static class UiLang
{
    public static readonly string[] Languages = ["en", "zh"];

    public static void Add(WebApplication app)
    {
        var format = CultureInfo.CurrentCulture;
        var ui = Languages.Select(l => new CultureInfo(l)).ToList();
        app.UseRequestLocalization(o =>
        {
            o.DefaultRequestCulture = new RequestCulture(format, ui[0]);
            o.SupportedCultures = [format];
            o.SupportedUICultures = ui;
            o.FallBackToParentUICultures = true;
        });
    }

    public static void Map(WebApplication app)
    {
        // The switch in the top bar / on the login page posts here: sets the culture cookie and goes back to the same page.
        app.MapPost("/ui/lang", (HttpContext http, [FromForm] string? lang, [FromForm] string? returnUrl) =>
        {
            var l = lang == "zh" ? "zh" : "en";
            http.Response.Cookies.Append(CookieRequestCultureProvider.DefaultCookieName,
                CookieRequestCultureProvider.MakeCookieValue(new RequestCulture(CultureInfo.CurrentCulture, new CultureInfo(l))),
                new CookieOptions { Expires = DateTimeOffset.UtcNow.AddYears(1), IsEssential = true, SameSite = SameSiteMode.Lax, Path = "/" });
            // back to the page the form was posted from (Referer), same site only
            var back = returnUrl;
            if (string.IsNullOrEmpty(back) && Uri.TryCreate(http.Request.Headers.Referer.ToString(), UriKind.Absolute, out var r)
                && string.Equals(r.Authority, http.Request.Host.Value, StringComparison.OrdinalIgnoreCase))
                back = r.PathAndQuery;
            return Results.LocalRedirect(UiAuth.SafeReturn(back));
        }).DisableAntiforgery();
    }
}
