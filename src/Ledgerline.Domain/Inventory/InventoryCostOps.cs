using Ledgerline.Domain.Reporting;

namespace Ledgerline.Domain.GeneralLedger;

public record ItemChargeReq(string? Description = null, string? GenProdPostingGroup = null, List<string>? Taxes = null);
public record InventorySettingsReq(bool? ExpectedCostPostingToGl = null, string? DefaultLocation = null, AverageCostCalcType? AverageCostCalcType = null,
    bool? LocationMandatory = null, bool? PreventNegativeInventory = null, CostingMethod? DefaultCostingMethod = null, bool? VariantMandatoryIfExists = null,
    int? TransferSteps = null, string? InTransitLocation = null);
public record AdjustCostReq(List<string>? Items = null);

/// The methods of assigning an item charge to inbound entries (BC: Item Charge Assignment). The code is the string in the API and the ledger archive.
[System.Text.Json.Serialization.JsonConverter(typeof(CodeEnumJsonConverter<ChargeAssignMethod>))]
public enum ChargeAssignMethod
{
    /// Not an additional fee line, or not given in the request.
    None,
    [System.Text.Json.Serialization.JsonStringEnumMemberName("equally")] Equally,
    [System.Text.Json.Serialization.JsonStringEnumMemberName("amount")] Amount,
    [System.Text.Json.Serialization.JsonStringEnumMemberName("weight")] Weight,
    [System.Text.Json.Serialization.JsonStringEnumMemberName("volume")] Volume,
    /// Assignment quantities were given one by one (assignments).
    [System.Text.Json.Serialization.JsonStringEnumMemberName("manual")] Manual
}

/// Name-based operations for item charges, receipts and the inventory setup (API and demo seed share them).
public static class InventoryCostOps
{
    public static string MethodText(ChargeAssignMethod m) => m switch
    {
        ChargeAssignMethod.Equally => L.T("Equally"), ChargeAssignMethod.Amount => L.T("By amount"),
        ChargeAssignMethod.Weight => L.T("By weight"), ChargeAssignMethod.Volume => L.T("By volume"),
        ChargeAssignMethod.Manual => L.T("By hand"), _ => ""
    };

    /// Item charge: create or change (no., description, gen. prod. / VAT prod. posting group).
    public static ItemCharge PutCharge(BcMaster m, string no, ItemChargeReq r)
    {
        var c = m.ItemCharges.FirstOrDefault(x => x.No.Equals(no, StringComparison.OrdinalIgnoreCase));
        var isNew = c == null;
        if (isNew) m.RequireInvFeature(InvFeature.ItemCharges);
        if (c == null) m.ItemCharges.Add(c = new ItemCharge { Id = m.NextId(), No = no.ToUpperInvariant() });
        var before = (c.Description, c.GenProd, Taxes: m.TaxLabels(c.TaxIds));
        if (r.Description != null) c.Description = r.Description;
        if (r.GenProdPostingGroup != null) c.GenProd = GlOps.Group(m, m.GenProdGroups, r.GenProdPostingGroup);
        if (r.Taxes != null) c.TaxIds = r.Taxes.Select(code => m.TaxByCode(code).Id).ToList();
        var t = isNew ? L.T("Created") : L.T("Changed");
        m.Log(L.T("Item charges"), c.No, L.T("Descriptive text"), isNew ? null : before.Description, c.Description, t);
        m.Log(L.T("Item charges"), c.No, L.T("Gen. product posting group"), isNew ? null : before.GenProd, c.GenProd, t);
        m.Log(L.T("Item charges"), c.No, L.T("Tax type"), isNew ? null : before.Taxes, m.TaxLabels(c.TaxIds), t);
        return c;
    }

    /// Delete an item charge: not once a document, value entry or note draft carries it (each one named in the error).
    public static ItemCharge DeleteCharge(GlBook gl, int id)
    {
        var m = gl.M;
        var c = m.ItemCharges.FirstOrDefault(x => x.Id == id) ?? throw new ArgumentException(L.T("Item charge #{0} not found", id));
        var used = new List<string>();
        used.AddRange(gl.Docs.ScanAll().Where(d => d.Lines.Any(l => l.ChargeId == id || l.ChargeNo == c.No)).Select(d => L.T("Document {0}", d.No)));
        if (gl.Values.AnyOfCharge(c.No)) used.Add(L.T("Value entries"));
        used.AddRange(m.NoteDrafts.ScanAll().Where(d => d.Lines.Any(l => l.ChargeNo == c.No)).Select(d => L.T("Memo draft {0}", d.No)));
        if (used.Count > 0)
            throw new ArgumentException(L.T("Item charge {0} has been used and cannot be deleted: {1}{2}", c.No, string.Join(L.T("; "), used.Take(10)), (used.Count > 10 ? L.T(" and {0} more places", used.Count) : "")));
        m.ItemCharges.Remove(c);
        m.Log(L.T("Item charges"), c.No, L.T("Additional fee"), $"{c.No} {c.Description}", null, L.T("Deleted"));
        return c;
    }

    public static InventorySettings SetInventorySettings(BcMaster m, InventorySettingsReq r)
    {
        // Inventory feature switches first, before anything changes.
        if (r.DefaultCostingMethod is { } dc) m.CheckCosting(dc, L.T("Default costing method of inventory setup"));
        if (r.ExpectedCostPostingToGl is { } e)
        {
            m.Log(L.T("Inventory setup"), L.T("Inventory setup"), L.T("Post expected cost to the general ledger"), m.InvSetup.ExpectedCostPostingToGl ? L.T("Yes") : L.T("No"), e ? L.T("Yes") : L.T("No"));
            m.InvSetup.ExpectedCostPostingToGl = e;
        }
        if (r.DefaultLocation != null)
        {
            var oldLoc = m.LocName(m.InvSetup.DefaultLocationId);
            if (string.IsNullOrWhiteSpace(r.DefaultLocation))
            {
                m.InvSetup.DefaultLocationId = 0;
                m.Log(L.T("Inventory setup"), L.T("Inventory setup"), L.T("Default warehouse"), oldLoc, "");
            }
            else
            {
                var locId = m.RequireLocationId(r.DefaultLocation, L.T("Inventory setup default warehouse"));
                m.InvSetup.DefaultLocationId = locId.Value;
                m.Log(L.T("Inventory setup"), L.T("Inventory setup"), L.T("Default warehouse"), oldLoc, m.LocName(locId.Value));
            }
        }
        if (r.AverageCostCalcType is { } next)
        {
            if (m.InvSetup.AverageCostCalcType != next)
            {
                m.Log(L.T("Inventory setup"), L.T("Inventory setup"), L.T("Average cost calculation type"), m.InvSetup.AverageCostCalcType.ToString(), next.ToString());
                m.InvSetup.AverageCostCalcType = next;
            }
        }
        var s = m.InvSetup;
        void Flag(bool? v, bool old, string field, Action<bool> set)
        {
            if (v is not { } b || b == old) return;
            m.Log(L.T("Inventory setup"), L.T("Inventory setup"), field, old ? L.T("Yes") : L.T("No"), b ? L.T("Yes") : L.T("No"));
            set(b);
        }
        Flag(r.LocationMandatory, s.LocationMandatory, L.T("Warehouse required"), v => s.LocationMandatory = v);
        Flag(r.PreventNegativeInventory, s.PreventNegativeInventory, L.T("Prohibit negative stock"), v => s.PreventNegativeInventory = v);
        Flag(r.VariantMandatoryIfExists, s.VariantMandatoryIfExists, L.T("Variant required when item has variants"), v => s.VariantMandatoryIfExists = v);
        if (r.DefaultCostingMethod is { } c)
        {
            if (c != s.DefaultCostingMethod)
            {
                m.Log(L.T("Inventory setup"), L.T("Inventory setup"), L.T("Default costing method"), s.DefaultCostingMethod.Text(), c.Text());
                s.DefaultCostingMethod = c;
            }
        }
        if (r.InTransitLocation != null)
        {
            var id = string.IsNullOrWhiteSpace(r.InTransitLocation) ? 0 : m.RequireLocationId(r.InTransitLocation, L.T("Inventory setup in-transit warehouse")).Value;
            if (id != s.InTransitLocationId)
            {
                if (id != 0 && m.Transfers.AnyOpenAtLocation(id))
                    throw new ArgumentException(L.T("{0} is still used on unposted transfer orders and cannot be the in-transit warehouse", m.LocName(id)));
                m.Log(L.T("Inventory setup"), L.T("Inventory setup"), L.T("In-transit warehouse"), m.LocName(s.InTransitLocationId), m.LocName(id));
                s.InTransitLocationId = id;
            }
        }
        if (r.TransferSteps is { } steps && steps != s.TransferSteps)
        {
            if (steps is not (1 or 2)) throw new ArgumentException(L.T("Transfer steps can only be 1 or 2"));
            if (steps == 2 && s.InTransitLocationId == 0) throw new ArgumentException(L.T("Two-step transfers need an in-transit warehouse selected first"));
            if (m.Transfers.AnyShipped())
                throw new ArgumentException(L.T("There are transfer orders shipped but not received; receive them before changing transfer steps"));
            m.Log(L.T("Inventory setup"), L.T("Inventory setup"), L.T("Transfer steps"), s.TransferSteps.ToString(), steps.ToString());
            s.TransferSteps = steps;
        }
        return m.InvSetup;
    }

    /// Starter data for expected cost: the interim accounts in the chart, on every inventory posting setup row and on every
    /// general posting setup row that has a COGS account (the item rows), and Expected cost posted to G/L = yes.
    public static void StarterInterim(GlBook gl, (string Code, string Name) interim, (string Code, string Name) accrual)
    {
        var m = gl.M;
        foreach (var (code, name) in new[] { interim, accrual })
            if (m.Accounts.All(a => a.Code != code)) GlOps.AddGlAccount(gl, new(code, name));
        foreach (var s in m.InventorySetups.ToList())
            GlOps.PutInventorySetup(m, new(s.Location, s.InvGroup, m.Code(s.InventoryAccountId)!, interim.Code));
        foreach (var g in m.GeneralSetups.Where(g => g.CogsAccountId != 0).ToList())
            GlOps.PutGeneralSetup(m, new(g.GenBus, g.GenProd, InvtAccrualInterim: accrual.Code));
        SetInventorySettings(m, new(true));
    }

    /// A Charge (Item) line on a purchase invoice, with its assignment: explicit lines (entry + qty to assign), or suggested
    /// over the given receipts / invoices / entries by a method (BC: Suggest Item Charge Assignment).
    public static GlLine ChargeLine(GlBook gl, GlDoc d, LineReq l)
    {
        var m = gl.M;
        var ch = m.Charge(l.Charge!);
        if (d.Kind is not (GlKind.PurchaseInvoice or GlKind.PurchaseDebitNote))
            throw new ArgumentException(L.T("Item charge lines can only be on purchase invoices or purchase debit memos"));
        if (l.Qty <= 0) throw new ArgumentException(L.T("Item charge line quantity must be greater than 0"));
        var contact = m.PostingContact(d)!;
        var line = new GlLine
        {
            ChargeId = ch.Id, ChargeNo = ch.No, Qty = l.Qty, Price = l.Price, LineDiscountPct = GlBook.DiscPct(l.LineDiscountPct),
            Dept = l.Dept, Project = l.Project, Memo = l.Memo ?? "",
            TaxIds = GlOps.ResolveLineTaxes(m, l, ch.TaxIds, contact, TaxUse.Purchase)
        };
        if (l.Assignments is { Count: > 0 } given)
        {
            foreach (var a in given) Target(gl, a.Entry);
            line.Assign = given.Select(a => new ChargeAssign { IleNo = IleNo.From(a.Entry), Qty = a.Qty }).ToList();
            line.AssignMethod = ChargeAssignMethod.Manual;
            return line;
        }
        var target = new List<Ile>();
        foreach (var rawTarget in l.AssignTo ?? throw new ArgumentException(L.T("Item charge {0} must be assigned: give assignTo (receipt/invoice no. or entry no.) or assignments", ch.No)))
        {
            if (string.IsNullOrWhiteSpace(rawTarget))
                throw new Ledgerline.Domain.Platform.ValidationDomainException(L.T("The assignment target (assignTo) of item charge {0} cannot be empty", ch.No));
            var t = rawTarget.Trim();
            if (int.TryParse(t.TrimStart('#'), out var no)) { target.Add(Target(gl, no)); continue; }
            var doc = gl.Doc(t) ?? throw new ArgumentException(L.T("Document not found: {0}", t));
            var iles = gl.Iles.OfDoc(doc.Id).Where(e => e.Qty > 0).Select(e => Target(gl, e.No)).ToList();
            if (iles.Count == 0) throw new ArgumentException(L.T("{0} has no inbound item ledger entries that item charges can be assigned to", t));
            target.AddRange(iles);
        }
        var targets = target;
        var method = l.AssignMethod != ChargeAssignMethod.None ? l.AssignMethod
            : targets.Count == 1 ? ChargeAssignMethod.Equally
            : throw new ArgumentException(L.T("When assigning to several lines, give assignMethod: equally / amount / weight / volume"));        line.AssignMethod = method;
        line.Assign = Suggest(gl, targets.DistinctBy(e => e.No).ToList(), l.Qty, method);
        return line;
    }

    /// Only inbound purchase entries (posted receipts, or invoices that received the goods) take a purchase item charge here.
    static Ile Target(GlBook gl, int no)
    {
        var e = gl.Iles.Find(no) ?? throw new ArgumentException(L.T("No item ledger entry {0}", no));
        var doc = gl.Doc(e.DocId);
        if (e.Qty <= 0 || doc == null || doc.Kind is not (GlKind.PurchaseReceipt or GlKind.PurchaseInvoice))
            throw new ArgumentException(L.T("Item ledger entry {0} ({1}) is not a purchase receipt: in this prototype purchase item charges are only assigned to inbound entries of purchase receipts / purchase invoices", no, e.DocNo));
        return e;
    }

    /// Qty. to assign per entry by the method: equally, by amount (the receipt line's amount), by weight (quantity x gross weight), by volume (quantity x unit volume).
    /// Rounded to 5 decimals; the last line takes what is left, so the line is fully assigned.
    public static List<ChargeAssign> Suggest(GlBook gl, List<Ile> targets, decimal qty, ChargeAssignMethod method)
    {
        decimal W(Ile e) => method switch
        {
            ChargeAssignMethod.Equally => 1,
            ChargeAssignMethod.Amount => e.FixedAmount ?? 0,
            ChargeAssignMethod.Weight => e.Qty * gl.M.ItemById(e.ItemId)!.GrossWeight,
            ChargeAssignMethod.Volume => e.Qty * gl.M.ItemById(e.ItemId)!.UnitVolume,
            _ => throw new ArgumentException(L.T("This assignment method cannot be calculated automatically: {0} (equally / amount / weight / volume)", InventoryCostOps.MethodText(method)))
        };
        var total = targets.Sum(W);
        if (total == 0) throw new ArgumentException(method switch
        {
            ChargeAssignMethod.Weight => L.T("Assign by weight: the item cards do not have a gross weight"),
            ChargeAssignMethod.Volume => L.T("Assign by volume: the item cards do not have a unit volume"),
            _ => L.T("The assignment base totals 0")
        });
        var list = new List<ChargeAssign>();
        var left = qty;
        for (var i = 0; i < targets.Count; i++)
        {
            var q = i == targets.Count - 1 ? left : Math.Round(qty * W(targets[i]) / total, 5, MidpointRounding.AwayFromZero);
            left -= q;
            list.Add(new ChargeAssign { IleNo = IleNo.From(targets[i].No), Qty = q });
        }
        return list;
    }

    /// A line on a sales invoice invoicing a posted sales shipment line (BC: Get Shipment Lines).
    public static GlLine ShipmentLine(GlBook gl, GlDoc d, LineReq l)
    {
        var m = gl.M;
        if (d.Kind != GlKind.SalesInvoice) throw new ArgumentException(L.T("Only sales invoices can refer to shipment lines"));
        var shp = gl.Doc(l.ShipmentNo!) ?? throw new ArgumentException(L.T("Sales shipment not found: {0}", l.ShipmentNo));
        if (!shp.Posted || shp.Kind != GlKind.SalesShipment) throw new ArgumentException(L.T("{0} is not a posted sales shipment", l.ShipmentNo));
        var idx = (l.ShipmentLine ?? 1) - 1;
        if (idx < 0 || idx >= shp.Lines.Count) throw new ArgumentException(L.T("{0} has no line {1}", shp.No, idx + 1));
        var sl = shp.Lines[idx];
        var ile = gl.Iles.Get(sl.IleNo);
        var item = m.ItemById(ile.ItemId)!;
        var open = Math.Abs(ile.Qty) - Math.Abs(gl.Values.OfIle(ile.No).Sum(v => v.InvoicedQty));
        var qty = l.Qty > 0 ? l.Qty : open;
        if (qty <= 0 || qty > open) throw new ArgumentException(L.T("Line {1} of {0} has {2:0.####} left uninvoiced; cannot invoice {3:0.####}", shp.No, idx + 1, open, qty));
        var contact = m.PostingContact(d)!;
        var price = l.Price > 0 ? l.Price : sl.Price > 0 ? sl.Price : gl.PriceFor(OrderSide.Sales, item, contact.Id, d.Currency, qty, d.Date) ?? gl.EffectivePriceIn(item, d.Currency, d.Date, d.EnteredRate);
        return new GlLine
        {
            ItemId = ItemId.From(item.Id), Qty = qty, Price = price, ShipmentIleNo = ile.No,
            LineDiscountPct = l.LineDiscountPct != null || l.Price > 0 ? GlBook.DiscPct(l.LineDiscountPct) : sl.LineDiscountPct,
            Dept = l.Dept ?? sl.Dept, Project = l.Project ?? sl.Project, Memo = l.Memo ?? "",
            LotNo = ile.LotNo, SerialNo = ile.SerialNo, Expiry = ile.Expiry,
            TaxIds = GlOps.ResolveLineTaxes(m, l, item.SalesTaxIds, contact, TaxUse.Sale),
            VatBase = l.VatBaseAmount
        };
    }

    /// An invoice line from a posted receipt line (BC: Get Receipt Lines): no new item ledger entry; the invoice's cost
    /// replaces the receipt's expected cost on the receipt's entry.
    public static GlLine ReceiptLine(GlBook gl, GlDoc d, LineReq l)
    {
        var m = gl.M;
        if (d.Kind != GlKind.PurchaseInvoice) throw new ArgumentException(L.T("Only purchase invoices can be invoiced from receipt lines"));
        var rc = gl.Doc(l.ReceiptNo!) ?? throw new ArgumentException(L.T("Receipt not found: {0}", l.ReceiptNo));
        if (rc.Kind != GlKind.PurchaseReceipt || !rc.Posted) throw new ArgumentException(L.T("{0} is not a posted purchase receipt", rc.No));
        if (rc.ContactId != d.ContactId) throw new ArgumentException(L.T("{0} is a receipt from {1} and cannot be invoiced on another vendor's invoice", rc.No, m.ContactById(rc.ContactId)?.Name));
        if (rc.Currency != d.Currency) throw new ArgumentException(L.T("The currency of {0} differs from the invoice", rc.No));
        var invoiced = gl.InvoicedQtys();
        decimal Open(GlLine x) => gl.Iles.Get(x.IleNo).Qty - invoiced.GetValueOrDefault(x.IleNo) - d.Lines.Where(y => y.ReceiptIleNo == x.IleNo).Sum(y => y.Qty);
        var src = l.ReceiptLine is int n
            ? rc.Lines.ElementAtOrDefault(n - 1) ?? throw new ArgumentException(L.T("{0} has no line {1}", rc.No, n))
            : rc.Lines.FirstOrDefault(x => (l.Item == null || GlOps.FindItem(m, l.Item).Id == x.ItemId) && Open(x) > 0)
              ?? throw new ArgumentException(L.T("{0} has no {1} lines left to invoice", rc.No, (l.Item == null ? "" : " " + l.Item + " ")));
        var open = Open(src);
        var qty = l.Qty > 0 ? l.Qty : open;
        if (qty > open) throw new ArgumentException(L.T("Only {1:0.###} of this line of {0} is left uninvoiced", rc.No, open));
        var item = m.ItemById(src.ItemId)!;
        var contact = m.PostingContact(d);
        return new GlLine
        {
            ItemId = ItemId.From(item.Id), Qty = qty, Price = l.Price != 0 ? l.Price : src.Price, ReceiptIleNo = src.IleNo,
            LineDiscountPct = l.LineDiscountPct != null || l.Price != 0 ? GlBook.DiscPct(l.LineDiscountPct) : src.LineDiscountPct,
            LotNo = src.LotNo, SerialNo = src.SerialNo, Expiry = src.Expiry, Dept = l.Dept, Project = l.Project, Memo = l.Memo ?? "",
            TaxIds = GlOps.ResolveLineTaxes(m, l, item.PurchaseTaxIds, contact, TaxUse.Purchase)
        };
    }
}
