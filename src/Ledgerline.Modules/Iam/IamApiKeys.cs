using System.Security.Cryptography;
using System.Text;
using Ledgerline.Core.Persistence;
using Ledgerline.Core.Primitives;
using Ledgerline.Core.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Ledgerline.Modules.Iam;

public sealed class IamApiKey : IHasSystemId
{
    public int Id { get; set; }
    public Guid SystemId { get; set; }
    public int UserId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string KeyPrefix { get; set; } = string.Empty;
    public string KeyHash { get; set; } = string.Empty;
    public bool ReadOnly { get; set; }
    public bool Revoked { get; set; }
    public DateTime? ExpiresAt { get; set; }
    public DateTime? LastUsedAt { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public IamUser User { get; set; } = null!;
}

internal static class IamApiKeyDbExtensions
{
    extension(ManagementDbContext db)
    {
        internal DbSet<IamApiKey> ApiKeys => db.Set<IamApiKey>();
    }
}

public sealed class IamApiKeyDbConfig : IManagementModelConfigurer
{
    public void Configure(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<IamApiKey>(b =>
        {
            b.ToTable("iam_api_key");
            b.HasKey(x => x.Id);
            b.Property(x => x.Name).HasMaxLength(120).IsRequired();
            b.Property(x => x.KeyPrefix).HasMaxLength(20).IsRequired();
            b.Property(x => x.KeyHash).HasMaxLength(128).IsRequired();
            b.HasIndex(x => x.KeyHash).IsUnique();
            b.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });
    }
}

public sealed record CreateApiKeyRequest(string Name, bool ReadOnly = false, int? ExpiresInDays = null);
public sealed record ApiKeySummary(int Id, string Name, string KeyPrefix, bool ReadOnly, bool Revoked, DateTime? ExpiresAt, DateTime? LastUsedAt, DateTime CreatedAt);
public sealed record CreatedApiKeyResult(int Id, string Name, string KeyPrefix, string PlaintextKey, bool ReadOnly, DateTime? ExpiresAt, DateTime CreatedAt);

public sealed class IamApiKeyService(IBookContextFactory factory) : IApiKeyValidator
{
    private static string HashKey(string rawKey) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(rawKey))).ToLowerInvariant();

    public async Task<IReadOnlyList<ApiKeySummary>> ListAsync(int userId, CancellationToken ct = default)
    {
        await using var db = factory.CreateManagementDb();
        return await db.ApiKeys.AsNoTracking()
            .Where(k => k.UserId == userId)
            .OrderByDescending(k => k.Id)
            .Select(k => new ApiKeySummary(k.Id, k.Name, k.KeyPrefix, k.ReadOnly, k.Revoked, k.ExpiresAt, k.LastUsedAt, k.CreatedAt))
            .ToListAsync(ct);
    }

    public async Task<CreatedApiKeyResult> CreateAsync(int userId, CreateApiKeyRequest req, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(req.Name))
            throw new ValidationDomainException("API key name is required.");

        var rawKey = "llk_" + Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();
        var prefix = rawKey[..12];
        var hash = HashKey(rawKey);
        DateTime? expires = req.ExpiresInDays is > 0 ? DateTime.UtcNow.AddDays(req.ExpiresInDays.Value) : null;

        await using var db = factory.CreateManagementDb();
        var entity = new IamApiKey
        {
            UserId = userId,
            Name = req.Name.Trim(),
            KeyPrefix = prefix,
            KeyHash = hash,
            ReadOnly = req.ReadOnly,
            ExpiresAt = expires
        };
        db.ApiKeys.Add(entity);
        await db.SaveChangesAsync(ct);

        return new CreatedApiKeyResult(entity.Id, entity.Name, entity.KeyPrefix, rawKey, entity.ReadOnly, entity.ExpiresAt, entity.CreatedAt);
    }

    public async Task RevokeAsync(int userId, int keyId, CancellationToken ct = default)
    {
        await using var db = factory.CreateManagementDb();
        var key = await db.ApiKeys.FirstOrDefaultAsync(k => k.Id == keyId && k.UserId == userId, ct)
            ?? throw new NotFoundDomainException($"API key #{keyId} not found.");
        key.Revoked = true;
        await db.SaveChangesAsync(ct);
    }

    public async Task<ApiKeyIdentity?> ValidateAsync(string rawKey, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(rawKey) || !rawKey.StartsWith("llk_", StringComparison.Ordinal))
            return null;

        var hash = HashKey(rawKey);
        await using var db = factory.CreateManagementDb();
        var key = await db.ApiKeys.Include(k => k.User)
            .FirstOrDefaultAsync(k => k.KeyHash == hash, ct);
        if (key == null || key.Revoked || !key.User.Active)
            return null;
        if (key.ExpiresAt.HasValue && key.ExpiresAt.Value < DateTime.UtcNow)
            return null;

        key.LastUsedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        return new ApiKeyIdentity(key.UserId, key.User.Email, key.User.DisplayName, key.User.IsOrgAdmin, key.ReadOnly);
    }
}

public static class IamApiKeyEndpoints
{
    public static IEndpointRouteBuilder MapIamApiKeyEndpoints(this IEndpointRouteBuilder api)
    {
        var grp = api.MapGroup("/auth/api-keys").RequireAuthorization().WithTags("IAM API Keys");
        grp.MapGet("", async (HttpContext ctx, IamApiKeyService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListAsync(ctx.RequireUserId(), ct)));
        grp.MapPost("", async (CreateApiKeyRequest req, HttpContext ctx, IamApiKeyService svc, CancellationToken ct) =>
            Results.Created("/api/v1/auth/api-keys", await svc.CreateAsync(ctx.RequireUserId(), req, ct)));
        grp.MapDelete("/{id:int}", async (int id, HttpContext ctx, IamApiKeyService svc, CancellationToken ct) =>
        {
            await svc.RevokeAsync(ctx.RequireUserId(), id, ct);
            return Results.NoContent();
        });
        return api;
    }
}
