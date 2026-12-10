using Ledgerline.Application.FixedAssets;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace Ledgerline.Api.Endpoints;

/// Minimal APIs for multi-book Fixed Assets (cards, depreciation books, acquisition, depreciation,
/// write-down/appreciation, reclassification, disposal, schedule, ledger, register, and insurance).
/// Only forwards: permissions, lock, saving and audit are all done in the service through the unified entry.
public static class FixedAssetsApi
{
    public static void MapFixedAssetsApi(this WebApplication app)
    {
        var fa = app.MapGroup("/api/books/{bookId:int}/fixed-assets");

        // ---------- Asset Cards ----------

        fa.MapGet("", (HttpContext http, FixedAssetService svc, string? status, string? classCode, string? locationCode) =>
            ApiExecutor.App(http, c => svc.ListAssets(c, status, classCode, locationCode)));

        fa.MapPost("", (HttpContext http, FixedAssetService svc, CreateFixedAssetReq req) =>
            ApiExecutor.App(http, c => svc.CreateAsset(c, req), StatusCodes.Status201Created));

        fa.MapGet("/{id:int}", (HttpContext http, FixedAssetService svc, int id) =>
            ApiExecutor.App(http, c => svc.GetAssetDetail(c, id)));

        fa.MapPut("/{id:int}", (HttpContext http, FixedAssetService svc, int id, UpdateFixedAssetReq req) =>
            ApiExecutor.App(http, c => svc.UpdateAsset(c, id, req)));

        fa.MapPut("/{id:int}/code", (HttpContext http, FixedAssetService svc, int id, RenameAssetCodeReq req) =>
            ApiExecutor.App(http, c => svc.RenameAssetCode(c, id, req.Code)));

        fa.MapPut("/{id:int}/books/{depBookCode}", (HttpContext http, FixedAssetService svc, int id, string depBookCode, AssignAssetBookReq req) =>
            ApiExecutor.App(http, c => svc.AssignDepreciationBook(c, id, depBookCode, req)));

        // ---------- Acquisition, Depreciation, Adjustments, Reclassification, Disposal ----------

        fa.MapPost("/{id:int}/acquire", (HttpContext http, FixedAssetService svc, int id, FaAcquireReq req) =>
            ApiExecutor.App(http, c => svc.PostAcquisition(c, id, req)));

        fa.MapPost("/depreciation/preview", (HttpContext http, FixedAssetService svc, FaDepCalcReq req) =>
            ApiExecutor.App(http, c => svc.CalculateDepreciation(c, req)));

        fa.MapPost("/depreciation/post", (HttpContext http, FixedAssetService svc, FaDepCalcReq req) =>
            ApiExecutor.App(http, c => svc.PostDepreciation(c, req)));

        fa.MapPost("/{id:int}/adjust", (HttpContext http, FixedAssetService svc, int id, FaAdjustReq req) =>
            ApiExecutor.App(http, c => svc.PostWriteDownOrAppreciation(c, id, req)));

        fa.MapPost("/reclassify", (HttpContext http, FixedAssetService svc, FaReclassifyReq req) =>
            ApiExecutor.App(http, c => svc.ReclassifyAsset(c, req)));

        fa.MapPost("/{id:int}/dispose", (HttpContext http, FixedAssetService svc, int id, FaDisposeReq req) =>
            ApiExecutor.App(http, c => svc.DisposeAsset(c, id, req)));

        // ---------- Schedule, Ledger, Register ----------

        fa.MapGet("/{id:int}/schedule", (HttpContext http, FixedAssetService svc, int id, string? bookCode) =>
            ApiExecutor.App(http, c => svc.GetDepreciationSchedule(c, id, bookCode)));

        fa.MapGet("/ledger", (HttpContext http, FixedAssetService svc, int? assetId, string? bookCode) =>
            ApiExecutor.App(http, c => svc.ListLedgerEntries(c, assetId, bookCode)));

        fa.MapGet("/register", (HttpContext http, FixedAssetService svc, string? bookCode, DateTime? asOfDate, bool? includeDisposed) =>
            ApiExecutor.App(http, c => svc.GetRegisterReport(c, bookCode, asOfDate, includeDisposed ?? true)));

        // ---------- Insurance Policies ----------

        fa.MapGet("/insurance", (HttpContext http, FixedAssetService svc, DateTime? asOfDate) =>
            ApiExecutor.App(http, c => svc.ListInsurance(c, asOfDate)));

        fa.MapPost("/insurance", (HttpContext http, FixedAssetService svc, CreateInsuranceReq req) =>
            ApiExecutor.App(http, c => svc.CreateInsurance(c, req), StatusCodes.Status201Created));
    }
}
