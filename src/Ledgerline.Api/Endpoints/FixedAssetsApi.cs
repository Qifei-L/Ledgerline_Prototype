using Ledgerline.Application.FixedAssets;
using Ledgerline.Application.Platform;
using Ledgerline.Domain.Platform;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace Ledgerline.Api.Endpoints;

/// Minimal APIs for multi-book Fixed Assets (cards, depreciation books, acquisition, depreciation,
/// write-down/appreciation, reclassification, disposal, schedule, ledger, register, and insurance).
public static class FixedAssetsApi
{
    public static void MapFixedAssetsApi(this WebApplication app)
    {
        var fa = app.MapGroup("/api/books/{bookId:int}/fixed-assets");

        // ---------- Fixed Asset Master Cards ----------

        fa.MapGet("", (HttpContext http, FixedAssetService svc, AccessControlService access, int bookId,
            string? status, string? classCode, string? locationCode) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.GlRead);
                return svc.ListAssets(bookId, status, classCode, locationCode);
            }));

        fa.MapPost("", (HttpContext http, FixedAssetService svc, int bookId, CreateFixedAssetReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return svc.CreateAsset(uid, bookId, req, PlatformHttp.ClientIp(http));
            }, StatusCodes.Status201Created));

        fa.MapGet("/{id:int}", (HttpContext http, FixedAssetService svc, AccessControlService access, int bookId, int id) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.GlRead);
                return svc.GetAssetDetail(bookId, id);
            }));

        fa.MapPut("/{id:int}", (HttpContext http, FixedAssetService svc, int bookId, int id, UpdateFixedAssetReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return svc.UpdateAsset(uid, bookId, id, req, PlatformHttp.ClientIp(http));
            }));

        fa.MapPut("/{id:int}/code", (HttpContext http, FixedAssetService svc, int bookId, int id, RenameAssetCodeReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return svc.RenameAssetCode(uid, bookId, id, req.Code, PlatformHttp.ClientIp(http));
            }));

        fa.MapPut("/{id:int}/books/{depBookCode}", (HttpContext http, FixedAssetService svc, int bookId, int id,
            string depBookCode, AssignAssetBookReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return svc.AssignDepreciationBook(uid, bookId, id, depBookCode, req, PlatformHttp.ClientIp(http));
            }));

        // ---------- Acquisition, Depreciation, Adjustment, Reclassification, Disposal ----------

        fa.MapPost("/{id:int}/acquire", (HttpContext http, FixedAssetService svc, int bookId, int id, FaAcquireReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return svc.PostAcquisition(uid, bookId, id, req, PlatformHttp.ClientIp(http));
            }));

        fa.MapPost("/depreciation/preview", (HttpContext http, FixedAssetService svc, AccessControlService access,
            int bookId, FaDepCalcReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.GlRead);
                return svc.CalculateDepreciation(bookId, req);
            }));

        fa.MapPost("/depreciation/post", (HttpContext http, FixedAssetService svc, int bookId, FaDepCalcReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return svc.PostDepreciation(uid, bookId, req, PlatformHttp.ClientIp(http));
            }));

        fa.MapPost("/{id:int}/adjust", (HttpContext http, FixedAssetService svc, int bookId, int id, FaAdjustReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return svc.PostWriteDownOrAppreciation(uid, bookId, id, req, PlatformHttp.ClientIp(http));
            }));

        fa.MapPost("/reclassify", (HttpContext http, FixedAssetService svc, int bookId, FaReclassifyReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return svc.ReclassifyAsset(uid, bookId, req, PlatformHttp.ClientIp(http));
            }));

        fa.MapPost("/{id:int}/dispose", (HttpContext http, FixedAssetService svc, int bookId, int id, FaDisposeReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return svc.DisposeAsset(uid, bookId, id, req, PlatformHttp.ClientIp(http));
            }));

        // ---------- Schedule, Ledger & Asset Register Report ----------

        fa.MapGet("/{id:int}/schedule", (HttpContext http, FixedAssetService svc, AccessControlService access,
            int bookId, int id, string? bookCode) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.GlRead);
                return svc.GetDepreciationSchedule(bookId, id, bookCode);
            }));

        fa.MapGet("/ledger", (HttpContext http, FixedAssetService svc, AccessControlService access,
            int bookId, int? assetId, string? bookCode) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.GlRead);
                return svc.ListLedgerEntries(bookId, assetId, bookCode);
            }));

        fa.MapGet("/register", (HttpContext http, FixedAssetService svc, AccessControlService access,
            int bookId, string? bookCode, DateTime? asOfDate, bool? includeDisposed) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.GlRead);
                return svc.GetRegisterReport(bookId, bookCode, asOfDate, includeDisposed ?? true);
            }));

        // ---------- Insurance Policies ----------

        fa.MapGet("/insurance", (HttpContext http, FixedAssetService svc, AccessControlService access,
            int bookId, DateTime? asOfDate) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.GlRead);
                return svc.ListInsurance(bookId, asOfDate);
            }));

        fa.MapPost("/insurance", (HttpContext http, FixedAssetService svc, int bookId, CreateInsuranceReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                return svc.CreateInsurance(uid, bookId, req, PlatformHttp.ClientIp(http));
            }, StatusCodes.Status201Created));
    }
}
