using Ledgerline.Application.BcConfig;
using Ledgerline.Application.Platform;
using Ledgerline.Domain.Platform;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace Ledgerline.Api.Endpoints;

/// Minimal APIs for Business Central Settings & Customizations:
/// G/L Setup, Sales & Receivables Setup, Purchases & Payables Setup, User Posting Windows,
/// Multi-Dimensions + Default/Combination Validation, Item UOMs, Item Variants, and Live Role Centers.
public static class BcConfigApi
{
    public static void MapBcConfigApi(this WebApplication app)
    {
        var cfg = app.MapGroup("/api/books/{bookId:int}/bc-config");

        // ============================================================
        // 1. G/L, Sales & Receivables, Purchases & Payables Setups
        // ============================================================

        cfg.MapGet("/gl-setup", (HttpContext http, BcConfigService svc, AccessControlService access, int bookId) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.SettingsRead);
                return svc.GetGlSetup(uid, bookId);
            }));

        cfg.MapPut("/gl-setup", (HttpContext http, BcConfigService svc, AccessControlService access, int bookId, UpdateGlSetupReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.SettingsManage);
                return svc.UpdateGlSetup(uid, bookId, req, PlatformHttp.ClientIp(http));
            }));

        cfg.MapGet("/sales-setup", (HttpContext http, BcConfigService svc, AccessControlService access, int bookId) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.SettingsRead);
                return svc.GetSalesSetup(uid, bookId);
            }));

        cfg.MapPut("/sales-setup", (HttpContext http, BcConfigService svc, AccessControlService access, int bookId, UpdateSalesSetupReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.SettingsManage);
                return svc.UpdateSalesSetup(uid, bookId, req, PlatformHttp.ClientIp(http));
            }));

        cfg.MapGet("/purchase-setup", (HttpContext http, BcConfigService svc, AccessControlService access, int bookId) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.SettingsRead);
                return svc.GetPurchaseSetup(uid, bookId);
            }));

        cfg.MapPut("/purchase-setup", (HttpContext http, BcConfigService svc, AccessControlService access, int bookId, UpdatePurchaseSetupReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.SettingsManage);
                return svc.UpdatePurchaseSetup(uid, bookId, req, PlatformHttp.ClientIp(http));
            }));

        // ============================================================
        // 2. User Posting Windows (BC User Setup)
        // ============================================================

        cfg.MapGet("/user-setups", (HttpContext http, BcConfigService svc, AccessControlService access, int bookId) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.SettingsRead);
                return svc.ListUserSetups(uid, bookId);
            }));

        cfg.MapPut("/user-setups", (HttpContext http, BcConfigService svc, AccessControlService access, int bookId, UpsertUserPostingSetupReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.SettingsManage);
                return svc.UpsertUserSetup(uid, bookId, req, PlatformHttp.ClientIp(http));
            }));

        cfg.MapDelete("/user-setups/{userId:int}", (HttpContext http, BcConfigService svc, AccessControlService access, int bookId, int userId) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.SettingsManage);
                svc.DeleteUserSetup(uid, bookId, userId, PlatformHttp.ClientIp(http));
                return new { ok = true };
            }));

        // ============================================================
        // 3. Dimensions, Default Dimensions & Combinations
        // ============================================================

        cfg.MapGet("/dimensions", (HttpContext http, BcConfigService svc, AccessControlService access, int bookId) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.SettingsRead);
                return svc.ListDimensions(uid, bookId);
            }));

        cfg.MapPut("/dimensions", (HttpContext http, BcConfigService svc, AccessControlService access, int bookId, UpsertDimensionReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.SettingsManage);
                return svc.UpsertDimension(uid, bookId, req, PlatformHttp.ClientIp(http));
            }));

        cfg.MapPost("/dimensions/{code}/values", (HttpContext http, BcConfigService svc, AccessControlService access, int bookId, string code, UpsertDimensionValueReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.SettingsManage);
                return svc.UpsertDimensionValue(uid, bookId, code, req, PlatformHttp.ClientIp(http));
            }, StatusCodes.Status201Created));

        cfg.MapPost("/dimensions/validate", (HttpContext http, BcConfigService svc, AccessControlService access, int bookId, ValidateDimensionsReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.BooksRead);
                return svc.ValidateDimensions(
                    bookId,
                    req.DimensionValues ?? new Dictionary<string, string?>(),
                    req.AccountCode,
                    req.ContactCode,
                    req.ItemCode,
                    req.BankCode);
            }));

        cfg.MapGet("/default-dimensions", (HttpContext http, BcConfigService svc, AccessControlService access, int bookId,
            string? entityType, string? entityCode) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.SettingsRead);
                return svc.ListDefaultDimensions(uid, bookId, entityType, entityCode);
            }));

        cfg.MapPut("/default-dimensions", (HttpContext http, BcConfigService svc, AccessControlService access, int bookId, UpsertDefaultDimensionReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.SettingsManage);
                return svc.UpsertDefaultDimension(uid, bookId, req, PlatformHttp.ClientIp(http));
            }));

        cfg.MapDelete("/default-dimensions/{id:int}", (HttpContext http, BcConfigService svc, AccessControlService access, int bookId, int id) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.SettingsManage);
                svc.DeleteDefaultDimension(uid, bookId, id, PlatformHttp.ClientIp(http));
                return new { ok = true };
            }));

        cfg.MapGet("/dimension-combinations", (HttpContext http, BcConfigService svc, AccessControlService access, int bookId) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.SettingsRead);
                return svc.ListDimensionCombinations(uid, bookId);
            }));

        cfg.MapPut("/dimension-combinations", (HttpContext http, BcConfigService svc, AccessControlService access, int bookId, UpsertDimensionCombinationReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.SettingsManage);
                return svc.UpsertDimensionCombination(uid, bookId, req, PlatformHttp.ClientIp(http));
            }));

        cfg.MapDelete("/dimension-combinations/{id:int}", (HttpContext http, BcConfigService svc, AccessControlService access, int bookId, int id) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.SettingsManage);
                svc.DeleteDimensionCombination(uid, bookId, id, PlatformHttp.ClientIp(http));
                return new { ok = true };
            }));

        // ============================================================
        // 4. Item Units of Measure (UOM)
        // ============================================================

        cfg.MapGet("/item-uoms", (HttpContext http, BcConfigService svc, AccessControlService access, int bookId, string? itemCode) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                RequireReadInventoryOrSettings(access, uid, bookId);
                return svc.ListItemUoms(uid, bookId, itemCode);
            }));

        cfg.MapPut("/item-uoms", (HttpContext http, BcConfigService svc, AccessControlService access, int bookId, UpsertItemUomReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                RequireWriteInventoryOrSettings(access, uid, bookId);
                return svc.UpsertItemUom(uid, bookId, req, PlatformHttp.ClientIp(http));
            }));

        cfg.MapDelete("/item-uoms/{id:int}", (HttpContext http, BcConfigService svc, AccessControlService access, int bookId, int id) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                RequireWriteInventoryOrSettings(access, uid, bookId);
                svc.DeleteItemUom(uid, bookId, id, PlatformHttp.ClientIp(http));
                return new { ok = true };
            }));

        cfg.MapGet("/item-uoms/convert", (HttpContext http, BcConfigService svc, AccessControlService access, int bookId,
            string itemCode, string uomCode, decimal qty) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                RequireReadInventoryOrSettings(access, uid, bookId);
                return svc.ConvertToBaseQtyDetailed(uid, bookId, itemCode, uomCode, qty);
            }));

        // ============================================================
        // 5. Item Variants
        // ============================================================

        cfg.MapGet("/item-variants", (HttpContext http, BcConfigService svc, AccessControlService access, int bookId, string? itemCode) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                RequireReadInventoryOrSettings(access, uid, bookId);
                return svc.ListItemVariants(uid, bookId, itemCode);
            }));

        cfg.MapPut("/item-variants", (HttpContext http, BcConfigService svc, AccessControlService access, int bookId, UpsertItemVariantReq req) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                RequireWriteInventoryOrSettings(access, uid, bookId);
                return svc.UpsertItemVariant(uid, bookId, req, PlatformHttp.ClientIp(http));
            }));

        cfg.MapDelete("/item-variants/{id:int}", (HttpContext http, BcConfigService svc, AccessControlService access, int bookId, int id) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                RequireWriteInventoryOrSettings(access, uid, bookId);
                svc.DeleteItemVariant(uid, bookId, id, PlatformHttp.ClientIp(http));
                return new { ok = true };
            }));

        // ============================================================
        // 6. Role Centers & Live Workbench
        // ============================================================

        cfg.MapGet("/role-centers", (HttpContext http, BcConfigService svc, AccessControlService access, int bookId) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.BooksRead);
                return svc.ListRoleCenters(uid, bookId);
            }));

        cfg.MapGet("/role-center/me", (HttpContext http, BcConfigService svc, AccessControlService access, int bookId, string? role) =>
            PlatformHttp.Run(() =>
            {
                var uid = PlatformHttp.RequireUserId(http);
                access.RequirePermission(uid, bookId, Permissions.BooksRead);
                return svc.GetRoleCenterForUser(bookId, uid, role);
            }));
    }

    static void RequireReadInventoryOrSettings(AccessControlService access, int userId, int bookId)
    {
        access.RequireActiveUser(userId);
        if (access.HasPermission(userId, bookId, Permissions.SettingsRead)
            || access.HasPermission(userId, bookId, Permissions.InventoryRead))
            return;
        access.RequirePermission(userId, bookId, Permissions.SettingsRead);
    }

    static void RequireWriteInventoryOrSettings(AccessControlService access, int userId, int bookId)
    {
        access.RequireActiveUser(userId);
        if (access.HasPermission(userId, bookId, Permissions.SettingsManage)
            || access.HasPermission(userId, bookId, Permissions.InventoryWrite))
            return;
        access.RequirePermission(userId, bookId, Permissions.SettingsManage);
    }
}
