using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;

namespace Ledgerline.Prototypes.Components.Access;

/// Holds a verified user name and password for a few minutes while the sign-in page asks which organization to enter (the user belongs to several).
/// The pair is kept in a protected, HttpOnly cookie that only the organization step reads: it never appears in a page or an address.
public static class SignInPick
{
    const string CookieName = "ll.pick";
    static readonly TimeSpan Life = TimeSpan.FromMinutes(5);
    sealed record Held(string Login, string Password);

    static ITimeLimitedDataProtector Protector(IDataProtectionProvider dp) =>
        dp.CreateProtector("Ledgerline.UiSignIn.OrgPick").ToTimeLimitedDataProtector();

    public static void Keep(HttpContext http, IDataProtectionProvider dp, string login, string password) =>
        http.Response.Cookies.Append(CookieName, Protector(dp).Protect(JsonSerializer.Serialize(new Held(login, password)), Life),
            new CookieOptions { HttpOnly = true, SameSite = SameSiteMode.Strict, IsEssential = true, Path = "/ui/login", MaxAge = Life });

    /// The held pair, or null when there is none or it has expired. It can be read once: the cookie is removed.
    public static (string Login, string Password)? Take(HttpContext http, IDataProtectionProvider dp)
    {
        var raw = http.Request.Cookies[CookieName];
        http.Response.Cookies.Delete(CookieName, new CookieOptions { Path = "/ui/login" });
        if (string.IsNullOrEmpty(raw)) return null;
        try
        {
            var held = JsonSerializer.Deserialize<Held>(Protector(dp).Unprotect(raw));
            return held == null ? null : (held.Login, held.Password);
        }
        catch (Exception) { return null; }
    }
}
