using Ledgerline.Application.Platform;
using Ledgerline.Domain.GeneralLedger;
using Ledgerline.Domain.Platform;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace Ledgerline.Api.Endpoints;

/// Minimal APIs for Authentication/JWT, Multi-Book Management, RBAC Users/Roles/Memberships, User Preferences, and Security Audit.
public static class PlatformApi
{
    public static void MapPlatformApi(this WebApplication app)
    {
        // ============================================================
        // 1. Authentication & JWT (/api/auth)
        // ============================================================
        var auth = app.MapGroup("/api/auth");

        auth.MapPost("/login", (HttpContext http, AuthService svc, LoginReq req) =>
            PlatformHttp.Run(() => svc.Login(req, PlatformHttp.ClientIp(http))));

        auth.MapPost("/register", (HttpContext http, AuthService svc, RegisterReq req) =>
            PlatformHttp.Run(() => svc.Register(req, PlatformHttp.ClientIp(http)), StatusCodes.Status201Created));

        auth.MapPost("/refresh", (HttpContext http, AuthService svc, RefreshReq req) =>
            PlatformHttp.Run(() => svc.Refresh(req, PlatformHttp.ClientIp(http))));

        auth.MapPost("/logout", (HttpContext http, AuthService svc, LogoutReq? req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                svc.Logout(uid, req, PlatformHttp.ClientIp(http));
                return new { ok = true };
            }));

        auth.MapPost("/change-password", (HttpContext http, AuthService svc, ChangePasswordReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return svc.ChangePassword(uid, PlatformHttp.RequireOrgId(http), req, http.Request.Headers.UserAgent.ToString(), PlatformHttp.ClientIp(http));
            }));

        auth.MapGet("/me", (HttpContext http, AuthService svc) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return svc.GetMe(uid, PlatformHttp.RequireOrgId(http), PlatformHttp.ReadBookId(http));
            }));

        // ============================================================
        // 2. Multi-Book Management (/api/books)
        // ============================================================
        var books = app.MapGroup("/api/books");

        books.MapGet("/templates", (HttpContext http, MultiBookManager mgr) =>
            PlatformHttp.Run(() =>
            {
                PlatformHttp.RequireUserId(http);
                var list = mgr.Templates.Select(t => new
                {
                    t.Code,
                    t.Name,
                    t.Country,
                    t.Currency,
                    t.Decimals,
                    t.VatDueDay
                }).ToList<object>();
                list.Add(new
                {
                    Code = "EMPTY",
                    Name = L.T("Blank standard chart of accounts"),
                    Country = "CN",
                    Currency = "CNY",
                    Decimals = 2,
                    VatDueDay = 15
                });
                return list;
            }));

        books.MapGet("", (HttpContext http, MultiBookManager mgr, bool? includeArchived) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return mgr.ListBooks(uid, includeArchived ?? false);
            }));

        books.MapGet("/{id:int}", (HttpContext http, MultiBookManager mgr, int id) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return mgr.GetBookSummary(uid, id);
            }));

        books.MapPost("", (HttpContext http, MultiBookManager mgr, CreateBookReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return mgr.CreateBook(uid, req, PlatformHttp.ClientIp(http));
            }, StatusCodes.Status201Created));

        books.MapPut("/{id:int}", (HttpContext http, MultiBookManager mgr, int id, UpdateBookReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return mgr.UpdateBook(uid, id, req, PlatformHttp.ClientIp(http));
            }));

        books.MapPut("/{id:int}/code", (HttpContext http, MultiBookManager mgr, int id, RenameBookCodeReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return mgr.RenameBookCode(uid, id, req.Code, PlatformHttp.ClientIp(http));
            }));

        books.MapPost("/{id:int}/copy", (HttpContext http, MultiBookManager mgr, int id, CopyBookReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return mgr.CopyBook(uid, id, req, PlatformHttp.ClientIp(http));
            }, StatusCodes.Status201Created));

        books.MapPost("/{id:int}/archive", (HttpContext http, MultiBookManager mgr, int id) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return mgr.SetStatus(uid, id, BookStatus.Archived, PlatformHttp.ClientIp(http));
            }));

        books.MapPost("/{id:int}/restore", (HttpContext http, MultiBookManager mgr, int id) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return mgr.SetStatus(uid, id, BookStatus.Active, PlatformHttp.ClientIp(http));
            }));

        books.MapPost("/{id:int}/reset", (HttpContext http, MultiBookManager mgr, int id, ResetBookReq? req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return mgr.ResetBook(uid, id, req?.Empty ?? false, PlatformHttp.ClientIp(http));
            }));

        books.MapGet("/{id:int}/gl/summary", (HttpContext http, MultiBookManager mgr, BookCommandExecutor exec, int id) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return exec.Read(new Caller(uid, id, ActorChannel.Api, PlatformHttp.ClientIp(http)), Permissions.GlRead, gl =>
                {
                    var rec = mgr.ResolveRecord(id, null);
                    return new
                    {
                        bookId = rec.Id,
                        bookCode = rec.Code,
                        bookName = rec.Name,
                        currency = gl.Company.Currency,
                        allowFrom = gl.AllowFrom,
                        allowTo = gl.AllowTo,
                        postedDocs = gl.Docs.CountPosted(),
                        entries = gl.Entries.Count,
                        totalDebit = gl.Entries.Totals().Debit,
                        totalCredit = gl.Entries.Totals().Credit,
                        accounts = gl.M.Accounts.Count,
                        taxes = gl.M.Taxes.Count,
                        fiscalPositions = gl.M.FiscalPositions.Count,
                        contacts = gl.M.Contacts.Count,
                        items = gl.M.Items.Count,
                        bankAccounts = gl.M.BankAccounts.Count
                    };
                });
            }));

        // Book-scoped RBAC members
        books.MapGet("/{id:int}/members", (HttpContext http, AccessControlService access, int id) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return access.ListBookMembers(uid, id);
            }));

        books.MapPut("/{id:int}/members/{userId:int}", (HttpContext http, AccessControlService access, int id, int userId, AssignMemberReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return access.AssignBookMember(uid, id, userId, req, PlatformHttp.ClientIp(http));
            }));

        books.MapDelete("/{id:int}/members/{userId:int}", (HttpContext http, AccessControlService access, int id, int userId) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RemoveBookMember(uid, id, userId, PlatformHttp.ClientIp(http));
                return new { ok = true };
            }));

        // ============================================================
        // 3. Permissions, Roles, Users & Security Audit
        // ============================================================
        app.MapGet("/api/permissions", (HttpContext http) =>
            PlatformHttp.Run(() =>
            {
                PlatformHttp.RequireUserId(http);
                return Permissions.Catalog;
            }));

        var roles = app.MapGroup("/api/roles");

        roles.MapGet("", (HttpContext http, AccessControlService access) =>
            PlatformHttp.Run(() =>
            {
                PlatformHttp.RequireUserId(http);
                return access.ListRoles();
            }));

        roles.MapPost("", (HttpContext http, AccessControlService access, CreateRoleReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return access.CreateRole(uid, PlatformHttp.ReadBookId(http), req, PlatformHttp.ClientIp(http));
            }, StatusCodes.Status201Created));

        roles.MapPut("/{id:int}", (HttpContext http, AccessControlService access, int id, UpdateRoleReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return access.UpdateRole(uid, PlatformHttp.ReadBookId(http), id, req, PlatformHttp.ClientIp(http));
            }));

        roles.MapDelete("/{id:int}", (HttpContext http, AccessControlService access, int id) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.DeleteRole(uid, PlatformHttp.ReadBookId(http), id, PlatformHttp.ClientIp(http));
                return new { ok = true };
            }));

        var users = app.MapGroup("/api/users");

        // User management uses the organization administrator's identity, and the organization is the one signed in to
        users.MapGet("", (HttpContext http, AccessControlService access) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return access.ListOrgUsers(uid, PlatformHttp.RequireOrgId(http));
            }));

        users.MapPost("", (HttpContext http, AccessControlService access, CreateUserReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return access.CreateUser(uid, PlatformHttp.RequireOrgId(http), req, PlatformHttp.ClientIp(http));
            }, StatusCodes.Status201Created));

        users.MapPut("/{id:int}", (HttpContext http, AccessControlService access, int id, UpdateUserReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return access.UpdateUser(uid, PlatformHttp.RequireOrgId(http), id, req, PlatformHttp.ClientIp(http));
            }));

        users.MapPost("/{id:int}/reset-password", (HttpContext http, AccessControlService access, int id, AdminResetPasswordReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.AdminResetPassword(uid, PlatformHttp.RequireOrgId(http), id, req.NewPassword, PlatformHttp.ClientIp(http));
                return new { ok = true };
            }));

        app.MapGet("/api/audit/auth", (HttpContext http, AccessControlService access, int? bookId, string? action, int? limit) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return access.QueryAudit(uid, PlatformHttp.ReadBookId(http), bookId, action, limit ?? 100);
            }));

        // ============================================================
        // 4. User Preferences (/api/preferences)
        // ============================================================
        var prefs = app.MapGroup("/api/preferences");

        prefs.MapGet("", (HttpContext http, UserPreferenceService svc, int? bookId) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return svc.GetEffective(uid, bookId ?? PlatformHttp.ReadBookId(http));
            }));

        prefs.MapPut("", (HttpContext http, UserPreferenceService svc, UpdatePreferencesReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return svc.UpdateGlobal(uid, req, PlatformHttp.ClientIp(http));
            }));

        prefs.MapPost("/reset", (HttpContext http, UserPreferenceService svc) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return svc.ResetGlobal(uid, PlatformHttp.ClientIp(http));
            }));

        prefs.MapGet("/books/{bookId:int}", (HttpContext http, UserPreferenceService svc, int bookId) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return svc.GetBookPreferences(uid, bookId);
            }));

        prefs.MapPut("/books/{bookId:int}", (HttpContext http, UserPreferenceService svc, int bookId, UpdateBookPreferencesReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return svc.UpdateBookPreferences(uid, bookId, req, PlatformHttp.ClientIp(http));
            }));
    }
}
