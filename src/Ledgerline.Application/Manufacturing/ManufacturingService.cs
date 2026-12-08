using Ledgerline.Application.Platform;
using Ledgerline.Domain.Abstractions;
using Ledgerline.Domain.Manufacturing;
using Ledgerline.Domain.Platform;
using Ledgerline.Prototypes.GeneralLedger;

namespace Ledgerline.Application.Manufacturing;

// ---------- Request & Response DTOs ----------

public sealed record BomLineReq(
    string ComponentItemCode,
    decimal QtyPer,
    decimal ScrapPct = 0m);

public sealed record CreateBomReq(
    string Code,
    string ParentItemCode,
    List<BomLineReq> Lines,
    string? Version = null,
    DateTime? EffectiveFrom = null,
    string? Status = null);

public sealed record UpdateBomReq(
    string? ParentItemCode = null,
    DateTime? EffectiveFrom = null,
    List<BomLineReq>? Lines = null,
    string? Status = null);

public sealed record CreateWorkCenterReq(
    string Code,
    string Name,
    decimal CapacityMinutesPerDay = 480m,
    decimal DirectCostPerMinute = 0m,
    decimal OverheadRatePct = 0m,
    bool Blocked = false);

public sealed record UpdateWorkCenterReq(
    string? Name = null,
    decimal? CapacityMinutesPerDay = null,
    decimal? DirectCostPerMinute = null,
    decimal? OverheadRatePct = null,
    bool? Blocked = null);

public sealed record RoutingOperationReq(
    int OpNo,
    string WorkCenterCode,
    string? Description = null,
    decimal SetupMinutes = 0m,
    decimal RunMinutesPerUnit = 0m,
    bool IsSubcontracted = false,
    decimal SubcontractUnitFee = 0m);

public sealed record CreateRoutingReq(
    string Code,
    List<RoutingOperationReq> Operations,
    string? Version = null,
    string? Status = null);

public sealed record UpdateRoutingReq(
    List<RoutingOperationReq>? Operations = null,
    string? Status = null);

public sealed record CalculateStdCostReq(
    string BomCode,
    string? RoutingCode = null,
    decimal LotSize = 1m,
    DateTime? AsOfDate = null);

public sealed record StdCostComponentLine(
    string ComponentItemCode,
    decimal QtyPer,
    decimal ScrapPct,
    decimal EffectiveQtyPerUnit,
    decimal UnitCost,
    decimal ExtendedCost,
    bool RolledUpFromSubBom);

public sealed record StdCostOperationLine(
    int OpNo,
    string WorkCenterCode,
    string Description,
    bool IsSubcontracted,
    decimal MinutesPerUnit,
    decimal DirectCost,
    decimal OverheadCost,
    decimal SubcontractCost,
    decimal TotalCost);

public sealed record StandardCostRollupResult(
    string BomCode,
    string BomVersion,
    string ParentItemCode,
    string? RoutingCode,
    string? RoutingVersion,
    decimal LotSize,
    decimal MaterialCost,
    decimal CapacityDirectCost,
    decimal CapacityOverheadCost,
    decimal SubcontractCost,
    decimal TotalUnitCost,
    IReadOnlyList<StdCostComponentLine> Components,
    IReadOnlyList<StdCostOperationLine> Operations);

public sealed record MrpDemandInput(
    string ItemCode,
    decimal Quantity,
    DateTime? DueDate = null);

public sealed record RunMrpReq(
    List<MrpDemandInput>? Demands = null,
    bool IncludeSystemOrders = true);

public sealed record CreateProductionOrderReq(
    string ItemCode,
    string BomCode,
    decimal Quantity,
    DateTime DueDate,
    string? No = null,
    string? RoutingCode = null,
    string? Status = null,
    decimal? StandardUnitCostOverride = null,
    string? LocationCode = null);

public sealed record ShopfloorConsumptionReq(
    string ItemCode,
    decimal Qty,
    string? Lot = null,
    string? Serial = null);

public sealed record ReportShopfloorReq(
    decimal GoodQty = 0m,
    decimal ScrapQty = 0m,
    decimal MaterialCost = 0m,
    string? WorkCenterCode = null,
    int? OperationNo = null,
    decimal SetupMinutes = 0m,
    decimal RunMinutes = 0m,
    decimal? CapacityCostOverride = null,
    bool AutoConsumeBom = false,
    DateTime? PostingDate = null,
    string? LocationCode = null,
    string? WipAccountCode = null,
    string? CapacityOffsetAccountCode = null,
    List<ShopfloorConsumptionReq>? Consumptions = null);

public sealed record FinishProductionOrderReq(
    DateTime? PostingDate = null,
    string? FinishedGoodsAccountCode = null,
    string? WipAccountCode = null,
    string? VarianceAccountCode = null,
    string? Description = null,
    string? Dept = null,
    string? Project = null,
    string? LocationCode = null,
    string? Lot = null,
    string? Serial = null,
    DateTime? Expiry = null);

public sealed record FinishProductionOrderResult(
    ProductionOrder Order,
    decimal StandardOutputValue,
    decimal TotalActualCost,
    decimal TotalVariance,
    string? FinishedGlDocNo);

public sealed record CreateSubcontractReq(
    int ProductionOrderId,
    string VendorCode,
    int OperationNo,
    decimal QtySent,
    decimal UnitFee = 0m,
    string? No = null);

public sealed record SettleSubcontractReq(
    decimal? QtyReceived = null,
    decimal? UnitFeeOverride = null,
    DateTime? PostingDate = null,
    string? WipAccountCode = null,
    string? PayablesAccountCode = null,
    string? Description = null,
    string? Dept = null,
    string? Project = null);

public sealed record SettleSubcontractResult(
    SubcontractOrder Subcontract,
    ProductionOrder ProductionOrder,
    decimal SettledFee,
    string? SettledGlDocNo);

// ---------- Application Service ----------

/// Manufacturing application service porting multi-version Production BOMs, Work Centers, Routings,
/// bottom-up Standard Cost Roll-Up, multi-level net MRP planning, Shopfloor output/scrap/variance,
/// Subcontracting, and G/L finish/settlement posting via GlOps.Post.
public sealed class ManufacturingService(
    IManufacturingStore store,
    MultiBookManager books,
    AccessControlService access,
    IBookClock clock)
{
    const int MaxBomDepth = 50;
    readonly object _opLock = new();

    // ---------- Production BOM CRUD & Certification ----------

    public IReadOnlyList<ProductionBom> ListBoms(int bookId, string? code = null, string? parentItemCode = null) =>
        store.ListBoms(bookId, code, parentItemCode);

    public ProductionBom CreateBom(int actorUserId, int bookId, CreateBomReq req, string? ip = null)
    {
        var actor = access.RequireActiveUser(actorUserId);
        access.RequirePermission(actorUserId, bookId, Permissions.GlPost);

        var code = NormalizeCode(req.Code, "BOM 编号");
        var version = string.IsNullOrWhiteSpace(req.Version) ? "V1" : NormalizeCode(req.Version, "BOM 版本");
        var parentItem = NormalizeItemKey(req.ParentItemCode, "父项物料编码");
        var status = string.IsNullOrWhiteSpace(req.Status) ? BomStatus.New : ParseBomStatus(req.Status);
        var lines = NormalizeAndValidateBomLines(parentItem, req.Lines);

        ProductionBom created;
        lock (_opLock)
        {
            if (store.FindBomByCodeVersion(bookId, code, version) != null)
                throw new ConflictDomainException($"生产 BOM 已存在：{code} ({version})");

            var candidate = new ProductionBom
            {
                BookId = bookId,
                Code = code,
                Version = version,
                ParentItemCode = parentItem,
                Status = status,
                EffectiveFrom = (req.EffectiveFrom ?? clock.TodayInBook(bookId)).Date,
                Lines = lines
            };

            if (status == BomStatus.Certified)
                EnsureAcyclicBomGraph(bookId, candidate);

            created = store.AddBom(candidate);
        }

        access.Log(actor, bookId, "mfg.bom_created", $"{created.Code}:{created.Version}",
            $"创建生产 BOM {created.Code} ({created.Version})，父项 {created.ParentItemCode}，共 {created.Lines.Count} 行", true, ip);
        return created;
    }

    public ProductionBom UpdateBom(int actorUserId, int bookId, int bomId, UpdateBomReq req, string? ip = null)
    {
        var actor = access.RequireActiveUser(actorUserId);
        access.RequirePermission(actorUserId, bookId, Permissions.GlPost);

        ProductionBom saved;
        lock (_opLock)
        {
            var existing = store.FindBomById(bookId, bomId)
                ?? throw new NotFoundDomainException($"生产 BOM 不存在：#{bomId}");

            if (existing.Status == BomStatus.Closed && req.Status == null)
                throw new ArgumentException($"生产 BOM {existing.Code} ({existing.Version}) 已关闭，无法修改");

            if (req.ParentItemCode != null)
                existing.ParentItemCode = NormalizeItemKey(req.ParentItemCode, "父项物料编码");
            if (req.EffectiveFrom is DateTime eff)
                existing.EffectiveFrom = eff.Date;
            if (req.Lines != null)
                existing.Lines = NormalizeAndValidateBomLines(existing.ParentItemCode, req.Lines);
            if (req.Status != null)
                existing.Status = ParseBomStatus(req.Status);

            // Re-validate lines against current parent item even if only parent changed
            ValidateBomLines(existing.ParentItemCode, existing.Lines);
            if (existing.Status == BomStatus.Certified)
                EnsureAcyclicBomGraph(bookId, existing);

            saved = store.UpdateBom(existing);
        }

        access.Log(actor, bookId, "mfg.bom_updated", $"{saved.Code}:{saved.Version}",
            $"更新生产 BOM #{saved.Id} {saved.Code} ({saved.Version})，状态 {saved.Status}", true, ip);
        return saved;
    }

    public ProductionBom CertifyBom(int actorUserId, int bookId, int bomId, string? ip = null)
    {
        var actor = access.RequireActiveUser(actorUserId);
        access.RequirePermission(actorUserId, bookId, Permissions.GlPost);

        ProductionBom saved;
        lock (_opLock)
        {
            var bom = store.FindBomById(bookId, bomId)
                ?? throw new NotFoundDomainException($"生产 BOM 不存在：#{bomId}");

            if (bom.Status == BomStatus.Closed)
                throw new ArgumentException($"生产 BOM {bom.Code} ({bom.Version}) 已关闭，不能认证");

            ValidateBomLines(bom.ParentItemCode, bom.Lines);
            bom.Status = BomStatus.Certified;
            EnsureAcyclicBomGraph(bookId, bom);
            saved = store.UpdateBom(bom);
        }

        access.Log(actor, bookId, "mfg.bom_certified", $"{saved.Code}:{saved.Version}",
            $"认证生产 BOM #{saved.Id} {saved.Code} ({saved.Version})", true, ip);
        return saved;
    }

    public ProductionBom CloseBom(int actorUserId, int bookId, int bomId, string? ip = null)
    {
        var actor = access.RequireActiveUser(actorUserId);
        access.RequirePermission(actorUserId, bookId, Permissions.GlPost);

        ProductionBom saved;
        lock (_opLock)
        {
            var bom = store.FindBomById(bookId, bomId)
                ?? throw new NotFoundDomainException($"生产 BOM 不存在：#{bomId}");

            bom.Status = BomStatus.Closed;
            saved = store.UpdateBom(bom);
        }

        access.Log(actor, bookId, "mfg.bom_closed", $"{saved.Code}:{saved.Version}",
            $"关闭生产 BOM #{saved.Id} {saved.Code} ({saved.Version})", true, ip);
        return saved;
    }

    // ---------- Work Center CRUD ----------

    public IReadOnlyList<WorkCenter> ListWorkCenters(int bookId) =>
        store.ListWorkCenters(bookId);

    public WorkCenter CreateWorkCenter(int actorUserId, int bookId, CreateWorkCenterReq req, string? ip = null)
    {
        var actor = access.RequireActiveUser(actorUserId);
        access.RequirePermission(actorUserId, bookId, Permissions.GlPost);
        books.RequireModuleFeature(bookId, ModuleFeature.Routings);

        var code = NormalizeCode(req.Code, "工作中心编号");
        var name = AccessControlService.NormalizeRequired(req.Name, "工作中心名称");
        ValidateWorkCenterRates(req.CapacityMinutesPerDay, req.DirectCostPerMinute, req.OverheadRatePct);

        WorkCenter created;
        lock (_opLock)
        {
            if (store.WorkCenterCodeExists(bookId, code))
                throw new ConflictDomainException($"工作中心编号已存在：{code}");

            created = store.AddWorkCenter(new WorkCenter
            {
                BookId = bookId,
                Code = code,
                Name = name,
                CapacityMinutesPerDay = req.CapacityMinutesPerDay,
                DirectCostPerMinute = req.DirectCostPerMinute,
                OverheadRatePct = req.OverheadRatePct,
                Blocked = req.Blocked
            });
        }

        access.Log(actor, bookId, "mfg.work_center_created", created.Code,
            $"创建工作中心 {created.Code} {created.Name}", true, ip);
        return created;
    }

    public WorkCenter UpdateWorkCenter(int actorUserId, int bookId, int workCenterId, UpdateWorkCenterReq req, string? ip = null)
    {
        var actor = access.RequireActiveUser(actorUserId);
        access.RequirePermission(actorUserId, bookId, Permissions.GlPost);
        books.RequireModuleFeature(bookId, ModuleFeature.Routings);

        WorkCenter saved;
        lock (_opLock)
        {
            var wc = store.FindWorkCenterById(bookId, workCenterId)
                ?? throw new NotFoundDomainException($"工作中心不存在：#{workCenterId}");

            if (req.Name != null) wc.Name = AccessControlService.NormalizeRequired(req.Name, "工作中心名称");
            if (req.CapacityMinutesPerDay is decimal cap) wc.CapacityMinutesPerDay = cap;
            if (req.DirectCostPerMinute is decimal direct) wc.DirectCostPerMinute = direct;
            if (req.OverheadRatePct is decimal ovhd) wc.OverheadRatePct = ovhd;
            if (req.Blocked is bool blk) wc.Blocked = blk;

            ValidateWorkCenterRates(wc.CapacityMinutesPerDay, wc.DirectCostPerMinute, wc.OverheadRatePct);
            saved = store.UpdateWorkCenter(wc);
        }

        access.Log(actor, bookId, "mfg.work_center_updated", saved.Code,
            $"更新工作中心 #{saved.Id} {saved.Code} {saved.Name}", true, ip);
        return saved;
    }

    // ---------- Routing CRUD & Certification ----------

    public IReadOnlyList<Routing> ListRoutings(int bookId, string? code = null) =>
        store.ListRoutings(bookId, code);

    public Routing CreateRouting(int actorUserId, int bookId, CreateRoutingReq req, string? ip = null)
    {
        var actor = access.RequireActiveUser(actorUserId);
        access.RequirePermission(actorUserId, bookId, Permissions.GlPost);
        books.RequireModuleFeature(bookId, ModuleFeature.Routings);

        var code = NormalizeCode(req.Code, "工艺路线编号");
        var version = string.IsNullOrWhiteSpace(req.Version) ? "V1" : NormalizeCode(req.Version, "工艺路线版本");
        var status = string.IsNullOrWhiteSpace(req.Status) ? BomStatus.New : ParseBomStatus(req.Status);

        Routing created;
        lock (_opLock)
        {
            if (store.FindRoutingByCodeVersion(bookId, code, version) != null)
                throw new ConflictDomainException($"工艺路线已存在：{code} ({version})");

            var ops = NormalizeAndValidateRoutingOps(bookId, req.Operations, requireUnblockedWorkCenters: status == BomStatus.Certified);

            created = store.AddRouting(new Routing
            {
                BookId = bookId,
                Code = code,
                Version = version,
                Status = status,
                Operations = ops
            });
        }

        access.Log(actor, bookId, "mfg.routing_created", $"{created.Code}:{created.Version}",
            $"创建工艺路线 {created.Code} ({created.Version})，共 {created.Operations.Count} 道工序", true, ip);
        return created;
    }

    public Routing UpdateRouting(int actorUserId, int bookId, int routingId, UpdateRoutingReq req, string? ip = null)
    {
        var actor = access.RequireActiveUser(actorUserId);
        access.RequirePermission(actorUserId, bookId, Permissions.GlPost);
        books.RequireModuleFeature(bookId, ModuleFeature.Routings);

        Routing saved;
        lock (_opLock)
        {
            var rtg = store.FindRoutingById(bookId, routingId)
                ?? throw new NotFoundDomainException($"工艺路线不存在：#{routingId}");

            if (rtg.Status == BomStatus.Closed && req.Status == null)
                throw new ArgumentException($"工艺路线 {rtg.Code} ({rtg.Version}) 已关闭，无法修改");

            if (req.Status != null)
                rtg.Status = ParseBomStatus(req.Status);
            if (req.Operations != null)
                rtg.Operations = NormalizeAndValidateRoutingOps(bookId, req.Operations, requireUnblockedWorkCenters: rtg.Status == BomStatus.Certified);
            else if (rtg.Status == BomStatus.Certified)
                ValidateExistingRoutingOps(bookId, rtg.Operations, requireUnblockedWorkCenters: true);

            saved = store.UpdateRouting(rtg);
        }

        access.Log(actor, bookId, "mfg.routing_updated", $"{saved.Code}:{saved.Version}",
            $"更新工艺路线 #{saved.Id} {saved.Code} ({saved.Version})，状态 {saved.Status}", true, ip);
        return saved;
    }

    public Routing CertifyRouting(int actorUserId, int bookId, int routingId, string? ip = null)
    {
        var actor = access.RequireActiveUser(actorUserId);
        access.RequirePermission(actorUserId, bookId, Permissions.GlPost);
        books.RequireModuleFeature(bookId, ModuleFeature.Routings);

        Routing saved;
        lock (_opLock)
        {
            var rtg = store.FindRoutingById(bookId, routingId)
                ?? throw new NotFoundDomainException($"工艺路线不存在：#{routingId}");

            if (rtg.Status == BomStatus.Closed)
                throw new ArgumentException($"工艺路线 {rtg.Code} ({rtg.Version}) 已关闭，不能认证");

            ValidateExistingRoutingOps(bookId, rtg.Operations, requireUnblockedWorkCenters: true);
            rtg.Status = BomStatus.Certified;
            saved = store.UpdateRouting(rtg);
        }

        access.Log(actor, bookId, "mfg.routing_certified", $"{saved.Code}:{saved.Version}",
            $"认证工艺路线 #{saved.Id} {saved.Code} ({saved.Version})", true, ip);
        return saved;
    }

    // ---------- Standard Cost Rollup ----------

    /// Bottom-up standard cost roll-up: component unit cost × (1 + scrapPct/100) + work center setup/run minutes × direct/overhead + subcontract fees.
    public StandardCostRollupResult CalculateStandardCost(
        int bookId,
        string bomCode,
        string? routingCode = null,
        decimal lotSize = 1m,
        DateTime? asOfDate = null)
    {
        if (!string.IsNullOrWhiteSpace(routingCode)) books.RequireModuleFeature(bookId, ModuleFeature.Routings, "不能按工艺路线算成本");
        if (string.IsNullOrWhiteSpace(bomCode))
            throw new ArgumentException("BOM 编号（bomCode）不能为空");
        if (lotSize <= 0m)
            throw new ArgumentException("批量大小（lotSize）必须大于 0");

        var asOf = (asOfDate ?? clock.TodayInBook(bookId)).Date;
        var normBomCode = NormalizeCode(bomCode, "BOM 编号");
        var gl = books.GetLiveBook(bookId);

        int decimals;
        Dictionary<string, decimal> itemCostMap;
        lock (gl)
        {
            decimals = Math.Clamp(gl.M.Company.AmountDecimals, 0, 4);
            itemCostMap = BuildLiveItemUnitCostMap(gl, decimals);
        }

        var bom = ResolveBomForUse(bookId, normBomCode, asOf, requireCertified: false)
            ?? throw new NotFoundDomainException($"找不到生产 BOM：{normBomCode}");

        var memo = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        var visiting = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { bom.ParentItemCode };

        var componentBreakdown = new List<StdCostComponentLine>(bom.Lines.Count);
        decimal materialCost = 0m;

        foreach (var line in bom.Lines)
        {
            var effectiveQty = Round6(line.QtyPer * (1m + line.ScrapPct / 100m));
            var (unitCost, rolledUp) = ResolveComponentUnitCost(bookId, line.ComponentItemCode, asOf, decimals, itemCostMap, memo, visiting, 1);
            var extCost = Round(effectiveQty * unitCost, decimals);
            materialCost += extCost;

            componentBreakdown.Add(new StdCostComponentLine(
                line.ComponentItemCode,
                line.QtyPer,
                line.ScrapPct,
                effectiveQty,
                unitCost,
                extCost,
                rolledUp));
        }

        decimal capacityDirect = 0m;
        decimal capacityOverhead = 0m;
        decimal subcontractCost = 0m;
        string? resolvedRtgCode = null;
        string? resolvedRtgVersion = null;
        var opBreakdown = new List<StdCostOperationLine>();

        if (!string.IsNullOrWhiteSpace(routingCode))
        {
            var normRtgCode = NormalizeCode(routingCode, "工艺路线编号");
            var routing = ResolveRoutingForUse(bookId, normRtgCode, requireCertified: false)
                ?? throw new NotFoundDomainException($"找不到工艺路线：{normRtgCode}");

            resolvedRtgCode = routing.Code;
            resolvedRtgVersion = routing.Version;

            foreach (var op in routing.Operations.OrderBy(o => o.OpNo))
            {
                var wc = store.FindWorkCenterByCode(bookId, op.WorkCenterCode)
                    ?? throw new NotFoundDomainException($"工序 {op.OpNo} 引用的工作中心不存在：{op.WorkCenterCode}");

                var minsPerUnit = Round6((op.SetupMinutes / lotSize) + op.RunMinutesPerUnit);
                decimal opDirect = 0m;
                decimal opOverhead = 0m;
                decimal opSub = 0m;

                if (op.IsSubcontracted)
                {
                    opSub = Round(op.SubcontractUnitFee, decimals);
                    if (wc.OverheadRatePct > 0m)
                        opOverhead = Round(opSub * wc.OverheadRatePct / 100m, decimals);
                }
                else
                {
                    opDirect = Round(minsPerUnit * wc.DirectCostPerMinute, decimals);
                    opOverhead = Round(opDirect * wc.OverheadRatePct / 100m, decimals);
                }

                capacityDirect += opDirect;
                capacityOverhead += opOverhead;
                subcontractCost += opSub;

                opBreakdown.Add(new StdCostOperationLine(
                    op.OpNo,
                    op.WorkCenterCode,
                    op.Description,
                    op.IsSubcontracted,
                    minsPerUnit,
                    opDirect,
                    opOverhead,
                    opSub,
                    Round(opDirect + opOverhead + opSub, decimals)));
            }
        }

        materialCost = Round(materialCost, decimals);
        capacityDirect = Round(capacityDirect, decimals);
        capacityOverhead = Round(capacityOverhead, decimals);
        subcontractCost = Round(subcontractCost, decimals);
        var totalUnitCost = Round(materialCost + capacityDirect + capacityOverhead + subcontractCost, decimals);

        return new StandardCostRollupResult(
            bom.Code,
            bom.Version,
            bom.ParentItemCode,
            resolvedRtgCode,
            resolvedRtgVersion,
            lotSize,
            materialCost,
            capacityDirect,
            capacityOverhead,
            subcontractCost,
            totalUnitCost,
            componentBreakdown,
            opBreakdown);
    }

    // ---------- Multi-Level Net MRP Engine ----------

    /// Computes multi-level net material shortages against live GlBook.ItemQty, open Sales/Purchase/Production orders,
    /// SafetyStock and LeadTimeDays from ItemPlanning, exploding certified BOMs only for positive net shortages
    /// and recommending Produce vs Purchase with lead-time offset ReleaseDate.
    public IReadOnlyList<MrpSuggestion> RunMrp(
        int bookId,
        List<MrpDemandInput>? demands = null,
        bool includeSystemOrders = true)
    {
        books.RequireModuleFeature(bookId, ModuleFeature.Mrp);
        var manualDemands = demands ?? [];
        if (!includeSystemOrders && manualDemands.Count == 0)
            return [];

        foreach (var d in manualDemands)
        {
            if (d.Quantity <= 0m)
                throw new ArgumentException($"MRP 需求数量必须大于 0（物料：{d.ItemCode}）");
        }

        var gl = books.GetLiveBook(bookId);
        var allBoms = store.ListBoms(bookId);
        var allProdOrders = store.ListProductionOrders(bookId);

        var bomKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var b in allBoms)
        {
            bomKeys.Add(b.ParentItemCode);
            foreach (var l in b.Lines) bomKeys.Add(l.ComponentItemCode);
        }

        var orderKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var ord in allProdOrders) orderKeys.Add(ord.ItemCode);

        var manualKeySet = new HashSet<string>(
            manualDemands.Select(d => NormalizeItemKey(d.ItemCode, "物料编码")),
            StringComparer.OrdinalIgnoreCase);

        var onHandByItem = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        var schedByItem = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        var safetyStockByItem = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        var leadTimeByItem = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var aliasToCanonical = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var canonicalToItem = new Dictionary<string, Item>(StringComparer.OrdinalIgnoreCase);
        var itemIdToCanonical = new Dictionary<int, string>();
        var systemDemands = new List<(string ItemCode, decimal Qty, DateTime DueDate)>();

        lock (gl)
        {
            foreach (var item in gl.M.Items)
            {
                var noKey = string.IsNullOrWhiteSpace(item.No) ? "" : item.No.Trim().ToUpperInvariant();
                var nameKey = string.IsNullOrWhiteSpace(item.Name) ? "" : item.Name.Trim().ToUpperInvariant();

                string canonical;
                if (noKey != "" && manualKeySet.Contains(noKey)) canonical = noKey;
                else if (nameKey != "" && manualKeySet.Contains(nameKey)) canonical = nameKey;
                else if (noKey != "" && bomKeys.Contains(noKey)) canonical = noKey;
                else if (nameKey != "" && bomKeys.Contains(nameKey)) canonical = nameKey;
                else if (noKey != "" && orderKeys.Contains(noKey)) canonical = noKey;
                else if (nameKey != "" && orderKeys.Contains(nameKey)) canonical = nameKey;
                else canonical = noKey != "" ? noKey : nameKey;

                if (string.IsNullOrEmpty(canonical)) continue;

                itemIdToCanonical[item.Id] = canonical;
                canonicalToItem[canonical] = item;
                if (noKey != "") aliasToCanonical[noKey] = canonical;
                if (nameKey != "") aliasToCanonical[nameKey] = canonical;

                onHandByItem[canonical] = Math.Max(0m, gl.ItemQty(item.Id));
            }

            foreach (var p in gl.M.Plannings)
            {
                if (!itemIdToCanonical.TryGetValue(p.ItemId, out var key)) continue;
                safetyStockByItem[key] = Math.Max(0m, p.SafetyStock);
                leadTimeByItem[key] = Math.Max(0, p.LeadTimeDays);
            }

            if (includeSystemOrders)
            {
                foreach (var so in gl.M.Orders.Where(o => o.Side == OrderSide.Sales && o.Status == OrderStatus.Open))
                {
                    var soDue = so.Date.Date;
                    foreach (var line in so.Lines)
                    {
                        if (line.OutstandingQty <= 0m) continue;
                        if (!itemIdToCanonical.TryGetValue(line.ItemId, out var key)) continue;
                        systemDemands.Add((key, line.OutstandingQty, soDue));
                    }
                }

                foreach (var po in gl.M.Orders.Where(o => o.Side == OrderSide.Purchase && o.Status == OrderStatus.Open))
                {
                    foreach (var line in po.Lines)
                    {
                        if (line.OutstandingQty <= 0m) continue;
                        if (!itemIdToCanonical.TryGetValue(line.ItemId, out var key)) continue;
                        schedByItem[key] = schedByItem.GetValueOrDefault(key) + line.OutstandingQty;
                    }
                }
            }
        }

        string CanonicalKey(string raw)
        {
            var norm = NormalizeItemKey(raw, "物料编码");
            return aliasToCanonical.TryGetValue(norm, out var mapped) ? mapped : norm;
        }

        ProductionBom? FindCertifiedBom(string itemKey, DateTime asOf)
        {
            var bom = store.FindCertifiedBomForItem(bookId, itemKey, asOf);
            if (bom != null) return bom;
            if (canonicalToItem.TryGetValue(itemKey, out var item))
            {
                if (!string.IsNullOrWhiteSpace(item.No))
                {
                    bom = store.FindCertifiedBomForItem(bookId, item.No.Trim().ToUpperInvariant(), asOf);
                    if (bom != null) return bom;
                }
                if (!string.IsNullOrWhiteSpace(item.Name))
                {
                    bom = store.FindCertifiedBomForItem(bookId, item.Name.Trim().ToUpperInvariant(), asOf);
                    if (bom != null) return bom;
                }
            }
            return null;
        }

        // Scheduled supply from open production orders (Planned / FirmPlanned / Released)
        foreach (var ord in allProdOrders)
        {
            if (ord.Status is not (ProductionOrderStatus.Planned or ProductionOrderStatus.FirmPlanned or ProductionOrderStatus.Released))
                continue;
            var rem = Math.Max(0m, ord.Quantity - ord.QtyCompleted);
            if (rem <= 0m) continue;
            var key = CanonicalKey(ord.ItemCode);
            schedByItem[key] = schedByItem.GetValueOrDefault(key) + rem;
        }

        var remainingSupply = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        var safetyEvaluated = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var grossDemand = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        var netShortage = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        var earliestDue = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);

        var queue = new Queue<(string ItemCode, decimal Qty, DateTime DueDate, int Depth)>();
        var today = clock.TodayInBook(bookId);

        foreach (var d in manualDemands)
        {
            var itemKey = CanonicalKey(d.ItemCode);
            var due = (d.DueDate ?? today).Date;
            queue.Enqueue((itemKey, d.Quantity, due, 0));
        }

        foreach (var sd in systemDemands)
            queue.Enqueue((sd.ItemCode, sd.Qty, sd.DueDate, 0));

        void DrainQueue()
        {
            while (queue.Count > 0)
            {
                var (itemCode, reqQty, dueDate, depth) = queue.Dequeue();
                if (depth > MaxBomDepth)
                    throw new ArgumentException($"MRP BOM 展开超过最大层级限制（{MaxBomDepth}）：{itemCode}");

                if (reqQty > 0m)
                    grossDemand[itemCode] = grossDemand.GetValueOrDefault(itemCode) + reqQty;
                if (!earliestDue.TryGetValue(itemCode, out var curDue) || dueDate < curDue)
                    earliestDue[itemCode] = dueDate;

                decimal safetyShortage = 0m;
                if (safetyEvaluated.Add(itemCode))
                {
                    var onHand = onHandByItem.GetValueOrDefault(itemCode);
                    var sched = schedByItem.GetValueOrDefault(itemCode);
                    var safety = safetyStockByItem.GetValueOrDefault(itemCode);
                    var totalSupply = onHand + sched;
                    safetyShortage = Math.Max(0m, safety - totalSupply);
                    remainingSupply[itemCode] = Math.Max(0m, totalSupply - safety);
                }

                var avail = remainingSupply.GetValueOrDefault(itemCode);
                var covered = Math.Min(reqQty, avail);
                remainingSupply[itemCode] = avail - covered;
                var shortage = safetyShortage + (reqQty - covered);
                if (shortage <= 0m)
                    continue;

                netShortage[itemCode] = netShortage.GetValueOrDefault(itemCode) + shortage;

                var bom = FindCertifiedBom(itemCode, dueDate);
                if (bom != null)
                {
                    var parentLeadTime = leadTimeByItem.GetValueOrDefault(itemCode);
                    var compDue = dueDate.AddDays(-parentLeadTime);
                    foreach (var line in bom.Lines)
                    {
                        var compQty = Round6(shortage * line.QtyPer * (1m + line.ScrapPct / 100m));
                        if (compQty > 0m)
                            queue.Enqueue((CanonicalKey(line.ComponentItemCode), compQty, compDue, depth + 1));
                    }
                }
            }
        }

        DrainQueue();

        if (includeSystemOrders)
        {
            foreach (var (itemCode, safety) in safetyStockByItem)
            {
                if (safety <= 0m || safetyEvaluated.Contains(itemCode)) continue;
                var totalSupply = onHandByItem.GetValueOrDefault(itemCode) + schedByItem.GetValueOrDefault(itemCode);
                if (totalSupply < safety)
                    queue.Enqueue((itemCode, 0m, today, 0));
            }
            DrainQueue();
        }

        var suggestions = new List<MrpSuggestion>(netShortage.Count);
        foreach (var (itemCode, shortage) in netShortage.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase))
        {
            var due = earliestDue.GetValueOrDefault(itemCode, today);
            var hasCertifiedBom = FindCertifiedBom(itemCode, due) != null;
            var roundedShortage = Round6(shortage);
            var sched = Round6(schedByItem.GetValueOrDefault(itemCode));
            var safety = Round6(safetyStockByItem.GetValueOrDefault(itemCode));
            var leadTime = leadTimeByItem.GetValueOrDefault(itemCode);

            suggestions.Add(new MrpSuggestion
            {
                ItemCode = itemCode,
                OnHandQty = Round6(onHandByItem.GetValueOrDefault(itemCode)),
                GrossDemandQty = Round6(grossDemand.GetValueOrDefault(itemCode)),
                ScheduledSupplyQty = sched,
                ScheduledReceiptQty = sched,
                SafetyStockQty = safety,
                NetShortageQty = roundedShortage,
                Action = hasCertifiedBom ? MrpAction.Produce : MrpAction.Purchase,
                SuggestedQty = roundedShortage,
                DueDate = due,
                LeadTimeDays = leadTime,
                ReleaseDate = due.AddDays(-leadTime)
            });
        }

        return suggestions;
    }

    // ---------- Production Order Lifecycle ----------

    public IReadOnlyList<ProductionOrder> ListOrders(int bookId, string? status = null)
    {
        ProductionOrderStatus? parsed = string.IsNullOrWhiteSpace(status) ? null : ParseOrderStatus(status);
        return store.ListProductionOrders(bookId, parsed);
    }

    public ProductionOrder GetOrder(int bookId, int orderId) =>
        store.FindProductionOrderById(bookId, orderId)
        ?? throw new NotFoundDomainException($"生产订单不存在：#{orderId}");

    public ProductionOrder CreateOrder(int actorUserId, int bookId, CreateProductionOrderReq req, string? ip = null)
    {
        var actor = access.RequireActiveUser(actorUserId);
        access.RequirePermission(actorUserId, bookId, Permissions.GlPost);

        if (req.Quantity <= 0m)
            throw new ArgumentException("生产订单数量（Quantity）必须大于 0");

        var itemCode = NormalizeItemKey(req.ItemCode, "产成品物料编码");
        var bomCode = NormalizeCode(req.BomCode, "BOM 编号");
        var routingCode = string.IsNullOrWhiteSpace(req.RoutingCode) ? null : NormalizeCode(req.RoutingCode, "工艺路线编号");
        if (routingCode != null) books.RequireModuleFeature(bookId, ModuleFeature.Routings, "生产订单不能带工艺路线");
        var initialStatus = string.IsNullOrWhiteSpace(req.Status)
            ? ProductionOrderStatus.Planned
            : ParseOrderStatus(req.Status);

        if (initialStatus is ProductionOrderStatus.Released or ProductionOrderStatus.Finished or ProductionOrderStatus.Cancelled)
            throw new ArgumentException("新建生产订单初始状态仅允许 Planned 或 FirmPlanned，请通过专门流程接口下达或完工");

        ProductionOrder created;
        lock (_opLock)
        {
            var bom = ResolveBomForUse(bookId, bomCode, req.DueDate.Date, requireCertified: false)
                ?? throw new NotFoundDomainException($"找不到生产 BOM：{bomCode}");

            if (routingCode != null && ResolveRoutingForUse(bookId, routingCode, requireCertified: false) == null)
                throw new NotFoundDomainException($"找不到工艺路线：{routingCode}");

            var no = string.IsNullOrWhiteSpace(req.No)
                ? GenerateNextProductionOrderNo(bookId)
                : NormalizeCode(req.No, "生产订单号");

            if (store.FindProductionOrderByNo(bookId, no) != null)
                throw new ConflictDomainException($"生产订单号已存在：{no}");

            var locationCode = "";
            if (!string.IsNullOrWhiteSpace(req.LocationCode))
            {
                var gl = books.GetLiveBook(bookId);
                lock (gl)
                {
                    var locId = gl.M.RequireLocationId(req.LocationCode, $"创建生产订单 {no}");
                    var loc = gl.M.LocationById(locId.Value);
                    locationCode = !string.IsNullOrWhiteSpace(loc?.Code) ? loc.Code : (loc?.Name ?? req.LocationCode.Trim());
                }
            }

            decimal stdUnitCost;
            if (req.StandardUnitCostOverride is decimal ov)
            {
                if (ov < 0m) throw new ArgumentException("标准单位成本不能为负数");
                stdUnitCost = ov;
            }
            else
            {
                var rollup = CalculateStandardCost(bookId, bom.Code, routingCode, req.Quantity, req.DueDate.Date);
                stdUnitCost = rollup.TotalUnitCost;
            }

            created = store.AddProductionOrder(new ProductionOrder
            {
                BookId = bookId,
                No = no,
                Status = initialStatus,
                ItemCode = itemCode,
                BomCode = bom.Code,
                RoutingCode = routingCode,
                LocationCode = locationCode,
                Quantity = req.Quantity,
                QtyCompleted = 0m,
                QtyScrapped = 0m,
                DueDate = req.DueDate.Date,
                StandardUnitCost = stdUnitCost,
                ActualMaterialCost = 0m,
                ActualCapacityCost = 0m,
                SubcontractCost = 0m,
                TotalVariance = 0m,
                FinishedGlDocNo = null,
                CreatedAtUtc = DateTime.UtcNow
            });
        }

        access.Log(actor, bookId, "mfg.order_created", created.No,
            $"创建生产订单 {created.No}，物料 {created.ItemCode} × {created.Quantity}，标准单位成本 {created.StandardUnitCost:N2}", true, ip);
        return created;
    }

    public ProductionOrder ReleaseOrder(int actorUserId, int bookId, int orderId, string? ip = null)
    {
        var actor = access.RequireActiveUser(actorUserId);
        access.RequirePermission(actorUserId, bookId, Permissions.GlPost);

        ProductionOrder saved;
        lock (_opLock)
        {
            var order = store.FindProductionOrderById(bookId, orderId)
                ?? throw new NotFoundDomainException($"生产订单不存在：#{orderId}");

            if (order.Status is not (ProductionOrderStatus.Planned or ProductionOrderStatus.FirmPlanned))
                throw new ArgumentException($"生产订单 {order.No} 当前状态为 {order.Status}，只有 Planned / FirmPlanned 状态才能下达");

            var bom = store.FindLatestCertifiedBom(bookId, order.BomCode, order.DueDate)
                ?? store.FindLatestCertifiedBom(bookId, order.BomCode, null)
                ?? throw new ArgumentException($"生产 BOM {order.BomCode} 尚未认证（Certified），无法下达生产订单");

            if (!string.IsNullOrWhiteSpace(order.RoutingCode))
            {
                var rtg = store.FindLatestCertifiedRouting(bookId, order.RoutingCode)
                    ?? throw new ArgumentException($"工艺路线 {order.RoutingCode} 尚未认证（Certified），无法下达生产订单");
                ValidateExistingRoutingOps(bookId, rtg.Operations, requireUnblockedWorkCenters: true);
            }

            // Refresh standard unit cost from certified BOM/Routing if not yet set
            if (order.StandardUnitCost <= 0m)
            {
                var rollup = CalculateStandardCost(bookId, bom.Code, order.RoutingCode, order.Quantity, order.DueDate);
                order.StandardUnitCost = rollup.TotalUnitCost;
            }

            order.Status = ProductionOrderStatus.Released;
            saved = store.UpdateProductionOrder(order);
        }

        access.Log(actor, bookId, "mfg.order_released", saved.No,
            $"下达生产订单 {saved.No}（BOM {saved.BomCode}）", true, ip);
        return saved;
    }

    public ProductionOrder ReportShopfloor(int actorUserId, int bookId, int orderId, ReportShopfloorReq req, string? ip = null)
    {
        var actor = access.RequireActiveUser(actorUserId);
        access.RequirePermission(actorUserId, bookId, Permissions.GlPost);

        if (req.GoodQty < 0m || req.ScrapQty < 0m || req.MaterialCost < 0m || req.SetupMinutes < 0m || req.RunMinutes < 0m)
            throw new ArgumentException("报工数量、报废数量、材料成本与工时均不能为负数");
        if (req.CapacityCostOverride is < 0m)
            throw new ArgumentException("产能成本覆盖值不能为负数");

        var hasConsumptions = req.Consumptions is { Count: > 0 };
        if (hasConsumptions)
        {
            foreach (var c in req.Consumptions!)
            {
                if (string.IsNullOrWhiteSpace(c.ItemCode))
                    throw new ArgumentException("领料明细的物料编码（ItemCode）不能为空");
                if (c.Qty <= 0m)
                    throw new ArgumentException($"领料数量必须大于 0（物料：{c.ItemCode}）");
            }
        }

        if (req.GoodQty == 0m && req.ScrapQty == 0m && req.MaterialCost == 0m && req.SetupMinutes == 0m && req.RunMinutes == 0m
            && (req.CapacityCostOverride ?? 0m) == 0m && !hasConsumptions)
            throw new ArgumentException("车间报工至少需提供一项正数产出、报废、领料、材料成本或工时");

        var gl = books.GetLiveBook(bookId);

        ProductionOrder saved;
        decimal addedMaterial;
        decimal addedCapacity;

        lock (_opLock)
        {
            var order = store.FindProductionOrderById(bookId, orderId)
                ?? throw new NotFoundDomainException($"生产订单不存在：#{orderId}");

            if (order.Status != ProductionOrderStatus.Released)
                throw new ArgumentException($"生产订单 {order.No} 当前状态为 {order.Status}，只有 Released 状态才能进行车间报工");

            // Resolve BOM & capacity inputs before acquiring gl lock
            ProductionBom? bomForAutoConsume = null;
            if (!hasConsumptions && req.AutoConsumeBom && (req.GoodQty + req.ScrapQty) > 0m)
                bomForAutoConsume = ResolveBomForUse(bookId, order.BomCode, order.DueDate, requireCertified: false);

            decimal rawCapacity = 0m;
            if (req.CapacityCostOverride is decimal capOverride)
            {
                rawCapacity = capOverride;
            }
            else
            {
                var totalMins = req.SetupMinutes + req.RunMinutes;
                if (totalMins > 0m)
                {
                    var wcCode = req.WorkCenterCode;
                    if (string.IsNullOrWhiteSpace(wcCode) && req.OperationNo is int opNo && !string.IsNullOrWhiteSpace(order.RoutingCode))
                    {
                        var rtg = ResolveRoutingForUse(bookId, order.RoutingCode, requireCertified: false);
                        wcCode = rtg?.Operations.FirstOrDefault(o => o.OpNo == opNo)?.WorkCenterCode;
                    }

                    if (string.IsNullOrWhiteSpace(wcCode))
                        throw new ArgumentException("申报工时（SetupMinutes / RunMinutes）时必须指定 WorkCenterCode 或关联工艺路线的 OperationNo");

                    var wc = store.FindWorkCenterByCode(bookId, wcCode)
                        ?? throw new NotFoundDomainException($"工作中心不存在：{wcCode}");
                    if (wc.Blocked)
                        throw new ArgumentException($"工作中心 {wc.Code} 已冻结，无法报工");

                    var direct = totalMins * wc.DirectCostPerMinute;
                    var overhead = direct * (wc.OverheadRatePct / 100m);
                    rawCapacity = direct + overhead;
                }
            }

            lock (gl)
            {
                var decimals = Math.Clamp(gl.M.Company.AmountDecimals, 0, 4);
                addedCapacity = Round(rawCapacity, decimals);
                var manualMaterial = Round(req.MaterialCost, decimals);

                var consumeEntries = new List<(string ItemName, decimal Qty, string? Lot, string? Serial)>();
                decimal fallbackNonInvMaterial = 0m;

                if (hasConsumptions)
                {
                    foreach (var c in req.Consumptions!)
                    {
                        var item = FindGlItem(gl.M, c.ItemCode);
                        if (item != null && item.Type == ItemType.Inventory)
                            consumeEntries.Add((item.Name, c.Qty, c.Lot, c.Serial));
                    }
                }
                else if (bomForAutoConsume != null && (req.GoodQty + req.ScrapQty) > 0m)
                {
                    var itemCostMap = BuildLiveItemUnitCostMap(gl, decimals);
                    var totalUnits = req.GoodQty + req.ScrapQty;
                    foreach (var line in bomForAutoConsume.Lines)
                    {
                        var qtyNeeded = Round6(totalUnits * line.QtyPer * (1m + line.ScrapPct / 100m));
                        if (qtyNeeded <= 0m) continue;
                        var item = FindGlItem(gl.M, line.ComponentItemCode);
                        if (item != null && item.Type == ItemType.Inventory)
                            consumeEntries.Add((item.Name, qtyNeeded, null, null));
                        else
                            fallbackNonInvMaterial += qtyNeeded * itemCostMap.GetValueOrDefault(line.ComponentItemCode);
                    }
                }

                var newIleNos = new List<int>();
                string? consumedDocNo = null;
                decimal realMaterialCost = 0m;

                if (consumeEntries.Count > 0 || addedCapacity > 0m)
                {
                    var postingDate = ResolvePostingDate(gl, bookId, req.PostingDate);
                    var wipAcc = ResolveAccount(gl, req.WipAccountCode, "生产成本/在产品(WIP)", ["1401", "1403", "1405"], '1');

                    string? locName = null;
                    if (consumeEntries.Count > 0)
                    {
                        var requestedLoc = string.IsNullOrWhiteSpace(req.LocationCode) ? order.LocationCode : req.LocationCode;
                        var locId = gl.M.RequireLocationId(requestedLoc, $"生产领料 {order.No}");
                        locName = gl.M.LocName(locId.Value);
                    }

                    string? capOffsetAcc = null;
                    if (addedCapacity > 0m)
                    {
                        capOffsetAcc = ResolveAccount(gl, req.CapacityOffsetAccountCode, "生产工费分配/应付职工薪酬", ["2211", "6602", "2241"], '2');
                    }

                    gl.Atomic(() =>
                    {
                        if (consumeEntries.Count > 0)
                        {
                            var consumeLines = consumeEntries.Select(e => new LineReq(
                                e.ItemName,
                                e.Qty,
                                0m,
                                null,
                                null,
                                0m,
                                0m,
                                $"生产领料 {order.No}",
                                Lot: e.Lot,
                                Serial: e.Serial,
                                OffsetAccount: wipAcc)).ToList();

                            var conDoc = GlOps.Post(gl, new DocReq("prod-consume", postingDate, null, locName, null, consumeLines));
                            conDoc.Origin = $"生产领料 {order.No}";
                            consumedDocNo = conDoc.No;
                            newIleNos.AddRange(conDoc.Lines.Select(l => l.IleNo).Where(n => n > 0).Distinct());
                            realMaterialCost = Round(
                                -gl.Values
                                    .Where(v => v.DocNo == conDoc.No && !v.IsAdjustment && v.EntryType != ValueEntryType.Variance)
                                    .Sum(v => v.Amount),
                                decimals);
                        }

                        if (addedCapacity > 0m)
                        {
                            var capMemo = $"生产工费归集：{order.No}（{order.ItemCode}，产能成本 {addedCapacity:N2}）";
                            var capDoc = GlOps.Post(gl, new DocReq("manual", postingDate, null, null, null,
                            [
                                JLine(wipAcc, addedCapacity, 0m, capMemo),
                                JLine(capOffsetAcc!, 0m, addedCapacity, capMemo)
                            ]));
                            capDoc.Origin = $"生产工费归集 {order.No}";
                        }

                        return 0;
                    });

                    gl.Save();
                }

                if (consumeEntries.Count > 0)
                    addedMaterial = Round(realMaterialCost + manualMaterial + fallbackNonInvMaterial, decimals);
                else
                    addedMaterial = Round(manualMaterial > 0m ? manualMaterial : fallbackNonInvMaterial, decimals);

                if (newIleNos.Count > 0)
                    order.ConsumedIleNos.AddRange(newIleNos);
                if (consumedDocNo != null)
                    order.ConsumptionDocNos.Add(consumedDocNo);

                order.QtyCompleted = Round6(order.QtyCompleted + req.GoodQty);
                order.QtyScrapped = Round6(order.QtyScrapped + req.ScrapQty);
                order.ActualMaterialCost = Round(order.ActualMaterialCost + addedMaterial, decimals);
                order.ActualCapacityCost = Round(order.ActualCapacityCost + addedCapacity, decimals);

                saved = store.UpdateProductionOrder(order);
            }
        }

        access.Log(actor, bookId, "mfg.shopfloor_reported", saved.No,
            $"生产订单 {saved.No} 报工：良品 +{req.GoodQty}，报废 +{req.ScrapQty}，材料 +{addedMaterial:N2}，产能 +{addedCapacity:N2}", true, ip);
        return saved;
    }

    /// Finishes a Released production order, posts real inventory production output (when finished item is an inventory item
    /// with positive completed qty) or falls back to a balanced G/L variance voucher for 100% scrapped / non-inventory orders.
    public FinishProductionOrderResult FinishOrder(
        int actorUserId,
        int bookId,
        int orderId,
        FinishProductionOrderReq? req = null,
        string? ip = null)
    {
        var actor = access.RequireActiveUser(actorUserId);
        access.RequirePermission(actorUserId, bookId, Permissions.GlPost);

        var gl = books.GetLiveBook(bookId);

        lock (_opLock)
        {
            var order = store.FindProductionOrderById(bookId, orderId)
                ?? throw new NotFoundDomainException($"生产订单不存在：#{orderId}");

            if (order.Status != ProductionOrderStatus.Released)
                throw new ArgumentException($"生产订单 {order.No} 当前状态为 {order.Status}，只有 Released 状态才能完工结转");

            lock (gl)
            {
                var decimals = Math.Clamp(gl.M.Company.AmountDecimals, 0, 4);
                var totalActual = Round(order.ActualMaterialCost + order.ActualCapacityCost + order.SubcontractCost, decimals);
                var stdOutputValue = Round(order.StandardUnitCost * order.QtyCompleted, decimals);
                var variance = Round(totalActual - stdOutputValue, decimals);

                string? glDocNo = null;
                string? outputDocNo = null;

                var fgItem = FindGlItem(gl.M, order.ItemCode);
                if (fgItem != null && fgItem.Type == ItemType.Inventory && order.QtyCompleted > 0m)
                {
                    var postingDate = ResolvePostingDate(gl, bookId, req?.PostingDate);
                    var requestedLoc = string.IsNullOrWhiteSpace(req?.LocationCode) ? order.LocationCode : req.LocationCode;
                    var locId = gl.M.RequireLocationId(requestedLoc, $"生产完工 {order.No}");
                    var locName = gl.M.LocName(locId.Value);
                    var wipAcc = ResolveAccount(gl, req?.WipAccountCode, "生产成本/在产品(WIP)", ["1401", "1403", "1405"], '1');

                    var memo = string.IsNullOrWhiteSpace(req?.Description)
                        ? $"生产完工入库：{order.No}（{order.ItemCode} 完工 {order.QtyCompleted}，标准 {stdOutputValue:N2}，实际 {totalActual:N2}，差异 {variance:N2}）"
                        : req.Description.Trim();

                    var outDoc = GlOps.Post(gl, new DocReq("prod-output", postingDate, null, locName, null,
                    [
                        new LineReq(
                            fgItem.Name,
                            order.QtyCompleted,
                            0m,
                            null,
                            null,
                            0m,
                            0m,
                            memo,
                            Dept: req?.Dept,
                            Project: req?.Project,
                            Lot: req?.Lot,
                            Serial: req?.Serial,
                            Expiry: req?.Expiry,
                            CostAmount: totalActual,
                            SourceIleNos: order.ConsumedIleNos.Count > 0 ? order.ConsumedIleNos.ToList() : null,
                            OffsetAccount: wipAcc)
                    ], Dept: req?.Dept, Project: req?.Project));
                    outDoc.Origin = $"生产完工 {order.No}";

                    var extraCost = Round(order.ActualCapacityCost + order.SubcontractCost, decimals);
                    var outIleNos = outDoc.Lines.Select(l => l.IleNo).Where(n => n > 0).Distinct().ToList();
                    if (extraCost != 0m && outIleNos.Count > 0)
                    {
                        foreach (var ileNo in outIleNos)
                        {
                            var ile = gl.Iles[ileNo - 1];
                            ile.ExtraOutputCost = ile.SourceIleNos is { Count: > 0 }
                                ? extraCost
                                : Round(extraCost * (Math.Abs(ile.Qty) / order.QtyCompleted), decimals);
                        }
                    }

                    gl.Save();
                    outputDocNo = outDoc.No;
                    glDocNo = outDoc.No;
                }
                else if (stdOutputValue > 0m || totalActual > 0m)
                {
                    var postingDate = ResolvePostingDate(gl, bookId, req?.PostingDate);
                    var fgAcc = ResolveAccount(gl, req?.FinishedGoodsAccountCode, "产成品存货", ["1405", "1403", "1401"], '1');
                    var wipAcc = ResolveAccount(gl, req?.WipAccountCode, "生产成本/在产品(WIP)", ["1401", "1403", "1405"], '1');
                    var varAcc = ResolveAccount(gl, req?.VarianceAccountCode, "生产成本差异", ["640101", "640103", "6602", "6711"], '6');

                    var memo = string.IsNullOrWhiteSpace(req?.Description)
                        ? $"生产完工结转及差异：{order.No}（{order.ItemCode} 完工 {order.QtyCompleted}，标准 {stdOutputValue:N2}，实际 {totalActual:N2}，差异 {variance:N2}）"
                        : req.Description.Trim();

                    var lines = new List<LineReq>();
                    if (stdOutputValue > 0m)
                        lines.Add(JLine(fgAcc, stdOutputValue, 0m, memo, req?.Dept, req?.Project));

                    if (variance > 0m)
                        lines.Add(JLine(varAcc, variance, 0m, $"{memo} [不利差异]", req?.Dept, req?.Project));
                    else if (variance < 0m)
                        lines.Add(JLine(varAcc, 0m, Math.Abs(variance), $"{memo} [有利差异]", req?.Dept, req?.Project));

                    if (totalActual > 0m)
                        lines.Add(JLine(wipAcc, 0m, totalActual, memo, req?.Dept, req?.Project));

                    var doc = PostGlVoucher(gl, postingDate, lines, req?.Dept, req?.Project);
                    glDocNo = doc.No;
                }

                order.TotalVariance = variance;
                order.OutputDocNo = outputDocNo;
                order.FinishedGlDocNo = glDocNo;
                order.Status = ProductionOrderStatus.Finished;
                var saved = store.UpdateProductionOrder(order);

                access.Log(actor, bookId, "mfg.order_finished", saved.No,
                    $"生产订单 {saved.No} 完工结转：标准 {stdOutputValue:N2}，实际 {totalActual:N2}，差异 {variance:N2}，凭证 {glDocNo ?? "无"}", true, ip);

                return new FinishProductionOrderResult(saved, stdOutputValue, totalActual, variance, glDocNo);
            }
        }
    }

    // ---------- Subcontracting ----------

    public IReadOnlyList<SubcontractOrder> ListSubcontracts(int bookId, int? productionOrderId = null) =>
        store.ListSubcontractOrders(bookId, productionOrderId);

    public SubcontractOrder CreateSubcontract(int actorUserId, int bookId, CreateSubcontractReq req, string? ip = null)
    {
        var actor = access.RequireActiveUser(actorUserId);
        access.RequirePermission(actorUserId, bookId, Permissions.GlPost);
        books.RequireModuleFeature(bookId, ModuleFeature.Subcontracting);

        var vendorCode = AccessControlService.NormalizeRequired(req.VendorCode, "委外供应商编码");
        if (req.OperationNo <= 0)
            throw new ArgumentException("委外工序号（OperationNo）必须大于 0");
        if (req.QtySent <= 0m)
            throw new ArgumentException("委外发出数量（QtySent）必须大于 0");
        if (req.UnitFee < 0m)
            throw new ArgumentException("委外加工单价（UnitFee）不能为负数");

        var gl = books.GetLiveBook(bookId);
        int decimals;
        lock (gl)
        {
            decimals = Math.Clamp(gl.M.Company.AmountDecimals, 0, 4);
        }

        SubcontractOrder created;
        lock (_opLock)
        {
            var prodOrder = store.FindProductionOrderById(bookId, req.ProductionOrderId)
                ?? throw new NotFoundDomainException($"生产订单不存在：#{req.ProductionOrderId}");

            if (prodOrder.Status is ProductionOrderStatus.Finished or ProductionOrderStatus.Cancelled)
                throw new ArgumentException($"生产订单 {prodOrder.No} 当前状态为 {prodOrder.Status}，不能创建委外加工单");

            var unitFee = req.UnitFee;
            if (unitFee == 0m && !string.IsNullOrWhiteSpace(prodOrder.RoutingCode))
            {
                var rtg = ResolveRoutingForUse(bookId, prodOrder.RoutingCode, requireCertified: false);
                var op = rtg?.Operations.FirstOrDefault(o => o.OpNo == req.OperationNo);
                if (op != null && op.SubcontractUnitFee > 0m)
                    unitFee = op.SubcontractUnitFee;
            }

            var no = string.IsNullOrWhiteSpace(req.No)
                ? GenerateNextSubcontractNo(bookId)
                : NormalizeCode(req.No, "委外单号");

            if (store.FindSubcontractOrderByNo(bookId, no) != null)
                throw new ConflictDomainException($"委外加工单号已存在：{no}");

            created = store.AddSubcontractOrder(new SubcontractOrder
            {
                BookId = bookId,
                No = no,
                ProductionOrderId = prodOrder.Id,
                VendorCode = vendorCode,
                OperationNo = req.OperationNo,
                QtySent = req.QtySent,
                QtyReceived = 0m,
                UnitFee = unitFee,
                TotalFee = Round(req.QtySent * unitFee, decimals),
                SettledGlDocNo = null,
                Status = SubcontractOrderStatus.Sent
            });
        }

        access.Log(actor, bookId, "mfg.subcontract_created", created.No,
            $"创建委外加工单 {created.No}（生产订单 #{created.ProductionOrderId}，供应商 {created.VendorCode}，工序 {created.OperationNo}，数量 {created.QtySent}）", true, ip);
        return created;
    }

    public SettleSubcontractResult ReceiveAndSettleSubcontract(
        int actorUserId,
        int bookId,
        int subcontractId,
        SettleSubcontractReq? req = null,
        string? ip = null)
    {
        var actor = access.RequireActiveUser(actorUserId);
        access.RequirePermission(actorUserId, bookId, Permissions.GlPost);
        books.RequireModuleFeature(bookId, ModuleFeature.Subcontracting);

        var gl = books.GetLiveBook(bookId);

        lock (_opLock)
        {
            var sub = store.FindSubcontractOrderById(bookId, subcontractId)
                ?? throw new NotFoundDomainException($"委外加工单不存在：#{subcontractId}");

            if (sub.Status is SubcontractOrderStatus.Settled or SubcontractOrderStatus.Cancelled)
                throw new ArgumentException($"委外加工单 {sub.No} 当前状态为 {sub.Status}，不能重复结算");

            var prodOrder = store.FindProductionOrderById(bookId, sub.ProductionOrderId)
                ?? throw new NotFoundDomainException($"关联生产订单不存在：#{sub.ProductionOrderId}");

            if (prodOrder.Status is ProductionOrderStatus.Finished or ProductionOrderStatus.Cancelled)
                throw new ArgumentException($"关联生产订单 {prodOrder.No} 已处于 {prodOrder.Status} 状态，不能结算委外费用");

            var remaining = sub.QtySent - sub.QtyReceived;
            var qtyReceived = req?.QtyReceived ?? remaining;
            if (qtyReceived <= 0m)
                throw new ArgumentException("委外收货数量（QtyReceived）必须大于 0");
            if (qtyReceived > remaining)
                throw new ArgumentException($"委外收货数量 {qtyReceived} 超过剩余未收数量 {remaining}");

            var unitFee = req?.UnitFeeOverride ?? sub.UnitFee;
            if (unitFee < 0m)
                throw new ArgumentException("委外加工单价不能为负数");

            lock (gl)
            {
                var decimals = Math.Clamp(gl.M.Company.AmountDecimals, 0, 4);
                var fee = Round(qtyReceived * unitFee, decimals);

                string? glDocNo = null;
                if (fee > 0m)
                {
                    var postingDate = ResolvePostingDate(gl, bookId, req?.PostingDate);
                    var wipAcc = ResolveAccount(gl, req?.WipAccountCode, "委外加工成本/WIP", ["1401", "640101", "1403", "1405"], '1');
                    var apAcc = ResolveAccount(gl, req?.PayablesAccountCode, "应付委外加工费", ["2202", "2241"], '2');

                    var memo = string.IsNullOrWhiteSpace(req?.Description)
                        ? $"委外加工收货结算：{sub.No}（生产订单 {prodOrder.No} 工序 {sub.OperationNo}，供应商 {sub.VendorCode}，数量 {qtyReceived} × {unitFee:N2}）"
                        : req.Description.Trim();

                    var doc = PostGlVoucher(gl, postingDate,
                    [
                        JLine(wipAcc, fee, 0m, memo, req?.Dept, req?.Project),
                        JLine(apAcc, 0m, fee, memo, req?.Dept, req?.Project)
                    ], req?.Dept, req?.Project);
                    glDocNo = doc.No;
                }

                var wasFirstReceipt = sub.QtyReceived == 0m;
                sub.QtyReceived = Round6(sub.QtyReceived + qtyReceived);
                sub.UnitFee = unitFee;
                sub.TotalFee = wasFirstReceipt ? fee : Round(sub.TotalFee + fee, decimals);
                sub.SettledGlDocNo = glDocNo ?? sub.SettledGlDocNo;
                sub.Status = sub.QtyReceived >= sub.QtySent
                    ? SubcontractOrderStatus.Settled
                    : SubcontractOrderStatus.Received;

                prodOrder.SubcontractCost = Round(prodOrder.SubcontractCost + fee, decimals);

                var savedSub = store.UpdateSubcontractOrder(sub);
                var savedOrder = store.UpdateProductionOrder(prodOrder);

                access.Log(actor, bookId, "mfg.subcontract_settled", savedSub.No,
                    $"委外单 {savedSub.No} 收货结算 {qtyReceived} 件，费用 {fee:N2}，凭证 {glDocNo ?? "无"}", true, ip);

                return new SettleSubcontractResult(savedSub, savedOrder, fee, glDocNo);
            }
        }
    }

    // ---------- Internal Rollup, Graph Validation & G/L Helpers ----------

    (decimal UnitCost, bool RolledUp) ResolveComponentUnitCost(
        int bookId,
        string componentItemCode,
        DateTime asOf,
        int decimals,
        Dictionary<string, decimal> itemCostMap,
        Dictionary<string, decimal> memo,
        HashSet<string> visiting,
        int depth)
    {
        if (memo.TryGetValue(componentItemCode, out var cached))
            return (cached, store.FindCertifiedBomForItem(bookId, componentItemCode, asOf) != null);

        if (depth > MaxBomDepth)
            throw new ArgumentException($"BOM 标准成本卷算超过最大层级（{MaxBomDepth}）：{componentItemCode}");

        var subBom = store.FindCertifiedBomForItem(bookId, componentItemCode, asOf);
        if (subBom == null)
        {
            var purchased = itemCostMap.GetValueOrDefault(componentItemCode);
            memo[componentItemCode] = purchased;
            return (purchased, false);
        }

        if (!visiting.Add(componentItemCode))
            throw new ArgumentException($"检测到循环 BOM 结构：{componentItemCode}");

        decimal subTotal = 0m;
        foreach (var child in subBom.Lines)
        {
            var effQty = child.QtyPer * (1m + child.ScrapPct / 100m);
            var (childCost, _) = ResolveComponentUnitCost(bookId, child.ComponentItemCode, asOf, decimals, itemCostMap, memo, visiting, depth + 1);
            subTotal += effQty * childCost;
        }

        visiting.Remove(componentItemCode);
        var rounded = Round(subTotal, decimals);
        memo[componentItemCode] = rounded;
        return (rounded, true);
    }

    static Dictionary<string, decimal> BuildLiveItemUnitCostMap(GlBook gl, int decimals)
    {
        var map = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in gl.M.Items)
        {
            decimal unitCost;
            if (item.StandardCost > 0m)
            {
                unitCost = item.StandardCost;
            }
            else
            {
                var qty = gl.ItemQty(item.Id);
                if (qty > 0m)
                {
                    var val = gl.ItemValue(item.Id);
                    unitCost = Round(Math.Max(0m, val / qty), decimals);
                }
                else
                {
                    unitCost = Math.Max(0m, item.UnitPrice);
                }
            }

            if (!string.IsNullOrWhiteSpace(item.No))
                map[item.No.Trim().ToUpperInvariant()] = unitCost;
            if (!string.IsNullOrWhiteSpace(item.Name))
                map[item.Name.Trim().ToUpperInvariant()] = unitCost;
        }
        return map;
    }

    void EnsureAcyclicBomGraph(int bookId, ProductionBom candidate)
    {
        // Build adjacency map of certified BOMs + candidate
        var adj = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var b in store.ListBoms(bookId))
        {
            if (b.Id == candidate.Id || b.Status != BomStatus.Certified) continue;
            if (!adj.TryGetValue(b.ParentItemCode, out var list))
                adj[b.ParentItemCode] = list = [];
            list.AddRange(b.Lines.Select(l => l.ComponentItemCode));
        }

        if (!adj.TryGetValue(candidate.ParentItemCode, out var candList))
            adj[candidate.ParentItemCode] = candList = [];
        candList.AddRange(candidate.Lines.Select(l => l.ComponentItemCode));

        var visiting = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void Dfs(string node, int depth)
        {
            if (depth > MaxBomDepth)
                throw new ArgumentException($"BOM 层级过深或存在循环引用：{node}");
            if (!visiting.Add(node))
                throw new ArgumentException($"检测到循环 BOM 引用：{node}");
            if (adj.TryGetValue(node, out var children))
            {
                foreach (var child in children)
                {
                    if (!visited.Contains(child))
                        Dfs(child, depth + 1);
                }
            }
            visiting.Remove(node);
            visited.Add(node);
        }

        Dfs(candidate.ParentItemCode, 0);
    }

    ProductionBom? ResolveBomForUse(int bookId, string bomCode, DateTime asOf, bool requireCertified)
    {
        var certified = store.FindLatestCertifiedBom(bookId, bomCode, asOf)
            ?? store.FindLatestCertifiedBom(bookId, bomCode, null);
        if (certified != null || requireCertified)
            return certified;

        return store.ListBoms(bookId, code: bomCode)
            .Where(b => b.Status != BomStatus.Closed)
            .OrderByDescending(b => b.EffectiveFrom)
            .ThenByDescending(b => b.Id)
            .FirstOrDefault();
    }

    Routing? ResolveRoutingForUse(int bookId, string routingCode, bool requireCertified)
    {
        var certified = store.FindLatestCertifiedRouting(bookId, routingCode);
        if (certified != null || requireCertified)
            return certified;

        return store.ListRoutings(bookId, code: routingCode)
            .Where(r => r.Status != BomStatus.Closed)
            .OrderByDescending(r => r.Id)
            .FirstOrDefault();
    }

    List<RoutingOperation> NormalizeAndValidateRoutingOps(int bookId, List<RoutingOperationReq>? reqOps, bool requireUnblockedWorkCenters)
    {
        if (reqOps == null || reqOps.Count == 0)
            throw new ArgumentException("工艺路线至少需要包含一道工序（Operations）");

        var ops = reqOps.Select(o => new RoutingOperation
        {
            OpNo = o.OpNo,
            WorkCenterCode = NormalizeCode(o.WorkCenterCode, "工作中心编号"),
            Description = o.Description?.Trim() ?? "",
            SetupMinutes = o.SetupMinutes,
            RunMinutesPerUnit = o.RunMinutesPerUnit,
            IsSubcontracted = o.IsSubcontracted,
            SubcontractUnitFee = o.SubcontractUnitFee
        }).OrderBy(o => o.OpNo).ToList();

        ValidateExistingRoutingOps(bookId, ops, requireUnblockedWorkCenters);
        return ops;
    }

    void ValidateExistingRoutingOps(int bookId, List<RoutingOperation> ops, bool requireUnblockedWorkCenters)
    {
        if (ops.Count == 0)
            throw new ArgumentException("工艺路线至少需要包含一道工序");

        var seen = new HashSet<int>();
        foreach (var op in ops)
        {
            if (op.OpNo <= 0)
                throw new ArgumentException($"工序号（OpNo）必须大于 0：{op.OpNo}");
            if (!seen.Add(op.OpNo))
                throw new ArgumentException($"工艺路线包含重复工序号：{op.OpNo}");
            if (op.SetupMinutes < 0m || op.RunMinutesPerUnit < 0m)
                throw new ArgumentException($"工序 {op.OpNo} 的准备工时和单件运行工时不能为负数");
            if (op.SubcontractUnitFee < 0m)
                throw new ArgumentException($"工序 {op.OpNo} 的委外单价不能为负数");

            var wc = store.FindWorkCenterByCode(bookId, op.WorkCenterCode)
                ?? throw new NotFoundDomainException($"工序 {op.OpNo} 引用的工作中心不存在：{op.WorkCenterCode}");
            if (requireUnblockedWorkCenters && wc.Blocked)
                throw new ArgumentException($"工序 {op.OpNo} 引用的工作中心 {wc.Code} 已冻结");
        }
    }

    static List<ProductionBomLine> NormalizeAndValidateBomLines(string parentItemCode, List<BomLineReq>? reqLines)
    {
        if (reqLines == null || reqLines.Count == 0)
            throw new ArgumentException("生产 BOM 至少需要一行子件明细（Lines）");

        var lines = reqLines.Select(l => new ProductionBomLine
        {
            ComponentItemCode = NormalizeItemKey(l.ComponentItemCode, "子件物料编码"),
            QtyPer = l.QtyPer,
            ScrapPct = l.ScrapPct
        }).ToList();

        ValidateBomLines(parentItemCode, lines);
        return lines;
    }

    static void ValidateBomLines(string parentItemCode, List<ProductionBomLine> lines)
    {
        if (lines.Count == 0)
            throw new ArgumentException("生产 BOM 至少需要一行子件明细");

        foreach (var l in lines)
        {
            if (l.ComponentItemCode.Equals(parentItemCode, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException($"生产 BOM 禁止循环引用父项物料自身：{parentItemCode}");
            if (l.QtyPer <= 0m)
                throw new ArgumentException($"子件 {l.ComponentItemCode} 的单位用量（QtyPer）必须大于 0");
            if (l.ScrapPct < 0m || l.ScrapPct > 100m)
                throw new ArgumentException($"子件 {l.ComponentItemCode} 的损耗率（ScrapPct）必须在 0 ~ 100 之间");
        }
    }

    static void ValidateWorkCenterRates(decimal capacityMinutesPerDay, decimal directCostPerMinute, decimal overheadRatePct)
    {
        if (capacityMinutesPerDay <= 0m)
            throw new ArgumentException("日可用产能（CapacityMinutesPerDay）必须大于 0");
        if (directCostPerMinute < 0m)
            throw new ArgumentException("单位分钟直接成本（DirectCostPerMinute）不能为负数");
        if (overheadRatePct < 0m)
            throw new ArgumentException("制造费用分摊率（OverheadRatePct）不能为负数");
    }

    string GenerateNextProductionOrderNo(int bookId)
    {
        var count = store.ListProductionOrders(bookId).Count;
        for (var i = count + 1; i < count + 10000; i++)
        {
            var candidate = $"MO-{i:0000}";
            if (store.FindProductionOrderByNo(bookId, candidate) == null)
                return candidate;
        }
        return $"MO-{DateTime.UtcNow:yyyyMMddHHmmss}";
    }

    string GenerateNextSubcontractNo(int bookId)
    {
        var count = store.ListSubcontractOrders(bookId).Count;
        for (var i = count + 1; i < count + 10000; i++)
        {
            var candidate = $"SUB-{i:0000}";
            if (store.FindSubcontractOrderByNo(bookId, candidate) == null)
                return candidate;
        }
        return $"SUB-{DateTime.UtcNow:yyyyMMddHHmmss}";
    }

    // ---------- G/L Bridge Helpers ----------

    static Item? FindGlItem(BcMaster m, string itemCode)
    {
        if (string.IsNullOrWhiteSpace(itemCode)) return null;
        var key = itemCode.Trim();
        return m.Items.FirstOrDefault(i =>
            i.No.Equals(key, StringComparison.OrdinalIgnoreCase) ||
            i.Name.Equals(key, StringComparison.OrdinalIgnoreCase));
    }

    static LineReq JLine(string accountCode, decimal debit, decimal credit, string memo, string? dept = null, string? project = null) =>
        new(null, 0m, 0m, null, accountCode, debit, credit, memo, Dept: dept, Project: project);

    static GlDoc PostGlVoucher(GlBook gl, DateTime postingDate, List<LineReq> lines, string? dept = null, string? project = null)
    {
        var doc = GlOps.Post(gl, new DocReq("manual", postingDate.Date, null, null, null, lines, Dept: dept, Project: project));
        gl.Save();
        return doc;
    }

    DateTime ResolvePostingDate(GlBook gl, int bookId, DateTime? requested)
    {
        if (requested is DateTime d) return d.Date;
        var today = clock.TodayInBook(bookId);
        if (gl.InRange(today)) return today;
        return today < gl.AllowFrom ? gl.AllowFrom.Date : gl.AllowTo.Date;
    }

    static string ResolveAccount(GlBook gl, string? requested, string roleLabel, string[] fallbackCodes, char fallbackPrefix)
    {
        if (!string.IsNullOrWhiteSpace(requested))
        {
            var trimmed = requested.Trim();
            var acc = gl.M.Accounts.FirstOrDefault(a => a.Code.Equals(trimmed, StringComparison.OrdinalIgnoreCase))
                ?? throw new ArgumentException($"{roleLabel} G/L 科目不存在：{trimmed}");
            if (gl.InfoOf(acc.Id).Type != AccType.Posting)
                throw new ArgumentException($"{roleLabel} G/L 科目 {acc.Code}（{acc.Name}）不是过账科目");
            return acc.Code;
        }

        foreach (var c in fallbackCodes)
        {
            var acc = gl.M.Accounts.FirstOrDefault(a => a.Code.Equals(c, StringComparison.OrdinalIgnoreCase));
            if (acc != null && gl.InfoOf(acc.Id).Type == AccType.Posting)
                return acc.Code;
        }

        var byPrefix = gl.M.Accounts
            .OrderBy(a => a.Code, StringComparer.Ordinal)
            .FirstOrDefault(a => a.Code.StartsWith(fallbackPrefix) && gl.InfoOf(a.Id).Type == AccType.Posting);
        if (byPrefix != null)
            return byPrefix.Code;

        throw new ArgumentException($"找不到可用的{roleLabel}过账科目，请显式指定科目代码");
    }

    // ---------- Normalization & Parsing Helpers ----------

    static string NormalizeCode(string? raw, string label)
    {
        var code = AccessControlService.NormalizeRequired(raw, label).ToUpperInvariant();
        if (code.Length > 32 || code.Any(c => !(char.IsLetterOrDigit(c) || c == '-' || c == '_' || c == '.')))
            throw new ArgumentException($"{label}仅允许 1-32 位字母、数字、连字符、下划线或点号");
        return code;
    }

    static string NormalizeItemKey(string? raw, string label) =>
        AccessControlService.NormalizeRequired(raw, label).ToUpperInvariant();

    static decimal Round(decimal value, int precision) =>
        Math.Round(value, Math.Clamp(precision, 0, 4), MidpointRounding.AwayFromZero);

    static decimal Round6(decimal value) =>
        Math.Round(value, 6, MidpointRounding.AwayFromZero);

    static BomStatus ParseBomStatus(string raw) => raw.Trim().ToLowerInvariant() switch
    {
        "new" or "新建" or "草稿" => BomStatus.New,
        "certified" or "已认证" or "启用" => BomStatus.Certified,
        "closed" or "已关闭" => BomStatus.Closed,
        _ => throw new ArgumentException($"不支持的状态：{raw}（可选：New / Certified / Closed）")
    };

    static ProductionOrderStatus ParseOrderStatus(string raw) => raw.Trim().ToLowerInvariant() switch
    {
        "planned" or "计划" => ProductionOrderStatus.Planned,
        "firmplanned" or "firm_planned" or "firm-planned" or "确认计划" => ProductionOrderStatus.FirmPlanned,
        "released" or "已下达" => ProductionOrderStatus.Released,
        "finished" or "已完工" => ProductionOrderStatus.Finished,
        "cancelled" or "canceled" or "已取消" => ProductionOrderStatus.Cancelled,
        _ => throw new ArgumentException($"不支持的生产订单状态：{raw}（可选：Planned / FirmPlanned / Released / Finished / Cancelled）")
    };

    /// What this service holds that still uses a 模块功能: routings and work centers, subcontract orders not settled or cancelled.
    public List<string> ModuleFeatureUse(int bookId, ModuleFeature f) => f switch
    {
        ModuleFeature.Routings => FeatureSwitches.Few(store.ListRoutings(bookId).Select(r => $"工艺路线 {r.Code}")
            .Concat(store.ListWorkCenters(bookId).Select(w => $"工作中心 {w.Code}"))),
        ModuleFeature.Subcontracting => FeatureSwitches.Few(store.ListSubcontractOrders(bookId)
            .Where(s => s.Status is SubcontractOrderStatus.Open or SubcontractOrderStatus.Sent or SubcontractOrderStatus.Received)
            .Select(s => $"未结算的委外单 {s.No}")),
        _ => []
    };
}
