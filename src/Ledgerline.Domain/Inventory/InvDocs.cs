namespace Ledgerline.Domain.GeneralLedger;

// 仓库作业单据 (BC: Invt. Receipt / Invt. Shipment / Transfer Order). Each is saved as a draft (未过账) first and posts
// through GlOps.Post, so costing, item ledger and G/L stay one pipeline: receipts and shipments post an inventory
// adjustment, transfers post a location transfer.

public enum InvDocKind { Receipt, Shipment }
public enum InvDocStatus { Open, Posted }

/// 库存收货单 / 库存发货单 (BC: Invt. Receipt / Invt. Shipment). The header's 一般业务过账组 together with each item's
/// 一般产品过账组 picks the 存货调整 account from 一般过账设置; the line never picks an account.
public class InvDoc
{
    public int Id { get; set; }
    public string No { get; set; } = "";
    public InvDocKind Kind { get; set; }
    public DateTime Date { get; set; }
    public int LocationId { get; set; }
    /// 一般业务过账组 (Gen. Bus. Posting Group); blank = the blank row of 一般过账设置.
    public string GenBus { get; set; } = "";
    public string? ReasonCode { get; set; }
    public string Memo { get; set; } = "";
    public InvDocStatus Status { get; set; }
    /// The adjustment document it posted (blank while open).
    public string PostedDocNo { get; set; } = "";
    public List<InvDocLine> Lines { get; set; } = new();
}

public class InvDocLine
{
    public int LineNo { get; set; }
    public int ItemId { get; set; }
    /// Always positive: the document's kind says in or out.
    public decimal Qty { get; set; }
    /// 单位成本 on a receipt; blank = the item's current unit cost. A shipment takes stock out at its cost.
    public decimal? UnitCost { get; set; }
    public string? LotNo { get; set; }
    public string? SerialNo { get; set; }
    public DateTime? Expiry { get; set; }
}

public enum TransferStatus { Open, Shipped, Received }

/// 调拨单 (BC: Transfer Order). One step (存货设置 · 调拨步数 = 1): 过账 moves the stock straight from 调出 to 调入.
/// Two steps: 发货 moves it to the 在途仓库, 收货 moves it from there to 调入.
public class TransferDoc
{
    public int Id { get; set; }
    public string No { get; set; } = "";
    /// 发货日期 (Shipment Date); one-step transfers post on it.
    public DateTime Date { get; set; }
    /// 收货日期 (Receipt Date): set when received.
    public DateTime? ReceiptDate { get; set; }
    public int FromLocationId { get; set; }
    public int ToLocationId { get; set; }
    /// 在途仓库 the shipment went to; 0 = posted in one step.
    public int InTransitLocationId { get; set; }
    public string Memo { get; set; } = "";
    public TransferStatus Status { get; set; }
    public string ShipDocNo { get; set; } = "";
    public string ReceiveDocNo { get; set; } = "";
    public List<TransferLine> Lines { get; set; } = new();
}

public class TransferLine
{
    public int LineNo { get; set; }
    public int ItemId { get; set; }
    public decimal Qty { get; set; }
    public string? LotNo { get; set; }
    public string? SerialNo { get; set; }
}

public partial class BcMaster
{
    public List<InvDoc> InvDocs { get; set; } = new();
    public List<TransferDoc> Transfers { get; set; } = new();

    /// 存货调整 account for an item under a 一般业务过账组 (the blank group gives the same account as InvAdj).
    public Cell InvAdj(Item i, string genBus) => GenCell(genBus, i.GenProd, g => g.InvAdjAccountId, "存货调整");
}

public record InvDocLineReq(string Item, decimal Qty, decimal? UnitCost = null, string? Lot = null, string? Serial = null, DateTime? Expiry = null);
public record InvDocReq(string Kind, DateTime Date, string Location, string? GenBus = null, string? ReasonCode = null, string? Memo = null,
    List<InvDocLineReq>? Lines = null);
public record TransferLineReq(string Item, decimal Qty, string? Lot = null, string? Serial = null);
public record TransferReq(DateTime Date, string From, string To, string? Memo = null, List<TransferLineReq>? Lines = null);

public static class InvDocOps
{
    static int NextNo(IEnumerable<string> nos, string prefix) =>
        nos.Where(x => x.StartsWith(prefix + "-"))
            .Select(x => int.TryParse(x[(prefix.Length + 1)..], out var n) ? n : 0).DefaultIfEmpty(0).Max() + 1;

    public static string KindText(this InvDocKind k) => k == InvDocKind.Receipt ? "库存收货单" : "库存发货单";
    public static string StatusText(this InvDocStatus s) => s == InvDocStatus.Open ? "未过账" : "已过账";
    public static string StatusText(this TransferStatus s) => s switch
    {
        TransferStatus.Open => "未过账",
        TransferStatus.Shipped => "已发货",
        _ => "已收货"
    };

    public static InvDocKind ParseKind(string k) => k.Trim().ToLowerInvariant() switch
    {
        "receipt" or "收货" or "收货单" or "库存收货单" => InvDocKind.Receipt,
        "shipment" or "发货" or "发货单" or "库存发货单" => InvDocKind.Shipment,
        _ => throw new ArgumentException($"单据类型看不懂：{k}（receipt / shipment）")
    };

    // ---------- 库存收货单 / 库存发货单 ----------

    /// Save a draft: a new one when no is blank, else replace the open draft's header and lines.
    public static InvDoc SaveDoc(BcMaster m, string? no, InvDocReq r)
    {
        m.RequireModule(BookModule.Inventory);
        var kind = ParseKind(r.Kind);
        var loc = m.RequireLocationId(r.Location, kind.KindText());
        var bus = r.GenBus?.Trim() ?? "";
        if (bus != "" && m.GenBusGroups.All(g => g.Code != bus)) throw new ArgumentException($"找不到一般业务过账组：{bus}");
        if (r.ReasonCode != null && m.ReasonCodes.All(x => x.Code != r.ReasonCode)) throw new ArgumentException($"找不到原因代码：{r.ReasonCode}");
        var lines = Lines(m, kind, r.Lines ?? []);

        InvDoc d;
        Dictionary<string, string?>? before = null;
        if (string.IsNullOrWhiteSpace(no))
        {
            var prefix = kind == InvDocKind.Receipt ? "IR" : "IS";
            d = new InvDoc { Id = m.NextId(), No = $"{prefix}-{NextNo(m.InvDocs.Select(x => x.No), prefix):000}", Kind = kind };
            m.InvDocs.Add(d);
        }
        else
        {
            d = OpenDoc(m, no);
            if (d.Kind != kind) throw new ArgumentException($"{d.No} 是{d.Kind.KindText()}，不能改成{kind.KindText()}");
            before = DraftLog.Snap(m, d);
        }
        d.Date = r.Date.Date;
        d.LocationId = loc.Value;
        d.GenBus = bus;
        d.ReasonCode = r.ReasonCode;
        d.Memo = r.Memo?.Trim() ?? "";
        d.Lines = lines;
        if (before == null) DraftLog.Created(m, kind.KindText(), d.No);
        else DraftLog.Changed(m, kind.KindText(), d.No, before, d);
        return d;
    }

    static List<InvDocLine> Lines(BcMaster m, InvDocKind kind, List<InvDocLineReq> req)
    {
        var lines = new List<InvDocLine>();
        foreach (var (l, n) in req.Select((l, i) => (l, i + 1)))
        {
            var item = GlOps.FindItem(m, l.Item);
            if (item.Type != ItemType.Inventory) throw new ArgumentException($"第 {n} 行 {item.Name} 不是库存商品");
            if (l.Qty <= 0) throw new ArgumentException($"第 {n} 行数量要大于 0");
            if (l.UnitCost < 0) throw new ArgumentException($"第 {n} 行单位成本不能是负数");
            if (item.Tracking == TrackingCode.Serial && l.Qty != 1) throw new ArgumentException($"第 {n} 行 {item.Name} 按序列号管理，每行数量只能是 1");
            lines.Add(new InvDocLine
            {
                LineNo = n, ItemId = item.Id, Qty = l.Qty,
                UnitCost = kind == InvDocKind.Receipt ? l.UnitCost : null,
                LotNo = item.Tracking.UsesLot() && !string.IsNullOrWhiteSpace(l.Lot) ? l.Lot.Trim() : null,
                SerialNo = item.Tracking == TrackingCode.Serial && !string.IsNullOrWhiteSpace(l.Serial) ? l.Serial.Trim() : null,
                Expiry = item.Tracking == TrackingCode.LotExpiry && kind == InvDocKind.Receipt ? l.Expiry : null
            });
        }
        return lines;
    }

    static InvDoc OpenDoc(BcMaster m, string no)
    {
        var d = m.InvDocs.FirstOrDefault(x => x.No == no) ?? throw new ArgumentException($"找不到单据：{no}");
        if (d.Status != InvDocStatus.Open) throw new ArgumentException($"{no} 已过账");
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
    /// 一般过账设置 (header 一般业务过账组 × item 一般产品过账组).
    public static InvDoc PostDoc(GlBook gl, string no)
    {
        var m = gl.M;
        var d = OpenDoc(m, no);
        if (d.Lines.Count == 0) throw new ArgumentException($"{d.No} 没有行");
        var sign = d.Kind == InvDocKind.Receipt ? 1 : -1;
        var lines = d.Lines.Select(l =>
        {
            var item = m.ItemById(l.ItemId)!;
            if (item.Tracking.UsesLot() && l.LotNo == null) throw new ArgumentException($"第 {l.LineNo} 行 {item.Name} 要填批号");
            if (item.Tracking == TrackingCode.Serial && l.SerialNo == null) throw new ArgumentException($"第 {l.LineNo} 行 {item.Name} 要填序列号");
            if (item.Tracking == TrackingCode.LotExpiry && d.Kind == InvDocKind.Receipt && l.Expiry == null) throw new ArgumentException($"第 {l.LineNo} 行 {item.Name} 要填到期日");
            return new LineReq(item.Name, sign * l.Qty, 0, null, null, 0, 0, d.Memo == "" ? null : d.Memo,
                Lot: l.LotNo, Serial: l.SerialNo, Expiry: l.Expiry,
                CostAmount: l.UnitCost is decimal c ? c * l.Qty : null,
                OffsetAccount: d.GenBus == "" ? null : m.Code(m.InvAdj(item, d.GenBus).Id));
        }).ToList();
        var posted = GlOps.Post(gl, new DocReq("adjustment", d.Date, null, m.LocName(d.LocationId), null, lines, ReasonCode: d.ReasonCode,
            Comment: d.Memo == "" ? null : d.Memo));
        posted.Origin = $"{d.Kind.KindText()} {d.No}";
        d.PostedDocNo = posted.No;
        d.Status = InvDocStatus.Posted;
        return d;
    }

    // ---------- 调拨单 ----------

    public static TransferDoc SaveTransfer(BcMaster m, string? no, TransferReq r)
    {
        m.RequireModule(BookModule.Inventory);
        m.RequireInvFeature(InvFeature.MultiLocation);
        var from = m.RequireLocationId(r.From, "调出仓库").Value;
        var to = m.RequireLocationId(r.To, "调入仓库").Value;
        if (from == to) throw new ArgumentException("调出仓库和调入仓库不能相同");
        var transit = m.InvSetup.InTransitLocationId;
        if (transit != 0 && (from == transit || to == transit)) throw new ArgumentException($"{m.LocName(transit)} 是在途仓库，不能直接调出或调入");
        var lines = new List<TransferLine>();
        foreach (var (l, n) in (r.Lines ?? []).Select((l, i) => (l, i + 1)))
        {
            var item = GlOps.FindItem(m, l.Item);
            if (item.Type != ItemType.Inventory) throw new ArgumentException($"第 {n} 行 {item.Name} 不是库存商品");
            if (l.Qty <= 0) throw new ArgumentException($"第 {n} 行数量要大于 0");
            if (item.Tracking == TrackingCode.Serial && l.Qty != 1) throw new ArgumentException($"第 {n} 行 {item.Name} 按序列号管理，每行数量只能是 1");
            lines.Add(new TransferLine
            {
                LineNo = n, ItemId = item.Id, Qty = l.Qty,
                LotNo = item.Tracking.UsesLot() && !string.IsNullOrWhiteSpace(l.Lot) ? l.Lot.Trim() : null,
                SerialNo = item.Tracking == TrackingCode.Serial && !string.IsNullOrWhiteSpace(l.Serial) ? l.Serial.Trim() : null
            });
        }

        TransferDoc t;
        Dictionary<string, string?>? before = null;
        if (string.IsNullOrWhiteSpace(no))
        {
            t = new TransferDoc { Id = m.NextId(), No = $"TO-{NextNo(m.Transfers.Select(x => x.No), "TO"):000}" };
            m.Transfers.Add(t);
        }
        else
        {
            t = OpenTransfer(m, no);
            before = DraftLog.Snap(m, t);
        }
        t.Date = r.Date.Date;
        t.FromLocationId = from;
        t.ToLocationId = to;
        t.Memo = r.Memo?.Trim() ?? "";
        t.Lines = lines;
        if (before == null) DraftLog.Created(m, "调拨单", t.No);
        else DraftLog.Changed(m, "调拨单", t.No, before, t);
        return t;
    }

    static TransferDoc FindTransfer(BcMaster m, string no) =>
        m.Transfers.FirstOrDefault(x => x.No == no) ?? throw new ArgumentException($"找不到调拨单：{no}");

    static TransferDoc OpenTransfer(BcMaster m, string no)
    {
        var t = FindTransfer(m, no);
        if (t.Status != TransferStatus.Open) throw new ArgumentException($"{no} {t.Status.StatusText()}，不能再改");
        return t;
    }

    public static TransferDoc DeleteTransfer(BcMaster m, string no)
    {
        var t = OpenTransfer(m, no);
        m.Transfers.Remove(t);
        DraftLog.Deleted(m, "调拨单", t.No);
        return t;
    }

    static GlDoc PostMove(GlBook gl, TransferDoc t, DateTime date, int from, int to, string what)
    {
        var m = gl.M;
        if (t.Lines.Count == 0) throw new ArgumentException($"{t.No} 没有行");
        var lines = t.Lines.Select(l =>
        {
            var item = m.ItemById(l.ItemId)!;
            if (item.Tracking.UsesLot() && l.LotNo == null) throw new ArgumentException($"第 {l.LineNo} 行 {item.Name} 要填批号");
            if (item.Tracking == TrackingCode.Serial && l.SerialNo == null) throw new ArgumentException($"第 {l.LineNo} 行 {item.Name} 要填序列号");
            return new LineReq(item.Name, l.Qty, 0, null, null, 0, 0, t.Memo == "" ? null : t.Memo, Lot: l.LotNo, Serial: l.SerialNo);
        }).ToList();
        var d = GlOps.Post(gl, new DocReq("transfer", date, null, m.LocName(from), m.LocName(to), lines, Comment: t.Memo == "" ? null : t.Memo));
        d.Origin = $"{what} {t.No}";
        return d;
    }

    /// One step (调拨步数 = 1): 调出 → 调入 on the shipment date.
    public static TransferDoc PostTransfer(GlBook gl, string no)
    {
        var m = gl.M;
        var t = OpenTransfer(m, no);
        if (m.InvSetup.TransferSteps == 2) throw new ArgumentException("存货设置是两步调拨：先发货，再收货");
        var d = PostMove(gl, t, t.Date, t.FromLocationId, t.ToLocationId, "调拨单");
        t.ShipDocNo = d.No;
        t.ReceiveDocNo = d.No;
        t.ReceiptDate = t.Date;
        t.Status = TransferStatus.Received;
        return t;
    }

    /// Two steps, step 1: 调出 → 在途仓库 on the shipment date.
    public static TransferDoc ShipTransfer(GlBook gl, string no)
    {
        var m = gl.M;
        var t = OpenTransfer(m, no);
        if (m.InvSetup.TransferSteps != 2) throw new ArgumentException("存货设置是一步调拨：直接过账");
        var transit = m.InvSetup.InTransitLocationId;
        if (transit == 0 || m.LocationById(transit) == null) throw new ArgumentException("两步调拨要先在存货设置里选在途仓库");
        var d = PostMove(gl, t, t.Date, t.FromLocationId, transit, "调拨发货");
        t.InTransitLocationId = transit;
        t.ShipDocNo = d.No;
        t.Status = TransferStatus.Shipped;
        return t;
    }

    /// Two steps, step 2: 在途仓库 → 调入 on the receipt date.
    public static TransferDoc ReceiveTransfer(GlBook gl, string no, DateTime date)
    {
        var m = gl.M;
        var t = FindTransfer(m, no);
        if (t.Status != TransferStatus.Shipped) throw new ArgumentException($"{no} {t.Status.StatusText()}，只有已发货的调拨单能收货");
        if (date.Date < t.Date) throw new ArgumentException($"收货日期不能早于发货日期 {t.Date:yyyy-MM-dd}");
        var d = PostMove(gl, t, date.Date, t.InTransitLocationId, t.ToLocationId, "调拨收货");
        t.ReceiveDocNo = d.No;
        t.ReceiptDate = date.Date;
        t.Status = TransferStatus.Received;
        return t;
    }
}
