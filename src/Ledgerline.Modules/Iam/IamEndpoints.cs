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
public sealed record SetLanguageApiRequest(string Language);
public sealed record SetLastBookApiRequest(int BookId);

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

        auth.MapPost("/change-password", async (HttpContext ctx, ChangePasswordRequest req, IamService iam, CancellationToken ct) =>
        {
            await iam.ChangePasswordAsync(ctx.RequireUserId(), req, ct);
            return Results.NoContent();
        }).RequireAuthorization();

        auth.MapPut("/preferences/language", async (HttpContext ctx, SetLanguageApiRequest req, IamService iam, CancellationToken ct) =>
        {
            await iam.SetLanguageAsync(ctx.RequireUserId(), req.Language, ct);
            return Results.NoContent();
        }).RequireAuthorization();

        auth.MapPut("/preferences/last-book", async (HttpContext ctx, SetLastBookApiRequest req, IamService iam, CancellationToken ct) =>
        {
            await iam.SetLastBookAsync(ctx.RequireUserId(), req.BookId, ct);
            return Results.NoContent();
        }).RequireAuthorization();

        auth.MapGet("/audits", async (HttpContext ctx, int? limit, IamService iam, CancellationToken ct) =>
        {
            var caller = await iam.ResolveCallerAsync(ctx.RequireUserId(), null, ct);
            if (!caller.IsOrgAdmin)
                throw new PermissionDeniedDomainException("Only organization administrators can view auth audits.");
            return Results.Ok(await iam.ListAuthAuditsAsync(limit ?? 100, ct));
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

        api.MapGet("/users", async (HttpContext ctx, IamService iam, CancellationToken ct) =>
        {
            var caller = await iam.ResolveCallerAsync(ctx.RequireUserId(), null, ct);
            return Results.Ok(await iam.ListUsersAsync(caller, ct));
        }).WithTags("Management").RequireAuthorization();

        api.MapPost("/users", async (HttpContext ctx, CreateUserRequest req, IamService iam, CancellationToken ct) =>
        {
            var caller = await iam.ResolveCallerAsync(ctx.RequireUserId(), null, ct);
            return Results.Created("/api/v1/users", await iam.CreateUserAsync(caller, req, ct));
        }).WithTags("Management").RequireAuthorization();

        api.MapPut("/users/{id:int}", async (HttpContext ctx, int id, UpdateUserRequest req, IamService iam, CancellationToken ct) =>
        {
            var caller = await iam.ResolveCallerAsync(ctx.RequireUserId(), null, ct);
            return Results.Ok(await iam.UpdateUserAsync(caller, id, req, ct));
        }).WithTags("Management").RequireAuthorization();

        api.MapGet("/roles", async (IamService iam, CancellationToken ct) =>
            Results.Ok(await iam.ListRolesAsync(ct))).WithTags("Management").RequireAuthorization();

        api.MapGet("/memberships", async (HttpContext ctx, int? bookId, IamService iam, CancellationToken ct) =>
        {
            var caller = await iam.ResolveCallerAsync(ctx.RequireUserId(), null, ct);
            return Results.Ok(await iam.ListMembershipsAsync(caller, bookId, ct));
        }).WithTags("Management").RequireAuthorization();

        api.MapPost("/memberships", async (HttpContext ctx, GrantMembershipApiRequest req, IamService iam, CancellationToken ct) =>
        {
            var caller = await iam.ResolveCallerAsync(ctx.RequireUserId(), null, ct);
            await iam.GrantMembershipAsync(caller, req.UserId, req.BookId, req.RoleCode, ct);
            return Results.NoContent();
        }).WithTags("Management").RequireAuthorization();

        api.MapDelete("/memberships/{id:int}", async (HttpContext ctx, int id, IamService iam, CancellationToken ct) =>
        {
            var caller = await iam.ResolveCallerAsync(ctx.RequireUserId(), null, ct);
            await iam.RevokeMembershipAsync(caller, id, ct);
            return Results.NoContent();
        }).WithTags("Management").RequireAuthorization();

        return api;
    }
}
