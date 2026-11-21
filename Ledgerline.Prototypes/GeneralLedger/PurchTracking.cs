using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Ledgerline.Prototypes.GeneralLedger;

// 采购单据的商品追踪和更正 (docs/ui-skeleton.md §6, BC):
// - 商品追踪行 (Item Tracking Lines, page 6510) on a purchase order / invoice / credit memo / return order line: several serials or
//   lots per line with 数量（基本）, 待处理数量（基本）and 待开票数量（基本）(Quantity (Base), Qty. to Handle (Base), Qty. to Invoice
//   (Base)); 分配序列号 / 分配批号 (Assign Serial No. / Assign Lot No.) from the item's 序列号编号系列 / 批号编号系列 (Serial Nos. /
//   Lot Nos.), 创建自定义序列号 (Create Customized SN), typed in, or 选择分录 (Select Entries) from stock for returns. Posting checks the
//   tracking against the quantity it posts, as BC does, and writes one item ledger entry per serial / lot.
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
}
