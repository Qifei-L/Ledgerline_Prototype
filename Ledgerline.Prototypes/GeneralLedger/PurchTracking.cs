using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Ledgerline.Prototypes.GeneralLedger;

// 采购单据的商品追踪和更正 (docs/ui-skeleton.md §6, BC):
// - 商品追踪行 (Item Tracking Lines, page 6510) on a purchase order / invoice / credit memo / return order line: several serials or
//   lots per line with 数量（基本）, 待处理数量（基本）and 待开票数量（基本）(Quantity (Base), Qty. to Handle (Base), Qty. to Invoice
//   (Base)); 分配序列号 / 分配批号 (Assign Serial No. / Assign Lot No.) from the item's 序列号编号系列 / 批号编号系列 (Serial Nos. /
//   Lot Nos.), 创建自定义序列号 (Create Customized SN), typed in, or 选择分录 (Select Entries) from stock for returns. Posting checks the
//   tracking against the quantity it posts, as BC does, and writes one item ledger entry per serial / lot (as the REST path does).
// - 获取收货行 (Get Receipt Lines) on an invoice and 获取退货发货行 (Get Return Shipment Lines) on a credit memo: the invoice line
//   invoices the posted receipt line (its item ledger entry), and the order's 已开票数量 follows.
// - 撤销收货 / 撤销退货发货 (Undo Receipt / Undo Return Shipment): a correction line on the posted document, an item ledger entry
//   applied to the original one that takes back its quantity and expected cost; the order's received / shipped quantity comes back.
// - 更正 / 取消 / 创建更正贷项通知单 (Correct / Cancel / Create Corrective Credit Memo) of a posted purchase invoice.
// - 核销分录 (Apply Entries) on a credit memo / return order: vendor ledger entries marked with the document's 核销 ID are applied
//   to it when it posts (VendorApply.cs has the page).

/// One line of 商品追踪行 (BC: the Tracking Specification / Reservation Entry of a purchase line). Quantities in the item's base unit.
public class PurchTrackLine
{
    public int EntryNo { get; set; }
    public string? SerialNo { get; set; }
    public string? LotNo { get; set; }
    /// 到期日期 (Expiration Date) of an inbound lot (批号+到期日 items).
    public DateTime? ExpirationDate { get; set; }
    /// 数量（基本）/ 待处理数量（基本）/ 待开票数量（基本）/ 已处理数量（基本）/ 已开票数量（基本）.
    public decimal Qty { get; set; }
    public decimal QtyToHandle { get; set; }
    public decimal QtyToInvoice { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal QtyHandled { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal QtyInvoiced { get; set; }
    /// 应用到商品分录 (Appl.-to Item Entry) of a return: the inbound entry of this lot / serial whose cost goes back.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int ApplToItemEntry { get; set; }
}

public partial class PurchDraftLine
{
    /// 商品追踪行 of a tracked item line; empty = none (untracked items).
    public List<PurchTrackLine> Tracking { get; set; } = new();
    /// 收货编号 / 收货行号 (Receipt No. / Receipt Line No.): an invoice line from 获取收货行 invoices that posted receipt line (1-based).
    public string? ReceiptNo { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int ReceiptLineNo { get; set; }
    /// 退货发货编号 / 退货发货行号 (Return Shipment No. / Line No.): a credit memo line from 获取退货发货行.
    public string? ReturnShipmentNo { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int ReturnShipmentLineNo { get; set; }
    /// 位置代码 (Location Code) of the line, as BC keeps it per line: copied from the header, changeable per line. Null = the
    /// header's (a new line, or after the header's location changed: BC updates the lines). 0 = blank.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? LocationId { get; set; }
}

public partial class GlLine
{
    /// 更正 (Correction): this line undoes line n (1-based) of the same posted receipt / return shipment (撤销收货 / 撤销退货发货).
    /// Null on every other line.
    public int? CorrectsLine { get; set; }
    /// The draft line (行号) a posted purchase line came from. A tracked line posts one line per lot / serial (one item ledger
    /// entry each) and an invoiced order line one per receipt entry; the posted document pages show them as that one line (BC).
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? SrcLine { get; set; }
}

public partial class Item
{
    /// 序列号编号系列 / 批号编号系列 (Serial Nos. / Lot Nos.): the number series 分配序列号 / 分配批号 take from; null = none.
    public string? SerialNos { get; set; }
    public string? LotNos { get; set; }
}

/// 编号系列 (No. Series) with its one line: 起始编号 and 上次使用的编号 (Starting No., Last No. Used); BC increments the last number in it.
public class NoSeriesDef
{
    public string Code { get; set; } = "";
    public string Description { get; set; } = "";
    public string StartingNo { get; set; } = "";
    public string? LastNoUsed { get; set; }
}

public partial class BcMaster
{
    /// 编号系列 used by item tracking (序列号 / 批号); empty = none set up.
    public List<NoSeriesDef> NoSeries { get; set; } = new();
}

public partial class GlBook
{
    // ---------- 编号系列 ----------

    /// BC's IncStr: the last group of digits in the text, plus by, keeping its width ("VIN0999" + 1 = "VIN1000").
    public static string IncStr(string s, int by = 1)
    {
        var m = Regex.Match(s, @"(\d+)(?!.*\d)");
        if (!m.Success) throw new ArgumentException($"「{s}」里没有数字，不能递增（BC：IncStr 要求编号里有数字）");
        var n = System.Numerics.BigInteger.Parse(m.Value) + by;
        if (n < 0) throw new ArgumentException($"「{s}」不能再减");
        var digits = n.ToString().PadLeft(m.Value.Length, '0');
        return s[..m.Index] + digits + s[(m.Index + m.Length)..];
    }

    NoSeriesDef Series(string? code, string what, Item item)
    {
        if (string.IsNullOrEmpty(code))
            throw new ArgumentException($"商品 {item.No} {item.Name} 的「{what}」没有值：在商品卡片「商品跟踪」里选一个编号系列，或直接输入 / 用「创建自定义序列号」（BC：{(what == "序列号编号系列" ? "Serial Nos." : "Lot Nos.")} must have a value in Item）");
        return M.NoSeries.FirstOrDefault(s => s.Code == code) ?? throw new ArgumentException($"找不到编号系列：{code}");
    }

    string NextFromSeries(NoSeriesDef s)
    {
        Touch(s);
        s.LastNoUsed = s.LastNoUsed == null ? s.StartingNo : IncStr(s.LastNoUsed);
        return s.LastNoUsed;
    }

    // ---------- 商品追踪行 ----------

    /// Inbound documents name new lots / serials; outbound ones (credit memo, return order) take them from stock.
    public static bool TrackInbound(PurchDraft d) => d.Type is PurchDocType.Order or PurchDocType.Invoice;

    /// The tracked item of a line that can have 商品追踪行 (or why not).
    public Item TrackedItem(PurchDraft d, PurchDraftLine l)
    {
        if (d.Type is not (PurchDocType.Order or PurchDocType.Invoice or PurchDocType.CreditMemo or PurchDocType.ReturnOrder))
            throw new ArgumentException($"{d.Type.Text()}没有商品追踪行（BC：只有订单、发票、贷项通知单、退货订单的行能分配序列号 / 批号）");
        if (l.Type != PurchLineType.Item || l.No == "") throw new ArgumentException($"第 {l.LineNo} 行不是商品行");
        var item = GlOps.FindItem(M, l.No);
        if (item.Tracking == TrackingCode.None) throw new ArgumentException($"商品 {item.No} {item.Name} 没有商品跟踪代码，不用追踪");
        if (item.Type != ItemType.Inventory) throw new ArgumentException($"商品 {item.Name} 不是库存商品");
        return item;
    }

    /// What the line posts now, in base units: its quantity (invoice / credit memo), or what is to receive / ship and to invoice.
    public (decimal Qty, decimal ToHandle, decimal ToInvoice) LineBaseQtys(PurchDraft d, PurchDraftLine l)
    {
        var q = Uom.Base(l.Quantity, l.QtyPerUom);
        return d.Type switch
        {
            PurchDocType.Order => (q, Uom.Base(l.QtyToReceive, l.QtyPerUom), Uom.Base(l.QtyToInvoice, l.QtyPerUom)),
            PurchDocType.ReturnOrder => (q, Uom.Base(l.ReturnQtyToShip, l.QtyPerUom), Uom.Base(l.QtyToInvoice, l.QtyPerUom)),
            _ => (q, q, q)
        };
    }

    static bool Direct(PurchDraft d) => d.Type is PurchDocType.Invoice or PurchDocType.CreditMemo;

    void CheckTrackEditable(PurchDraft d, PurchDraftLine l)
    {
        if (d.Status == PurchStatus.PendingApproval) throw new ArgumentException($"{d.No} 正在等待审批，不能改商品追踪行");
        if (l.ReceiptNo != null || l.ReturnShipmentNo != null)
            throw new ArgumentException($"第 {l.LineNo} 行来自{(l.ReceiptNo != null ? $"收货 {l.ReceiptNo}" : $"退货发货 {l.ReturnShipmentNo}")}：它的序列号 / 批号就是那一行的，不能改");
    }

    public PurchTrackLine TrackLine(PurchDraftLine l, int entryNo) => l.Tracking.FirstOrDefault(t => t.EntryNo == entryNo)
        ?? throw new UiFieldException("entryNo", $"第 {l.LineNo} 行没有追踪行 {entryNo}");

    public PurchTrackLine NewTrackLine(PurchDraft d, PurchDraftLine l)
    {
        TrackedItem(d, l);
        CheckTrackEditable(d, l);
        var t = new PurchTrackLine { EntryNo = l.Tracking.Select(x => x.EntryNo).DefaultIfEmpty(0).Max() + 1 };
        l.Tracking.Add(t);
        return t;
    }

    public void DeleteTrackLine(PurchDraft d, PurchDraftLine l, PurchTrackLine t)
    {
        CheckTrackEditable(d, l);
        if (t.QtyHandled != 0 || t.QtyInvoiced != 0)
            throw new ArgumentException($"{TrackText(t)} 已经{(t.QtyInvoiced != 0 ? "开票" : "收发")} {Math.Max(t.QtyHandled, t.QtyInvoiced):0.#####}，不能删除（BC：已过账的追踪不能删除）");
        l.Tracking.Remove(t);
    }

    static string TrackText(PurchTrackLine t) => t.SerialNo != null ? $"序列号 {t.SerialNo}" : t.LotNo != null ? $"批号 {t.LotNo}" : $"追踪行 {t.EntryNo}";

    /// A field typed on a tracking line (BC's validations on the Item Tracking Lines page).
    public void SetTrackField(PurchDraft d, PurchDraftLine l, PurchTrackLine t, string k, string? s, decimal? n, DateTime? date)
    {
        var item = TrackedItem(d, l);
        CheckTrackEditable(d, l);
        var inbound = TrackInbound(d);
        var serial = item.Tracking == TrackingCode.Serial;
        var lineQty = Uom.Base(l.Quantity, l.QtyPerUom);
        void Qty(decimal q)
        {
            if (q < 0) throw new UiFieldException("quantityBase", "数量（基本）不能是负数");
            if (serial && q > 1) throw new UiFieldException("quantityBase", "有序列号的追踪行数量（基本）只能是 0 或 1（BC：Quantity (Base) must be -1, 0 or 1 when Serial No. is stated）");
            if (q < Math.Max(t.QtyHandled, t.QtyInvoiced)) throw new UiFieldException("quantityBase", $"数量（基本）不能小于已过账的 {Math.Max(t.QtyHandled, t.QtyInvoiced):0.#####}");
            var others = l.Tracking.Where(x => x != t).Sum(x => x.Qty);
            if (others + q > lineQty)
                throw new UiFieldException("quantityBase", $"追踪行合计 {others + q:0.#####} 超过了行的数量（基本）{lineQty:0.#####}（BC：未定义的数量不能为负）");
            if (!inbound && q > 0) CheckStock(d, item, t.LotNo, t.SerialNo, q, t, l);
            t.Qty = q;
            t.QtyToHandle = q - t.QtyHandled;
            t.QtyToInvoice = q - t.QtyInvoiced;
        }
        switch (k)
        {
            case "serialNo":
            {
                if (!serial) throw new UiFieldException(k, $"商品 {item.Name} 的跟踪代码是「{item.Tracking.Text()}」，不用序列号");
                if (t.QtyHandled != 0) throw new UiFieldException(k, "这个序列号已经收发过，不能改");
                var v = (s ?? "").Trim();
                if (v == "") { t.SerialNo = null; break; }
                if (d.Lines.Where(x => x.No == l.No).SelectMany(x => x.Tracking).Any(x => x != t && x.SerialNo == v))
                    throw new UiFieldException(k, $"序列号 {v} 在这张单据上已经有了");
                if (inbound && Remaining(item.Id, null, v) > 0) throw new UiFieldException(k, $"序列号 {v} 已经在库（BC：Serial No. {v} is already on inventory）");
                if (!inbound) CheckStock(d, item, null, v, 1, t, l);
                t.SerialNo = v;
                if (t.Qty == 0) Qty(1);
                if (!inbound) t.ApplToItemEntry = 0;
                break;
            }
            case "lotNo":
            {
                if (!item.Tracking.UsesLot()) throw new UiFieldException(k, $"商品 {item.Name} 的跟踪代码是「{item.Tracking.Text()}」，不用批号");
                if (t.QtyHandled != 0) throw new UiFieldException(k, "这个批号已经收发过，不能改");
                var v = (s ?? "").Trim();
                if (v != "" && l.Tracking.Any(x => x != t && x.LotNo == v)) throw new UiFieldException(k, $"批号 {v} 在这一行已经有了：改那一行的数量");
                t.LotNo = v == "" ? null : v;
                if (inbound && t.LotNo != null && t.ExpirationDate == null) t.ExpirationDate = ExpiryOf(item.Id, t.LotNo);
                if (!inbound) { t.ExpirationDate = t.LotNo == null ? null : ExpiryOf(item.Id, t.LotNo); t.ApplToItemEntry = 0; if (t.LotNo != null && t.Qty > 0) CheckStock(d, item, t.LotNo, null, t.Qty, t, l); }
                break;
            }
            case "expirationDate":
                if (item.Tracking != TrackingCode.LotExpiry) throw new UiFieldException(k, $"商品 {item.Name} 不记到期日期");
                if (!inbound) throw new UiFieldException(k, "出库的到期日期取库存里这个批号的");
                t.ExpirationDate = date;
                break;
            case "quantityBase":
                Qty(n ?? 0);
                break;
            case "qtyToHandleBase":
            {
                var v = n ?? 0;
                if (Direct(d)) throw new UiFieldException(k, $"{d.Type.Text()}过账时全部处理：待处理数量（基本）= 数量（基本）");
                if (v < 0 || v > t.Qty - t.QtyHandled) throw new UiFieldException(k, $"待处理数量（基本）要在 0 ~ {t.Qty - t.QtyHandled:0.#####}（数量减去已处理）");
                if (serial && v is not (0 or 1)) throw new UiFieldException(k, "序列号的待处理数量只能是 0 或 1");
                t.QtyToHandle = v;
                break;
            }
            case "qtyToInvoiceBase":
            {
                var v = n ?? 0;
                if (Direct(d)) throw new UiFieldException(k, $"{d.Type.Text()}过账时全部开票：待开票数量（基本）= 数量（基本）");
                if (v < 0 || v > t.Qty - t.QtyInvoiced) throw new UiFieldException(k, $"待开票数量（基本）要在 0 ~ {t.Qty - t.QtyInvoiced:0.#####}（数量减去已开票）");
                t.QtyToInvoice = v;
                break;
            }
            case "applToItemEntry":
            {
                if (inbound) throw new UiFieldException(k, "只有退货（贷项通知单、退货订单）有应用到商品分录");
                var no = (int)(n ?? 0);
                if (no != 0)
                {
                    if (no < 1 || no > Iles.Count) throw new UiFieldException(k, $"没有商品分类账分录 {no}");
                    var e = Iles[no - 1];
                    if (e.ItemId != item.Id || e.Qty <= 0) throw new UiFieldException(k, $"商品分类账分录 {no} 不是 {item.Name} 的入库分录");
                    if (e.LocationId != LineLoc(d, l)) throw new UiFieldException(k, $"商品分类账分录 {no} 在 {M.LocName(e.LocationId)}，这一行在 {M.LocName(LineLoc(d, l))}");
                    if (t.SerialNo == null && t.LotNo == null) { t.SerialNo = e.SerialNo; t.LotNo = e.LotNo; t.ExpirationDate = e.Expiry; }
                    else if (e.SerialNo != t.SerialNo || e.LotNo != t.LotNo) throw new UiFieldException(k, $"商品分类账分录 {no} 的序列号 / 批号是 {e.SerialNo ?? e.LotNo}，和这一行不同");
                    if (t.Qty == 0) Qty(Math.Min(ReturnableQty(no), lineQty - l.Tracking.Sum(x => x.Qty)));
                }
                t.ApplToItemEntry = no;
                break;
            }
            case "entryNo": break;
            default:
                throw new UiFieldException(k, $"追踪行字段 {k} 不能在这里修改");
        }
    }

    /// The posted lines (0-based) shown as the one document line that line i belongs to: the run of lines from the same draft line
    /// (SrcLine) and item at the same location and cost, all corrections or all not, all undone or all not. A line without SrcLine
    /// stands alone. i must be the run's first line or inside it.
    public static List<int> PostedLineGroup(GlDoc d, int i)
    {
        var l = d.Lines[i];
        if (l.SrcLine == null) return [i];
        bool Undone(int k) => d.Lines.Any(x => x.CorrectsLine == k + 1);
        bool Same(int k) => d.Lines[k] is var x && x.SrcLine == l.SrcLine && x.ItemId == l.ItemId && x.LocationId == l.LocationId && x.Price == l.Price
            && x.ChargeNo == l.ChargeNo && x.AccountId == l.AccountId && (x.CorrectsLine != null) == (l.CorrectsLine != null) && Undone(k) == Undone(i);
        var from = i; while (from > 0 && Same(from - 1)) from--;
        var to = i; while (to + 1 < d.Lines.Count && Same(to + 1)) to++;
        return Enumerable.Range(from, to - from + 1).ToList();
    }

    /// The line's location (位置代码): its own, else the header's.
    public static int LineLoc(PurchDraft d, PurchDraftLine l) => l.LocationId ?? d.LocationId;

    /// An outbound lot / serial must be at the document's location: on hand less what other lines of open drafts already chose.
    void CheckStock(PurchDraft d, Item item, string? lot, string? serial, decimal qty, PurchTrackLine? self, PurchDraftLine l)
    {
        if (lot == null && serial == null) return;
        var loc = LineLoc(d, l);
        var onHand = Remaining(item.Id, item.Tracking.UsesLot() ? lot : null, serial, loc);
        var chosen = OutboundChosen(item.Id, lot, serial, loc, self);
        if (onHand - chosen < qty)
            throw new UiFieldException(serial != null ? "serialNo" : "lotNo", $"{(serial != null ? $"序列号 {serial}" : $"批号 {lot}")} 在 {M.LocName(loc)} 现有 {onHand:0.#####}，其他退货行已选 {chosen:0.#####}，不够 {qty:0.#####}");
    }

    /// What open credit memos / return orders already chose of a lot / serial (not shipped yet).
    decimal OutboundChosen(int itemId, string? lot, string? serial, int loc, PurchTrackLine? except) =>
        PurchDrafts.Where(x => x.Type is PurchDocType.CreditMemo or PurchDocType.ReturnOrder)
            .SelectMany(x => x.Lines.Where(y => y.Type == PurchLineType.Item && LineLoc(x, y) == loc && M.Items.FirstOrDefault(i => i.No == y.No)?.Id == itemId))
            .SelectMany(y => y.Tracking).Where(t => t != except && t.LotNo == lot && t.SerialNo == serial).Sum(t => t.Qty - t.QtyHandled);

    /// 分配序列号 (Assign Serial No.): qty new serials (default: what is not defined yet) from the item's 序列号编号系列, one per unit.
    public int AssignSerialNos(PurchDraft d, PurchDraftLine l, decimal? qty)
    {
        var item = TrackedItem(d, l);
        CheckTrackEditable(d, l);
        if (!TrackInbound(d)) throw new ArgumentException("退货要从库存选序列号：用「选择分录」（BC：Select Entries）");
        if (item.Tracking != TrackingCode.Serial) throw new ArgumentException($"商品 {item.Name} 的跟踪代码是「{item.Tracking.Text()}」：用「分配批号」");
        var n = QtyToCreate(l, qty);
        var s = Series(item.SerialNos, "序列号编号系列", item);
        for (var i = 0; i < n; i++)
        {
            string no;
            do no = NextFromSeries(s); while (Remaining(item.Id, null, no) > 0 || l.Tracking.Any(x => x.SerialNo == no));
            var t = NewTrackLine(d, l);
            t.SerialNo = no; t.Qty = t.QtyToHandle = t.QtyToInvoice = 1;
        }
        return n;
    }

    /// 创建自定义序列号 (Create Customized SN): from a typed first serial, each next one incremented (BC: Customized SN, Increment).
    public int CreateCustomizedSn(PurchDraft d, PurchDraftLine l, string? first, int increment, decimal? qty)
    {
        var item = TrackedItem(d, l);
        CheckTrackEditable(d, l);
        if (!TrackInbound(d)) throw new ArgumentException("退货要从库存选序列号：用「选择分录」");
        if (item.Tracking != TrackingCode.Serial) throw new ArgumentException($"商品 {item.Name} 不用序列号");
        if (string.IsNullOrWhiteSpace(first)) throw new UiFieldException("customizedSn", "请在筛选栏填「自定义序列号」（第一个序列号，要带数字，例如 VIN1HGCM82633A000001 或 SN-0001）");
        if (increment < 1) throw new UiFieldException("increment", "增量至少为 1");
        var n = QtyToCreate(l, qty);
        var no = first.Trim();
        for (var i = 0; i < n; i++)
        {
            if (i > 0) no = IncStr(no, increment);
            else if (!Regex.IsMatch(no, @"\d")) throw new UiFieldException("customizedSn", "自定义序列号里要有数字（BC：The customized serial number must contain a number）");
            if (Remaining(item.Id, null, no) > 0) throw new ArgumentException($"序列号 {no} 已经在库");
            if (d.Lines.SelectMany(x => x.Tracking).Any(x => x.SerialNo == no)) throw new ArgumentException($"序列号 {no} 在这张单据上已经有了");
            var t = NewTrackLine(d, l);
            t.SerialNo = no; t.Qty = t.QtyToHandle = t.QtyToInvoice = 1;
        }
        return n;
    }

    int QtyToCreate(PurchDraftLine l, decimal? qty)
    {
        var undefined = Uom.Base(l.Quantity, l.QtyPerUom) - l.Tracking.Sum(x => x.Qty);
        var n = qty is decimal q && q > 0 ? q : undefined;
        if (n <= 0) throw new ArgumentException("这一行的数量已经全部分配了序列号（未定义数量为 0）：先加大行数量");
        if (n != Math.Floor(n)) throw new UiFieldException("qtyToCreate", "序列号按件分配：要创建的数量必须是整数");
        if (n > undefined) throw new UiFieldException("qtyToCreate", $"要创建的数量 {n:0.#####} 大于未定义的数量 {undefined:0.#####}");
        return (int)n;
    }

    /// 分配批号 (Assign Lot No.): one new lot from the item's 批号编号系列 for what is not defined yet.
    public string AssignLotNo(PurchDraft d, PurchDraftLine l)
    {
        var item = TrackedItem(d, l);
        CheckTrackEditable(d, l);
        if (!TrackInbound(d)) throw new ArgumentException("退货要从库存选批号：用「选择分录」");
        if (!item.Tracking.UsesLot()) throw new ArgumentException($"商品 {item.Name} 不用批号：用「分配序列号」");
        var undefined = Uom.Base(l.Quantity, l.QtyPerUom) - l.Tracking.Sum(x => x.Qty);
        if (undefined <= 0) throw new ArgumentException("这一行的数量已经全部分配了批号（未定义数量为 0）");
        var s = Series(item.LotNos, "批号编号系列", item);
        var t = NewTrackLine(d, l);
        t.LotNo = NextFromSeries(s); t.Qty = t.QtyToHandle = t.QtyToInvoice = undefined;
        return t.LotNo;
    }

    /// 选择分录 (Select Entries) for a return: a lot / serial in stock at the document's location onto the line, as much as is
    /// still undefined (a serial: 1).
    public PurchTrackLine SelectTrackEntry(PurchDraft d, PurchDraftLine l, string? lot, string? serial)
    {
        var item = TrackedItem(d, l);
        CheckTrackEditable(d, l);
        if (TrackInbound(d)) throw new ArgumentException("收货的序列号 / 批号是新的：直接输入或「分配序列号 / 批号」");
        if (string.IsNullOrEmpty(lot) && string.IsNullOrEmpty(serial)) throw new UiFieldException("serialNo", "请先选一行");
        if (l.Tracking.Any(t => t.SerialNo == serial && t.LotNo == lot)) throw new ArgumentException($"{serial ?? lot} 已经在这一行上了");
        var undefined = Uom.Base(l.Quantity, l.QtyPerUom) - l.Tracking.Sum(x => x.Qty);
        if (undefined <= 0) throw new ArgumentException("这一行的数量已经全部分配了（未定义数量为 0）：先加大行数量");
        var onHand = Remaining(item.Id, string.IsNullOrEmpty(lot) ? null : lot, string.IsNullOrEmpty(serial) ? null : serial, LineLoc(d, l))
            - OutboundChosen(item.Id, string.IsNullOrEmpty(lot) ? null : lot, string.IsNullOrEmpty(serial) ? null : serial, LineLoc(d, l), null);
        if (onHand <= 0) throw new ArgumentException($"{serial ?? lot} 在 {M.LocName(LineLoc(d, l))} 没有可用库存");
        var t = NewTrackLine(d, l);
        t.SerialNo = string.IsNullOrEmpty(serial) ? null : serial;
        t.LotNo = string.IsNullOrEmpty(lot) ? null : lot;
        t.ExpirationDate = t.LotNo == null ? null : ExpiryOf(item.Id, t.LotNo);
        t.Qty = t.QtyToHandle = t.QtyToInvoice = Math.Min(onHand, undefined);
        return t;
    }

    /// BC copies the tracking of the entry being reversed (获取要冲销的已过账单据行, 创建更正贷项通知单).
    void TrackFromEntry(PurchDraftLine n, int ileNo, decimal baseQty)
    {
        if (ileNo < 1 || ileNo > Iles.Count) return;
        var e = Iles[ileNo - 1];
        if (e.LotNo == null && e.SerialNo == null) return;
        n.Tracking.Add(new PurchTrackLine
        {
            EntryNo = n.Tracking.Select(x => x.EntryNo).DefaultIfEmpty(0).Max() + 1, SerialNo = e.SerialNo, LotNo = e.LotNo, ExpirationDate = e.Expiry,
            Qty = baseQty, QtyToHandle = baseQty, QtyToInvoice = baseQty, ApplToItemEntry = e.No
        });
    }

    // ---------- posting with tracking (called from PurchaseDocs.cs) ----------

    /// A tracked line being received / shipped (to handle) or invoiced / credited directly (all): one document line per lot /
    /// serial. BC checks that the tracking adds up to the quantity posted.
    List<GlLine> TrackedLines(PurchDraft d, PurchDraftLine l, Item item, ItemUom u, decimal uomQty, decimal baseQty, GlLine proto, bool inbound, bool all)
    {
        var active = l.Tracking.Select(t => (T: t, Q: all ? t.Qty : t.QtyToHandle)).Where(x => x.Q != 0).ToList();
        var sum = active.Sum(x => x.Q);
        if (sum != baseQty)
            throw new ArgumentException($"第 {l.LineNo} 行（{item.No} {item.Name}）：商品追踪行的{(all ? "数量（基本）" : "待处理数量（基本）")}合计是 {sum:0.#####}，必须是 {baseQty:0.#####}" +
                $"（BC：{(all ? "Quantity (Base)" : "Qty. to Handle (Base)")} in the item tracking assigned to the document line for item {item.No} is currently {sum:0.#####}. It must be {baseQty:0.#####}.）请打开「商品追踪行」{(inbound ? "分配序列号 / 批号" : "选择要退的序列号 / 批号")}");
        var given = active.Select(x => new TrackReq(x.T.LotNo, x.T.SerialNo, x.T.ExpirationDate, x.Q)).ToList();
        var parts = TrackingParts(item, inbound ? baseQty : -baseQty, inbound, LineLoc(d, l), given);
        var uq = Uom.Split(uomQty, u.QtyPer, parts.Select(p => Math.Abs(p.Qty)).ToList());
        var res = new List<GlLine>();
        for (var i = 0; i < parts.Count; i++)
        {
            var g = proto.Copy();
            g.Qty = Math.Abs(parts[i].Qty); g.LotNo = parts[i].Lot; g.SerialNo = parts[i].Serial; g.Expiry = parts[i].Expiry;
            if (!inbound)
            {
                // The entry it returns: the tracking line's, else the line's when it is of this lot / serial.
                var appl = active[i].T.ApplToItemEntry;
                if (appl == 0 && l.ApplToItemEntry is > 0 and var la && la <= Iles.Count && Iles[la - 1].LotNo == g.LotNo && Iles[la - 1].SerialNo == g.SerialNo) appl = la;
                g.ApplToIleNo = appl;
                if (appl != 0)
                {
                    var e = Iles[appl - 1];
                    if (e.ItemId != item.Id || e.Qty <= 0 || e.LotNo != g.LotNo || e.SerialNo != g.SerialNo)
                        throw new ArgumentException($"第 {l.LineNo} 行：商品分类账分录 {appl} 不是 {item.Name} {g.SerialNo ?? g.LotNo} 的入库分录");
                    if (ReturnableQty(appl) < g.Qty) throw new ArgumentException($"第 {l.LineNo} 行：商品分类账分录 {appl}（{e.DocNo}）只剩 {ReturnableQty(appl):0.#####} 可以退");
                }
            }
            res.Add(Uom.Mark(g, item, u, uq[i]));
        }
        return res;
    }

    /// Invoicing a tracked order / return order line: the entries of the lots / serials whose 待开票数量（基本）say so, oldest first.
    List<(int Ile, decimal Take)> TrackedTakes(PurchDraftLine l, Item item, List<(int Ile, decimal Open)> opens, decimal baseQty)
    {
        var active = l.Tracking.Where(t => t.QtyToInvoice != 0).ToList();
        var sum = active.Sum(t => t.QtyToInvoice);
        if (sum != baseQty)
            throw new ArgumentException($"第 {l.LineNo} 行（{item.No} {item.Name}）：商品追踪行的待开票数量（基本）合计是 {sum:0.#####}，必须是 {baseQty:0.#####}" +
                $"（BC：Qty. to Invoice (Base) in the item tracking assigned to the document line for item {item.No} is currently {sum:0.#####}. It must be {baseQty:0.#####}.）");
        var left = opens.ToDictionary(x => x.Ile, x => x.Open);
        var takes = new List<(int, decimal)>();
        foreach (var t in active)
        {
            if (t.QtyToInvoice > t.QtyHandled - t.QtyInvoiced)
                throw new ArgumentException($"第 {l.LineNo} 行：{TrackText(t)} 的待开票数量 {t.QtyToInvoice:0.#####} 大于已收发未开票的 {t.QtyHandled - t.QtyInvoiced:0.#####}");
            var need = t.QtyToInvoice;
            foreach (var (ile, _) in opens.Where(o => Iles[o.Ile - 1].LotNo == t.LotNo && Iles[o.Ile - 1].SerialNo == t.SerialNo))
            {
                if (need == 0) break;
                var take = Math.Min(need, left[ile]);
                if (take <= 0) continue;
                takes.Add((ile, take));
                left[ile] -= take; need -= take;
            }
            if (need != 0) throw new ArgumentException($"第 {l.LineNo} 行：找不到 {TrackText(t)} 还没开票的收发数量 {need:0.#####}");
        }
        return takes;
    }

    /// After a receipt / return shipment: what was to handle is handled; the rest is to handle next time.
    static void TrackHandled(PurchDraftLine l)
    {
        foreach (var t in l.Tracking)
        {
            t.QtyHandled += t.QtyToHandle;
            t.QtyToHandle = t.Qty - t.QtyHandled;
        }
    }

    /// After an invoice / credit memo: an order's tracking counts what it invoiced; a direct document handled and invoiced it all.
    static void TrackInvoiced(PurchDraftLine l, bool direct)
    {
        foreach (var t in l.Tracking)
        {
            if (direct) { t.QtyHandled = t.QtyInvoiced = t.Qty; t.QtyToHandle = t.QtyToInvoice = 0; continue; }
            t.QtyInvoiced += t.QtyToInvoice;
            t.QtyToInvoice = t.Qty - t.QtyInvoiced;
        }
    }

    // ---------- 获取收货行 / 获取退货发货行 (Get Receipt Lines / Get Return Shipment Lines) ----------

    public record LinkCandidate(GlDoc Doc, int LineNo, GlLine Line, Ile Ile, decimal Open);

    /// Posted receipt (return shipment) lines of the draft's pay-to vendor and currency not invoiced (credited) yet, less what
    /// unposted invoices (credit memos) already took (BC filters Pay-to Vendor No. and Currency Code, and Qty. Rcd. Not Invoiced <> 0).
    public List<LinkCandidate> LinesToGet(PurchDraft d, bool returns)
    {
        var kind = returns ? GlKind.ReturnShipment : GlKind.PurchaseReceipt;
        var invoiced = InvoicedQtys();
        var onDrafts = PurchDrafts.SelectMany(x => x.Lines)
            .Where(x => (returns ? x.ReturnShipmentNo : x.ReceiptNo) != null)
            .GroupBy(x => (No: (returns ? x.ReturnShipmentNo : x.ReceiptNo)!, Line: returns ? x.ReturnShipmentLineNo : x.ReceiptLineNo))
            .ToDictionary(g => g.Key, g => g.Sum(x => Uom.Base(x.Quantity, x.QtyPerUom)));
        var list = new List<LinkCandidate>();
        foreach (var doc in Docs.Where(x => x.Posted && x.Kind == kind && x.ContactId == d.PayTo && x.Currency == d.Currency))
            for (var i = 0; i < doc.Lines.Count; i++)
            {
                var gl = doc.Lines[i];
                if (gl.CorrectsLine != null || gl.IleNo == 0 || doc.Lines.Any(x => x.CorrectsLine == i + 1)) continue;
                var e = Iles[gl.IleNo - 1];
                var open = Math.Abs(e.Qty) - Math.Abs(invoiced.GetValueOrDefault(e.No)) - onDrafts.GetValueOrDefault((doc.No, i + 1));
                if (open > 0) list.Add(new(doc, i + 1, gl, e, open));
            }
        return list;
    }

    /// Put the chosen lines (all when picks is empty) onto the invoice (credit memo): a 「收货 RCPT-001：」 text line above each
    /// receipt's lines, then one line per receipt line for what is not invoiced, at the receipt line's unit and cost (BC: the
    /// direct unit cost and line discount of the order line it came from).
    public PurchResult GetLinkedLines(PurchDraft d, bool returns, string? docNo, int? lineNo)
    {
        if (d.Type != (returns ? PurchDocType.CreditMemo : PurchDocType.Invoice))
            throw new ArgumentException(returns ? "只有采购贷项通知单能获取退货发货行" : "只有采购发票能获取收货行");
        CheckOpen(d);
        if (d.VendorId == 0) throw new UiFieldException("buyFromVendorNo", "先填购货供应商（BC：Pay-to Vendor No. must have a value）");
        var picks = LinesToGet(d, returns).Where(c => (docNo == null || c.Doc.No.Equals(docNo, StringComparison.OrdinalIgnoreCase)) && (lineNo == null || c.LineNo == lineNo)).ToList();
        if (picks.Count == 0)
            throw new ArgumentException(returns ? $"{PayToOf(d).Name} 没有还没开贷项的退货发货行（同币种）" : $"{PayToOf(d).Name} 没有还没开票的收货行（同币种）");
        var added = 0;
        foreach (var grp in picks.GroupBy(c => c.Doc))
        {
            var doc = grp.Key;
            if (!d.Lines.Any(x => x.Type != PurchLineType.Comment)) d.LocationId = doc.LocationId;
            else if (doc.LocationId != d.LocationId)
                throw new ArgumentException($"{doc.No} 的位置是 {M.LocName(doc.LocationId)}，本单据是 {M.LocName(d.LocationId)}：本原型一张单据只用一个位置");
            var heading = $"{(returns ? "退货发货" : "收货")} {doc.No}：";
            var last = d.Lines.LastOrDefault();
            if (last == null || !(last.Description == heading || (returns ? last.ReturnShipmentNo : last.ReceiptNo) == doc.No))
            {
                var h = NewDraftLine(d);
                h.Type = PurchLineType.Comment; h.Description = heading;
            }
            foreach (var c in grp.OrderBy(c => c.LineNo))
            {
                var item = M.ItemById(c.Line.ItemId)!;
                var orderType = returns ? PurchDocType.ReturnOrder : PurchDocType.Order;
                var o = doc.OrderNo == "" ? null : PurchDrafts.FirstOrDefault(x => x.No == doc.OrderNo && x.Type == orderType);
                var ol = o?.Lines.FirstOrDefault(x => x.Iles.Contains(c.Ile.No));
                if (ol != null && ol.PrepmtAmtInv != ol.PrepmtAmtDeducted)
                    throw new ArgumentException($"{doc.No} 第 {c.LineNo} 行来自订单 {o!.No}，那一行有还没扣除的预付款：请在订单上开票（原型的「获取收货行」不扣预付款）");
                var per = c.Line.QtyPerUom ?? 1;
                var n = NewDraftLine(d);
                n.Type = PurchLineType.Item; n.No = item.No; n.Description = ol?.Description ?? item.Name;
                n.Uom = c.Line.Uom ?? ""; n.QtyPerUom = per;
                n.Quantity = Uom.FromBase(c.Open, per);
                // The receipt line's cost; the order line's cost and discount when they give that cost.
                if (ol != null && NetCost(ol) == c.Line.Price) { n.DirectUnitCost = ol.DirectUnitCost; n.LineDiscountPct = ol.LineDiscountPct; }
                else n.DirectUnitCost = c.Line.Price;
                n.VatProd = ol?.VatProd ?? item.VatProd; n.Dept = c.Line.Dept; n.Project = c.Line.Project;
                if (returns) { n.ReturnShipmentNo = doc.No; n.ReturnShipmentLineNo = c.LineNo; }
                else { n.ReceiptNo = doc.No; n.ReceiptLineNo = c.LineNo; }
                InitQtys(d, n);
                added++;
            }
        }
        return new($"已从 {picks.Select(c => c.Doc.No).Distinct().Count()} 张{(returns ? "退货发货单" : "收货单")}获取 {added} 行到 {d.No}", Open(d.Type, d.No));
    }

    (GlDoc Doc, GlLine Line) LinkedSource(PurchDraftLine l)
    {
        var ret = l.ReturnShipmentNo != null;
        var no = ret ? l.ReturnShipmentNo! : l.ReceiptNo!;
        var n = ret ? l.ReturnShipmentLineNo : l.ReceiptLineNo;
        var doc = Doc(no) is { Posted: true } x && x.Kind == (ret ? GlKind.ReturnShipment : GlKind.PurchaseReceipt) ? x
            : throw new ArgumentException($"第 {l.LineNo} 行：找不到已过账的{(ret ? "退货发货" : "采购收货")} {no}");
        if (n < 1 || n > doc.Lines.Count) throw new ArgumentException($"第 {l.LineNo} 行：{no} 没有第 {n} 行");
        return (doc, doc.Lines[n - 1]);
    }

    /// The invoice (credit memo) part of a line from a posted receipt (return shipment) line: its entry, at most what is still open.
    GlLine LinkedLine(PurchDraft d, PurchDraftLine l, Item item, decimal q, GlLine proto, Dictionary<int, decimal> invoiced)
    {
        var ret = l.ReturnShipmentNo != null;
        if (ret != (d.Type == PurchDocType.CreditMemo)) throw new ArgumentException($"第 {l.LineNo} 行的来源单据和本单据类型不符");
        var (doc, src) = LinkedSource(l);
        if (src.ItemId != item.Id) throw new ArgumentException($"第 {l.LineNo} 行：商品和 {doc.No} 第 {(ret ? l.ReturnShipmentLineNo : l.ReceiptLineNo)} 行不同");
        if (doc.ContactId != d.PayTo || doc.Currency != d.Currency) throw new ArgumentException($"第 {l.LineNo} 行：{doc.No} 是别的（付款）供应商或别的币种的");
        var per = src.QtyPerUom ?? 1;
        if (l.QtyPerUom != per) throw new UiFieldException("unitOfMeasureCode", $"第 {l.LineNo} 行的单位要和 {doc.No} 的行一样");
        var e = Iles[src.IleNo - 1];
        var open = Math.Abs(e.Qty) - Math.Abs(invoiced.GetValueOrDefault(e.No));
        var openU = Uom.FromBase(open, per);
        if (q > openU) throw new ArgumentException($"第 {l.LineNo} 行：{doc.No} 的这一行只剩 {openU:0.#####} 没{(ret ? "开贷项" : "开票")}，不能开 {q:0.#####}");
        var baseQ = q == openU ? open : Uom.Base(q, per);
        var p = proto.Copy();
        p.Qty = baseQ; p.LotNo = e.LotNo; p.SerialNo = e.SerialNo; p.Expiry = e.Expiry;
        if (ret) p.ShipmentIleNo = e.No; else p.ReceiptIleNo = e.No;
        if (src.Uom != null) { p.Uom = src.Uom; p.QtyPerUom = src.QtyPerUom; p.UomQty = q; }
        invoiced[e.No] = invoiced.GetValueOrDefault(e.No) + (ret ? -baseQ : baseQ);
        return p;
    }

    /// The order (return order) the receipt (return shipment) came from: its line's 已开票数量 and tracking follow; an order now
    /// received and invoiced in full is deleted, as when it is invoiced on the order.
    void UpdateLinkedOrder(PurchDraftLine l, decimal q)
    {
        var ret = l.ReturnShipmentNo != null;
        var (doc, src) = LinkedSource(l);
        if (doc.OrderNo == "") return;
        var o = PurchDrafts.FirstOrDefault(x => x.No == doc.OrderNo && x.Type == (ret ? PurchDocType.ReturnOrder : PurchDocType.Order));
        var ol = o?.Lines.FirstOrDefault(x => x.Iles.Contains(src.IleNo));
        if (o == null || ol == null) return;
        ol.QtyInvoiced += q;
        if (ol.BlanketOrderNo != "" && PurchDrafts.FirstOrDefault(b => b.No == ol.BlanketOrderNo)?.Lines.FirstOrDefault(b => b.LineNo == ol.BlanketOrderLineNo) is { } bl)
            bl.QtyInvoiced += q;
        var e = Iles[src.IleNo - 1];
        if (ol.Tracking.FirstOrDefault(t => t.SerialNo == e.SerialNo && t.LotNo == e.LotNo) is { } t)
        {
            t.QtyInvoiced += Uom.Base(q, ol.QtyPerUom);
            t.QtyToInvoice = t.Qty - t.QtyInvoiced;
        }
        InitQtys(o, ol);
        if (o.Lines.All(x => x.QtyInvoiced == x.Quantity && (ret ? x.ReturnQtyShipped : x.QtyReceived) == x.Quantity))
        {
            PurchDrafts.Remove(o);
            DeleteApprovalEntries(o);
        }
    }

    /// Lines a write may not change: a text line (only its description), a line from a posted receipt / return shipment (not its
    /// type, no. or unit: BC keeps the link to the posted line).
    public static void CheckLineEdit(PurchDraftLine l, IEnumerable<string> keys)
    {
        if (l.Type == PurchLineType.Comment && keys.FirstOrDefault(k => k is not ("description" or "lineNo")) is { } bad)
            throw new UiFieldException(bad, "这是说明行（类型为空），只能改说明");
        if ((l.ReceiptNo != null || l.ReturnShipmentNo != null) && keys.FirstOrDefault(k => k is "type" or "no" or "unitOfMeasureCode" or "locationCode") is { } bad2)
            throw new UiFieldException(bad2, $"这一行来自{(l.ReceiptNo != null ? $"收货 {l.ReceiptNo}" : $"退货发货 {l.ReturnShipmentNo}")} 第 {(l.ReceiptNo != null ? l.ReceiptLineNo : l.ReturnShipmentLineNo)} 行：不能改类型、编号、单位和位置（只能改数量、成本等）");
    }

    // ---------- 核销分录 (Apply Entries) of a credit memo / return order ----------

    /// After the credit memo posted: the vendor ledger entries marked with the document's 核销 ID (Applies-to ID = the document no.)
    /// are applied to its entry, each by its 核销金额; the marks are cleared (BC: Applies-to ID on the purchase header).
    void ApplyMarkedEntries(PurchDraft d, GlDoc g)
    {
        if (d.Type is not (PurchDocType.CreditMemo or PurchDocType.ReturnOrder)) return;
        var marked = CvOf(CvSide.Vendor).Where(e => e.AppliesToId == d.No && e.Open && e.ContactId == g.ContactId && e.Currency == g.Currency).ToList();
        if (marked.Count == 0) return;
        var me = CvOf(CvSide.Vendor).FirstOrDefault(e => e.DocId == g.Id && e.ReversalOfNo == 0);
        if (me is { Open: true })
            PostApplication(new ApplyReq("vendor", me.No, marked.Select(e => new ApplyEntryReq(e.No, e.AmountToApply == 0 ? null : Math.Abs(e.AmountToApply))).ToList(), g.Date));
        foreach (var e in marked.Where(e => e.AppliesToId != null))
        {
            Touch(e);
            e.AppliesToId = null; e.AmountToApply = 0;
        }
    }

    // ---------- 撤销收货 / 撤销退货发货 (Undo Receipt / Undo Return Shipment) ----------

    /// Why a posted receipt / return shipment line cannot be undone (null = it can). BC: not invoiced (Qty. Rcd. Not Invoiced =
    /// Quantity), not undone yet, not a correction line, no item charge on it, its entry not applied / consumed, not reserved.
    public string? UndoRefusal(GlDoc doc, int lineNo)
    {
        var receipt = doc.Kind == GlKind.PurchaseReceipt;
        if (!doc.Posted || doc.Kind is not (GlKind.PurchaseReceipt or GlKind.ReturnShipment)) return $"{doc.No} 不是已过账采购收货或退货发货";
        if (lineNo < 1 || lineNo > doc.Lines.Count) return $"{doc.No} 没有第 {lineNo} 行";
        var ol = doc.Lines[lineNo - 1];
        if (ol.CorrectsLine != null) return $"{doc.No} 第 {lineNo} 行是撤销产生的更正行，不能再撤销";
        if (doc.Lines.Any(x => x.CorrectsLine == lineNo))
            return $"{doc.No} 第 {lineNo} 行已经撤销过（BC：This {(receipt ? "receipt" : "shipment")} has already been reversed.）";
        if (ol.IleNo == 0) return $"{doc.No} 第 {lineNo} 行没有商品分类账分录";
        var e = Iles[ol.IleNo - 1];
        var item = M.ItemById(e.ItemId)!;
        var vs = Values.Where(v => v.IleNo == e.No).ToList();
        if (vs.Sum(v => v.InvoicedQty) != 0)
            return receipt ? $"{doc.No} 第 {lineNo} 行（{item.Name}）已经开票，不能撤销收货：先用贷项通知单更正发票（BC：Qty. Rcd. Not Invoiced must be equal to Quantity）"
                : $"{doc.No} 第 {lineNo} 行（{item.Name}）已经开了贷项通知单，不能撤销退货发货（BC：Return Qty. Shipped Not Invd. must be equal to Quantity）";
        if (vs.Any(v => v.ChargeNo != null)) return $"{doc.No} 第 {lineNo} 行已经分配了商品附加费，不能撤销（BC：You cannot undo line {lineNo} because an item charge has already been invoiced.）";
        if (vs.Any(v => v.EntryType == ValueEntryType.Revaluation) || vs.Where(v => v.IsAdjustment).Sum(v => v.Amount) != 0)
            return $"{doc.No} 第 {lineNo} 行的商品分类账分录 {e.No} 已经重估或调整过成本，不能撤销";
        if (!InRange(doc.Date)) return $"{doc.No} 的过账日期 {doc.Date:yyyy-MM-dd} 不在允许过账期间 {AllowFrom:yyyy-MM-dd} ~ {AllowTo:yyyy-MM-dd}（撤销按原过账日期过账）";
        if (Res.Any(r => r.SupplyIle == e.No)) return $"商品分类账分录 {e.No} 有预留（预留分录），先取消预留再撤销";
        if (receipt)
        {
            // The entry must still be open in full: nothing returned, sold or consumed from it (BC: Remaining Quantity = Quantity).
            var returned = e.Qty - ReturnableQty(e.No);
            var used = item.Costing == CostingMethod.Fifo ? ItemApplications(item.Id).Where(a => a.InboundEntryNo == e.No).Sum(a => a.Qty) : 0;
            var onHand = ItemIles(item.Id).Where(x => x.LocationId == e.LocationId && (e.LotNo == null || x.LotNo == e.LotNo) && (e.SerialNo == null || x.SerialNo == e.SerialNo)).Sum(x => x.Qty);
            if (returned > 0 || used > 0 || onHand < e.Qty)
                return $"{doc.No} 第 {lineNo} 行（{item.Name}{((e.SerialNo ?? e.LotNo) is { } tr ? " " + tr : "")}）的商品分类账分录 {e.No} 已经被出库、退货或消耗（{M.LocName(e.LocationId)} 现有 {onHand:0.#####}），不能撤销收货" +
                    $"（BC：You cannot undo line {lineNo} because there is not sufficient remaining quantity on item ledger entry {e.No}.）";
        }
        var orderType = receipt ? PurchDocType.Order : PurchDocType.ReturnOrder;
        if (doc.OrderNo != "" && PurchDrafts.FirstOrDefault(x => x.No == doc.OrderNo && x.Type == orderType)?.Lines.FirstOrDefault(x => x.Iles.Contains(e.No)) == null)
            return $"{(receipt ? "采购订单" : "采购退货订单")} {doc.OrderNo} 的行已经不在了，不能撤销（BC：the {(receipt ? "order" : "return order")} line no longer exists）";
        return null;
    }

    /// 撤销收货 / 撤销退货发货 of one line: on the original posting date, a correction line (negative quantity) on the same posted
    /// document; an item ledger entry with the opposite quantity applied to the original one (BC: Applies-to / Applies-from Entry), with
    /// its expected cost turned back (with 预期成本过账到总账 also the interim G/L entries, as red ink); both entries are then done
    /// (已开票数量 = 数量, as BC marks them completely invoiced). The order's 已收货数量 (return order's 已退货发货数量) and tracking come back.
    public PurchResult UndoLine(GlDoc doc, int lineNo)
    {
        if (UndoRefusal(doc, lineNo) is { } why) throw new ArgumentException(why);
        var receipt = doc.Kind == GlKind.PurchaseReceipt;
        var what = receipt ? "撤销收货" : "撤销退货发货";
        var ol = doc.Lines[lineNo - 1];
        var oe = Iles[ol.IleNo - 1];
        var item = M.ItemById(oe.ItemId)!;
        var vs = Values.Where(v => v.IleNo == oe.No).ToList();
        decimal exp = vs.Sum(v => v.ExpectedAmount), expGl = vs.Sum(v => v.ExpectedPostedToGl);
        // The posting goes out under the posted document's number and id (BC: the correction line is a line of that document).
        var tmp = new GlDoc
        {
            Id = doc.Id, No = doc.No, Kind = doc.Kind, Date = doc.Date, ContactId = doc.ContactId, BuyFromId = doc.BuyFromId, LocationId = doc.LocationId,
            Currency = doc.Currency, Rate = doc.Rate, Dept = doc.Dept, Project = doc.Project, Correction = true, OrderNo = doc.OrderNo
        };
        var reg = Open($"{what} {doc.No} 第 {lineNo} 行", SourceCodeOf(doc));
        var ne = new Ile
        {
            No = Iles.Count + 1, Date = doc.Date, DocId = doc.Id, DocNo = doc.No, ItemId = oe.ItemId, LocationId = oe.LocationId, Qty = -oe.Qty,
            ApplyFromIle = oe.No, InvAccountId = oe.InvAccountId, OffsetAccountId = oe.OffsetAccountId, SourceCode = reg.SourceCode,
            LotNo = oe.LotNo, SerialNo = oe.SerialNo, Expiry = oe.Expiry, FromReceipt = oe.FromReceipt, FromShipment = oe.FromShipment,
            InterimAccountId = oe.InterimAccountId, AccrualAccountId = oe.AccrualAccountId, VariantCode = oe.VariantCode
        };
        var cl = ol.Copy();
        cl.Qty = -ol.Qty; cl.UomQty = ol.UomQty is decimal uq ? -uq : null; cl.CorrectsLine = lineNo; cl.IleNo = ne.No;
        cl.ApplToIleNo = oe.No; cl.ReceiptIleNo = 0; cl.ShipmentIleNo = 0; cl.ResNo = 0; cl.Memo = $"{what}（第 {lineNo} 行）";
        tmp.Lines.Add(cl);
        Iles.Add(ne);
        Index(ne);
        PostWhse(tmp, [ne]);
        CheckReservedStock(tmp, [ne]);
        var memo = $"{item.Name} {what}（{doc.No} 第 {lineNo} 行，冲回预期成本）";
        var v1 = AddValue(tmp, ne, doc.Date, oe.InvAccountId, oe.AccrualAccountId, -exp, false);
        v1.ExpectedAmount = -exp; v1.ExpectedCost = true; v1.ExpectedPostedToGl = -expGl; v1.IleQty = ne.Qty; v1.InvoicedQty = ne.Qty;
        // The original entry is done too (BC: Completely Invoiced): a value entry with its quantity as 已开票数量 and no amount.
        var v0 = AddValue(tmp, oe, doc.Date, oe.InvAccountId, 0, 0, false);
        v0.InvoicedQty = oe.Qty;
        CostOf(v1);   // the G/L below is v1's (G/L - Item Ledger Relation; with 自动成本过账 off it waits for the batch)
        if (expGl != 0)
        {
            Gl(tmp, doc.Date, new Cell(oe.InterimAccountId, "原收发时的存货科目（暂估）"), -expGl, memo, oe.LocationId, item.Id, cl);
            Gl(tmp, doc.Date, new Cell(oe.AccrualAccountId, "原收发时的存货应计科目（暂估）"), expGl, memo, oe.LocationId, item.Id, cl);
        }
        Close();
        doc.Lines.Add(cl);
        OnUndo(() => doc.Lines.Remove(cl));
        // The order (return order) line gets its quantity back.
        var msg = $"已{what}：{doc.No} 第 {lineNo} 行 {item.Name}{((oe.SerialNo ?? oe.LotNo) is { } tr ? " " + tr : "")} {Math.Abs(ol.PriceQty):0.#####}，更正行为第 {doc.Lines.Count} 行";
        var orderType = receipt ? PurchDocType.Order : PurchDocType.ReturnOrder;
        if (doc.OrderNo != "" && PurchDrafts.FirstOrDefault(x => x.No == doc.OrderNo && x.Type == orderType) is { } o
            && o.Lines.FirstOrDefault(x => x.Iles.Contains(oe.No)) is { } line)
        {
            var q = Math.Abs(ol.PriceQty);
            if (receipt) line.QtyReceived -= q; else line.ReturnQtyShipped -= q;
            if (receipt && line.BlanketOrderNo != "" && PurchDrafts.FirstOrDefault(b => b.No == line.BlanketOrderNo)?.Lines.FirstOrDefault(b => b.LineNo == line.BlanketOrderLineNo) is { } bl)
                bl.QtyReceived -= q;
            if (line.Tracking.FirstOrDefault(t => t.SerialNo == oe.SerialNo && t.LotNo == oe.LotNo) is { } t)
            {
                t.QtyHandled -= Math.Abs(oe.Qty);
                t.QtyToHandle = t.Qty - t.QtyHandled;
            }
            InitQtys(o, line);
            msg += $"；{orderType.Text()} {o.No} 第 {line.LineNo} 行的{(receipt ? "已收货" : "已退货发货")}数量回到 {(receipt ? line.QtyReceived : line.ReturnQtyShipped):0.#####}";
            return new(msg, Open(o.Type, o.No));
        }
        return new(msg, OpenPage(receipt ? "ap.posted-receipt" : "ap.posted-return-shipment", doc.No));
    }

    // ---------- 更正 / 取消 / 创建更正贷项通知单 (Correct / Cancel / Create Corrective Credit Memo) ----------

    /// Why a posted purchase invoice cannot be cancelled / corrected (null = it can), BC codeunit 1313's checks that apply here.
    public string? CorrectRefusal(GlDoc inv)
    {
        if (inv is not { Posted: true, Kind: GlKind.PurchaseInvoice }) return $"{inv.No} 不是已过账采购发票";
        if (CorrectedBy(inv) is { } by) return $"已过账采购发票 {inv.No} 已经被 {by.No} 取消 / 更正（BC：You cannot cancel this posted purchase invoice because it has already been cancelled.）";
        if (inv.PrepaymentOrderNo != null) return $"{inv.No} 是订单 {inv.PrepaymentOrderNo} 的预付款发票：请在订单上用「过账预付款贷项通知单」（BC：You cannot correct this posted purchase invoice because it is a prepayment invoice.）";
        var e = CvOf(CvSide.Vendor).FirstOrDefault(x => x.DocId == inv.Id && x.ReversalOfNo == 0);
        if (e == null || !e.Open || e.Remaining != e.Amount)
            return $"已过账采购发票 {inv.No} 已经全部或部分付款 / 核销，不能取消：先撤销核销（BC：You cannot cancel this posted purchase invoice because it is fully or partially paid.）";
        if (inv.Lines.Any(l => l.ChargeNo != null)) return $"{inv.No} 有商品附加费行：本原型的贷项通知单不过账附加费行，不能自动更正（手工开贷项通知单）";
        if (inv.Lines.Any(l => l.PrepmtDeduction)) return $"{inv.No} 扣除过预付款：本原型不能自动更正（请手工开贷项通知单并在订单上处理预付款）";
        foreach (var c in new[] { M.ContactById(inv.BuyFrom), M.ContactById(inv.ContactId) }.OfType<Contact>().Distinct())
            if (c.Vend.Blocked == PartyBlocked.All) return $"供应商 {c.Name} 已冻结（BC：You cannot correct this posted purchase invoice because vendor {c.Vend.No} is blocked.）";
        foreach (var l in inv.Lines.Where(l => l.ItemId != 0))
            if (M.ItemById(l.ItemId) is { Blocked: true } it) return $"商品 {it.Name} 已冻结（BC：You cannot correct this posted purchase invoice because item {it.No} is blocked.）";
        if (!InRange(WorkDate)) return $"工作日期 {WorkDate:yyyy-MM-dd} 不在允许过账期间";
        return null;
    }

    /// A credit memo for the whole invoice: same vendors, currency, location, 核销到单据编号 = the invoice; each line at the invoice's
    /// cost, item lines applied to the entry they brought in (exact cost reversing) with that entry's lot / serial.
    PurchDraft CorrectiveDraft(GlDoc inv)
    {
        var d = NewDraft(PurchDocType.CreditMemo);
        d.VendorId = inv.BuyFrom; d.PayToId = inv.BuyFromId != null ? inv.ContactId : 0;
        d.LocationId = inv.LocationId; d.Currency = inv.Currency; d.PaymentTerms = inv.PaymentTerms; d.Dept = inv.Dept; d.Project = inv.Project;
        d.YourReference = inv.YourReference; d.AppliesToDocNo = inv.No;
        d.PostingDescription = $"{PurchDocType.CreditMemo.Text()} {d.No}（更正 {inv.No}）";
        CalcDueDate(d);
        foreach (var g in PostedLines(inv))
        {
            var n = NewDraftLine(d);
            n.Type = g.Type; n.No = g.No; n.Description = g.Description; n.DirectUnitCost = g.Cost; n.VatProd = g.VatProd;
            n.Dept = g.Line.Dept; n.Project = g.Line.Project; n.Quantity = g.Qty; n.Uom = g.Uom; n.QtyPerUom = g.QtyPer; n.BinCode = g.Line.BinCode;
            if (g.Type == PurchLineType.Item && g.Ile != 0) n.ApplToItemEntry = g.Ile;
            InitQtys(d, n);
            if (g.Ile != 0) TrackFromEntry(n, g.Ile, Math.Abs(g.Line.Qty));
        }
        return d;
    }

    /// 创建更正贷项通知单 (Create Corrective Credit Memo): the draft, to change and post yourself.
    public PurchResult CreateCorrectiveCreditMemo(GlDoc inv)
    {
        if (CorrectRefusal(inv) is { } why) throw new ArgumentException(why);
        var d = CorrectiveDraft(inv);
        return new($"已创建采购贷项通知单 {d.No}（核销到已过账采购发票 {inv.No}，{d.Lines.Count} 行）", Open(d.Type, d.No));
    }

    /// 取消 (Cancel): the corrective credit memo, posted at once (供应商贷项通知单编号 = its own no., as BC fills it); the invoice is
    /// then 已取消 and applied (closed) by the credit memo.
    public (GlDoc CreditMemo, string Message) CancelInvoice(GlDoc inv)
    {
        if (CorrectRefusal(inv) is { } why) throw new ArgumentException(why);
        var d = CorrectiveDraft(inv);
        d.VendorCrMemoNo = d.No;
        PostDraft(d, null);
        var cm = CorrectedBy(inv) ?? throw new ArgumentException($"{inv.No} 的更正贷项通知单没有过账");
        return (cm, $"已取消已过账采购发票 {inv.No}：已过账更正贷项通知单 {cm.No}");
    }

    /// 更正 (Correct): cancel, then a new invoice copied from the posted one, to change and post.
    public PurchResult CorrectInvoice(GlDoc inv)
    {
        var (_, msg) = CancelInvoice(inv);
        var n = NewDraft(PurchDocType.Invoice);
        CopyDocument(n, inv.No, true);
        return new($"{msg}；已新建采购发票 {n.No}（从 {inv.No} 复制），改好后过账", Open(n.Type, n.No));
    }

    // ---------- demo ----------

    /// New CN demo books: number series for serials and lots on the tracked items, and a serial-tracked imported car (VINs typed in).
    public static void SeedTrackingDemo(GlBook gl)
    {
        var m = gl.M;
        if (m.Items.All(i => i.Name != "精密仪器") || m.Templates.All(t => t.Code != "成品")) return;
        if (m.NoSeries.All(s => s.Code != "SN")) m.NoSeries.Add(new NoSeriesDef { Code = "SN", Description = "序列号", StartingNo = "SN000001" });
        if (m.NoSeries.All(s => s.Code != "LOT")) m.NoSeries.Add(new NoSeriesDef { Code = "LOT", Description = "批号", StartingNo = "LOT000001" });
        GlOps.FindItem(m, "精密仪器").SerialNos = "SN";
        if (m.ItemByName("白银锭") is { } silver) silver.LotNos = "LOT";
        if (m.ItemByName("进口轿车") == null)
            GlOps.AddItem(m, new("进口轿车", "辆", Template: "成品", CostingMethod: "specific", TrackingCode: "serial", UnitPrice: 320000, PriceProfitCalc: "none"));
    }
}
