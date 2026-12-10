using Ledgerline.Application.Governance;
using Ledgerline.Application.Ledger;
using Ledgerline.Application.Platform;
using Ledgerline.Domain.BcConfig;
using Ledgerline.Domain.Approval;
using Ledgerline.Domain.Platform;
using Ledgerline.Domain.GeneralLedger;
using Ledgerline.Domain.Reporting;

namespace Ledgerline.Application.Trade;

/// The trade application layer: orders, price lists, prepayment accounts, expense documents, document correction. Every method first goes through BookCommandExecutor
/// (permissions, lock, and for those to be posted, approval first), writes are then audited; it returns read-only data.
public sealed class TradeApp(BookCommandExecutor exec)
{
    static string D(DateTime d) => d.ToString("yyyy-MM-dd");
    static string? D(DateTime? d) => d?.ToString("yyyy-MM-dd");

    // ---------- Orders ----------

    public IReadOnlyList<OrderView> Orders(Caller c, string? type) =>
        exec.Read(c, Permissions.TradeRead, gl =>
            gl.M.Orders.ScanAll().Where(o => type == null || o.Side == OrderText.ParseSide(type)).Select(o => TradeViews.Order(gl, o)).ToList());

    public OrderView Order(Caller c, string no) =>
        exec.Read(c, Permissions.TradeRead, gl => TradeViews.Order(gl, OrderOps.Order(gl.M, no)));

    public OrderView NewOrder(Caller c, OrderReq r) =>
        exec.Write(c, Permissions.TradeWrite, ApprovalRequirement.Exempt(L.T("Order draft")), AuditAction.TradeOrderCreated,
            gl => TradeViews.Order(gl, OrderOps.NewOrder(gl, r)), v => v.No);

    /// Save an order draft (the page saves as you fill in): no = null creates a new one; party, item and quantity may stay empty and are checked only on receive / ship / invoice.
    public OrderView SaveOrder(Caller c, string? no, OrderDraftReq r) =>
        exec.Write(c, Permissions.TradeWrite, ApprovalRequirement.Exempt(L.T("Order draft")), AuditAction.TradeOrderSaved,
            gl => TradeViews.Order(gl, OrderOps.SaveOrder(gl, no, r)), v => v.No);

    /// Delete an order: only one for which nothing has been posted yet.
    public DeletedView<string> DeleteOrder(Caller c, string no) =>
        exec.Write(c, Permissions.TradeWrite, ApprovalRequirement.Exempt(L.T("Order draft")), AuditAction.TradeOrderDeleted,
            gl => new DeletedView<string>(OrderOps.DeleteOrder(gl.M, no).No), v => v.Deleted);

    /// The documents posted from an order (in posting order), marking whether a receipt / shipment still has a quantity that can be undone (not invoiced).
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

    /// The order page and invoice page (read-only for the UI): parties, warehouses, currencies, tax codes, default warehouse, default posting date, whether the default ship / receive quantity is blank.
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

    /// What the additional fee lines of a purchase invoice need to pick from (read-only for the UI): item charges, posted purchase receipts / purchase invoices that additional fees can be allocated to (those with an inbound quantity, newest first),
    /// and the receipt entries for entry-by-entry allocation (also only the inbound entries of purchase receipts / purchase invoices).
    public InvoiceChargePageData InvoiceChargePage(Caller c) =>
        exec.Read(c, Permissions.TradeRead, gl => new InvoiceChargePageData(
            gl.M.ItemCharges.OrderBy(x => x.No).Select(x => new ItemChargePick(x.No, x.Description)).ToList(),
            gl.Docs.Posted().Where(d => d.Kind is GlKind.PurchaseReceipt or GlKind.PurchaseInvoice && gl.Iles.AnyInboundOfDoc(d.Id))
                .OrderByDescending(d => d.Date).ThenByDescending(d => d.Id)
                .Select(d => new InboundDocPick(d.No, d.Kind.Text(), gl.M.ContactById(d.ContactId)?.Name ?? "", D(d.Date))).ToList(),
            gl.Iles.Inbound().Where(e => gl.Doc(e.DocId) is { Posted: true, Kind: GlKind.PurchaseReceipt or GlKind.PurchaseInvoice })
                .OrderByDescending(e => e.No)
                .Select(e => new InboundEntryPick(e.No, e.DocNo, gl.M.ItemById(e.ItemId)?.Name ?? "", e.Qty, D(e.Date))).ToList()));

    /// Bring in from receipts / shipments (read-only for the UI): the posted purchase receipt lines (purchase) / sales shipment lines (sales) of this party that are not yet invoiced,
    /// less the quantity that other unposted invoice drafts have already brought in.
    public IReadOnlyList<SourceLinePick> InvoiceSourceLines(Caller c, string side, string contact, string? draftNo) =>
        exec.Read(c, Permissions.TradeRead, gl =>
        {
            var ct = GlOps.Named(gl.M.Contacts.ScanAll(), x => x.Name, contact, L.T("Customer/vendor"));
            return InvoiceDraftOps.OpenSourceLines(gl, OrderText.ParseSide(side), ct.Id, draftNo)
                .Select(x => new SourceLinePick(x.Doc.No, x.LineNo, D(x.Doc.Date), gl.M.ItemById(x.Line.ItemId)?.Name ?? "",
                    x.Line.LotNo ?? x.Line.SerialNo, x.Open, x.Line.Price)).ToList();
        });

    /// Order totals: the whole order is trial-posted as one invoice (not really posted), with the tax amount and total including tax computed by the same algorithm as posting; when the order is not complete the reason is given.
    public DocTotalsView OrderTotals(Caller c, string no) =>
        exec.Read(c, Permissions.TradeRead, gl =>
        {
            var o = OrderOps.Order(gl.M, no);
            return TradeViews.Totals(gl, o.Currency, o.Lines.Sum(l => Money.Round(l.Qty * l.Price)),
                () => GlOps.Post(gl, OrderOps.TotalsRequest(gl, o)));
        });

    /// The totals of a posted invoice draft (read-only for the UI): the total including tax is taken from the party entry of the invoice that was posted and the tax amount from its tax entries; the same shape as InvoiceDraftTotals.
    /// Returns null when the draft is not posted yet or the invoice entries it issued cannot be found.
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
    /// The totals of an invoice draft (read-only for the UI): the amount excluding tax, tax amount and total including tax worked out by trial posting with the same algorithm as posting (a foreign currency also gives the local currency).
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

    /// Preview of an invoice draft before posting (in the style of Find entries): try posting once with the same request as posting, collect the entries each ledger would write, and roll everything back without saving.
    public PostPreviewView InvoiceDraftPreview(Caller c, string no) =>
        exec.Read(c, InvoiceWritePermByNo(no), gl =>
        {
            var d = InvoiceDraftOps.Draft(gl.M, no);
            return PostPreviewView.Of(gl, gl.DryRun($"{InvoiceDraftOps.InvoiceText(d.Side)} {no}", () =>
            {
                // The same function as posting: for lines with a deferral picked, the deferral entries are also in the preview.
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

    /// Which of the order postings above a confirmation is for.
    public enum OrderPostStep { Receive, Ship, InvoiceShipment, Invoice }

    /// The posting confirmation (PostPreviewDialog) of an order posting: a trial run of the same step, the entries it would write.
    public PostPreviewView OrderPostPreview(Caller c, string no, OrderPostStep step, OrderPostReq r) =>
        exec.Read(c, Permissions.TradeRead, gl => PostPreviewView.Of(gl, gl.DryRunKeeping(no, gl.M.Orders.ByNo(no, true), () => step switch
        {
            OrderPostStep.Receive => (object?)OrderOps.Receive(gl, no, r),
            OrderPostStep.Ship => OrderOps.ShipSales(gl, no, r),
            OrderPostStep.InvoiceShipment => OrderOps.InvoiceSales(gl, no, r),
            _ => OrderOps.Order(gl.M, no).Side == OrderSide.Sales ? (object?)OrderOps.ShipAndInvoice(gl, no, r) : OrderOps.InvoicePurchase(gl, no, r),
        })));

    /// The posting confirmation of a prepayment invoice: a trial run, the entries it would write.
    public PostPreviewView PrepaymentPostPreview(Caller c, string no, PrepaymentInvoiceReq r) =>
        exec.Read(c, Permissions.TradeRead, gl => PostPreviewView.Of(gl, gl.DryRunKeeping(no, gl.M.Orders.ByNo(no, true), () => gl.PostPrepaymentInvoice(no, r))));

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

    // ---------- Invoice drafts (sales invoice / purchase invoice: draft -> post) ----------

    public IReadOnlyList<InvoiceDraftView> InvoiceDrafts(Caller c, string? side) =>
        exec.Read(c, Permissions.TradeRead, gl => gl.M.InvoiceDrafts.ScanAll()
            .Where(d => side == null || d.Side == OrderText.ParseSide(side)).Select(d => TradeViews.InvoiceDraft(gl, d)).ToList());

    public InvoiceDraftView InvoiceDraft(Caller c, string no) =>
        exec.Read(c, Permissions.TradeRead, gl => TradeViews.InvoiceDraft(gl, InvoiceDraftOps.Draft(gl.M, no)));

    /// no = null creates a new one; otherwise changes this unposted draft. The party and lines may be incomplete, and are checked only at posting.
    public InvoiceDraftView SaveInvoiceDraft(Caller c, string? no, InvoiceDraftReq r) =>
        exec.Write(c, InvoiceWritePerm(r.Side), ApprovalRequirement.Exempt(L.T("Invoice draft")), AuditAction.TradeInvoiceDraftSaved,
            gl => TradeViews.InvoiceDraft(gl, InvoiceDraftOps.SaveDraft(gl, no, r)), v => v.No);

    public DeletedView<string> DeleteInvoiceDraft(Caller c, string no) =>
        exec.Write(c, InvoiceWritePermByNo(no), ApprovalRequirement.Exempt(L.T("Invoice draft")), AuditAction.TradeInvoiceDraftDeleted,
            gl => new DeletedView<string>(InvoiceDraftOps.DeleteDraft(gl.M, no).No), v => v.Deleted);

    /// Post: the same path as posting an invoice directly - an item invoice uses the same permission and approval check (DocApproval) as LedgerApp.Post (sales / purchase invoice),
    /// the same audit action, GlOps.Post; an invoice with account lines uses the same permission, approval check (BillApproval), audit action and GlBook.PostBill as PostBill.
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

    // ---------- Price lists ----------

    public IReadOnlyList<PriceView> Prices(Caller c, string? type, string? item) =>
        exec.Read(c, Permissions.TradeRead, gl => gl.M.PriceLines.ScanAll()
            .Where(p => (type == null || p.Side == OrderText.ParseSide(type)) && (item == null || p.ItemId == GlOps.FindItem(gl.M, item).Id))
            .Select(p => Price(gl, p)).ToList());

    /// The price list page (read-only for the UI): price rows, parties (sorted by name), currencies, the items used (by system id).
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

    // ---------- Prepayment accounts ----------

    public PrepaymentSetupView PrepaymentAccounts(Caller c) => exec.Read(c, Permissions.SettingsRead, Prep);

    public PrepaymentSetupView SetPrepaymentAccounts(Caller c, PrepaymentSetupReq r) =>
        exec.Write(c, Permissions.SettingsManage, ApprovalRequirement.Exempt(L.T("Setup change")), AuditAction.TradePrepaymentAccountsChanged, gl =>
        {
            gl.SetPrepaymentAccounts(r);
            return Prep(gl);
        });

    // ---------- Expense documents, cancel, correct, update document ----------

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

    // ---------- Approval amounts (worked out before posting) ----------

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

    // ---------- Copying data (only called inside the lock) ----------

    internal static DocRefView Ref(GlDoc d) => new(d.No, d.Kind == GlKind.Journal && d.Origin != "" ? d.Origin : d.Kind.Text(), D(d.Date));

    static PriceView Price(GlBook gl, PriceLine p) => new(p.Id, p.Side == OrderSide.Sales ? L.T("Sales") : L.T("Purchases"), gl.M.ItemById(p.ItemId)!.Name,
        p.ContactId == 0 ? null : gl.M.ContactById(p.ContactId)?.Name, p.Currency == "" ? null : p.Currency, p.MinQty, p.UnitPrice, D(p.StartDate), D(p.EndDate));

    static PrepaymentSetupView Prep(GlBook gl) => new(
        gl.M.Prepayment.SalesPrepaymentAccountId == 0 ? null : gl.M.Code(gl.M.Prepayment.SalesPrepaymentAccountId),
        gl.M.Prepayment.PurchasePrepaymentAccountId == 0 ? null : gl.M.Code(gl.M.Prepayment.PurchasePrepaymentAccountId));
}
