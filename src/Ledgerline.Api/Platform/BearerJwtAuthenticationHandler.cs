using System.Security.Claims;
using System.Text.Encodings.Web;
using Ledgerline.Application.Platform;
using Ledgerline.Domain.Abstractions;
using Ledgerline.Domain.Platform;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Ledgerline.Domain.Abstractions.ManagementStore;

namespace Ledgerline.Api.Platform;

public static class LedgerlineAuthSchemes
{
    public const string Bearer = "Bearer";
}

/// Standard ASP.NET Core AuthenticationHandler validating Bearer JWTs and Personal API Tokens (ll_pat_*).
public sealed class BearerJwtAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    IJwtTokenService jwt,
    IUserStore users,
    OrgAndTokenService orgTokens,
    AccessControlService access)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    /// 组织声明的名字：登录令牌里带着登录时进的组织。
    public const string OrgClaim = "org";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var header = Request.Headers.Authorization.ToString();
        if (string.IsNullOrWhiteSpace(header) || !header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            return Task.FromResult(AuthenticateResult.NoResult());

        var rawToken = header["Bearer ".Length..].Trim();

        // Support Personal API Tokens (Authorization: Bearer ll_pat_...)
        if (rawToken.StartsWith(OrgAndTokenService.ApiTokenPrefix, StringComparison.Ordinal))
        {
            var patResult = orgTokens.ValidateToken(rawToken);
            var patUser = patResult?.User;
            if (patUser == null || !patUser.IsActive)
                return Task.FromResult(AuthenticateResult.Fail(L.T("Invalid or revoked Personal API Token")));

            var patClaims = new List<Claim>
            {
                new(ClaimTypes.NameIdentifier, patUser.Id.ToString()),
                new("sub", patUser.Id.ToString()),
                new(ClaimTypes.Name, patUser.Username),
                new("display_name", patUser.DisplayName),
                new(ClaimTypes.Email, patUser.Email),
                new("auth_method", "pat"),
                new("ver", patUser.TokenVersion.ToString()),
                new("sa", patUser.IsSuperAdmin ? "true" : "false")
            };
            if (patUser.IsSuperAdmin) patClaims.Add(new Claim(ClaimTypes.Role, "superadmin"));
            // 个人令牌不带组织：请求头 X-Org 写了组织代码就用它，没写时用户只在一个组织里就是那个；定不下来就不带，要组织的接口会拒绝。
            try
            {
                var patOrg = access.ResolveLoginOrg(patUser, Request.Headers["X-Org"].ToString());
                patClaims.Add(new Claim(OrgClaim, patOrg.Id.ToString()));
            }
            catch (UnauthorizedDomainException) { }
            var patTicket = new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity(patClaims, LedgerlineAuthSchemes.Bearer)), LedgerlineAuthSchemes.Bearer);
            return Task.FromResult(AuthenticateResult.Success(patTicket));
        }

        var validated = jwt.ValidateAccessToken(rawToken);
        if (validated == null)
            return Task.FromResult(AuthenticateResult.Fail(L.T("Invalid or expired access token")));

        var user = users.FindById(validated.UserId);
        if (user == null || !user.IsActive)
            return Task.FromResult(AuthenticateResult.Fail(L.T("User does not exist or is disabled")));

        if (user.TokenVersion != validated.TokenVersion)
            return Task.FromResult(AuthenticateResult.Fail(L.T("The session has expired; sign in again")));

        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new("sub", user.Id.ToString()),
            new(ClaimTypes.Name, user.Username),
            new("display_name", user.DisplayName),
            new(ClaimTypes.Email, user.Email),
            new("jti", validated.TokenId),
            new("ver", user.TokenVersion.ToString()),
            new("sa", user.IsSuperAdmin ? "true" : "false"),
            new(OrgClaim, validated.OrgId.ToString())
        };
        if (user.IsSuperAdmin)
            claims.Add(new Claim(ClaimTypes.Role, "superadmin"));

        var identity = new ClaimsIdentity(claims, LedgerlineAuthSchemes.Bearer);
        var principal = new ClaimsPrincipal(identity);
        var ticket = new AuthenticationTicket(principal, LedgerlineAuthSchemes.Bearer);
        return Task.FromResult(AuthenticateResult.Success(ticket));
    }
}
