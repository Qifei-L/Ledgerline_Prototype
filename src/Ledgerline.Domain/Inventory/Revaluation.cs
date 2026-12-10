using Ledgerline.Domain.Platform;

namespace Ledgerline.Domain.GeneralLedger;

/// Request to preview or post a domain-native inventory revaluation (appends Revaluation ValueEntry + balanced G/L entries).
public sealed record InventoryRevalReq(
    string Item,
    decimal NewUnitCost,
    DateTime Date,
    string? Location = null,
    int? ApplyToIleNo = null,
    string? Reason = null,
    string? VarianceAccountCode = null,
    string? Dept = null,
    string? Project = null,
    bool UpdateStandardCost = false,
    string? ReasonCode = null);

public sealed record InventoryRevalLayerPreview(
    int IleNo,
    int LocationId,
    string LocationName,
    int InventoryAccountId,
    string InventoryAccountCode,
    decimal RemainingQty,
    decimal OldValue,
    decimal NewValue,
    decimal RevalDelta);

public sealed record InventoryRevalPreview(
    int ItemId,
    string ItemNo,
    string ItemName,
    DateTime Date,
    decimal QtyOnHand,
    decimal OldUnitCost,
    decimal OldValue,
    decimal NewUnitCost,
    decimal NewValue,
    decimal RevalAmount,
    string VarianceAccountCode,
    List<InventoryRevalLayerPreview> Layers);

public sealed record InventoryRevalResult(
    string DocNo,
    int RegisterNo,
    InventoryRevalPreview Preview,
    List<int> ValueEntryNos);

public partial class GlBook
{
    /// Previews inventory revaluation as of a date (per open inbound layer or per location pool), reading live subledger values.
    public InventoryRevalPreview PreviewRevaluation(InventoryRevalReq r)
    {
        M.RequireInvFeature(InvFeature.Revaluation);
        if (r.NewUnitCost < 0m)
            throw new ValidationDomainException(L.T("New unit cost of revaluation cannot be negative"));

        var item = GlOps.FindItem(M, r.Item);
        if (item.Type != ItemType.Inventory)
            throw new ValidationDomainException(L.T("Item {0} is not an inventory item and cannot be revalued", item.Name));

        int? filterLocId = null;
        if (!string.IsNullOrWhiteSpace(r.Location))
            filterLocId = M.RequireLocationId(r.Location, L.T("Inventory revaluation")).Value;

        var varCell = ResolveRevalVarianceCell(item, r.VarianceAccountCode);
        var varCode = M.Code(varCell.Id) ?? throw new ValidationDomainException(L.T("The revaluation variance account code is invalid"));
        var roundedNewUnit = Math.Round(r.NewUnitCost, 4, MidpointRounding.AwayFromZero);

        var openLayers = ComputeOpenLayersAsOf(item, r.Date, filterLocId, r.ApplyToIleNo);
        if (r.ApplyToIleNo is int targetIleNo && openLayers.Count == 0)
            throw new ValidationDomainException(L.T("Inbound entry #{0} has no remaining stock to revalue on {1:yyyy-MM-dd}", targetIleNo, r.Date));

        var previewLayers = new List<InventoryRevalLayerPreview>();
        foreach (var layer in openLayers)
        {
            if (layer.RemainingQty <= 0m) continue;
            var newVal = RoundLcy(layer.RemainingQty * roundedNewUnit);
            var delta = newVal - layer.RemainingValue;
            previewLayers.Add(new InventoryRevalLayerPreview(
                layer.IleNo,
                layer.LocationId,
                M.LocName(layer.LocationId),
                layer.InvAccountId,
                M.Code(layer.InvAccountId) ?? "",
                layer.RemainingQty,
                layer.RemainingValue,
                newVal,
                delta));
        }

        var totalQty = previewLayers.Sum(x => x.RemainingQty);
        var totalOld = previewLayers.Sum(x => x.OldValue);
        var totalNew = previewLayers.Sum(x => x.NewValue);
        var totalDelta = totalNew - totalOld;
        var oldUnit = totalQty > 0m ? Math.Round(totalOld / totalQty, 4, MidpointRounding.AwayFromZero) : 0m;

        return new InventoryRevalPreview(
            item.Id,
            item.No,
            item.Name,
            r.Date.Date,
            totalQty,
            oldUnit,
            totalOld,
            roundedNewUnit,
            totalNew,
            totalDelta,
            varCode,
            previewLayers);
    }

    /// Posts a domain-native inventory revaluation directly through GlBook:
    /// appends Revaluation ValueEntry records on each open inbound ILE and posts balanced Inventory / Variance G/L entries.
    public InventoryRevalResult PostRevaluation(InventoryRevalReq r) => Atomic(() =>
    {
        CheckPeriodOpen(r.Date.Date);
        var preview = PreviewRevaluation(r);
        var item = M.ItemById(preview.ItemId)!;

        if (preview.QtyOnHand <= 0m && !(item.Costing == CostingMethod.Standard || r.UpdateStandardCost))
            throw new ValidationDomainException(L.T("Item {0} has {2:0.####} in stock on {1:yyyy-MM-dd} and cannot be revalued", item.Name, r.Date, preview.QtyOnHand));

        var nonZeroLayers = preview.Layers.Where(l => l.RevalDelta != 0m).ToList();
        if (nonZeroLayers.Count == 0 && !(item.Costing == CostingMethod.Standard || r.UpdateStandardCost))
            throw new ValidationDomainException(L.T("The revaluation difference of item {0} is 0; nothing to post", item.Name));

        var varCell = ResolveRevalVarianceCell(item, r.VarianceAccountCode);
        var doc = NewDoc(GlKind.Revaluation, r.Date.Date);
        doc.Dept = r.Dept;
        doc.Project = r.Project;
        if (!string.IsNullOrWhiteSpace(r.ReasonCode))
            doc.ReasonCode = M.ReasonCodes.FirstOrDefault(c => c.Code == r.ReasonCode.Trim())?.Code
                ?? throw new ValidationDomainException(L.T("Reason code {0} not found", r.ReasonCode));
        doc.Origin = string.IsNullOrWhiteSpace(r.Reason)
            ? L.T("Inventory revaluation {0} ({1:0.####} → {2:0.####})", item.Name, preview.OldUnitCost, preview.NewUnitCost)
            : L.T("Inventory revaluation {0}: {1}", item.Name, r.Reason.Trim());
        Docs.Add(doc);

        var reg = Open(L.T("Inventory revaluation {0}", doc.No), "REVAL");
        doc.RegisterNo = reg.No;
        var veNos = new List<int>();

        foreach (var layer in nonZeroLayers)
        {
            var ile = Iles.Get(layer.IleNo);
            var ve = AddValue(doc, ile, r.Date.Date, layer.InventoryAccountId, varCell.Id, layer.RevalDelta, adj: false);
            ve.EntryType = ValueEntryType.Revaluation;
            ve.ValuationDate = r.Date.Date;
            ve.RevalUnitCost = preview.NewUnitCost;
            veNos.Add(ve.No);

            var memo = string.IsNullOrWhiteSpace(r.Reason)
                ? L.T("{0} inventory revaluation ({1:0.####} → {2:0.####}, quantity {3:0.####})", item.Name, preview.OldUnitCost, preview.NewUnitCost, layer.RemainingQty)
                : L.T("{0} inventory revaluation: {1}", item.Name, r.Reason.Trim());

            Gl(doc, r.Date.Date, new Cell(layer.InventoryAccountId, InvSource(item, ile, layer.InventoryAccountId)),
                layer.RevalDelta, memo, layer.LocationId, item.Id);
            Gl(doc, r.Date.Date, varCell, -layer.RevalDelta, memo, layer.LocationId, item.Id);
        }

        if (item.Costing == CostingMethod.Standard || r.UpdateStandardCost)
        {
            var oldStd = item.StandardCost;
            Touch(item);
            item.StandardCost = preview.NewUnitCost;
            M.Log(L.T("Item"), item.Name, L.T("Standard unit cost"), oldStd.ToString("0.####"), item.StandardCost.ToString("0.####"));
        }

        doc.Posted = true;
        StampPosted(doc);
        Close();
        _version++;

        return new InventoryRevalResult(doc.No, reg.No, preview, veNos);
    });

    /// Reversal of a posted inventory revaluation: a revaluation document applied to it, with on each entry it revalued a revaluation value entry of
    /// the opposite amount (same accounts, valuation date and unit cost), and its G/L mirrored (inventory / the variance account it
    /// used). Adjust Cost carries it on to what was sold since. Refused for a standard-cost item (the standard cost it replaced
    /// was not kept) and while a later revaluation of the item stands (it was worked out on top of this one).
    public GlDoc ReverseRevaluation(string no, DateTime date, string? reasonCode = null) => Atomic(() =>
    {
        var orig = Doc(no) ?? throw new ArgumentException(L.T("Document not found: {0}", no));
        if (orig.Kind != GlKind.Revaluation || !orig.Posted) throw new ArgumentException(L.T("{0} is not a posted inventory revaluation", no));
        if (CorrectedBy(orig) is { } by) throw new ArgumentException(L.T("{0} has already been reversed by {1}", no, by.No));
        if (reasonCode != null && M.ReasonCodes.All(x => x.Code != reasonCode)) throw new ArgumentException(L.T("Reason code not found: {0}", reasonCode));
        var vs = Values.OfDocNo(orig.No).Where(v => v.EntryType == ValueEntryType.Revaluation && !v.IsAdjustment).ToList();
        var item = vs.Count > 0 ? M.ItemById(vs[0].ItemId)! : null;
        if (item == null || item.Costing == CostingMethod.Standard)
            throw new ArgumentException(L.T("{0} changed the standard cost: the standard cost before the change was not recorded, so it cannot be reversed as is", no));
        var cancelled = CancelledDocs();
        if (Values.OfItem(item.Id).FirstOrDefault(v => v.EntryType == ValueEntryType.Revaluation && v.No > vs.Max(x => x.No)
                && v.DocNo != orig.No && Doc(v.DocNo) is { } later && !cancelled.Contains(later.Id) && later.AppliesToDocId == 0) is { } lv)
            throw new ArgumentException(L.T("A later inventory revaluation {1} follows {0}: it was calculated on top of this one; reverse it first", item.Name, lv.DocNo));
        CheckPeriodOpen(date.Date);

        var d = NewDoc(GlKind.Revaluation, date.Date);
        d.AppliesToDocId = DocId.From(orig.Id);
        d.Dept = orig.Dept; d.Project = orig.Project;
        d.ReasonCode = reasonCode;
        d.Origin = L.T("Reverse inventory revaluation {0}", orig.No);
        Docs.Add(d);
        var reg = Open(L.T("Reverse inventory revaluation {0}", orig.No), "REVAL");
        d.RegisterNo = reg.No;
        foreach (var ve in vs)
        {
            var ile = Iles.Get(ve.IleNo);
            var rv = AddValue(d, ile, date.Date, ve.InvAccountId, ve.OffsetAccountId, -ve.Amount, false);
            rv.EntryType = ValueEntryType.Revaluation;
            rv.ValuationDate = ve.ValuationDate;
            rv.RevalUnitCost = ve.RevalUnitCost;
            var memo = L.T("{0} reverse inventory revaluation {1}", item.Name, orig.No);
            Gl(d, date.Date, new Cell(ve.InvAccountId, InvSource(item, ile, ve.InvAccountId)), -ve.Amount, memo, ile.LocationId, item.Id);
            Gl(d, date.Date, new Cell(ve.OffsetAccountId, L.T("Revaluation variance account (originally {0})", orig.No)), ve.Amount, memo, ile.LocationId, item.Id);
        }
        d.Posted = true;
        StampPosted(d);
        Close();
        _version++;
        return d;
    });

    Cell ResolveRevalVarianceCell(Item item, string? varianceAccountCode)
    {
        if (!string.IsNullOrWhiteSpace(varianceAccountCode))
        {
            var accId = M.AccByCode(varianceAccountCode.Trim());
            if (InfoOf(accId).Type != AccType.Posting)
                throw new ValidationDomainException(L.T("Revaluation variance account {0} is not a posting account", varianceAccountCode));
            return new Cell(accId, L.T("Specify the inventory revaluation variance account"));
        }
        return M.InventoryVariance(item);
    }

    sealed record OpenLayerState(int IleNo, int LocationId, int InvAccountId, decimal RemainingQty, decimal RemainingValue);

    /// Computes open inbound layers / location pools as of a revaluation date, strictly respecting costing method & prior revaluations.
    List<OpenLayerState> ComputeOpenLayersAsOf(Item item, DateTime asOf, int? locationId, int? applyToIleNo)
    {
        var ilesUpTo = (ItemList(item.Id) ?? [])
            .Where(e => e.Date <= asOf.Date)
            .ToList();
        if (ilesUpTo.Count == 0) return [];

        // Replay up to asOf to get accurate remaining quantities and values per inbound layer or per location pool
        var exp = Replay([item.Id], upToDate: asOf.Date);

        if (item.Costing is CostingMethod.Fifo or CostingMethod.Specific)
        {
            // Track remaining qty per inbound ILE from Applications up to asOf
            var drainedByInb = new Dictionary<int, (decimal Qty, decimal Cost)>();
            foreach (var app in Applications)
            {
                var inb = Iles.Get(app.InboundIleNo);
                var outb = Iles.Get(app.OutboundIleNo);
                if (inb.ItemId != item.Id || inb.Date > asOf.Date || outb.Date > asOf.Date) continue;
                var cur = drainedByInb.GetValueOrDefault(app.InboundIleNo);
                drainedByInb[app.InboundIleNo] = (cur.Qty + app.Qty, cur.Cost + app.CostAllocated);
            }

            var layers = new List<OpenLayerState>();
            foreach (var inb in ilesUpTo.Where(e => e.Qty > 0))
            {
                if (locationId is int lid && inb.LocationId != lid) continue;
                if (applyToIleNo is int target && inb.No != target) continue;
                var drained = drainedByInb.GetValueOrDefault(inb.No);
                var remQty = inb.Qty - drained.Qty;
                if (remQty <= 0m) continue;
                var inbTotal = Values.OfIle(inb.No).Where(v => v.Date <= asOf.Date && v.EntryType != ValueEntryType.Variance).Sum(v => v.Amount);
                var remVal = inbTotal - drained.Cost;
                layers.Add(new OpenLayerState(inb.No, inb.LocationId, inb.InvAccountId, remQty, remVal));
            }
            return layers;
        }

        // Average / Standard: aggregate per (LocationId, InvAccountId) and attach to the latest inbound ILE in that bucket
        var result = new List<OpenLayerState>();
        var grouped = ilesUpTo
            .Where(e => locationId == null || e.LocationId == locationId.Value)
            .GroupBy(e => e.LocationId);

        foreach (var locGrp in grouped)
        {
            var qty = locGrp.Sum(e => e.Qty);
            if (qty <= 0m) continue;
            var latestInb = applyToIleNo is int target
                ? locGrp.FirstOrDefault(e => e.No == target && e.Qty > 0)
                : locGrp.LastOrDefault(e => e.Qty > 0);
            if (latestInb == null) continue;

            // Compute actual subledger value at this location up to asOf
            var ileSet = locGrp.Select(e => e.No).ToHashSet();
            var valByAcc = Values.OfItem(item.Id, null, asOf.Date)
                .Where(v => v.EntryType != ValueEntryType.Variance && ileSet.Contains(v.IleNo))
                .GroupBy(v => v.InvAccountId)
                .ToDictionary(g => g.Key, g => g.Sum(v => v.Amount));

            var totalVal = valByAcc.Values.Sum();
            var accId = valByAcc.OrderByDescending(kv => Math.Abs(kv.Value)).FirstOrDefault(kv => kv.Key != 0).Key;
            if (accId == 0) accId = latestInb.InvAccountId;
            result.Add(new OpenLayerState(latestInb.No, locGrp.Key, accId, qty, totalVal));
        }
        return result;
    }
}
