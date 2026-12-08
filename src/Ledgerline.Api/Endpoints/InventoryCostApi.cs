using Ledgerline.Api;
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

    static object InvSetupOut(GlBook gl) => new
    {
        expectedCostPostingToGl = gl.M.InvSetup.ExpectedCostPostingToGl,
        defaultLocationId = gl.M.InvSetup.DefaultLocationId,
        defaultLocation = gl.M.InvSetup.DefaultLocationId == 0 ? null : gl.M.LocName(gl.M.InvSetup.DefaultLocationId),
        averageCostCalcType = gl.M.InvSetup.AverageCostCalcType.ToString(),
        locationMandatory = gl.M.InvSetup.LocationMandatory,
        preventNegativeInventory = gl.M.InvSetup.PreventNegativeInventory,
        defaultCostingMethod = gl.M.InvSetup.DefaultCostingMethod.Text(),
        variantMandatoryIfExists = gl.M.InvSetup.VariantMandatoryIfExists
    };

    public record InvFeaturesReq(string? Level = null, string? Feature = null, bool? On = null);

    static object InvFeaturesOut(GlBook gl, Func<InvFeature, List<string>> other) => new
    {
        level = gl.M.CurrentInvLevel.ToString(),
        levelName = gl.M.CurrentInvLevel.Text(),
        features = Enum.GetValues<InvFeature>().Select(f => new
        {
            feature = f.ToString(), name = f.Text(), on = gl.M.InvFeatureOn(f),
            inUse = gl.InvFeatureUse(f).Concat(other(f)).ToList()
        }).ToList()
    };

    static object ChargeOut(GlBook gl, ItemCharge c) => new { id = c.Id, no = c.No, description = c.Description, genProdPostingGroup = c.GenProd, taxes = c.TaxIds.Select(id => gl.M.Tax(id)?.Code).Where(x => x != null).ToList() };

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
        api.MapGet("/item-charges", (HttpContext http) => Do(http, Permissions.InventoryRead, gl => gl.M.ItemCharges.Select(c => ChargeOut(gl, c)).ToList()));
        api.MapPut("/item-charges/{no}", (HttpContext http, string no, ItemChargeReq r) => WExempt(http, Permissions.InventoryCost, "主数据维护", gl => ChargeOut(gl, InventoryCostOps.PutCharge(gl.M, no, r))));
        api.MapGet("/setup/inventory-settings", (HttpContext http) => Do(http, Permissions.InventoryRead, gl => InvSetupOut(gl)));
        api.MapPut("/setup/inventory-settings", (HttpContext http, InventorySettingsReq r) => WExempt(http, Permissions.InventoryCost, "设置变更", gl =>
        {
            InventoryCostOps.SetInventorySettings(gl.M, r);
            return InvSetupOut(gl);
        }));
        // 存货功能开关: one feature, or a level (简单 / 标准 / 完整) for all of them.
        api.MapGet("/setup/inventory-features", (HttpContext http, MultiBookManager books, Ledgerline.Application.BcConfig.BcConfigService cfg) =>
        {
            var bookId = books.ResolveBook(PlatformHttp.ReadBookId(http), PlatformHttp.ReadBookCode(http)).Record.Id;
            return Do(http, Permissions.InventoryRead, gl => InvFeaturesOut(gl, f => cfg.InvFeatureUse(bookId, f)));
        });
        api.MapPut("/setup/inventory-features", (HttpContext http, InvFeaturesReq r, MultiBookManager books, Ledgerline.Application.BcConfig.BcConfigService cfg) =>
        {
            var bookId = books.ResolveBook(PlatformHttp.ReadBookId(http), PlatformHttp.ReadBookCode(http)).Record.Id;
            return WExempt(http, Permissions.InventoryCost, "设置变更", gl =>
            {
                Dictionary<InvFeature, bool> want;
                if (r.Level != null)
                {
                    var on = InvFeatureText.ParseLevel(r.Level).On();
                    want = Enum.GetValues<InvFeature>().ToDictionary(f => f, on.Contains);
                }
                else if (r.Feature != null && r.On is { } o) want = new() { [InvFeatureText.ParseFeature(r.Feature)] = o };
                else throw new ArgumentException("要给 level（简单 / 标准 / 完整），或 feature + on");
                gl.SetInvFeatures(want, f => cfg.InvFeatureUse(bookId, f));
                return InvFeaturesOut(gl, f => cfg.InvFeatureUse(bookId, f));
            });
        });
        api.MapGet("/value-entries", (HttpContext http, string? item, int? itemLedgerEntry, string? doc) => Do(http, Permissions.InventoryRead, gl =>
        {
            var id = item == null ? (int?)null : GlOps.FindItem(gl.M, item).Id;
            return gl.Values.Where(v => (id == null || v.ItemId == id) && (itemLedgerEntry == null || v.IleNo == itemLedgerEntry)
                    && (doc == null || v.DocNo == doc || gl.Iles[v.IleNo - 1].DocNo == doc))
                .Select(v => ValueOut(gl, v)).ToList();
        }));
        api.MapGet("/reports/received-not-invoiced", (HttpContext http, DateTime asOf) => Do(http, Permissions.InventoryRead, gl =>
        {
            var rows = gl.ReceivedNotInvoiced(asOf);
            var (_, interim) = gl.InventoryAccounts();
            var accruals = gl.Iles.Where(e => e.FromReceipt).Select(e => e.AccrualAccountId).Where(a => a != 0).Distinct().ToList();
            return new
            {
                asOf = asOf.ToString("yyyy-MM-dd"),
                lines = rows.Select(r => new
                {
                    receipt = r.Doc.No, date = r.Ile.Date.ToString("yyyy-MM-dd"), vendor = gl.M.ContactById(r.Doc.ContactId)?.Name,
                    item = gl.M.ItemById(r.Ile.ItemId)?.Name, itemLedgerEntryNo = r.Ile.No, quantity = r.Qty, invoicedQuantity = r.Invoiced,
                    quantityNotInvoiced = r.Open, expectedCost = r.ExpectedOpen
                }),
                totalExpectedCost = rows.Sum(r => r.ExpectedOpen),
                glInterimInventory = interim.Sum(a => gl.BalanceAt(a, asOf)),
                glInvtAccrualInterim = accruals.Sum(a => gl.BalanceAt(a, asOf))
            };
        }));
        api.MapGet("/reports/inventory-valuation", (HttpContext http, DateTime asOf) => Do(http, Permissions.InventoryRead, gl =>
        {
            var rows = gl.InventoryValuation(asOf);
            var (inv, interim) = gl.InventoryAccounts();
            decimal glInv = inv.Sum(a => gl.BalanceAt(a, asOf)), glInterim = interim.Sum(a => gl.BalanceAt(a, asOf));
            return new
            {
                asOf = asOf.ToString("yyyy-MM-dd"),
                items = rows.Select(r => new
                {
                    item = r.Item.Name, no = r.Item.No, quantity = r.Qty, invoicedQuantity = r.InvoicedQty,
                    costAmountExpected = r.Expected, costAmountActual = r.Actual, value = r.Total
                }),
                totalExpected = rows.Sum(r => r.Expected), totalActual = rows.Sum(r => r.Actual), total = rows.Sum(r => r.Total),
                expectedPostedToGl = gl.ExpectedPostedToGl(asOf),
                glAccounts = inv.Concat(interim).Select(a => new { account = gl.M.AccLabel(a), balance = gl.BalanceAt(a, asOf) }),
                glInventory = glInv, glInterim = glInterim, glTotal = glInv + glInterim,
                difference = rows.Sum(r => r.Actual) + gl.ExpectedPostedToGl(asOf) - glInv - glInterim
            };
        }));
        api.MapGet("/reports/landed-cost", (HttpContext http, string? doc) => Do(http, Permissions.InventoryRead, gl => gl.LandedCosts(doc).Select(r => new
        {
            doc = r.Doc.No, date = r.Ile.Date.ToString("yyyy-MM-dd"), itemLedgerEntryNo = r.Ile.No, item = gl.M.ItemById(r.Ile.ItemId)?.Name, quantity = r.Ile.Qty,
            goods = r.Goods, expectedPart = r.ExpectedPart, charges = r.Charges, total = r.Total, unitCost = r.Ile.Qty == 0 ? 0 : Math.Round(r.Total / r.Ile.Qty, 4, MidpointRounding.AwayFromZero),
            laterAdjustments = r.Adjust
        }).ToList()));

        // Shipped Not Invoiced (SNI) report symmetric to RNI
        api.MapGet("/reports/shipped-not-invoiced", (HttpContext http, DateTime? asOf) => Do(http, Permissions.InventoryRead, gl =>
        {
            var date = asOf ?? DateTime.MaxValue;
            var rows = gl.ShippedNotInvoiced(date);
            return new
            {
                asOf = asOf?.ToString("yyyy-MM-dd"),
                lines = rows.Select(r => new
                {
                    shipment = r.Doc.No, date = r.Ile.Date.ToString("yyyy-MM-dd"), customer = gl.M.ContactById(r.Doc.ContactId)?.Name,
                    item = gl.M.ItemById(r.Ile.ItemId)?.Name, itemLedgerEntryNo = r.Ile.No,
                    qtyShipped = r.QtyShipped, qtyInvoiced = r.QtyInvoiced, qtyNotInvoiced = r.Open, expectedCogs = r.ExpectedCogsOpen
                }),
                totalExpectedCogs = rows.Sum(r => r.ExpectedCogsOpen)
            };
        }));

        // Inventory to G/L Reconciliation report (actual inventory & expected interim accounts)
        api.MapGet("/reports/inventory-reconciliation", (HttpContext http, DateTime? asOf) => Do(http, Permissions.InventoryRead, gl =>
        {
            var date = asOf ?? DateTime.MaxValue;
            var rows = gl.InventoryGlReconciliation(date);
            return new
            {
                asOf = asOf?.ToString("yyyy-MM-dd"),
                balanced = rows.All(r => r.Difference == 0m),
                totalDifference = rows.Sum(r => r.Difference),
                accounts = rows.Select(r => new
                {
                    accountCode = r.AccountCode, accountName = r.AccountName, bucket = r.Bucket,
                    subledgerValue = r.SubledgerValue, glBalance = r.GlBalance, difference = r.Difference
                })
            };
        }));

        // Item Application Entries (FIFO / Specific cost flow links)
        api.MapGet("/item-applications", (HttpContext http, string? item, int? ileNo) => Do(http, Permissions.InventoryRead, gl =>
        {
            var itemId = item == null ? (int?)null : GlOps.FindItem(gl.M, item).Id;
            return gl.Applications
                .Where(a => (itemId == null || gl.Iles[a.InboundIleNo - 1].ItemId == itemId.Value)
                    && (ileNo == null || a.InboundIleNo == ileNo.Value || a.OutboundIleNo == ileNo.Value))
                .Select(a => new
                {
                    no = a.No, inboundIleNo = a.InboundIleNo, inboundDoc = gl.Iles[a.InboundIleNo - 1].DocNo,
                    outboundIleNo = a.OutboundIleNo, outboundDoc = gl.Iles[a.OutboundIleNo - 1].DocNo,
                    item = gl.M.ItemById(gl.Iles[a.InboundIleNo - 1].ItemId)?.Name,
                    qty = a.Qty, costAllocated = a.CostAllocated, fillsNegative = a.FillsNegative
                }).ToList();
        }));

        // Domain-native Inventory Revaluation (writes Revaluation ValueEntry + balanced G/L entries)
        api.MapPost("/inventory/revaluation/preview", (HttpContext http, InventoryRevalReq r) => Do(http, Permissions.InventoryCost, gl => gl.PreviewRevaluation(r)));
        api.MapPost("/inventory/revaluation/post", (HttpContext http, InventoryRevalReq r) => WExempt(http, Permissions.InventoryCost, "成本调整", gl => gl.PostRevaluation(r)));
    }
}
