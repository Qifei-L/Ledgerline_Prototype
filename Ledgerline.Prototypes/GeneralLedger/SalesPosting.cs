namespace Ledgerline.Prototypes.GeneralLedger;

// 过账 (Post) of a sales draft (SalesDocs.cs): the options, the checks, building the posted documents and the parts the posting engine
// calls back (GlBook.PostCore).

public partial class GlBook
{
    // ---------- 过账 (Post) ----------

    /// Post a draft. option: order = ship / invoice / shipAndInvoice; return order = receive / invoice / receiveAndInvoice; invoice
    /// and credit memo post in full. A fully shipped (received) and invoiced order / return order is deleted, as are posted invoices
    /// and credit memos; a partly posted one stays, released. A quote does not post (生成订单).
    public PurchResult PostSalesDraft(SalesDraft d, string? option)
    {
        if (d.Type == SalesDocType.Quote) throw new ArgumentException("销售报价不能过账：先「生成订单」");
        var retOrder = d.Type == SalesDocType.ReturnOrder;
        var (ship, invoice) = (d.Type, option) switch
        {
            (SalesDocType.Order, null or "" or "shipAndInvoice") or (SalesDocType.ReturnOrder, null or "" or "receiveAndInvoice") => (true, true),
            (SalesDocType.Order, "ship") or (SalesDocType.ReturnOrder, "receive") => (true, false),
            (SalesDocType.Order or SalesDocType.ReturnOrder, "invoice") => (false, true),
            (SalesDocType.Invoice or SalesDocType.CreditMemo, null or "" or "invoice") => (false, true),
            _ => throw new UiFieldException("option", $"过账选项看不懂：{option}（订单：ship / invoice / shipAndInvoice；退货订单：receive / invoice / receiveAndInvoice；发票、贷项通知单：invoice）")
        };
        var bill = BillToOf(d);
        var sell = CustomerOf(d);
        foreach (var c in new[] { sell, bill }.Distinct())
        {
            if (c.Cust.Blocked == PartyBlocked.All) throw new ArgumentException($"客户 {c.Name} 已冻结（{c.Cust.Blocked.Text()}）");
            if (ship && !retOrder && c.Cust.Blocked == PartyBlocked.Ship) throw new ArgumentException($"客户 {c.Name} 已冻结发货（{c.Cust.Blocked.Text()}）");
            if (invoice && c.Cust.Blocked == PartyBlocked.Invoice) throw new ArgumentException($"客户 {c.Name} 已冻结开票（{c.Cust.Blocked.Text()}）");
        }
        foreach (var l in d.Lines.Where(l => l.Quantity != 0 && l.No == "" && l.Type == SalesLineType.Item)) throw new ArgumentException($"第 {l.LineNo} 行有数量但没有编号");
        if (!InRange(d.PostingDate))
            throw new UiFieldException("postingDate", $"过账日期 {d.PostingDate:yyyy-MM-dd} 不在允许过账期间 {AllowFrom:yyyy-MM-dd} ~ {AllowTo:yyyy-MM-dd}");
        d.Status = SalesStatus.Released;
        var posted = new List<GlDoc>();
        var handled = ship && d.Lines.Any(l => (retOrder ? l.ReturnQtyToReceive : l.QtyToShip) != 0);
        if (ship && (retOrder ? PostSalesReturnReceipt(d, bill) : PostSalesShipment(d, bill)) is { } s) posted.Add(s);
        if (invoice)
        {
            // BC (Sales-Post): invoicing an order (return order) without shipping (receiving) takes at most what is shipped (received)
            // and not invoiced.
            var qtys = new Dictionary<SalesDraftLine, decimal>();
            foreach (var l in d.Lines.Where(l => l.Type == SalesLineType.Item && l.No != ""))
            {
                var q = d.Type switch
                {
                    SalesDocType.Order => Math.Min(l.QtyToInvoice, l.QtyShipped - l.QtyInvoiced),
                    SalesDocType.ReturnOrder => Math.Min(l.QtyToInvoice, l.ReturnQtyReceived - l.QtyInvoiced),
                    _ => l.Quantity
                };
                if (q > 0) qtys[l] = q;
            }
            if (qtys.Count > 0) posted.Add(PostSalesInvoiceSide(d, bill, qtys));
        }
        if (posted.Count == 0 && !handled)
            throw new ArgumentException($"没有要过账的内容（BC：There is nothing to post）：检查行上的{d.Type switch
            {
                SalesDocType.Order => "待发货数量 / 待开票数量（只开票时：已发货未开票的数量）",
                SalesDocType.ReturnOrder => "待收货退货数量 / 待开票数量（只开票时：已收货未开票的数量）",
                _ => "数量"
            }}");
        var done = d.Type switch
        {
            SalesDocType.Order => d.Lines.All(l => l.QtyInvoiced == l.Quantity && l.QtyShipped == l.Quantity),
            SalesDocType.ReturnOrder => d.Lines.All(l => l.QtyInvoiced == l.Quantity && l.ReturnQtyReceived == l.Quantity),
            _ => true
        };
        if (done) SalesDrafts.Remove(d);
        else foreach (var l in d.Lines) InitSalesQtys(d, l);
        var last = posted.LastOrDefault();
        var msg = (posted.Count == 0 ? $"已记为已{(retOrder ? "收货" : "发货")}（这些行没有分录）" : $"已过账：{string.Join("、", posted.Select(p => $"{(p.Kind == GlKind.SalesShipment ? "销售发货" : p.Kind.Text())} {p.No}"))}")
            + (done && d.Type == SalesDocType.Order ? $"；销售订单 {d.No} 已全部发货并开票，已删除" : "")
            + (done && retOrder ? $"；销售退货订单 {d.No} 已全部收货并开票，已删除" : "");
        return new(msg, done && last != null ? OpenSalesPage(SalesPostedPage(last.Kind), last.No) : OpenSales(d.Type, d.No));
    }

    GlDoc NewSalesDoc(SalesDraft d, GlKind kind)
    {
        var g = NewDoc(kind, d.PostingDate);
        // The bill-to customer is the document's contact (ledger entry, posting groups); the sell-to customer is kept beside it.
        g.ContactId = d.BillTo; g.BuyFromId = d.BillTo != d.CustomerId ? d.CustomerId : null;
        g.LocationId = d.LocationId; g.Currency = d.Currency; g.Dept = d.Dept; g.Project = d.Project;
        g.YourReference = d.YourReference is { Length: > 0 } yr ? yr : null;
        g.PostingDescription = d.PostingDescription is { Length: > 0 } pd ? pd : null;
        g.OrderNo = d.Type is SalesDocType.Order or SalesDocType.ReturnOrder ? d.No : "";
        g.ExtDocNo = d.ExternalDocNo;
        return g;
    }

    void PostSalesOrThrow(GlDoc g)
    {
        if (Post(g) is { } err) { Docs.Remove(g); throw new ArgumentException(err); }
    }

    static ItemUom SalesLineUom(SalesDraftLine l, Item item)
    {
        var u = item.UomOf(l.Uom, "unitOfMeasureCode");
        if (u.QtyPer != l.QtyPerUom) throw new UiFieldException("unitOfMeasureCode", $"第 {l.LineNo} 行：商品 {item.Name} 的计量单位 {u.Code} 每单位数量已改成 {u.QtyPer:0.#####}，行上是 {l.QtyPerUom:0.#####}：请重新选单位代码");
        return u;
    }

    /// 发货 (Ship): one posted sales shipment for the inventory lines' 待发货数量: item ledger entries out of stock at expected cost
    /// (one per lot / serial of the tracking lines' 待处理数量). Service / non-inventory lines only count as shipped.
    GlDoc? PostSalesShipment(SalesDraft d, Contact bill)
    {
        var todo = d.Lines.Where(l => l.Type == SalesLineType.Item && l.QtyToShip != 0).ToList();
        if (todo.Count == 0) return null;
        var g = NewSalesDoc(d, GlKind.SalesShipment);
        var map = new List<(SalesDraftLine Draft, GlLine Line)>();
        foreach (var l in todo)
        {
            var item = GlOps.FindItem(M, l.No);
            if (item.Type != ItemType.Inventory) continue;
            var u = SalesLineUom(l, item);
            var baseQ = Uom.Base(l.QtyToShip, u.QtyPer);
            var proto = new GlLine
            {
                ItemId = item.Id, Qty = baseQ, Price = PostedUnitPrice(d, l), Dept = l.Dept, Project = l.Project, BinCode = l.BinCode,
                VariantCode = l.VariantCode, ApplToIleNo = l.ApplToItemEntry, TaxCodeId = M.VatRow(bill.VatBus, l.VatProd).Id
            };
            if (item.Tracking != TrackingCode.None)
            {
                foreach (var part in SalesTrackedLines(d, l, item, u, l.QtyToShip, baseQ, proto, false, false)) { g.Lines.Add(part); map.Add((l, part)); }
                continue;
            }
            if (l.ApplToItemEntry != 0) CheckSalesApplTo(d, l, item, baseQ);
            var gl = Uom.Mark(proto, item, u, l.QtyToShip);
            g.Lines.Add(gl);
            map.Add((l, gl));
        }
        if (g.Lines.Count > 0) PostSalesOrThrow(g);
        foreach (var (dl, gl) in map) dl.Iles.Add(gl.IleNo);
        foreach (var l in todo)
        {
            SalesTrackHandled(l);
            l.QtyShipped += l.QtyToShip;
        }
        if (g.Lines.Count == 0) { Docs.Remove(g); return null; }
        return g;
    }

    void CheckSalesApplTo(SalesDraft d, SalesDraftLine l, Item item, decimal qty)
    {
        if (l.ApplToItemEntry < 1 || l.ApplToItemEntry > Iles.Count) throw new UiFieldException("applToItemEntry", $"第 {l.LineNo} 行：没有商品分类账分录 {l.ApplToItemEntry}");
        var e = Iles[l.ApplToItemEntry - 1];
        if (e.ItemId != item.Id || e.Qty <= 0) throw new UiFieldException("applToItemEntry", $"第 {l.LineNo} 行：商品分类账分录 {e.No} 不是 {item.Name} 的入库分录");
        if (e.LocationId != d.LocationId) throw new UiFieldException("applToItemEntry", $"第 {l.LineNo} 行：商品分类账分录 {e.No} 在 {M.LocName(e.LocationId)}，单据在 {M.LocName(d.LocationId)}");
        var left = ReturnableQty(e.No);
        if (qty > left) throw new UiFieldException("applToItemEntry", $"第 {l.LineNo} 行：商品分类账分录 {e.No}（{e.DocNo}）只剩 {left:0.#####}");
    }

    /// 开票 (Invoice) of an order, or the whole invoice / credit memo: revenue, VAT and the customer ledger entry. An order's
    /// inventory lines invoice their shipments' entries (oldest first; tracked: the lots / serials whose 待开票数量 say so); an invoice's
    /// inventory lines ship and invoice at once; a credit memo's come back applied from the entry they left on.
    GlDoc PostSalesInvoiceSide(SalesDraft d, Contact bill, Dictionary<SalesDraftLine, decimal> qtys)
    {
        var ret = d.Type.Inbound();
        var direct = d.Type is SalesDocType.Invoice or SalesDocType.CreditMemo;
        var g = NewSalesDoc(d, ret ? GlKind.SalesCreditMemo : GlKind.SalesInvoice);
        g.PaymentTerms = d.PaymentTerms;
        if (!ret)
        {
            g.DueDate = d.DueDate;
            if (Terms(d.PaymentTerms) is { DiscountPct: not 0 } t) { g.PmtDiscDate = DateFormula.Calc(t.DiscountDateCalc, d.DocumentDate); g.PmtDiscPct = t.DiscountPct; }
        }
        GlDoc? applyTo = null;
        if (d.AppliesToDocNo != "")
        {
            if (!ret) throw new ArgumentException("只有销售贷项通知单和销售退货订单能核销到单据");
            applyTo = Doc(d.AppliesToDocNo) is { Posted: true, Kind: GlKind.SalesInvoice } x && x.ContactId == d.BillTo ? x
                : throw new UiFieldException("appliesToDocNo", $"核销到单据编号 {d.AppliesToDocNo} 不是这个客户的已过账销售发票");
        }
        foreach (var (l, q) in qtys)
        {
            var item = GlOps.FindItem(M, l.No);
            var u = SalesLineUom(l, item);
            var baseQ = Uom.Base(q, u.QtyPer);
            var gl = new GlLine
            {
                ItemId = item.Id, Price = PostedUnitPrice(d, l), TaxCodeId = M.VatRow(bill.VatBus, l.VatProd).Id, Dept = l.Dept, Project = l.Project,
                VariantCode = l.VariantCode, WhtProd = item.WhtProd == "" ? null : item.WhtProd
            };
            var inv = item.Type == ItemType.Inventory;
            if (inv) gl.BinCode = l.BinCode;
            if (ret && inv) { gl.UnitCost = l.UnitCostLcy; gl.ApplToIleNo = l.ApplFromItemEntry; }
            else if (inv && direct) gl.ApplToIleNo = l.ApplToItemEntry;
            if (!inv || direct)
            {
                if (inv && item.Tracking != TrackingCode.None) { g.Lines.AddRange(SalesTrackedLines(d, l, item, u, q, baseQ, gl, ret, true)); continue; }
                if (inv && ret && l.ApplFromItemEntry != 0) CheckSalesApplFrom(l, item, l.ApplFromItemEntry, baseQ);
                if (inv && !ret && l.ApplToItemEntry != 0) CheckSalesApplTo(d, l, item, baseQ);
                gl.Qty = baseQ;
                g.Lines.Add(Uom.Mark(gl, item, u, q));
                continue;
            }
            // Order (return order): the shipments' (return receipts') entries of this line not invoiced yet.
            var invoiced = InvoicedQtys();
            var opens = l.Iles.Select(n => (Ile: n, Open: Math.Abs(Iles[n - 1].Qty) - Math.Abs(invoiced.GetValueOrDefault(n)))).Where(x => x.Open > 0).ToList();
            var takes = new List<(int Ile, decimal Take)>();
            if (item.Tracking != TrackingCode.None) takes = SalesTrackedTakes(l, item, opens, baseQ);
            else
            {
                var left = q == (ret ? l.ReturnQtyReceived : l.QtyShipped) - l.QtyInvoiced ? opens.Sum(x => x.Open) : baseQ;
                foreach (var (n, open) in opens)
                {
                    if (left == 0) break;
                    var take = Math.Min(open, left);
                    takes.Add((n, take)); left -= take;
                }
                if (left != 0) throw new ArgumentException($"第 {l.LineNo} 行（{item.Name}）：找不到还没开票的{(ret ? "退货收货" : "发货")}数量 {left:0.#####}");
            }
            var uomQtys = Uom.Split(q, u.QtyPer, takes.Select(x => x.Take).ToList());
            for (var k = 0; k < takes.Count; k++)
            {
                var part = gl.Copy();
                var e = Iles[takes[k].Ile - 1];
                part.Qty = takes[k].Take; part.LotNo = e.LotNo; part.SerialNo = e.SerialNo; part.Expiry = e.Expiry;
                if (ret) part.ReturnReceiptIleNo = e.No; else part.SalesShipmentIleNo = e.No;
                g.Lines.Add(Uom.Mark(part, item, u, uomQtys[k]));
            }
        }
        // 核销到单据编号: the credit memo's customer ledger entry is applied to the invoice's in the same posting (BC: Applies-to Doc. No.).
        if (applyTo != null)
            _hook = doc =>
            {
                var me = CvOf(CvSide.Customer).FirstOrDefault(e => e.DocId == doc.Id && e.Open);
                var target = CvOf(CvSide.Customer).FirstOrDefault(e => e.DocId == applyTo.Id && e.DocNo == applyTo.No && e.Open);
                if (me != null && target != null && me.Remaining != 0) ApplySet(doc, me, [new ApplyTarget(target)], doc.Date, NextApplicationNo());
            };
        PostSalesOrThrow(g);
        foreach (var (l, q) in qtys)
        {
            l.QtyInvoiced += q;
            SalesTrackInvoiced(l, direct, q);
            if (direct) l.QtyShipped = l.Quantity;
        }
        return g;
    }

    void CheckSalesApplFrom(SalesDraftLine l, Item item, int ileNo, decimal qty)
    {
        if (ileNo < 1 || ileNo > Iles.Count) throw new UiFieldException("applFromItemEntry", $"第 {l.LineNo} 行：没有商品分类账分录 {ileNo}");
        var e = Iles[ileNo - 1];
        if (e.ItemId != item.Id || e.Qty >= 0) throw new UiFieldException("applFromItemEntry", $"第 {l.LineNo} 行：商品分类账分录 {e.No} 不是 {item.Name} 的出库（销售）分录");
        var left = SalesReturnableQty(e.No);
        if (qty > left) throw new UiFieldException("applFromItemEntry", $"第 {l.LineNo} 行：商品分类账分录 {e.No}（{e.DocNo}）只剩 {left:0.#####} 可以退回");
    }

    // ---------- posting-engine parts (called from GlBook.PostCore) ----------

    /// 销售发货 (Sales Shipment): the goods leave stock (applied to 应用到商品分录 when given); the cost is expected cost (成本金额（预期）)
    /// until the invoice and goes to COGS then. With 预期成本过账到总账 the expected cost goes to the G/L at once, as BC posts it:
    /// Dr 销售成本科目（暂估）(COGS Account (Interim), general posting setup) / Cr 存货科目（暂估）(Inventory Account (Interim)); the
    /// entry keeps both (InterimAccountId = inventory interim, AccrualAccountId = COGS interim) so invoicing reverses them.
    void SalesShipmentEntry(GlDoc d, GlLine l, Item item, Contact contact, Ile ile)
    {
        var c = M.Cogs(item, contact);
        l.CogsAccountId = c.Id; l.CogsSource = c.Source;
        ile.Qty = -l.Qty; ile.ApplyFromIle = l.ApplToIleNo;
        ile.OffsetAccountId = c.Id;
        ile.FromShipment = true;
        SalesInterim(item, contact, ile);
    }

    void SalesInterim(Item item, Contact contact, Ile ile)
    {
        if (!M.InvSetup.ExpectedCostPostingToGl) return;
        ile.InterimAccountId = M.InventoryInterim(item, ile.LocationId).Id;
        ile.AccrualAccountId = M.CogsInterim(item, contact).Id;
    }

    /// The shipment's (return receipt's) cost from the replay as expected cost (成本金额（预期）); with 预期成本过账到总账 also to the G/L:
    /// a shipment Dr 销售成本科目（暂估）/ Cr 存货科目（暂估）, a return receipt the other way round.
    void PostSalesShipmentValue(GlDoc d, Ile ile, IEnumerable<(int Acc, decimal Amount)> parts)
    {
        var item = M.ItemById(ile.ItemId)!;
        var line = d.Lines.FirstOrDefault(x => x.IleNo == ile.No);
        var back = d.Kind == GlKind.SalesReturnReceipt;
        var first = true;
        foreach (var (acc, amount) in parts)
        {
            var ve = AddValue(d, ile, d.Date, acc, ile.OffsetAccountId, amount, false);
            ve.ExpectedAmount = amount; ve.ExpectedCost = true;
            if (first) { ve.IleQty = ile.Qty; first = false; }
            if (ile.InterimAccountId == 0) continue;
            ve.ExpectedPostedToGl = amount;
            Gl(d, d.Date, new Cell(ile.InterimAccountId, "存货过账设置 · 存货科目（暂估）"), amount, $"{item.Name} {(back ? "退货收货" : "销售发货")}（预期成本）", ile.LocationId, item.Id, line);
            Gl(d, d.Date, new Cell(ile.AccrualAccountId, "一般过账设置 · 销售成本科目（暂估）"), -amount, $"{item.Name} {(back ? "已退货收货未开贷项" : "已发货未开票")}（预期成本）", ile.LocationId, item.Id, line);
        }
    }

    /// An invoice line invoicing a posted shipment's entry (a credit memo line crediting a return receipt's): revenue and VAT (the cost
    /// follows in InvoiceSalesShipment). Returns the receivable it adds (takes off).
    decimal PostShippedSalesLine(GlDoc d, GlLine l, Item item, Contact contact, VatSetup? tax, TaxCalc? calc, decimal net)
    {
        var back = l.ReturnReceiptIleNo != 0;
        if (d.Kind != (back ? GlKind.SalesCreditMemo : GlKind.SalesInvoice)) throw new ArgumentException(back ? "只有销售贷项通知单能给退货收货开票" : "只有销售发票能给销售发货开票");
        var s = M.Sales(item, contact); var c = M.Cogs(item, contact);
        l.SalesAccountId = s.Id; l.SalesSource = s.Source; l.CogsAccountId = c.Id; l.CogsSource = c.Source;
        // The line's entry is the shipment's / return receipt's (查找分录 and the value entries' 销售金额).
        l.IleNo = back ? l.ReturnReceiptIleNo : l.SalesShipmentIleNo;
        Gl(d, d.Date, s, back ? net : -net, $"{item.Name} {(back ? "冲收入" : "收入")}", 0, item.Id, l);
        var (vat, _) = PostLineVat(d, l, item, tax, calc, s.Id);
        return back ? -(net + vat) : net + vat;
    }

    /// Invoicing a shipment (crediting a return receipt): the expected cost of the quantity invoiced becomes actual (the interim
    /// entries are reversed), Cr 存货 / Dr 销售成本 (a return receipt: Dr 存货 / Cr 销售成本); the entry's 已开票数量 follows.
    void InvoiceSalesShipment(GlDoc d, GlLine l)
    {
        var back = l.ReturnReceiptIleNo != 0;
        var ile = Iles[(back ? l.ReturnReceiptIleNo : l.SalesShipmentIleNo) - 1];
        var item = M.ItemById(ile.ItemId)!;
        if (Doc(ile.DocId) is not { Kind: GlKind.SalesShipment or GlKind.SalesReturnReceipt } src || (src.Kind == GlKind.SalesReturnReceipt) != back)
            throw new ArgumentException($"商品分类账分录 {ile.No} 不是{(back ? "退货收货" : "销售发货")}的分录");
        var vs = Values.Where(v => v.IleNo == ile.No).ToList();
        var sign = Math.Sign(ile.Qty);
        var open = Math.Abs(ile.Qty) - Math.Abs(vs.Sum(v => v.InvoicedQty));
        if (l.Qty > open) throw new ArgumentException($"{ile.DocNo} 的 {item.Name}{((ile.SerialNo ?? ile.LotNo) is { } tr ? " " + tr : "")} 只剩 {open:0.#####} 没开票，不能开 {l.Qty:0.#####}");
        var first = true;
        foreach (var grp in vs.GroupBy(v => v.InvAccountId))
        {
            decimal exp = grp.Sum(v => v.ExpectedAmount), expGl = grp.Sum(v => v.ExpectedPostedToGl);
            if (exp == 0 && expGl == 0 && !first) continue;
            var rev = l.Qty == open ? exp : Money.Round(exp * l.Qty / open);
            var revGl = l.Qty == open ? expGl : Money.Round(expGl * l.Qty / open);
            var ve = AddValue(d, ile, d.Date, grp.Key, ile.OffsetAccountId, 0, false);
            ve.ExpectedAmount = -rev; ve.ExpectedPostedToGl = -revGl;
            if (first) { ve.InvoicedQty = sign * l.Qty; first = false; }
            var memo = $"{item.Name}{((ile.SerialNo ?? ile.LotNo) is { } t ? " " + t : "")} 销售成本（{ile.DocNo}）";
            if (revGl != 0)
            {
                Gl(d, d.Date, new Cell(ile.InterimAccountId, "发货时的存货科目（暂估）"), -revGl, $"{item.Name} 冲回预期成本（{ile.DocNo}）", ile.LocationId, item.Id, l);
                Gl(d, d.Date, new Cell(ile.AccrualAccountId, "发货时的销售成本科目（暂估）"), revGl, $"{item.Name} 冲回预期成本（{ile.DocNo}）", ile.LocationId, item.Id, l);
            }
            Gl(d, d.Date, new Cell(grp.Key, InvSource(item, ile, grp.Key)), rev, $"{item.Name} 存货（实际成本，{ile.DocNo}）", ile.LocationId, item.Id, l);
            Gl(d, d.Date, new Cell(ile.OffsetAccountId, l.CogsSource), -rev, memo, ile.LocationId, item.Id, l);
        }
    }

    /// A sales credit memo line without an original invoice line (BC: a credit memo from the draft): revenue and VAT back on the
    /// posting setup's accounts, the goods into stock applied from 应用自商品分录 (at the cost they left at) or, without one, at the
    /// line's unit cost. Returns the receivable it takes off (negative).
    decimal SalesReturnEntry(GlDoc d, GlLine l, Item item, Contact contact, VatSetup? tax, TaxCalc? calc, decimal net, Ile ile)
    {
        var s = M.Sales(item, contact); var c = M.Cogs(item, contact);
        l.SalesAccountId = s.Id; l.SalesSource = s.Source; l.CogsAccountId = c.Id; l.CogsSource = c.Source;
        ile.Qty = l.Qty; ile.ApplyFromIle = l.ApplToIleNo; ile.OffsetAccountId = c.Id;
        if (l.ApplToIleNo == 0 && l.UnitCost is decimal uc) ile.FixedAmount = Money.Round(l.PriceQty * uc);
        Gl(d, d.Date, s, net, $"{item.Name} 冲收入", 0, item.Id, l);
        var (vat, _) = PostLineVat(d, l, item, tax, calc, s.Id);
        return -(net + vat);
    }
}
