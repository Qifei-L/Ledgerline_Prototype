namespace Ledgerline.Domain.GeneralLedger;

// Warehouse documents (BC: Invt. Receipt / Invt. Shipment / Transfer Order). Each is saved as a draft (Unposted) first and posts
// through GlOps.Post, so costing, item ledger and G/L stay one pipeline: receipts and shipments post an inventory
// adjustment, transfers post a location transfer.

public enum InvDocKind { Receipt, Shipment }
public enum InvDocStatus { Open, Posted }

/// Inventory receipt / inventory shipment (BC: Invt. Receipt / Invt. Shipment). The header's general business posting group together with each item's
/// general product posting group picks the inventory adjustment account from General posting setup; the line never picks an account.
public class InvDoc
{
    /// Version: new = 1, add 1 on every save (for the concurrent-change check).
    public int Version { get; set; } = 1;
    public int Id { get; set; }
    public string No { get; set; } = "";
    public InvDocKind Kind { get; set; }
    public DateTime Date { get; set; }
    /// Document date (blank = the posting date).
    public DateTime? DocumentDate { get; set; }
    public int LocationId { get; set; }
    /// Gen. Bus. Posting Group; blank = the blank row of General posting setup.
    public string GenBus { get; set; } = "";
    public string? ReasonCode { get; set; }
    public string Memo { get; set; } = "";
    /// Department, project: used for lines that did not fill them in (and if there is none either, the item / account default).
    public string? Dept { get; set; }
    public string? Project { get; set; }
    public InvDocStatus Status { get; set; }
    /// The adjustment document it posted (blank while open).
    public string PostedDocNo { get; set; } = "";
    /// Corrected from: the posted document this draft corrects (its posting first reverses it); null = an ordinary draft.
    public string? CorrectsDocNo { get; set; }
    public List<InvDocLine> Lines { get; set; } = new();
}

public class InvDocLine
{
    public int LineNo { get; set; }
    public int ItemId { get; set; }
    /// Always positive: the document's kind says in or out.
    public decimal Qty { get; set; }
    /// Unit cost on a receipt; blank = the item's current unit cost. A shipment takes stock out at its cost.
    public decimal? UnitCost { get; set; }
    public string? LotNo { get; set; }
    public string? SerialNo { get; set; }
    public DateTime? Expiry { get; set; }
    public string? Dept { get; set; }
    public string? Project { get; set; }
}

public enum TransferStatus { Open, Shipped, Received }

/// Transfer Order (BC: Transfer Order). One step (Inventory setup - transfer steps = 1): posting moves the stock straight from transfer-out to transfer-in.
/// Two steps: shipping moves it to the in-transit warehouse, receiving moves it from there to transfer-in.
public class TransferDoc
{
    /// Version: new = 1, add 1 on every save (for the concurrent-change check).
    public int Version { get; set; } = 1;
    public int Id { get; set; }
    public string No { get; set; } = "";
    /// Shipment Date; one-step transfers post on it.
    public DateTime Date { get; set; }
    /// Receipt Date: set when received.
    public DateTime? ReceiptDate { get; set; }
    /// Document date (blank = the posting date).
    public DateTime? DocumentDate { get; set; }
    public int FromLocationId { get; set; }
    public int ToLocationId { get; set; }
    /// The in-transit warehouse the shipment went to; 0 = posted in one step.
    public int InTransitLocationId { get; set; }
    public string Memo { get; set; } = "";
    public string? ReasonCode { get; set; }
    public string? Dept { get; set; }
    public string? Project { get; set; }
    public TransferStatus Status { get; set; }
    public string ShipDocNo { get; set; } = "";
    public string ReceiveDocNo { get; set; } = "";
    /// Corrected from: the posted transfer (its shipment) this draft corrects (its posting first reverses it); null = an ordinary draft.
    public string? CorrectsDocNo { get; set; }
    public List<TransferLine> Lines { get; set; } = new();
}

public class TransferLine
{
    public int LineNo { get; set; }
    public int ItemId { get; set; }
    public decimal Qty { get; set; }
    public string? LotNo { get; set; }
    public string? SerialNo { get; set; }
    public string? Dept { get; set; }
    public string? Project { get; set; }
}

public partial class BcMaster
{
    [System.Text.Json.Serialization.JsonConverter(typeof(Ledgerline.Domain.Tables.RowTableJson))]
    public Ledgerline.Domain.Tables.IInvDocTable InvDocs { get; set; } = new Ledgerline.Domain.Tables.MemInvDocTable();
    [System.Text.Json.Serialization.JsonConverter(typeof(Ledgerline.Domain.Tables.RowTableJson))]
    public Ledgerline.Domain.Tables.ITransferOrderTable Transfers { get; set; } = new Ledgerline.Domain.Tables.MemTransferOrderTable();

    /// Inventory adjustment account for an item under a general business posting group (the blank group gives the same account as InvAdj).
    public Cell InvAdj(Item i, string genBus) => GenCell(genBus, i.GenProd, g => g.InvAdjAccountId, L.T("Inventory adjustment"));
}

public record InvDocLineReq(string Item, decimal Qty, decimal? UnitCost = null, string? Lot = null, string? Serial = null, DateTime? Expiry = null,
    string? Dept = null, string? Project = null);
public record InvDocReq(string Kind, DateTime Date, string Location, string? GenBus = null, string? ReasonCode = null, string? Memo = null,
    List<InvDocLineReq>? Lines = null, string? Dept = null, string? Project = null, DateTime? DocumentDate = null, int? Version = null);
public record TransferLineReq(string Item, decimal Qty, string? Lot = null, string? Serial = null, string? Dept = null, string? Project = null);
public record TransferReq(DateTime Date, string From, string To, string? Memo = null, List<TransferLineReq>? Lines = null,
    string? ReasonCode = null, string? Dept = null, string? Project = null, DateTime? DocumentDate = null, int? Version = null);

public static class InvDocOps
{
    static int NextNo(IEnumerable<string> nos, string prefix) =>
        nos.Where(x => x.StartsWith(prefix + "-"))
            .Select(x => int.TryParse(x[(prefix.Length + 1)..], out var n) ? n : 0).DefaultIfEmpty(0).Max() + 1;

    public static string KindText(this InvDocKind k) => k == InvDocKind.Receipt ? L.T("Inventory receipt") : L.T("Inventory shipment");
    public static string StatusText(this InvDocStatus s) => s == InvDocStatus.Open ? L.T("Not posted") : L.T("Posted");
    public static string StatusText(this TransferStatus s) => s switch
    {
        TransferStatus.Open => L.T("Not posted"),
        TransferStatus.Shipped => L.T("Shipped"),
        _ => L.T("Received")
    };

    public static InvDocKind ParseKind(string k) => L.Norm(k.Trim().ToLowerInvariant()) switch
    {
        "receipt" or "Goods receipt" or "Receipt" or "Inventory receipt" => InvDocKind.Receipt,
        "shipment" or "Shipping" or "Ship" or "Shipment" or "Inventory shipment" => InvDocKind.Shipment,
        _ => throw new ArgumentException(L.T("Unknown document type: {0} (receipt / shipment)", k))
    };

    // ---------- Inventory receipt / inventory shipment ----------

    /// Save a draft: a new one when no is blank, else replace the open draft's header and lines.
    public static InvDoc SaveDoc(BcMaster m, string? no, InvDocReq r)
    {
        m.RequireModule(BookModule.Inventory);
        var kind = ParseKind(r.Kind);
        var loc = m.RequireLocationId(r.Location, kind.KindText());
        var bus = r.GenBus?.Trim() ?? "";
        if (bus != "" && m.GenBusGroups.All(g => g.Code != bus)) throw new ArgumentException(L.T("Gen. business posting group not found: {0}", bus));
        if (r.ReasonCode != null && m.ReasonCodes.All(x => x.Code != r.ReasonCode)) throw new ArgumentException(L.T("Reason code not found: {0}", r.ReasonCode));
        var lines = Lines(m, kind, r.Lines ?? []);

        InvDoc d;
        Dictionary<string, string?>? before = null;
        if (string.IsNullOrWhiteSpace(no))
        {
            var prefix = kind == InvDocKind.Receipt ? "IR" : "IS";
            d = new InvDoc { Id = m.NextId(), No = $"{prefix}-{m.InvDocs.NextSeq(prefix):000}", Kind = kind };
            m.InvDocs.Add(d);
        }
        else
        {
            d = OpenDoc(m, no);
            DraftVersion.Check(d.Version, r.Version);
            if (d.Kind != kind) throw new ArgumentException(L.T("{0} is {1} and cannot be changed to {2}", d.No, d.Kind.KindText(), kind.KindText()));
            before = DraftLog.Snap(m, d);
        }
        d.Date = r.Date.Date;
        d.DocumentDate = GlBook.DocDate(r.DocumentDate, r.Date);
        d.LocationId = loc.Value;
        d.GenBus = bus;
        d.ReasonCode = r.ReasonCode;
        d.Memo = r.Memo?.Trim() ?? "";
        d.Dept = Blank(r.Dept); d.Project = Blank(r.Project);
        d.Lines = lines;
        if (before == null) DraftLog.Created(m, kind.KindText(), d.No);
        else { d.Version++; DraftLog.Changed(m, kind.KindText(), d.No, before, d); }
        return d;
    }

    /// Draft lines as typed: a line may still lack its item (blank Item = 0) or quantity (0); a serial-tracked line's
    /// quantity is not held to 1 yet. Those are checked when it posts (CheckLines).
    static List<InvDocLine> Lines(BcMaster m, InvDocKind kind, List<InvDocLineReq> req)
    {
        var lines = new List<InvDocLine>();
        foreach (var (l, n) in req.Select((l, i) => (l, i + 1)))
        {
            var item = string.IsNullOrWhiteSpace(l.Item) ? null : GlOps.FindItem(m, l.Item);
            if (item != null && item.Type != ItemType.Inventory) throw new ArgumentException(L.T("Line {0}: {1} is not an inventory item", n, item.Name));
            if (l.Qty < 0) throw new ArgumentException(L.T("Line {0}: quantity has to be greater than 0", n));
            if (l.UnitCost < 0) throw new ArgumentException(L.T("Line {0}: unit cost cannot be negative", n));
            var tracking = item?.Tracking ?? TrackingCode.None;
            lines.Add(new InvDocLine
            {
                LineNo = n, ItemId = item?.Id ?? 0, Qty = l.Qty,
                UnitCost = kind == InvDocKind.Receipt ? l.UnitCost : null,
                LotNo = tracking.UsesLot() && !string.IsNullOrWhiteSpace(l.Lot) ? l.Lot.Trim() : null,
                SerialNo = tracking == TrackingCode.Serial && !string.IsNullOrWhiteSpace(l.Serial) ? l.Serial.Trim() : null,
                Expiry = tracking == TrackingCode.LotExpiry && kind == InvDocKind.Receipt ? l.Expiry : null,
                Dept = Blank(l.Dept), Project = Blank(l.Project)
            });
        }
        return lines;
    }

    static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    /// The line checks a draft skips while it is being typed, made before it posts: every line has an inventory item and
    /// a quantity above 0, and a serial-tracked line has quantity 1.
    static void CheckLines(BcMaster m, IEnumerable<(int LineNo, int ItemId, decimal Qty)> lines)
    {
        foreach (var (n, itemId, qty) in lines)
        {
            var item = m.ItemById(itemId) ?? throw new ArgumentException(L.T("Line {0}: select an item", n));
            if (qty <= 0) throw new ArgumentException(L.T("Line {0}: quantity has to be greater than 0", n));
            if (item.Tracking == TrackingCode.Serial && qty != 1) throw new ArgumentException(L.T("Line {0}: {1} is tracked by serial no., so the quantity per line can only be 1", n, item.Name));
        }
    }

    static InvDoc OpenDoc(BcMaster m, string no)
    {
        var d = m.InvDocs.ByNo(no) ?? throw new ArgumentException(L.T("Document not found: {0}", no));
        if (d.Status != InvDocStatus.Open) throw new ArgumentException(L.T("{0} is already posted", no));
        return d;
    }

    public static InvDoc DeleteDoc(BcMaster m, string no)
    {
        var d = OpenDoc(m, no);
        m.InvDocs.Remove(d);
        DraftLog.Deleted(m, d.Kind.KindText(), d.No);
        return d;
    }

    /// Post as one inventory adjustment: receipts in (+), shipments out (−); the offset account comes from
    /// General posting setup (header general business posting group x item general product posting group).
    public static InvDoc PostDoc(GlBook gl, string no)
    {
        var m = gl.M;
        var d = OpenDoc(m, no);
        if (d.CorrectsDocNo is { } fix && !gl.InCorrection) return PostedDocOps.PostCorrection(gl, fix, () => PostDoc(gl, no));
        if (d.Lines.Count == 0) throw new ArgumentException(L.T("{0} has no lines", d.No));
        CheckLines(m, d.Lines.Select(l => (l.LineNo, l.ItemId, l.Qty)));
        var sign = d.Kind == InvDocKind.Receipt ? 1 : -1;
        var lines = d.Lines.Select(l =>
        {
            var item = m.ItemById(l.ItemId)!;
            if (item.Tracking.UsesLot() && l.LotNo == null) throw new ArgumentException(L.T("Line {0}: {1} needs a lot no.", l.LineNo, item.Name));
            if (item.Tracking == TrackingCode.Serial && l.SerialNo == null) throw new ArgumentException(L.T("Line {0}: {1} needs a serial no.", l.LineNo, item.Name));
            if (item.Tracking == TrackingCode.LotExpiry && d.Kind == InvDocKind.Receipt && l.Expiry == null) throw new ArgumentException(L.T("Line {0}: {1} needs an expiry date", l.LineNo, item.Name));
            return new LineReq(item.Name, sign * l.Qty, 0, null, null, 0, 0, d.Memo == "" ? null : d.Memo, Dept: l.Dept, Project: l.Project,
                Lot: l.LotNo, Serial: l.SerialNo, Expiry: l.Expiry,
                CostAmount: l.UnitCost is decimal c ? c * l.Qty : null,
                OffsetAccount: d.GenBus == "" ? null : m.Code(m.InvAdj(item, d.GenBus).Id));
        }).ToList();
        var posted = GlOps.Post(gl, new DocReq("adjustment", d.Date, null, m.LocName(d.LocationId), null, lines, ReasonCode: d.ReasonCode,
            Comment: d.Memo == "" ? null : d.Memo, Dept: d.Dept, Project: d.Project, DocumentDate: d.DocumentDate));
        posted.Origin = $"{d.Kind.KindText()} {d.No}";
        d.PostedDocNo = posted.No;
        d.Status = InvDocStatus.Posted;
        return d;
    }

    // ---------- Transfer orders ----------

    public static TransferDoc SaveTransfer(BcMaster m, string? no, TransferReq r)
    {
        m.RequireModule(BookModule.Inventory);
        m.RequireInvFeature(InvFeature.MultiLocation);
        var from = m.RequireLocationId(r.From, L.T("From warehouse")).Value;
        var to = m.RequireLocationId(r.To, L.T("To warehouse")).Value;
        // Transfer-out and transfer-in may be the same for now (the warehouse is being changed) and the draft is still saved; checked before posting / shipping (CheckTransfer).
        var transit = m.InvSetup.InTransitLocationId;
        if (transit != 0 && (from == transit || to == transit)) throw new ArgumentException(L.T("{0} is an in-transit warehouse and cannot be used directly for transfers out or in", m.LocName(transit)));
        var lines = new List<TransferLine>();
        foreach (var (l, n) in (r.Lines ?? []).Select((l, i) => (l, i + 1)))
        {
            // Like receipts / shipments: item and quantity may still be missing; checked when it posts.
            var item = string.IsNullOrWhiteSpace(l.Item) ? null : GlOps.FindItem(m, l.Item);
            if (item != null && item.Type != ItemType.Inventory) throw new ArgumentException(L.T("Line {0}: {1} is not an inventory item", n, item.Name));
            if (l.Qty < 0) throw new ArgumentException(L.T("Line {0}: quantity has to be greater than 0", n));
            var tracking = item?.Tracking ?? TrackingCode.None;
            lines.Add(new TransferLine
            {
                LineNo = n, ItemId = item?.Id ?? 0, Qty = l.Qty,
                LotNo = tracking.UsesLot() && !string.IsNullOrWhiteSpace(l.Lot) ? l.Lot.Trim() : null,
                SerialNo = tracking == TrackingCode.Serial && !string.IsNullOrWhiteSpace(l.Serial) ? l.Serial.Trim() : null,
                Dept = Blank(l.Dept), Project = Blank(l.Project)
            });
        }
        var reason = Blank(r.ReasonCode);
        if (reason != null && m.ReasonCodes.All(x => x.Code != reason)) throw new ArgumentException(L.T("Reason code not found: {0}", reason));

        TransferDoc t;
        Dictionary<string, string?>? before = null;
        if (string.IsNullOrWhiteSpace(no))
        {
            t = new TransferDoc { Id = m.NextId(), No = $"TO-{m.Transfers.NextSeq("TO"):000}" };
            m.Transfers.Add(t);
        }
        else
        {
            t = OpenTransfer(m, no);
            DraftVersion.Check(t.Version, r.Version);
            before = DraftLog.Snap(m, t);
        }
        t.Date = r.Date.Date;
        t.DocumentDate = GlBook.DocDate(r.DocumentDate, r.Date);
        t.FromLocationId = from;
        t.ToLocationId = to;
        t.Memo = r.Memo?.Trim() ?? "";
        t.ReasonCode = reason; t.Dept = Blank(r.Dept); t.Project = Blank(r.Project);
        t.Lines = lines;
        if (before == null) DraftLog.Created(m, L.T("Transfer order"), t.No);
        else { t.Version++; DraftLog.Changed(m, L.T("Transfer order"), t.No, before, t); }
        return t;
    }

    static TransferDoc FindTransfer(BcMaster m, string no) =>
        m.Transfers.ByNo(no) ?? throw new ArgumentException(L.T("Transfer order not found: {0}", no));

    static TransferDoc OpenTransfer(BcMaster m, string no)
    {
        var t = FindTransfer(m, no);
        if (t.Status != TransferStatus.Open) throw new ArgumentException(L.T("{0} {1} and can no longer be changed", no, t.Status.StatusText()));
        return t;
    }

    public static TransferDoc DeleteTransfer(BcMaster m, string no)
    {
        var t = OpenTransfer(m, no);
        m.Transfers.Remove(t);
        DraftLog.Deleted(m, L.T("Transfer order"), t.No);
        return t;
    }

    /// What a transfer draft may still have wrong while it is typed, checked before posting / shipping.
    static void CheckTransfer(BcMaster m, TransferDoc t)
    {
        if (t.FromLocationId == t.ToLocationId) throw new ArgumentException(L.T("From warehouse and to warehouse cannot be the same"));
        CheckLines(m, t.Lines.Select(l => (l.LineNo, l.ItemId, l.Qty)));
    }

    static GlDoc PostMove(GlBook gl, TransferDoc t, DateTime date, int from, int to, string what)
    {
        var m = gl.M;
        if (t.Lines.Count == 0) throw new ArgumentException(L.T("{0} has no lines", t.No));
        var lines = t.Lines.Select(l =>
        {
            var item = m.ItemById(l.ItemId)!;
            if (item.Tracking.UsesLot() && l.LotNo == null) throw new ArgumentException(L.T("Line {0}: {1} needs a lot no.", l.LineNo, item.Name));
            if (item.Tracking == TrackingCode.Serial && l.SerialNo == null) throw new ArgumentException(L.T("Line {0}: {1} needs a serial no.", l.LineNo, item.Name));
            return new LineReq(item.Name, l.Qty, 0, null, null, 0, 0, t.Memo == "" ? null : t.Memo, Dept: l.Dept, Project: l.Project, Lot: l.LotNo, Serial: l.SerialNo);
        }).ToList();
        var d = GlOps.Post(gl, new DocReq("transfer", date, null, m.LocName(from), m.LocName(to), lines, Comment: t.Memo == "" ? null : t.Memo,
            ReasonCode: t.ReasonCode, Dept: t.Dept, Project: t.Project, DocumentDate: t.DocumentDate));
        d.Origin = $"{what} {t.No}";
        return d;
    }

    /// One step (transfer steps = 1): transfer-out -> transfer-in on the shipment date.
    public static TransferDoc PostTransfer(GlBook gl, string no)
    {
        var m = gl.M;
        var t = OpenTransfer(m, no);
        if (t.CorrectsDocNo is { } fix && !gl.InCorrection) return PostedDocOps.PostCorrection(gl, fix, () => PostTransfer(gl, no));
        if (m.InvSetup.TransferSteps == 2) throw new ArgumentException(L.T("Inventory setup uses two-step transfers: ship first, then receive"));
        CheckTransfer(m, t);
        var d = PostMove(gl, t, t.Date, t.FromLocationId, t.ToLocationId, L.T("Transfer order"));
        t.ShipDocNo = d.No;
        t.ReceiveDocNo = d.No;
        t.ReceiptDate = t.Date;
        t.Status = TransferStatus.Received;
        return t;
    }

    /// Two steps, step 1: transfer-out -> in-transit warehouse on the shipment date.
    public static TransferDoc ShipTransfer(GlBook gl, string no)
    {
        var m = gl.M;
        var t = OpenTransfer(m, no);
        if (t.CorrectsDocNo is { } fix && !gl.InCorrection) return PostedDocOps.PostCorrection(gl, fix, () => ShipTransfer(gl, no));
        if (m.InvSetup.TransferSteps != 2) throw new ArgumentException(L.T("Inventory setup uses one-step transfers: post directly"));
        var transit = m.InvSetup.InTransitLocationId;
        if (transit == 0 || m.LocationById(transit) == null) throw new ArgumentException(L.T("Two-step transfers need an in-transit warehouse selected in inventory setup first"));
        CheckTransfer(m, t);
        var d = PostMove(gl, t, t.Date, t.FromLocationId, transit, L.T("Transfer shipment"));
        t.InTransitLocationId = transit;
        t.ShipDocNo = d.No;
        t.Status = TransferStatus.Shipped;
        return t;
    }

    /// Two steps, step 2: in-transit warehouse -> transfer-in on the receipt date.
    public static TransferDoc ReceiveTransfer(GlBook gl, string no, DateTime date)
    {
        var m = gl.M;
        var t = FindTransfer(m, no);
        if (t.Status != TransferStatus.Shipped) throw new ArgumentException(L.T("{0} {1}: only shipped transfer orders can be received", no, t.Status.StatusText()));
        if (date.Date < t.Date) throw new ArgumentException(L.T("Receipt date cannot be earlier than the shipment date {0:yyyy-MM-dd}", t.Date));
        var d = PostMove(gl, t, date.Date, t.InTransitLocationId, t.ToLocationId, L.T("Transfer receipt"));
        t.ReceiveDocNo = d.No;
        t.ReceiptDate = date.Date;
        t.Status = TransferStatus.Received;
        return t;
    }
}
