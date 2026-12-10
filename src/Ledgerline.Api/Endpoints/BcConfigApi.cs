using Ledgerline.Application.BcConfig;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace Ledgerline.Api.Endpoints;

/// Minimal APIs for Business Central Settings & Customizations:
/// G/L Setup, Sales & Receivables Setup, Purchases & Payables Setup, User Posting Windows,
/// Multi-Dimensions + Default/Combination Validation, Item UOMs, Item Variants, and Live Role Centers.
/// Only forwards: permissions, lock, saving and audit are all done in the service through the unified entry.
public static class BcConfigApi
{
    public static void MapBcConfigApi(this WebApplication app)
    {
        var cfg = app.MapGroup("/api/books/{bookId:int}/bc-config");

        // ============================================================
        // 1. G/L, Sales & Receivables, Purchases & Payables Setups
        // ============================================================

        cfg.MapGet("/gl-setup", (HttpContext http, BcConfigService svc) =>
            ApiExecutor.App(http, c => svc.GetGlSetup(c)));

        cfg.MapPut("/gl-setup", (HttpContext http, BcConfigService svc, UpdateGlSetupReq req) =>
            ApiExecutor.App(http, c => svc.UpdateGlSetup(c, req)));

        cfg.MapGet("/sales-setup", (HttpContext http, BcConfigService svc) =>
            ApiExecutor.App(http, c => svc.GetSalesSetup(c)));

        cfg.MapPut("/sales-setup", (HttpContext http, BcConfigService svc, UpdateSalesSetupReq req) =>
            ApiExecutor.App(http, c => svc.UpdateSalesSetup(c, req)));

        cfg.MapGet("/purchase-setup", (HttpContext http, BcConfigService svc) =>
            ApiExecutor.App(http, c => svc.GetPurchaseSetup(c)));

        cfg.MapPut("/purchase-setup", (HttpContext http, BcConfigService svc, UpdatePurchaseSetupReq req) =>
            ApiExecutor.App(http, c => svc.UpdatePurchaseSetup(c, req)));

        // ============================================================
        // 2. User Posting Windows (BC User Setup)
        // ============================================================

        cfg.MapGet("/user-setups", (HttpContext http, BcConfigService svc) =>
            ApiExecutor.App(http, c => svc.ListUserSetups(c)));

        cfg.MapPut("/user-setups", (HttpContext http, BcConfigService svc, UpsertUserPostingSetupReq req) =>
            ApiExecutor.App(http, c => svc.UpsertUserSetup(c, req)));

        cfg.MapDelete("/user-setups/{userId:int}", (HttpContext http, BcConfigService svc, int userId) =>
            ApiExecutor.App(http, c =>
            {
                svc.DeleteUserSetup(c, userId);
                return new { ok = true };
            }));

        // ============================================================
        // 3. Dimensions, Default Dimensions & Combinations
        // ============================================================

        cfg.MapGet("/dimensions", (HttpContext http, BcConfigService svc) =>
            ApiExecutor.App(http, c => svc.ListDimensions(c)));

        cfg.MapPut("/dimensions", (HttpContext http, BcConfigService svc, UpsertDimensionReq req) =>
            ApiExecutor.App(http, c => svc.UpsertDimension(c, req)));

        cfg.MapPost("/dimensions/{code}/values", (HttpContext http, BcConfigService svc, string code, UpsertDimensionValueReq req) =>
            ApiExecutor.App(http, c => svc.UpsertDimensionValue(c, code, req), StatusCodes.Status201Created));

        cfg.MapPost("/dimensions/validate", (HttpContext http, BcConfigService svc, ValidateDimensionsReq req) =>
            ApiExecutor.App(http, c => svc.ValidateDimensions(c, req)));

        cfg.MapGet("/default-dimensions", (HttpContext http, BcConfigService svc, string? entityType, string? entityCode) =>
            ApiExecutor.App(http, c => svc.ListDefaultDimensions(c, entityType, entityCode)));

        cfg.MapPut("/default-dimensions", (HttpContext http, BcConfigService svc, UpsertDefaultDimensionReq req) =>
            ApiExecutor.App(http, c => svc.UpsertDefaultDimension(c, req)));

        cfg.MapDelete("/default-dimensions/{id:int}", (HttpContext http, BcConfigService svc, int id) =>
            ApiExecutor.App(http, c =>
            {
                svc.DeleteDefaultDimension(c, id);
                return new { ok = true };
            }));

        cfg.MapGet("/dimension-combinations", (HttpContext http, BcConfigService svc) =>
            ApiExecutor.App(http, c => svc.ListDimensionCombinations(c)));

        cfg.MapPut("/dimension-combinations", (HttpContext http, BcConfigService svc, UpsertDimensionCombinationReq req) =>
            ApiExecutor.App(http, c => svc.UpsertDimensionCombination(c, req)));

        cfg.MapDelete("/dimension-combinations/{id:int}", (HttpContext http, BcConfigService svc, int id) =>
            ApiExecutor.App(http, c =>
            {
                svc.DeleteDimensionCombination(c, id);
                return new { ok = true };
            }));

        // ============================================================
        // 4. Item Units of Measure (UOM)
        // ============================================================

        cfg.MapGet("/item-uoms", (HttpContext http, BcConfigService svc, string? itemCode) =>
            ApiExecutor.App(http, c => svc.ListItemUoms(c, itemCode)));

        cfg.MapPut("/item-uoms", (HttpContext http, BcConfigService svc, UpsertItemUomReq req) =>
            ApiExecutor.App(http, c => svc.UpsertItemUom(c, req)));

        cfg.MapDelete("/item-uoms/{id:int}", (HttpContext http, BcConfigService svc, int id) =>
            ApiExecutor.App(http, c =>
            {
                svc.DeleteItemUom(c, id);
                return new { ok = true };
            }));

        cfg.MapGet("/item-uoms/convert", (HttpContext http, BcConfigService svc, string itemCode, string uomCode, decimal qty) =>
            ApiExecutor.App(http, c => svc.ConvertToBaseQtyDetailed(c, itemCode, uomCode, qty)));

        // ============================================================
        // 5. Item Variants
        // ============================================================

        cfg.MapGet("/item-variants", (HttpContext http, BcConfigService svc, string? itemCode) =>
            ApiExecutor.App(http, c => svc.ListItemVariants(c, itemCode)));

        cfg.MapPut("/item-variants", (HttpContext http, BcConfigService svc, UpsertItemVariantReq req) =>
            ApiExecutor.App(http, c => svc.UpsertItemVariant(c, req)));

        cfg.MapDelete("/item-variants/{id:int}", (HttpContext http, BcConfigService svc, int id) =>
            ApiExecutor.App(http, c =>
            {
                svc.DeleteItemVariant(c, id);
                return new { ok = true };
            }));

        // ============================================================
        // 6. Role Centers & Live Workbench
        // ============================================================

        cfg.MapGet("/role-centers", (HttpContext http, BcConfigService svc) =>
            ApiExecutor.App(http, c => svc.ListRoleCenters(c)));

        cfg.MapGet("/role-center/me", (HttpContext http, BcConfigService svc, string? role) =>
            ApiExecutor.App(http, c => svc.GetRoleCenterForUser(c, role)));
    }
}
