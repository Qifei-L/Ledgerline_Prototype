using System.Security.Claims;
using Ledgerline.Application.Platform;
using Ledgerline.Domain.Platform;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Ledgerline.Api;

/// HTTP helpers for authenticated user extraction, book header resolution, and unified domain error status mapping.
public static class PlatformHttp
{
    public static int RequireUserId(HttpContext http)
    {
        if (http.User.Identity?.IsAuthenticated != true)
            throw new UnauthorizedDomainException(L.T("Sign in first and send Authorization: Bearer <token> in the request header"));

        var raw = http.User.FindFirstValue("sub") ?? http.User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!int.TryParse(raw, out var id) || id <= 0)
            throw new UnauthorizedDomainException(L.T("The access token has no valid user identifier"));

        return id;
    }

    /// The organization this request belongs to (the one signed in to, carried in the token).
    public static int RequireOrgId(HttpContext http)
    {
        RequireUserId(http);
        var raw = http.User.FindFirstValue("org");
        if (!int.TryParse(raw, out var id) || id <= 0)
            throw new UnauthorizedDomainException(L.T("The request has no organization: sign in again; with a personal token, put the organization code in the X-Org request header"));
        return id;
    }

    public static int? ReadBookId(HttpContext http)
    {
        if (http.Request.Headers.TryGetValue("X-Book-Id", out var hv) && int.TryParse(hv.ToString(), out var hid) && hid > 0)
            return hid;
        if (http.Request.Query.TryGetValue("bookId", out var qv) && int.TryParse(qv.ToString(), out var qid) && qid > 0)
            return qid;
        return null;
    }

    public static string? ReadBookCode(HttpContext http)
    {
        if (http.Request.Headers.TryGetValue("X-Book-Code", out var hv) && !string.IsNullOrWhiteSpace(hv.ToString()))
            return hv.ToString().Trim();
        if (http.Request.Query.TryGetValue("book", out var qv) && !string.IsNullOrWhiteSpace(qv.ToString()))
            return qv.ToString().Trim();
        return null;
    }

    /// The caller of this request: the user in the token + the book (/books/{bookId} in the path first, then the request header / query string, and the default book if none is given) + the source IP.
    public static Caller CallerOf(HttpContext http)
    {
        var userId = RequireUserId(http);
        var exec = http.RequestServices.GetRequiredService<BookCommandExecutor>();
        var bookId = RouteBookId(http) is int rid
            ? exec.ResolveBookId(rid, null)
            : exec.ResolveBookId(ReadBookId(http), ReadBookCode(http));
        return new Caller(userId, bookId, Ledgerline.Domain.GeneralLedger.ActorChannel.Api, ClientIp(http));
    }

    static int? RouteBookId(HttpContext http) =>
        http.Request.RouteValues.TryGetValue("bookId", out var v) && int.TryParse(v?.ToString(), out var id) ? id : null;

    public static string? ClientIp(HttpContext http)
    {
        if (http.Request.Headers.TryGetValue("X-Forwarded-For", out var fwd) && !string.IsNullOrWhiteSpace(fwd.ToString()))
            return fwd.ToString().Split(',')[0].Trim();
        return http.Connection.RemoteIpAddress?.ToString();
    }

    public static IResult Run(Func<object?> action, int successStatus = StatusCodes.Status200OK)
    {
        try
        {
            var data = action();
            return successStatus switch
            {
                StatusCodes.Status201Created => Results.Json(data, statusCode: StatusCodes.Status201Created),
                StatusCodes.Status204NoContent => Results.NoContent(),
                _ => Results.Ok(data)
            };
        }
        catch (UnauthorizedDomainException e)
        {
            return Results.Json(new { error = e.Message, code = e.ErrorCode }, statusCode: StatusCodes.Status401Unauthorized);
        }
        catch (ForbiddenDomainException e)
        {
            return Results.Json(new { error = e.Message, code = e.ErrorCode, requiredPermission = e.RequiredPermission }, statusCode: StatusCodes.Status403Forbidden);
        }
        catch (ApprovalRequiredDomainException e)
        {
            return Results.Json(new { error = e.Message, code = e.ErrorCode, docNo = e.DocNo, pendingApprover = e.PendingApprover, step = e.Step }, statusCode: StatusCodes.Status409Conflict);
        }
        catch (PeriodClosedDomainException e)
        {
            return Results.Json(new { error = e.Message, code = e.ErrorCode, closedPeriod = e.ClosedPeriod }, statusCode: StatusCodes.Status400BadRequest);
        }
        catch (UnbalancedEntryDomainException e)
        {
            return Results.Json(new { error = e.Message, code = e.ErrorCode, totalDebit = e.TotalDebit, totalCredit = e.TotalCredit }, statusCode: StatusCodes.Status400BadRequest);
        }
        catch (NotFoundDomainException e)
        {
            return Results.Json(new { error = e.Message, code = e.ErrorCode }, statusCode: StatusCodes.Status404NotFound);
        }
        catch (ConflictDomainException e)
        {
            return Results.Json(new { error = e.Message, code = e.ErrorCode }, statusCode: StatusCodes.Status409Conflict);
        }
        catch (ValidationDomainException e)
        {
            return Results.Json(new { error = e.Message, code = e.ErrorCode }, statusCode: StatusCodes.Status400BadRequest);
        }
        catch (DomainException e)
        {
            return Results.Json(new { error = e.Message, code = e.ErrorCode }, statusCode: StatusCodes.Status400BadRequest);
        }
        catch (ArgumentException e)
        {
            return Results.BadRequest(new { error = e.Message, code = "bad_request" });
        }
        catch (FormatException e)
        {
            return Results.BadRequest(new { error = e.Message, code = "bad_request" });
        }
    }
}
