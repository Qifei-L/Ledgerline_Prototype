namespace Ledgerline.Prototypes.GeneralLedger;

// Purchase document corrections (PurchTracking.cs): 获取收货行 / 获取退货发货行, 核销分录 of a credit memo / return order,
// 撤销收货 / 撤销退货发货 and 更正 / 取消 / 创建更正贷项通知单 of a posted purchase invoice.

public partial class GlBook
{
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
}
