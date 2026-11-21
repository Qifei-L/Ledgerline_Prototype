namespace Ledgerline.Prototypes.GeneralLedger;

// 销售报价、销售退货订单、撤销发货 / 撤销退货收货 (BC: Sales Quote, Sales Return Order, Undo Shipment / Undo Return Receipt), on the
// sales drafts of SalesDocs.cs and mirroring the purchase side (PurchaseDocs.cs: quote → 生成订单, return order → return shipment;
// PurchTracking.cs: Undo Receipt / Undo Return Shipment).
// - 销售报价 (Quote): a customer, or a contact (prospect) who is not a customer yet, with lines; release / reopen; 生成订单 (Make
//   Order) makes a sales order with the quote's header and lines, keeps the quote no. on the order (报价编号) and deletes the quote.
// - 销售退货订单 (Return Order): lines (获取要冲销的已过账单据行 from posted invoices / shipments: lot / serial and 应用自商品分录 come
//   along); 收货 (Receive) posts a 已过账退货收货 (Posted Return Receipt: the goods come back into stock at the cost they left at,
//   as expected cost, with 预期成本过账到总账 Dr 存货科目（暂估）/ Cr 销售成本科目（暂估）); 开票 (Invoice) posts a 已过账销售贷项通知单
//   crediting the return receipt's entries (revenue, VAT, the customer entry applied to 核销到单据编号; the expected cost turns
//   actual: Dr 存货 / Cr 销售成本). Both may be partial.
// - 撤销发货 / 撤销退货收货: a correction line on the posted document and an item ledger entry with the opposite quantity applied to the
//   original one; refused once the line is invoiced (BC: Qty. Shipped Not Invoiced / Return Qty. Rcd. Not Invd. must be Quantity).

public partial class GlBook
{
    // ---------- 销售报价 → 生成订单 (Make Order) ----------

    /// BC (Sales-Quote to Order): the quote's customer must be a customer (a contact first becomes one), not blocked; the order takes
    /// the header and the lines, 报价编号 = the quote; the quote is deleted.
    public PurchResult MakeSalesOrder(SalesDraft q)
    {
        if (q.Type != SalesDocType.Quote) throw new ArgumentException("只有销售报价能生成订单");
        if (q.CustomerId == 0)
            throw new UiFieldException("sellToCustomerNo", $"报价 {q.No} 的联系人「{q.ContactName}」还不是客户：先建客户卡片，再在报价上填客户编号，然后生成订单" +
                "（BC：Make Order 要先从联系人创建客户）");
        var sell = CustomerOf(q);
        var bill = BillToOf(q);
        foreach (var c in new[] { sell, bill }.Distinct())
            if (c.Cust.Blocked == PartyBlocked.All) throw new ArgumentException($"客户 {c.Name} 已冻结（{c.Cust.Blocked.Text()}），不能生成订单");
        if (!q.Lines.Any(l => l.Type == SalesLineType.Item && l.No != "" && l.Quantity != 0)) throw new ArgumentException($"报价 {q.No} 没有数量不为 0 的商品行");
        foreach (var l in q.Lines.Where(l => l.Quantity != 0 && l.No == "" && l.Type == SalesLineType.Item)) throw new ArgumentException($"第 {l.LineNo} 行有数量但没有编号");
        var o = NewSalesDraft(SalesDocType.Order);
        o.CustomerId = q.CustomerId; o.BillToId = q.BillToId; o.LocationId = q.LocationId; o.Currency = q.Currency; o.PaymentTerms = q.PaymentTerms;
        o.PricesInclVat = q.PricesInclVat; o.ExternalDocNo = q.ExternalDocNo; o.YourReference = q.YourReference; o.Dept = q.Dept; o.Project = q.Project;
        o.AssignedUser = q.AssignedUser; o.ShipmentDate = q.ShipmentDate; o.ContactName = q.ContactName; o.QuoteNo = q.No;
        CalcSalesDueDate(o);
        foreach (var l in q.Lines)
        {
            var n = NewSalesLine(o);
            n.Type = l.Type; n.No = l.No; n.Description = l.Description; n.UnitPrice = l.UnitPrice; n.LineDiscountPct = l.LineDiscountPct;
            n.VatProd = l.VatProd; n.Dept = l.Dept; n.Project = l.Project; n.Uom = l.Uom; n.QtyPerUom = l.QtyPerUom; n.VariantCode = l.VariantCode;
            n.UnitCostLcy = l.UnitCostLcy; n.BinCode = l.BinCode; n.Quantity = l.Quantity; n.ShipmentDate = l.ShipmentDate ?? o.ShipmentDate;
            InitSalesQtys(o, n);
        }
        SalesDrafts.Remove(q);
        return new($"已从报价 {q.No} 生成销售订单 {o.No}，报价已删除", OpenSales(o.Type, o.No));
    }

    // ---------- 销售退货订单 (Return Order) ----------

    public void SetReturnQtyToReceive(SalesDraft d, SalesDraftLine l, decimal q)
    {
        if (d.Type != SalesDocType.ReturnOrder) throw new UiFieldException("returnQtyToReceive", "只有销售退货订单有待收货退货数量");
        var max = l.Quantity - l.ReturnQtyReceived;
        if (q < 0 || q > max) throw new UiFieldException("returnQtyToReceive", $"待收货退货数量要在 0 ~ {max:0.#####}（数量减去已收货退货数量）");
        l.ReturnQtyToReceive = q;
        // BC: Qty. to Invoice follows (what is received and not invoiced plus what comes back now).
        l.QtyToInvoice = Math.Min(l.Quantity - l.QtyInvoiced, l.ReturnQtyReceived - l.QtyInvoiced + q);
    }

    /// 收货 (Receive): one posted return receipt for the inventory lines' 待收货退货数量: item ledger entries into stock applied from
    /// 应用自商品分录 (tracked: each tracking line's entry), so the goods come back at the cost they left at; without one at the line's
    /// 单位成本（本位币）. Expected cost until the credit memo. Service / non-inventory lines only count as received.
    GlDoc? PostSalesReturnReceipt(SalesDraft d, Contact bill)
    {
        var todo = d.Lines.Where(l => l.Type == SalesLineType.Item && l.ReturnQtyToReceive != 0).ToList();
        if (todo.Count == 0) return null;
        var g = NewSalesDoc(d, GlKind.SalesReturnReceipt);
        var map = new List<(SalesDraftLine Draft, GlLine Line)>();
        foreach (var l in todo)
        {
            var item = GlOps.FindItem(M, l.No);
            if (item.Type != ItemType.Inventory) continue;
            var u = SalesLineUom(l, item);
            var baseQ = Uom.Base(l.ReturnQtyToReceive, u.QtyPer);
            var proto = new GlLine
            {
                ItemId = item.Id, Qty = baseQ, Price = PostedUnitPrice(d, l), Dept = l.Dept, Project = l.Project, BinCode = l.BinCode,
                VariantCode = l.VariantCode, ApplToIleNo = l.ApplFromItemEntry, UnitCost = l.UnitCostLcy, TaxCodeId = M.VatRow(bill.VatBus, l.VatProd).Id
            };
            if (item.Tracking != TrackingCode.None)
            {
                foreach (var part in SalesTrackedLines(d, l, item, u, l.ReturnQtyToReceive, baseQ, proto, true, false)) { g.Lines.Add(part); map.Add((l, part)); }
                continue;
            }
            if (l.ApplFromItemEntry != 0) CheckSalesApplFrom(l, item, l.ApplFromItemEntry, baseQ);
            var gl = Uom.Mark(proto, item, u, l.ReturnQtyToReceive);
            g.Lines.Add(gl);
            map.Add((l, gl));
        }
        if (g.Lines.Count > 0) PostSalesOrThrow(g);
        foreach (var (dl, gl) in map) dl.Iles.Add(gl.IleNo);
        foreach (var l in todo)
        {
            SalesTrackHandled(l);
            l.ReturnQtyReceived += l.ReturnQtyToReceive;
        }
        if (g.Lines.Count == 0) { Docs.Remove(g); return null; }
        return g;
    }

    /// 退货收货 (Return Receipt), posting-engine part: the goods come in applied from the outbound sale entry (its cost comes back);
    /// without one at the line's unit cost. Expected cost; with 预期成本过账到总账 the interim accounts as a shipment's, reversed.
    void SalesReturnReceiptEntry(GlDoc d, GlLine l, Item item, Contact contact, Ile ile)
    {
        var c = M.Cogs(item, contact);
        l.CogsAccountId = c.Id; l.CogsSource = c.Source;
        ile.Qty = l.Qty; ile.ApplyFromIle = l.ApplToIleNo; ile.OffsetAccountId = c.Id;
        if (l.ApplToIleNo == 0 && l.UnitCost is decimal uc) ile.FixedAmount = Money.Round(l.PriceQty * uc);
        ile.FromShipment = true;
        SalesInterim(item, contact, ile);
    }

    // ---------- 撤销发货 / 撤销退货收货 (Undo Shipment / Undo Return Receipt) ----------

    /// Why a posted sales shipment / return receipt line cannot be undone (null = it can). BC: not invoiced, not undone yet, not a
    /// correction line, its entry not revalued / adjusted; a shipment's goods not returned, a return receipt's still in stock.
    public string? SalesUndoRefusal(GlDoc doc, int lineNo)
    {
        var ship = doc.Kind == GlKind.SalesShipment;
        if (!doc.Posted || doc.Kind is not (GlKind.SalesShipment or GlKind.SalesReturnReceipt)) return $"{doc.No} 不是已过账销售发货或退货收货";
        if (lineNo < 1 || lineNo > doc.Lines.Count) return $"{doc.No} 没有第 {lineNo} 行";
        var ol = doc.Lines[lineNo - 1];
        if (ol.CorrectsLine != null) return $"{doc.No} 第 {lineNo} 行是撤销产生的更正行，不能再撤销";
        if (doc.Lines.Any(x => x.CorrectsLine == lineNo))
            return $"{doc.No} 第 {lineNo} 行已经撤销过（BC：This {(ship ? "shipment" : "receipt")} has already been reversed.）";
        if (ol.IleNo == 0) return $"{doc.No} 第 {lineNo} 行没有商品分类账分录";
        var e = Iles[ol.IleNo - 1];
        var item = M.ItemById(e.ItemId)!;
        var tr = (e.SerialNo ?? e.LotNo) is { } t ? " " + t : "";
        var vs = Values.Where(v => v.IleNo == e.No).ToList();
        if (vs.Sum(v => v.InvoicedQty) != 0)
            return ship ? $"{doc.No} 第 {lineNo} 行（{item.Name}{tr}）已经开票，不能撤销发货：先用贷项通知单 / 退货订单冲回（BC：Qty. Shipped Not Invoiced must be equal to Quantity）"
                : $"{doc.No} 第 {lineNo} 行（{item.Name}{tr}）已经开了贷项通知单，不能撤销退货收货（BC：Return Qty. Rcd. Not Invd. must be equal to Quantity）";
        if (vs.Any(v => v.EntryType == ValueEntryType.Revaluation) || vs.Where(v => v.IsAdjustment).Sum(v => v.Amount) != 0)
            return $"{doc.No} 第 {lineNo} 行的商品分类账分录 {e.No} 已经重估或调整过成本，不能撤销";
        if (!InRange(doc.Date)) return $"{doc.No} 的过账日期 {doc.Date:yyyy-MM-dd} 不在允许过账期间 {AllowFrom:yyyy-MM-dd} ~ {AllowTo:yyyy-MM-dd}（撤销按原过账日期过账）";
        if (ship)
        {
            if (SalesReturnableQty(e.No) != -e.Qty)
                return $"{doc.No} 第 {lineNo} 行（{item.Name}{tr}）的商品分类账分录 {e.No} 已经有退货收回，不能撤销发货";
        }
        else
        {
            // The goods must still be here in full: nothing sold, returned or consumed from the entry (BC: Remaining Quantity = Quantity).
            var used = item.Costing == CostingMethod.Fifo ? ItemApplications(item.Id).Where(a => a.InboundEntryNo == e.No).Sum(a => a.Qty) : 0;
            var applied = Iles.Any(x => x.ApplyFromIle == e.No);
            var onHand = ItemIles(item.Id).Where(x => x.LocationId == e.LocationId && (e.LotNo == null || x.LotNo == e.LotNo) && (e.SerialNo == null || x.SerialNo == e.SerialNo)).Sum(x => x.Qty);
            if (used > 0 || applied || onHand < e.Qty)
                return $"{doc.No} 第 {lineNo} 行（{item.Name}{tr}）的商品分类账分录 {e.No} 已经被出库或消耗（{M.LocName(e.LocationId)} 现有 {onHand:0.#####}），不能撤销退货收货" +
                    $"（BC：You cannot undo line {lineNo} because there is not sufficient remaining quantity on item ledger entry {e.No}.）";
        }
        if (Res.Any(r => r.SupplyIle == e.No)) return $"商品分类账分录 {e.No} 有预留（预留分录），先取消预留再撤销";
        var orderType = ship ? SalesDocType.Order : SalesDocType.ReturnOrder;
        if (doc.OrderNo != "" && SalesDrafts.FirstOrDefault(x => x.No == doc.OrderNo && x.Type == orderType)?.Lines.FirstOrDefault(x => x.Iles.Contains(e.No)) == null)
            return $"{orderType.Text()} {doc.OrderNo} 的行已经不在了，不能撤销（BC：the {(ship ? "order" : "return order")} line no longer exists）";
        return null;
    }

    /// 撤销发货 / 撤销退货收货 of one line, as PurchTracking.cs UndoLine: on the original posting date, a correction line (negative
    /// quantity) on the same posted document; an item ledger entry with the opposite quantity applied to the original one, its expected
    /// cost turned back (with 预期成本过账到总账 also the interim G/L entries: 存货科目（暂估）and 销售成本科目（暂估）); both entries are then
    /// done (已开票数量 = 数量). The order's 已发货数量 (return order's 已收货退货数量) and the tracking lines come back.
    public PurchResult SalesUndoLine(GlDoc doc, int lineNo)
    {
        if (SalesUndoRefusal(doc, lineNo) is { } why) throw new ArgumentException(why);
        var ship = doc.Kind == GlKind.SalesShipment;
        var what = ship ? "撤销发货" : "撤销退货收货";
        var ol = doc.Lines[lineNo - 1];
        var oe = Iles[ol.IleNo - 1];
        var item = M.ItemById(oe.ItemId)!;
        var vs = Values.Where(v => v.IleNo == oe.No).ToList();
        decimal exp = vs.Sum(v => v.ExpectedAmount), expGl = vs.Sum(v => v.ExpectedPostedToGl);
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
            LotNo = oe.LotNo, SerialNo = oe.SerialNo, Expiry = oe.Expiry, FromShipment = oe.FromShipment,
            InterimAccountId = oe.InterimAccountId, AccrualAccountId = oe.AccrualAccountId, VariantCode = oe.VariantCode
        };
        var cl = ol.Copy();
        cl.Qty = -ol.Qty; cl.UomQty = ol.UomQty is decimal uq ? -uq : null; cl.CorrectsLine = lineNo; cl.IleNo = ne.No;
        cl.ApplToIleNo = oe.No; cl.SalesShipmentIleNo = 0; cl.ReturnReceiptIleNo = 0; cl.ResNo = 0; cl.Memo = $"{what}（第 {lineNo} 行）";
        tmp.Lines.Add(cl);
        Iles.Add(ne);
        Index(ne);
        PostWhse(tmp, [ne]);
        CheckReservedStock(tmp, [ne]);
        var memo = $"{item.Name} {what}（{doc.No} 第 {lineNo} 行，冲回预期成本）";
        var v1 = AddValue(tmp, ne, doc.Date, oe.InvAccountId, oe.OffsetAccountId, -exp, false);
        v1.ExpectedAmount = -exp; v1.ExpectedCost = true; v1.ExpectedPostedToGl = -expGl; v1.IleQty = ne.Qty; v1.InvoicedQty = ne.Qty;
        // The original entry is done too (BC: Completely Invoiced): a value entry with its quantity as 已开票数量 and no amount.
        var v0 = AddValue(tmp, oe, doc.Date, oe.InvAccountId, 0, 0, false);
        v0.InvoicedQty = oe.Qty;
        CostOf(v1);
        if (expGl != 0)
        {
            Gl(tmp, doc.Date, new Cell(oe.InterimAccountId, "原收发时的存货科目（暂估）"), -expGl, memo, oe.LocationId, item.Id, cl);
            Gl(tmp, doc.Date, new Cell(oe.AccrualAccountId, "原收发时的销售成本科目（暂估）"), expGl, memo, oe.LocationId, item.Id, cl);
        }
        Close();
        doc.Lines.Add(cl);
        OnUndo(() => doc.Lines.Remove(cl));
        var msg = $"已{what}：{doc.No} 第 {lineNo} 行 {item.Name}{((oe.SerialNo ?? oe.LotNo) is { } tr ? " " + tr : "")} {Math.Abs(ol.PriceQty):0.#####}，更正行为第 {doc.Lines.Count} 行";
        var orderType = ship ? SalesDocType.Order : SalesDocType.ReturnOrder;
        if (doc.OrderNo != "" && SalesDrafts.FirstOrDefault(x => x.No == doc.OrderNo && x.Type == orderType) is { } o
            && o.Lines.FirstOrDefault(x => x.Iles.Contains(oe.No)) is { } line)
        {
            var q = Math.Abs(ol.PriceQty);
            if (ship) line.QtyShipped -= q; else line.ReturnQtyReceived -= q;
            // The undone entry is closed (invoiced in full by the undo): invoicing the line no longer takes from it.
            line.Iles.Remove(oe.No);
            if (line.Tracking.FirstOrDefault(t => t.SerialNo == oe.SerialNo && t.LotNo == oe.LotNo) is { } t)
            {
                t.QtyHandled -= Math.Abs(oe.Qty);
                t.QtyToHandle = t.Qty - t.QtyHandled;
            }
            InitSalesQtys(o, line);
            msg += $"；{orderType.Text()} {o.No} 第 {line.LineNo} 行的{(ship ? "已发货数量" : "已收货退货数量")}回到 {(ship ? line.QtyShipped : line.ReturnQtyReceived):0.#####}";
            return new(msg, OpenSales(o.Type, o.No));
        }
        return new(msg, OpenSalesPage(SalesPostedPage(doc.Kind), doc.No));
    }
}
