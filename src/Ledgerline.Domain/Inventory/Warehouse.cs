namespace Ledgerline.Domain.GeneralLedger;

// Warehouse work on top of the posting engine (BC): physical inventory counts, assembly, and replenishment.
// Each posts through GlOps.Post as ordinary inventory adjustment documents, so costing, G/L and item ledger stay one pipeline.

public enum PhysCountStatus { Open, Posted }

/// Physical count (BC: Phys. Inventory Journal). Calculate fills each line's book quantity (Qty. (Calculated)) as of the count date;
/// counted quantity (Qty. (Phys. Inventory)) starts equal to it and is overwritten by the count. Posting writes one inventory
/// adjustment document for the differences.
public class PhysCount
{
    /// Version: new = 1, add 1 on every save (for the concurrent-change check).
    public int Version { get; set; } = 1;
    public int Id { get; set; }
    public string No { get; set; } = "";
    public DateTime Date { get; set; }
    public int LocationId { get; set; }
    public PhysCountStatus Status { get; set; }
    /// The adjustment document the count posted (blank while open, or when nothing differed).
    public string PostedDocNo { get; set; } = "";
    /// Reason code, department, project: carried onto the adjustment documents the count generates.
    public string? ReasonCode { get; set; }
    public string? Dept { get; set; }
    public string? Project { get; set; }
    /// Balancing account (the account the count gain / loss is recorded to), chosen by the accountant; 0 = the inventory adjustment account of general posting setup.
    public int OffsetAccountId { get; set; }
    public List<PhysCountLine> Lines { get; set; } = new();
}

public class PhysCountLine
{
    public int LineNo { get; set; }
    public int ItemId { get; set; }
    public string? LotNo { get; set; }
    public string? SerialNo { get; set; }
    public decimal QtyCalculated { get; set; }
    public decimal QtyCounted { get; set; }
    /// Unit cost of a gain line (the inbound uses it); empty = the item's current unit cost. A loss line goes out at the stock cost and does not use it.
    public decimal? UnitCost { get; set; }
    public decimal Difference => QtyCounted - QtyCalculated;
}

/// Assembly BOM (BC: Assembly BOM): the components one unit of the parent item consumes.
public class Bom
{
    public int Id { get; set; }
    public int ParentItemId { get; set; }
    public List<BomLine> Lines { get; set; } = new();
}

public class BomLine
{
    public int ItemId { get; set; }
    public decimal QtyPer { get; set; }
}

/// Assembly order (BC: Posted Assembly Order): what was built, and the two adjustment documents it posted.
public class AssemblyRecord
{
    public int Id { get; set; }
    public string No { get; set; } = "";
    public DateTime Date { get; set; }
    public int ItemId { get; set; }
    public decimal Qty { get; set; }
    public int LocationId { get; set; }
    /// Consumption document (components out) and output document (parent in, at the consumed cost).
    public string ConsumptionDocNo { get; set; } = "";
    public string OutputDocNo { get; set; } = "";
    public decimal Cost { get; set; }
}

/// Reordering Policy (BC: Reordering Policy), the two this prototype plans with.
public enum ReorderPolicy { FixedReorderQty, MaximumQty }

/// Item planning parameters (BC: Item card, Planning FastTab).
public class ItemPlanning
{
    public int ItemId { get; set; }
    public ReorderPolicy Policy { get; set; }
    /// Reorder Point: plan when projected available stock is at or below it.
    public decimal ReorderPoint { get; set; }
    /// Reorder Quantity, for the fixed reorder quantity policy.
    public decimal ReorderQty { get; set; }
    /// Maximum Inventory, for the maximum quantity policy.
    public decimal MaxInventory { get; set; }
    /// Vendor (Vendor No.) the suggestion is ordered from; 0 = none, the suggestion can't become an order.
    public int VendorId { get; set; }
    /// Lead Time Days, used by MRP to compute order release dates.
    public int LeadTimeDays { get; set; }
    /// Safety Stock Quantity, buffered into MRP net requirements.
    public decimal SafetyStock { get; set; }
}

public partial class BcMaster
{
    [System.Text.Json.Serialization.JsonConverter(typeof(Ledgerline.Domain.Tables.RowTableJson))]
    public Ledgerline.Domain.Tables.IPhysCountTable PhysCounts { get; set; } = new Ledgerline.Domain.Tables.MemPhysCountTable();
    [System.Text.Json.Serialization.JsonConverter(typeof(Ledgerline.Domain.Tables.RowTableJson))]
    public Ledgerline.Domain.Tables.IBomTable Boms { get; set; } = new Ledgerline.Domain.Tables.MemBomTable();
    [System.Text.Json.Serialization.JsonConverter(typeof(Ledgerline.Domain.Tables.RowTableJson))]
    public Ledgerline.Domain.Tables.IAssemblyTable Assemblies { get; set; } = new Ledgerline.Domain.Tables.MemAssemblyTable();
    [System.Text.Json.Serialization.JsonConverter(typeof(Ledgerline.Domain.Tables.RowTableJson))]
    public Ledgerline.Domain.Tables.IPlanningTable Plannings { get; set; } = new Ledgerline.Domain.Tables.MemPlanningTable();
}

public record PhysCountReq(DateTime Date, string Location, List<string>? Items = null, bool IncludeZero = false);
/// UnitCost: the unit cost of a gain line, empty = the item's current unit cost.
public record PhysCountLineReq(int LineNo, decimal QtyCounted, decimal? UnitCost = null);
/// Count header: reason code, department, project, balancing account (account code, empty = the inventory adjustment account of general posting setup).
public record PhysCountHeaderReq(string? ReasonCode = null, string? Dept = null, string? Project = null, string? OffsetAccount = null, int? Version = null);
public record BomReq(string Item, List<BomLineReq> Lines);
public record BomLineReq(string Item, decimal QtyPer);
public record AssemblyComponentTrackReq(string Item, string? Lot = null, string? Serial = null, DateTime? Expiry = null, List<TrackReq>? Tracking = null);
public record AssemblyReq(string Item, decimal Qty, DateTime Date, string? Location = null,
    string? Lot = null, string? Serial = null, DateTime? Expiry = null, List<TrackReq>? OutputTracking = null,
    List<AssemblyComponentTrackReq>? ComponentTracking = null);
public record PlanningReq(string Item, string Policy, decimal ReorderPoint, decimal ReorderQty = 0, decimal MaxInventory = 0, string? Vendor = null,
    int LeadTimeDays = 0, decimal SafetyStock = 0);
/// One line of the planning worksheet (BC: Planning Worksheet / Requisition Worksheet).
public record PlanningSuggestion(int ItemId, int VendorId, decimal OnHand, decimal OnPurchaseOrder, decimal OnSalesOrder,
    decimal ProjectedAvailable, decimal ReorderPoint, decimal SuggestedQty);

public static class WarehouseOps
{
    static int NextNo<T>(IEnumerable<T> list, Func<T, string> no, string prefix) =>
        list.Select(x => no(x)).Where(x => x.StartsWith(prefix + "-"))
            .Select(x => int.TryParse(x[(prefix.Length + 1)..], out var n) ? n : 0).DefaultIfEmpty(0).Max() + 1;

    static Location Loc(BcMaster m, string name) => GlOps.Named(m.Locations, l => l.Name, name, L.T("Warehouse"));

    /// Stock at a location as of a date, per lot / serial (BC: Calculate Inventory).
    static Dictionary<(int Item, string? Lot, string? Serial), decimal> StockAt(GlBook gl, int locationId, DateTime asOf) =>
        gl.Iles.AtLocation(locationId, asOf)
            .GroupBy(e => ((int)e.ItemId, e.LotNo, e.SerialNo))
            .ToDictionary(g => g.Key, g => g.Sum(e => e.Qty));

    // ---------- physical inventory ----------

    /// New count with lines calculated as of its date (BC: Calculate Inventory). Only inventory items; zero-stock items
    /// only when asked (BC: Items Not on Inventory).
    public static PhysCount NewCount(GlBook gl, PhysCountReq r)
    {
        var m = gl.M;
        m.RequireInvFeature(InvFeature.PhysCount);
        var loc = Loc(m, r.Location);
        var only = r.Items?.Select(i => GlOps.FindItem(m, i).Id).ToHashSet();
        var stock = StockAt(gl, loc.Id, r.Date);
        var c = new PhysCount { Id = m.NextId(), No = $"PHYS-{m.PhysCounts.NextSeq("PHYS"):000}", Date = r.Date, LocationId = loc.Id };
        foreach (var item in m.Items.ScanAll().Where(i => i.Type == ItemType.Inventory && (only == null || only.Contains(i.Id))))
        {
            var rows = stock.Where(kv => kv.Key.Item == item.Id && kv.Value != 0).OrderBy(kv => kv.Key.Lot).ThenBy(kv => kv.Key.Serial).ToList();
            if (rows.Count == 0 && !r.IncludeZero) continue;
            if (rows.Count == 0)
                c.Lines.Add(new PhysCountLine { LineNo = c.Lines.Count + 1, ItemId = item.Id });
            foreach (var (k, qty) in rows)
                c.Lines.Add(new PhysCountLine { LineNo = c.Lines.Count + 1, ItemId = item.Id, LotNo = k.Lot, SerialNo = k.Serial, QtyCalculated = qty, QtyCounted = qty });
        }
        m.PhysCounts.Add(c);
        DraftLog.Created(m, L.T("Inventory counts"), c.No);
        return c;
    }

    static PhysCount OpenCount(BcMaster m, string no)
    {
        var c = m.PhysCounts.ByNo(no) ?? throw new ArgumentException(L.T("Count sheet not found: {0}", no));
        if (c.Status != PhysCountStatus.Open) throw new ArgumentException(L.T("{0} is already posted", no));
        return c;
    }

    /// Enter counted quantities (counted qty.).
    public static PhysCount SetCounted(GlBook gl, string no, List<PhysCountLineReq> lines, int? version = null)
    {
        var c = OpenCount(gl.M, no);
        DraftVersion.Check(c.Version, version);
        var before = DraftLog.Snap(gl.M, c);
        foreach (var l in lines)
        {
            if (l.QtyCounted < 0) throw new ArgumentException(L.T("Counted quantity cannot be less than 0"));
            if (l.UnitCost < 0) throw new ArgumentException(L.T("Unit cost cannot be negative"));
            var line = c.Lines.FirstOrDefault(x => x.LineNo == l.LineNo) ?? throw new ArgumentException(L.T("{0} has no line {1}", no, l.LineNo));
            line.QtyCounted = l.QtyCounted;
            line.UnitCost = l.UnitCost;
        }
        c.Version++;
        DraftLog.Changed(gl.M, L.T("Inventory counts"), c.No, before, c);
        return c;
    }

    /// Count header: reason code, department, project, balancing account. On save only the existence of the reason code and account is checked; at posting GlOps checks them as for the adjustment document.
    public static PhysCount SetCountHeader(GlBook gl, string no, PhysCountHeaderReq r)
    {
        var m = gl.M;
        var c = OpenCount(m, no);
        DraftVersion.Check(c.Version, r.Version);
        var reason = string.IsNullOrWhiteSpace(r.ReasonCode) ? null : r.ReasonCode.Trim();
        if (reason != null && m.ReasonCodes.All(x => x.Code != reason)) throw new ArgumentException(L.T("Reason code not found: {0}", reason));
        var offset = string.IsNullOrWhiteSpace(r.OffsetAccount) ? 0 : m.AccByCode(r.OffsetAccount.Trim());
        var before = DraftLog.Snap(m, c);
        c.ReasonCode = reason;
        c.Dept = string.IsNullOrWhiteSpace(r.Dept) ? null : r.Dept.Trim();
        c.Project = string.IsNullOrWhiteSpace(r.Project) ? null : r.Project.Trim();
        c.OffsetAccountId = offset;
        c.Version++;
        DraftLog.Changed(m, L.T("Inventory counts"), c.No, before, c);
        return c;
    }

    /// Delete a count: only one not posted yet (a posted count keeps its adjustment document).
    public static PhysCount DeleteCount(BcMaster m, string no)
    {
        var c = OpenCount(m, no);
        m.PhysCounts.Remove(c);
        DraftLog.Deleted(m, L.T("Inventory counts"), c.No);
        return c;
    }

    /// Post the differences as one inventory adjustment on the count date (BC: Post on the Phys. Inventory Journal).
    public static PhysCount PostCount(GlBook gl, string no)
    {
        var m = gl.M;
        var c = OpenCount(m, no);
        var diffs = c.Lines.Where(l => l.Difference != 0).ToList();
        if (diffs.Count > 0)
        {
            var offset = c.OffsetAccountId == 0 ? null : m.Code(c.OffsetAccountId);
            var req = new DocReq("adjustment", c.Date, null, m.LocName(c.LocationId), null,
                diffs.Select(l => new LineReq(m.ItemById(l.ItemId)!.Name, l.Difference, 0, null, null, 0, 0, L.T("Count {0}", c.No),
                    Lot: l.LotNo, Serial: l.SerialNo,
                    CostAmount: l.Difference > 0 && l.UnitCost is decimal uc ? uc * l.Difference : null,
                    OffsetAccount: offset)).ToList(),
                Dept: c.Dept, Project: c.Project, ReasonCode: c.ReasonCode);
            var d = GlOps.Post(gl, req);
            d.Origin = L.T("Count {0}", c.No);
            c.PostedDocNo = d.No;
        }
        c.Status = PhysCountStatus.Posted;
        return c;
    }

    // ---------- assembly ----------

    public static Bom PutBom(BcMaster m, BomReq r)
    {
        m.RequireModuleFeature(ModuleFeature.Assembly);
        var parent = GlOps.FindItem(m, r.Item);
        if (parent.Type != ItemType.Inventory) throw new ArgumentException(L.T("{0} is not an inventory item and cannot be assembled", parent.Name));
        if (r.Lines.Count == 0) throw new ArgumentException(L.T("A bill of materials needs at least one component"));
        var lines = new List<BomLine>();
        foreach (var l in r.Lines)
        {
            var comp = GlOps.FindItem(m, l.Item);
            if (comp.Id == parent.Id) throw new ArgumentException(L.T("A component cannot be the finished item itself"));
            if (comp.Type != ItemType.Inventory) throw new ArgumentException(L.T("Component {0} is not an inventory item", comp.Name));
            if (l.QtyPer <= 0) throw new ArgumentException(L.T("Quantity per unit of component {0} must be greater than 0", comp.Name));
            if (lines.Any(x => x.ItemId == comp.Id)) throw new ArgumentException(L.T("Component {0} is duplicated", comp.Name));
            lines.Add(new BomLine { ItemId = comp.Id, QtyPer = l.QtyPer });
        }
        var bom = m.Boms.OfParent(parent.Id);
        if (bom == null) m.Boms.Add(bom = new Bom { Id = m.NextId(), ParentItemId = parent.Id });
        bom.Lines = lines;
        return bom;
    }

    /// Delete an assembly BOM: assemblies already posted keep their records and documents.
    public static Bom DeleteBom(BcMaster m, int id)
    {
        var bom = m.Boms.ById(id) ?? throw new ArgumentException(L.T("Bill of materials #{0} not found", id));
        m.Boms.Remove(bom);
        m.Log(L.T("Bills of materials"), m.ItemById(bom.ParentItemId)?.Name ?? $"#{bom.ParentItemId}", L.T("Bills of materials"), L.T("{0} components", bom.Lines.Count), null, L.T("Deleted"));
        return bom;
    }

    /// Build: components out (supporting Lot / Serial / FEFO tracking), then the parent in linked via SourceIleNos
    /// so later component cost adjustments (invoices, landed item charges, revaluations) propagate through Adjust Cost
    /// to the assembled parent and its downstream COGS.
    public static AssemblyRecord Assemble(GlBook gl, AssemblyReq r)
    {
        var m = gl.M;
        m.RequireModuleFeature(ModuleFeature.Assembly);
        var parent = GlOps.FindItem(m, r.Item);
        var bom = m.Boms.OfParent(parent.Id) ?? throw new ArgumentException(L.T("{0} has no bill of materials", parent.Name));
        if (r.Qty <= 0) throw new ArgumentException(L.T("Assembly quantity must be greater than 0"));
        var locId = m.RequireLocationId(r.Location, L.T("Assembly {0}", parent.Name));
        var location = m.LocName(locId.Value);
        var no = $"ASM-{m.Assemblies.NextSeq("ASM"):000}";
        var compTrackByItemId = (r.ComponentTracking ?? [])
            .ToDictionary(t => GlOps.FindItem(m, t.Item).Id);
        var (consumed, output, cost) = gl.Atomic(() =>
        {
            var useLines = bom.Lines.Select(l =>
            {
                var comp = m.ItemById(l.ItemId)!;
                compTrackByItemId.TryGetValue(comp.Id, out var ct);
                return new LineReq(comp.Name, -Money.Round(l.QtyPer * r.Qty, 4), 0, null, null, 0, 0, L.T("Assembly {0} consumption", no),
                    Lot: ct?.Lot, Serial: ct?.Serial, Expiry: ct?.Expiry, Tracking: ct?.Tracking);
            }).ToList();
            var use = GlOps.Post(gl, new DocReq("adjustment", r.Date, null, location, null, useLines));
            use.Origin = L.T("Assembly consumption {0}", no);
            var consumedIleNos = use.Lines.Select(l => l.IleNo).Where(n => n > 0).Distinct().ToList();
            // What the components cost leaving stock: the value entries the consumption just posted.
            var total = -gl.Values.OfDocNo(use.No).Where(v => !v.IsAdjustment && v.EntryType != ValueEntryType.Variance).Sum(v => v.Amount);
            var made = GlOps.Post(gl, new DocReq("adjustment", r.Date, null, location, null,
                [new LineReq(parent.Name, r.Qty, 0, null, null, 0, 0, L.T("Assembly {0} output", no),
                    Lot: r.Lot, Serial: r.Serial, Expiry: r.Expiry, Tracking: r.OutputTracking,
                    CostAmount: total, SourceIleNos: consumedIleNos)]));
            made.Origin = L.T("Assembly output {0}", no);
            return (use, made, total);
        });
        var rec = new AssemblyRecord
        {
            Id = m.NextId(), No = no, Date = r.Date, ItemId = parent.Id, Qty = r.Qty, LocationId = consumed.LocationId,
            ConsumptionDocNo = consumed.No, OutputDocNo = output.No, Cost = cost
        };
        m.Assemblies.Add(rec);
        return rec;
    }

    // ---------- replenishment ----------

    public static ItemPlanning PutPlanning(BcMaster m, PlanningReq r)
    {
        m.RequireInvFeature(InvFeature.Planning);
        var item = GlOps.FindItem(m, r.Item);
        if (item.Type != ItemType.Inventory) throw new ArgumentException(L.T("{0} is not an inventory item", item.Name));
        var policy = L.Norm(r.Policy) switch
        {
            "fixed" or "FixedReorderQty" or "Fixed reorder quantity" => ReorderPolicy.FixedReorderQty,
            "max" or "MaximumQty" or "Maximum quantity" => ReorderPolicy.MaximumQty,
            _ => throw new ArgumentException(L.T("Unknown reorder policy: {0} (fixed / max)", r.Policy))
        };
        if (r.ReorderPoint < 0) throw new ArgumentException(L.T("Reorder point cannot be less than 0"));
        if (r.LeadTimeDays < 0) throw new ArgumentException(L.T("Lead time days cannot be less than 0"));
        if (r.SafetyStock < 0) throw new ArgumentException(L.T("Safety stock cannot be less than 0"));
        if (policy == ReorderPolicy.FixedReorderQty && r.ReorderQty <= 0) throw new ArgumentException(L.T("The fixed reorder quantity policy needs a reorder quantity"));
        if (policy == ReorderPolicy.MaximumQty && r.MaxInventory <= r.ReorderPoint) throw new ArgumentException(L.T("Maximum inventory must be greater than the reorder point"));
        var vendor = 0;
        if (r.Vendor != null)
        {
            var v = GlOps.Named(m.Contacts.ScanAll(), c => c.Name, r.Vendor, L.T("Vendor"));
            if (!v.IsVendor) throw new ArgumentException(L.T("{0} is not a vendor", v.Name));
            vendor = v.Id;
        }
        var p = m.Plannings.OfItem(item.Id);
        if (p == null) m.Plannings.Add(p = new ItemPlanning { ItemId = item.Id });
        p.Policy = policy; p.ReorderPoint = r.ReorderPoint; p.ReorderQty = r.ReorderQty; p.MaxInventory = r.MaxInventory; p.VendorId = vendor;
        p.LeadTimeDays = r.LeadTimeDays; p.SafetyStock = r.SafetyStock;
        return p;
    }

    /// Delete item planning parameters: the item drops out of the planning worksheet; orders already made stay.
    public static ItemPlanning DeletePlanning(BcMaster m, string item)
    {
        var it = GlOps.FindItem(m, item);
        var p = m.Plannings.OfItem(it.Id) ?? throw new ArgumentException(L.T("{0} has no replenishment parameters", it.Name));
        m.Plannings.Remove(p);
        m.Log(L.T("Replenishment parameters"), it.Name, L.T("Replenishment parameters"), p.Policy == ReorderPolicy.MaximumQty ? L.T("Replenish to maximum inventory") : L.T("Fixed reorder quantity"), null, L.T("Deleted"));
        return p;
    }

    /// Planning worksheet: items whose projected available stock (on hand + open purchase orders − open sales orders) is at
    /// or below the reorder point, with the quantity the policy orders.
    public static List<PlanningSuggestion> Suggest(GlBook gl)
    {
        var m = gl.M;
        m.RequireInvFeature(InvFeature.Planning);
        var list = new List<PlanningSuggestion>();
        foreach (var p in m.Plannings.ScanAll())
        {
            var onHand = gl.ItemQty(p.ItemId);
            var onPo = OrderOps.Outstanding(m, OrderSide.Purchase, p.ItemId);
            var onSo = OrderOps.Outstanding(m, OrderSide.Sales, p.ItemId);
            var available = onHand + onPo - onSo;
            if (available > p.ReorderPoint) continue;
            decimal qty;
            if (p.Policy == ReorderPolicy.MaximumQty) qty = p.MaxInventory - available;
            else
            {
                // Fixed reorder quantity: as many lots as it takes to get above the reorder point.
                var lots = Math.Floor((p.ReorderPoint - available) / p.ReorderQty) + 1;
                qty = lots * p.ReorderQty;
            }
            list.Add(new PlanningSuggestion(p.ItemId, p.VendorId, onHand, onPo, onSo, available, p.ReorderPoint, qty));
        }
        return list;
    }

    /// Carry out the suggestions: one purchase order per vendor (BC: Carry Out Action Message).
    public static List<TradeOrder> CarryOut(GlBook gl, DateTime date, string? location)
    {
        var m = gl.M;
        var s = Suggest(gl);
        if (s.Any(x => x.VendorId == 0))
            throw new ArgumentException(L.T("These items have no vendor and cannot be put on a purchase order: {0}", string.Join(L.T(" / "), s.Where(x => x.VendorId == 0).Select(x => m.ItemById(x.ItemId)!.Name))));
        var resolvedLoc = m.LocName(m.RequireLocationId(location, L.T("Replenishment creates purchase orders")).Value);
        return s.GroupBy(x => x.VendorId).Select(g => OrderOps.NewOrder(gl, new OrderReq("purchase", m.ContactById(g.Key)!.Name, date, resolvedLoc,
            g.Select(x => new OrderLineReq(m.ItemById(x.ItemId)!.Name, x.SuggestedQty)).ToList()))).ToList();
    }
}
