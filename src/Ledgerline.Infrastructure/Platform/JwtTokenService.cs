using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Ledgerline.Domain.Abstractions;
using Ledgerline.Domain.Platform;
using Microsoft.Extensions.Options;

namespace Ledgerline.Infrastructure.Platform;

/// RFC 7519 compliant HMAC-SHA256 JWT issuer/validator + cryptographic opaque refresh token generator.
public sealed class JwtTokenService : IJwtTokenService
{
    readonly JwtOptions _options;
    readonly byte[] _keyBytes;

    static readonly string EncodedHeader = Base64UrlEncode(Encoding.UTF8.GetBytes("""{"alg":"HS256","typ":"JWT"}"""));

    public JwtTokenService(IOptions<JwtOptions> options)
    {
        _options = options.Value;
        var key = string.IsNullOrWhiteSpace(_options.SigningKey)
            ? throw new InvalidOperationException(L.T("Jwt:SigningKey is not configured"))
            : _options.SigningKey;
        _keyBytes = Encoding.UTF8.GetBytes(key);
        if (_keyBytes.Length < 32)
            throw new InvalidOperationException(L.T("Jwt:SigningKey must be at least 32 bytes long"));
    }

    public TimeSpan RefreshTokenLifetime => TimeSpan.FromDays(Math.Max(1, _options.RefreshTokenDays));

    public IssuedAccessToken IssueAccessToken(UserAccount user, int orgId)
    {
        var now = DateTimeOffset.UtcNow;
        var exp = now.AddMinutes(Math.Clamp(_options.AccessTokenMinutes, 5, 1440));
        var jti = Guid.NewGuid().ToString("N");

        var payload = new JwtPayloadModel(
            Sub: user.Id.ToString(),
            UniqueName: user.Username,
            Name: user.DisplayName,
            Email: user.Email,
            Sa: user.IsSuperAdmin,
            Ver: user.TokenVersion,
            Org: orgId,
            Jti: jti,
            Iss: _options.Issuer,
            Aud: _options.Audience,
            Iat: now.ToUnixTimeSeconds(),
            Nbf: now.ToUnixTimeSeconds(),
            Exp: exp.ToUnixTimeSeconds());

        var payloadBytes = JsonSerializer.SerializeToUtf8Bytes(payload, JsonOpts);
        var encodedPayload = Base64UrlEncode(payloadBytes);
        var signingInput = $"{EncodedHeader}.{encodedPayload}";
        var sig = ComputeHmac(signingInput);
        var token = $"{signingInput}.{Base64UrlEncode(sig)}";

        return new IssuedAccessToken(token, jti, exp.UtcDateTime);
    }

    public ValidatedAccessToken? ValidateAccessToken(string token)
    {
        if (string.IsNullOrWhiteSpace(token)) return null;
        var parts = token.Split('.');
        if (parts.Length != 3) return null;

        try
        {
            // 1. Validate header algorithm strictly
            var headerJson = Base64UrlDecode(parts[0]);
            using var headerDoc = JsonDocument.Parse(headerJson);
            if (!headerDoc.RootElement.TryGetProperty("alg", out var algProp) ||
                !string.Equals(algProp.GetString(), "HS256", StringComparison.Ordinal))
                return null;

            // 2. Verify HMAC-SHA256 signature in constant time
            var providedSig = Base64UrlDecode(parts[2]);
            var expectedSig = ComputeHmac($"{parts[0]}.{parts[1]}");
            if (providedSig.Length != expectedSig.Length ||
                !CryptographicOperations.FixedTimeEquals(providedSig, expectedSig))
                return null;

            // 3. Validate claims
            var payload = JsonSerializer.Deserialize<JwtPayloadModel>(Base64UrlDecode(parts[1]), JsonOpts);
            if (payload == null) return null;
            if (!string.Equals(payload.Iss, _options.Issuer, StringComparison.Ordinal)) return null;
            if (!string.Equals(payload.Aud, _options.Audience, StringComparison.Ordinal)) return null;

            var nowUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            const long clockSkewSec = 30;
            if (payload.Exp + clockSkewSec < nowUnix) return null;
            if (payload.Nbf - clockSkewSec > nowUnix) return null;
            if (!int.TryParse(payload.Sub, out var userId) || userId <= 0) return null;
            if (payload.Org <= 0) return null;

            return new ValidatedAccessToken(
                userId,
                payload.UniqueName ?? "",
                payload.Name ?? "",
                payload.Email ?? "",
                payload.Sa,
                payload.Ver,
                payload.Jti ?? "",
                DateTimeOffset.FromUnixTimeSeconds(payload.Exp).UtcDateTime,
                payload.Org);
        }
        catch
        {
            return null;
        }
    }

    public string GenerateRefreshToken() =>
        $"rt_{Base64UrlEncode(RandomNumberGenerator.GetBytes(32))}";

    public string HashToken(string rawToken)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(rawToken));
        return Convert.ToHexString(hash);
    }

    byte[] ComputeHmac(string input)
    {
        using var hmac = new HMACSHA256(_keyBytes);
        return hmac.ComputeHash(Encoding.UTF8.GetBytes(input));
    }

    static string Base64UrlEncode(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    static byte[] Base64UrlDecode(string input)
    {
        var s = input.Replace('-', '+').Replace('_', '/');
        switch (s.Length % 4)
        {
            case 2: s += "=="; break;
            case 3: s += "="; break;
            case 0: break;
            default: throw new FormatException("Invalid base64url length");
        }
        return Convert.FromBase64String(s);
    }

    static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        PropertyNameCaseInsensitive = true
    };

    sealed record JwtPayloadModel(
        string Sub,
        string UniqueName,
        string Name,
        string Email,
        bool Sa,
        int Ver,
        int Org,
        string Jti,
        string Iss,
        string Aud,
        long Iat,
        long Nbf,
        long Exp);
}
