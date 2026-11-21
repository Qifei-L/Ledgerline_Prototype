namespace Ledgerline.Prototypes.GeneralLedger;

/// 存货第二期's data sources (registered from UiWriteInventory.Register):
///   item-journal-lines?template=item|phys|reclass&batch=   the batch's lines (journal pages), BC's footer as the record
///   item-journal-batches, phys-journal-batches, reclass-journal-batches   the batch filter's options
///   inv-items, inv-locations, in-transit-locations          lookups (inventory items; locations without / with 用作在途)
///   item-open-entries?item=&location=                       open inbound item ledger entries (应用到分录's options)
///   transfer-orders?status=, transfer-order?no=             transfer orders (list, document)
///   posted-transfer-shipments / -receipts, posted-transfer-shipment / -receipt?no=
public static partial class UiData
{
    public static void RegisterInventory2()
    {
        Sources["item-journal-lines"] = ItemJournalLines;
        // One source per template: a lookup filter sends no parameters.
        Sources["item-journal-batches"] = (gl, q) => ItemJournalBatches(gl, q, ItemJnlTemplate.Item);
        Sources["phys-journal-batches"] = (gl, q) => ItemJournalBatches(gl, q, ItemJnlTemplate.Phys);
        Sources["reclass-journal-batches"] = (gl, q) => ItemJournalBatches(gl, q, ItemJnlTemplate.Reclass);
        Sources["inv-items"] = InvItems;
        Sources["inv-locations"] = (gl, q) => LocationLookup(gl, q, false);
        Sources["in-transit-locations"] = (gl, q) => LocationLookup(gl, q, true);
        Sources["item-open-entries"] = ItemOpenEntries;
        Sources["transfer-orders"] = TransferOrderRows;
        Sources["transfer-order"] = (gl, q) => TransferOut(gl, gl.TransferOrderOf(Str(q, "no")));
        Sources["posted-transfer-shipments"] = (gl, q) => PostedTransfers(gl, q, GlKind.TransferShipment);
        Sources["posted-transfer-receipts"] = (gl, q) => PostedTransfers(gl, q, GlKind.TransferReceipt);
        Sources["posted-transfer-shipment"] = (gl, q) => PostedTransfer(gl, q, GlKind.TransferShipment);
        Sources["posted-transfer-receipt"] = (gl, q) => PostedTransfer(gl, q, GlKind.TransferReceipt);
    }

    // ---------- item journals ----------

    static object ItemJournalLines(GlBook gl, IQueryCollection q) =>
        ItemJournalOut(gl, ItemJnlText.ParseTemplate(Str(q, "template")), Str(q, "batch"), q);

    public static Row ItemJournalOut(GlBook gl, ItemJnlTemplate t, string? batch, IQueryCollection? q)
    {
        var b = gl.FindItemBatch(t, batch);
        var m = gl.M;
        var rows = (b?.Lines ?? []).Select(l =>
        {
            var item = m.ItemById(l.ItemId);
            var amount = Money.Round(l.Quantity * l.UnitAmount);
            var r = R(("lineNo", l.LineNo), ("postingDate", D(l.PostingDate)), ("documentDate", D(l.DocumentDate ?? l.PostingDate)),
                ("entryType", l.EntryType.Text()), ("documentNo", l.DocNo), ("externalDocumentNo", l.ExtDocNo),
                ("itemNo", item?.No), ("description", l.Description), ("locationCode", l.LocationId == 0 ? null : m.LocName(l.LocationId)),
                ("quantity", l.Quantity), ("unitOfMeasureCode", item == null ? null : l.Uom != "" ? l.Uom : item.Unit),
                ("qtyPerUnitOfMeasure", item == null ? null : l.QtyPerUom), ("quantityBase", item == null ? null : Uom.Base(l.Quantity, l.QtyPerUom)),
                ("unitAmount", l.UnitAmount), ("amount", amount),
                ("unitCost", item == null ? null : gl.UnitCost(item)), ("appliesToEntry", l.AppliesToEntry == 0 ? null : l.AppliesToEntry),
                ("reasonCode", l.ReasonCode), ("shortcutDimension1Code", l.Dept), ("shortcutDimension2Code", l.Project),
                ("lotNo", l.LotNo), ("serialNo", l.SerialNo), ("expirationDate", D(l.Expiry)), ("itemDescription", item?.Name),
                ("binCode", l.BinCode), ("binMandatory", gl.IsBinMandatory(l.LocationId)), ("variantCode", l.VariantCode));
            if (t == ItemJnlTemplate.Reclass)
            {
                r["newLocationCode"] = l.NewLocationId == 0 ? null : m.LocName(l.NewLocationId);
                // 新库位代码's lookup: the bins of the new location (blank new location = the same location).
                r["newBinCode"] = l.NewBinCode;
                r["newBinLocationCode"] = m.LocName(l.NewLocationId != 0 ? l.NewLocationId : l.LocationId);
                r["newLotNo"] = l.NewLotNo; r["newSerialNo"] = l.NewSerialNo; r["newExpirationDate"] = D(l.NewExpiry);
            }
            if (t == ItemJnlTemplate.Phys)
            {
                r["qtyCalculated"] = l.QtyCalculated; r["qtyPhysInventory"] = l.QtyPhys;
                r["difference"] = l.QtyPhys - l.QtyCalculated;
                r["amount"] = l.EntryType == ItemEntryType.NegativeAdjmt ? -amount : amount;
            }
            return r;
        }).ToList();
        var res = List(rows, q ?? Query(), ["documentNo", "itemNo", "description", "locationCode", "lotNo"], "quantity", "amount");
        var last = rows.LastOrDefault();
        res["record"] = R(("template", t.Text()), ("batch", b?.Name ?? (string.IsNullOrEmpty(batch) ? GlBook.DefaultItemBatch : batch)),
            ("lineCount", rows.Count), ("itemDescription", last?["itemDescription"]),
            ("differences", t == ItemJnlTemplate.Phys ? (b?.Lines ?? []).Count(l => l.Quantity != 0) : null));
        return res;
    }

    static object ItemJournalBatches(GlBook gl, IQueryCollection q, ItemJnlTemplate t)
    {
        var rows = gl.ItemJnlBatches.Where(b => b.Template == t).Select(b => R(("name", b.Name), ("label", $"{b.Lines.Count} 行未过账"), ("lines", b.Lines.Count))).ToList();
        if (rows.All(r => (string?)r["name"] != GlBook.DefaultItemBatch)) rows.Insert(0, R(("name", GlBook.DefaultItemBatch), ("label", "0 行未过账"), ("lines", 0)));
        return List(rows, q, ["name"]);
    }

    static object InvItems(GlBook gl, IQueryCollection q) =>
        List(gl.M.Items.Where(i => i.Type == ItemType.Inventory && !i.Blocked).Select(i => R(("no", i.No), ("name", i.Name))), q, ["no", "name"]);

    static object LocationLookup(GlBook gl, IQueryCollection q, bool transit) =>
        List(gl.M.Locations.Where(l => l.UseAsInTransit == transit).Select(l => R(("code", l.Name), ("name", l.Name))), q, ["code", "name"]);

    /// Open inbound entries of an item (optionally at a location): what a negative adjustment / reclassification can apply to.
    static object ItemOpenEntries(GlBook gl, IQueryCollection q)
    {
        if (Str(q, "item") is not { } no || gl.M.Items.FirstOrDefault(i => i.No == no || i.Name == no) is not { } item) return List([], q, ["entryNo"]);
        var loc = Str(q, "location");
        var rem = gl.RemainingQtys(item.Id);
        var rows = gl.ItemIles(item.Id).Where(e => e.Qty > 0 && rem.GetValueOrDefault(e.No) > 0 && (loc == null || gl.M.LocName(e.LocationId) == loc))
            .Select(e => R(("entryNo", e.No), ("label", $"{e.DocNo} {D(e.Date)} {gl.M.LocName(e.LocationId)} 剩余 {rem[e.No]:0.#####}{(e.LotNo is { } lot ? $" 批号 {lot}" : "")}")));
        return List(rows, q, ["entryNo", "label"]);
    }

    // ---------- transfer orders ----------

    static object TransferOrderRows(GlBook gl, IQueryCollection q)
    {
        var status = Str(q, "status");
        var m = gl.M;
        var rows = gl.TransferOrders.Where(t => status == null || t.Status.Key() == status).Select(t => R(("no", t.No),
            ("transferFromCode", m.LocName(t.FromId)), ("transferToCode", t.ToId == 0 ? null : m.LocName(t.ToId)), ("inTransitCode", m.LocName(t.InTransitId)),
            ("status", t.Status.Text()), ("statusKey", t.Status.Key()), ("shipmentDate", D(t.ShipmentDate)), ("receiptDate", D(t.ReceiptDate)),
            ("postingDate", D(t.PostingDate)), ("shippingAdvice", "部分"),
            ("completelyShipped", YesNoText(t.Lines.Count > 0 && t.Lines.All(l => l.QtyShipped == l.Quantity))),
            ("completelyReceived", YesNoText(t.Lines.Count > 0 && t.Lines.All(l => l.QtyReceived == l.Quantity))),
            ("isOpen", t.Status == TransferStatus.Open), ("isReleased", t.Status == TransferStatus.Released),
            ("canShip", t.Lines.Any(l => l.QtyToShip != 0)), ("canReceive", t.Lines.Any(l => l.QtyToReceive != 0))));
        return List(rows, q, ["no", "transferFromCode", "transferToCode"]);
    }

    public static Row TransferOut(GlBook gl, TransferOrder t)
    {
        var m = gl.M;
        var open = t.Status == TransferStatus.Open;
        var rec = R(("no", t.No), ("transferFromCode", t.FromId == 0 ? null : m.LocName(t.FromId)), ("transferToCode", t.ToId == 0 ? null : m.LocName(t.ToId)),
            ("inTransitCode", t.InTransitId == 0 ? null : m.LocName(t.InTransitId)), ("directTransfer", "否"),
            ("postingDate", D(t.PostingDate)), ("shipmentDate", D(t.ShipmentDate)), ("receiptDate", D(t.ReceiptDate)),
            ("status", t.Status.Text()), ("statusKey", t.Status.Key()), ("assignedUserId", t.AssignedUser), ("externalDocumentNo", t.ExtDocNo),
            ("shippingAdvice", "部分"),
            ("isOpen", open), ("isReleased", !open), ("hasLines", t.Lines.Count > 0),
            ("canShip", t.Lines.Any(l => l.QtyToShip != 0)), ("canReceive", t.Lines.Any(l => l.QtyToReceive != 0)),
            // 调拨统计 FactBox
            ("totalQuantity", t.Lines.Sum(l => l.Quantity)), ("totalShipped", t.Lines.Sum(l => l.QtyShipped)),
            ("totalInTransit", t.Lines.Sum(l => l.QtyShipped - l.QtyReceived)), ("totalReceived", t.Lines.Sum(l => l.QtyReceived)));
        var lines = t.Lines.Select(l =>
        {
            var item = m.ItemById(l.ItemId);
            var onHand = item == null ? (decimal?)null : gl.ItemIles(item.Id).Where(e => e.LocationId == t.FromId && (l.VariantCode == null || e.VariantCode == l.VariantCode)).Sum(e => e.Qty);
            return R(("lineNo", l.LineNo), ("itemNo", item?.No), ("description", l.Description), ("quantity", l.Quantity),
                ("unitOfMeasureCode", item == null ? null : l.Uom != "" ? l.Uom : item.Unit), ("qtyPerUnitOfMeasure", item == null ? null : l.QtyPerUom),
                ("quantityBase", item == null ? null : Uom.Base(l.Quantity, l.QtyPerUom)),
                ("qtyToShip", l.QtyToShip), ("quantityShipped", l.QtyShipped), ("qtyToReceive", l.QtyToReceive), ("quantityReceived", l.QtyReceived),
                ("qtyInTransit", l.QtyShipped - l.QtyReceived), ("outstandingQuantity", l.Quantity - l.QtyShipped),
                ("shipmentDate", D(l.ShipmentDate)), ("receiptDate", D(l.ReceiptDate)), ("lotNo", l.LotNo), ("serialNo", l.SerialNo),
                ("shortcutDimension1Code", l.Dept), ("availability", onHand), ("isOpen", open),
                // 库位 and 预留 (Warehouse.cs, Reservations.cs); the locations feed the bin lookups, documentNo the line actions.
                ("transferFromBinCode", l.BinCode), ("transferToBinCode", l.ReceiveBinCode),
                ("transferFromCode", t.FromId == 0 ? null : m.LocName(t.FromId)), ("transferToCode", t.ToId == 0 ? null : m.LocName(t.ToId)),
                ("documentNo", t.No), ("reservedQuantity", gl.ReservedFor(ResDemandType.Transfer, t.No, l.LineNo)),
                ("canReserve", item != null && Uom.Base(l.Quantity - l.QtyShipped, l.QtyPerUom) > gl.ReservedFor(ResDemandType.Transfer, t.No, l.LineNo)),
                ("hasReservation", gl.ReservedFor(ResDemandType.Transfer, t.No, l.LineNo) != 0), ("variantCode", l.VariantCode));
        }).ToList();
        return R(("record", rec), ("lines", lines), ("rows", lines));
    }

    // ---------- posted transfer shipments / receipts ----------

    static object PostedTransfers(GlBook gl, IQueryCollection q, GlKind kind)
    {
        var m = gl.M;
        DateTime? from = Date(q, "from"), to = Date(q, "to");
        var rows = gl.Docs.Where(d => d.Posted && d.Kind == kind && (from == null || d.Date >= from) && (to == null || d.Date <= to)).OrderBy(d => d.Id)
            .Select(d => R(("no", d.No), ("transferOrderNo", d.OrderNo), ("transferFromCode", m.LocName(d.TransferFromId)), ("transferToCode", m.LocName(d.TransferToId)),
                ("inTransitCode", m.LocName(kind == GlKind.TransferShipment ? d.ToLocationId : d.LocationId)), ("postingDate", D(d.Date)),
                (kind == GlKind.TransferShipment ? "shipmentDate" : "receiptDate", D(d.Date)), ("quantity", d.Lines.Sum(l => l.Qty))));
        return List(rows, q, ["no", "transferOrderNo", "transferFromCode", "transferToCode"]);
    }

    static object PostedTransfer(GlBook gl, IQueryCollection q, GlKind kind)
    {
        var d = gl.Doc(Str(q, "no") ?? "") is { Posted: true } x && x.Kind == kind ? x : throw new ArgumentException($"找不到{kind.Text()}：{Str(q, "no")}");
        var m = gl.M;
        var ship = kind == GlKind.TransferShipment;
        var rec = R(("no", d.No), ("transferOrderNo", d.OrderNo), ("transferFromCode", m.LocName(d.TransferFromId)), ("transferToCode", m.LocName(d.TransferToId)),
            ("inTransitCode", m.LocName(ship ? d.ToLocationId : d.LocationId)), ("postingDate", D(d.Date)),
            (ship ? "shipmentDate" : "receiptDate", D(d.Date)), ("externalDocumentNo", d.ExtDocNo), ("register", d.RegisterNo));
        var values = gl.Values.Where(v => v.DocNo == d.No && !v.IsAdjustment).GroupBy(v => v.IleNo).ToDictionary(g => g.Key, g => g.Sum(v => v.Amount));
        var lines = d.Lines.Select((l, i) =>
        {
            var item = m.ItemById(l.ItemId);
            // The document's own leg: shipment = the outbound entry; receipt = the inbound entry (cost actually received).
            var ileNo = ship ? l.IleNo : l.IleNo + 1;
            return R(("lineNo", (i + 1) * 10000), ("itemNo", item?.No), ("description", item?.Name), ("quantity", l.PriceQty), ("unitOfMeasureCode", l.Uom ?? item?.Unit),
                ("qtyPerUnitOfMeasure", l.QtyPerUom ?? 1), ("quantityBase", l.Qty),
                ("lotNo", l.LotNo), ("serialNo", l.SerialNo), ("itemLedgerEntryNo", ileNo), ("costAmount", Math.Abs(values.GetValueOrDefault(ileNo))),
                ("binCode", ship ? l.BinCode : l.NewBinCode), ("variantCode", l.VariantCode));
        }).ToList();
        return R(("record", rec), ("lines", lines));
    }
}
