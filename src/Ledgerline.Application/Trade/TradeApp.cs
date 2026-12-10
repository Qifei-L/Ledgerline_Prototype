using Ledgerline.Application.Governance;
using Ledgerline.Application.Ledger;
using Ledgerline.Application.Platform;
using Ledgerline.Domain.BcConfig;
using Ledgerline.Domain.Approval;
using Ledgerline.Domain.Platform;
using Ledgerline.Domain.GeneralLedger;
using Ledgerline.Domain.Reporting;

namespace Ledgerline.Application.Trade;

/// 购销应用层：订单、价目表、预付款科目、费用单、单据更正。每个方法先经过 BookCommandExecutor
/// （权限、锁、要过账的先过审批），写操作再记审计；返回只读数据。
public sealed class TradeApp(BookCommandExecutor exec)
{
    static string D(DateTime d) => d.ToString("yyyy-MM-dd");
    static string? D(DateTime? d) => d?.ToString("yyyy-MM-dd");

    // ---------- 订单 ----------

    public IReadOnlyList<OrderView> Orders(Caller c, string? type) =>
        exec.Read(c, Permissions.TradeRead, gl =>
            gl.M.Orders.ScanAll().Where(o => type == null || o.Side == OrderText.ParseSide(type)).Select(o => TradeViews.Order(gl, o)).ToList());

    public OrderView Order(Caller c, string no) =>
        exec.Read(c, Permissions.TradeRead, gl => TradeViews.Order(gl, OrderOps.Order(gl.M, no)));

    public OrderView NewOrder(Caller c, OrderReq r) =>
        exec.Write(c, Permissions.TradeWrite, ApprovalRequirement.Exempt(L.T("Order draft")), AuditAction.TradeOrderCreated,
            gl => TradeViews.Order(gl, OrderOps.NewOrder(gl, r)), v => v.No);

    /// 订单草稿保存（页面边填边存）：no = null 新建；往来方、商品、数量可以先空着，收货 / 发货 / 开票时才查。
    public OrderView SaveOrder(Caller c, string? no, OrderDraftReq r) =>
        exec.Write(c, Permissions.TradeWrite, ApprovalRequirement.Exempt(L.T("Order draft")), AuditAction.TradeOrderSaved,
            gl => TradeViews.Order(gl, OrderOps.SaveOrder(gl, no, r)), v => v.No);

    /// 删除订单：只有还没过账任何东西的。
    public DeletedView<string> DeleteOrder(Caller c, string no) =>
        exec.Write(c, Permissions.TradeWrite, ApprovalRequirement.Exempt(L.T("Order draft")), AuditAction.TradeOrderDeleted,
            gl => new DeletedView<string>(OrderOps.DeleteOrder(gl.M, no).No), v => v.Deleted);

    /// 订单过账出的单据（按过账顺序），标出收货单 / 发货单上还有没有可撤销（没开票）的数量。
    public IReadOnlyList<OrderDocView> OrderDocs(Caller c, string no) =>
        exec.Read(c, Permissions.TradeRead, gl =>
        {
            var o = OrderOps.Order(gl.M, no);
            var fulfil = o.Lines.SelectMany(l => l.Receipts.Select(x => (x.DocNo, Open: x.Qty > x.QtyInvoiced))
                .Concat(l.Shipments.Select(x => (x.DocNo, Open: x.Qty > x.QtyInvoiced)))).ToList();
            return o.PostedDocs.Distinct().Select(n => gl.Doc(n) is { } d
                    ? new OrderDocView(d.No, Ref(d).Type, D(d.Date), d.Kind is GlKind.PurchaseReceipt or GlKind.SalesShipment,
                        fulfil.Any(f => f.DocNo == d.No && f.Open))
                    : new OrderDocView(n, "", "", false, false))
                .ToList();
        });

    /// 订单页、发票页（界面只读）：往来方、仓库、币种、税种、默认仓库、默认过账日期、默认收发货数量是不是空白。
    public TradeDocPageData TradeDocPage(Caller c) =>
        exec.Read(c, Permissions.TradeRead, gl => new TradeDocPageData(
            gl.M.Contacts.Parties().OrderBy(x => x.Name)
                .Select(x => new PartyPick(x.Id, x.Name, x.IsCustomer, x.IsVendor, x.Currency, x.PaymentTerms,
                    gl.ContactDims.Get(x.Id).Dept, gl.ContactDims.Get(x.Id).Project,
                    x.Cust.PaymentMethod, x.Cust.ShipmentMethod, x.Cust.ShippingAgent, x.Vend.PaymentMethod, x.Vend.ShipmentMethod,
                    x.GenBus, x.CustomerGroup, x.VendorGroup)).ToList(),
            gl.M.Locations.Select(l => l.Name).ToList(),
            gl.M.Currencies.Select(x => x.Code).ToList(),
            gl.M.Taxes.Where(t => !t.Blocked).OrderBy(t => t.Code).Select(t => new TaxPick(t.Code, t.Name, t.Rate, t.AmountType == TaxAmountType.FullTax)).ToList(),
            gl.M.DefaultLocationForNew != 0 ? gl.M.LocName(gl.M.DefaultLocationForNew) : null,
            LedgerApp.DefaultPostDateOf(gl),
            gl.M.SalesSetup.DefaultQtyToShip == DefaultQtyMode.Blank,
            gl.M.PurchaseSetup.DefaultQtyToReceive == DefaultQtyMode.Blank,
            gl.M.ReasonCodes.OrderBy(x => x.Code).Select(x => new CodePick(x.Code, x.Description)).ToList(),
            gl.M.PaymentTermsList.OrderBy(x => x.Code).Select(x => new CodePick(x.Code, x.Description)).ToList(),
            gl.M.PaymentMethods.OrderBy(x => x.Code).Select(x => new CodePick(x.Code, x.Description)).ToList(),
            gl.M.ShipmentMethods.OrderBy(x => x.Code).Select(x => new CodePick(x.Code, x.Description)).ToList(),
            gl.M.ShippingAgents.OrderBy(x => x.Code).Select(x => new CodePick(x.Code, x.Name)).ToList(),
            gl.M.GenBusGroups.Where(x => x.Code != "").Select(x => new CodePick(x.Code, x.Description)).ToList(),
            gl.M.CustomerGroups.Select(x => new PartyGroupPick(x.Code, x.Description, gl.M.AccLabel(x.AccountId), x.Alternatives.ToList())).ToList(),
            gl.M.VendorGroups.Select(x => new PartyGroupPick(x.Code, x.Description, gl.M.AccLabel(x.AccountId), x.Alternatives.ToList())).ToList(),
            gl.M.GeneralSetups.Where(x => x.GenBus != "").Select(x => new GenSetupPick(x.GenBus, x.GenProd,
                x.SalesAccountId == 0 ? "" : gl.M.AccLabel(x.SalesAccountId), x.PurchaseAccountId == 0 ? "" : gl.M.AccLabel(x.PurchaseAccountId))).ToList()));

    /// 采购发票附加费行要选的（界面只读）：商品附加费、可以分摊附加费的已过账采购收货单 / 采购发票（有入库数量的，新的在前）、
    /// 逐条分摊用的入库分录（同样只取采购收货 / 采购发票的入库分录）。
    public InvoiceChargePageData InvoiceChargePage(Caller c) =>
        exec.Read(c, Permissions.TradeRead, gl => new InvoiceChargePageData(
            gl.M.ItemCharges.OrderBy(x => x.No).Select(x => new ItemChargePick(x.No, x.Description)).ToList(),
            gl.Docs.Posted().Where(d => d.Kind is GlKind.PurchaseReceipt or GlKind.PurchaseInvoice && gl.Iles.AnyInboundOfDoc(d.Id))
                .OrderByDescending(d => d.Date).ThenByDescending(d => d.Id)
                .Select(d => new InboundDocPick(d.No, d.Kind.Text(), gl.M.ContactById(d.ContactId)?.Name ?? "", D(d.Date))).ToList(),
            gl.Iles.Inbound().Where(e => gl.Doc(e.DocId) is { Posted: true, Kind: GlKind.PurchaseReceipt or GlKind.PurchaseInvoice })
                .OrderByDescending(e => e.No)
                .Select(e => new InboundEntryPick(e.No, e.DocNo, gl.M.ItemById(e.ItemId)?.Name ?? "", e.Qty, D(e.Date))).ToList()));

    /// 从收货单 / 发货单带入（界面只读）：这个往来方还没开票的已过账采购收货行（purchase）/ 销售发货行（sales），
    /// 扣掉别的未过账发票草稿已经带入的数量。
    public IReadOnlyList<SourceLinePick> InvoiceSourceLines(Caller c, string side, string contact, string? draftNo) =>
        exec.Read(c, Permissions.TradeRead, gl =>
        {
            var ct = GlOps.Named(gl.M.Contacts.ScanAll(), x => x.Name, contact, L.T("Customer/vendor"));
            return InvoiceDraftOps.OpenSourceLines(gl, OrderText.ParseSide(side), ct.Id, draftNo)
                .Select(x => new SourceLinePick(x.Doc.No, x.LineNo, D(x.Doc.Date), gl.M.ItemById(x.Line.ItemId)?.Name ?? "",
                    x.Line.LotNo ?? x.Line.SerialNo, x.Open, x.Line.Price)).ToList();
        });

    /// 订单合计：整张订单当一张发票试过账（不真过账），税额、含税合计和过账的算法一样；订单还不完整时给出原因。
    public DocTotalsView OrderTotals(Caller c, string no) =>
        exec.Read(c, Permissions.TradeRead, gl =>
        {
            var o = OrderOps.Order(gl.M, no);
            return TradeViews.Totals(gl, o.Currency, o.Lines.Sum(l => Money.Round(l.Qty * l.Price)),
                () => GlOps.Post(gl, OrderOps.TotalsRequest(gl, o)));
        });

    /// 已过账发票草稿的合计（界面只读）：从过账出的那张发票的往来分录取含税合计，从它的税务分录取税额；和 InvoiceDraftTotals 同一形状。
    /// 草稿还没过账、或找不到过出的发票分录时返回 null。
    public DocTotalsView? InvoiceDraftPostedTotals(Caller c, string no) =>
        exec.Read(c, InvoiceWritePermByNo(no), gl =>
        {
            var d = InvoiceDraftOps.Draft(gl.M, no);
            if (d.PostedDocNo == "") return null;
            if (gl.Doc(d.PostedDocNo) is not { } posted) return null;
            var cv = gl.CvEntries.OfDoc(posted.Id, posted.No).FirstOrDefault(e => e.ReversalOfNo == 0);
            if (cv == null) return null;
            var vat = gl.VatEntries.OfDoc(cv.DocId, cv.DocNo).ToList();
            var dtl = gl.DtlOf(cv).Where(x => x.Type == DtlType.InitialEntry).ToList();
            decimal gross = Math.Abs(cv.Amount), grossLcy = Math.Abs(cv.AmountLcy), taxLcy = Math.Abs(vat.Sum(v => v.Amount));
            var byCategory = vat.GroupBy(v => gl.M.Tax(v.TaxId)?.Category ?? TaxCategory.Vat).OrderBy(g => g.Key)
                .Select(g => new DocTaxPartView(g.Key.Text(), Math.Abs(g.Sum(v => v.Amount)))).ToList();
            var parallel = gl.M.ParallelCurrencies.Count == 0 ? null : gl.M.ParallelCurrencies.Select(pc =>
                new Ledgerline.Application.Ledger.DocParallelTotalView(pc.Currency, pc.Decimals,
                    Math.Abs(dtl.Sum(x => x.Parallel?.GetValueOrDefault(pc.Slot) ?? 0)),
                    Math.Abs(vat.Sum(v => v.Par(VatAmountType.Amount, pc.Slot))))).ToList();
            return new DocTotalsView(d.Currency == "" ? null : d.Currency, d.Lines.Sum(l => l.Amount), gross, grossLcy, taxLcy, grossLcy - taxLcy, null,
                parallel, byCategory);
        });
    /// 发票草稿的合计（界面只读）：按过账同一算法试过账算出的不含税金额、税额、含税合计（外币另给本位币）。
    public DocTotalsView InvoiceDraftTotals(Caller c, string no) =>
        exec.Read(c, InvoiceWritePermByNo(no), gl =>
        {
            var d = InvoiceDraftOps.Draft(gl.M, no);
            return TradeViews.Totals(gl, d.Currency, d.Lines.Sum(l => l.Amount), () =>
            {
                var (doc, bill) = InvoiceDraftOps.PostRequest(gl.M, no);
                return doc != null ? GlOps.Post(gl, doc) : gl.PostBill(bill!);
            });
        });

    /// 发票草稿过账前的预览（查找分录式）：按过账同一请求试过账一遍，收集每张分类账会写的分录，全部退回，不保存。
    public PostPreviewView InvoiceDraftPreview(Caller c, string no) =>
        exec.Read(c, InvoiceWritePermByNo(no), gl =>
        {
            var d = InvoiceDraftOps.Draft(gl.M, no);
            return PostPreviewView.Of(gl, gl.DryRun($"{InvoiceDraftOps.InvoiceText(d.Side)} {no}", () =>
            {
                // 和过账同一个函数：选了递延的行，递延分录也在预览里。
                var (doc, bill) = InvoiceDraftOps.PostRequest(gl.M, no);
                return InvoiceDraftOps.PostWithDeferrals(gl, d, doc, bill);
            }));
        });

    public DocRefView Receive(Caller c, string no, OrderPostReq r) =>
        exec.Write(c, Permissions.TradeWrite, ApprovalRequirement.Check(gl => ReceiveApproval(gl, no, r)), AuditAction.TradeOrderReceived,
            gl => Ref(OrderOps.Receive(gl, no, r)), v => $"{no} → {v.No}");

    public DocRefView Ship(Caller c, string no, OrderPostReq r) =>
        exec.Write(c, Permissions.TradeWrite, ApprovalRequirement.Check(gl => ShipApproval(gl, no, r)), AuditAction.TradeOrderShipped,
            gl => Ref(OrderOps.ShipSales(gl, no, r)), v => $"{no} → {v.No}");

    public DocRefView InvoiceShipment(Caller c, string no, OrderPostReq r) =>
        exec.Write(c, Permissions.TradeWrite, ApprovalRequirement.Check(gl => InvoiceApproval(gl, no, r)), AuditAction.TradeOrderShipmentInvoiced,
            gl => Ref(OrderOps.InvoiceSales(gl, no, r)), v => $"{no} → {v.No}");

    public DocRefView Invoice(Caller c, string no, OrderPostReq r) =>
        exec.Write(c, Permissions.TradeWrite, ApprovalRequirement.Check(gl => InvoiceApproval(gl, no, r)), AuditAction.TradeOrderInvoiced,
            gl => Ref(OrderOps.Order(gl.M, no).Side == OrderSide.Sales ? OrderOps.ShipAndInvoice(gl, no, r) : OrderOps.InvoicePurchase(gl, no, r)),
            v => $"{no} → {v.No}");

    public DocRefView PrepaymentInvoice(Caller c, string no, PrepaymentInvoiceReq r) =>
        exec.Write(c, Permissions.TradeWrite, ApprovalRequirement.Check(gl => PrepaymentApproval(gl, no, r)), AuditAction.TradeOrderPrepaymentInvoiced,
            gl => Ref(gl.PostPrepaymentInvoice(no, r)), v => $"{no} → {v.No}");

    public DocRefView UndoReceipt(Caller c, string no, CancelReq? r) =>
        exec.Write(c, Permissions.TradeWrite, ApprovalRequirement.Exempt(L.T("Voucher reversal")), AuditAction.TradeReceiptUndone,
            gl => Ref(OrderOps.UndoReceipt(gl, no, r)), v => $"{no} → {v.No}");

    public DocRefView UndoReceiptLines(Caller c, string no, UndoLinesReq? r) =>
        exec.Write(c, Permissions.TradeWrite, ApprovalRequirement.Exempt(L.T("Voucher reversal")), AuditAction.TradeReceiptLinesUndone,
            gl => Ref(OrderOps.UndoReceiptLines(gl, no, r)), v => $"{no} → {v.No}");

    public DocRefView UndoShipment(Caller c, string no, UndoLinesReq? r) =>
        exec.Write(c, Permissions.TradeWrite, ApprovalRequirement.Exempt(L.T("Voucher reversal")), AuditAction.TradeShipmentUndone,
            gl => Ref(OrderOps.UndoShipment(gl, no, r)), v => $"{no} → {v.No}");

    public DocRefView PartialReturn(Caller c, string no, PartialReturnReq r) =>
        exec.Write(c, Permissions.GlPost, ApprovalRequirement.Exempt(L.T("Voucher reversal")), AuditAction.TradeDocumentPartiallyReturned,
            gl => Ref(GlOps.PartialCreditMemo(gl, no, r)), v => $"{no} → {v.No}");

    // ---------- 发票草稿（销售发票 / 采购发票：草稿 → 过账） ----------

    public IReadOnlyList<InvoiceDraftView> InvoiceDrafts(Caller c, string? side) =>
        exec.Read(c, Permissions.TradeRead, gl => gl.M.InvoiceDrafts.ScanAll()
            .Where(d => side == null || d.Side == OrderText.ParseSide(side)).Select(d => TradeViews.InvoiceDraft(gl, d)).ToList());

    public InvoiceDraftView InvoiceDraft(Caller c, string no) =>
        exec.Read(c, Permissions.TradeRead, gl => TradeViews.InvoiceDraft(gl, InvoiceDraftOps.Draft(gl.M, no)));

    /// no = null 新建；否则改这张未过账的草稿。往来方、行可以先不全，过账时才查。
    public InvoiceDraftView SaveInvoiceDraft(Caller c, string? no, InvoiceDraftReq r) =>
        exec.Write(c, InvoiceWritePerm(r.Side), ApprovalRequirement.Exempt(L.T("Invoice draft")), AuditAction.TradeInvoiceDraftSaved,
            gl => TradeViews.InvoiceDraft(gl, InvoiceDraftOps.SaveDraft(gl, no, r)), v => v.No);

    public DeletedView<string> DeleteInvoiceDraft(Caller c, string no) =>
        exec.Write(c, InvoiceWritePermByNo(no), ApprovalRequirement.Exempt(L.T("Invoice draft")), AuditAction.TradeInvoiceDraftDeleted,
            gl => new DeletedView<string>(InvoiceDraftOps.DeleteDraft(gl.M, no).No), v => v.Deleted);

    /// 过账：和直接过账发票同一条路——商品发票与 LedgerApp.Post（销售 / 采购发票）同一权限、同一审批检查（DocApproval）、
    /// 同一审计动作、GlOps.Post；科目行发票与 PostBill 同一权限、审批检查（BillApproval）、审计动作、GlBook.PostBill。
    public InvoiceDraftView PostInvoiceDraft(Caller c, string no)
    {
        var perm = InvoiceWritePermByNo(no);
        var asBill = exec.Read(c, perm, gl => InvoiceDraftOps.PostRequest(gl.M, no).Bill != null);
        return asBill
            ? exec.Write(c, perm, ApprovalRequirement.Check(gl => BillApproval(gl, InvoiceDraftOps.PostRequest(gl.M, no).Bill
                    ?? throw new ArgumentException(L.T("{0} was just changed; post again", no)))),
                AuditAction.TradeBillPosted, gl => TradeViews.InvoiceDraft(gl, InvoiceDraftOps.PostDraft(gl, no, true)), v => $"{v.No} → {v.PostedDocument}")
            : exec.Write(c, perm, ApprovalRequirement.Check(gl => LedgerApp.DocApproval(gl, InvoiceDraftOps.PostRequest(gl.M, no).Doc
                    ?? throw new ArgumentException(L.T("{0} was just changed; post again", no)))),
                AuditAction.LedgerDocumentPosted, gl => TradeViews.InvoiceDraft(gl, InvoiceDraftOps.PostDraft(gl, no, false)), v => $"{v.No} → {v.PostedDocument}");
    }

    static string InvoiceWritePerm(string side) => OrderText.ParseSide(side) == OrderSide.Sales ? Permissions.ArWrite : Permissions.ApWrite;

    static string InvoiceWritePermByNo(string no) =>
        no.StartsWith(InvoiceDraftOps.DraftPrefix(OrderSide.Sales) + "-", StringComparison.OrdinalIgnoreCase) ? Permissions.ArWrite : Permissions.ApWrite;

    // ---------- 价目表 ----------

    public IReadOnlyList<PriceView> Prices(Caller c, string? type, string? item) =>
        exec.Read(c, Permissions.TradeRead, gl => gl.M.PriceLines.ScanAll()
            .Where(p => (type == null || p.Side == OrderText.ParseSide(type)) && (item == null || p.ItemId == GlOps.FindItem(gl.M, item).Id))
            .Select(p => Price(gl, p)).ToList());

    /// 价格表页（界面只读）：价格行、往来方（按名称排）、币种、用到的商品（按系统号）。
    public PriceListPageData PriceListPage(Caller c) =>
        exec.Read(c, Permissions.TradeRead, gl => new PriceListPageData(gl.M.PriceLines.ScanAll().ToList(), gl.M.Contacts.ScanAll().OrderBy(x => x.Name).ToList(),
            gl.M.Currencies.ToList(), gl.M.Items.ScanAll().ToDictionary(i => (int)i.Id)));

    public PriceView AddPrice(Caller c, PriceLineReq r) =>
        exec.Write(c, Permissions.TradeWrite, ApprovalRequirement.Exempt(L.T("Master data maintenance")), AuditAction.TradePriceCreated,
            gl => Price(gl, OrderOps.AddPrice(gl.M, r)), v => $"#{v.Id} {v.Item}");

    public PriceView SetPrice(Caller c, int id, PriceLineReq r) =>
        exec.Write(c, Permissions.TradeWrite, ApprovalRequirement.Exempt(L.T("Master data maintenance")), AuditAction.TradePriceSaved,
            gl => Price(gl, OrderOps.SetPrice(gl.M, id, r)), v => $"#{v.Id} {v.Item}");

    public DeletedView<int> DeletePrice(Caller c, int id) =>
        exec.Write(c, Permissions.TradeWrite, ApprovalRequirement.Exempt(L.T("Master data maintenance")), AuditAction.TradePriceDeleted, gl =>
        {
            OrderOps.DeletePrice(gl.M, id);
            return new DeletedView<int>(id);
        }, v => $"#{v.Deleted}");

    // ---------- 预付款科目 ----------

    public PrepaymentSetupView PrepaymentAccounts(Caller c) => exec.Read(c, Permissions.SettingsRead, Prep);

    public PrepaymentSetupView SetPrepaymentAccounts(Caller c, PrepaymentSetupReq r) =>
        exec.Write(c, Permissions.SettingsManage, ApprovalRequirement.Exempt(L.T("Setup change")), AuditAction.TradePrepaymentAccountsChanged, gl =>
        {
            gl.SetPrepaymentAccounts(r);
            return Prep(gl);
        });

    // ---------- 费用单、取消、更正、更新单据 ----------

    public DocRefView PostBill(Caller c, BillReq r) =>
        exec.Write(c, IsCustomerSide(r.Side) ? Permissions.ArWrite : Permissions.ApWrite, ApprovalRequirement.Check(gl => BillApproval(gl, r)),
            AuditAction.TradeBillPosted, gl => Ref(gl.PostBill(r)), v => v.No);

    public DocRefView CancelBill(Caller c, string no, CancelReq? r) =>
        exec.Write(c, Permissions.GlReverse, ApprovalRequirement.Exempt(L.T("Voucher reversal")), AuditAction.TradeBillCancelled,
            gl => Ref(gl.CancelBill(no, r)), v => $"{no} → {v.No}");

    public CorrectView Correct(Caller c, string no, CancelReq? r) =>
        exec.Write(c, Permissions.GlReverse, ApprovalRequirement.Exempt(L.T("Voucher reversal")), AuditAction.TradeDocumentCorrected, gl =>
        {
            var (cm, draft) = BillOps.Correct(gl, no, r);
            return new CorrectView(Ref(cm), draft);
        }, v => $"{no} → {v.CreditMemo.No}");

    public DocRefView UpdateDocument(Caller c, string no, UpdateDocReq r) =>
        exec.Write(c, Permissions.GlPost, ApprovalRequirement.Exempt(L.T("Document metadata maintenance")), AuditAction.TradeDocumentUpdated,
            gl => Ref(gl.UpdateDocument(no, r)), v => v.No);

    // ---------- 审批金额（过账前算） ----------

    static bool IsCustomerSide(string? side) =>
        string.Equals(side, "customer", StringComparison.OrdinalIgnoreCase) || L.Norm(side) == "Customer";

    static decimal LinesAmount(TradeOrder o, List<OrderQtyReq>? given, Func<OrderLine, decimal> openQty)
    {
        if (given == null)
            return o.Lines.Sum(l => Math.Max(0m, openQty(l)) * l.Price);
        decimal total = 0m;
        foreach (var g in given)
        {
            if (g.Qty <= 0) continue;
            var l = o.Lines.FirstOrDefault(x => x.LineNo == g.LineNo);
            if (l != null) total += g.Qty * l.Price;
        }
        return total;
    }

    static string Currency(GlBook gl, TradeOrder o) => string.IsNullOrWhiteSpace(o.Currency) ? gl.M.Company.Currency : o.Currency;

    static PostingApprovalCheck ShipApproval(GlBook gl, string no, OrderPostReq r)
    {
        var o = OrderOps.Order(gl.M, no);
        return new PostingApprovalCheck(ApprovalDocType.SalesOrder, no, LinesAmount(o, r.Lines, l => l.Qty - l.QtyDelivered), Currency(gl, o));
    }

    static PostingApprovalCheck ReceiveApproval(GlBook gl, string no, OrderPostReq r)
    {
        var o = OrderOps.Order(gl.M, no);
        return new PostingApprovalCheck(ApprovalDocType.PurchaseOrder, no, LinesAmount(o, r.Lines, l => l.Qty - l.QtyDelivered), Currency(gl, o));
    }

    static PostingApprovalCheck InvoiceApproval(GlBook gl, string no, OrderPostReq r)
    {
        var o = OrderOps.Order(gl.M, no);
        var docType = o.Side == OrderSide.Sales ? ApprovalDocType.SalesInvoice : ApprovalDocType.PurchaseInvoice;
        var amount = o.Side == OrderSide.Sales
            ? LinesAmount(o, r.Lines, l => l.Qty - l.QtyInvoiced)
            : LinesAmount(o, r.Lines, l => l.QtyDelivered - l.QtyInvoiced);
        return new PostingApprovalCheck(docType, no, amount, Currency(gl, o));
    }

    static PostingApprovalCheck PrepaymentApproval(GlBook gl, string no, PrepaymentInvoiceReq r)
    {
        var o = OrderOps.Order(gl.M, no);
        var pct = r.Percent ?? o.PrepaymentPct;
        var amount = o.Lines.Sum(l => l.Qty * l.Price) * pct / 100m;
        var docType = o.Side == OrderSide.Sales ? ApprovalDocType.SalesInvoice : ApprovalDocType.PurchaseInvoice;
        return new PostingApprovalCheck(docType, r.ExternalDocNo ?? no, amount, Currency(gl, o));
    }

    static PostingApprovalCheck BillApproval(GlBook gl, BillReq r)
    {
        var side = CvText.ParseSide(r.Side);
        var docType = side == CvSide.Customer ? ApprovalDocType.SalesInvoice : ApprovalDocType.PurchaseInvoice;
        var amount = (r.Lines ?? []).Sum(l => l.Amount);
        var currency = string.IsNullOrWhiteSpace(r.CurrencyCode) ? gl.M.Company.Currency : r.CurrencyCode;
        return new PostingApprovalCheck(docType, r.ExternalDocNo ?? "", amount, currency);
    }

    // ---------- 抄数据（只在锁里调用） ----------

    internal static DocRefView Ref(GlDoc d) => new(d.No, d.Kind == GlKind.Journal && d.Origin != "" ? d.Origin : d.Kind.Text(), D(d.Date));

    static PriceView Price(GlBook gl, PriceLine p) => new(p.Id, p.Side == OrderSide.Sales ? L.T("Sales") : L.T("Purchases"), gl.M.ItemById(p.ItemId)!.Name,
        p.ContactId == 0 ? null : gl.M.ContactById(p.ContactId)?.Name, p.Currency == "" ? null : p.Currency, p.MinQty, p.UnitPrice, D(p.StartDate), D(p.EndDate));

    static PrepaymentSetupView Prep(GlBook gl) => new(
        gl.M.Prepayment.SalesPrepaymentAccountId == 0 ? null : gl.M.Code(gl.M.Prepayment.SalesPrepaymentAccountId),
        gl.M.Prepayment.PurchasePrepaymentAccountId == 0 ? null : gl.M.Code(gl.M.Prepayment.PurchasePrepaymentAccountId));
}
