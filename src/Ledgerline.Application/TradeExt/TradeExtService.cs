using System.Text.Json;
using Ledgerline.Application.Platform;
using Ledgerline.Domain.Abstractions;
using Ledgerline.Domain.Platform;
using Ledgerline.Domain.TradeExt;
using Ledgerline.Prototypes.GeneralLedger;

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
public sealed class TradeExtService(
    ITradeExtStore store,
    MultiBookManager books,
    AccessControlService access,
    IBookClock clock)
{
    readonly object _opLock = new();
    readonly Dictionary<(int BookId, int RuleId), int> _rulePriceLineIds = [];

    // ============================================================
    // 1. Blanket Orders & Call-Off Release
    // ============================================================

    public IReadOnlyList<BlanketOrder> ListBlanketOrders(
        int bookId,
        string? side = null,
        string? status = null,
        string? contactCode = null)
    {
        books.GetLiveBook(bookId);
        IEnumerable<BlanketOrder> q = store.ListBlanketOrders(bookId);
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
        return q.ToList();
    }

    public BlanketOrder GetBlanketOrder(int bookId, int blanketId)
    {
        books.GetLiveBook(bookId);
        return store.FindBlanketOrder(bookId, blanketId)
            ?? throw new NotFoundDomainException($"一揽子订单不存在：#{blanketId}");
    }

    public BlanketOrder CreateBlanketOrder(int actorUserId, int bookId, CreateBlanketOrderReq req, string? ip = null)
    {
        var actor = access.RequireActiveUser(actorUserId);
        RequireTradeWrite(actorUserId, bookId, TradeFeature.BlanketOrders);

        var side = ParseSide(req.Side);
        if (req.Lines == null || req.Lines.Count == 0)
            throw new ArgumentException("一揽子订单至少需要一行商品");
        var validFrom = req.ValidFrom.Date;
        DateTime? validTo = req.ValidTo?.Date;
        if (validTo is DateTime vt && vt < validFrom)
            throw new ArgumentException($"有效截止日期 {vt:yyyy-MM-dd} 不能早于生效日期 {validFrom:yyyy-MM-dd}");

        var gl = books.GetLiveBook(bookId);
        BlanketOrder created;
        lock (_opLock)
        {
            string canonicalContact;
            string currency;
            var lines = new List<BlanketOrderLine>(req.Lines.Count);

            lock (gl)
            {
                var contact = ResolveContact(gl.M, req.ContactCode, side);
                canonicalContact = string.IsNullOrWhiteSpace(contact.Code) ? contact.Name : contact.Code;
                currency = ResolveCurrencyForOrder(gl, req.Currency, contact.Currency);

                for (var i = 0; i < req.Lines.Count; i++)
                {
                    var lr = req.Lines[i];
                    var item = ResolveItem(gl.M, lr.ItemCode);
                    if (item.Blocked) throw new ArgumentException($"商品 {item.Name} 已冻结");
                    if (side == TradeSide.Sales && item.SalesBlocked) throw new ArgumentException($"商品 {item.Name} 已冻结销售");
                    if (side == TradeSide.Purchase && item.PurchaseBlocked) throw new ArgumentException($"商品 {item.Name} 已冻结采购");
                    if (lr.Qty <= 0m) throw new ArgumentException($"第 {i + 1} 行数量必须大于 0");
                    if (lr.UnitPrice < 0m) throw new ArgumentException($"第 {i + 1} 行单价不能为负数");
                    if (lr.DiscountPct < 0m || lr.DiscountPct > 100m)
                        throw new ArgumentException($"第 {i + 1} 行折扣率必须在 0 到 100 之间");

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
                throw new ConflictDomainException($"一揽子订单编号已存在：{no}");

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
                CreatedByUserId = actorUserId,
                CreatedAtUtc = DateTime.UtcNow
            });
        }

        access.Log(actor, bookId, "trade.blanket_created", created.No,
            $"创建{SideLabel(created.Side)}一揽子订单 {created.No}（{created.ContactCode}，{created.Lines.Count} 行）", true, ip);
        return created;
    }

    public BlanketOrder CloseBlanketOrder(int actorUserId, int bookId, int blanketId, string? ip = null)
    {
        var actor = access.RequireActiveUser(actorUserId);
        RequireTradeWrite(actorUserId, bookId);
        books.GetLiveBook(bookId);

        BlanketOrder updated;
        lock (_opLock)
        {
            var bo = store.FindBlanketOrder(bookId, blanketId)
                ?? throw new NotFoundDomainException($"一揽子订单不存在：#{blanketId}");
            if (bo.Status == BlanketOrderStatus.Closed)
                throw new ConflictDomainException($"一揽子订单 {bo.No} 已经关闭");
            bo.Status = BlanketOrderStatus.Closed;
            updated = store.UpdateBlanketOrder(bo);
        }

        access.Log(actor, bookId, "trade.blanket_closed", updated.No, $"关闭一揽子订单 {updated.No}", true, ip);
        return updated;
    }

    public ReleaseBlanketResult ReleaseToOrder(
        int actorUserId,
        int bookId,
        int blanketId,
        ReleaseBlanketReq? req = null,
        string? ip = null)
    {
        var actor = access.RequireActiveUser(actorUserId);
        RequireTradeWrite(actorUserId, bookId, TradeFeature.BlanketOrders);

        var gl = books.GetLiveBook(bookId);
        var orderDate = (req?.OrderDate ?? clock.TodayInBook(bookId)).Date;

        BlanketOrder savedBlanket;
        TradeOrder createdOrder;

        lock (_opLock)
        {
            var bo = store.FindBlanketOrder(bookId, blanketId)
                ?? throw new NotFoundDomainException($"一揽子订单不存在：#{blanketId}");

            if (bo.Status == BlanketOrderStatus.Closed)
                throw new ArgumentException($"一揽子订单 {bo.No} 已关闭，不能继续下达订单");
            if (orderDate < bo.ValidFrom.Date)
                throw new ArgumentException($"下达日期 {orderDate:yyyy-MM-dd} 早于一揽子订单生效日期 {bo.ValidFrom:yyyy-MM-dd}");
            if (bo.ValidTo is DateTime vt && orderDate > vt.Date)
                throw new ArgumentException($"一揽子订单 {bo.No} 已于 {vt:yyyy-MM-dd} 到期，不能在 {orderDate:yyyy-MM-dd} 下达");

            var picks = new List<(BlanketOrderLine Line, decimal Qty)>();
            if (req?.Lines is { Count: > 0 } requested)
            {
                var seen = new HashSet<int>();
                foreach (var r in requested)
                {
                    if (!seen.Add(r.LineNo))
                        throw new ArgumentException($"下达请求中存在重复行号：{r.LineNo}");
                    var line = bo.Lines.FirstOrDefault(l => l.LineNo == r.LineNo)
                        ?? throw new ArgumentException($"一揽子订单 {bo.No} 不存在第 {r.LineNo} 行");
                    if (r.Qty <= 0m)
                        throw new ArgumentException($"第 {r.LineNo} 行下达数量必须大于 0");
                    if (r.Qty > line.RemainingQty)
                        throw new ArgumentException($"第 {r.LineNo} 行下达数量 {r.Qty:0.####} 超过剩余可下达数量 {line.RemainingQty:0.####}");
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
                throw new ArgumentException($"一揽子订单 {bo.No} 没有可下达的剩余数量");

            lock (gl)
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

                gl.Save();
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

        access.Log(actor, bookId, "trade.blanket_released", savedBlanket.No,
            $"一揽子订单 {savedBlanket.No} 下达生成 {createdOrder.No}（状态：{savedBlanket.Status}）", true, ip);

        return new ReleaseBlanketResult(savedBlanket, createdOrder);
    }

    // ============================================================
    // 2. Purchase Requisitions & Approval / Carry-Out to PO
    // ============================================================

    public IReadOnlyList<PurchaseRequisition> ListRequisitions(
        int bookId,
        string? status = null,
        string? department = null)
    {
        books.GetLiveBook(bookId);
        IEnumerable<PurchaseRequisition> q = store.ListRequisitions(bookId);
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
        return q.ToList();
    }

    public PurchaseRequisition GetRequisition(int bookId, int requisitionId)
    {
        books.GetLiveBook(bookId);
        return store.FindRequisition(bookId, requisitionId)
            ?? throw new NotFoundDomainException($"采购申请单不存在：#{requisitionId}");
    }

    public PurchaseRequisition CreateRequisition(int actorUserId, int bookId, CreateRequisitionReq req, string? ip = null)
    {
        var actor = access.RequireActiveUser(actorUserId);
        RequireTradeWrite(actorUserId, bookId, TradeFeature.Requisitions);

        if (req.Lines == null || req.Lines.Count == 0)
            throw new ArgumentException("采购申请单至少需要一行商品");

        var gl = books.GetLiveBook(bookId);
        PurchaseRequisition created;

        lock (_opLock)
        {
            var lines = new List<RequisitionLine>(req.Lines.Count);
            lock (gl)
            {
                for (var i = 0; i < req.Lines.Count; i++)
                {
                    var lr = req.Lines[i];
                    var item = ResolveItem(gl.M, lr.ItemCode);
                    if (item.Blocked || item.PurchaseBlocked)
                        throw new ArgumentException($"商品 {item.Name} 已冻结采购");
                    if (lr.Qty <= 0m)
                        throw new ArgumentException($"第 {i + 1} 行申请数量必须大于 0");
                    if (lr.EstimatedUnitCost < 0m)
                        throw new ArgumentException($"第 {i + 1} 行预估单价不能为负数");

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
                throw new ConflictDomainException($"采购申请单号已存在：{no}");

            created = store.AddRequisition(new PurchaseRequisition
            {
                BookId = bookId,
                No = no,
                RequesterUserId = req.RequesterUserId ?? actorUserId,
                NeededByDate = req.NeededByDate.Date,
                Department = req.Department?.Trim() ?? "",
                Status = req.AutoSubmit ? RequisitionStatus.Submitted : RequisitionStatus.Draft,
                Notes = req.Notes?.Trim() ?? "",
                Lines = lines,
                ConvertedPoNos = [],
                CreatedAtUtc = DateTime.UtcNow
            });
        }

        access.Log(actor, bookId, "trade.requisition_created", created.No,
            $"创建采购申请单 {created.No}（部门：{created.Department}，{created.Lines.Count} 行）", true, ip);
        return created;
    }

    public PurchaseRequisition SubmitRequisition(int actorUserId, int bookId, int requisitionId, string? ip = null)
    {
        var actor = access.RequireActiveUser(actorUserId);
        RequireTradeWrite(actorUserId, bookId, TradeFeature.Requisitions);
        books.GetLiveBook(bookId);

        PurchaseRequisition saved;
        lock (_opLock)
        {
            var pr = store.FindRequisition(bookId, requisitionId)
                ?? throw new NotFoundDomainException($"采购申请单不存在：#{requisitionId}");
            if (pr.Status != RequisitionStatus.Draft)
                throw new ConflictDomainException($"采购申请单 {pr.No} 当前状态为 {pr.Status}，只有草稿状态可提交");
            pr.Status = RequisitionStatus.Submitted;
            saved = store.UpdateRequisition(pr);
        }

        access.Log(actor, bookId, "trade.requisition_submitted", saved.No, $"提交采购申请单 {saved.No}", true, ip);
        return saved;
    }

    public PurchaseRequisition ApproveRequisition(
        int actorUserId,
        int bookId,
        int requisitionId,
        ApproveRequisitionReq? req = null,
        string? ip = null)
    {
        var actor = access.RequireActiveUser(actorUserId);
        RequireTradeWrite(actorUserId, bookId, TradeFeature.Requisitions);
        books.GetLiveBook(bookId);

        PurchaseRequisition saved;
        lock (_opLock)
        {
            var pr = store.FindRequisition(bookId, requisitionId)
                ?? throw new NotFoundDomainException($"采购申请单不存在：#{requisitionId}");
            if (pr.Status is not (RequisitionStatus.Draft or RequisitionStatus.Submitted))
                throw new ConflictDomainException($"采购申请单 {pr.No} 当前状态为 {pr.Status}，不能审批");

            pr.Status = RequisitionStatus.Approved;
            pr.ApproverUserId = actorUserId;
            pr.ApprovedAtUtc = DateTime.UtcNow;
            pr.RejectionReason = null;
            if (!string.IsNullOrWhiteSpace(req?.Comment))
                pr.Notes = string.IsNullOrWhiteSpace(pr.Notes) ? req.Comment.Trim() : $"{pr.Notes} | 审批意见：{req.Comment.Trim()}";

            saved = store.UpdateRequisition(pr);
        }

        access.Log(actor, bookId, "trade.requisition_approved", saved.No, $"审批通过采购申请单 {saved.No}", true, ip);
        return saved;
    }

    public PurchaseRequisition RejectRequisition(
        int actorUserId,
        int bookId,
        int requisitionId,
        RejectRequisitionReq? req = null,
        string? ip = null)
    {
        var actor = access.RequireActiveUser(actorUserId);
        RequireTradeWrite(actorUserId, bookId);
        books.GetLiveBook(bookId);

        PurchaseRequisition saved;
        lock (_opLock)
        {
            var pr = store.FindRequisition(bookId, requisitionId)
                ?? throw new NotFoundDomainException($"采购申请单不存在：#{requisitionId}");
            if (pr.Status == RequisitionStatus.Converted)
                throw new ConflictDomainException($"采购申请单 {pr.No} 已转采购订单，不能驳回");
            if (pr.Status == RequisitionStatus.Rejected)
                throw new ConflictDomainException($"采购申请单 {pr.No} 已被驳回");

            pr.Status = RequisitionStatus.Rejected;
            pr.ApproverUserId = actorUserId;
            pr.RejectionReason = string.IsNullOrWhiteSpace(req?.Reason) ? "已驳回" : req.Reason.Trim();
            saved = store.UpdateRequisition(pr);
        }

        access.Log(actor, bookId, "trade.requisition_rejected", saved.No,
            $"驳回采购申请单 {saved.No}：{saved.RejectionReason}", true, ip);
        return saved;
    }

    public ConvertRequisitionResult ConvertToPurchaseOrder(
        int actorUserId,
        int bookId,
        int requisitionId,
        ConvertRequisitionReq? req = null,
        string? ip = null)
    {
        var actor = access.RequireActiveUser(actorUserId);
        RequireTradeWrite(actorUserId, bookId, TradeFeature.Requisitions);

        var gl = books.GetLiveBook(bookId);
        var orderDate = (req?.OrderDate ?? clock.TodayInBook(bookId)).Date;

        PurchaseRequisition savedPr;
        var createdOrders = new List<TradeOrder>();

        lock (_opLock)
        {
            var pr = store.FindRequisition(bookId, requisitionId)
                ?? throw new NotFoundDomainException($"采购申请单不存在：#{requisitionId}");

            if (pr.Status != RequisitionStatus.Approved)
                throw new ArgumentException($"采购申请单 {pr.No} 状态为 {pr.Status}，必须先审批通过（Approved）后才能转采购订单");

            var selectedLines = new List<RequisitionLine>();
            if (req?.LineNos is { Count: > 0 } wanted)
            {
                var set = wanted.ToHashSet();
                foreach (var lno in set)
                {
                    var line = pr.Lines.FirstOrDefault(l => l.LineNo == lno)
                        ?? throw new ArgumentException($"采购申请单 {pr.No} 不存在第 {lno} 行");
                    if (!string.IsNullOrEmpty(line.ConvertedPoNo))
                        throw new ConflictDomainException($"第 {lno} 行已转换为采购订单 {line.ConvertedPoNo}");
                    selectedLines.Add(line);
                }
            }
            else
            {
                selectedLines = pr.Lines.Where(l => string.IsNullOrEmpty(l.ConvertedPoNo)).ToList();
            }

            if (selectedLines.Count == 0)
                throw new ArgumentException($"采购申请单 {pr.No} 没有待转换的申请行");

            lock (gl)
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
                        throw new ArgumentException($"采购申请单 {pr.No} 第 {line.LineNo} 行未指定供应商，请在行上填写 PreferredVendorCode 或在转换请求中指定 VendorCodeOverride");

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

                    gl.Save();
                }
                catch
                {
                    // Roll back any partially created POs if a later group fails
                    if (gl.M.Orders.Count > ordersBefore)
                        gl.M.Orders.RemoveRange(ordersBefore, gl.M.Orders.Count - ordersBefore);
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

        access.Log(actor, bookId, "trade.requisition_converted", savedPr.No,
            $"采购申请单 {savedPr.No} 转为采购订单：{string.Join(", ", createdOrders.Select(o => o.No))}", true, ip);

        return new ConvertRequisitionResult(savedPr, createdOrders);
    }

    // ============================================================
    // 3. Drop Shipments & Back-to-Back Fulfillment Posting
    // ============================================================

    public IReadOnlyList<DropShipmentLink> ListDropShipments(int bookId, string? status = null)
    {
        books.GetLiveBook(bookId);
        IEnumerable<DropShipmentLink> q = store.ListDropShipments(bookId);
        if (!string.IsNullOrWhiteSpace(status))
        {
            var st = ParseDropShipmentStatus(status);
            q = q.Where(d => d.Status == st);
        }
        return q.ToList();
    }

    public DropShipmentLink GetDropShipment(int bookId, int linkId)
    {
        books.GetLiveBook(bookId);
        return store.FindDropShipment(bookId, linkId)
            ?? throw new NotFoundDomainException($"直发关联记录不存在：#{linkId}");
    }

    public DropShipmentLink CreateDropShipment(int actorUserId, int bookId, CreateDropShipmentReq req, string? ip = null)
    {
        var actor = access.RequireActiveUser(actorUserId);
        RequireTradeWrite(actorUserId, bookId, TradeFeature.DropShipment);

        if (req.Qty <= 0m)
            throw new ArgumentException("直发数量必须大于 0");
        if (req.UnitCost is decimal uc && uc < 0m)
            throw new ArgumentException("采购单位成本不能为负数");
        if (req.UnitPrice is decimal up && up < 0m)
            throw new ArgumentException("销售单价不能为负数");

        var gl = books.GetLiveBook(bookId);
        var orderDate = (req.OrderDate ?? clock.TodayInBook(bookId)).Date;

        DropShipmentLink created;
        lock (_opLock)
        {
            string soNo, poNo, custCode, vendCode, itemCode, currency;
            decimal resolvedCost, resolvedPrice;

            lock (gl)
            {
                var customer = ResolveContact(gl.M, req.CustomerCode, TradeSide.Sales);
                var vendor = ResolveContact(gl.M, req.VendorCode, TradeSide.Purchase);
                var item = ResolveItem(gl.M, req.ItemCode);
                if (item.Blocked || item.SalesBlocked || item.PurchaseBlocked)
                    throw new ArgumentException($"商品 {item.Name} 已冻结，无法建立直发关联");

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
                        var existingSo = gl.M.Orders.FirstOrDefault(o => o.No.Equals(soNo, StringComparison.OrdinalIgnoreCase));
                        if (existingSo != null && existingSo.Side != OrderSide.Sales)
                            throw new ArgumentException($"{soNo} 不是销售订单");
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
                        var existingPo = gl.M.Orders.FirstOrDefault(o => o.No.Equals(poNo, StringComparison.OrdinalIgnoreCase));
                        if (existingPo != null && existingPo.Side != OrderSide.Purchase)
                            throw new ArgumentException($"{poNo} 不是采购订单");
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

                    if (gl.M.Orders.Count > ordersBefore)
                        gl.Save();
                }
                catch
                {
                    if (gl.M.Orders.Count > ordersBefore)
                        gl.M.Orders.RemoveRange(ordersBefore, gl.M.Orders.Count - ordersBefore);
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
                CreatedByUserId = actorUserId,
                CreatedAtUtc = DateTime.UtcNow
            });
        }

        access.Log(actor, bookId, "trade.dropship_created", $"DS-{created.Id:0000}",
            $"建立直发关联 {created.SalesOrderNo} <-> {created.PurchaseOrderNo}（商品 {created.ItemCode} × {created.Qty:0.####}）", true, ip);
        return created;
    }

    public FulfillDropShipmentResult FulfillDropShipment(
        int actorUserId,
        int bookId,
        int linkId,
        FulfillDropShipmentReq? req = null,
        string? ip = null)
    {
        var actor = access.RequireActiveUser(actorUserId);
        RequireTradeWrite(actorUserId, bookId, TradeFeature.DropShipment);

        var gl = books.GetLiveBook(bookId);
        var postingDate = (req?.PostingDate ?? clock.TodayInBook(bookId)).Date;

        DropShipmentLink savedLink;
        GlDoc purchaseDoc;
        GlDoc salesDoc;

        lock (_opLock)
        {
            var link = store.FindDropShipment(bookId, linkId)
                ?? throw new NotFoundDomainException($"直发关联记录不存在：#{linkId}");

            if (link.Status == DropShipmentStatus.Fulfilled)
                throw new ConflictDomainException($"直发关联 DS-{link.Id:0000} 已完成履约过账（采购单 {link.PostedPurchaseDocNo} / 销售单 {link.PostedSalesDocNo}）");

            lock (gl)
            {
                var customer = ResolveContact(gl.M, link.CustomerCode, TradeSide.Sales);
                var vendor = ResolveContact(gl.M, link.VendorCode, TradeSide.Purchase);
                var item = ResolveItem(gl.M, link.ItemCode);
                var locName = ResolveLocationName(gl.M, req?.LocationCode ?? link.LocationCode);
                var currency = NormalizeBookCurrency(gl, link.Currency);

                // Snapshot matching orders so any rollback restores order quantities too
                var poOrder = gl.M.Orders.FirstOrDefault(o => o.Side == OrderSide.Purchase && o.No.Equals(link.PurchaseOrderNo, StringComparison.OrdinalIgnoreCase));
                var soOrder = gl.M.Orders.FirstOrDefault(o => o.Side == OrderSide.Sales && o.No.Equals(link.SalesOrderNo, StringComparison.OrdinalIgnoreCase));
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
                                $"直发采购 DS-{link.Id:0000}（{link.PurchaseOrderNo} → {link.SalesOrderNo}）")],
                            CurrencyCode: currency,
                            ExternalDocNo: req?.VendorExternalDocNo ?? link.PurchaseOrderNo));
                        pDoc.Origin = $"直发采购 DS-{link.Id:0000}";

                        var sDoc = GlOps.Post(gl, new DocReq(
                            "sale",
                            postingDate,
                            customer.Name,
                            locName,
                            null,
                            [new LineReq(item.Name, link.Qty, link.UnitPrice, null, null, 0, 0,
                                $"直发销售 DS-{link.Id:0000}（{link.SalesOrderNo} ← {link.PurchaseOrderNo}）")],
                            CurrencyCode: currency,
                            ExternalDocNo: req?.CustomerExternalDocNo ?? link.SalesOrderNo));
                        sDoc.Origin = $"直发销售 DS-{link.Id:0000}";

                        // Keep linked TradeOrder progress synchronized if real orders exist in GlBook
                        SyncOrderFulfilled(poOrder, item.Id, link.Qty, pDoc.No);
                        SyncOrderFulfilled(soOrder, item.Id, link.Qty, sDoc.No);

                        return (pDoc, sDoc);
                    });

                    gl.Save();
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

        access.Log(actor, bookId, "trade.dropship_fulfilled", $"DS-{savedLink.Id:0000}",
            $"直发背靠背过账完成：采购 {purchaseDoc.No} / 销售 {salesDoc.No}", true, ip);

        return new FulfillDropShipmentResult(savedLink, purchaseDoc, salesDoc);
    }

    // ============================================================
    // 4. Tiered Pricing Rules & Best-Price Resolution
    // ============================================================

    public IReadOnlyList<TieredPriceRule> ListPriceRules(
        int bookId,
        string? side = null,
        string? itemCode = null,
        string? contactCode = null,
        bool activeOnly = false)
    {
        books.GetLiveBook(bookId);
        IEnumerable<TieredPriceRule> q = store.ListPriceRules(bookId);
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

        return q.ToList();
    }

    public TieredPriceRule CreatePriceRule(int actorUserId, int bookId, CreatePriceRuleReq req, string? ip = null)
    {
        var actor = access.RequireActiveUser(actorUserId);
        RequireTradeWrite(actorUserId, bookId, TradeFeature.PriceLists);
        var gl = books.GetLiveBook(bookId);

        var side = ParseSide(req.Side);
        var itemCode = AccessControlService.NormalizeRequired(req.ItemCode, "商品代码");
        if (req.MinQty < 0m) throw new ArgumentException("最小数量（MinQty）不能为负数");
        if (req.UnitPrice < 0m) throw new ArgumentException("单价（UnitPrice）不能为负数");
        if (req.LineDiscountPct < 0m || req.LineDiscountPct > 100m)
            throw new ArgumentException("行折扣百分比（LineDiscountPct）必须在 0 到 100 之间");
        if (req.ValidFrom is DateTime vf && req.ValidTo is DateTime vt && vt.Date < vf.Date)
            throw new ArgumentException($"有效截止日期 {vt:yyyy-MM-dd} 不能早于生效日期 {vf:yyyy-MM-dd}");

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

            lock (gl)
            {
                SyncPriceLineUpsertLocked(gl, bookId, before: null, after: created);
            }
        }

        access.Log(actor, bookId, "trade.price_rule_created", $"PR-{created.Id}",
            $"新增阶梯价规则：{created.Side} {created.ItemCode} >= {created.MinQty:0.####} 单价 {created.UnitPrice:0.####} 折扣 {created.LineDiscountPct:0.##}%", true, ip);
        return created;
    }

    public TieredPriceRule UpdatePriceRule(int actorUserId, int bookId, int ruleId, UpdatePriceRuleReq req, string? ip = null)
    {
        var actor = access.RequireActiveUser(actorUserId);
        RequireTradeWrite(actorUserId, bookId, TradeFeature.PriceLists);
        var gl = books.GetLiveBook(bookId);

        TieredPriceRule saved;
        lock (_opLock)
        {
            var rule = store.FindPriceRule(bookId, ruleId)
                ?? throw new NotFoundDomainException($"阶梯价规则不存在：#{ruleId}");
            var before = rule.Clone();

            if (req.MinQty is decimal mq)
            {
                if (mq < 0m) throw new ArgumentException("最小数量（MinQty）不能为负数");
                rule.MinQty = mq;
            }
            if (req.UnitPrice is decimal up)
            {
                if (up < 0m) throw new ArgumentException("单价（UnitPrice）不能为负数");
                rule.UnitPrice = up;
            }
            if (req.LineDiscountPct is decimal dp)
            {
                if (dp < 0m || dp > 100m) throw new ArgumentException("行折扣百分比（LineDiscountPct）必须在 0 到 100 之间");
                rule.LineDiscountPct = dp;
            }
            if (req.ContactCode != null)
                rule.ContactCode = string.IsNullOrWhiteSpace(req.ContactCode) ? null : req.ContactCode.Trim();
            if (req.Currency != null)
                rule.Currency = string.IsNullOrWhiteSpace(req.Currency) ? null : req.Currency.Trim().ToUpperInvariant();
            if (req.ValidFrom != null) rule.ValidFrom = req.ValidFrom.Value.Date;
            if (req.ValidTo != null) rule.ValidTo = req.ValidTo.Value.Date;
            if (rule.ValidFrom is DateTime vf && rule.ValidTo is DateTime vt && vt < vf)
                throw new ArgumentException($"有效截止日期 {vt:yyyy-MM-dd} 不能早于生效日期 {vf:yyyy-MM-dd}");
            if (req.Priority is int prio) rule.Priority = prio;
            if (req.Active is bool active) rule.Active = active;

            saved = store.UpdatePriceRule(rule);

            lock (gl)
            {
                SyncPriceLineUpsertLocked(gl, bookId, before, saved);
            }
        }

        access.Log(actor, bookId, "trade.price_rule_updated", $"PR-{saved.Id}",
            $"更新阶梯价规则 #{saved.Id}（单价 {saved.UnitPrice:0.####}，折扣 {saved.LineDiscountPct:0.##}%，启用={saved.Active}）", true, ip);
        return saved;
    }

    public void DeletePriceRule(int actorUserId, int bookId, int ruleId, string? ip = null)
    {
        var actor = access.RequireActiveUser(actorUserId);
        RequireTradeWrite(actorUserId, bookId);
        var gl = books.GetLiveBook(bookId);

        lock (_opLock)
        {
            var existing = store.FindPriceRule(bookId, ruleId)
                ?? throw new NotFoundDomainException($"阶梯价规则不存在：#{ruleId}");
            if (!store.DeletePriceRule(bookId, ruleId))
                throw new NotFoundDomainException($"阶梯价规则不存在：#{ruleId}");

            lock (gl)
            {
                SyncPriceLineDeleteLocked(gl, bookId, existing);
            }
        }

        access.Log(actor, bookId, "trade.price_rule_deleted", $"PR-{ruleId}", $"删除阶梯价规则 #{ruleId}", true, ip);
    }

    /// Resolves the lowest effective net unit price across all eligible active <see cref="TieredPriceRule"/> entries
    /// (BC lowest-price principle), with fallback to the book's price list and item card when no tiered rule applies.
    public PriceQuoteResult ResolveBestPrice(
        int bookId,
        TradeSide side,
        string itemCode,
        string? contactCode,
        decimal qty,
        DateTime date,
        string? currency = null)
    {
        var gl = books.GetLiveBook(bookId);
        lock (gl)
        {
            return ResolveBestPriceCore(gl, bookId, side, itemCode, contactCode, qty, date.Date, currency);
        }
    }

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
        var cleanItem = AccessControlService.NormalizeRequired(itemCode, "商品代码");
        if (qty <= 0m)
            throw new ArgumentException("询价数量（Qty）必须大于 0");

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

            var cardPrice = side == TradeSide.Sales ? gl.EffectivePrice(item) : item.StandardCost;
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

    public CopyDocResult CopyPostedDocument(int actorUserId, int bookId, CopyDocReq req, string? ip = null)
    {
        var actor = access.RequireActiveUser(actorUserId);
        RequireTradeOrGlWrite(actorUserId, bookId);

        var sourceNo = AccessControlService.NormalizeRequired(req.SourceDocNo, "源单据号");
        var targetDate = req.TargetDate.Date;
        var gl = books.GetLiveBook(bookId);

        GlDoc newDoc;
        GlKind srcKind;

        lock (_opLock)
        {
            lock (gl)
            {
                var src = gl.Doc(sourceNo)
                    ?? throw new NotFoundDomainException($"找不到单据：{sourceNo}");
                if (!src.Posted)
                    throw new ArgumentException($"单据 {src.No} 尚未过账，不能复制已过账单据");

                srcKind = src.Kind;
                if (!string.IsNullOrWhiteSpace(req.ReasonCode) &&
                    gl.M.ReasonCodes.All(x => !x.Code.Equals(req.ReasonCode.Trim(), StringComparison.OrdinalIgnoreCase)))
                    throw new ArgumentException($"找不到原因代码：{req.ReasonCode}");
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
                    cm.Origin = $"复制单据（冲销） {src.No}";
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

                gl.Save();
            }
        }

        access.Log(actor, bookId, "trade.document_copied", newDoc.No,
            $"复制已过账单据 {sourceNo}（{srcKind}）→ {newDoc.No}（贷项反转={req.ReverseSignForCreditMemo}）", true, ip);

        return new CopyDocResult(sourceNo, srcKind, req.ReverseSignForCreditMemo, newDoc);
    }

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
                    ? $"复制自 {src.No}"
                    : $"{l.Memo}（复制自 {src.No}）";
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
                        ?? throw new ArgumentException($"找不到原单据银行账户 #{l.BankAccountId}");
                    jLines.Add(new LineReq(null, 0, 0, null, null, debit, credit, memo,
                        Dept: l.Dept, Project: l.Project, Bank: bankCode));
                }
                else
                {
                    var accCode = m.Code(l.AccountId)
                        ?? throw new ArgumentException($"找不到原单据科目 #{l.AccountId}");
                    jLines.Add(new LineReq(null, 0, 0, null, accCode, debit, credit, memo,
                        Dept: l.Dept, Project: l.Project, Taxes: taxCodes,
                        VatBaseAmount: l.VatBaseOnLine, GenPostingType: genPostingType));
                }
            }

            var jDoc = GlOps.Post(gl, new DocReq(
                "manual", targetDate, null, null, null, jLines,
                Dept: src.Dept, Project: src.Project, ReasonCode: reasonCode,
                ExternalDocNo: req.ExternalDocNo?.Trim()));
            jDoc.Origin = req.ReverseSignForCreditMemo ? $"复制凭证（反方向） {src.No}" : $"复制凭证 {src.No}";
            return jDoc;
        }

        if (src.Kind == GlKind.Adjustment)
        {
            var locName = ResolveLocationName(m, req.LocationCode) ?? m.LocName(src.LocationId);
            var adjLines = src.Lines.Select(l =>
            {
                var item = m.ItemById(l.ItemId) ?? throw new ArgumentException($"找不到商品 #{l.ItemId}");
                var qty = req.ReverseSignForCreditMemo ? -l.Qty : l.Qty;
                return new LineReq(item.Name, qty, 0, null, null, 0, 0, $"复制自 {src.No}",
                    Dept: l.Dept, Project: l.Project, Lot: l.LotNo, Serial: l.SerialNo, Expiry: l.Expiry,
                    CostAmount: qty > 0 ? l.CostAmount : null);
            }).ToList();

            var adjDoc = GlOps.Post(gl, new DocReq(
                "adjustment", targetDate, null, string.IsNullOrEmpty(locName) ? null : locName, null, adjLines,
                Dept: src.Dept, Project: src.Project, ReasonCode: reasonCode));
            adjDoc.Origin = $"复制调整单 {src.No}";
            return adjDoc;
        }

        if (src.Kind == GlKind.Transfer)
        {
            var fromLoc = req.ReverseSignForCreditMemo ? m.LocName(src.ToLocationId) : m.LocName(src.LocationId);
            var toLoc = req.ReverseSignForCreditMemo ? m.LocName(src.LocationId) : m.LocName(src.ToLocationId);
            var trLines = src.Lines.Select(l =>
            {
                var item = m.ItemById(l.ItemId) ?? throw new ArgumentException($"找不到商品 #{l.ItemId}");
                return new LineReq(item.Name, l.Qty, 0, null, null, 0, 0, $"复制自 {src.No}",
                    Dept: l.Dept, Project: l.Project, Lot: l.LotNo, Serial: l.SerialNo, Expiry: l.Expiry);
            }).ToList();

            var trDoc = GlOps.Post(gl, new DocReq(
                "transfer", targetDate, null, fromLoc, toLoc, trLines,
                Dept: src.Dept, Project: src.Project, ReasonCode: reasonCode));
            trDoc.Origin = $"复制调拨单 {src.No}";
            return trDoc;
        }

        // Trade item documents: SalesInvoice, PurchaseInvoice, SalesCreditMemo, PurchaseCreditMemo, PurchaseReceipt
        if (src.Lines.Any(l => l.ChargeNo != null))
            throw new ArgumentException("暂不支持复制包含商品附加费（Charge）行的单据");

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
            : m.ContactById(src.ContactId) ?? throw new ArgumentException($"找不到原单据往来方 #{src.ContactId}");

        var loc = ResolveLocationName(m, req.LocationCode) ?? m.LocName(src.LocationId);
        var currency = req.CurrencyCode != null
            ? NormalizeBookCurrency(gl, req.CurrencyCode)
            : src.Currency;
        var quoteCurrency = string.IsNullOrEmpty(currency) ? m.Company.Currency : currency;

        var tradeLines = new List<LineReq>(src.Lines.Count);
        foreach (var l in src.Lines)
        {
            var item = m.ItemById(l.ItemId) ?? throw new ArgumentException($"找不到商品 #{l.ItemId}");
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
                item.Name, Math.Abs(l.Qty), price, null, null, 0, 0, $"复制自 {src.No}",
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
        copied.Origin = $"复制单据 {src.No}";
        return copied;
    }

    // ============================================================
    // 6. Undo Uninvoiced Fulfillment
    // ============================================================

    public IReadOnlyList<FulfillmentUndoRecord> ListFulfillmentUndos(int bookId, string? orderNo = null)
    {
        books.GetLiveBook(bookId);
        return store.ListFulfillmentUndos(bookId, orderNo);
    }

    public UndoFulfillmentResult UndoFulfillment(
        int actorUserId,
        int bookId,
        UndoFulfillmentReq req,
        string? ip = null)
    {
        var actor = access.RequireActiveUser(actorUserId);
        RequireTradeWrite(actorUserId, bookId);

        var orderNo = AccessControlService.NormalizeRequired(req.OrderNo, "订单号");
        if (req.LineNo <= 0)
            throw new ArgumentException("订单行号（LineNo）必须大于 0");

        var gl = books.GetLiveBook(bookId);
        var postingDate = (req.PostingDate ?? clock.TodayInBook(bookId)).Date;

        FulfillmentUndoRecord record;
        TradeOrder order;
        GlDoc? compensatingDoc = null;

        lock (_opLock)
        {
            lock (gl)
            {
                order = gl.M.Orders.FirstOrDefault(o => o.No.Equals(orderNo, StringComparison.OrdinalIgnoreCase))
                    ?? throw new NotFoundDomainException($"找不到订单：{orderNo}");

                var line = order.Lines.FirstOrDefault(l => l.LineNo == req.LineNo)
                    ?? throw new NotFoundDomainException($"订单 {order.No} 不存在第 {req.LineNo} 行");

                var uninvoicedDelivered = line.QtyDelivered - line.QtyInvoiced;
                if (order.Side == OrderSide.Sales && line.Shipments.All(sh => sh.Qty <= sh.QtyInvoiced))
                    throw new ValidationDomainException(
                        $"销售订单 {order.No} 第 {line.LineNo} 行没有未开票的销售发货单可撤销；已开票销售必须使用部分贷项通知单退货（POST /api/documents/{{no}}/partial-return）");

                if (uninvoicedDelivered <= 0m)
                    throw new ArgumentException($"订单 {order.No} 第 {line.LineNo} 行没有已履约但未开票的数量可撤销（已履约={line.QtyDelivered:0.####}，已开票={line.QtyInvoiced:0.####}）");

                var qtyToUndo = req.Qty ?? uninvoicedDelivered;
                if (qtyToUndo <= 0m)
                    throw new ArgumentException("撤销履约数量（Qty）必须大于 0");
                if (qtyToUndo > uninvoicedDelivered)
                    throw new ArgumentException($"撤销数量 {qtyToUndo:0.####} 超过未开票已履约数量 {uninvoicedDelivered:0.####}");

                var item = gl.M.ItemById(line.ItemId)
                    ?? throw new NotFoundDomainException($"订单行关联商品不存在：#{line.ItemId}");
                var itemCode = string.IsNullOrWhiteSpace(item.No) ? item.Name : item.No;
                var reasonText = string.IsNullOrWhiteSpace(req.Reason)
                    ? $"撤销订单 {order.No} 第 {line.LineNo} 行履约"
                    : req.Reason.Trim();

                string? validReasonCode = null;
                if (!string.IsNullOrWhiteSpace(req.ReasonCode))
                {
                    var rc = req.ReasonCode.Trim();
                    if (gl.M.ReasonCodes.All(x => !x.Code.Equals(rc, StringComparison.OrdinalIgnoreCase)))
                        throw new ArgumentException($"找不到原因代码：{rc}");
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
                                $"采购订单 {order.No} 第 {line.LineNo} 行没有足够的未开票采购收货单行可撤销（未匹配数量={remaining:0.####}）");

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
                                $"销售订单 {order.No} 第 {line.LineNo} 行没有未开票的销售发货单可撤销；已开票销售必须使用部分贷项通知单退货（POST /api/documents/{{no}}/partial-return）");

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

                gl.Save();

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
                    ActorUserId = actorUserId
                });
            }
        }

        access.Log(actor, bookId, "trade.fulfillment_undone", $"{record.OrderNo}#L{record.LineNo}",
            $"撤销订单 {record.OrderNo} 第 {record.LineNo} 行履约数量 {record.QtyUndone:0.####}（冲销单据：{record.CompensatingDocNo ?? "无"}）", true, ip);

        return new UndoFulfillmentResult(record, order, compensatingDoc);
    }

    // ============================================================
    // Shared Parsing, Resolution & Synchronization Helpers
    // ============================================================

    public static TradeSide ParseSide(string raw) => raw?.Trim().ToLowerInvariant() switch
    {
        "sales" or "sale" or "销售" => TradeSide.Sales,
        "purchase" or "purch" or "采购" => TradeSide.Purchase,
        _ => throw new ArgumentException($"交易方向无效：{raw}（可选：Sales / Purchase）")
    };

    static BlanketOrderStatus ParseBlanketStatus(string raw) => raw.Trim().ToLowerInvariant() switch
    {
        "open" or "开放" => BlanketOrderStatus.Open,
        "released" or "已下达" => BlanketOrderStatus.Released,
        "closed" or "已关闭" => BlanketOrderStatus.Closed,
        _ => throw new ArgumentException($"一揽子订单状态无效：{raw}（可选：Open / Released / Closed）")
    };

    static RequisitionStatus ParseRequisitionStatus(string raw) => raw.Trim().ToLowerInvariant() switch
    {
        "draft" or "草稿" => RequisitionStatus.Draft,
        "submitted" or "已提交" => RequisitionStatus.Submitted,
        "approved" or "已审批" => RequisitionStatus.Approved,
        "converted" or "已转换" => RequisitionStatus.Converted,
        "rejected" or "已驳回" => RequisitionStatus.Rejected,
        _ => throw new ArgumentException($"采购申请单状态无效：{raw}（可选：Draft / Submitted / Approved / Converted / Rejected）")
    };

    static DropShipmentStatus ParseDropShipmentStatus(string raw) => raw.Trim().ToLowerInvariant() switch
    {
        "linked" or "已关联" => DropShipmentStatus.Linked,
        "fulfilled" or "已履约" => DropShipmentStatus.Fulfilled,
        _ => throw new ArgumentException($"直发状态无效：{raw}（可选：Linked / Fulfilled）")
    };

    static string SideLabel(TradeSide side) => side == TradeSide.Sales ? "销售" : "采购";

    void RequireTradeWrite(int actorUserId, int bookId) =>
        access.RequirePermission(actorUserId, bookId, Permissions.TradeWrite);

    /// Write permission, and the book's 往来与购销 switch for this feature must be on.
    void RequireTradeWrite(int actorUserId, int bookId, TradeFeature f)
    {
        RequireTradeWrite(actorUserId, bookId);
        var gl = books.GetLiveBook(bookId);
        lock (gl) gl.M.RequireTradeFeature(f);
    }

    /// What this service still holds that uses a feature: unclosed blanket orders, requisitions not yet converted or
    /// rejected, drop shipments not yet fulfilled. Price rules show up in the book's own price lines.
    public List<string> TradeFeatureUse(int bookId, TradeFeature f) => f switch
    {
        TradeFeature.BlanketOrders => FeatureSwitches.Few(store.ListBlanketOrders(bookId)
            .Where(b => b.Status != BlanketOrderStatus.Closed).Select(b => $"未关闭的一揽子订单 {b.No}")),
        TradeFeature.Requisitions => FeatureSwitches.Few(store.ListRequisitions(bookId)
            .Where(r => r.Status is RequisitionStatus.Draft or RequisitionStatus.Submitted or RequisitionStatus.Approved)
            .Select(r => $"未完成的采购申请 {r.No}")),
        TradeFeature.DropShipment => FeatureSwitches.Few(store.ListDropShipments(bookId)
            .Where(d => d.Status == DropShipmentStatus.Linked).Select(d => $"未完成的直运 {d.SalesOrderNo}/{d.PurchaseOrderNo}")),
        _ => []
    };

    void RequireTradeOrGlWrite(int actorUserId, int bookId)
    {
        if (!access.HasPermission(actorUserId, bookId, Permissions.TradeWrite) &&
            !access.HasPermission(actorUserId, bookId, Permissions.GlPost))
        {
            access.RequirePermission(actorUserId, bookId, Permissions.TradeWrite);
        }
    }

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
        var key = AccessControlService.NormalizeRequired(codeOrName, requiredSide == TradeSide.Sales ? "客户" : requiredSide == TradeSide.Purchase ? "供应商" : "往来方");
        var c = TryResolveContact(m, key)
            ?? throw new ArgumentException($"找不到{(requiredSide == TradeSide.Sales ? "客户" : requiredSide == TradeSide.Purchase ? "供应商" : "往来方")}：{key}");

        if (requiredSide == TradeSide.Sales && !c.IsCustomer)
            throw new ArgumentException($"{c.Name}（{c.Code}）不是客户");
        if (requiredSide == TradeSide.Purchase && !c.IsVendor)
            throw new ArgumentException($"{c.Name}（{c.Code}）不是供应商");
        return c;
    }

    static Contact? TryResolveContact(BcMaster m, string key) =>
        m.Contacts.FirstOrDefault(c => c.Code.Equals(key, StringComparison.OrdinalIgnoreCase))
        ?? m.Contacts.FirstOrDefault(c => c.Cust.No.Equals(key, StringComparison.OrdinalIgnoreCase) || c.Vend.No.Equals(key, StringComparison.OrdinalIgnoreCase))
        ?? m.Contacts.FirstOrDefault(c => c.Name.Equals(key, StringComparison.OrdinalIgnoreCase))
        ?? m.Contacts.FirstOrDefault(c => c.Name.Contains(key, StringComparison.OrdinalIgnoreCase));

    static Item ResolveItem(BcMaster m, string codeOrName)
    {
        var key = AccessControlService.NormalizeRequired(codeOrName, "商品");
        return TryResolveItem(m, key)
            ?? throw new ArgumentException($"找不到商品：{key}");
    }

    static Item? TryResolveItem(BcMaster m, string key) =>
        m.Items.FirstOrDefault(i => i.No.Equals(key, StringComparison.OrdinalIgnoreCase))
        ?? m.ItemByName(key)
        ?? m.Items.FirstOrDefault(i => i.Name.Equals(key, StringComparison.OrdinalIgnoreCase))
        ?? m.Items.FirstOrDefault(i => i.Name.Contains(key, StringComparison.OrdinalIgnoreCase));

    static string? ResolveLocationName(BcMaster m, string? codeOrName)
    {
        if (string.IsNullOrWhiteSpace(codeOrName)) return null;
        var key = codeOrName.Trim();
        var loc = m.Locations.FirstOrDefault(l => l.Code.Equals(key, StringComparison.OrdinalIgnoreCase))
            ?? m.Locations.FirstOrDefault(l => l.Name.Equals(key, StringComparison.OrdinalIgnoreCase))
            ?? m.Locations.FirstOrDefault(l => l.Name.Contains(key, StringComparison.OrdinalIgnoreCase))
            ?? throw new ArgumentException($"找不到仓库：{key}");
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
        var dirty = false;

        if (!after.Active)
        {
            if (existing != null)
            {
                gl.M.PriceLines.Remove(existing);
                dirty = true;
            }
            _rulePriceLineIds.Remove((bookId, after.Id));
            if (dirty) gl.Save();
            return;
        }

        if (!TryBuildPriceLineFields(gl, after, out var side, out var itemId, out var contactId, out var currency, out var netUnitPrice))
        {
            if (existing != null)
            {
                gl.M.PriceLines.Remove(existing);
                dirty = true;
            }
            _rulePriceLineIds.Remove((bookId, after.Id));
            if (dirty) gl.Save();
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
            _rulePriceLineIds[(bookId, after.Id)] = existing.Id;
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
            _rulePriceLineIds[(bookId, after.Id)] = created.Id;
        }

        gl.Save();
    }

    void SyncPriceLineDeleteLocked(GlBook gl, int bookId, TieredPriceRule rule)
    {
        var existing = TryFindSyncedPriceLineLocked(gl, bookId, rule);
        _rulePriceLineIds.Remove((bookId, rule.Id));
        if (existing != null)
        {
            gl.M.PriceLines.Remove(existing);
            gl.Save();
        }
    }

    PriceLine? TryFindSyncedPriceLineLocked(GlBook gl, int bookId, TieredPriceRule rule)
    {
        if (_rulePriceLineIds.TryGetValue((bookId, rule.Id), out var plId))
        {
            var byId = gl.M.PriceLines.FirstOrDefault(p => p.Id == plId);
            if (byId != null) return byId;
        }

        if (!TryBuildPriceLineFields(gl, rule, out var side, out var itemId, out var contactId, out var currency, out var netUnitPrice))
            return null;

        return gl.M.PriceLines.LastOrDefault(p =>
            p.Side == side &&
            p.ItemId == itemId &&
            p.ContactId == contactId &&
            p.Currency == currency &&
            p.MinQty == rule.MinQty &&
            p.UnitPrice == netUnitPrice &&
            p.StartDate == rule.ValidFrom?.Date &&
            p.EndDate == rule.ValidTo?.Date);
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
