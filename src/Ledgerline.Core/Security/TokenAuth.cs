using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Ledgerline.Core.Primitives;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Ledgerline.Core.Security;

public static class AuthSchemes
{
    public const string Bearer = "LedgerlineBearer";
    public const string Cookie = "LedgerlineCookie";
    public const string Policy = "LedgerlinePolicy";
}

public sealed record ApiKeyIdentity(int UserId, string Email, string DisplayName, bool IsOrgAdmin, bool ReadOnly);

public interface IApiKeyValidator
{
    Task<ApiKeyIdentity?> ValidateAsync(string rawKey, CancellationToken ct = default);
}

public sealed class TokenOptions
{
    public string SigningKey { get; set; } = string.Empty;
    public int ExpiresMinutes { get; set; } = 720;
}

public sealed class TokenService(TokenOptions options)
{
    private readonly byte[] _key = !string.IsNullOrWhiteSpace(options.SigningKey)
        ? SHA256.HashData(Encoding.UTF8.GetBytes(options.SigningKey))
        : throw new InvalidOperationException("TokenOptions.SigningKey must be configured.");

    public string IssueToken(SignedInUser user)
    {
        var exp = DateTimeOffset.UtcNow.AddMinutes(options.ExpiresMinutes).ToUnixTimeSeconds();
        var payload = new TokenPayload(user.UserId, user.Email, user.DisplayName, user.IsOrgAdmin, exp);
        var headerB64 = Base64Url("""{"alg":"HS256","typ":"JWT"}""");
        var payloadB64 = Base64Url(JsonSerializer.Serialize(payload));
        var sigB64 = Sign($"{headerB64}.{payloadB64}");
        return $"{headerB64}.{payloadB64}.{sigB64}";
    }

    public TokenPayload? VerifyToken(string token)
    {
        var parts = token.Split('.');
        if (parts.Length != 3) return null;
        var expected = Sign($"{parts[0]}.{parts[1]}");
        if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(expected), Encoding.ASCII.GetBytes(parts[2])))
            return null;
        try
        {
            var json = Encoding.UTF8.GetString(FromBase64Url(parts[1]));
            var payload = JsonSerializer.Deserialize<TokenPayload>(json);
            if (payload == null || payload.Exp < DateTimeOffset.UtcNow.ToUnixTimeSeconds()) return null;
            return payload;
        }
        catch
        {
            return null;
        }
    }

    private string Sign(string input)
    {
        using var hmac = new HMACSHA256(_key);
        return ToBase64Url(hmac.ComputeHash(Encoding.UTF8.GetBytes(input)));
    }

    private static string Base64Url(string text) => ToBase64Url(Encoding.UTF8.GetBytes(text));

    private static string ToBase64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static byte[] FromBase64Url(string s)
    {
        var p = s.Replace('-', '+').Replace('_', '/');
        p = (p.Length % 4) switch { 2 => p + "==", 3 => p + "=", _ => p };
        return Convert.FromBase64String(p);
    }

    public sealed record TokenPayload(int UserId, string Email, string DisplayName, bool IsOrgAdmin, long Exp);
}

public sealed class BearerAuthHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    System.Text.Encodings.Web.UrlEncoder encoder,
    TokenService tokens,
    IApiKeyValidator? apiKeyValidator = null)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var apiKeyHeader = Request.Headers["X-Api-Key"].ToString().Trim();
        var auth = Request.Headers.Authorization.ToString();

        string? rawApiKey = !string.IsNullOrEmpty(apiKeyHeader) ? apiKeyHeader : null;
        if (rawApiKey == null && auth.StartsWith("Bearer llk_", StringComparison.OrdinalIgnoreCase))
            rawApiKey = auth["Bearer ".Length..].Trim();

        if (rawApiKey != null && apiKeyValidator != null)
        {
            var ident = await apiKeyValidator.ValidateAsync(rawApiKey, Context.RequestAborted);
            if (ident == null)
                return AuthenticateResult.Fail("Invalid or revoked API key.");

            var apiClaims = new[]
            {
                new Claim(ClaimTypes.NameIdentifier, ident.UserId.ToString()),
                new Claim(ClaimTypes.Email, ident.Email),
                new Claim(ClaimTypes.Name, ident.DisplayName),
                new Claim("org_admin", ident.IsOrgAdmin ? "1" : "0"),
                new Claim("read_only", ident.ReadOnly ? "true" : "false")
            };
            var apiPrincipal = new ClaimsPrincipal(new ClaimsIdentity(apiClaims, Scheme.Name));
            return AuthenticateResult.Success(new AuthenticationTicket(apiPrincipal, Scheme.Name));
        }

        if (!auth.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            return AuthenticateResult.NoResult();

        var raw = auth["Bearer ".Length..].Trim();
        var payload = tokens.VerifyToken(raw);
        if (payload == null)
            return AuthenticateResult.Fail("Invalid or expired bearer token.");

        var claims = new[]
        {
            new Claim(ClaimTypes.NameIdentifier, payload.UserId.ToString()),
            new Claim(ClaimTypes.Email, payload.Email),
            new Claim(ClaimTypes.Name, payload.DisplayName),
            new Claim("org_admin", payload.IsOrgAdmin ? "1" : "0")
        };
        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, Scheme.Name));
        return AuthenticateResult.Success(new AuthenticationTicket(principal, Scheme.Name));
    }
}

public static class HttpContextCallerExtensions
{
    public static int RequireUserId(this HttpContext ctx)
    {
        var raw = ctx.User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!int.TryParse(raw, out var uid) || uid <= 0)
            throw new AuthenticationDomainException("Authentication is required.");
        return uid;
    }

    public static IApplicationBuilder UseDomainErrorHandling(this IApplicationBuilder app)
    {
        app.Use(async (ctx, next) =>
        {
            try
            {
                await next();
            }
            catch (DomainException ex)
            {
                ctx.Response.StatusCode = ex.StatusCode;
                await ctx.Response.WriteAsJsonAsync(new { error = ex.Message, status = ex.StatusCode });
            }
        });
        return app;
    }
}
