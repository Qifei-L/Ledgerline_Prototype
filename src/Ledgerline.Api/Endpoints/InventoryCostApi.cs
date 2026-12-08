using Ledgerline.Api;
using Ledgerline.Application.Inventory;
using Ledgerline.Application.Platform;
using Ledgerline.Domain.Platform;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
namespace Ledgerline.Prototypes.GeneralLedger;

/// Local API for item charges, expected cost and the inventory reports.
public static class InventoryCostApi
{
    static IResult Do(HttpContext http, string perm, Func<GlBook, object?> f) => ApiExecutor.Read(http, perm, f);
    static IResult WExempt(HttpContext http, string perm, string reason, Func<GlBook, object?> f) =>
        ApiExecutor.Write(http, perm, ApprovalRequirement.Exempt(reason), f);

    public static object ValueOut(GlBook gl, ValueEntry v) => new
    {
        no = v.No, postingDate = v.Date.ToString("yyyy-MM-dd"), valuationDate = v.ValuationDate.ToString("yyyy-MM-dd"), doc = v.DocNo,
        itemLedgerEntryNo = v.IleNo, item = gl.M.ItemById(v.ItemId)?.Name,
        itemLedgerEntryQuantity = v.IleQty, invoicedQuantity = v.InvoicedQty,
        costAmountExpected = v.ExpectedAmount, costAmountActual = v.ActualAmount, expectedCostPostedToGl = v.ExpectedPostedToGl,
        expectedCost = v.ExpectedCost, entryType = v.EntryType.ToString(), itemChargeNo = v.ChargeNo, adjustment = v.IsAdjustment, account = gl.M.AccLabel(v.InvAccountId)
    };

    public static void MapInventoryCostApi(this WebApplication app)
    {
        var api = app.MapGroup("/api");
        api.MapGet("/item-charges", (HttpContext http, InventoryApp inv) => ApiExecutor.App(http, c => inv.ItemCharges(c)));
        api.MapPut("/item-charges/{no}", (HttpContext http, string no, ItemChargeReq r, InventoryApp inv) => ApiExecutor.App(http, c => inv.PutItemCharge(c, no, r)));
        api.MapDelete("/item-charges/{id:int}", (HttpContext http, int id, InventoryApp inv) => ApiExecutor.App(http, c => inv.DeleteItemCharge(c, id)));
        api.MapGet("/setup/inventory-settings", (HttpContext http, InventoryApp inv) => ApiExecutor.App(http, c => inv.InventorySettings(c)));
        api.MapPut("/setup/inventory-settings", (HttpContext http, InventorySettingsReq r, InventoryApp inv) => ApiExecutor.App(http, c => inv.SetInventorySettings(c, r)));
        // 存货功能开关: one feature, or a level (简单 / 标准 / 完整) for all of them.
        api.MapGet("/setup/inventory-features", (HttpContext http, InventoryApp inv) => ApiExecutor.App(http, c => inv.InvFeatures(c)));
        api.MapPut("/setup/inventory-features", (HttpContext http, InvFeaturesReq r, InventoryApp inv) => ApiExecutor.App(http, c => inv.SetInvFeatures(c, r)));
        api.MapGet("/value-entries", (HttpContext http, string? item, int? itemLedgerEntry, string? doc, InventoryApp inv) =>
            ApiExecutor.App(http, c => inv.ValueEntries(c, item, itemLedgerEntry, doc)));
        api.MapGet("/reports/received-not-invoiced", (HttpContext http, DateTime asOf, InventoryApp inv) => ApiExecutor.App(http, c => inv.ReceivedNotInvoiced(c, asOf)));
        api.MapGet("/reports/inventory-valuation", (HttpContext http, DateTime asOf, InventoryApp inv) => ApiExecutor.App(http, c => inv.InventoryValuation(c, asOf)));
        api.MapGet("/reports/landed-cost", (HttpContext http, string? doc, InventoryApp inv) => ApiExecutor.App(http, c => inv.LandedCosts(c, doc)));
        // Shipped Not Invoiced (SNI) report symmetric to RNI
        api.MapGet("/reports/shipped-not-invoiced", (HttpContext http, DateTime? asOf, InventoryApp inv) => ApiExecutor.App(http, c => inv.ShippedNotInvoiced(c, asOf)));
        // Inventory to G/L Reconciliation report (actual inventory & expected interim accounts)
        api.MapGet("/reports/inventory-reconciliation", (HttpContext http, DateTime? asOf, InventoryApp inv) => ApiExecutor.App(http, c => inv.InventoryReconciliation(c, asOf)));
        // Item Application Entries (FIFO / Specific cost flow links)
        api.MapGet("/item-applications", (HttpContext http, string? item, int? ileNo, InventoryApp inv) => ApiExecutor.App(http, c => inv.ItemApplications(c, item, ileNo)));
        // Domain-native Inventory Revaluation (writes Revaluation ValueEntry + balanced G/L entries)
        api.MapPost("/inventory/revaluation/preview", (HttpContext http, InventoryRevalReq r, InventoryApp inv) => ApiExecutor.App(http, c => inv.PreviewRevaluation(c, r)));
        api.MapPost("/inventory/revaluation/post", (HttpContext http, InventoryRevalReq r, InventoryApp inv) => ApiExecutor.App(http, c => inv.PostRevaluation(c, r)));
    }
}
