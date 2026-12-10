using System.Text.Json;
using Ledgerline.Application.Governance;
using Ledgerline.Application.Platform;
using Ledgerline.Domain.Abstractions;
using Ledgerline.Domain.Platform;
using Ledgerline.Domain.TradeExt;
using Ledgerline.Domain.Abstractions.BookStore;
using Ledgerline.Domain.GeneralLedger;

namespace Ledgerline.Application.TradeExt;

// ---------- Request & Response DTOs ----------

public sealed record BlanketOrderLineReq(
    string ItemCode,
    decimal Qty,
    decimal UnitPrice,
    decimal DiscountPct = 0m,
    string? Description = null);

public sealed record CreateBlanketOrderReq(
    string Side,
    string ContactCode,
    DateTime ValidFrom,
    List<BlanketOrderLineReq> Lines,
    DateTime? ValidTo = null,
    string? Currency = null,
    string? No = null,
    string? Description = null);

public sealed record ReleaseBlanketLineReq(int LineNo, decimal Qty);

public sealed record ReleaseBlanketReq(
    DateTime? OrderDate = null,
    List<ReleaseBlanketLineReq>? Lines = null,
    string? LocationCode = null,
    string? ExternalDocNo = null);

public sealed record ReleaseBlanketResult(
    BlanketOrder BlanketOrder,
    TradeOrder ReleasedOrder);

public sealed record CreateRequisitionLineReq(
    string ItemCode,
    decimal Qty,
    string? PreferredVendorCode = null,
    decimal EstimatedUnitCost = 0m,
    string? Currency = null,
    string? Description = null);

public sealed record CreateRequisitionReq(
    DateTime NeededByDate,
    string? Department,
    List<CreateRequisitionLineReq> Lines,
    string? No = null,
    string? Notes = null,
    int? RequesterUserId = null,
    bool AutoSubmit = false);

public sealed record ApproveRequisitionReq(string? Comment = null);

public sealed record RejectRequisitionReq(string? Reason = null);

public sealed record ConvertRequisitionReq(
    DateTime? OrderDate = null,
    List<int>? LineNos = null,
    string? VendorCodeOverride = null,
    string? LocationCode = null,
    string? CurrencyCode = null);

public sealed record ConvertRequisitionResult(
    PurchaseRequisition Requisition,
    IReadOnlyList<TradeOrder> CreatedOrders);

public sealed record CreateDropShipmentReq(
    string CustomerCode,
    string VendorCode,
    string ItemCode,
    decimal Qty,
    decimal? UnitCost = null,
    decimal? UnitPrice = null,
    string? SalesOrderNo = null,
    string? PurchaseOrderNo = null,
    DateTime? OrderDate = null,
    string? LocationCode = null,
    string? Currency = null);

public sealed record FulfillDropShipmentReq(
    DateTime? PostingDate = null,
    string? LocationCode = null,
    string? VendorExternalDocNo = null,
    string? CustomerExternalDocNo = null);

public sealed record FulfillDropShipmentResult(
    DropShipmentLink Link,
    GlDoc PurchaseDoc,
    GlDoc SalesDoc);

public sealed record CreatePriceRuleReq(
    string Side,
    string ItemCode,
    decimal UnitPrice,
    string? ContactCode = null,
    decimal MinQty = 0m,
    decimal LineDiscountPct = 0m,
    string? Currency = null,
    DateTime? ValidFrom = null,
    DateTime? ValidTo = null,
    int Priority = 0,
    bool Active = true);

public sealed record UpdatePriceRuleReq(
    decimal? MinQty = null,
    decimal? UnitPrice = null,
    decimal? LineDiscountPct = null,
    string? ContactCode = null,
    string? Currency = null,
    DateTime? ValidFrom = null,
    DateTime? ValidTo = null,
    int? Priority = null,
    bool? Active = null);

public sealed record CopyDocReq(
    string SourceDocNo,
    DateTime TargetDate,
    bool ReverseSignForCreditMemo = false,
    bool RecalculatePrices = false,
    bool RedInkCorrection = false,
    string? TargetContactCode = null,
    string? LocationCode = null,
    string? CurrencyCode = null,
    string? ExternalDocNo = null,
    string? ReasonCode = null);

public sealed record CopyDocResult(
    string SourceDocNo,
    GlKind SourceKind,
    bool ReversedForCreditMemo,
    GlDoc NewDocument);

public sealed record UndoFulfillmentReq(
    string OrderNo,
    int LineNo,
    decimal? Qty = null,
    DateTime? PostingDate = null,
    string? Reason = null,
    string? ReasonCode = null);

public sealed record UndoFulfillmentResult(
    FulfillmentUndoRecord Record,
    TradeOrder Order,
    GlDoc? CompensatingDocument);

// ---------- Application Service ----------

/// Multi-book Advanced Trade & Procurement service: Blanket Sales/Purchase Orders with partial call-offs,
/// Purchase Requisitions with approval & PO conversion, Drop Shipment SO<->PO back-to-back fulfillment,
/// Quantity-Tiered Pricing resolution, Posted Document Copy (including credit memo sign reversal),
/// and Uninvoiced Fulfillment Undo.
/// Every method goes through BookCommandExecutor (permissions, this book's lock, saving, audit); what is returned is a copy, and changing it does not touch the book.
public sealed class TradeExtService(
    ITradeExtStore store,
    BookCommandExecutor exec,
    AccessControlService access)
{
    readonly object _opLock = new();

    static ApprovalRequirement NoPosting => L.Cached<ApprovalRequirement>(() => ApprovalRequirement.Exempt(L.T("Changes sales/purchase extension records only; nothing is posted")));

    // ============================================================
    // 1. Blanket Orders & Call-Off Release
    // ============================================================

    public IReadOnlyList<BlanketOrder> ListBlanketOrders(
        Caller c,
        string? side = null,
        string? status = null,
        string? contactCode = null) =>
        exec.Read(c, Permissions.TradeRead, gl =>
    {
        IEnumerable<BlanketOrder> q = store.ListBlanketOrders(c.BookId);
        if (!string.IsNullOrWhiteSpace(side))
        {
            var s = ParseSide(side);
            q = q.Where(b => b.Side == s);
        }
        if (!string.IsNullOrWhiteSpace(status))
        {
            var st = ParseBlanketStatus(status);
            q = q.Where(b => b.Status == st);
        }
        if (!string.IsNullOrWhiteSpace(contactCode))
        {
            var cc = contactCode.Trim();
            q = q.Where(b => b.ContactCode.Equals(cc, StringComparison.OrdinalIgnoreCase));
        }
        return Snapshot.CopyAll(q);
    });

    public BlanketOrder GetBlanketOrder(Caller c, int blanketId) =>
        exec.Read(c, Permissions.TradeRead, gl => Snapshot.Copy(store.FindBlanketOrder(c.BookId, blanketId)
            ?? throw new NotFoundDomainException(L.T("Blanket order does not exist: #{0}", blanketId))));

    public BlanketOrder CreateBlanketOrder(Caller c, CreateBlanketOrderReq req) =>
        exec.Write(c, Permissions.TradeWrite, NoPosting, AuditAction.TradeBlanketCreated, gl =>
    {
        gl.M.RequireTradeFeature(TradeFeature.BlanketOrders);
        var bookId = c.BookId;

        var side = ParseSide(req.Side);
        if (req.Lines == null || req.Lines.Count == 0)
            throw new ArgumentException(L.T("A blanket order needs at least one item line"));
        var validFrom = req.ValidFrom.Date;
        DateTime? validTo = req.ValidTo?.Date;
        if (validTo is DateTime vt && vt < validFrom)
            throw new ArgumentException(L.T("The valid-until date {0:yyyy-MM-dd} cannot be earlier than the effective date {1:yyyy-MM-dd}", vt, validFrom));

        BlanketOrder created;
        lock (_opLock)
        {
            string canonicalContact;
            string currency;
            var lines = new List<BlanketOrderLine>(req.Lines.Count);

            {
                var contact = ResolveContact(gl.M, req.ContactCode, side);
                canonicalContact = string.IsNullOrWhiteSpace(contact.Code) ? contact.Name : contact.Code;
                currency = ResolveCurrencyForOrder(gl, req.Currency, contact.Currency);

                for (var i = 0; i < req.Lines.Count; i++)
                {
                    var lr = req.Lines[i];
                    var item = ResolveItem(gl.M, lr.ItemCode);
                    if (item.Blocked) throw new ArgumentException(L.T("Item {0} is blocked", item.Name));
                    if (side == TradeSide.Sales && item.SalesBlocked) throw new ArgumentException(L.T("Item {0} is blocked for sales", item.Name));
                    if (side == TradeSide.Purchase && item.PurchaseBlocked) throw new ArgumentException(L.T("Item {0} is blocked for purchases", item.Name));
                    if (lr.Qty <= 0m) throw new ArgumentException(L.T("The quantity of line {0} must be greater than 0", i + 1));
                    if (lr.UnitPrice < 0m) throw new ArgumentException(L.T("The unit price of line {0} cannot be negative", i + 1));
                    if (lr.DiscountPct < 0m || lr.DiscountPct > 100m)
                        throw new ArgumentException(L.T("The discount rate of line {0} must be between 0 and 100", i + 1));

                    lines.Add(new BlanketOrderLine
                    {
                        LineNo = i + 1,
                        ItemCode = string.IsNullOrWhiteSpace(item.No) ? item.Name : item.No,
                        Description = string.IsNullOrWhiteSpace(lr.Description) ? item.Name : lr.Description.Trim(),
                        Qty = lr.Qty,
                        QtyReleased = 0m,
                        UnitPrice = lr.UnitPrice,
                        DiscountPct = lr.DiscountPct,
                        ReleasedOrderNos = []
                    });
                }
            }

            var no = string.IsNullOrWhiteSpace(req.No)
                ? GenerateNextBlanketNo(bookId)
                : req.No.Trim().ToUpperInvariant();

            if (store.FindBlanketOrderByNo(bookId, no) != null)
                throw new ConflictDomainException(L.T("The blanket order no. already exists: {0}", no));

            created = store.AddBlanketOrder(new BlanketOrder
            {
                BookId = bookId,
                Side = side,
                No = no,
                ContactCode = canonicalContact,
                Currency = currency,
                ValidFrom = validFrom,
                ValidTo = validTo,
                Status = BlanketOrderStatus.Open,
                Description = req.Description?.Trim() ?? "",
                Lines = lines,
                ReleasedOrderNos = [],
                CreatedByUserId = c.UserId,
                CreatedAtUtc = DateTime.UtcNow
            });
        }

        return Snapshot.Copy(created);
    }, r => r.No);

    public BlanketOrder CloseBlanketOrder(Caller c, int blanketId) =>
        exec.Write(c, Permissions.TradeWrite, NoPosting, AuditAction.TradeBlanketClosed, gl =>
    {
        BlanketOrder updated;
        lock (_opLock)
        {
            var bo = store.FindBlanketOrder(c.BookId, blanketId)
                ?? throw new NotFoundDomainException(L.T("Blanket order does not exist: #{0}", blanketId));
            if (bo.Status == BlanketOrderStatus.Closed)
                throw new ConflictDomainException(L.T("Blanket order {0} is already closed", bo.No));
            bo.Status = BlanketOrderStatus.Closed;
            updated = store.UpdateBlanketOrder(bo);
        }

        return Snapshot.Copy(updated);
    }, r => r.No);

    public ReleaseBlanketResult ReleaseToOrder(Caller c, int blanketId, ReleaseBlanketReq? req = null) =>
        exec.Write(c, Permissions.TradeWrite, NoPosting, AuditAction.TradeBlanketReleased, gl =>
    {
        gl.M.RequireTradeFeature(TradeFeature.BlanketOrders);
        var bookId = c.BookId;
        var orderDate = (req?.OrderDate ?? exec.TodayInBook(bookId)).Date;

        BlanketOrder savedBlanket;
        TradeOrder createdOrder;

        lock (_opLock)
        {
            var bo = store.FindBlanketOrder(bookId, blanketId)
                ?? throw new NotFoundDomainException(L.T("Blanket order does not exist: #{0}", blanketId));

            if (bo.Status == BlanketOrderStatus.Closed)
                throw new ArgumentException(L.T("Blanket order {0} is closed; orders can no longer be released", bo.No));
            if (orderDate < bo.ValidFrom.Date)
                throw new ArgumentException(L.T("The release date {0:yyyy-MM-dd} is earlier than the effective date {1:yyyy-MM-dd} of the blanket order", orderDate, bo.ValidFrom));
            if (bo.ValidTo is DateTime vt && orderDate > vt.Date)
                throw new ArgumentException(L.T("Blanket order {0} expired on {1:yyyy-MM-dd}; it cannot be released on {2:yyyy-MM-dd}", bo.No, vt, orderDate));

            var picks = new List<(BlanketOrderLine Line, decimal Qty)>();
            if (req?.Lines is { Count: > 0 } requested)
            {
                var seen = new HashSet<int>();
                foreach (var r in requested)
                {
                    if (!seen.Add(r.LineNo))
                        throw new ArgumentException(L.T("The release request has duplicate line numbers: {0}", r.LineNo));
                    var line = bo.Lines.FirstOrDefault(l => l.LineNo == r.LineNo)
                        ?? throw new ArgumentException(L.T("Blanket order {0} has no line {1}", bo.No, r.LineNo));
                    if (r.Qty <= 0m)
                        throw new ArgumentException(L.T("The release quantity of line {0} must be greater than 0", r.LineNo));
                    if (r.Qty > line.RemainingQty)
                        throw new ArgumentException(L.T("The release quantity {1:0.####} of line {0} exceeds the remaining releasable quantity {2:0.####}", r.LineNo, r.Qty, line.RemainingQty));
                    picks.Add((line, r.Qty));
                }
            }
            else
            {
                foreach (var line in bo.Lines)
                {
                    if (line.RemainingQty > 0m)
                        picks.Add((line, line.RemainingQty));
                }
            }

            if (picks.Count == 0)
                throw new ArgumentException(L.T("Blanket order {0} has no remaining quantity to release", bo.No));

            {
                var contact = ResolveContact(gl.M, bo.ContactCode, bo.Side);
                var locName = ResolveLocationName(gl.M, req?.LocationCode);
                var currencyCode = NormalizeBookCurrency(gl, bo.Currency);
                var decimals = Math.Clamp(gl.M.Company.AmountDecimals, 0, 4);

                var orderLines = new List<OrderLineReq>(picks.Count);
                foreach (var (line, qty) in picks)
                {
                    var item = ResolveItem(gl.M, line.ItemCode);
                    var effectivePrice = line.DiscountPct > 0m
                        ? Math.Round(line.UnitPrice * (100m - line.DiscountPct) / 100m, Math.Max(decimals, 2), MidpointRounding.AwayFromZero)
                        : line.UnitPrice;
                    orderLines.Add(new OrderLineReq(item.Name, qty, effectivePrice));
                }

                createdOrder = OrderOps.NewOrder(gl, new OrderReq(
                    bo.Side == TradeSide.Sales ? "sales" : "purchase",
                    contact.Name,
                    orderDate,
                    locName,
                    orderLines,
                    CurrencyCode: currencyCode,
                    ExternalDocNo: string.IsNullOrWhiteSpace(req?.ExternalDocNo) ? bo.No : req!.ExternalDocNo!.Trim()));
            }

            foreach (var (line, qty) in picks)
            {
                line.QtyReleased += qty;
                line.ReleasedOrderNos.Add(createdOrder.No);
            }

            bo.ReleasedOrderNos.Add(createdOrder.No);
            bo.Status = bo.Lines.All(l => l.QtyReleased >= l.Qty)
                ? BlanketOrderStatus.Closed
                : BlanketOrderStatus.Released;

            savedBlanket = store.UpdateBlanketOrder(bo);
        }

        return Snapshot.Copy(new ReleaseBlanketResult(savedBlanket, createdOrder));
    }, r => $"{r.BlanketOrder.No} → {r.ReleasedOrder.No}");

    // ============================================================
    // 2. Purchase Requisitions & Approval / Carry-Out to PO
    // ============================================================

    public IReadOnlyList<PurchaseRequisition> ListRequisitions(
        Caller c,
        string? status = null,
        string? department = null) =>
        exec.Read(c, Permissions.TradeRead, gl =>
    {
        IEnumerable<PurchaseRequisition> q = store.ListRequisitions(c.BookId);
        if (!string.IsNullOrWhiteSpace(status))
        {
            var st = ParseRequisitionStatus(status);
            q = q.Where(r => r.Status == st);
        }
        if (!string.IsNullOrWhiteSpace(department))
        {
            var dept = department.Trim();
            q = q.Where(r => r.Department.Equals(dept, StringComparison.OrdinalIgnoreCase));
        }
        return Snapshot.CopyAll(q);
    });

    public PurchaseRequisition GetRequisition(Caller c, int requisitionId) =>
        exec.Read(c, Permissions.TradeRead, gl => Snapshot.Copy(store.FindRequisition(c.BookId, requisitionId)
            ?? throw new NotFoundDomainException(L.T("Purchase requisition does not exist: #{0}", requisitionId))));

    public PurchaseRequisition CreateRequisition(Caller c, CreateRequisitionReq req) =>
        exec.Write(c, Permissions.TradeWrite, NoPosting, AuditAction.TradeRequisitionCreated, gl =>
    {
        gl.M.RequireTradeFeature(TradeFeature.Requisitions);
        var bookId = c.BookId;

        if (req.Lines == null || req.Lines.Count == 0)
            throw new ArgumentException(L.T("A purchase requisition needs at least one item line"));

        PurchaseRequisition created;

        lock (_opLock)
        {
            var lines = new List<RequisitionLine>(req.Lines.Count);
            {
                for (var i = 0; i < req.Lines.Count; i++)
                {
                    var lr = req.Lines[i];
                    var item = ResolveItem(gl.M, lr.ItemCode);
                    if (item.Blocked || item.PurchaseBlocked)
                        throw new ArgumentException(L.T("Item {0} is blocked for purchases", item.Name));
                    if (lr.Qty <= 0m)
                        throw new ArgumentException(L.T("The requested quantity of line {0} must be greater than 0", i + 1));
                    if (lr.EstimatedUnitCost < 0m)
                        throw new ArgumentException(L.T("The estimated unit price of line {0} cannot be negative", i + 1));

                    var prefVendorCode = "";
                    var defaultCur = "";
                    if (!string.IsNullOrWhiteSpace(lr.PreferredVendorCode))
                    {
                        var vendor = ResolveContact(gl.M, lr.PreferredVendorCode, TradeSide.Purchase);
                        prefVendorCode = string.IsNullOrWhiteSpace(vendor.Code) ? vendor.Name : vendor.Code;
                        defaultCur = vendor.Currency;
                    }

                    var lineCurrency = ResolveCurrencyForOrder(gl, lr.Currency, defaultCur);
                    lines.Add(new RequisitionLine
                    {
                        LineNo = i + 1,
                        ItemCode = string.IsNullOrWhiteSpace(item.No) ? item.Name : item.No,
                        Description = string.IsNullOrWhiteSpace(lr.Description) ? item.Name : lr.Description.Trim(),
                        Qty = lr.Qty,
                        PreferredVendorCode = prefVendorCode,
                        EstimatedUnitCost = lr.EstimatedUnitCost,
                        Currency = lineCurrency,
                        ConvertedPoNo = null
                    });
                }
            }

            var no = string.IsNullOrWhiteSpace(req.No)
                ? GenerateNextRequisitionNo(bookId)
                : req.No.Trim().ToUpperInvariant();

            if (store.FindRequisitionByNo(bookId, no) != null)
                throw new ConflictDomainException(L.T("The purchase requisition no. already exists: {0}", no));

            created = store.AddRequisition(new PurchaseRequisition
            {
                BookId = bookId,
                No = no,
                RequesterUserId = req.RequesterUserId ?? c.UserId,
                NeededByDate = req.NeededByDate.Date,
                Department = req.Department?.Trim() ?? "",
                Status = req.AutoSubmit ? RequisitionStatus.Submitted : RequisitionStatus.Draft,
                Notes = req.Notes?.Trim() ?? "",
                Lines = lines,
                ConvertedPoNos = [],
                CreatedAtUtc = DateTime.UtcNow
            });
        }

        return Snapshot.Copy(created);
    }, r => r.No);

    public PurchaseRequisition SubmitRequisition(Caller c, int requisitionId) =>
        exec.Write(c, Permissions.TradeWrite, NoPosting, AuditAction.TradeRequisitionSubmitted, gl =>
    {
        gl.M.RequireTradeFeature(TradeFeature.Requisitions);

        PurchaseRequisition saved;
        lock (_opLock)
        {
            var pr = store.FindRequisition(c.BookId, requisitionId)
                ?? throw new NotFoundDomainException(L.T("Purchase requisition does not exist: #{0}", requisitionId));
            if (pr.Status != RequisitionStatus.Draft)
                throw new ConflictDomainException(L.T("Purchase requisition {0} has status {1}; only a draft can be submitted", pr.No, pr.Status));
            pr.Status = RequisitionStatus.Submitted;
            saved = store.UpdateRequisition(pr);
        }

        return Snapshot.Copy(saved);
    }, r => r.No);

    public PurchaseRequisition ApproveRequisition(Caller c, int requisitionId, ApproveRequisitionReq? req = null) =>
        exec.Write(c, Permissions.TradeWrite, NoPosting, AuditAction.TradeRequisitionApproved, gl =>
    {
        gl.M.RequireTradeFeature(TradeFeature.Requisitions);

        PurchaseRequisition saved;
        lock (_opLock)
        {
            var pr = store.FindRequisition(c.BookId, requisitionId)
                ?? throw new NotFoundDomainException(L.T("Purchase requisition does not exist: #{0}", requisitionId));
            if (pr.Status is not (RequisitionStatus.Draft or RequisitionStatus.Submitted))
                throw new ConflictDomainException(L.T("Purchase requisition {0} has status {1}; it cannot be approved", pr.No, pr.Status));

            pr.Status = RequisitionStatus.Approved;
            pr.ApproverUserId = c.UserId;
            pr.ApprovedAtUtc = DateTime.UtcNow;
            pr.RejectionReason = null;
            if (!string.IsNullOrWhiteSpace(req?.Comment))
                pr.Notes = string.IsNullOrWhiteSpace(pr.Notes) ? req.Comment.Trim() : L.T("{0} | Approval comment: {1}", pr.Notes, req.Comment.Trim());

            saved = store.UpdateRequisition(pr);
        }

        return Snapshot.Copy(saved);
    }, r => r.No);

    public PurchaseRequisition RejectRequisition(Caller c, int requisitionId, RejectRequisitionReq? req = null) =>
        exec.Write(c, Permissions.TradeWrite, NoPosting, AuditAction.TradeRequisitionRejected, gl =>
    {
        PurchaseRequisition saved;
        lock (_opLock)
        {
            var pr = store.FindRequisition(c.BookId, requisitionId)
                ?? throw new NotFoundDomainException(L.T("Purchase requisition does not exist: #{0}", requisitionId));
            if (pr.Status == RequisitionStatus.Converted)
                throw new ConflictDomainException(L.T("Purchase requisition {0} was already converted to a purchase order; it cannot be rejected", pr.No));
            if (pr.Status == RequisitionStatus.Rejected)
                throw new ConflictDomainException(L.T("Purchase requisition {0} was rejected", pr.No));

            pr.Status = RequisitionStatus.Rejected;
            pr.ApproverUserId = c.UserId;
            pr.RejectionReason = string.IsNullOrWhiteSpace(req?.Reason) ? L.T("Rejected") : req.Reason.Trim();
            saved = store.UpdateRequisition(pr);
        }

        return Snapshot.Copy(saved);
    }, r => r.No);

    public ConvertRequisitionResult ConvertToPurchaseOrder(Caller c, int requisitionId, ConvertRequisitionReq? req = null) =>
        exec.Write(c, Permissions.TradeWrite, NoPosting, AuditAction.TradeRequisitionConverted, gl =>
    {
        gl.M.RequireTradeFeature(TradeFeature.Requisitions);
        var bookId = c.BookId;
        var orderDate = (req?.OrderDate ?? exec.TodayInBook(bookId)).Date;

        PurchaseRequisition savedPr;
        var createdOrders = new List<TradeOrder>();

        lock (_opLock)
        {
            var pr = store.FindRequisition(bookId, requisitionId)
                ?? throw new NotFoundDomainException(L.T("Purchase requisition does not exist: #{0}", requisitionId));

            if (pr.Status != RequisitionStatus.Approved)
                throw new ArgumentException(L.T("Purchase requisition {0} has status {1}; it must be approved (Approved) before it is converted to a purchase order", pr.No, pr.Status));

            var selectedLines = new List<RequisitionLine>();
            if (req?.LineNos is { Count: > 0 } wanted)
            {
                var set = wanted.ToHashSet();
                foreach (var lno in set)
                {
                    var line = pr.Lines.FirstOrDefault(l => l.LineNo == lno)
                        ?? throw new ArgumentException(L.T("Purchase requisition {0} has no line {1}", pr.No, lno));
                    if (!string.IsNullOrEmpty(line.ConvertedPoNo))
                        throw new ConflictDomainException(L.T("Line {0} was already converted to purchase order {1}", lno, line.ConvertedPoNo));
                    selectedLines.Add(line);
                }
            }
            else
            {
                selectedLines = pr.Lines.Where(l => string.IsNullOrEmpty(l.ConvertedPoNo)).ToList();
            }

            if (selectedLines.Count == 0)
                throw new ArgumentException(L.T("Purchase requisition {0} has no lines to convert", pr.No));

            {
                var locName = ResolveLocationName(gl.M, req?.LocationCode);

                // Group by (Vendor.Id, normalized Currency) just like Rust requisition.rs carry_out_requisition_lines
                var groups = new Dictionary<(int VendorId, string Currency), (Contact Vendor, List<RequisitionLine> Lines)>();
                foreach (var line in selectedLines)
                {
                    var vendorKey = !string.IsNullOrWhiteSpace(req?.VendorCodeOverride)
                        ? req!.VendorCodeOverride!.Trim()
                        : line.PreferredVendorCode;
                    if (string.IsNullOrWhiteSpace(vendorKey))
                        throw new ArgumentException(L.T("Line {1} of purchase requisition {0} has no vendor; fill PreferredVendorCode on the line or give VendorCodeOverride in the conversion request", pr.No, line.LineNo));

                    var vendor = ResolveContact(gl.M, vendorKey, TradeSide.Purchase);
                    var cur = ResolveCurrencyForOrder(gl, req?.CurrencyCode ?? line.Currency, vendor.Currency);
                    var gk = (vendor.Id, cur);
                    if (!groups.TryGetValue(gk, out var bucket))
                        groups[gk] = bucket = (vendor, []);
                    bucket.Lines.Add(line);
                }

                // Materialize one PO per (vendor, currency) group
                var createdPairs = new List<(TradeOrder Order, List<RequisitionLine> Lines)>();
                var ordersBefore = gl.M.Orders.Count;
                try
                {
                    foreach (var ((_, cur), (vendor, lines)) in groups)
                    {
                        var poLineReqs = new List<OrderLineReq>(lines.Count);
                        foreach (var rl in lines)
                        {
                            var item = ResolveItem(gl.M, rl.ItemCode);
                            var unitPrice = rl.EstimatedUnitCost > 0m
                                ? rl.EstimatedUnitCost
                                : gl.ResolvePurchasePrice(item, vendor.Id, cur, rl.Qty, orderDate);
                            poLineReqs.Add(new OrderLineReq(item.Name, rl.Qty, unitPrice));
                        }

                        var po = OrderOps.NewOrder(gl, new OrderReq(
                            "purchase",
                            vendor.Name,
                            orderDate,
                            locName,
                            poLineReqs,
                            CurrencyCode: cur,
                            ExternalDocNo: pr.No));
                        createdPairs.Add((po, lines));
                    }
                }
                catch
                {
                    // Roll back any partially created POs if a later group fails
                    if (gl.M.Orders.Count > ordersBefore)
                        gl.M.Orders.RemoveAfter(ordersBefore);
                    throw;
                }

                foreach (var (po, lines) in createdPairs)
                {
                    createdOrders.Add(po);
                    pr.ConvertedPoNos.Add(po.No);
                    foreach (var rl in lines)
                        rl.ConvertedPoNo = po.No;
                }
            }

            if (pr.Lines.All(l => !string.IsNullOrEmpty(l.ConvertedPoNo)))
                pr.Status = RequisitionStatus.Converted;

            savedPr = store.UpdateRequisition(pr);
        }

        return Snapshot.Copy(new ConvertRequisitionResult(savedPr, createdOrders));
    }, r => $"{r.Requisition.No} → {string.Join(", ", r.CreatedOrders.Select(o => o.No))}");

    // ============================================================
    // 3. Drop Shipments & Back-to-Back Fulfillment Posting
    // ============================================================

    public IReadOnlyList<DropShipmentLink> ListDropShipments(Caller c, string? status = null) =>
        exec.Read(c, Permissions.TradeRead, gl =>
    {
        IEnumerable<DropShipmentLink> q = store.ListDropShipments(c.BookId);
        if (!string.IsNullOrWhiteSpace(status))
        {
            var st = ParseDropShipmentStatus(status);
            q = q.Where(d => d.Status == st);
        }
        return Snapshot.CopyAll(q);
    });

    public DropShipmentLink GetDropShipment(Caller c, int linkId) =>
        exec.Read(c, Permissions.TradeRead, gl => Snapshot.Copy(store.FindDropShipment(c.BookId, linkId)
            ?? throw new NotFoundDomainException(L.T("Drop shipment link does not exist: #{0}", linkId))));

    public DropShipmentLink CreateDropShipment(Caller c, CreateDropShipmentReq req) =>
        exec.Write(c, Permissions.TradeWrite, NoPosting, AuditAction.TradeDropshipCreated, gl =>
    {
        gl.M.RequireTradeFeature(TradeFeature.DropShipment);
        var bookId = c.BookId;

        if (req.Qty <= 0m)
            throw new ArgumentException(L.T("The drop shipment quantity must be greater than 0"));
        if (req.UnitCost is decimal uc && uc < 0m)
            throw new ArgumentException(L.T("The purchase unit cost cannot be negative"));
        if (req.UnitPrice is decimal up && up < 0m)
            throw new ArgumentException(L.T("The sales unit price cannot be negative"));

        var orderDate = (req.OrderDate ?? exec.TodayInBook(bookId)).Date;

        DropShipmentLink created;
        lock (_opLock)
        {
            string soNo, poNo, custCode, vendCode, itemCode, currency;
            decimal resolvedCost, resolvedPrice;

            {
                var customer = ResolveContact(gl.M, req.CustomerCode, TradeSide.Sales);
                var vendor = ResolveContact(gl.M, req.VendorCode, TradeSide.Purchase);
                var item = ResolveItem(gl.M, req.ItemCode);
                if (item.Blocked || item.SalesBlocked || item.PurchaseBlocked)
                    throw new ArgumentException(L.T("Item {0} is blocked; a drop shipment link cannot be created", item.Name));

                custCode = string.IsNullOrWhiteSpace(customer.Code) ? customer.Name : customer.Code;
                vendCode = string.IsNullOrWhiteSpace(vendor.Code) ? vendor.Name : vendor.Code;
                itemCode = string.IsNullOrWhiteSpace(item.No) ? item.Name : item.No;
                currency = NormalizeBookCurrency(gl, req.Currency);
                var quoteCurrency = string.IsNullOrEmpty(currency) ? gl.M.Company.Currency : currency;
                var locName = ResolveLocationName(gl.M, req.LocationCode);

                resolvedCost = req.UnitCost ?? gl.ResolvePurchasePrice(item, vendor.Id, currency, req.Qty, orderDate);
                resolvedPrice = req.UnitPrice ?? ResolveDropShipUnitPrice(gl, bookId, item, custCode, req.Qty, orderDate, quoteCurrency);

                var ordersBefore = gl.M.Orders.Count;
                try
                {
                    if (!string.IsNullOrWhiteSpace(req.SalesOrderNo))
                    {
                        soNo = req.SalesOrderNo.Trim();
                        var existingSo = gl.M.Orders.ByNo(soNo, true);
                        if (existingSo != null && existingSo.Side != OrderSide.Sales)
                            throw new ArgumentException(L.T("{0} is not a sales order", soNo));
                    }
                    else
                    {
                        var so = OrderOps.NewOrder(gl, new OrderReq(
                            "sales", customer.Name, orderDate, locName,
                            [new OrderLineReq(item.Name, req.Qty, resolvedPrice)],
                            CurrencyCode: currency));
                        soNo = so.No;
                    }

                    if (!string.IsNullOrWhiteSpace(req.PurchaseOrderNo))
                    {
                        poNo = req.PurchaseOrderNo.Trim();
                        var existingPo = gl.M.Orders.ByNo(poNo, true);
                        if (existingPo != null && existingPo.Side != OrderSide.Purchase)
                            throw new ArgumentException(L.T("{0} is not a purchase order", poNo));
                    }
                    else
                    {
                        var po = OrderOps.NewOrder(gl, new OrderReq(
                            "purchase", vendor.Name, orderDate, locName,
                            [new OrderLineReq(item.Name, req.Qty, resolvedCost)],
                            CurrencyCode: currency,
                            ExternalDocNo: soNo));
                        poNo = po.No;
                    }
                }
                catch
                {
                    if (gl.M.Orders.Count > ordersBefore)
                        gl.M.Orders.RemoveAfter(ordersBefore);
                    throw;
                }
            }

            created = store.AddDropShipment(new DropShipmentLink
            {
                BookId = bookId,
                SalesOrderNo = soNo,
                PurchaseOrderNo = poNo,
                CustomerCode = custCode,
                VendorCode = vendCode,
                ItemCode = itemCode,
                Qty = req.Qty,
                UnitCost = resolvedCost,
                UnitPrice = resolvedPrice,
                Currency = currency,
                LocationCode = req.LocationCode?.Trim(),
                Status = DropShipmentStatus.Linked,
                CreatedByUserId = c.UserId,
                CreatedAtUtc = DateTime.UtcNow
            });
        }

        return Snapshot.Copy(created);
    }, r => $"DS-{r.Id:0000}");

    public FulfillDropShipmentResult FulfillDropShipment(Caller c, int linkId, FulfillDropShipmentReq? req = null) =>
        exec.Write(c, Permissions.TradeWrite, ApprovalRequirement.Exempt(L.T("Back-to-back drop shipment postings keep the original no-approval behavior")), AuditAction.TradeDropshipFulfilled, gl =>
    {
        gl.M.RequireTradeFeature(TradeFeature.DropShipment);
        var bookId = c.BookId;
        var postingDate = (req?.PostingDate ?? exec.TodayInBook(bookId)).Date;

        DropShipmentLink savedLink;
        GlDoc purchaseDoc;
        GlDoc salesDoc;

        lock (_opLock)
        {
            var link = store.FindDropShipment(bookId, linkId)
                ?? throw new NotFoundDomainException(L.T("Drop shipment link does not exist: #{0}", linkId));

            if (link.Status == DropShipmentStatus.Fulfilled)
                throw new ConflictDomainException(L.T("Drop shipment link DS-{0:0000} has already been fulfilled and posted (purchase document {1} / sales document {2})", link.Id, link.PostedPurchaseDocNo, link.PostedSalesDocNo));

            {
                var customer = ResolveContact(gl.M, link.CustomerCode, TradeSide.Sales);
                var vendor = ResolveContact(gl.M, link.VendorCode, TradeSide.Purchase);
                var item = ResolveItem(gl.M, link.ItemCode);
                var locName = ResolveLocationName(gl.M, req?.LocationCode ?? link.LocationCode);
                var currency = NormalizeBookCurrency(gl, link.Currency);

                // Snapshot matching orders so any rollback restores order quantities too
                var poOrder = gl.M.Orders.ByNo(link.PurchaseOrderNo, true) is { Side: OrderSide.Purchase } po0 ? po0 : null;
                var soOrder = gl.M.Orders.ByNo(link.SalesOrderNo, true) is { Side: OrderSide.Sales } so0 ? so0 : null;
                var poSnap = poOrder != null ? JsonSerializer.Serialize(poOrder) : null;
                var soSnap = soOrder != null ? JsonSerializer.Serialize(soOrder) : null;

                try
                {
                    (purchaseDoc, salesDoc) = gl.Atomic(() =>
                    {
                        var pDoc = GlOps.Post(gl, new DocReq(
                            "purchase",
                            postingDate,
                            vendor.Name,
                            locName,
                            null,
                            [new LineReq(item.Name, link.Qty, link.UnitCost, null, null, 0, 0,
                                L.T("Drop shipment purchase DS-{0:0000} ({1} → {2})", link.Id, link.PurchaseOrderNo, link.SalesOrderNo))],
                            CurrencyCode: currency,
                            ExternalDocNo: req?.VendorExternalDocNo ?? link.PurchaseOrderNo));
                        pDoc.Origin = L.T("Drop shipment purchase DS-{0:0000}", link.Id);

                        var sDoc = GlOps.Post(gl, new DocReq(
                            "sale",
                            postingDate,
                            customer.Name,
                            locName,
                            null,
                            [new LineReq(item.Name, link.Qty, link.UnitPrice, null, null, 0, 0,
                                L.T("Drop shipment sale DS-{0:0000} ({1} ← {2})", link.Id, link.SalesOrderNo, link.PurchaseOrderNo))],
                            CurrencyCode: currency,
                            ExternalDocNo: req?.CustomerExternalDocNo ?? link.SalesOrderNo));
                        sDoc.Origin = L.T("Drop shipment sale DS-{0:0000}", link.Id);

                        // Keep linked TradeOrder progress synchronized if real orders exist in GlBook
                        SyncOrderFulfilled(poOrder, item.Id, link.Qty, pDoc.No);
                        SyncOrderFulfilled(soOrder, item.Id, link.Qty, sDoc.No);

                        return (pDoc, sDoc);
                    });
                }
                catch
                {
                    RestoreOrderSnapshot(poOrder, poSnap);
                    RestoreOrderSnapshot(soOrder, soSnap);
                    throw;
                }
            }

            link.Status = DropShipmentStatus.Fulfilled;
            link.PostedPurchaseDocNo = purchaseDoc.No;
            link.PostedSalesDocNo = salesDoc.No;
            link.FulfilledAtUtc = DateTime.UtcNow;
            savedLink = store.UpdateDropShipment(link);
        }

        return Snapshot.Copy(new FulfillDropShipmentResult(savedLink, purchaseDoc, salesDoc));
    }, r => $"DS-{r.Link.Id:0000} → {r.PurchaseDoc.No} / {r.SalesDoc.No}");

    // ============================================================
    // 4. Tiered Pricing Rules & Best-Price Resolution
    // ============================================================

    public IReadOnlyList<TieredPriceRule> ListPriceRules(
        Caller c,
        string? side = null,
        string? itemCode = null,
        string? contactCode = null,
        bool activeOnly = false) =>
        exec.Read(c, Permissions.TradeRead, gl =>
    {
        IEnumerable<TieredPriceRule> q = store.ListPriceRules(c.BookId);
        if (!string.IsNullOrWhiteSpace(side))
        {
            var s = ParseSide(side);
            q = q.Where(r => r.Side == s);
        }
        if (!string.IsNullOrWhiteSpace(itemCode))
        {
            var ic = itemCode.Trim();
            q = q.Where(r => r.ItemCode.Equals(ic, StringComparison.OrdinalIgnoreCase));
        }
        if (!string.IsNullOrWhiteSpace(contactCode))
        {
            var cc = contactCode.Trim();
            q = q.Where(r => string.Equals(r.ContactCode, cc, StringComparison.OrdinalIgnoreCase));
        }
        if (activeOnly)
            q = q.Where(r => r.Active);

        return Snapshot.CopyAll(q);
    });

    public TieredPriceRule CreatePriceRule(Caller c, CreatePriceRuleReq req) =>
        exec.Write(c, Permissions.TradeWrite, NoPosting, AuditAction.TradePriceRuleCreated, gl =>
    {
        gl.M.RequireTradeFeature(TradeFeature.PriceLists);
        var bookId = c.BookId;

        var side = ParseSide(req.Side);
        var itemCode = AccessControlService.NormalizeRequired(req.ItemCode, L.T("Item number"));
        if (req.MinQty < 0m) throw new ArgumentException(L.T("The minimum quantity (MinQty) cannot be negative"));
        if (req.UnitPrice < 0m) throw new ArgumentException(L.T("The unit price (UnitPrice) cannot be negative"));
        if (req.LineDiscountPct < 0m || req.LineDiscountPct > 100m)
            throw new ArgumentException(L.T("The line discount percentage (LineDiscountPct) must be between 0 and 100"));
        if (req.ValidFrom is DateTime vf && req.ValidTo is DateTime vt && vt.Date < vf.Date)
            throw new ArgumentException(L.T("The valid-until date {0:yyyy-MM-dd} cannot be earlier than the effective date {1:yyyy-MM-dd}", vt, vf));

        TieredPriceRule created;
        lock (_opLock)
        {
            created = store.AddPriceRule(new TieredPriceRule
            {
                BookId = bookId,
                Side = side,
                ItemCode = itemCode,
                ContactCode = string.IsNullOrWhiteSpace(req.ContactCode) ? null : req.ContactCode.Trim(),
                MinQty = req.MinQty,
                UnitPrice = req.UnitPrice,
                LineDiscountPct = req.LineDiscountPct,
                Currency = string.IsNullOrWhiteSpace(req.Currency) ? null : req.Currency.Trim().ToUpperInvariant(),
                ValidFrom = req.ValidFrom?.Date,
                ValidTo = req.ValidTo?.Date,
                Priority = req.Priority,
                Active = req.Active,
                CreatedAtUtc = DateTime.UtcNow
            });

            SyncPriceLineUpsertLocked(gl, bookId, before: null, after: created);
        }

        return Snapshot.Copy(created);
    }, r => $"PR-{r.Id}");

    public TieredPriceRule UpdatePriceRule(Caller c, int ruleId, UpdatePriceRuleReq req) =>
        exec.Write(c, Permissions.TradeWrite, NoPosting, AuditAction.TradePriceRuleUpdated, gl =>
    {
        gl.M.RequireTradeFeature(TradeFeature.PriceLists);
        var bookId = c.BookId;

        TieredPriceRule saved;
        lock (_opLock)
        {
            var rule = store.FindPriceRule(bookId, ruleId)
                ?? throw new NotFoundDomainException(L.T("Tiered price rule does not exist: #{0}", ruleId));
            var before = rule.Clone();

            if (req.MinQty is decimal mq)
            {
                if (mq < 0m) throw new ArgumentException(L.T("The minimum quantity (MinQty) cannot be negative"));
                rule.MinQty = mq;
            }
            if (req.UnitPrice is decimal up)
            {
                if (up < 0m) throw new ArgumentException(L.T("The unit price (UnitPrice) cannot be negative"));
                rule.UnitPrice = up;
            }
            if (req.LineDiscountPct is decimal dp)
            {
                if (dp < 0m || dp > 100m) throw new ArgumentException(L.T("The line discount percentage (LineDiscountPct) must be between 0 and 100"));
                rule.LineDiscountPct = dp;
            }
            if (req.ContactCode != null)
                rule.ContactCode = string.IsNullOrWhiteSpace(req.ContactCode) ? null : req.ContactCode.Trim();
            if (req.Currency != null)
                rule.Currency = string.IsNullOrWhiteSpace(req.Currency) ? null : req.Currency.Trim().ToUpperInvariant();
            if (req.ValidFrom != null) rule.ValidFrom = req.ValidFrom.Value.Date;
            if (req.ValidTo != null) rule.ValidTo = req.ValidTo.Value.Date;
            if (rule.ValidFrom is DateTime vf && rule.ValidTo is DateTime vt && vt < vf)
                throw new ArgumentException(L.T("The valid-until date {0:yyyy-MM-dd} cannot be earlier than the effective date {1:yyyy-MM-dd}", vt, vf));
            if (req.Priority is int prio) rule.Priority = prio;
            if (req.Active is bool active) rule.Active = active;

            saved = store.UpdatePriceRule(rule);

            SyncPriceLineUpsertLocked(gl, bookId, before, saved);
        }

        return Snapshot.Copy(saved);
    }, r => $"PR-{r.Id}");

    public void DeletePriceRule(Caller c, int ruleId) =>
        exec.Write(c, Permissions.TradeWrite, NoPosting, AuditAction.TradePriceRuleDeleted, gl =>
    {
        var bookId = c.BookId;
        lock (_opLock)
        {
            var existing = store.FindPriceRule(bookId, ruleId)
                ?? throw new NotFoundDomainException(L.T("Tiered price rule does not exist: #{0}", ruleId));
            if (!store.DeletePriceRule(bookId, ruleId))
                throw new NotFoundDomainException(L.T("Tiered price rule does not exist: #{0}", ruleId));

            SyncPriceLineDeleteLocked(gl, bookId, existing);
        }
        return ruleId;
    }, id => $"PR-{id}");

    /// Resolves the lowest effective net unit price across all eligible active <see cref="TieredPriceRule"/> entries
    /// (BC lowest-price principle), with fallback to the book's price list and item card when no tiered rule applies.
    /// If the date is not filled in the book's today is used.
    public PriceQuoteResult ResolveBestPrice(
        Caller c,
        string side,
        string itemCode,
        string? contactCode,
        decimal qty,
        DateTime? date,
        string? currency = null) =>
        exec.Read(c, Permissions.TradeRead, gl =>
            ResolveBestPriceCore(gl, c.BookId, ParseSide(side), itemCode, contactCode, qty,
                (date ?? exec.TodayInBook(c.BookId)).Date, currency));

    PriceQuoteResult ResolveBestPriceCore(
        GlBook gl,
        int bookId,
        TradeSide side,
        string itemCode,
        string? contactCode,
        decimal qty,
        DateTime date,
        string? currency)
    {
        var cleanItem = AccessControlService.NormalizeRequired(itemCode, L.T("Item number"));
        if (qty <= 0m)
            throw new ArgumentException(L.T("The price inquiry quantity (Qty) must be greater than 0"));

        var bookLcy = gl.M.Company.Currency;
        var reqCurrency = string.IsNullOrWhiteSpace(currency) ? bookLcy : currency.Trim().ToUpperInvariant();
        var isLcy = reqCurrency.Equals(bookLcy, StringComparison.OrdinalIgnoreCase);
        var decimals = Math.Clamp(gl.M.Company.AmountDecimals, 0, 4);

        // Build alias sets so callers can match using either Item.No or Item.Name, and Contact.Code or Contact.Name
        var item = TryResolveItem(gl.M, cleanItem);
        var itemAliases = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { cleanItem };
        if (item != null)
        {
            if (!string.IsNullOrWhiteSpace(item.No)) itemAliases.Add(item.No);
            if (!string.IsNullOrWhiteSpace(item.Name)) itemAliases.Add(item.Name);
        }

        Contact? contact = null;
        var contactAliases = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrWhiteSpace(contactCode))
        {
            var cc = contactCode.Trim();
            contactAliases.Add(cc);
            contact = TryResolveContact(gl.M, cc);
            if (contact != null)
            {
                if (!string.IsNullOrWhiteSpace(contact.Code)) contactAliases.Add(contact.Code);
                if (!string.IsNullOrWhiteSpace(contact.Name)) contactAliases.Add(contact.Name);
                if (!string.IsNullOrWhiteSpace(contact.Cust.No)) contactAliases.Add(contact.Cust.No);
                if (!string.IsNullOrWhiteSpace(contact.Vend.No)) contactAliases.Add(contact.Vend.No);
            }
        }

        TieredPriceRule? bestRule = null;
        decimal bestNetExact = 0m;

        foreach (var rule in store.ListPriceRules(bookId))
        {
            if (!rule.Active || rule.Side != side) continue;
            if (!itemAliases.Contains(rule.ItemCode.Trim())) continue;
            if (qty < rule.MinQty) continue;
            if (rule.ValidFrom is DateTime vf && date < vf.Date) continue;
            if (rule.ValidTo is DateTime vt && date > vt.Date) continue;

            // Party filter: null/blank applies to all; otherwise must match requested contact
            if (!string.IsNullOrWhiteSpace(rule.ContactCode))
            {
                if (contactAliases.Count == 0 || !contactAliases.Contains(rule.ContactCode.Trim()))
                    continue;
            }

            // Currency filter: null/blank matches any currency (or LCY); otherwise must match requested currency
            if (!string.IsNullOrWhiteSpace(rule.Currency))
            {
                var rc = rule.Currency.Trim().ToUpperInvariant();
                if (!rc.Equals(reqCurrency, StringComparison.OrdinalIgnoreCase))
                    continue;
            }

            var netExact = rule.UnitPrice * (100m - rule.LineDiscountPct) / 100m;
            if (bestRule == null || IsBetterRule(rule, netExact, bestRule, bestNetExact))
            {
                bestRule = rule;
                bestNetExact = netExact;
            }
        }

        decimal? bookPrice = null;
        if (item != null)
        {
            var orderSide = side == TradeSide.Sales ? OrderSide.Sales : OrderSide.Purchase;
            var bookCurKey = isLcy ? "" : reqCurrency;
            bookPrice = gl.PriceFor(orderSide, item, contact?.Id ?? 0, bookCurKey, qty, date);
        }

        // Compare tiered price rules and direct GlBook PriceLines seamlessly under the BC lowest-price principle.
        if (bestRule != null)
        {
            var bestRuleBookRounded = Money.Round(bestNetExact, decimals);
            if (bookPrice is decimal directBp && directBp < Math.Min(bestNetExact, bestRuleBookRounded))
            {
                return new PriceQuoteResult(
                    side, cleanItem, contactCode?.Trim(), qty, date, reqCurrency,
                    Matched: false, MatchedRuleId: null,
                    GrossUnitPrice: directBp, LineDiscountPct: 0m,
                    EffectiveNetUnitPrice: directBp, LineTotal: Money.Round(directBp * qty, decimals),
                    Source: "BookPriceList");
            }

            var netRounded = Math.Round(bestNetExact, Math.Max(decimals, 4), MidpointRounding.AwayFromZero);
            var lineTotal = Money.Round(bestNetExact * qty, decimals);
            return new PriceQuoteResult(
                side,
                cleanItem,
                string.IsNullOrWhiteSpace(contactCode) ? null : contactCode.Trim(),
                qty,
                date,
                reqCurrency,
                Matched: true,
                MatchedRuleId: bestRule.Id,
                GrossUnitPrice: bestRule.UnitPrice,
                LineDiscountPct: bestRule.LineDiscountPct,
                EffectiveNetUnitPrice: netRounded,
                LineTotal: lineTotal,
                Source: $"TieredPriceRule #{bestRule.Id}");
        }

        // Fallback to GlBook's built-in PriceLines, then Item card
        if (item != null)
        {
            if (bookPrice is decimal bp)
            {
                return new PriceQuoteResult(
                    side, cleanItem, contactCode?.Trim(), qty, date, reqCurrency,
                    Matched: false, MatchedRuleId: null,
                    GrossUnitPrice: bp, LineDiscountPct: 0m,
                    EffectiveNetUnitPrice: bp, LineTotal: Money.Round(bp * qty, decimals),
                    Source: "BookPriceList");
            }

            // The list price and standard cost are in local currency: when quoting in a foreign currency they are converted into the quote currency by that day's rate in the rate table.
            var cardLcy = side == TradeSide.Sales ? gl.EffectivePrice(item) : item.StandardCost;
            var cardPrice = isLcy ? cardLcy : gl.LcyPriceIn(cardLcy, reqCurrency, date);
            return new PriceQuoteResult(
                side, cleanItem, contactCode?.Trim(), qty, date, reqCurrency,
                Matched: false, MatchedRuleId: null,
                GrossUnitPrice: cardPrice, LineDiscountPct: 0m,
                EffectiveNetUnitPrice: cardPrice, LineTotal: Money.Round(cardPrice * qty, decimals),
                Source: "ItemCard");
        }

        return new PriceQuoteResult(
            side, cleanItem, contactCode?.Trim(), qty, date, reqCurrency,
            Matched: false, MatchedRuleId: null,
            GrossUnitPrice: 0m, LineDiscountPct: 0m,
            EffectiveNetUnitPrice: 0m, LineTotal: 0m,
            Source: "None");
    }

    static bool IsBetterRule(TieredPriceRule cand, decimal candNet, TieredPriceRule best, decimal bestNet)
    {
        // Primary criterion: lowest effective net unit price across eligible rules
        if (candNet != bestNet)
            return candNet < bestNet;

        // Tie-breakers: exact currency > higher priority > specific contact > higher MinQty > lower Id
        var candCur = !string.IsNullOrWhiteSpace(cand.Currency);
        var bestCur = !string.IsNullOrWhiteSpace(best.Currency);
        if (candCur != bestCur)
            return candCur;

        if (cand.Priority != best.Priority)
            return cand.Priority > best.Priority;

        var candContact = !string.IsNullOrWhiteSpace(cand.ContactCode);
        var bestContact = !string.IsNullOrWhiteSpace(best.ContactCode);
        if (candContact != bestContact)
            return candContact;

        if (cand.MinQty != best.MinQty)
            return cand.MinQty > best.MinQty;

        return cand.Id < best.Id;
    }

    // ============================================================
    // 5. Copy Posted Document (with optional Credit Memo sign flip)
    // ============================================================

    public CopyDocResult CopyPostedDocument(Caller c, CopyDocReq req) =>
        exec.Write(c, TradeOrGlWrite(c), ApprovalRequirement.Exempt(L.T("Copying posted documents keeps the original no-approval behavior")), AuditAction.TradeDocumentCopied, gl =>
    {
        var bookId = c.BookId;
        var sourceNo = AccessControlService.NormalizeRequired(req.SourceDocNo, L.T("Source document no."));
        var targetDate = req.TargetDate.Date;

        GlDoc newDoc;
        GlKind srcKind;

        lock (_opLock)
        {
            {
                var src = gl.Doc(sourceNo)
                    ?? throw new NotFoundDomainException(L.T("Document not found: {0}", sourceNo));
                if (!src.Posted)
                    throw new ArgumentException(L.T("Document {0} is not posted; a posted document cannot be copied", src.No));

                srcKind = src.Kind;
                if (!string.IsNullOrWhiteSpace(req.ReasonCode) &&
                    gl.M.ReasonCodes.All(x => !x.Code.Equals(req.ReasonCode.Trim(), StringComparison.OrdinalIgnoreCase)))
                    throw new ArgumentException(L.T("Reason code not found: {0}", req.ReasonCode));
                var reasonCode = string.IsNullOrWhiteSpace(req.ReasonCode) ? src.ReasonCode : req.ReasonCode.Trim();

                if (req.ReverseSignForCreditMemo &&
                    src.Kind is GlKind.SalesInvoice or GlKind.PurchaseInvoice or GlKind.PurchaseReceipt &&
                    string.IsNullOrWhiteSpace(req.TargetContactCode))
                {
                    // Use GlBook's native Correction builder so credit memo links cleanly to original revenue/COGS/ILE lines
                    var cm = gl.Correction(src, targetDate);
                    cm.Correction = req.RedInkCorrection;
                    cm.ReasonCode = reasonCode;
                    cm.ExtDocNo = req.ExternalDocNo?.Trim() ?? "";
                    cm.Origin = L.T("Copy document (reversal) {0}", src.No);
                    if (gl.Post(cm) is { } err)
                    {
                        gl.Docs.Remove(cm);
                        throw new ArgumentException(err);
                    }
                    newDoc = cm;
                }
                else
                {
                    newDoc = CopyViaDocReq(gl, bookId, src, targetDate, req, reasonCode);
                }
            }
        }

        return Snapshot.Copy(new CopyDocResult(sourceNo, srcKind, req.ReverseSignForCreditMemo, newDoc));
    }, r => $"{r.SourceDocNo} → {r.NewDocument.No}");

    GlDoc CopyViaDocReq(GlBook gl, int bookId, GlDoc src, DateTime targetDate, CopyDocReq req, string? reasonCode)
    {
        var m = gl.M;
        if (src.Kind == GlKind.Journal)
        {
            var jLines = new List<LineReq>(src.Lines.Count);
            foreach (var l in src.Lines)
            {
                var debit = req.ReverseSignForCreditMemo ? l.Credit : l.Debit;
                var credit = req.ReverseSignForCreditMemo ? l.Debit : l.Credit;
                var memo = string.IsNullOrWhiteSpace(l.Memo)
                    ? L.T("Copied from {0}", src.No)
                    : L.T("{0} (copied from {1})", l.Memo, src.No);
                var taxCodes = l.TaxIds.Count > 0
                    ? l.TaxIds.Select(id => m.Tax(id)?.Code).Where(c => c != null).Cast<string>().ToList()
                    : null;
                var genPostingType = l.VatPostingType switch
                {
                    VatEntryType.Sale => "sale",
                    VatEntryType.Purchase => "purchase",
                    _ => null
                };

                if (l.BankAccountId != 0 || !string.IsNullOrWhiteSpace(l.BankCode))
                {
                    var bankCode = l.BankCode ?? m.BankById(l.BankAccountId)?.Code
                        ?? throw new ArgumentException(L.T("The bank account #{0} of the original document was not found", l.BankAccountId));
                    jLines.Add(new LineReq(null, 0, 0, null, null, debit, credit, memo,
                        Dept: l.Dept, Project: l.Project, Bank: bankCode));
                }
                else
                {
                    var accCode = m.Code(l.AccountId)
                        ?? throw new ArgumentException(L.T("The account #{0} of the original document was not found", l.AccountId));
                    jLines.Add(new LineReq(null, 0, 0, null, accCode, debit, credit, memo,
                        Dept: l.Dept, Project: l.Project, Taxes: taxCodes,
                        VatBaseAmount: l.VatBaseOnLine, GenPostingType: genPostingType));
                }
            }

            var jDoc = GlOps.Post(gl, new DocReq(
                "manual", targetDate, null, null, null, jLines,
                Dept: src.Dept, Project: src.Project, ReasonCode: reasonCode,
                ExternalDocNo: req.ExternalDocNo?.Trim()));
            jDoc.Origin = req.ReverseSignForCreditMemo ? L.T("Copy voucher (opposite direction) {0}", src.No) : L.T("Copy voucher {0}", src.No);
            return jDoc;
        }

        if (src.Kind == GlKind.Adjustment)
        {
            var locName = ResolveLocationName(m, req.LocationCode) ?? m.LocName(src.LocationId);
            var adjLines = src.Lines.Select(l =>
            {
                var item = m.ItemById(l.ItemId) ?? throw new ArgumentException(L.T("Item #{0} not found", l.ItemId));
                var qty = req.ReverseSignForCreditMemo ? -l.Qty : l.Qty;
                return new LineReq(item.Name, qty, 0, null, null, 0, 0, L.T("Copied from {0}", src.No),
                    Dept: l.Dept, Project: l.Project, Lot: l.LotNo, Serial: l.SerialNo, Expiry: l.Expiry,
                    CostAmount: qty > 0 ? l.CostAmount : null);
            }).ToList();

            var adjDoc = GlOps.Post(gl, new DocReq(
                "adjustment", targetDate, null, string.IsNullOrEmpty(locName) ? null : locName, null, adjLines,
                Dept: src.Dept, Project: src.Project, ReasonCode: reasonCode));
            adjDoc.Origin = L.T("Copy adjustment document {0}", src.No);
            return adjDoc;
        }

        if (src.Kind == GlKind.Transfer)
        {
            var fromLoc = req.ReverseSignForCreditMemo ? m.LocName(src.ToLocationId) : m.LocName(src.LocationId);
            var toLoc = req.ReverseSignForCreditMemo ? m.LocName(src.LocationId) : m.LocName(src.ToLocationId);
            var trLines = src.Lines.Select(l =>
            {
                var item = m.ItemById(l.ItemId) ?? throw new ArgumentException(L.T("Item #{0} not found", l.ItemId));
                return new LineReq(item.Name, l.Qty, 0, null, null, 0, 0, L.T("Copied from {0}", src.No),
                    Dept: l.Dept, Project: l.Project, Lot: l.LotNo, Serial: l.SerialNo, Expiry: l.Expiry);
            }).ToList();

            var trDoc = GlOps.Post(gl, new DocReq(
                "transfer", targetDate, null, fromLoc, toLoc, trLines,
                Dept: src.Dept, Project: src.Project, ReasonCode: reasonCode));
            trDoc.Origin = L.T("Copy transfer order {0}", src.No);
            return trDoc;
        }

        // Trade item documents: SalesInvoice, PurchaseInvoice, SalesCreditMemo, PurchaseCreditMemo, PurchaseReceipt
        if (src.Lines.Any(l => l.ChargeNo != null))
            throw new ArgumentException(L.T("Copying documents that contain item charge lines is not supported yet"));

        var isSales = src.Kind is GlKind.SalesInvoice or GlKind.SalesCreditMemo;
        var tradeSide = isSales ? TradeSide.Sales : TradeSide.Purchase;
        var docType = src.Kind switch
        {
            GlKind.PurchaseReceipt => "receipt",
            GlKind.SalesInvoice or GlKind.SalesCreditMemo => "sale",
            _ => "purchase"
        };

        var contact = !string.IsNullOrWhiteSpace(req.TargetContactCode)
            ? ResolveContact(m, req.TargetContactCode, tradeSide)
            : m.ContactById(src.ContactId) ?? throw new ArgumentException(L.T("The customer/vendor #{0} of the original document was not found", src.ContactId));

        var loc = ResolveLocationName(m, req.LocationCode) ?? m.LocName(src.LocationId);
        var currency = req.CurrencyCode != null
            ? NormalizeBookCurrency(gl, req.CurrencyCode)
            : src.Currency;
        var quoteCurrency = string.IsNullOrEmpty(currency) ? m.Company.Currency : currency;

        var tradeLines = new List<LineReq>(src.Lines.Count);
        foreach (var l in src.Lines)
        {
            var item = m.ItemById(l.ItemId) ?? throw new ArgumentException(L.T("Item #{0} not found", l.ItemId));
            var price = l.Price;
            if (req.RecalculatePrices)
            {
                var quote = ResolveBestPriceCore(
                    gl, bookId, tradeSide,
                    string.IsNullOrWhiteSpace(item.No) ? item.Name : item.No,
                    string.IsNullOrWhiteSpace(contact.Code) ? contact.Name : contact.Code,
                    Math.Abs(l.Qty), targetDate, quoteCurrency);
                if (quote.EffectiveNetUnitPrice > 0m)
                    price = quote.EffectiveNetUnitPrice;
            }

            var taxCodes = l.TaxIds.Count > 0
                ? l.TaxIds.Select(id => m.Tax(id)?.Code).Where(c => c != null).Cast<string>().ToList()
                : null;

            tradeLines.Add(new LineReq(
                item.Name, Math.Abs(l.Qty), price, null, null, 0, 0, L.T("Copied from {0}", src.No),
                Dept: l.Dept, Project: l.Project,
                Lot: l.LotNo, Serial: l.SerialNo, Expiry: l.Expiry,
                Taxes: taxCodes, VatBaseAmount: l.VatBase));
        }

        var copied = GlOps.Post(gl, new DocReq(
            docType,
            targetDate,
            contact.Name,
            string.IsNullOrEmpty(loc) ? null : loc,
            null,
            tradeLines,
            Dept: src.Dept,
            Project: src.Project,
            ReasonCode: reasonCode,
            CurrencyCode: currency,
            ExternalDocNo: req.ExternalDocNo?.Trim() ?? (isSales ? (string.IsNullOrEmpty(src.ExtDocNo) ? null : src.ExtDocNo) : null)));
        copied.Origin = L.T("Copy document {0}", src.No);
        return copied;
    }

    // ============================================================
    // 6. Undo Uninvoiced Fulfillment
    // ============================================================

    public IReadOnlyList<FulfillmentUndoRecord> ListFulfillmentUndos(Caller c, string? orderNo = null) =>
        exec.Read(c, Permissions.TradeRead, gl => Snapshot.CopyAll(store.ListFulfillmentUndos(c.BookId, orderNo)));

    public UndoFulfillmentResult UndoFulfillment(Caller c, UndoFulfillmentReq req) =>
        exec.Write(c, Permissions.TradeWrite, ApprovalRequirement.Exempt(L.T("Voucher reversal")), AuditAction.TradeFulfillmentUndone, gl =>
    {
        var bookId = c.BookId;
        var orderNo = AccessControlService.NormalizeRequired(req.OrderNo, L.T("Order no."));
        if (req.LineNo <= 0)
            throw new ArgumentException(L.T("The order line no. (LineNo) must be greater than 0"));

        var postingDate = (req.PostingDate ?? exec.TodayInBook(bookId)).Date;

        FulfillmentUndoRecord record;
        TradeOrder order;
        GlDoc? compensatingDoc = null;

        lock (_opLock)
        {
            {
                order = gl.M.Orders.ByNo(orderNo, true)
                    ?? throw new NotFoundDomainException(L.T("Order not found: {0}", orderNo));

                var line = order.Lines.FirstOrDefault(l => l.LineNo == req.LineNo)
                    ?? throw new NotFoundDomainException(L.T("Order {0} has no line {1}", order.No, req.LineNo));

                var uninvoicedDelivered = line.QtyDelivered - line.QtyInvoiced;
                if (order.Side == OrderSide.Sales && line.Shipments.All(sh => sh.Qty <= sh.QtyInvoiced))
                    throw new ValidationDomainException(
                        L.T("Sales order {0} line {1} has no uninvoiced sales shipment to undo; invoiced sales must be returned with a partial credit memo (POST /api/documents/{{{{no}}}}/partial-return)", order.No, line.LineNo));

                if (uninvoicedDelivered <= 0m)
                    throw new ArgumentException(L.T("Order {0} line {1} has no fulfilled but uninvoiced quantity to undo (fulfilled={2:0.####}, invoiced={3:0.####})", order.No, line.LineNo, line.QtyDelivered, line.QtyInvoiced));

                var qtyToUndo = req.Qty ?? uninvoicedDelivered;
                if (qtyToUndo <= 0m)
                    throw new ArgumentException(L.T("The quantity to undo (Qty) must be greater than 0"));
                if (qtyToUndo > uninvoicedDelivered)
                    throw new ArgumentException(L.T("The quantity to undo {0:0.####} exceeds the fulfilled uninvoiced quantity {1:0.####}", qtyToUndo, uninvoicedDelivered));

                var item = gl.M.ItemById(line.ItemId)
                    ?? throw new NotFoundDomainException(L.T("The item linked to the order line does not exist: #{0}", line.ItemId));
                var itemCode = string.IsNullOrWhiteSpace(item.No) ? item.Name : item.No;
                var reasonText = string.IsNullOrWhiteSpace(req.Reason)
                    ? L.T("Undo fulfillment of order {0} line {1}", order.No, line.LineNo)
                    : req.Reason.Trim();

                string? validReasonCode = null;
                if (!string.IsNullOrWhiteSpace(req.ReasonCode))
                {
                    var rc = req.ReasonCode.Trim();
                    if (gl.M.ReasonCodes.All(x => !x.Code.Equals(rc, StringComparison.OrdinalIgnoreCase)))
                        throw new ArgumentException(L.T("Reason code not found: {0}", rc));
                    validReasonCode = rc;
                }

                var orderSnap = JsonSerializer.Serialize(order);
                try
                {
                    if (order.Side == OrderSide.Purchase)
                    {
                        var plan = new List<(string DocNo, int LineNo, decimal Take)>();
                        var remaining = qtyToUndo;
                        for (var i = line.Receipts.Count - 1; i >= 0 && remaining > 0m; i--)
                        {
                            var rc = line.Receipts[i];
                            var openRc = rc.Qty - rc.QtyInvoiced;
                            if (openRc <= 0m) continue;
                            var take = Math.Min(remaining, openRc);
                            plan.Add((rc.DocNo, rc.LineNo, take));
                            remaining -= take;
                        }

                        if (plan.Count == 0 || remaining > 0m)
                            throw new ValidationDomainException(
                                L.T("Purchase order {0} line {1} has not enough uninvoiced purchase receipt lines to undo (unmatched quantity={2:0.####})", order.No, line.LineNo, remaining));

                        compensatingDoc = gl.Atomic(() =>
                        {
                            GlDoc? lastDoc = null;
                            foreach (var (docNo, rcLineNo, take) in plan)
                            {
                                lastDoc = OrderOps.UndoReceiptLines(
                                    gl,
                                    docNo,
                                    new UndoLinesReq(postingDate, [new(rcLineNo, take)], validReasonCode));
                            }
                            return lastDoc;
                        });
                    }
                    else
                    {
                        var plan = new List<(string DocNo, int LineNo, decimal Take)>();
                        var remaining = qtyToUndo;
                        for (var i = line.Shipments.Count - 1; i >= 0 && remaining > 0m; i--)
                        {
                            var sh = line.Shipments[i];
                            var openSh = sh.Qty - sh.QtyInvoiced;
                            if (openSh <= 0m) continue;
                            var take = Math.Min(remaining, openSh);
                            plan.Add((sh.DocNo, sh.LineNo, take));
                            remaining -= take;
                        }

                        if (plan.Count == 0 || remaining > 0m)
                            throw new ValidationDomainException(
                                L.T("Sales order {0} line {1} has no uninvoiced sales shipment to undo; invoiced sales must be returned with a partial credit memo (POST /api/documents/{{{{no}}}}/partial-return)", order.No, line.LineNo));

                        compensatingDoc = gl.Atomic(() =>
                        {
                            GlDoc? lastDoc = null;
                            foreach (var (docNo, shLineNo, take) in plan)
                            {
                                lastDoc = OrderOps.UndoShipment(
                                    gl,
                                    docNo,
                                    new UndoLinesReq(postingDate, [new(shLineNo, take)], validReasonCode));
                            }
                            return lastDoc;
                        });
                    }
                }
                catch
                {
                    RestoreOrderSnapshot(order, orderSnap);
                    throw;
                }

                record = store.AddFulfillmentUndo(new FulfillmentUndoRecord
                {
                    BookId = bookId,
                    Side = order.Side == OrderSide.Sales ? TradeSide.Sales : TradeSide.Purchase,
                    OrderNo = order.No,
                    LineNo = line.LineNo,
                    ItemCode = itemCode,
                    QtyUndone = qtyToUndo,
                    CompensatingDocNo = compensatingDoc?.No,
                    Reason = reasonText,
                    UndoneAtUtc = DateTime.UtcNow,
                    ActorUserId = c.UserId
                });
            }
        }

        return Snapshot.Copy(new UndoFulfillmentResult(record, order, compensatingDoc));
    }, r => $"{r.Record.OrderNo}#L{r.Record.LineNo}");

    // ============================================================
    // Shared Parsing, Resolution & Synchronization Helpers
    // ============================================================

    public static TradeSide ParseSide(string raw) => L.Norm(raw?.Trim().ToLowerInvariant()) switch
    {
        "sales" or "sale" or "Sales" => TradeSide.Sales,
        "purchase" or "purch" or "Purchases" => TradeSide.Purchase,
        _ => throw new ArgumentException(L.T("Invalid trade direction: {0} (available: Sales / Purchase)", raw))
    };

    static BlanketOrderStatus ParseBlanketStatus(string raw) => L.Norm(raw.Trim().ToLowerInvariant()) switch
    {
        "open" or "Period open" => BlanketOrderStatus.Open,
        "released" or "Released (alias)" => BlanketOrderStatus.Released,
        "closed" or "Closed (alias)" => BlanketOrderStatus.Closed,
        _ => throw new ArgumentException(L.T("Invalid blanket order status: {0} (available: Open / Released / Closed)", raw))
    };

    static RequisitionStatus ParseRequisitionStatus(string raw) => L.Norm(raw.Trim().ToLowerInvariant()) switch
    {
        "draft" or "Draft" => RequisitionStatus.Draft,
        "submitted" or "Submitted" => RequisitionStatus.Submitted,
        "approved" or "Approved" => RequisitionStatus.Approved,
        "converted" or "Converted" => RequisitionStatus.Converted,
        "rejected" or "Rejected" => RequisitionStatus.Rejected,
        _ => throw new ArgumentException(L.T("Invalid purchase requisition status: {0} (available: Draft / Submitted / Approved / Converted / Rejected)", raw))
    };

    static DropShipmentStatus ParseDropShipmentStatus(string raw) => L.Norm(raw.Trim().ToLowerInvariant()) switch
    {
        "linked" or "Linked" => DropShipmentStatus.Linked,
        "fulfilled" or "Fulfilled" => DropShipmentStatus.Fulfilled,
        _ => throw new ArgumentException(L.T("Invalid drop shipment status: {0} (available: Linked / Fulfilled)", raw))
    };

    static string SideLabel(TradeSide side) => side == TradeSide.Sales ? L.T("Sales") : L.T("Purchases");

    /// What this service still holds that uses a feature: unclosed blanket orders, requisitions not yet converted or
    /// rejected, drop shipments not yet fulfilled. Price rules show up in the book's own price lines.
    public List<string> TradeFeatureUse(int bookId, TradeFeature f) => f switch
    {
        TradeFeature.BlanketOrders => FeatureSwitches.Few(store.ListBlanketOrders(bookId)
            .Where(b => b.Status != BlanketOrderStatus.Closed).Select(b => L.T("Unclosed blanket order {0}", b.No))),
        TradeFeature.Requisitions => FeatureSwitches.Few(store.ListRequisitions(bookId)
            .Where(r => r.Status is RequisitionStatus.Draft or RequisitionStatus.Submitted or RequisitionStatus.Approved)
            .Select(r => L.T("Unfinished purchase requisition {0}", r.No))),
        TradeFeature.DropShipment => FeatureSwitches.Few(store.ListDropShipments(bookId)
            .Where(d => d.Status == DropShipmentStatus.Linked).Select(d => L.T("Unfinished drop shipment {0}/{1}", d.SalesOrderNo, d.PurchaseOrderNo))),
        _ => []
    };

    /// Copy document: either trade write permission or G/L posting permission is enough; when the caller has neither, the error is for trade write permission.
    string TradeOrGlWrite(Caller c) =>
        !access.HasPermission(c.UserId, c.BookId, Permissions.TradeWrite) &&
        access.HasPermission(c.UserId, c.BookId, Permissions.GlPost)
            ? Permissions.GlPost
            : Permissions.TradeWrite;

    string GenerateNextBlanketNo(int bookId)
    {
        var max = 0;
        foreach (var bo in store.ListBlanketOrders(bookId))
        {
            if (bo.No.StartsWith("BLK-", StringComparison.OrdinalIgnoreCase) &&
                int.TryParse(bo.No[4..], out var n) && n > max)
                max = n;
        }
        return $"BLK-{max + 1:0000}";
    }

    string GenerateNextRequisitionNo(int bookId)
    {
        var max = 0;
        foreach (var pr in store.ListRequisitions(bookId))
        {
            if (pr.No.StartsWith("REQ-", StringComparison.OrdinalIgnoreCase) &&
                int.TryParse(pr.No[4..], out var n) && n > max)
                max = n;
        }
        return $"REQ-{max + 1:0000}";
    }

    static Contact ResolveContact(BcMaster m, string codeOrName, TradeSide? requiredSide)
    {
        var key = AccessControlService.NormalizeRequired(codeOrName, requiredSide == TradeSide.Sales ? L.T("Customer") : requiredSide == TradeSide.Purchase ? L.T("Vendor") : L.T("Customer/vendor"));
        var c = TryResolveContact(m, key)
            ?? throw new ArgumentException(L.T("{0} not found: {1}", (requiredSide == TradeSide.Sales ? L.T("Customer") : requiredSide == TradeSide.Purchase ? L.T("Vendor") : L.T("Customer/vendor")), key));

        if (requiredSide == TradeSide.Sales && !c.IsCustomer)
            throw new ArgumentException(L.T("{0} ({1}) is not a customer", c.Name, c.Code));
        if (requiredSide == TradeSide.Purchase && !c.IsVendor)
            throw new ArgumentException(L.T("{0} ({1}) is not a vendor", c.Name, c.Code));
        return c;
    }

    static Contact? TryResolveContact(BcMaster m, string key) =>
        m.Contacts.ByCodeIgnoreCase(key)
        ?? m.Contacts.ScanAll().FirstOrDefault(c => c.Cust.No.Equals(key, StringComparison.OrdinalIgnoreCase) || c.Vend.No.Equals(key, StringComparison.OrdinalIgnoreCase))
        ?? m.Contacts.ByNameIgnoreCase(key)
        ?? m.Contacts.ScanAll().FirstOrDefault(c => c.Name.Contains(key, StringComparison.OrdinalIgnoreCase));

    static Item ResolveItem(BcMaster m, string codeOrName)
    {
        var key = AccessControlService.NormalizeRequired(codeOrName, L.T("Item"));
        return TryResolveItem(m, key)
            ?? throw new ArgumentException(L.T("Item not found: {0}", key));
    }

    static Item? TryResolveItem(BcMaster m, string key) =>
        m.Items.ByNoIgnoreCase(key)
        ?? m.ItemByName(key)
        ?? m.Items.ByNameIgnoreCase(key)
        ?? m.Items.ScanAll().FirstOrDefault(i => i.Name.Contains(key, StringComparison.OrdinalIgnoreCase));

    static string? ResolveLocationName(BcMaster m, string? codeOrName)
    {
        if (string.IsNullOrWhiteSpace(codeOrName)) return null;
        var key = codeOrName.Trim();
        var loc = m.Locations.FirstOrDefault(l => l.Code.Equals(key, StringComparison.OrdinalIgnoreCase))
            ?? m.Locations.FirstOrDefault(l => l.Name.Equals(key, StringComparison.OrdinalIgnoreCase))
            ?? m.Locations.FirstOrDefault(l => l.Name.Contains(key, StringComparison.OrdinalIgnoreCase))
            ?? throw new ArgumentException(L.T("Warehouse not found: {0}", key));
        return loc.Name;
    }

    static string NormalizeBookCurrency(GlBook gl, string? currency)
    {
        var trimmed = currency?.Trim().ToUpperInvariant() ?? "";
        if (trimmed == "" || trimmed.Equals(gl.M.Company.Currency, StringComparison.OrdinalIgnoreCase))
            return "";
        gl.Cur(trimmed);
        return trimmed;
    }

    static string ResolveCurrencyForOrder(GlBook gl, string? requestedCurrency, string contactCurrency)
    {
        if (requestedCurrency != null)
            return NormalizeBookCurrency(gl, requestedCurrency);
        return NormalizeBookCurrency(gl, contactCurrency);
    }

    void SyncPriceLineUpsertLocked(GlBook gl, int bookId, TieredPriceRule? before, TieredPriceRule after)
    {
        var existing = TryFindSyncedPriceLineLocked(gl, bookId, before ?? after);

        if (!after.Active)
        {
            if (existing != null)
                gl.M.PriceLines.Remove(existing);
            store.RemovePriceRuleLine(bookId, after.Id);
            return;
        }

        if (!TryBuildPriceLineFields(gl, after, out var side, out var itemId, out var contactId, out var currency, out var netUnitPrice))
        {
            if (existing != null)
                gl.M.PriceLines.Remove(existing);
            store.RemovePriceRuleLine(bookId, after.Id);
            return;
        }

        if (existing != null)
        {
            existing.Side = side;
            existing.ItemId = itemId;
            existing.ContactId = contactId;
            existing.Currency = currency;
            existing.MinQty = after.MinQty;
            existing.UnitPrice = netUnitPrice;
            existing.StartDate = after.ValidFrom?.Date;
            existing.EndDate = after.ValidTo?.Date;
            store.SetPriceRuleLine(bookId, after.Id, existing.Id);
        }
        else
        {
            var created = new PriceLine
            {
                Id = gl.M.NextId(),
                Side = side,
                ItemId = itemId,
                ContactId = contactId,
                Currency = currency,
                MinQty = after.MinQty,
                UnitPrice = netUnitPrice,
                StartDate = after.ValidFrom?.Date,
                EndDate = after.ValidTo?.Date
            };
            gl.M.PriceLines.Add(created);
            store.SetPriceRuleLine(bookId, after.Id, created.Id);
        }
    }

    void SyncPriceLineDeleteLocked(GlBook gl, int bookId, TieredPriceRule rule)
    {
        var existing = TryFindSyncedPriceLineLocked(gl, bookId, rule);
        store.RemovePriceRuleLine(bookId, rule.Id);
        if (existing != null)
            gl.M.PriceLines.Remove(existing);
    }

    PriceLine? TryFindSyncedPriceLineLocked(GlBook gl, int bookId, TieredPriceRule rule)
    {
        if (store.FindPriceRuleLine(bookId, rule.Id) is int plId)
        {
            var byId = gl.M.PriceLines.ById(plId);
            if (byId != null) return byId;
        }

        if (!TryBuildPriceLineFields(gl, rule, out var side, out var itemId, out var contactId, out var currency, out var netUnitPrice))
            return null;

        return gl.M.PriceLines.LastMatching(side, itemId, contactId, currency, rule.MinQty, netUnitPrice, rule.ValidFrom?.Date, rule.ValidTo?.Date);
    }

    static bool TryBuildPriceLineFields(
        GlBook gl,
        TieredPriceRule rule,
        out OrderSide side,
        out int itemId,
        out int contactId,
        out string currency,
        out decimal netUnitPrice)
    {
        side = rule.Side == TradeSide.Sales ? OrderSide.Sales : OrderSide.Purchase;
        itemId = 0;
        contactId = 0;
        currency = "";
        netUnitPrice = 0m;

        var item = TryResolveItem(gl.M, rule.ItemCode);
        if (item == null) return false;
        itemId = item.Id;

        if (!string.IsNullOrWhiteSpace(rule.ContactCode))
        {
            var contact = TryResolveContact(gl.M, rule.ContactCode.Trim());
            if (contact == null) return false;
            contactId = contact.Id;
        }

        currency = ToPriceLineCurrency(gl, rule.Currency);
        var decimals = Math.Clamp(gl.M.Company.AmountDecimals, 0, 4);
        netUnitPrice = Money.Round(rule.UnitPrice * (100m - rule.LineDiscountPct) / 100m, decimals);
        return true;
    }

    static string ToPriceLineCurrency(GlBook gl, string? currency)
    {
        if (string.IsNullOrWhiteSpace(currency)) return "";
        var trimmed = currency.Trim().ToUpperInvariant();
        return trimmed.Equals(gl.M.Company.Currency, StringComparison.OrdinalIgnoreCase) ? "" : trimmed;
    }

    decimal ResolveDropShipUnitPrice(GlBook gl, int bookId, Item item, string customerCode, decimal qty, DateTime date, string quoteCurrency)
    {
        var quote = ResolveBestPriceCore(gl, bookId, TradeSide.Sales,
            string.IsNullOrWhiteSpace(item.No) ? item.Name : item.No, customerCode, qty, date, quoteCurrency);
        if (quote.EffectiveNetUnitPrice > 0m) return quote.EffectiveNetUnitPrice;
        return gl.EffectivePrice(item);
    }

    static void SyncOrderFulfilled(TradeOrder? order, int itemId, decimal qty, string postedDocNo)
    {
        if (order == null || order.Status != OrderStatus.Open) return;
        var remaining = qty;
        foreach (var line in order.Lines.Where(l => l.ItemId == itemId && l.Qty > l.QtyInvoiced))
        {
            if (remaining <= 0m) break;
            var open = line.Qty - line.QtyInvoiced;
            var take = Math.Min(remaining, open);
            line.QtyDelivered = Math.Min(line.Qty, line.QtyDelivered + take);
            line.QtyInvoiced += take;
            remaining -= take;
        }
        if (!order.PostedDocs.Contains(postedDocNo))
            order.PostedDocs.Add(postedDocNo);
        if (order.Lines.All(l => l.QtyInvoiced >= l.Qty))
            order.Status = OrderStatus.Completed;
    }

    static void RestoreOrderSnapshot(TradeOrder? order, string? snapshotJson)
    {
        if (order == null || snapshotJson == null) return;
        var back = JsonSerializer.Deserialize<TradeOrder>(snapshotJson);
        if (back == null) return;
        order.Lines = back.Lines;
        order.PostedDocs = back.PostedDocs;
        order.Status = back.Status;
    }
}
