using System.Text.Json;
using Ledgerline.Application.Platform;
using Ledgerline.Domain.Platform;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace Ledgerline.Api.Endpoints;

public sealed record PublishDomainEventReq(
    string EventType,
    int? BookId = null,
    string? EntityType = null,
    string? EntityId = null,
    string? PayloadJson = null);

/// Minimal APIs for Organizations, Personal API Tokens, Sync Devices, Domain Event Bus, and Background Jobs.
public static class PlatformExtApi
{
    public static void MapPlatformExtApi(this WebApplication app)
    {
        // ============================================================
        // 1. Organizations (/api/orgs)
        // ============================================================
        var orgs = app.MapGroup("/api/orgs");

        orgs.MapGet("", (HttpContext http, OrgAndTokenService svc) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return svc.ListOrganizations(uid);
            }));

        orgs.MapPost("", (HttpContext http, OrgAndTokenService svc, CreateOrgReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return svc.CreateOrganization(uid, req, PlatformHttp.ClientIp(http));
            }, StatusCodes.Status201Created));

        orgs.MapPut("/{id:int}", (HttpContext http, OrgAndTokenService svc, int id, UpdateOrgReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return svc.UpdateOrganization(uid, id, req, PlatformHttp.ClientIp(http));
            }));

        orgs.MapPost("/{id:int}/books/{bookId:int}", (HttpContext http, OrgAndTokenService svc, int id, int bookId) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return svc.AttachBook(uid, id, bookId, PlatformHttp.ClientIp(http));
            }));

        orgs.MapDelete("/{id:int}/books/{bookId:int}", (HttpContext http, OrgAndTokenService svc, int id, int bookId) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return svc.DetachBook(uid, id, bookId, PlatformHttp.ClientIp(http));
            }));

        orgs.MapGet("/{id:int}/members", (HttpContext http, OrgAndTokenService svc, int id) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return svc.ListMembers(uid, id);
            }));

        orgs.MapPut("/{id:int}/members", (HttpContext http, OrgAndTokenService svc, int id, UpsertOrgMemberReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return svc.UpsertMember(uid, id, req, PlatformHttp.ClientIp(http));
            }));

        orgs.MapDelete("/{id:int}/members/{userId:int}", (HttpContext http, OrgAndTokenService svc, int id, int userId) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                svc.RemoveMember(uid, id, userId, PlatformHttp.ClientIp(http));
                return new { ok = true };
            }));

        // ============================================================
        // 2. Personal API Tokens (/api/tokens)
        // ============================================================
        var tokens = app.MapGroup("/api/tokens");

        tokens.MapGet("", (HttpContext http, OrgAndTokenService svc) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return svc.ListTokens(uid);
            }));

        tokens.MapPost("", (HttpContext http, OrgAndTokenService svc, CreateApiTokenReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return svc.CreateToken(uid, req, PlatformHttp.ClientIp(http));
            }, StatusCodes.Status201Created));

        tokens.MapDelete("/{id:int}", (HttpContext http, OrgAndTokenService svc, int id) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                svc.RevokeToken(uid, id, PlatformHttp.ClientIp(http));
                return new { ok = true, revokedId = id };
            }));

        // ============================================================
        // 3. Sync Devices (/api/devices)
        // ============================================================
        var devices = app.MapGroup("/api/devices");

        devices.MapGet("", (HttpContext http, OrgAndTokenService svc) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return svc.ListDevices(uid);
            }));

        devices.MapPost("", (HttpContext http, OrgAndTokenService svc, SyncDeviceReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return svc.RegisterOrHeartbeat(uid, req, PlatformHttp.ClientIp(http));
            }));

        devices.MapDelete("/{id:int}", (HttpContext http, OrgAndTokenService svc, int id) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                svc.RevokeDevice(uid, id, PlatformHttp.ClientIp(http));
                return new { ok = true, revokedId = id };
            }));

        // ============================================================
        // 4. Domain Event Bus (/api/events)
        // ============================================================
        var events = app.MapGroup("/api/events");

        events.MapGet("", (HttpContext http, IDomainEventBus eventBus, AccessControlService access, int? bookId, string? prefix, string? eventTypePrefix, int? limit) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequireActiveUser(uid);
                var targetBookId = bookId ?? PlatformHttp.ReadBookId(http);
                if (targetBookId is int bid)
                    access.RequirePermission(uid, bid, Permissions.BooksRead);
                return eventBus.QueryRecent(targetBookId, eventTypePrefix ?? prefix, limit ?? 100);
            }));

        events.MapPost("", (HttpContext http, IDomainEventBus eventBus, AccessControlService access, PublishDomainEventReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequireActiveUser(uid);

                var eventType = AccessControlService.NormalizeRequired(req.EventType, "事件类型（EventType）");
                var targetBookId = req.BookId ?? PlatformHttp.ReadBookId(http);
                if (targetBookId is int bid)
                    access.RequirePermission(uid, bid, Permissions.BooksRead);

                var payloadJson = string.IsNullOrWhiteSpace(req.PayloadJson) ? "{}" : req.PayloadJson.Trim();
                try
                {
                    using var _ = JsonDocument.Parse(payloadJson);
                }
                catch (JsonException ex)
                {
                    throw new ArgumentException($"PayloadJson 不是合法的 JSON：{ex.Message}");
                }

                return eventBus.Publish(new DomainEvent
                {
                    EventType = eventType,
                    BookId = targetBookId,
                    EntityType = req.EntityType?.Trim() ?? "",
                    EntityId = req.EntityId?.Trim() ?? "",
                    PayloadJson = payloadJson,
                    ActorUserId = uid,
                    OccurredAtUtc = DateTime.UtcNow
                });
            }, StatusCodes.Status201Created));

        // ============================================================
        // 5. Background Jobs (/api/jobs)
        // ============================================================
        var jobs = app.MapGroup("/api/jobs");

        jobs.MapGet("", (HttpContext http, JobSchedulerService svc, int? bookId, string? status, int? limit) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                JobStatus? parsedStatus = null;
                if (!string.IsNullOrWhiteSpace(status))
                {
                    if (!Enum.TryParse<JobStatus>(status.Trim(), ignoreCase: true, out var st))
                        throw new ArgumentException($"无效的任务状态：{status}（可选：Queued / Running / Succeeded / Failed / DeadLetter / Cancelled）");
                    parsedStatus = st;
                }
                return svc.ListJobs(uid, bookId, parsedStatus, limit ?? 100);
            }));

        jobs.MapPost("", (HttpContext http, JobSchedulerService svc, EnqueueJobReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return svc.Enqueue(uid, req, PlatformHttp.ClientIp(http));
            }, StatusCodes.Status201Created));

        jobs.MapPost("/{id:long}/run", (HttpContext http, JobSchedulerService svc, long id) =>
            RunAsync(async () =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                svc.EnsureCanRunJob(uid, id);
                return await svc.ExecuteJobNow(id, http.RequestAborted);
            }));

        jobs.MapPost("/{id:long}/retry", (HttpContext http, JobSchedulerService svc, long id) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return svc.RetryJob(uid, id, PlatformHttp.ClientIp(http));
            }));

        jobs.MapPost("/{id:long}/cancel", (HttpContext http, JobSchedulerService svc, long id) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return svc.CancelJob(uid, id, PlatformHttp.ClientIp(http));
            }));
    }

    static async Task<IResult> RunAsync(Func<Task<object?>> action, int successStatus = StatusCodes.Status200OK)
    {
        try
        {
            var data = await action();
            return successStatus switch
            {
                StatusCodes.Status201Created => Results.Json(data, statusCode: StatusCodes.Status201Created),
                StatusCodes.Status204NoContent => Results.NoContent(),
                _ => Results.Ok(data)
            };
        }
        catch (UnauthorizedDomainException e)
        {
            return Results.Json(new { error = e.Message, code = "unauthorized" }, statusCode: StatusCodes.Status401Unauthorized);
        }
        catch (ForbiddenDomainException e)
        {
            return Results.Json(new { error = e.Message, code = "forbidden", requiredPermission = e.RequiredPermission }, statusCode: StatusCodes.Status403Forbidden);
        }
        catch (NotFoundDomainException e)
        {
            return Results.Json(new { error = e.Message, code = "not_found" }, statusCode: StatusCodes.Status404NotFound);
        }
        catch (ConflictDomainException e)
        {
            return Results.Json(new { error = e.Message, code = "conflict" }, statusCode: StatusCodes.Status409Conflict);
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
