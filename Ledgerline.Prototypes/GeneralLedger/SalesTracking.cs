namespace Ledgerline.Prototypes.GeneralLedger;

// 销售单据的商品追踪行 (Item Tracking Lines on sales lines, BC page 6510), mirroring PurchTracking.cs. Quantities in base units.
// - Order / invoice (outbound): the serials / lots come from stock at the document's location: typed, or 选择分录 (Select Entries)
//   from the lots / serials on hand less what other open sales documents chose. An order ships the tracking lines' 待处理数量 and
//   invoices their 待开票数量 (what they shipped and did not invoice). With 个别计价 (Specific) costing each serial leaves at the cost of
//   its own inbound entry (Costing.cs, ReplaySpecific).
// - Credit memo / return order (inbound): the serials / lots that come back (a return order receives the tracking lines' 待处理数量
//   and invoices their 待开票数量, as an order ships and invoices them): from 获取要冲销的已过账单据行 (with 应用自商品分录 = the entry they left on,
//   so the cost comes back exactly), 选择分录 from what this customer was sold and did not return, or typed in.

public partial class GlBook
{
    static bool SalesInbound(SalesDraft d) => d.Type.Inbound();

    public Item SalesTrackedItem(SalesDraft d, SalesDraftLine l)
    {
        if (l.Type != SalesLineType.Item || l.No == "") throw new ArgumentException($"第 {l.LineNo} 行不是商品行");
        if (d.Type == SalesDocType.Quote) throw new ArgumentException("销售报价不用商品追踪：生成订单后在订单行上选序列号 / 批号");
        var item = GlOps.FindItem(M, l.No);
        if (item.Tracking == TrackingCode.None) throw new ArgumentException($"商品 {item.No} {item.Name} 没有商品跟踪代码，不用追踪");
        if (item.Type != ItemType.Inventory) throw new ArgumentException($"商品 {item.Name} 不是库存商品");
        return item;
    }

    public PurchTrackLine SalesTrackLine(SalesDraftLine l, int entryNo) => l.Tracking.FirstOrDefault(t => t.EntryNo == entryNo)
        ?? throw new UiFieldException("entryNo", $"第 {l.LineNo} 行没有追踪行 {entryNo}");

    public PurchTrackLine NewSalesTrackLine(SalesDraft d, SalesDraftLine l)
    {
        SalesTrackedItem(d, l);
        var t = new PurchTrackLine { EntryNo = l.Tracking.Select(x => x.EntryNo).DefaultIfEmpty(0).Max() + 1 };
        l.Tracking.Add(t);
        return t;
    }

    public void DeleteSalesTrackLine(SalesDraftLine l, PurchTrackLine t)
    {
        if (t.QtyHandled != 0 || t.QtyInvoiced != 0)
            throw new ArgumentException($"{t.SerialNo ?? t.LotNo} 已经{(t.QtyInvoiced != 0 ? "开票" : "发货")}，不能删除（BC：已过账的追踪不能删除）");
        l.Tracking.Remove(t);
    }

    /// What open sales orders / invoices (other tracking lines) already chose of a lot / serial at a location and did not ship yet.
    decimal SalesOutboundChosen(int itemId, string? lot, string? serial, int loc, PurchTrackLine? except) =>
        SalesDrafts.Where(x => x.Type is SalesDocType.Order or SalesDocType.Invoice && x.LocationId == loc)
            .SelectMany(x => x.Lines.Where(y => y.Type == SalesLineType.Item && M.Items.FirstOrDefault(i => i.No == y.No)?.Id == itemId))
            .SelectMany(y => y.Tracking).Where(t => t != except && t.LotNo == lot && t.SerialNo == serial).Sum(t => t.Qty - t.QtyHandled);

    void CheckSalesStock(SalesDraft d, Item item, string? lot, string? serial, decimal qty, PurchTrackLine? self)
    {
        if (lot == null && serial == null) return;
        var onHand = Remaining(item.Id, item.Tracking.UsesLot() ? lot : null, serial, d.LocationId);
        var chosen = SalesOutboundChosen(item.Id, lot, serial, d.LocationId, self);
        if (onHand - chosen < qty)
            throw new UiFieldException(serial != null ? "serialNo" : "lotNo", $"{(serial != null ? $"序列号 {serial}" : $"批号 {lot}")} 在 {M.LocName(d.LocationId)} 现有 {onHand:0.#####}，其他销售单据已选 {chosen:0.#####}，不够 {qty:0.#####}");
    }

    /// The outbound sale entries (shipment or invoice) of a lot / serial to this customer that have not all come back.
    List<Ile> SoldEntries(SalesDraft d, Item item, string? lot, string? serial) => ItemIles(item.Id)
        .Where(e => e.Qty < 0 && e.LotNo == lot && e.SerialNo == serial && Doc(e.DocId) is { Kind: GlKind.SalesShipment or GlKind.SalesInvoice } s && s.BuyFrom == d.CustomerId
            && SalesReturnableQty(e.No) > 0)
        .OrderByDescending(e => e.No).ToList();

    public void SetSalesTrackField(SalesDraft d, SalesDraftLine l, PurchTrackLine t, string k, string? s, decimal? n, DateTime? date)
    {
        var item = SalesTrackedItem(d, l);
        var inbound = SalesInbound(d);
        var serial = item.Tracking == TrackingCode.Serial;
        var lineQty = Uom.Base(l.Quantity, l.QtyPerUom);
        void Qty(decimal q)
        {
            if (q < 0) throw new UiFieldException("quantityBase", "数量（基本）不能是负数");
            if (serial && q > 1) throw new UiFieldException("quantityBase", "有序列号的追踪行数量（基本）只能是 0 或 1");
            if (q < Math.Max(t.QtyHandled, t.QtyInvoiced)) throw new UiFieldException("quantityBase", $"数量（基本）不能小于已过账的 {Math.Max(t.QtyHandled, t.QtyInvoiced):0.#####}");
            var others = l.Tracking.Where(x => x != t).Sum(x => x.Qty);
            if (others + q > lineQty) throw new UiFieldException("quantityBase", $"追踪行合计 {others + q:0.#####} 超过了行的数量（基本）{lineQty:0.#####}");
            if (!inbound && q > 0) CheckSalesStock(d, item, t.LotNo, t.SerialNo, q - t.QtyHandled, t);
            t.Qty = q; t.QtyToHandle = q - t.QtyHandled; t.QtyToInvoice = q - t.QtyInvoiced;
        }
        switch (k)
        {
            case "serialNo":
            {
                if (!serial) throw new UiFieldException(k, $"商品 {item.Name} 的跟踪代码是「{item.Tracking.Text()}」，不用序列号");
                if (t.QtyHandled != 0) throw new UiFieldException(k, "这个序列号已经发货 / 收回，不能改");
                var v = (s ?? "").Trim();
                if (v == "") { t.SerialNo = null; break; }
                if (d.Lines.SelectMany(x => x.Tracking).Any(x => x != t && x.SerialNo == v)) throw new UiFieldException(k, $"序列号 {v} 在这张单据上已经有了");
                if (inbound)
                {
                    if (Remaining(item.Id, null, v) > 0) throw new UiFieldException(k, $"序列号 {v} 还在库，不能退回（BC：Serial No. {v} is already on inventory）");
                    t.ApplToItemEntry = SoldEntries(d, item, null, v).FirstOrDefault()?.No ?? 0;
                }
                else CheckSalesStock(d, item, null, v, 1, t);
                t.SerialNo = v;
                if (t.Qty == 0) Qty(1);
                break;
            }
            case "lotNo":
            {
                if (!item.Tracking.UsesLot()) throw new UiFieldException(k, $"商品 {item.Name} 不用批号");
                if (t.QtyHandled != 0) throw new UiFieldException(k, "这个批号已经发货 / 收回，不能改");
                var v = (s ?? "").Trim();
                if (v != "" && l.Tracking.Any(x => x != t && x.LotNo == v)) throw new UiFieldException(k, $"批号 {v} 在这一行已经有了：改那一行的数量");
                t.LotNo = v == "" ? null : v;
                t.ExpirationDate = t.LotNo == null ? null : ExpiryOf(item.Id, t.LotNo);
                if (inbound) t.ApplToItemEntry = t.LotNo == null ? 0 : SoldEntries(d, item, t.LotNo, null).FirstOrDefault()?.No ?? 0;
                else if (t.LotNo != null && t.Qty > 0) CheckSalesStock(d, item, t.LotNo, null, t.Qty, t);
                break;
            }
            case "expirationDate":
                if (item.Tracking != TrackingCode.LotExpiry) throw new UiFieldException(k, $"商品 {item.Name} 不记到期日期");
                if (!inbound) throw new UiFieldException(k, "出库的到期日期取库存里这个批号的");
                t.ExpirationDate = date;
                break;
            case "quantityBase": Qty(n ?? 0); break;
            case "qtyToHandleBase":
            {
                var v = n ?? 0;
                if (d.Type is not (SalesDocType.Order or SalesDocType.ReturnOrder)) throw new UiFieldException(k, $"{d.Type.Text()}过账时全部处理：待处理数量（基本）= 数量（基本）");
                if (v < 0 || v > t.Qty - t.QtyHandled) throw new UiFieldException(k, $"待处理数量（基本）要在 0 ~ {t.Qty - t.QtyHandled:0.#####}（数量减去已{(inbound ? "收货" : "发货")}）");
                if (serial && v is not (0 or 1)) throw new UiFieldException(k, "序列号的待处理数量只能是 0 或 1");
                t.QtyToHandle = v;
                break;
            }
            case "qtyToInvoiceBase":
            {
                var v = n ?? 0;
                if (d.Type is not (SalesDocType.Order or SalesDocType.ReturnOrder)) throw new UiFieldException(k, $"{d.Type.Text()}过账时全部开票：待开票数量（基本）= 数量（基本）");
                if (v < 0 || v > t.Qty - t.QtyInvoiced) throw new UiFieldException(k, $"待开票数量（基本）要在 0 ~ {t.Qty - t.QtyInvoiced:0.#####}（数量减去已开票）");
                t.QtyToInvoice = v;
                break;
            }
            case "applToItemEntry":
            {
                var no = (int)(n ?? 0);
                if (no != 0)
                {
                    if (no < 1 || no > Iles.Count) throw new UiFieldException(k, $"没有商品分类账分录 {no}");
                    var e = Iles[no - 1];
                    if (e.ItemId != item.Id || (inbound ? e.Qty >= 0 : e.Qty <= 0))
                        throw new UiFieldException(k, $"商品分类账分录 {no} 不是 {item.Name} 的{(inbound ? "出库（销售）" : "入库")}分录");
                    if (e.LocationId != d.LocationId) throw new UiFieldException(k, $"商品分类账分录 {no} 在 {M.LocName(e.LocationId)}，单据在 {M.LocName(d.LocationId)}");
                    if (t.SerialNo == null && t.LotNo == null) { t.SerialNo = e.SerialNo; t.LotNo = e.LotNo; t.ExpirationDate = e.Expiry; }
                    else if (e.SerialNo != t.SerialNo || e.LotNo != t.LotNo) throw new UiFieldException(k, $"商品分类账分录 {no} 的序列号 / 批号是 {e.SerialNo ?? e.LotNo}，和这一行不同");
                    if (t.Qty == 0) Qty(Math.Min(inbound ? SalesReturnableQty(no) : ReturnableQty(no), lineQty - l.Tracking.Sum(x => x.Qty)));
                }
                t.ApplToItemEntry = no;
                break;
            }
            case "entryNo": break;
            default: throw new UiFieldException(k, $"追踪行字段 {k} 不能在这里修改");
        }
    }

    /// 选择分录 (Select Entries): a lot / serial onto the line, as much as is still undefined (a serial: 1). Outbound: from stock at the
    /// document's location; a credit memo: from what this customer was sold and did not return (applied from that entry).
    public PurchTrackLine SelectSalesTrackEntry(SalesDraft d, SalesDraftLine l, string? lot, string? serial, decimal? qty = null)
    {
        var item = SalesTrackedItem(d, l);
        lot = string.IsNullOrEmpty(lot) ? null : lot;
        serial = string.IsNullOrEmpty(serial) ? null : serial;
        if (lot == null && serial == null) throw new UiFieldException("serialNo", "请先选一行");
        if (l.Tracking.Any(t => t.SerialNo == serial && t.LotNo == lot)) throw new ArgumentException($"{serial ?? lot} 已经在这一行上了");
        var undefined = Uom.Base(l.Quantity, l.QtyPerUom) - l.Tracking.Sum(x => x.Qty);
        if (undefined <= 0) throw new ArgumentException("这一行的数量已经全部分配了（未定义数量为 0）：先加大行数量");
        decimal avail;
        var appl = 0;
        if (SalesInbound(d))
        {
            var sold = SoldEntries(d, item, lot, serial);
            if (sold.Count == 0) throw new ArgumentException($"{serial ?? lot} 没有卖给 {CustomerOf(d).Name} 又还没退回的分录");
            appl = sold[0].No;
            avail = SalesReturnableQty(appl);
        }
        else avail = Remaining(item.Id, item.Tracking.UsesLot() ? lot : null, serial, d.LocationId) - SalesOutboundChosen(item.Id, lot, serial, d.LocationId, null);
        if (avail <= 0) throw new ArgumentException($"{serial ?? lot} 在 {M.LocName(d.LocationId)} 没有可用库存");
        var t = NewSalesTrackLine(d, l);
        t.SerialNo = serial; t.LotNo = lot; t.ExpirationDate = lot == null ? null : ExpiryOf(item.Id, lot); t.ApplToItemEntry = appl;
        t.Qty = t.QtyToHandle = t.QtyToInvoice = Math.Min(Math.Min(avail, undefined), qty ?? decimal.MaxValue);
        return t;
    }

    // ---------- posting with tracking (called from SalesDocs.cs) ----------

    /// A tracked line being shipped (its tracking lines' 待处理数量) or invoiced / credited directly (all): one document line per lot /
    /// serial; BC checks the tracking adds up to the quantity posted. An inbound (credit memo) part is applied from its tracking line's entry.
    List<GlLine> SalesTrackedLines(SalesDraft d, SalesDraftLine l, Item item, ItemUom u, decimal uomQty, decimal baseQty, GlLine proto, bool inbound, bool all)
    {
        var active = l.Tracking.Select(t => (T: t, Q: all ? t.Qty : t.QtyToHandle)).Where(x => x.Q != 0).ToList();
        var sum = active.Sum(x => x.Q);
        if (sum != baseQty)
            throw new ArgumentException($"第 {l.LineNo} 行（{item.No} {item.Name}）：商品追踪行的{(all ? "数量（基本）" : "待处理数量（基本）")}合计是 {sum:0.#####}，必须是 {baseQty:0.#####}" +
                $"（BC：{(all ? "Quantity (Base)" : "Qty. to Handle (Base)")} in the item tracking assigned to the document line for item {item.No} is currently {sum:0.#####}. It must be {baseQty:0.#####}.）" +
                $"请打开「商品追踪行」{(inbound ? "填退回的序列号 / 批号" : "选择要发出的序列号 / 批号（分次发货时把这次不发的待处理数量改成 0）")}");
        var given = active.Select(x => new TrackReq(x.T.LotNo, x.T.SerialNo, x.T.ExpirationDate ?? (inbound && x.T.ApplToItemEntry != 0 ? Iles[x.T.ApplToItemEntry - 1].Expiry : null), x.Q)).ToList();
        var parts = TrackingParts(item, inbound ? baseQty : -baseQty, inbound, d.LocationId, given);
        var uq = Uom.Split(uomQty, u.QtyPer, parts.Select(p => Math.Abs(p.Qty)).ToList());
        var res = new List<GlLine>();
        for (var i = 0; i < parts.Count; i++)
        {
            var g = proto.Copy();
            g.Qty = Math.Abs(parts[i].Qty); g.LotNo = parts[i].Lot; g.SerialNo = parts[i].Serial; g.Expiry = parts[i].Expiry;
            var appl = active[i].T.ApplToItemEntry;
            if (appl != 0)
            {
                var e = Iles[appl - 1];
                if (e.ItemId != item.Id || e.LotNo != g.LotNo || e.SerialNo != g.SerialNo || (inbound ? e.Qty >= 0 : e.Qty <= 0))
                    throw new ArgumentException($"第 {l.LineNo} 行：商品分类账分录 {appl} 不是 {item.Name} {g.SerialNo ?? g.LotNo} 的{(inbound ? "销售出库" : "入库")}分录");
                var left = inbound ? SalesReturnableQty(appl) : ReturnableQty(appl);
                if (left < g.Qty) throw new ArgumentException($"第 {l.LineNo} 行：商品分类账分录 {appl}（{e.DocNo}）只剩 {left:0.#####}");
            }
            g.ApplToIleNo = appl;
            res.Add(Uom.Mark(g, item, u, uq[i]));
        }
        return res;
    }

    /// Invoicing a tracked order (return order) line: the shipment (return receipt) entries of the lots / serials whose 待开票数量（基本）say so (at most what each shipped
    /// and did not invoice), in the tracking lines' order.
    List<(int Ile, decimal Take)> SalesTrackedTakes(SalesDraftLine l, Item item, List<(int Ile, decimal Open)> opens, decimal baseQty)
    {
        var left = opens.ToDictionary(x => x.Ile, x => x.Open);
        var takes = new List<(int, decimal)>();
        var need = baseQty;
        foreach (var t in l.Tracking.Where(t => t.QtyToInvoice != 0))
        {
            if (need == 0) break;
            var want = Math.Min(Math.Min(t.QtyToInvoice, t.QtyHandled - t.QtyInvoiced), need);
            foreach (var (ile, _) in opens.Where(o => Iles[o.Ile - 1].LotNo == t.LotNo && Iles[o.Ile - 1].SerialNo == t.SerialNo))
            {
                if (want == 0) break;
                var take = Math.Min(want, left[ile]);
                if (take <= 0) continue;
                takes.Add((ile, take));
                left[ile] -= take; want -= take; need -= take;
            }
        }
        if (need != 0)
            throw new ArgumentException($"第 {l.LineNo} 行（{item.No} {item.Name}）：商品追踪行里已发货未开票、待开票的数量不够 {baseQty:0.#####}，还差 {need:0.#####}" +
                "（BC：Qty. to Invoice (Base) in the item tracking ... It must be ...）：在「商品追踪行」填待开票数量（基本）");
        return takes;
    }

    static void SalesTrackHandled(SalesDraftLine l)
    {
        foreach (var t in l.Tracking)
        {
            t.QtyHandled += t.QtyToHandle;
            t.QtyToHandle = t.Qty - t.QtyHandled;
        }
    }

    /// After invoicing: a direct document handled and invoiced it all; an order's tracking lines count what their shipment entries invoiced.
    void SalesTrackInvoiced(SalesDraftLine l, bool direct, decimal q)
    {
        if (direct)
        {
            foreach (var t in l.Tracking) { t.QtyHandled = t.QtyInvoiced = t.Qty; t.QtyToHandle = t.QtyToInvoice = 0; }
            return;
        }
        var inv = InvoicedQtys();
        foreach (var t in l.Tracking)
        {
            t.QtyInvoiced = Math.Abs(l.Iles.Where(n => Iles[n - 1].LotNo == t.LotNo && Iles[n - 1].SerialNo == t.SerialNo).Sum(n => inv.GetValueOrDefault(n)));
            t.QtyToInvoice = t.Qty - t.QtyInvoiced;
        }
    }
}
