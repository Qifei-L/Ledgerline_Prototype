namespace Ledgerline.Prototypes.GeneralLedger;

// 过账 (Post) of a purchase draft (PurchaseDocs.cs): the options, the checks, building the posted documents and the parts the posting
// engine calls back (PostCore).

public partial class GlBook
{
    // ---------- 过账 (Post) ----------

    /// Post a draft. option: order = receive / invoice / receiveAndInvoice; return order = ship / invoice / shipAndInvoice;
    /// invoice and credit memo post in full. A fully received (shipped) and invoiced order / return order is deleted, as are
    /// posted invoices and credit memos; a partly posted order stays, released, with its quantities to handle reset.
    public PurchResult PostDraft(PurchDraft d, string? option)
    {
        if (d.Type is PurchDocType.Quote or PurchDocType.BlanketOrder) throw new ArgumentException($"{d.Type.Text()}不能过账：先「生成订单」");
        if (d.Status == PurchStatus.PendingApproval) throw new ArgumentException($"{d.No} 正在等待审批，不能过账");
        if (d.Status == PurchStatus.Open && WorkflowEnabled(d.Type))
            throw new ArgumentException($"{d.Type.Text()} {d.No} 要先审批通过并发布才能过账：请「发送审批请求」（BC：Purchase {d.Type} {d.No} must be approved and released before you can perform this action.）");
        // Posting groups, VAT and the vendor ledger entry are the pay-to vendor's; both must not be blocked (BC).
        var vendor = PayToOf(d);
        foreach (var c in new[] { VendorOf(d), vendor }.Distinct())
            if (c.Vend.Blocked == PartyBlocked.All) throw new ArgumentException($"供应商 {c.Name} 已冻结（{c.Vend.Blocked.Text()}）");
        foreach (var l in d.Lines.Where(l => l.Quantity != 0 && l.No == "")) throw new ArgumentException($"第 {l.LineNo} 行有数量但没有编号");
        var (receive, invoice) = (d.Type, option) switch
        {
            (PurchDocType.Order, null or "" or "receiveAndInvoice") or (PurchDocType.ReturnOrder, null or "" or "shipAndInvoice") => (true, true),
            (PurchDocType.Order, "receive") or (PurchDocType.ReturnOrder, "ship") => (true, false),
            (PurchDocType.Order or PurchDocType.ReturnOrder, "invoice") => (false, true),
            (PurchDocType.Invoice or PurchDocType.CreditMemo, null or "" or "invoice") => (false, true),
            _ => throw new UiFieldException("option", $"过账选项看不懂：{option}（订单：receive / invoice / receiveAndInvoice；退货订单：ship / invoice / shipAndInvoice）")
        };
        if (!InRange(d.PostingDate))
            throw new UiFieldException("postingDate", $"过账日期 {d.PostingDate:yyyy-MM-dd} 不在允许过账期间 {AllowFrom:yyyy-MM-dd} ~ {AllowTo:yyyy-MM-dd}");
        // 计算发票折扣 in the purchases setup: the invoice discount is worked out again before posting (PurchPricing.cs).
        AutoInvDisc(d);
        // BC releases a document when posting it.
        d.Status = PurchStatus.Released;
        var posted = new List<GlDoc>();
        var ret = d.Type is PurchDocType.ReturnOrder or PurchDocType.CreditMemo;
        // Lines without entries (G/L account, service items) count as received / shipped without a posted document.
        var handled = receive && d.Lines.Any(l => (d.Type == PurchDocType.ReturnOrder ? l.ReturnQtyToShip : l.QtyToReceive) != 0);
        if (receive && PostShipOrReceive(d, vendor) is { } moved) posted.Add(moved);
        if (invoice)
        {
            var lines = d.Type is PurchDocType.Invoice or PurchDocType.CreditMemo ? d.Lines.Where(l => l.Quantity != 0).ToList() : d.Lines.Where(l => l.QtyToInvoice != 0).ToList();
            if (lines.Count > 0)
            {
                var extNo = ret ? d.VendorCrMemoNo : d.VendorInvoiceNo;
                if (extNo == "") throw new UiFieldException(ret ? "vendorCrMemoNo" : "vendorInvoiceNo", ret ? "请填写供应商贷项通知单编号（BC：外部单据号必填）" : "请填写供应商发票编号（BC：外部单据号必填）");
                CheckExtDocNo(ret ? GlKind.PurchaseCreditMemo : GlKind.PurchaseInvoice, vendor, extNo, ret ? "vendorCrMemoNo" : "vendorInvoiceNo");
                var inv = PostInvoiceSide(d, vendor, lines);
                posted.Add(inv);
                // BC: the approval entries are copied to posted approval entries of the posted invoice / credit memo.
                PostApprovalEntries(d, inv.Kind == GlKind.PurchaseCreditMemo ? "已过账采购贷项通知单" : "已过账采购发票", inv.No);
            }
        }
        if (posted.Count == 0 && !handled) throw new ArgumentException($"没有要过账的内容（BC：There is nothing to post）：检查行上的{(d.Type == PurchDocType.ReturnOrder ? "待退货发货数量" : "待收货数量")}/待开票数量");

        // Fully handled: delete (an invoice / credit memo always; an order / return order once everything is received and invoiced).
        var done = d.Type is PurchDocType.Invoice or PurchDocType.CreditMemo
            || d.Lines.All(l => l.QtyInvoiced == l.Quantity && (d.Type == PurchDocType.ReturnOrder ? l.ReturnQtyShipped : l.QtyReceived) == l.Quantity);
        if (done) { PurchDrafts.Remove(d); DeleteApprovalEntries(d); }
        else foreach (var l in d.Lines) InitQtys(d, l);
        var last = posted.LastOrDefault();
        var msg = (posted.Count == 0 ? "已记为已收货（这些行没有分录）" : $"已过账：{string.Join("、", posted.Select(p => $"{p.Kind.Text()} {p.No}"))}") + (done && d.Type is PurchDocType.Order or PurchDocType.ReturnOrder ? $"；{d.Type.Text()} {d.No} 已全部收发并开票，已删除" : "");
        var page = last?.Kind switch
        {
            GlKind.PurchaseReceipt => "ap.posted-receipt", GlKind.PurchaseInvoice => "ap.posted-invoice",
            GlKind.PurchaseCreditMemo => "ap.posted-credit-memo", _ => "ap.posted-return-shipment"
        };
        return new(msg, done && last != null ? OpenPage(page, last.No) : Open(d.Type, d.No));
    }

    GlDoc NewDocFrom(PurchDraft d, GlKind kind)
    {
        var g = NewDoc(kind, d.PostingDate);
        // The pay-to vendor is the document's contact (ledger entry, posting groups); the buy-from vendor is kept beside it.
        g.ContactId = d.PayTo; g.BuyFromId = d.PayTo != d.VendorId ? d.VendorId : null;
        g.LocationId = d.LocationId; g.Currency = d.Currency; g.Dept = d.Dept; g.Project = d.Project;
        g.YourReference = d.YourReference is { Length: > 0 } yr ? yr : null;
        g.PostingDescription = d.PostingDescription is { Length: > 0 } pd ? pd : null;
        g.OrderNo = d.Type is PurchDocType.Order or PurchDocType.ReturnOrder ? d.No : "";
        return g;
    }

    void PostOrThrow(GlDoc g)
    {
        if (Post(g) is { } err) { Docs.Remove(g); throw new ArgumentException(err); }
    }

    Item DraftItem(PurchDraftLine l)
    {
        // Tracked items take their lots / serials from the line's 商品追踪行 (Item Tracking Lines, PurchTracking.cs).
        return GlOps.FindItem(M, l.No);
    }

    /// The receipt (order) or return shipment (return order) part: one posted document for the inventory lines; other lines
    /// only count as received / shipped (they have no entries until invoiced, as in BC).
    GlDoc? PostShipOrReceive(PurchDraft d, Contact vendor)
    {
        var ret = d.Type == PurchDocType.ReturnOrder;
        var todo = d.Lines.Where(l => (ret ? l.ReturnQtyToShip : l.QtyToReceive) != 0).ToList();
        if (todo.Count == 0) return null;
        var g = NewDocFrom(d, ret ? GlKind.ReturnShipment : GlKind.PurchaseReceipt);
        g.ExtDocNo = ret ? d.VendorAuthorizationNo : d.VendorShipmentNo;
        var map = new List<(PurchDraftLine Draft, GlLine Line)>();
        foreach (var l in todo)
        {
            var q = ret ? l.ReturnQtyToShip : l.QtyToReceive;
            if (l.Type != PurchLineType.Item) continue;
            var item = DraftItem(l);
            if (item.Type != ItemType.Inventory) continue;
            // The item ledger counts base units: 数量（基本）= the quantity × 每单位数量; the cost stays per the line's unit.
            var u = LineUom(l, item);
            var baseQ = Uom.Base(q, u.QtyPer);
            var proto = new GlLine { ItemId = item.Id, Qty = baseQ, Price = NetCost(l), Dept = l.Dept, Project = l.Project, ApplToIleNo = ret ? l.ApplToItemEntry : 0, BinCode = l.BinCode, LocationId = LineLoc(d, l), SrcLine = l.LineNo };
            // 变体, 商品参考 and the invoice discount's share of the expected cost (PurchPricing.cs; BC: Unit Cost is net of both discounts).
            proto.VariantCode = l.VariantCode; proto.ItemRefNo = l.ItemRefNo;
            var recDisc = l.InvDiscAmount != 0 && l.Quantity != 0 ? Money.Round(l.InvDiscAmount * q / l.Quantity, DecimalsOf(d.Currency)) : 0;
            if (recDisc != 0) proto.InvDiscAmount = recDisc;
            // A tracked item: one line (item ledger entry) per lot / serial of the tracking lines' 待处理数量 (PurchTracking.cs).
            if (item.Tracking != TrackingCode.None)
            {
                var first = g.Lines.Count;
                foreach (var part in TrackedLines(d, l, item, u, q, baseQ, proto, !ret, false)) { g.Lines.Add(part); map.Add((l, part)); }
                SplitInvDisc(g.Lines, first, recDisc, DecimalsOf(d.Currency));
                continue;
            }
            if (ret && l.ApplToItemEntry != 0) CheckApplTo(l, item, baseQ);
            var gl = Uom.Mark(proto, item, u, q);
            g.Lines.Add(gl);
            map.Add((l, gl));
        }
        if (g.Lines.Count > 0) PostOrThrow(g);
        foreach (var (dl, gl) in map) dl.Iles.Add(gl.IleNo);
        // Reservations against these order lines move onto the receipt's item ledger entries (Reservations.cs).
        if (!ret) foreach (var (dl, gl) in map) MoveReservationsToReceipt(d.No, dl.LineNo, Iles[gl.IleNo - 1]);
        foreach (var l in todo)
        {
            TrackHandled(l);
            if (ret) { l.ReturnQtyShipped += l.ReturnQtyToShip; continue; }
            l.QtyReceived += l.QtyToReceive;
            if (l.BlanketOrderNo != "" && PurchDrafts.FirstOrDefault(b => b.No == l.BlanketOrderNo)?.Lines.FirstOrDefault(b => b.LineNo == l.BlanketOrderLineNo) is { } bl)
                bl.QtyReceived += l.QtyToReceive;
        }
        if (g.Lines.Count == 0) { Docs.Remove(g); return null; }
        return g;
    }

    /// The line's unit as the item has it now (blank = base). A unit the item no longer has is refused on the line.
    static ItemUom LineUom(PurchDraftLine l, Item item)
    {
        var u = item.UomOf(l.Uom, "unitOfMeasureCode");
        if (u.QtyPer != l.QtyPerUom) throw new UiFieldException("unitOfMeasureCode", $"第 {l.LineNo} 行：商品 {item.Name} 的计量单位 {u.Code} 每单位数量已改成 {u.QtyPer:0.#####}，行上是 {l.QtyPerUom:0.#####}：请重新选单位代码");
        return u;
    }

    /// qty in base units.
    void CheckApplTo(PurchDraftLine l, Item item, decimal qty)
    {
        if (l.ApplToItemEntry < 1 || l.ApplToItemEntry > Iles.Count) throw new UiFieldException("applToItemEntry", $"第 {l.LineNo} 行：没有商品分类账分录 {l.ApplToItemEntry}");
        var e = Iles[l.ApplToItemEntry - 1];
        if (e.ItemId != item.Id || e.Qty <= 0) throw new UiFieldException("applToItemEntry", $"第 {l.LineNo} 行：商品分类账分录 {e.No} 不是 {item.Name} 的入库分录");
        var left = ReturnableQty(e.No);
        if (qty > left) throw new UiFieldException("applToItemEntry", $"第 {l.LineNo} 行：商品分类账分录 {e.No}（{e.DocNo}）只剩 {left:0.#####} 可以退");
    }

    /// The invoice (order, invoice) or credit memo (credit memo, return order) part.
    GlDoc PostInvoiceSide(PurchDraft d, Contact vendor, List<PurchDraftLine> lines)
    {
        var ret = d.Type is PurchDocType.ReturnOrder or PurchDocType.CreditMemo;
        var direct = d.Type is PurchDocType.Invoice or PurchDocType.CreditMemo;
        var g = NewDocFrom(d, ret ? GlKind.PurchaseCreditMemo : GlKind.PurchaseInvoice);
        g.ExtDocNo = ret ? d.VendorCrMemoNo : d.VendorInvoiceNo;
        g.PaymentTerms = d.PaymentTerms;
        if (!ret)
        {
            g.DueDate = d.DueDate;
            if (Terms(d.PaymentTerms) is { DiscountPct: not 0 } t) { g.PmtDiscDate = DateFormula.Calc(t.DiscountDateCalc, d.DocumentDate); g.PmtDiscPct = t.DiscountPct; }
        }
        if (d.AppliesToDocNo != "")
        {
            if (!ret) throw new ArgumentException("只有贷项通知单和退货订单能核销到单据");
            var inv = Doc(d.AppliesToDocNo) is { Posted: true, Kind: GlKind.PurchaseInvoice } x && x.ContactId == d.PayTo ? x
                : throw new UiFieldException("appliesToDocNo", $"核销到单据编号 {d.AppliesToDocNo} 不是这个供应商的已过账采购发票");
            g.AppliesToDocId = inv.Id;
        }
        var invoiced = InvoicedQtys();
        var tax = (PurchDraftLine l) => M.VatRow(vendor.VatBus, l.VatProd).Id;
        var charges = new List<(PurchDraftLine Draft, GlLine Line)>();
        var discs = new Dictionary<PurchDraftLine, decimal>();
        foreach (var l in lines)
        {
            var linesBefore = g.Lines.Count;
            var q = direct ? l.Quantity : l.QtyToInvoice;
            if (!direct)
            {
                var handled = ret ? l.ReturnQtyShipped : l.QtyReceived;
                if (q > handled - l.QtyInvoiced)
                    throw new UiFieldException("qtyToInvoice", $"第 {l.LineNo} 行（{l.Description}）：待开票数量 {q:0.#####} 大于已{(ret ? "退货发货" : "收货")}未开票数量 {handled - l.QtyInvoiced:0.#####}");
            }
            var gl = new GlLine { Qty = q, Price = NetCost(l), Dept = l.Dept, Project = l.Project, DirectUnitCost = l.LineDiscountPct == 0 ? null : l.DirectUnitCost, VatBase = l.VatBaseAmount, SrcLine = l.LineNo };
            // 发票折扣 (PurchPricing.cs): this posting's share of the line's invoice discount; 变体 and 商品参考 of an item line.
            var invDisc = InvDiscToPost(l, q, DecimalsOf(d.Currency));
            if (invDisc != 0) { gl.InvDiscAmount = invDisc; discs[l] = invDisc; }
            if (l.Type == PurchLineType.Item) { gl.VariantCode = l.VariantCode; gl.ItemRefNo = l.ItemRefNo; gl.LocationId = LineLoc(d, l); }
            switch (l.Type)
            {
                case PurchLineType.GlAccount:
                    gl.AccountId = GlOps.Acc(M, l.No);
                    gl.TaxCodeId = tax(l);
                    g.Lines.Add(gl);
                    break;
                case PurchLineType.ChargeItem:
                    if (ret) throw new ArgumentException($"第 {l.LineNo} 行：本原型的贷项通知单 / 退货订单不过账附加费行");
                    gl.ChargeNo = M.Charge(l.No).No;
                    gl.TaxCodeId = tax(l);
                    g.Lines.Add(gl);
                    charges.Add((l, gl));
                    break;
                default:
                    var item = DraftItem(l);
                    gl.ItemId = item.Id; gl.TaxCodeId = tax(l); gl.WhtProd = item.WhtProd == "" ? null : item.WhtProd;
                    var u = LineUom(l, item);
                    var baseQ = Uom.Base(q, u.QtyPer);
                    // A line from 获取收货行 / 获取退货发货行 (Get Receipt / Return Shipment Lines, PurchTracking.cs): invoices that posted line.
                    if (l.ReceiptNo != null || l.ReturnShipmentNo != null) { g.Lines.Add(LinkedLine(d, l, item, q, gl, invoiced)); break; }
                    if (direct && item.Type == ItemType.Inventory && item.Tracking != TrackingCode.None)
                    {
                        // Tracked: one line per lot / serial of the 商品追踪行 (all of them: an invoice / credit memo posts in full).
                        gl.BinCode = l.BinCode; gl.ApplToIleNo = ret ? l.ApplToItemEntry : 0;
                        g.Lines.AddRange(TrackedLines(d, l, item, u, q, baseQ, gl, !ret, true));
                        break;
                    }
                    if (item.Type != ItemType.Inventory || direct)
                    {
                        if (ret && item.Type == ItemType.Inventory && l.ApplToItemEntry != 0) { CheckApplTo(l, item, baseQ); gl.ApplToIleNo = l.ApplToItemEntry; }
                        if (item.Type == ItemType.Inventory) gl.BinCode = l.BinCode;
                        gl.Qty = baseQ;
                        g.Lines.Add(Uom.Mark(gl, item, u, q));
                        break;
                    }
                    // Order / return order: invoice what the receipts / return shipments of this line moved, oldest first, in base units
                    // (invoicing all that is left takes exactly what the entries still have open, whatever the rounding of the parts).
                    var opens = new List<(int Ile, decimal Open)>();
                    foreach (var ileNo in l.Iles)
                    {
                        var e = Iles[ileNo - 1];
                        var open = Math.Abs(e.Qty) - Math.Abs(invoiced.GetValueOrDefault(ileNo));
                        if (open > 0) opens.Add((ileNo, open));
                    }
                    // Tracked: the entries of the lots / serials the 商品追踪行 say to invoice (待开票数量（基本）).
                    var takes = item.Tracking != TrackingCode.None ? TrackedTakes(l, item, opens, baseQ) : new List<(int Ile, decimal Take)>();
                    if (item.Tracking == TrackingCode.None)
                    {
                        var handledNotInvoiced = (ret ? l.ReturnQtyShipped : l.QtyReceived) - l.QtyInvoiced;
                        var left = q == handledNotInvoiced ? opens.Sum(x => x.Open) : baseQ;
                        foreach (var (ileNo, open) in opens)
                        {
                            if (left == 0) break;
                            var take = Math.Min(open, left);
                            takes.Add((ileNo, take));
                            left -= take;
                        }
                        if (left != 0) throw new ArgumentException($"第 {l.LineNo} 行（{item.Name}）：找不到还没开票的{(ret ? "退货发货" : "收货")}数量 {left:0.#####}");
                    }
                    var uomQtys = Uom.Split(q, u.QtyPer, takes.Select(x => x.Take).ToList());
                    var discLeft = gl.InvDiscAmount ?? 0;
                    for (var k = 0; k < takes.Count; k++)
                    {
                        var (ileNo, take) = takes[k];
                        var part = gl.Copy();
                        part.Qty = take;
                        Uom.Mark(part, item, u, uomQtys[k]);
                        if (gl.InvDiscAmount is decimal disc)
                        {
                            // Each receipt part its share of the invoice discount, the last the rest.
                            part.InvDiscAmount = k == takes.Count - 1 ? discLeft : Money.Round(disc * uomQtys[k] / q, DecimalsOf(d.Currency));
                            discLeft -= part.InvDiscAmount.Value;
                        }
                        if (ret) part.ShipmentIleNo = ileNo; else part.ReceiptIleNo = ileNo;
                        g.Lines.Add(part);
                        invoiced[ileNo] = invoiced.GetValueOrDefault(ileNo) + (ret ? -take : take);
                    }
                    break;
            }
            // A line posted as several (lots / serials, receipts): each its share of the invoice discount (PurchPricing.cs).
            if (discs.TryGetValue(l, out var lineDisc)) SplitInvDisc(g.Lines, linesBefore, lineDisc, DecimalsOf(d.Currency));
        }
        // Item charges: assigned to the given receipts / invoices / entries, else to this document's own item lines.
        foreach (var (l, gl) in charges)
        {
            var method = l.AssignMethod == "" ? "equally" : l.AssignMethod;
            if (l.AssignTo != "")
            {
                var made = InventoryCostOps.ChargeLine(this, g, l.No, gl.Qty, gl.Price, l.VatProd,
                    l.AssignMethod == "" ? null : l.AssignMethod, l.AssignTo.Split(',', '，', ' ').Where(s => s != "").ToList());
                gl.Assign = made.Assign; gl.AssignMethod = made.AssignMethod;
                continue;
            }
            List<Ile> targets;
            if (direct)
                // Not posted yet: a stand-in entry per inventory line of this invoice (-n = line n), weighed by its amount / quantity.
                targets = g.Lines.Select((x, i) => (x, i)).Where(t => t.x.ItemId != 0 && M.ItemById(t.x.ItemId)!.Type == ItemType.Inventory)
                    .Select(t => t.x.ReceiptIleNo != 0 ? Iles[t.x.ReceiptIleNo - 1]   // a line from 获取收货行: the receipt's entry
                        : new Ile { No = -(t.i + 1), ItemId = t.x.ItemId, Qty = t.x.Qty, FixedAmount = Money.Round(t.x.PriceQty * t.x.Price) }).ToList();
            else
                targets = d.Lines.Where(x => x.Type == PurchLineType.Item).SelectMany(x => x.Iles).Distinct().Select(n => Iles[n - 1]).ToList();
            if (targets.Count == 0) throw new UiFieldException("assignTo", $"第 {l.LineNo} 行（附加费 {l.No}）：本单据没有可分配的库存商品{(direct ? "行" : "收货")}，请在「分配到」填收货单号");
            gl.Assign = InventoryCostOps.Suggest(this, targets, gl.Qty, method);
            gl.AssignMethod = method;
        }
        // 预付款扣除 (BC: the final invoice deducts the prepayment): per order line, what is invoiced and not deducted yet, in
        // proportion to the quantity invoiced now (all of it with the last quantity); as negative lines on the 采购预付款科目 with
        // the line's VAT, so the prepayment account, the VAT and the vendor's entry come down by what was prepaid.
        // A foreign-currency order: the deduction is at the LCY the prepayment invoices posted (Prepmt. Amount Inv. (LCY), in proportion),
        // not at this invoice's rate, so the prepayment account ends at 0 LCY; the difference stays in the vendor entry's LCY (BC).
        var deducts = new List<(PurchDraftLine L, decimal Amount, decimal? Lcy)>();
        if (d.Type == PurchDocType.Order)
        {
            foreach (var l in lines.Where(l => l.PrepmtAmtInv != l.PrepmtAmtDeducted))
            {
                var open = l.PrepmtAmtInv - l.PrepmtAmtDeducted;
                var left = l.Quantity - l.QtyInvoiced;
                var amt = l.QtyToInvoice == left ? open : Money.Round(open * l.QtyToInvoice / left, DecimalsOf(d.Currency));
                decimal? lcy = d.Currency == "" || l.PrepmtAmtInvLcy is not { } inv ? null : amt == open ? inv : Money.Round(inv * amt / open);
                if (amt != 0) deducts.Add((l, amt, lcy));
            }
            var compress = d.CompressPrepayment;
            foreach (var grp in deducts.Select(x => (x.L, x.Amount, x.Lcy, Key: PrepmtAccount(x.L, vendor))).GroupBy(x => compress ? (x.Key.Acc, x.Key.Tax, 0) : (x.Key.Acc, x.Key.Tax, x.L.LineNo)))
                g.Lines.Add(new GlLine
                {
                    AccountId = grp.Key.Acc, TaxCodeId = grp.Key.Tax, Qty = 1, Price = -grp.Sum(x => x.Amount), Memo = "预付款扣除", PrepmtDeduction = true,
                    LcyAmount = grp.All(x => x.Lcy != null) ? -grp.Sum(x => x.Lcy!.Value) : null
                });
        }
        PostOrThrow(g);
        // 核销分录 (Apply Entries): vendor ledger entries marked with this document's 核销 ID are applied to it (PurchTracking.cs).
        ApplyMarkedEntries(d, g);
        foreach (var (l, amt, lcy) in deducts)
        {
            l.PrepmtAmtDeducted += amt;
            if (l.PrepmtAmtInvLcy != null) l.PrepmtAmtInvLcy -= lcy ?? l.PrepmtAmtInvLcy;
        }
        foreach (var (l, disc) in discs) l.InvDiscInvoiced += disc;
        foreach (var l in lines)
        {
            var q = direct ? l.Quantity : l.QtyToInvoice;
            l.QtyInvoiced += q;
            TrackInvoiced(l, direct);
            if (l.ReceiptNo != null || l.ReturnShipmentNo != null) UpdateLinkedOrder(l, q);
            if (direct) { if (ret) l.ReturnQtyShipped = l.Quantity; else l.QtyReceived = l.Quantity; }
            if (l.BlanketOrderNo != "" && PurchDrafts.FirstOrDefault(b => b.No == l.BlanketOrderNo)?.Lines.FirstOrDefault(b => b.LineNo == l.BlanketOrderLineNo) is { } bl)
                bl.QtyInvoiced += q;
        }
        return g;
    }

    // ---------- posting-engine parts (called from PostCore) ----------

    /// A G/L account line on a purchase document stands in as a service item without posting groups (VAT from the line's group).
    Item AccountItem(GlLine l) => new() { Id = 0, No = M.Code(l.AccountId) ?? "", Name = M.AccLabel(l.AccountId), Type = ItemType.Service };

    /// 总账科目 line: Dr (invoice) / Cr (credit memo) the account, net plus any non-deductible VAT; VAT per the line's VAT setup.
    void PostAccountLine(GlDoc d, GlLine l, Item pseudo, VatSetup? tax, TaxCalc? calc, decimal net, ref decimal gross)
    {
        if (d.Kind is not (GlKind.PurchaseInvoice or GlKind.PurchaseCreditMemo)) throw new ArgumentException("本原型只在采购发票和采购贷项上过账总账科目行");
        var sign = d.Kind == GlKind.PurchaseInvoice ? 1 : -1;
        var full = calc?.FullVat == true;
        var (vat, nd) = PostLineVat(d, l, pseudo, tax, calc, full ? 0 : l.AccountId);
        if (!full) Gl(d, d.Date, new Cell(l.AccountId, "单据行上的总账科目"), sign * (net + nd), $"{pseudo.Name}{(sign < 0 ? "（冲回）" : "")}", 0, 0, l);
        gross -= sign * (net + vat);
    }

    /// 退货发货 (Return Shipment): the goods go out applied to the entry they came in on (应用到商品分录), so they leave at its cost;
    /// the value is expected cost until the credit memo, like a receipt's.
    void ReturnShipmentEntry(GlDoc d, GlLine l, Item item, Contact contact, Ile ile)
    {
        var src = l.ApplToIleNo != 0 ? Iles[l.ApplToIleNo - 1] : null;
        ile.Qty = -l.Qty; ile.ApplyFromIle = src?.No ?? 0;
        if (src != null) ile.InvAccountId = src.InvAccountId;
        ile.OffsetAccountId = M.Cogs(item, contact).Id;
        ile.FromShipment = true;
        if (M.InvSetup.ExpectedCostPostingToGl)
        {
            ile.InterimAccountId = M.InventoryInterim(item, ile.LocationId).Id;
            ile.AccrualAccountId = M.InvtAccrualInterim(item, contact).Id;
        }
    }

    /// The return shipment's cost (from the replay) as expected cost; with 预期成本过账到总账: Dr 存货应计科目（暂估）/ Cr 存货科目（暂估）.
    void PostReturnShipmentValue(GlDoc d, Ile ile, IEnumerable<(int Acc, decimal Amount)> parts)
    {
        var item = M.ItemById(ile.ItemId)!;
        var line = d.Lines.FirstOrDefault(x => x.IleNo == ile.No);
        var first = true;
        foreach (var (acc, amount) in parts)
        {
            var ve = AddValue(d, ile, d.Date, acc, ile.AccrualAccountId, amount, false);
            ve.ExpectedAmount = amount; ve.ExpectedCost = true;
            if (first) { ve.IleQty = ile.Qty; first = false; }
            if (ile.InterimAccountId == 0) continue;
            ve.ExpectedPostedToGl = amount;
            Gl(d, d.Date, new Cell(ile.InterimAccountId, "存货过账设置 · 存货科目（暂估）"), amount, $"{item.Name} 退货发货（预期成本）", ile.LocationId, item.Id, line);
            Gl(d, d.Date, new Cell(ile.AccrualAccountId, "一般过账设置 · 存货应计科目（暂估）"), -amount, $"{item.Name} 退货未开贷项（预期成本）", ile.LocationId, item.Id, line);
        }
    }

    /// Crediting a return shipment: the expected cost of the quantity credited becomes actual (the interim accounts are reversed
    /// and the inventory account is credited); the price / cost difference goes to COGS with the credit memo's 退货成本差额.
    void InvoiceReturnShipment(GlDoc d, GlLine l)
    {
        var ile = Iles[l.ShipmentIleNo - 1];
        var item = M.ItemById(ile.ItemId)!;
        var vs = Values.Where(v => v.IleNo == ile.No).ToList();
        var open = -ile.Qty + vs.Sum(v => v.InvoicedQty);
        if (l.Qty > open) throw new ArgumentException($"{ile.DocNo} 的 {item.Name} 只剩 {open:0.###} 没开贷项，不能开 {l.Qty:0.###}");
        decimal expOpen = vs.Sum(v => v.ExpectedAmount), glOpen = vs.Sum(v => v.ExpectedPostedToGl);
        var rev = l.Qty == open ? expOpen : Money.Round(expOpen * l.Qty / open);
        var revGl = l.Qty == open ? glOpen : Money.Round(glOpen * l.Qty / open);
        var acc = vs.FirstOrDefault()?.InvAccountId ?? ile.InvAccountId;
        var dca = DeferredDca(d, item);
        var ve = AddValue(d, ile, d.Date, acc, dca?.Id ?? 0, 0, false);
        ve.ExpectedAmount = -rev; ve.ExpectedPostedToGl = -revGl; ve.InvoicedQty = -l.Qty;
        if (revGl != 0)
        {
            Gl(d, d.Date, new Cell(ile.AccrualAccountId, "退货发货时的存货应计科目（暂估）"), revGl, $"{item.Name} 冲回预期成本（{ile.DocNo}）", ile.LocationId, item.Id, l);
            Gl(d, d.Date, new Cell(ile.InterimAccountId, "退货发货时的存货科目（暂估）"), -revGl, $"{item.Name} 冲回预期成本（{ile.DocNo}）", ile.LocationId, item.Id, l);
        }
        Gl(d, d.Date, new Cell(acc, InvSource(item, ile, acc)), rev, $"{item.Name} 存货（实际成本，{ile.DocNo}）", ile.LocationId, item.Id, l);
        if (dca != null) DeferredPurchase(d, item, dca, rev, ile.LocationId, l);
    }
}
