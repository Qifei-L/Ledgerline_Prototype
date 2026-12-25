using Ledgerline.Core.Persistence;
using Ledgerline.Core.Primitives;
using Ledgerline.Core.Security;
using Ledgerline.Modules.Foundation;
using Ledgerline.Modules.Gl;
using Microsoft.EntityFrameworkCore;

namespace Ledgerline.Modules.Inventory;

public sealed record UpsertLocationRequest(string Code, string Name, string Address = "", bool Blocked = false);
public sealed record UpsertInvPostingGroupRequest(string Code, string Description = "");

public sealed record UpsertInvPostingSetupRequest(
    string LocationCode,
    string InventoryPostingGroupCode,
    int InventoryAccountId,
    int CogsAccountId,
    int AdjustmentAccountId,
    int? VarianceAccountId = null,
    int? ExpectedCostAccountId = null,
    int? ExpectedCostInterimAccountId = null,
    int? WipAccountId = null,
    int? MaterialVarianceAccountId = null);

public sealed record UpsertItemRequest(
    string ItemNo,
    string Description,
    ItemType Type = ItemType.Inventory,
    CostingMethod CostingMethod = CostingMethod.Fifo,
    TrackingPolicy TrackingPolicy = TrackingPolicy.None,
    string BaseUnitOfMeasure = "PCS",
    string InventoryPostingGroupCode = "DEFAULT",
    string VatProdGroupCode = "",
    decimal StandardCost = 0m,
    decimal UnitPrice = 0m,
    bool Blocked = false,
    string? Name = null,
    decimal? UnitCost = null,
    decimal? LastDirectCost = null,
    decimal? IndirectCostPct = null,
    decimal? OverheadRate = null,
    string? CategoryCode = null,
    string? ItemDiscGroupCode = null,
    string? OverReceiptCode = null,
    string? CountingPeriodCode = null,
    string? SalesUomCode = null,
    string? PurchUomCode = null,
    string? PutAwayUomCode = null,
    decimal? ReorderPoint = null,
    decimal? ProfitPct = null,
    bool? PriceIncludesVat = null,
    bool? AllowInvoiceDisc = null,
    bool? PreventNegativeInventory = null,
    bool? VariantMandatoryIfExists = null,
    bool? SalesBlocked = null,
    bool? PurchasingBlocked = null,
    decimal? GrossWeight = null,
    decimal? NetWeight = null,
    decimal? UnitVolume = null,
    string? ExpirationCalculation = null,
    string? WarrantyDateFormula = null);

public sealed record PostInventoryAdjustmentRequest(
    int ItemId,
    string LocationCode,
    DateOnly PostingDate,
    decimal Quantity,
    decimal? UnitCost = null,
    string? DocumentNo = null,
    string Description = "",
    string LotNo = "",
    string SerialNo = "");

public sealed record PostInventoryReceiptRequest(
    int ItemId,
    string LocationCode,
    DateOnly PostingDate,
    decimal Quantity,
    decimal UnitCost,
    int OffsetAccountId,
    bool ExpectedCost = false,
    string? DocumentNo = null,
    string Description = "",
    string LotNo = "",
    string SerialNo = "");

public sealed record PostInventoryShipmentRequest(
    int ItemId,
    string LocationCode,
    DateOnly PostingDate,
    decimal Quantity,
    decimal SalesAmount = 0m,
    string? DocumentNo = null,
    string Description = "",
    string LotNo = "",
    string SerialNo = "");

public sealed record InvoiceItemEntryRequest(
    int ItemLedgerEntryId,
    DateOnly PostingDate,
    decimal ActualUnitCost,
    int OffsetAccountId,
    string? DocumentNo = null,
    string Description = "");

public sealed record AdjustCostRequest(
    DateOnly PostingDate,
    int? ItemId = null);

public sealed record AdjustCostResult(
    int AdjustedEntriesCount,
    decimal TotalCostDelta,
    int PassesExecuted);

public sealed record RevalueItemEntryRequest(
    int ItemLedgerEntryId,
    DateOnly PostingDate,
    decimal? NewUnitCost = null,
    decimal? RevaluationAmount = null,
    string? DocumentNo = null,
    string Description = "");

public sealed record AllocateLandedCostRequest(
    DateOnly PostingDate,
    decimal TotalChargeAmount,
    int OffsetAccountId,
    LandedCostAllocationMethod AllocationMethod,
    List<int> TargetItemLedgerEntryIds,
    string? DocumentNo = null,
    string Description = "");

public sealed record AllocateLandedCostResult(
    string DocumentNo,
    decimal TotalAllocated,
    int ValueEntriesCreated,
    int OutboundAdjustedCount);

internal sealed record PreparedItemChargeLine(
    ItemLedgerEntry Target,
    int GlAccountId,
    string ItemNo,
    decimal AllocatedAmount,
    decimal ExistingTotal,
    bool IsStandardCost);

internal sealed record PreparedItemChargeAllocation(
    IReadOnlyList<PreparedItemChargeLine> Lines,
    LandedCostAllocationMethod Method);

public sealed record ReverseInventoryTransactionRequest(
    int TransactionNo,
    DateOnly? ReversalDate = null,
    string? ReasonCode = null);

public sealed record PostInventoryTransferRequest(
    int ItemId,
    string FromLocationCode,
    string ToLocationCode,
    DateOnly PostingDate,
    decimal Quantity,
    string? DocumentNo = null,
    string Description = "",
    string LotNo = "",
    string SerialNo = "");

public sealed record ItemBalanceRow(
    int ItemId,
    string ItemNo,
    string LocationCode,
    decimal QuantityOnHand,
    decimal InventoryValueActual,
    decimal InventoryValueExpected,
    decimal AverageUnitCost);

internal sealed record InboundPostingInput(
    Item Item,
    InventoryPostingSetup Setup,
    string LocationCode,
    DateOnly PostingDate,
    ItemLedgerEntryType EntryType,
    string DocumentNo,
    string Description,
    decimal Quantity,
    decimal UnitCost,
    int OffsetAccountId,
    bool ExpectedCost,
    string LotNo,
    string SerialNo,
    bool PostToGl = true,
    int? SharedTransactionNo = null);

internal sealed record OutboundPostingInput(
    Item Item,
    InventoryPostingSetup Setup,
    string LocationCode,
    DateOnly PostingDate,
    ItemLedgerEntryType EntryType,
    string DocumentNo,
    string Description,
    decimal QuantityOut,
    int OffsetAccountId,
    decimal SalesAmount,
    string LotNo,
    string SerialNo,
    bool PostToGl = true,
    int? SharedTransactionNo = null);

public sealed class InventoryService(IBookContextFactory factory)
{
    private static string Norm(string raw, string field)
    {
        var s = (raw ?? "").Trim().ToUpperInvariant();
        if (string.IsNullOrEmpty(s))
            throw new ValidationDomainException($"{field} is required.");
        return s.Length > 32 ? s[..32] : s;
    }

    private static void ValidateTracking(Item item, string lotNo, string serialNo, decimal absQty)
    {
        if (item.TrackingPolicy == TrackingPolicy.Lot && string.IsNullOrWhiteSpace(lotNo))
            throw new ValidationDomainException($"Item '{item.ItemNo}' requires a Lot No.");
        if (item.TrackingPolicy == TrackingPolicy.Serial)
        {
            if (string.IsNullOrWhiteSpace(serialNo))
                throw new ValidationDomainException($"Item '{item.ItemNo}' requires a Serial No.");
            if (absQty != 1m)
                throw new ValidationDomainException($"Serial-tracked item '{item.ItemNo}' must move in quantity of 1 (got {absQty}).");
        }
    }

    public Task<List<Location>> ListLocationsAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db => db.Locations.AsNoTracking().OrderBy(x => x.Code).ToListAsync(ct), ct);

    public Task<Location> UpsertLocationAsync(CallerContext caller, UpsertLocationRequest req, CancellationToken ct = default)
    {
        var code = Norm(req.Code, "Location code");
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var row = await db.Locations.FirstOrDefaultAsync(x => x.Code == code, ct);
            if (row == null) { row = new Location { Code = code }; db.Locations.Add(row); }
            row.Name = req.Name.Trim();
            row.Address = req.Address.Trim();
            row.Blocked = req.Blocked;
            row.Version++;
            await db.SaveChangesAsync(ct);
            return row;
        }, ct);
    }

    public Task<List<InventoryPostingGroup>> ListPostingGroupsAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db => db.InventoryPostingGroups.AsNoTracking().OrderBy(x => x.Code).ToListAsync(ct), ct);

    public Task<InventoryPostingGroup> UpsertPostingGroupAsync(CallerContext caller, UpsertInvPostingGroupRequest req, CancellationToken ct = default)
    {
        var code = Norm(req.Code, "Inventory posting group code");
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var row = await db.InventoryPostingGroups.FirstOrDefaultAsync(x => x.Code == code, ct);
            if (row == null) { row = new InventoryPostingGroup { Code = code }; db.InventoryPostingGroups.Add(row); }
            row.Description = req.Description.Trim();
            row.Version++;
            await db.SaveChangesAsync(ct);
            return row;
        }, ct);
    }

    public Task<List<InventoryPostingSetup>> ListPostingSetupsAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db => db.InventoryPostingSetups.AsNoTracking().OrderBy(x => x.LocationCode).ThenBy(x => x.InventoryPostingGroupCode).ToListAsync(ct), ct);

    public Task<InventoryPostingSetup> UpsertPostingSetupAsync(CallerContext caller, UpsertInvPostingSetupRequest req, CancellationToken ct = default)
    {
        var loc = string.IsNullOrWhiteSpace(req.LocationCode) || req.LocationCode.Trim() == "*"
            ? "*"
            : Norm(req.LocationCode, "Location code");
        var pg = Norm(req.InventoryPostingGroupCode, "Inventory posting group code");
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            if (loc == "*" && !await db.Locations.AnyAsync(x => x.Code == "*", ct))
            {
                db.Locations.Add(new Location { Code = "*", Name = "All Locations (Default)", Version = 1 });
                await db.SaveChangesAsync(ct);
            }
            var row = await db.InventoryPostingSetups.FirstOrDefaultAsync(x => x.LocationCode == loc && x.InventoryPostingGroupCode == pg, ct);
            if (row == null) { row = new InventoryPostingSetup { LocationCode = loc, InventoryPostingGroupCode = pg }; db.InventoryPostingSetups.Add(row); }
            row.InventoryAccountId = req.InventoryAccountId;
            row.CogsAccountId = req.CogsAccountId;
            row.AdjustmentAccountId = req.AdjustmentAccountId;
            row.VarianceAccountId = req.VarianceAccountId;
            row.ExpectedCostAccountId = req.ExpectedCostAccountId;
            row.ExpectedCostInterimAccountId = req.ExpectedCostInterimAccountId;
            row.WipAccountId = req.WipAccountId;
            row.MaterialVarianceAccountId = req.MaterialVarianceAccountId;
            row.Version++;
            await db.SaveChangesAsync(ct);
            return row;
        }, ct);
    }

    public Task<Item> GetItemAsync(CallerContext caller, int id, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, async db =>
            await db.Items.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct)
            ?? throw new NotFoundDomainException($"Item #{id} not found."), ct);

    public Task<Item> GetItemByNoAsync(CallerContext caller, string itemNo, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, async db =>
        {
            var norm = CodeNormalizer.NormalizeCode(itemNo, "item_no");
            return await db.Items.AsNoTracking().FirstOrDefaultAsync(x => x.ItemNo == norm, ct)
                ?? throw new NotFoundDomainException($"Item '{norm}' not found.");
        }, ct);

    public Task<List<Item>> ListItemsAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
            db.Items.AsNoTracking().Include(x => x.UnitsOfMeasure).OrderBy(x => x.ItemNo).ToListAsync(ct), ct);

    public Task<Item> UpsertItemAsync(CallerContext caller, UpsertItemRequest req, CancellationToken ct = default)
    {
        var itemNo = Norm(req.ItemNo, "Item No.");
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var row = await db.Items.FirstOrDefaultAsync(x => x.ItemNo == itemNo, ct);
            if (row == null)
            {
                var invSetup = await LoadRequiredInventorySetupAsync(db, ct);
                row = new Item { ItemNo = itemNo, CreatedBy = caller.Email, PreventNegativeInventory = invSetup.PreventNegativeInventory };
                db.Items.Add(row);
            }
            row.Description = req.Description.Trim();
            row.Type = req.Type;
            row.CostingMethod = req.CostingMethod;
            row.TrackingPolicy = req.TrackingPolicy;
            row.BaseUnitOfMeasure = string.IsNullOrWhiteSpace(req.BaseUnitOfMeasure) ? "PCS" : req.BaseUnitOfMeasure.Trim().ToUpperInvariant();
            row.InventoryPostingGroupCode = Norm(req.InventoryPostingGroupCode, "Inventory posting group code");
            row.VatProdGroupCode = req.VatProdGroupCode.Trim().ToUpperInvariant();
            row.StandardCost = req.StandardCost;
            row.Name = string.IsNullOrWhiteSpace(req.Name) ? (string.IsNullOrWhiteSpace(row.Name) ? req.Description.Trim() : row.Name) : req.Name.Trim();
            row.UnitPrice = req.UnitPrice;
            row.Blocked = req.Blocked;
            if (req.UnitCost.HasValue) row.UnitCost = req.UnitCost.Value;
            if (req.LastDirectCost.HasValue) row.LastDirectCost = req.LastDirectCost.Value;
            if (req.IndirectCostPct.HasValue) row.IndirectCostPct = req.IndirectCostPct.Value;
            if (req.OverheadRate.HasValue) row.OverheadRate = req.OverheadRate.Value;
            if (req.CategoryCode is not null) row.CategoryCode = req.CategoryCode.Trim().ToUpperInvariant();
            if (req.ItemDiscGroupCode is not null) row.ItemDiscGroupCode = req.ItemDiscGroupCode.Trim().ToUpperInvariant();
            if (req.OverReceiptCode is not null) row.OverReceiptCode = req.OverReceiptCode.Trim().ToUpperInvariant();
            if (req.CountingPeriodCode is not null) row.CountingPeriodCode = req.CountingPeriodCode.Trim().ToUpperInvariant();
            if (req.SalesUomCode is not null) row.SalesUomCode = req.SalesUomCode.Trim().ToUpperInvariant();
            if (req.PurchUomCode is not null) row.PurchUomCode = req.PurchUomCode.Trim().ToUpperInvariant();
            if (req.PutAwayUomCode is not null) row.PutAwayUomCode = req.PutAwayUomCode.Trim().ToUpperInvariant();
            if (req.ReorderPoint.HasValue) row.ReorderPoint = req.ReorderPoint.Value;
            if (req.ProfitPct.HasValue) row.ProfitPct = req.ProfitPct.Value;
            if (req.PriceIncludesVat.HasValue) row.PriceIncludesVat = req.PriceIncludesVat.Value;
            if (req.AllowInvoiceDisc.HasValue) row.AllowInvoiceDisc = req.AllowInvoiceDisc.Value;
            if (req.PreventNegativeInventory.HasValue) row.PreventNegativeInventory = req.PreventNegativeInventory.Value;
            if (req.VariantMandatoryIfExists.HasValue) row.VariantMandatoryIfExists = req.VariantMandatoryIfExists.Value;
            if (req.SalesBlocked.HasValue) row.SalesBlocked = req.SalesBlocked.Value;
            if (req.PurchasingBlocked.HasValue) row.PurchasingBlocked = req.PurchasingBlocked.Value;
            if (req.GrossWeight.HasValue) row.GrossWeight = req.GrossWeight.Value;
            if (req.NetWeight.HasValue) row.NetWeight = req.NetWeight.Value;
            if (req.UnitVolume.HasValue) row.UnitVolume = req.UnitVolume.Value;
            if (req.ExpirationCalculation is not null) row.ExpirationCalculation = req.ExpirationCalculation.Trim();
            if (req.WarrantyDateFormula is not null) row.WarrantyDateFormula = req.WarrantyDateFormula.Trim();
            row.UpdatedAt = DateTimeOffset.UtcNow;
            row.Version++;
            await db.SaveChangesAsync(ct);
            return row;
        }, ct);
    }

    public Task<List<ItemLedgerEntry>> ListEntriesAsync(CallerContext caller, int? itemId = null, string? locationCode = null, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
        {
            var q = db.ItemLedgerEntries.AsNoTracking().AsQueryable();
            if (itemId.HasValue) q = q.Where(x => x.ItemId == itemId.Value);
            if (!string.IsNullOrWhiteSpace(locationCode))
            {
                var loc = locationCode.Trim().ToUpperInvariant();
                q = q.Where(x => x.LocationCode == loc);
            }
            return q.OrderByDescending(x => x.PostingDate).ThenByDescending(x => x.EntryNo).Take(500).ToListAsync(ct);
        }, ct);

    public Task<List<ItemValueEntry>> ListValueEntriesAsync(CallerContext caller, int? itemId = null, int? itemLedgerEntryId = null, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
        {
            var q = db.ItemValueEntries.AsNoTracking().AsQueryable();
            if (itemId.HasValue) q = q.Where(x => x.ItemId == itemId.Value);
            if (itemLedgerEntryId.HasValue) q = q.Where(x => x.ItemLedgerEntryId == itemLedgerEntryId.Value);
            return q.OrderByDescending(x => x.PostingDate).ThenByDescending(x => x.EntryNo).Take(500).ToListAsync(ct);
        }, ct);

    public Task<List<ItemBalanceRow>> GetBalancesAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, async db =>
        {
            var items = await db.Items.AsNoTracking().ToDictionaryAsync(x => x.Id, x => x.ItemNo, ct);
            var vals = await db.ItemValueEntries.AsNoTracking()
                .GroupBy(x => new { x.ItemId, x.LocationCode })
                .Select(g => new
                {
                    g.Key.ItemId,
                    g.Key.LocationCode,
                    Qty = g.Sum(x => x.ValuedQuantity),
                    ValActual = g.Sum(x => x.CostAmountActual),
                    ValExpected = g.Sum(x => x.CostAmountExpected)
                })
                .ToListAsync(ct);

            return vals.Select(v =>
            {
                var totalVal = v.ValActual + v.ValExpected;
                return new ItemBalanceRow(
                    v.ItemId,
                    items.GetValueOrDefault(v.ItemId, $"#{v.ItemId}"),
                    v.LocationCode,
                    v.Qty,
                    v.ValActual,
                    v.ValExpected,
                    v.Qty != 0m ? Math.Round(totalVal / v.Qty, 6, MidpointRounding.ToEven) : 0m);
            })
            .OrderBy(x => x.ItemNo).ThenBy(x => x.LocationCode)
            .ToList();
        }, ct);

    // =========================================================================
    // Phase I1: Multi-Costing Core (FIFO / Average / Standard + Variance / Specific) + Expected Cost
    // =========================================================================

    public Task<ItemLedgerEntry> PostAdjustmentAsync(CallerContext caller, PostInventoryAdjustmentRequest req, CancellationToken ct = default)
    {
        if (req.Quantity == 0m)
            throw new ValidationDomainException("Adjustment quantity cannot be zero.");

        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var invSetup = await LoadRequiredInventorySetupAsync(db, ct);
            var loc = ResolveLocationCode(req.LocationCode, invSetup);
            var (item, setup) = await LoadItemAndSetupAsync(db, req.ItemId, loc, ct);
            var docNo = string.IsNullOrWhiteSpace(req.DocumentNo)
                ? await FoundationService.AllocateNextNoAsync(db, "INV-ADJ", req.PostingDate, ct)
                : req.DocumentNo.Trim();
            var isPositive = req.Quantity > 0m;
            var desc = string.IsNullOrWhiteSpace(req.Description)
                ? $"{(isPositive ? "Positive" : "Negative")} adjmt {item.ItemNo}"
                : req.Description.Trim();

            if (isPositive)
            {
                var unitCost = req.UnitCost ?? item.StandardCost;
                return await PostInboundCoreAsync(db, caller, new InboundPostingInput(
                    item, setup, loc, req.PostingDate, ItemLedgerEntryType.PositiveAdjmt,
                    docNo, desc, req.Quantity, unitCost, setup.AdjustmentAccountId,
                    ExpectedCost: false, req.LotNo.Trim(), req.SerialNo.Trim()), ct);
            }
            else
            {
                return await PostOutboundCoreAsync(db, caller, new OutboundPostingInput(
                    item, setup, loc, req.PostingDate, ItemLedgerEntryType.NegativeAdjmt,
                    docNo, desc, -req.Quantity, setup.AdjustmentAccountId, SalesAmount: 0m,
                    req.LotNo.Trim(), req.SerialNo.Trim()), ct);
            }
        }, ct);
    }

    public Task<ItemLedgerEntry> PostReceiptAsync(CallerContext caller, PostInventoryReceiptRequest req, CancellationToken ct = default)
    {
        if (req.Quantity <= 0m)
            throw new ValidationDomainException("Receipt quantity must be positive.");

        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var invSetup = await LoadRequiredInventorySetupAsync(db, ct);
            var loc = ResolveLocationCode(req.LocationCode, invSetup);
            var (item, setup) = await LoadItemAndSetupAsync(db, req.ItemId, loc, ct);
            var docNo = string.IsNullOrWhiteSpace(req.DocumentNo)
                ? await FoundationService.AllocateNextNoAsync(db, "INV-RCP", req.PostingDate, ct)
                : req.DocumentNo.Trim();
            var desc = string.IsNullOrWhiteSpace(req.Description) ? $"Receipt {item.ItemNo}" : req.Description.Trim();

            return await PostInboundCoreAsync(db, caller, new InboundPostingInput(
                item, setup, loc, req.PostingDate, ItemLedgerEntryType.Purchase,
                docNo, desc, req.Quantity, req.UnitCost, req.OffsetAccountId,
                req.ExpectedCost, req.LotNo.Trim(), req.SerialNo.Trim()), ct);
        }, ct);
    }

    public Task<ItemLedgerEntry> PostShipmentAsync(CallerContext caller, PostInventoryShipmentRequest req, CancellationToken ct = default)
    {
        if (req.Quantity <= 0m)
            throw new ValidationDomainException("Shipment quantity must be positive.");

        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var glSetup = await db.GlSetups.AsNoTracking().FirstAsync(x => x.Id == 1, ct);
            await GlPostingEngine.ValidatePostingDateAsync(db, glSetup, req.PostingDate, false, ct);
            var invSetup = await LoadRequiredInventorySetupAsync(db, ct);
            var loc = ResolveLocationCode(req.LocationCode, invSetup);
            var (item, setup) = await LoadItemAndSetupAsync(db, req.ItemId, loc, ct);
            var docNo = string.IsNullOrWhiteSpace(req.DocumentNo)
                ? await FoundationService.AllocateNextNoAsync(db, "INV-SHP", req.PostingDate, ct)
                : req.DocumentNo.Trim();
            var desc = string.IsNullOrWhiteSpace(req.Description) ? $"Shipment {item.ItemNo}" : req.Description.Trim();

            return await PostOutboundCoreAsync(db, caller, new OutboundPostingInput(
                item, setup, loc, req.PostingDate, ItemLedgerEntryType.Sale,
                docNo, desc, req.Quantity, setup.CogsAccountId, req.SalesAmount,
                req.LotNo.Trim(), req.SerialNo.Trim()), ct);
        }, ct);
    }

    /// <summary>
    /// Converts an uninvoiced (Expected Cost) inbound ItemLedgerEntry to Actual Cost (BC Codeunit 22 / Rust invoice_item_entry),
    /// reverses interim expected-cost entries, posts actual cost (+ standard variance if applicable), and runs Adjust Cost.
    /// </summary>
    public Task<ItemLedgerEntry> InvoiceItemEntryAsync(CallerContext caller, InvoiceItemEntryRequest req, CancellationToken ct = default)
    {
        if (req.ActualUnitCost < 0m)
            throw new ValidationDomainException("Actual unit cost cannot be negative.");

        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var ile = await db.ItemLedgerEntries.FirstOrDefaultAsync(x => x.Id == req.ItemLedgerEntryId, ct)
                ?? throw new NotFoundDomainException($"Item ledger entry #{req.ItemLedgerEntryId} not found.");
            if (ile.Reversed)
                throw new ConflictDomainException($"Item ledger entry #{ile.EntryNo} is reversed.");
            if (ile.Quantity <= 0m)
                throw new ValidationDomainException("Only inbound item ledger entries can be invoiced via this operation.");
            if (ile.CompletelyInvoiced)
                throw new ConflictDomainException($"Item ledger entry #{ile.EntryNo} is already completely invoiced.");

            var (item, setup) = await LoadItemAndSetupAsync(db, ile.ItemId, ile.LocationCode, ct);
            var existingExpected = await db.ItemValueEntries.AsNoTracking()
                .Where(x => x.ItemLedgerEntryId == ile.Id && !x.Reversed)
                .SumAsync(x => x.CostAmountExpected, ct);

            var docNo = string.IsNullOrWhiteSpace(req.DocumentNo)
                ? await FoundationService.AllocateNextNoAsync(db, "INV-INV", req.PostingDate, ct)
                : req.DocumentNo.Trim();
            var desc = string.IsNullOrWhiteSpace(req.Description) ? $"Invoice {item.ItemNo} ({ile.DocumentNo})" : req.Description.Trim();

            var actualTotal = Math.Round(ile.Quantity * req.ActualUnitCost, 2, MidpointRounding.ToEven);
            var invVal = item.CostingMethod == CostingMethod.Standard
                ? Math.Round(ile.Quantity * item.StandardCost, 2, MidpointRounding.ToEven)
                : actualTotal;
            var variance = actualTotal - invVal;

            var expInvAcct = setup.ExpectedCostAccountId ?? setup.InventoryAccountId;
            var expInterimAcct = setup.ExpectedCostInterimAccountId ?? req.OffsetAccountId;

            var glLines = new List<PostingLineInput>();
            int ln = 10;
            if (existingExpected != 0m)
            {
                glLines.Add(new(ln, expInvAcct, req.PostingDate, req.PostingDate, docNo, -existingExpected, $"Reverse expected {desc}", SourceCode: "INV", SystemCreated: true)); ln += 10;
                glLines.Add(new(ln, expInterimAcct, req.PostingDate, req.PostingDate, docNo, existingExpected, $"Reverse expected {desc}", SourceCode: "INV", SystemCreated: true)); ln += 10;
            }
            if (invVal != 0m)
            {
                glLines.Add(new(ln, setup.InventoryAccountId, req.PostingDate, req.PostingDate, docNo, invVal, desc, SourceCode: "INV", SystemCreated: true)); ln += 10;
            }
            if (variance != 0m)
            {
                var varAcct = setup.VarianceAccountId ?? setup.AdjustmentAccountId;
                glLines.Add(new(ln, varAcct, req.PostingDate, req.PostingDate, docNo, variance, $"Purchase variance {item.ItemNo}", SourceCode: "INV", SystemCreated: true)); ln += 10;
            }
            if (actualTotal != 0m)
            {
                glLines.Add(new(ln, req.OffsetAccountId, req.PostingDate, req.PostingDate, docNo, -actualTotal, desc, SourceCode: "INV", SystemCreated: true));
            }

            int? txNo = null;
            if (glLines.Count > 0)
            {
                var posted = await GlPostingEngine.PostEntriesAsync(db, caller, glLines, ct);
                txNo = posted.TransactionNo;
            }

            var veCount = (existingExpected != 0m ? 1 : 0) + 1 + (variance != 0m ? 1 : 0);
            var veSeq = await GlPostingEngine.NextSequenceAsync(db, "value_entry_no", veCount, ct);
            var nextVe = veSeq;

            if (existingExpected != 0m)
            {
                db.ItemValueEntries.Add(new ItemValueEntry
                {
                    EntryNo = nextVe++, ItemLedgerEntryId = ile.Id, TransactionNo = txNo, ItemId = item.Id, LocationCode = ile.LocationCode,
                    PostingDate = req.PostingDate, ValueEntryType = ValueEntryType.DirectCost, DocumentNo = docNo,
                    Description = $"Reverse expected cost ({ile.DocumentNo})", ValuedQuantity = 0m,
                    CostAmountActual = 0m, CostAmountExpected = -existingExpected, CreatedBy = caller.Email
                });
            }

            db.ItemValueEntries.Add(new ItemValueEntry
            {
                EntryNo = nextVe++, ItemLedgerEntryId = ile.Id, TransactionNo = txNo, ItemId = item.Id, LocationCode = ile.LocationCode,
                PostingDate = req.PostingDate, ValueEntryType = ValueEntryType.DirectCost, DocumentNo = docNo,
                Description = desc, ValuedQuantity = 0m,
                CostAmountActual = invVal, CostAmountExpected = 0m, CreatedBy = caller.Email
            });

            if (variance != 0m)
            {
                db.ItemValueEntries.Add(new ItemValueEntry
                {
                    EntryNo = nextVe++, ItemLedgerEntryId = ile.Id, TransactionNo = txNo, ItemId = item.Id, LocationCode = ile.LocationCode,
                    PostingDate = req.PostingDate, ValueEntryType = ValueEntryType.Variance, DocumentNo = docNo,
                    Description = $"Standard cost variance ({item.ItemNo})", ValuedQuantity = 0m,
                    CostAmountActual = 0m, CostAmountExpected = 0m, CreatedBy = caller.Email
                });
            }

            ile.CompletelyInvoiced = true;
            ile.UnitCost = item.CostingMethod == CostingMethod.Standard ? item.StandardCost : req.ActualUnitCost;
            await db.SaveChangesAsync(ct);

            await AdjustCostCoreAsync(db, caller, item.Id, req.PostingDate, ct);
            return ile;
        }, ct);
    }

    private static async Task<InventoryModuleSetup> LoadRequiredInventorySetupAsync(BookDbContext db, CancellationToken ct)
    {
        var sw = await db.ModuleSwitches.AsNoTracking().FirstOrDefaultAsync(x => x.ModuleKey == "Inventory", ct)
            ?? throw new ConflictDomainException("Module switch 'Inventory' is not initialized in database.");
        if (!sw.Enabled)
            throw new ConflictDomainException("Inventory module is disabled in Module Switches.");

        return await db.InventoryModuleSetups.AsNoTracking().FirstOrDefaultAsync(x => x.Id == 1, ct)
            ?? throw new ConflictDomainException("InventoryModuleSetup (Id=1) is not initialized in database.");
    }

    private static string ResolveLocationCode(string? requestedLocation, InventoryModuleSetup setup)
    {
        var candidate = string.IsNullOrWhiteSpace(requestedLocation)
            ? setup.DefaultLocationCode
            : requestedLocation;
        if (string.IsNullOrWhiteSpace(candidate))
        {
            if (setup.LocationMandatory)
                throw new ValidationDomainException("Location code is mandatory per Inventory Setup.");
            throw new ValidationDomainException("Location code is required.");
        }
        return Norm(candidate, "Location code");
    }

    internal static async Task<ItemLedgerEntry> PostInboundCoreAsync(
        BookDbContext db,
        CallerContext caller,
        InboundPostingInput input,
        CancellationToken ct)
    {
        var invSetup = await LoadRequiredInventorySetupAsync(db, ct);
        if (input.ExpectedCost && !invSetup.ExpectedCostPosting)
            throw new ValidationDomainException("Expected cost posting is disabled in Inventory Setup.");
        if (input.Quantity <= 0m)
            throw new ValidationDomainException("Inbound quantity must be positive.");
        if (input.UnitCost < 0m)
            throw new ValidationDomainException("Unit cost cannot be negative.");
        ValidateTracking(input.Item, input.LotNo, input.SerialNo, input.Quantity);

        var actualTotal = Math.Round(input.Quantity * input.UnitCost, 2, MidpointRounding.ToEven);
        var isStandard = input.Item.CostingMethod == CostingMethod.Standard && !input.ExpectedCost;
        var inventoryTotal = isStandard
            ? Math.Round(input.Quantity * input.Item.StandardCost, 2, MidpointRounding.ToEven)
            : actualTotal;
        var variance = isStandard ? actualTotal - inventoryTotal : 0m;
        var effectiveUnitCost = isStandard ? input.Item.StandardCost : input.UnitCost;

        int? txNo = input.SharedTransactionNo;
        if (input.PostToGl && invSetup.AutomaticCostPosting && (inventoryTotal != 0m || variance != 0m))
        {
            var lines = new List<PostingLineInput>();
            int ln = 10;
            if (input.ExpectedCost)
            {
                var expInv = input.Setup.ExpectedCostAccountId ?? input.Setup.InventoryAccountId;
                var expOff = input.Setup.ExpectedCostInterimAccountId ?? input.OffsetAccountId;
                lines.Add(new(ln, expInv, input.PostingDate, input.PostingDate, input.DocumentNo, inventoryTotal, input.Description, SourceCode: "INV", SystemCreated: true)); ln += 10;
                lines.Add(new(ln, expOff, input.PostingDate, input.PostingDate, input.DocumentNo, -inventoryTotal, input.Description, SourceCode: "INV", SystemCreated: true));
            }
            else
            {
                if (inventoryTotal != 0m)
                {
                    lines.Add(new(ln, input.Setup.InventoryAccountId, input.PostingDate, input.PostingDate, input.DocumentNo, inventoryTotal, input.Description, SourceCode: "INV", SystemCreated: true)); ln += 10;
                }
                if (variance != 0m)
                {
                    var varAcct = input.Setup.VarianceAccountId ?? input.Setup.AdjustmentAccountId;
                    lines.Add(new(ln, varAcct, input.PostingDate, input.PostingDate, input.DocumentNo, variance, $"Standard cost variance {input.Item.ItemNo}", SourceCode: "INV", SystemCreated: true)); ln += 10;
                }
                if (actualTotal != 0m)
                {
                    lines.Add(new(ln, input.OffsetAccountId, input.PostingDate, input.PostingDate, input.DocumentNo, -actualTotal, input.Description, SourceCode: "INV", SystemCreated: true));
                }
            }

            if (lines.Count > 0)
            {
                var posted = await GlPostingEngine.PostEntriesAsync(db, caller, lines, ct);
                txNo = posted.TransactionNo;
            }
        }

        var ileNo = await GlPostingEngine.NextSequenceAsync(db, "item_entry_no", 1, ct);
        var ile = new ItemLedgerEntry
        {
            EntryNo = ileNo,
            TransactionNo = txNo,
            ItemId = input.Item.Id,
            LocationCode = input.LocationCode,
            PostingDate = input.PostingDate,
            EntryType = input.EntryType,
            DocumentNo = input.DocumentNo,
            Description = input.Description,
            LotNo = input.LotNo,
            SerialNo = input.SerialNo,
            Quantity = input.Quantity,
            RemainingQuantity = input.Quantity,
            UnitCost = effectiveUnitCost,
            Open = true,
            CompletelyInvoiced = !input.ExpectedCost,
            CreatedBy = caller.Email
        };
        db.ItemLedgerEntries.Add(ile);
        await db.SaveChangesAsync(ct);

        db.ItemApplicationEntries.Add(new ItemApplicationEntry
        {
            ItemLedgerEntryId = ile.Id,
            InboundItemEntryId = ile.Id,
            OutboundItemEntryId = null,
            Quantity = input.Quantity,
            PostingDate = input.PostingDate
        });

        var veCount = variance != 0m ? 2 : 1;
        var veSeq = await GlPostingEngine.NextSequenceAsync(db, "value_entry_no", veCount, ct);
        db.ItemValueEntries.Add(new ItemValueEntry
        {
            EntryNo = veSeq,
            ItemLedgerEntryId = ile.Id,
            TransactionNo = txNo,
            ItemId = input.Item.Id,
            LocationCode = input.LocationCode,
            PostingDate = input.PostingDate,
            ValueEntryType = ValueEntryType.DirectCost,
            DocumentNo = input.DocumentNo,
            Description = input.Description,
            ValuedQuantity = input.Quantity,
            CostAmountActual = input.ExpectedCost ? 0m : inventoryTotal,
            CostAmountExpected = input.ExpectedCost ? inventoryTotal : 0m,
            CreatedBy = caller.Email
        });

        if (variance != 0m)
        {
            db.ItemValueEntries.Add(new ItemValueEntry
            {
                EntryNo = veSeq + 1,
                ItemLedgerEntryId = ile.Id,
                TransactionNo = txNo,
                ItemId = input.Item.Id,
                LocationCode = input.LocationCode,
                PostingDate = input.PostingDate,
                ValueEntryType = ValueEntryType.Variance,
                DocumentNo = input.DocumentNo,
                Description = $"Standard cost variance ({input.Item.ItemNo})",
                ValuedQuantity = 0m,
                CostAmountActual = 0m,
                CostAmountExpected = 0m,
                CreatedBy = caller.Email
            });
        }

        await db.SaveChangesAsync(ct);
        return ile;
    }

    internal static async Task<ItemLedgerEntry> PostOutboundCoreAsync(
        BookDbContext db,
        CallerContext caller,
        OutboundPostingInput input,
        CancellationToken ct)
    {
        var invSetup = await LoadRequiredInventorySetupAsync(db, ct);
        if (input.QuantityOut <= 0m)
            throw new ValidationDomainException("Outbound quantity must be positive.");
        ValidateTracking(input.Item, input.LotNo, input.SerialNo, input.QuantityOut);

        var layerQuery = db.ItemLedgerEntries
            .Where(x => x.ItemId == input.Item.Id && x.LocationCode == input.LocationCode && x.Open && x.RemainingQuantity > 0m && !x.Reversed);

        if (input.Item.CostingMethod == CostingMethod.Specific || input.Item.TrackingPolicy != TrackingPolicy.None)
        {
            if (!string.IsNullOrWhiteSpace(input.LotNo))
                layerQuery = layerQuery.Where(x => x.LotNo == input.LotNo);
            if (!string.IsNullOrWhiteSpace(input.SerialNo))
                layerQuery = layerQuery.Where(x => x.SerialNo == input.SerialNo);
        }

        var openLayers = await layerQuery
            .OrderBy(x => x.PostingDate).ThenBy(x => x.EntryNo)
            .ToListAsync(ct);

        var avail = openLayers.Sum(x => x.RemainingQuantity);
        var preventNeg = invSetup.PreventNegativeInventory || input.Item.PreventNegativeInventory;
        if (avail < input.QuantityOut && preventNeg)
            throw new ValidationDomainException($"Insufficient stock for '{input.Item.ItemNo}' at '{input.LocationCode}': available {avail}, requested {input.QuantityOut}.");

        // Compute weighted average before consuming layers when CostingMethod == Average.
        decimal averageUnitCost = 0m;
        if (input.Item.CostingMethod == CostingMethod.Average)
        {
            var agg = await db.ItemValueEntries.AsNoTracking()
                .Where(x => x.ItemId == input.Item.Id && x.LocationCode == input.LocationCode)
                .GroupBy(x => x.ItemId)
                .Select(g => new
                {
                    Qty = g.Sum(x => x.ValuedQuantity),
                    Val = g.Sum(x => x.CostAmountActual + x.CostAmountExpected)
                })
                .FirstOrDefaultAsync(ct);
            averageUnitCost = agg != null && agg.Qty > 0m ? agg.Val / agg.Qty : input.Item.StandardCost;
        }

        var left = input.QuantityOut;
        var fifoCost = 0m;
        var applications = new List<(int InboundEntryId, decimal TakeQty)>();

        foreach (var layer in openLayers)
        {
            if (left <= 0m) break;
            var take = Math.Min(left, layer.RemainingQuantity);
            layer.RemainingQuantity -= take;
            if (layer.RemainingQuantity == 0m) layer.Open = false;
            fifoCost += take * layer.UnitCost;
            applications.Add((layer.Id, take));
            left -= take;
        }

        if (left > 0m)
        {
            var fallbackUnitCost = input.Item.UnitCost > 0m ? input.Item.UnitCost : input.Item.StandardCost;
            fifoCost += left * fallbackUnitCost;
        }

        decimal rawCost = input.Item.CostingMethod switch
        {
            CostingMethod.Standard => input.QuantityOut * input.Item.StandardCost,
            CostingMethod.Average => input.QuantityOut * averageUnitCost,
            _ => fifoCost
        };

        var absTotalCost = Math.Round(rawCost, 2, MidpointRounding.ToEven);
        var totalCostSigned = -absTotalCost;
        var unitCost = input.QuantityOut > 0m ? Math.Round(absTotalCost / input.QuantityOut, 6, MidpointRounding.ToEven) : 0m;

        var glSetup = await db.GlSetups.AsNoTracking().FirstAsync(x => x.Id == 1, ct);
        await GlPostingEngine.ValidatePostingDateAsync(db, glSetup, input.PostingDate, false, ct);

        int? txNo = input.SharedTransactionNo;
        if (input.PostToGl && invSetup.AutomaticCostPosting && absTotalCost != 0m)
        {
            var posted = await GlPostingEngine.PostEntriesAsync(db, caller,
            [
                new PostingLineInput(10, input.OffsetAccountId, input.PostingDate, input.PostingDate, input.DocumentNo, absTotalCost, input.Description, SourceCode: "INV", SystemCreated: true),
                new PostingLineInput(20, input.Setup.InventoryAccountId, input.PostingDate, input.PostingDate, input.DocumentNo, -absTotalCost, input.Description, SourceCode: "INV", SystemCreated: true)
            ], ct);
            txNo = posted.TransactionNo;
        }

        var ileNo = await GlPostingEngine.NextSequenceAsync(db, "item_entry_no", 1, ct);
        var outIle = new ItemLedgerEntry
        {
            EntryNo = ileNo,
            TransactionNo = txNo,
            ItemId = input.Item.Id,
            LocationCode = input.LocationCode,
            PostingDate = input.PostingDate,
            EntryType = input.EntryType,
            DocumentNo = input.DocumentNo,
            Description = input.Description,
            LotNo = input.LotNo,
            SerialNo = input.SerialNo,
            Quantity = -input.QuantityOut,
            RemainingQuantity = left > 0m ? -left : 0m,
            UnitCost = unitCost,
            Open = left > 0m,
            CompletelyInvoiced = true,
            CreatedBy = caller.Email
        };
        db.ItemLedgerEntries.Add(outIle);
        await db.SaveChangesAsync(ct);

        foreach (var (inboundId, takeQty) in applications)
        {
            db.ItemApplicationEntries.Add(new ItemApplicationEntry
            {
                ItemLedgerEntryId = outIle.Id,
                InboundItemEntryId = inboundId,
                OutboundItemEntryId = outIle.Id,
                Quantity = -takeQty,
                PostingDate = input.PostingDate
            });
        }

        var veNo = await GlPostingEngine.NextSequenceAsync(db, "value_entry_no", 1, ct);
        db.ItemValueEntries.Add(new ItemValueEntry
        {
            EntryNo = veNo,
            ItemLedgerEntryId = outIle.Id,
            TransactionNo = txNo,
            ItemId = input.Item.Id,
            LocationCode = input.LocationCode,
            PostingDate = input.PostingDate,
            ValueEntryType = ValueEntryType.DirectCost,
            DocumentNo = input.DocumentNo,
            Description = input.Description,
            ValuedQuantity = -input.QuantityOut,
            CostAmountActual = totalCostSigned,
            CostAmountExpected = 0m,
            SalesAmountActual = input.SalesAmount,
            CreatedBy = caller.Email
        });
        await db.SaveChangesAsync(ct);
        return outIle;
    }

    // =========================================================================
    // Phase I2: Adjust Cost Engine (BC Codeunit 5895 / Rust adjust.rs)
    // =========================================================================

    public Task<AdjustCostResult> AdjustCostAsync(CallerContext caller, AdjustCostRequest req, CancellationToken ct = default)
    {
        return factory.WriteBookAsync(caller, lockBook: true,
            db => AdjustCostCoreAsync(db, caller, req.ItemId, req.PostingDate, ct), ct);
    }

    private static async Task<AdjustCostResult> AdjustCostCoreAsync(
        BookDbContext db,
        CallerContext caller,
        int? itemId,
        DateOnly postingDate,
        CancellationToken ct)
    {
        var itemsQuery = db.Items.AsNoTracking().Where(x => x.CostingMethod != CostingMethod.Standard);
        if (itemId.HasValue) itemsQuery = itemsQuery.Where(x => x.Id == itemId.Value);
        var items = await itemsQuery.ToDictionaryAsync(x => x.Id, ct);
        if (items.Count == 0)
            return new AdjustCostResult(0, 0m, 0);

        var itemIds = items.Keys.ToHashSet();
        var setups = await db.InventoryPostingSetups.AsNoTracking().ToListAsync(ct);
        var setupMap = setups.ToDictionary(x => (x.LocationCode, x.InventoryPostingGroupCode));

        int totalAdjusted = 0;
        decimal totalDelta = 0m;
        int passes = 0;

        for (int pass = 1; pass <= 10; pass++)
        {
            passes = pass;
            bool anyChangeInPass = false;

            var iles = await db.ItemLedgerEntries
                .Where(x => itemIds.Contains(x.ItemId) && !x.Reversed)
                .ToListAsync(ct);
            var ileById = iles.ToDictionary(x => x.Id);

            var allValues = await db.ItemValueEntries.AsNoTracking()
                .Where(x => itemIds.Contains(x.ItemId) && !x.Reversed)
                .GroupBy(x => x.ItemLedgerEntryId)
                .Select(g => new
                {
                    IleId = g.Key,
                    TotalCost = g.Sum(x => x.CostAmountActual + x.CostAmountExpected)
                })
                .ToDictionaryAsync(x => x.IleId, x => x.TotalCost, ct);

            var outboundApps = await db.ItemApplicationEntries.AsNoTracking()
                .Where(x => x.OutboundItemEntryId != null && ileById.Keys.Contains(x.OutboundItemEntryId.Value))
                .ToListAsync(ct);

            var appsByOutbound = outboundApps.GroupBy(x => x.OutboundItemEntryId!.Value);

            foreach (var grp in appsByOutbound)
            {
                if (!ileById.TryGetValue(grp.Key, out var outIle)) continue;
                var absOutQty = Math.Abs(outIle.Quantity);
                if (absOutQty <= 0m) continue;

                decimal expectedOutCost = 0m;
                foreach (var app in grp)
                {
                    if (!ileById.TryGetValue(app.InboundItemEntryId, out var inIle) || inIle.Quantity <= 0m) continue;
                    var inTotal = allValues.GetValueOrDefault(inIle.Id, 0m);
                    var inUnitCost = inTotal / inIle.Quantity;
                    expectedOutCost += Math.Abs(app.Quantity) * inUnitCost;
                }

                expectedOutCost = Math.Round(expectedOutCost, 2, MidpointRounding.ToEven);
                var currentOutCost = -allValues.GetValueOrDefault(outIle.Id, 0m);
                var delta = Math.Round(expectedOutCost - currentOutCost, 2, MidpointRounding.ToEven);

                if (Math.Abs(delta) < 0.01m) continue;

                var item = items[outIle.ItemId];
                var docNo = await FoundationService.AllocateNextNoAsync(db, "INV-CADJ", postingDate, ct);
                var desc = $"Adjust cost {item.ItemNo} ({outIle.DocumentNo})";

                int? txNo = null;
                if (outIle.EntryType != ItemLedgerEntryType.Transfer &&
                    setupMap.TryGetValue((outIle.LocationCode, item.InventoryPostingGroupCode), out var setup))
                {
                    var offsetAcct = outIle.EntryType == ItemLedgerEntryType.NegativeAdjmt
                        ? setup.AdjustmentAccountId
                        : setup.CogsAccountId;
                    var posted = await GlPostingEngine.PostEntriesAsync(db, caller,
                    [
                        new PostingLineInput(10, offsetAcct, postingDate, postingDate, docNo, delta, desc, SourceCode: "INV", SystemCreated: true),
                        new PostingLineInput(20, setup.InventoryAccountId, postingDate, postingDate, docNo, -delta, desc, SourceCode: "INV", SystemCreated: true)
                    ], ct);
                    txNo = posted.TransactionNo;
                }

                var veNo = await GlPostingEngine.NextSequenceAsync(db, "value_entry_no", 1, ct);
                db.ItemValueEntries.Add(new ItemValueEntry
                {
                    EntryNo = veNo,
                    ItemLedgerEntryId = outIle.Id,
                    TransactionNo = txNo,
                    ItemId = outIle.ItemId,
                    LocationCode = outIle.LocationCode,
                    PostingDate = postingDate,
                    ValueEntryType = ValueEntryType.DirectCost,
                    DocumentNo = docNo,
                    Description = desc,
                    ValuedQuantity = 0m,
                    CostAmountActual = -delta,
                    CostAmountExpected = 0m,
                    CreatedBy = caller.Email
                });

                outIle.UnitCost = Math.Round(expectedOutCost / absOutQty, 6, MidpointRounding.ToEven);
                totalAdjusted++;
                totalDelta += delta;
                anyChangeInPass = true;
            }

            if (anyChangeInPass)
                await db.SaveChangesAsync(ct);
            else
                break;
        }

        return new AdjustCostResult(totalAdjusted, totalDelta, passes);
    }

    // =========================================================================
    // Phase I3: Revaluation & Landed Cost (Item Charges)
    // =========================================================================

    public Task<ItemValueEntry> RevalueEntryAsync(CallerContext caller, RevalueItemEntryRequest req, CancellationToken ct = default)
    {
        if (!req.NewUnitCost.HasValue && !req.RevaluationAmount.HasValue)
            throw new ValidationDomainException("Either NewUnitCost or RevaluationAmount must be provided.");

        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var ile = await db.ItemLedgerEntries.FirstOrDefaultAsync(x => x.Id == req.ItemLedgerEntryId, ct)
                ?? throw new NotFoundDomainException($"Item ledger entry #{req.ItemLedgerEntryId} not found.");
            if (ile.Reversed)
                throw new ConflictDomainException($"Item ledger entry #{ile.EntryNo} is reversed.");
            if (ile.Quantity <= 0m)
                throw new ValidationDomainException("Only inbound item ledger entries can be revalued.");
            if (ile.RemainingQuantity <= 0m)
                throw new ValidationDomainException($"Item ledger entry #{ile.EntryNo} has no remaining quantity to revalue.");

            var (item, setup) = await LoadItemAndSetupAsync(db, ile.ItemId, ile.LocationCode, ct);
            var currentTotal = await db.ItemValueEntries.AsNoTracking()
                .Where(x => x.ItemLedgerEntryId == ile.Id && !x.Reversed)
                .SumAsync(x => x.CostAmountActual + x.CostAmountExpected, ct);
            var currentUnitCost = currentTotal / ile.Quantity;

            decimal delta;
            if (req.RevaluationAmount.HasValue)
            {
                delta = Math.Round(req.RevaluationAmount.Value, 2, MidpointRounding.ToEven);
            }
            else
            {
                if (req.NewUnitCost!.Value < 0m)
                    throw new ValidationDomainException("New unit cost cannot be negative.");
                delta = Math.Round((req.NewUnitCost.Value - currentUnitCost) * ile.RemainingQuantity, 2, MidpointRounding.ToEven);
            }

            if (delta == 0m)
                throw new ValidationDomainException("Revaluation delta is zero.");

            var docNo = string.IsNullOrWhiteSpace(req.DocumentNo)
                ? await FoundationService.AllocateNextNoAsync(db, "INV-REV", req.PostingDate, ct)
                : req.DocumentNo.Trim();
            var desc = string.IsNullOrWhiteSpace(req.Description) ? $"Revalue {item.ItemNo} (#{ile.EntryNo})" : req.Description.Trim();

            var posted = await GlPostingEngine.PostEntriesAsync(db, caller,
            [
                new PostingLineInput(10, setup.InventoryAccountId, req.PostingDate, req.PostingDate, docNo, delta, desc, SourceCode: "INV", SystemCreated: true),
                new PostingLineInput(20, setup.AdjustmentAccountId, req.PostingDate, req.PostingDate, docNo, -delta, desc, SourceCode: "INV", SystemCreated: true)
            ], ct);

            var veNo = await GlPostingEngine.NextSequenceAsync(db, "value_entry_no", 1, ct);
            var ve = new ItemValueEntry
            {
                EntryNo = veNo,
                ItemLedgerEntryId = ile.Id,
                TransactionNo = posted.TransactionNo,
                ItemId = ile.ItemId,
                LocationCode = ile.LocationCode,
                PostingDate = req.PostingDate,
                ValueEntryType = ValueEntryType.Revaluation,
                DocumentNo = docNo,
                Description = desc,
                ValuedQuantity = 0m,
                CostAmountActual = delta,
                CostAmountExpected = 0m,
                CreatedBy = caller.Email
            };
            db.ItemValueEntries.Add(ve);

            ile.UnitCost = Math.Round((currentTotal + delta) / ile.Quantity, 6, MidpointRounding.ToEven);
            await db.SaveChangesAsync(ct);

            await AdjustCostCoreAsync(db, caller, ile.ItemId, req.PostingDate, ct);
            return ve;
        }, ct);
    }

    internal static async Task<PreparedItemChargeAllocation> PrepareItemChargeAllocationInTxAsync(
        BookDbContext db,
        IReadOnlyList<int> targetItemLedgerEntryIds,
        LandedCostAllocationMethod method,
        decimal signedChargeAmount,
        DateOnly postingDate,
        CancellationToken ct)
    {
        if (signedChargeAmount == 0m)
            throw new ValidationDomainException("Item charge amount cannot be zero.");
        var targetIds = targetItemLedgerEntryIds.Distinct().ToList();
        if (targetIds.Count == 0)
            throw new ValidationDomainException("At least one target inbound item ledger entry ID is required.");

        var targets = await db.ItemLedgerEntries
            .Where(x => targetIds.Contains(x.Id))
            .OrderBy(x => x.EntryNo)
            .ToListAsync(ct);

        if (targets.Count != targetIds.Count)
            throw new NotFoundDomainException("One or more target item ledger entries were not found.");
        if (targets.Any(x => x.Reversed || x.Quantity <= 0m))
            throw new ValidationDomainException("All item charge targets must be non-reversed inbound item ledger entries.");

        foreach (var t in targets)
        {
            if (postingDate < t.PostingDate)
                throw new ValidationDomainException(
                    $"Item charge posting date ({postingDate:yyyy-MM-dd}) cannot precede target entry {t.EntryNo} posting date ({t.PostingDate:yyyy-MM-dd}).");
        }

        var items = await db.Items.AsNoTracking()
            .Where(x => targets.Select(t => t.ItemId).Distinct().Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, ct);
        foreach (var t in targets)
        {
            if (!items.TryGetValue(t.ItemId, out var it) || it.Type != ItemType.Inventory)
                throw new ValidationDomainException($"Target entry {t.EntryNo} does not reference an inventory item and cannot receive item charges.");
        }

        var existingTotals = await db.ItemValueEntries.AsNoTracking()
            .Where(x => targetIds.Contains(x.ItemLedgerEntryId) && !x.Reversed && x.ValueEntryType == ValueEntryType.DirectCost)
            .GroupBy(x => x.ItemLedgerEntryId)
            .Select(g => new { g.Key, Total = g.Sum(x => x.CostAmountActual + x.CostAmountExpected) })
            .ToDictionaryAsync(x => x.Key, x => x.Total, ct);

        var weights = new List<decimal>(targets.Count);
        foreach (var t in targets)
        {
            weights.Add(method switch
            {
                LandedCostAllocationMethod.Quantity => t.Quantity,
                LandedCostAllocationMethod.Amount => Math.Max(0m, existingTotals.GetValueOrDefault(t.Id, t.Quantity * t.UnitCost)),
                LandedCostAllocationMethod.Equal => 1m,
                _ => t.Quantity
            });
        }
        var weightSum = weights.Sum();
        if (weightSum <= 0m)
            throw new ValidationDomainException("Allocation basis sum is zero; choose Equal or Quantity allocation.");

        var setups = await db.InventoryPostingSetups.AsNoTracking().ToListAsync(ct);
        var setupMap = setups.ToDictionary(x => (x.LocationCode, x.InventoryPostingGroupCode));

        var lines = new List<PreparedItemChargeLine>(targets.Count);
        decimal running = 0m;
        for (int i = 0; i < targets.Count; i++)
        {
            var t = targets[i];
            var item = items[t.ItemId];
            if (!setupMap.TryGetValue((t.LocationCode, item.InventoryPostingGroupCode), out var setup))
                throw new NotFoundDomainException($"Inventory posting setup ({t.LocationCode}, {item.InventoryPostingGroupCode}) not found.");

            var alloc = i == targets.Count - 1
                ? Math.Round(signedChargeAmount - running, 2, MidpointRounding.ToEven)
                : Math.Round(signedChargeAmount * (weights[i] / weightSum), 2, MidpointRounding.ToEven);
            if (i < targets.Count - 1) running += alloc;

            var isStandard = item.CostingMethod == CostingMethod.Standard;
            var existingTotal = existingTotals.GetValueOrDefault(t.Id, 0m);
            if (!isStandard && existingTotal + alloc < 0m)
                throw new ValidationDomainException(
                    $"Item charge credit ({alloc:N2}) would reduce target entry {t.EntryNo} ({item.ItemNo}) cost below zero.");

            var glAcctId = isStandard
                ? (setup.VarianceAccountId ?? setup.AdjustmentAccountId)
                : setup.InventoryAccountId;

            lines.Add(new PreparedItemChargeLine(t, glAcctId, item.ItemNo, alloc, existingTotal, isStandard));
        }

        return new PreparedItemChargeAllocation(lines, method);
    }

    internal static async Task<int> CommitItemChargeAllocationInTxAsync(
        BookDbContext db,
        CallerContext caller,
        PreparedItemChargeAllocation prep,
        int transactionNo,
        DateOnly postingDate,
        string documentNo,
        string description,
        bool runAdjustCost,
        CancellationToken ct)
    {
        var veSeq = await GlPostingEngine.NextSequenceAsync(db, "value_entry_no", prep.Lines.Count, ct);
        for (int i = 0; i < prep.Lines.Count; i++)
        {
            var l = prep.Lines[i];
            db.ItemValueEntries.Add(new ItemValueEntry
            {
                EntryNo = veSeq + i,
                ItemLedgerEntryId = l.Target.Id,
                TransactionNo = transactionNo,
                ItemId = l.Target.ItemId,
                LocationCode = l.Target.LocationCode,
                PostingDate = postingDate,
                ValueEntryType = l.IsStandardCost ? ValueEntryType.Variance : ValueEntryType.DirectCost,
                DocumentNo = documentNo,
                Description = description,
                ValuedQuantity = 0m,
                CostAmountActual = l.AllocatedAmount,
                CostAmountExpected = 0m,
                CreatedBy = caller.Email
            });

            if (!l.IsStandardCost)
            {
                var newTotal = l.ExistingTotal + l.AllocatedAmount;
                l.Target.UnitCost = Math.Round(newTotal / l.Target.Quantity, 6, MidpointRounding.ToEven);
            }
        }

        await db.SaveChangesAsync(ct);

        int outboundAdjusted = 0;
        if (runAdjustCost)
        {
            foreach (var itemId in prep.Lines.Where(x => !x.IsStandardCost).Select(x => x.Target.ItemId).Distinct())
            {
                var adj = await AdjustCostCoreAsync(db, caller, itemId, postingDate, ct);
                outboundAdjusted += adj.AdjustedEntriesCount;
            }
        }
        return outboundAdjusted;
    }

    public Task<AllocateLandedCostResult> AllocateLandedCostAsync(CallerContext caller, AllocateLandedCostRequest req, CancellationToken ct = default) =>
        factory.WriteBookAsync(caller, lockBook: true,
            async db => (await AllocateLandedCostCoreAsync(db, caller, req, ct)).Result, ct);

    /// <summary>Runs the same posting as <see cref="AllocateLandedCostAsync"/> and rolls it back, returning the G/L entries it would create.</summary>
    public Task<PostedBatchResult> PreviewAllocateLandedCostAsync(CallerContext caller, AllocateLandedCostRequest req, CancellationToken ct = default)
    {
        FoundationService.EnsureWritable(caller);
        return factory.PreviewBookAsync(caller.BookSchema,
            async db => (await AllocateLandedCostCoreAsync(db, caller, req, ct)).Posted, ct);
    }

    private static async Task<(AllocateLandedCostResult Result, PostedBatchResult Posted)> AllocateLandedCostCoreAsync(
        BookDbContext db, CallerContext caller, AllocateLandedCostRequest req, CancellationToken ct)
    {
        if (req.TotalChargeAmount <= 0m)
            throw new ValidationDomainException("Total landed cost charge must be positive.");
        if (req.TargetItemLedgerEntryIds == null || req.TargetItemLedgerEntryIds.Count == 0)
            throw new ValidationDomainException("At least one target inbound item ledger entry ID is required.");

        var targetIds = req.TargetItemLedgerEntryIds.Distinct().ToList();
        var targets = await db.ItemLedgerEntries
            .Where(x => targetIds.Contains(x.Id))
            .OrderBy(x => x.EntryNo)
            .ToListAsync(ct);

        if (targets.Count != targetIds.Count)
            throw new NotFoundDomainException("One or more target item ledger entries were not found.");
        if (targets.Any(x => x.Reversed || x.Quantity <= 0m))
            throw new ValidationDomainException("All landed cost targets must be non-reversed inbound item ledger entries.");

        var existingTotals = await db.ItemValueEntries.AsNoTracking()
            .Where(x => targetIds.Contains(x.ItemLedgerEntryId) && !x.Reversed)
            .GroupBy(x => x.ItemLedgerEntryId)
            .Select(g => new { g.Key, Total = g.Sum(x => x.CostAmountActual + x.CostAmountExpected) })
            .ToDictionaryAsync(x => x.Key, x => x.Total, ct);

        // Compute allocation weights.
        var weights = new List<decimal>(targets.Count);
        foreach (var t in targets)
        {
            weights.Add(req.AllocationMethod switch
            {
                LandedCostAllocationMethod.Quantity => t.Quantity,
                LandedCostAllocationMethod.Amount => Math.Max(0m, existingTotals.GetValueOrDefault(t.Id, t.Quantity * t.UnitCost)),
                LandedCostAllocationMethod.Equal => 1m,
                _ => t.Quantity
            });
        }
        var weightSum = weights.Sum();
        if (weightSum <= 0m)
            throw new ValidationDomainException("Allocation basis sum is zero; choose Equal or Quantity allocation.");

        var docNo = string.IsNullOrWhiteSpace(req.DocumentNo)
            ? await FoundationService.AllocateNextNoAsync(db, "INV-LC", req.PostingDate, ct)
            : req.DocumentNo.Trim();
        var desc = string.IsNullOrWhiteSpace(req.Description) ? $"Landed cost ({req.AllocationMethod})" : req.Description.Trim();

        var items = await db.Items.AsNoTracking()
            .Where(x => targets.Select(t => t.ItemId).Distinct().Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, ct);
        var setups = await db.InventoryPostingSetups.AsNoTracking().ToListAsync(ct);
        var setupMap = setups.ToDictionary(x => (x.LocationCode, x.InventoryPostingGroupCode));

        var allocations = new decimal[targets.Count];
        decimal running = 0m;
        for (int i = 0; i < targets.Count; i++)
        {
            if (i == targets.Count - 1)
                allocations[i] = Math.Round(req.TotalChargeAmount - running, 2, MidpointRounding.ToEven);
            else
            {
                allocations[i] = Math.Round(req.TotalChargeAmount * (weights[i] / weightSum), 2, MidpointRounding.ToEven);
                running += allocations[i];
            }
        }

        var glLines = new List<PostingLineInput>();
        int ln = 10;
        for (int i = 0; i < targets.Count; i++)
        {
            if (allocations[i] == 0m) continue;
            var t = targets[i];
            var item = items[t.ItemId];
            if (!setupMap.TryGetValue((t.LocationCode, item.InventoryPostingGroupCode), out var setup))
                throw new NotFoundDomainException($"Inventory posting setup ({t.LocationCode}, {item.InventoryPostingGroupCode}) not found.");
            glLines.Add(new(ln, setup.InventoryAccountId, req.PostingDate, req.PostingDate, docNo, allocations[i], $"{desc} - {item.ItemNo}", SourceCode: "INV", SystemCreated: true));
            ln += 10;
        }
        glLines.Add(new(ln, req.OffsetAccountId, req.PostingDate, req.PostingDate, docNo, -req.TotalChargeAmount, desc, SourceCode: "INV", SystemCreated: true));

        var posted = await GlPostingEngine.PostEntriesAsync(db, caller, glLines, ct);
        var veSeq = await GlPostingEngine.NextSequenceAsync(db, "value_entry_no", targets.Count, ct);

        for (int i = 0; i < targets.Count; i++)
        {
            var t = targets[i];
            var alloc = allocations[i];
            db.ItemValueEntries.Add(new ItemValueEntry
            {
                EntryNo = veSeq + i,
                ItemLedgerEntryId = t.Id,
                TransactionNo = posted.TransactionNo,
                ItemId = t.ItemId,
                LocationCode = t.LocationCode,
                PostingDate = req.PostingDate,
                ValueEntryType = ValueEntryType.DirectCost,
                DocumentNo = docNo,
                Description = desc,
                ValuedQuantity = 0m,
                CostAmountActual = alloc,
                CostAmountExpected = 0m,
                CreatedBy = caller.Email
            });

            var newTotal = existingTotals.GetValueOrDefault(t.Id, 0m) + alloc;
            t.UnitCost = Math.Round(newTotal / t.Quantity, 6, MidpointRounding.ToEven);
        }

        await db.SaveChangesAsync(ct);

        int outboundAdjusted = 0;
        foreach (var itemId in targets.Select(t => t.ItemId).Distinct())
        {
            var adj = await AdjustCostCoreAsync(db, caller, itemId, req.PostingDate, ct);
            outboundAdjusted += adj.AdjustedEntriesCount;
        }

        return (new AllocateLandedCostResult(docNo, req.TotalChargeAmount, targets.Count, outboundAdjusted), posted);
    }

    // =========================================================================
    // Phase I4: Strict Inventory Transaction Reversal
    // =========================================================================

    public Task<PostedBatchResult> ReverseInventoryTransactionAsync(CallerContext caller, ReverseInventoryTransactionRequest req, CancellationToken ct = default)
    {
        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var iles = await db.ItemLedgerEntries
                .Where(x => x.TransactionNo == req.TransactionNo && !x.Reversed)
                .OrderBy(x => x.EntryNo)
                .ToListAsync(ct);
            var ves = await db.ItemValueEntries
                .Where(x => x.TransactionNo == req.TransactionNo && !x.Reversed)
                .OrderBy(x => x.EntryNo)
                .ToListAsync(ct);

            if (iles.Count == 0 && ves.Count == 0)
                throw new NotFoundDomainException($"No unreversed inventory entries found for transaction #{req.TransactionNo}.");

            // Strict guard: inbound layers already partially/fully applied to outbound entries cannot be reversed.
            foreach (var ile in iles.Where(x => x.Quantity > 0m))
            {
                if (ile.RemainingQuantity < ile.Quantity)
                    throw new ConflictDomainException($"Inbound item entry #{ile.EntryNo} has already been consumed/applied (remaining {ile.RemainingQuantity} of {ile.Quantity}); reverse outbound entries first.");
            }

            var revResult = await GlReversalService.ReverseCoreAsync(db, caller, req.TransactionNo, req.ReversalDate, req.ReasonCode, ct);
            var revDate = req.ReversalDate ?? (iles.Count > 0 ? iles[0].PostingDate : ves[0].PostingDate);

            // Restore consumed inbound layers if reversing outbound entries.
            var outIds = iles.Where(x => x.Quantity < 0m).Select(x => x.Id).ToList();
            if (outIds.Count > 0)
            {
                var apps = await db.ItemApplicationEntries
                    .Where(x => x.OutboundItemEntryId != null && outIds.Contains(x.OutboundItemEntryId.Value))
                    .ToListAsync(ct);
                var inboundIds = apps.Select(a => a.InboundItemEntryId).Distinct().ToList();
                var inbounds = await db.ItemLedgerEntries.Where(x => inboundIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, ct);

                foreach (var app in apps)
                {
                    if (inbounds.TryGetValue(app.InboundItemEntryId, out var inLayer))
                    {
                        inLayer.RemainingQuantity += Math.Abs(app.Quantity);
                        if (inLayer.RemainingQuantity > 0m) inLayer.Open = true;
                    }
                    db.ItemApplicationEntries.Add(new ItemApplicationEntry
                    {
                        ItemLedgerEntryId = app.ItemLedgerEntryId,
                        InboundItemEntryId = app.InboundItemEntryId,
                        OutboundItemEntryId = app.OutboundItemEntryId,
                        Quantity = -app.Quantity,
                        PostingDate = revDate
                    });
                }
            }

            foreach (var ile in iles)
            {
                ile.Reversed = true;
                ile.ReversedByTransactionNo = revResult.TransactionNo;
                ile.RemainingQuantity = 0m;
                ile.Open = false;
            }

            if (ves.Count > 0)
            {
                var veSeq = await GlPostingEngine.NextSequenceAsync(db, "value_entry_no", ves.Count, ct);
                for (int i = 0; i < ves.Count; i++)
                {
                    var orig = ves[i];
                    orig.Reversed = true;
                    orig.ReversedByTransactionNo = revResult.TransactionNo;
                    db.ItemValueEntries.Add(new ItemValueEntry
                    {
                        EntryNo = veSeq + i,
                        ItemLedgerEntryId = orig.ItemLedgerEntryId,
                        TransactionNo = revResult.TransactionNo,
                        ItemId = orig.ItemId,
                        LocationCode = orig.LocationCode,
                        PostingDate = revDate,
                        ValueEntryType = orig.ValueEntryType,
                        DocumentNo = $"REV-{orig.DocumentNo}",
                        Description = $"Reversal of {orig.DocumentNo}",
                        ValuedQuantity = -orig.ValuedQuantity,
                        CostAmountActual = -orig.CostAmountActual,
                        CostAmountExpected = -orig.CostAmountExpected,
                        SalesAmountActual = -orig.SalesAmountActual,
                        Reversed = true,
                        ReversedByTransactionNo = orig.TransactionNo,
                        CreatedBy = caller.Email
                    });
                }
            }

            await db.SaveChangesAsync(ct);
            return revResult;
        }, ct);
    }

    // =========================================================================
    // Internal Transfer Core (used by L4 Wms)
    // =========================================================================

    internal Task<bool> PostTransferCoreAsync(
        CallerContext caller,
        int itemId,
        string fromLocationCode,
        string toLocationCode,
        DateOnly postingDate,
        decimal quantity,
        string? documentNo = null,
        string description = "",
        CancellationToken ct = default)
        => PostTransferInternalAsync(caller, new PostInventoryTransferRequest(itemId, fromLocationCode, toLocationCode, postingDate, quantity, documentNo, description), ct);

    private Task<bool> PostTransferInternalAsync(CallerContext caller, PostInventoryTransferRequest req, CancellationToken ct = default)
    {
        if (req.Quantity <= 0m)
            throw new ValidationDomainException("Transfer quantity must be positive.");
        var fromLoc = Norm(req.FromLocationCode, "From location");
        var toLoc = Norm(req.ToLocationCode, "To location");
        if (fromLoc == toLoc)
            throw new ValidationDomainException("Source and destination locations must be different.");

        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var item = await db.Items.AsNoTracking().FirstOrDefaultAsync(x => x.Id == req.ItemId, ct)
                ?? throw new NotFoundDomainException($"Item #{req.ItemId} not found.");
            var docNo = string.IsNullOrWhiteSpace(req.DocumentNo)
                ? await FoundationService.AllocateNextNoAsync(db, "INV-TRF", req.PostingDate, ct)
                : req.DocumentNo.Trim();
            var desc = string.IsNullOrWhiteSpace(req.Description) ? $"Transfer {item.ItemNo} {fromLoc} -> {toLoc}" : req.Description.Trim();

            var fromSetup = await db.InventoryPostingSetups.AsNoTracking()
                .FirstOrDefaultAsync(x => x.LocationCode == fromLoc && x.InventoryPostingGroupCode == item.InventoryPostingGroupCode, ct);
            var toSetup = await db.InventoryPostingSetups.AsNoTracking()
                .FirstOrDefaultAsync(x => x.LocationCode == toLoc && x.InventoryPostingGroupCode == item.InventoryPostingGroupCode, ct);

            var dummySetup = new InventoryPostingSetup { LocationCode = fromLoc, InventoryPostingGroupCode = item.InventoryPostingGroupCode };
            var outIle = await PostOutboundCoreAsync(db, caller, new OutboundPostingInput(
                item, fromSetup ?? dummySetup, fromLoc, req.PostingDate, ItemLedgerEntryType.Transfer,
                docNo, desc, req.Quantity, 0, SalesAmount: 0m, req.LotNo.Trim(), req.SerialNo.Trim(), PostToGl: false), ct);

            await PostInboundCoreAsync(db, caller, new InboundPostingInput(
                item, toSetup ?? dummySetup, toLoc, req.PostingDate, ItemLedgerEntryType.Transfer,
                docNo, desc, req.Quantity, outIle.UnitCost, 0, ExpectedCost: false, req.LotNo.Trim(), req.SerialNo.Trim(), PostToGl: false), ct);

            return true;
        }, ct);
    }

    internal static async Task<(Item Item, InventoryPostingSetup Setup)> LoadItemAndSetupAsync(
        BookDbContext db,
        int itemId,
        string locationCode,
        CancellationToken ct)
    {
        var item = await db.Items.AsNoTracking().FirstOrDefaultAsync(x => x.Id == itemId, ct)
            ?? throw new NotFoundDomainException($"Item #{itemId} not found.");
        if (item.Blocked)
            throw new ValidationDomainException($"Item '{item.ItemNo}' is blocked.");
        var setup = await db.InventoryPostingSetups.AsNoTracking()
            .FirstOrDefaultAsync(x => x.LocationCode == locationCode && x.InventoryPostingGroupCode == item.InventoryPostingGroupCode, ct);
        if (setup == null && locationCode != "*")
        {
            setup = await db.InventoryPostingSetups.AsNoTracking()
                .FirstOrDefaultAsync(x => x.LocationCode == "*" && x.InventoryPostingGroupCode == item.InventoryPostingGroupCode, ct);
            if (setup != null)
                setup.LocationCode = locationCode;
        }
        if (setup == null)
            throw new NotFoundDomainException($"Inventory posting setup ({locationCode}, {item.InventoryPostingGroupCode}) not found (and no wildcard '*' setup exists).");
        return (item, setup);
    }

    internal static async Task ReverseEntriesInTxAsync(
        BookDbContext db,
        CallerContext caller,
        int originalTransactionNo,
        int reversalTransactionNo,
        DateOnly revDate,
        CancellationToken ct)
    {
        var iles = await db.ItemLedgerEntries
            .Where(x => x.TransactionNo == originalTransactionNo && !x.Reversed)
            .OrderBy(x => x.EntryNo)
            .ToListAsync(ct);
        var ves = await db.ItemValueEntries
            .Where(x => x.TransactionNo == originalTransactionNo && !x.Reversed)
            .OrderBy(x => x.EntryNo)
            .ToListAsync(ct);
        if (iles.Count == 0 && ves.Count == 0) return;

        foreach (var ile in iles.Where(x => x.Quantity > 0m))
        {
            if (ile.RemainingQuantity < ile.Quantity)
                throw new ConflictDomainException($"Inbound item entry #{ile.EntryNo} has already been consumed/applied (remaining {ile.RemainingQuantity} of {ile.Quantity}); reverse outbound entries first.");
        }

        var outIds = iles.Where(x => x.Quantity < 0m).Select(x => x.Id).ToList();
        if (outIds.Count > 0)
        {
            var apps = await db.ItemApplicationEntries
                .Where(x => x.OutboundItemEntryId != null && outIds.Contains(x.OutboundItemEntryId.Value))
                .ToListAsync(ct);
            var inboundIds = apps.Select(a => a.InboundItemEntryId).Distinct().ToList();
            var inbounds = await db.ItemLedgerEntries.Where(x => inboundIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, ct);

            foreach (var app in apps)
            {
                if (inbounds.TryGetValue(app.InboundItemEntryId, out var inLayer))
                {
                    inLayer.RemainingQuantity += Math.Abs(app.Quantity);
                    if (inLayer.RemainingQuantity > 0m) inLayer.Open = true;
                }
            }
            db.ItemApplicationEntries.RemoveRange(apps);
        }

        foreach (var ile in iles)
        {
            ile.Reversed = true;
            ile.ReversedByTransactionNo = reversalTransactionNo;
            ile.RemainingQuantity = 0m;
            ile.Open = false;
        }

        if (ves.Count > 0)
        {
            var veSeq = await GlPostingEngine.NextSequenceAsync(db, "value_entry_no", ves.Count, ct);
            for (int i = 0; i < ves.Count; i++)
            {
                var orig = ves[i];
                orig.Reversed = true;
                orig.ReversedByTransactionNo = reversalTransactionNo;
                db.ItemValueEntries.Add(new ItemValueEntry
                {
                    EntryNo = veSeq + i,
                    ItemLedgerEntryId = orig.ItemLedgerEntryId,
                    TransactionNo = reversalTransactionNo,
                    ItemId = orig.ItemId,
                    LocationCode = orig.LocationCode,
                    PostingDate = revDate,
                    ValueEntryType = orig.ValueEntryType,
                    DocumentNo = $"REV-{orig.DocumentNo}",
                    Description = $"Reversal of {orig.DocumentNo}",
                    ValuedQuantity = -orig.ValuedQuantity,
                    CostAmountActual = -orig.CostAmountActual,
                    CostAmountExpected = -orig.CostAmountExpected,
                    SalesAmountActual = -orig.SalesAmountActual,
                    Reversed = true,
                    ReversedByTransactionNo = orig.TransactionNo,
                    CreatedBy = caller.Email
                });
            }

            // If reversing value entries on non-reversed inbound layers (e.g., Item Charge invoice reversal),
            // recalculate inbound UnitCost and run Adjust Cost so outbound COGS reflects the reversed landed cost.
            var reversedIleIds = iles.Select(x => x.Id).ToHashSet();
            var affectedInboundIds = ves.Select(v => v.ItemLedgerEntryId)
                .Where(id => !reversedIleIds.Contains(id))
                .Distinct()
                .ToList();
            if (affectedInboundIds.Count > 0)
            {
                await db.SaveChangesAsync(ct);
                var affectedInbounds = await db.ItemLedgerEntries
                    .Where(x => affectedInboundIds.Contains(x.Id) && !x.Reversed && x.Quantity > 0m)
                    .ToListAsync(ct);
                if (affectedInbounds.Count > 0)
                {
                    var affectedItemIds = affectedInbounds.Select(x => x.ItemId).Distinct().ToList();
                    var itemCostingMap = await db.Items.AsNoTracking()
                        .Where(x => affectedItemIds.Contains(x.Id))
                        .ToDictionaryAsync(x => x.Id, x => x.CostingMethod, ct);
                    var nonStandardInbounds = affectedInbounds
                        .Where(inb => itemCostingMap.GetValueOrDefault(inb.ItemId) != CostingMethod.Standard)
                        .ToList();
                    if (nonStandardInbounds.Count > 0)
                    {
                        var nsIds = nonStandardInbounds.Select(x => x.Id).ToList();
                        var updatedTotals = await db.ItemValueEntries.AsNoTracking()
                            .Where(x => nsIds.Contains(x.ItemLedgerEntryId) && !x.Reversed && x.ValueEntryType == ValueEntryType.DirectCost)
                            .GroupBy(x => x.ItemLedgerEntryId)
                            .Select(g => new { g.Key, Total = g.Sum(x => x.CostAmountActual + x.CostAmountExpected) })
                            .ToDictionaryAsync(x => x.Key, x => x.Total, ct);
                        foreach (var inb in nonStandardInbounds)
                            inb.UnitCost = Math.Round(updatedTotals.GetValueOrDefault(inb.Id, 0m) / inb.Quantity, 6, MidpointRounding.ToEven);
                        await db.SaveChangesAsync(ct);

                        foreach (var itemId in nonStandardInbounds.Select(x => x.ItemId).Distinct())
                            await AdjustCostCoreAsync(db, caller, itemId, revDate, ct);
                    }
                }
            }
        }
    }

    internal sealed record InvoiceLayerSettlement(
        decimal ReversedExpectedCost,
        decimal ActualInventoryCost,
        decimal VarianceAmount,
        int ExpectedCostAccountId,
        int ExpectedCostInterimAccountId,
        int InventoryAccountId,
        int VarianceAccountId,
        List<ItemValueEntry> CreatedValueEntries);

    /// <summary>
    /// Settles an expected-cost inbound ItemLedgerEntry (partially or completely) during 3-way Purchase Order invoicing
    /// inside the caller's atomic transaction without posting separate G/L entries (caller emits unified G/L lines).
    /// </summary>
    internal static async Task<InvoiceLayerSettlement> InvoiceReceiptLayerInTxAsync(
        BookDbContext db,
        CallerContext caller,
        int itemLedgerEntryId,
        decimal qtyToInvoice,
        decimal actualNetAmount,
        bool markCompletelyInvoiced,
        DateOnly postingDate,
        string documentNo,
        string description,
        int fallbackOffsetAccountId,
        CancellationToken ct)
    {
        var ile = await db.ItemLedgerEntries.FirstOrDefaultAsync(x => x.Id == itemLedgerEntryId, ct)
            ?? throw new NotFoundDomainException($"Item ledger entry #{itemLedgerEntryId} not found.");
        if (ile.Reversed)
            throw new ConflictDomainException($"Item ledger entry #{ile.EntryNo} is reversed.");
        if (ile.Quantity <= 0m)
            throw new ValidationDomainException($"Item ledger entry #{ile.EntryNo} is not an inbound receipt layer.");

        var (item, setup) = await LoadItemAndSetupAsync(db, ile.ItemId, ile.LocationCode, ct);
        var existingExpected = await db.ItemValueEntries.AsNoTracking()
            .Where(x => x.ItemLedgerEntryId == ile.Id && !x.Reversed)
            .SumAsync(x => x.CostAmountExpected, ct);

        decimal expectedToReverse = markCompletelyInvoiced
            ? existingExpected
            : Math.Round(existingExpected * (qtyToInvoice / ile.Quantity), 2, MidpointRounding.ToEven);
        if (Math.Abs(expectedToReverse) > Math.Abs(existingExpected))
            expectedToReverse = existingExpected;

        var invVal = item.CostingMethod == CostingMethod.Standard
            ? Math.Round(qtyToInvoice * item.StandardCost, 2, MidpointRounding.ToEven)
            : actualNetAmount;
        var variance = actualNetAmount - invVal;

        var veCount = (expectedToReverse != 0m ? 1 : 0) + 1 + (variance != 0m ? 1 : 0);
        var nextVe = await GlPostingEngine.NextSequenceAsync(db, "value_entry_no", veCount, ct);
        var created = new List<ItemValueEntry>(veCount);

        if (expectedToReverse != 0m)
        {
            var revExp = new ItemValueEntry
            {
                EntryNo = nextVe++, ItemLedgerEntryId = ile.Id, TransactionNo = null, ItemId = item.Id, LocationCode = ile.LocationCode,
                PostingDate = postingDate, ValueEntryType = ValueEntryType.DirectCost, DocumentNo = documentNo,
                Description = $"Reverse expected cost ({ile.DocumentNo})", ValuedQuantity = 0m,
                CostAmountActual = 0m, CostAmountExpected = -expectedToReverse, CreatedBy = caller.Email
            };
            db.ItemValueEntries.Add(revExp);
            created.Add(revExp);
        }

        var actualVe = new ItemValueEntry
        {
            EntryNo = nextVe++, ItemLedgerEntryId = ile.Id, TransactionNo = null, ItemId = item.Id, LocationCode = ile.LocationCode,
            PostingDate = postingDate, ValueEntryType = ValueEntryType.DirectCost, DocumentNo = documentNo,
            Description = description, ValuedQuantity = 0m,
            CostAmountActual = invVal, CostAmountExpected = 0m, CreatedBy = caller.Email
        };
        db.ItemValueEntries.Add(actualVe);
        created.Add(actualVe);

        if (variance != 0m)
        {
            var varVe = new ItemValueEntry
            {
                EntryNo = nextVe++, ItemLedgerEntryId = ile.Id, TransactionNo = null, ItemId = item.Id, LocationCode = ile.LocationCode,
                PostingDate = postingDate, ValueEntryType = ValueEntryType.Variance, DocumentNo = documentNo,
                Description = $"Purchase variance {item.ItemNo}", ValuedQuantity = 0m,
                CostAmountActual = variance, CostAmountExpected = 0m, CreatedBy = caller.Email
            };
            db.ItemValueEntries.Add(varVe);
            created.Add(varVe);
        }

        if (markCompletelyInvoiced)
        {
            ile.CompletelyInvoiced = true;
            if (ile.Quantity > 0m)
            {
                var totalActual = await db.ItemValueEntries.AsNoTracking()
                    .Where(x => x.ItemLedgerEntryId == ile.Id && !x.Reversed && x.ValueEntryType != ValueEntryType.Variance)
                    .SumAsync(x => x.CostAmountActual, ct) + invVal;
                ile.UnitCost = Math.Round(totalActual / ile.Quantity, 6, MidpointRounding.ToEven);
            }
        }

        return new InvoiceLayerSettlement(
            expectedToReverse,
            invVal,
            variance,
            setup.ExpectedCostAccountId ?? setup.InventoryAccountId,
            setup.ExpectedCostInterimAccountId ?? fallbackOffsetAccountId,
            setup.InventoryAccountId,
            setup.VarianceAccountId ?? setup.AdjustmentAccountId,
            created);
    }
}
