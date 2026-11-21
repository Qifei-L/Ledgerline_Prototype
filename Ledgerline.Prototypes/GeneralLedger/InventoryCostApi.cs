namespace Ledgerline.Prototypes.GeneralLedger;

/// Local API for item charges, expected cost and the inventory reports.
public static class InventoryCostApi
{
    static IResult Do(GlBook gl, Func<object> f)
    {
        lock (gl)
        {
            try { return Results.Ok(f()); }
            catch (ArgumentException e) { return Results.BadRequest(new { error = e.Message }); }
        }
    }

    static IResult W(GlBook gl, Func<object> f)
    {
        lock (gl)
        {
            var r = Do(gl, f);
            GlStore.Save(gl);
            return r;
        }
    }

    static object ChargeOut(ItemCharge c) => new { no = c.No, description = c.Description, genProdPostingGroup = c.GenProd, vatProdPostingGroup = c.VatProd };

    public static object ValueOut(GlBook gl, ValueEntry v) => new
    {
        no = v.No, postingDate = v.Date.ToString("yyyy-MM-dd"), valuationDate = v.ValuationDate.ToString("yyyy-MM-dd"), doc = v.DocNo,
        itemLedgerEntryNo = v.IleNo, item = gl.M.ItemById(v.ItemId)?.Name,
        itemLedgerEntryQuantity = v.IleQty, invoicedQuantity = v.InvoicedQty,
        costAmountExpected = v.ExpectedAmount, costAmountActual = v.ActualAmount, expectedCostPostedToGl = v.ExpectedPostedToGl,
        expectedCost = v.ExpectedCost, itemChargeNo = v.ChargeNo, adjustment = v.IsAdjustment, account = gl.M.AccLabel(v.InvAccountId),
        entryType = v.EntryType.Text(), offsetAccount = v.OffsetAccountId == 0 ? null : gl.M.AccLabel(v.OffsetAccountId)
    };

    public static void MapInventoryCostApi(this WebApplication app)
    {
        var api = app.MapGroup("/api");
        api.MapGet("/item-charges", (GlBook gl) => Do(gl, () => gl.M.ItemCharges.Select(ChargeOut).ToList()));
        api.MapPut("/item-charges/{no}", (GlBook gl, string no, ItemChargeReq r) => W(gl, () => ChargeOut(InventoryCostOps.PutCharge(gl.M, no, r))));
        api.MapGet("/setup/inventory-settings", (GlBook gl) => Do(gl, () => gl.M.InvSetup));
        api.MapPut("/setup/inventory-settings", (GlBook gl, InventorySettingsReq r) => W(gl, () => InventoryCostOps.SetInventorySettings(gl.M, r)));
        api.MapGet("/value-entries", (GlBook gl, string? item, int? itemLedgerEntry, string? doc) => Do(gl, () =>
        {
            var id = item == null ? (int?)null : GlOps.FindItem(gl.M, item).Id;
            return gl.Values.Where(v => (id == null || v.ItemId == id) && (itemLedgerEntry == null || v.IleNo == itemLedgerEntry)
                    && (doc == null || v.DocNo == doc || gl.Iles[v.IleNo - 1].DocNo == doc))
                .Select(v => ValueOut(gl, v)).ToList();
        }));
        api.MapGet("/item-applications", (GlBook gl, string item) => Do(gl, () =>
        {
            var it = GlOps.FindItem(gl.M, item);
            if (it.Costing != CostingMethod.Fifo) throw new ArgumentException($"{it.Name} 不是先进先出商品：本原型只给 FIFO 商品列应用分录");
            return gl.ItemApplications(it.Id).Select(a => new
            {
                outboundEntryNo = a.OutboundEntryNo, outboundDoc = gl.Iles[a.OutboundEntryNo - 1].DocNo,
                inboundEntryNo = a.InboundEntryNo, inboundDoc = gl.Iles[a.InboundEntryNo - 1].DocNo, quantity = a.Qty
            }).ToList();
        }));
        api.MapGet("/reports/received-not-invoiced", (GlBook gl, DateTime asOf) => Do(gl, () =>
        {
            var rows = gl.ReceivedNotInvoiced(asOf);
            var (_, interim) = gl.InventoryAccounts();
            var accruals = gl.Iles.Select(e => e.AccrualAccountId).Where(a => a != 0).Distinct().ToList();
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
        api.MapGet("/reports/inventory-valuation", (GlBook gl, DateTime asOf) => Do(gl, () =>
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
        RevaluationApi.Map(api);
        // 存货过账设置 rows (PUT /setup/inventory changes one): inventory, interim and purchase variance accounts.
        api.MapGet("/setup/inventory", (GlBook gl) => Do(gl, () => gl.M.InventorySetups.Select(s => new
        {
            location = s.Location, inventoryPostingGroup = s.InvGroup, inventory = gl.M.AccLabel(s.InventoryAccountId),
            inventoryInterim = s.InterimAccountId == 0 ? null : gl.M.AccLabel(s.InterimAccountId),
            purchVariance = s.PurchVarianceAccountId == 0 ? null : gl.M.AccLabel(s.PurchVarianceAccountId),
            materialVariance = s.MaterialVarianceAccountId == 0 ? null : gl.M.AccLabel(s.MaterialVarianceAccountId)
        }).ToList()));
        api.MapGet("/reports/landed-cost", (GlBook gl, string? doc) => Do(gl, () => gl.LandedCosts(doc).Select(r => new
        {
            doc = r.Doc.No, date = r.Ile.Date.ToString("yyyy-MM-dd"), itemLedgerEntryNo = r.Ile.No, item = gl.M.ItemById(r.Ile.ItemId)?.Name, quantity = r.Ile.Qty,
            goods = r.Goods, expectedPart = r.ExpectedPart, charges = r.Charges, total = r.Total, unitCost = r.Ile.Qty == 0 ? 0 : Math.Round(r.Total / r.Ile.Qty, 4, MidpointRounding.AwayFromZero),
            laterAdjustments = r.Adjust
        }).ToList()));
    }
}
