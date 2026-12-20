using Ledgerline.Core.Primitives;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Ledgerline.Modules.Iam;

public sealed record BootstrapApiRequest(
    string Email,
    string DisplayName,
    string Password,
    string BookSlug,
    string BookName,
    string BaseCurrency);

public sealed record SignInApiRequest(string Email, string Password);

public sealed record SignInApiResponse(string AccessToken, SignedInUser User);

public sealed record GrantMembershipApiRequest(int UserId, int BookId, string RoleCode);

public static class IamEndpoints
{
    public static RouteGroupBuilder MapIamEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/health", () => Results.Ok(new { status = "ok", architecture = "modular-monolith" }))
            .WithTags("System");

        var auth = api.MapGroup("/auth").WithTags("Auth");
        auth.MapGet("/status", async (IamService iam, CancellationToken ct) =>
            Results.Ok(new { initialized = await iam.IsBootstrappedAsync(ct) }));

        auth.MapPost("/bootstrap", async (BootstrapApiRequest req, IamService iam, TokenService tokens, CancellationToken ct) =>
        {
            var user = await iam.BootstrapAsync(req.Email, req.DisplayName, req.Password, req.BookSlug, req.BookName, req.BaseCurrency, ct);
            return Results.Created("/api/v1/auth/me", new SignInApiResponse(tokens.IssueToken(user), user));
        });

        auth.MapPost("/sign-in", async (SignInApiRequest req, IamService iam, TokenService tokens, CancellationToken ct) =>
        {
            var user = await iam.SignInAsync(req.Email, req.Password, ct);
            return Results.Ok(new SignInApiResponse(tokens.IssueToken(user), user));
        });

        auth.MapGet("/me", async (HttpContext ctx, IamService iam, CancellationToken ct) =>
        {
            var user = await iam.GetSignedInUserAsync(ctx.RequireUserId(), ct)
                ?? throw new AuthenticationDomainException("User not found.");
            return Results.Ok(user);
        }).RequireAuthorization();

        var books = api.MapGroup("/books").WithTags("Management").RequireAuthorization();
        books.MapGet("/", async (HttpContext ctx, IamService iam, CancellationToken ct) =>
        {
            var user = await iam.GetSignedInUserAsync(ctx.RequireUserId(), ct)
                ?? throw new AuthenticationDomainException("User not found.");
            return Results.Ok(user.Books);
        });

        books.MapPost("/", async (HttpContext ctx, CreateBookRequest req, IamService iam, CancellationToken ct) =>
        {
            var caller = await iam.ResolveCallerAsync(ctx.RequireUserId(), null, ct);
            var created = await iam.CreateBookAsync(caller, req, ct);
            return Results.Created($"/api/v1/books/{created.Slug}", created);
        });

        api.MapPost("/users", async (HttpContext ctx, CreateUserRequest req, IamService iam, CancellationToken ct) =>
        {
            var caller = await iam.ResolveCallerAsync(ctx.RequireUserId(), null, ct);
            return Results.Created("/api/v1/users", await iam.CreateUserAsync(caller, req, ct));
        }).WithTags("Management").RequireAuthorization();

        api.MapPost("/memberships", async (HttpContext ctx, GrantMembershipApiRequest req, IamService iam, CancellationToken ct) =>
        {
            var caller = await iam.ResolveCallerAsync(ctx.RequireUserId(), null, ct);
            await iam.GrantMembershipAsync(caller, req.UserId, req.BookId, req.RoleCode, ct);
            return Results.NoContent();
        }).WithTags("Management").RequireAuthorization();

        return api;
    }
}
