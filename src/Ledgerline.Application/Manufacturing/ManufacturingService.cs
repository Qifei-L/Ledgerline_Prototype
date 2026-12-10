using Ledgerline.Application.Governance;
using Ledgerline.Application.Platform;
using Ledgerline.Domain.Abstractions;
using Ledgerline.Domain.Manufacturing;
using Ledgerline.Domain.Platform;
using Ledgerline.Domain.Abstractions.BookStore;
using Ledgerline.Domain.GeneralLedger;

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
/// Every method goes through BookCommandExecutor (permissions, this book's lock, saving, audit); what is returned is a copy.
public sealed class ManufacturingService(
    IManufacturingStore store,
    BookCommandExecutor exec)
{
    const int MaxBomDepth = 50;
    readonly object _opLock = new();

    static ApprovalRequirement NoPosting => L.Cached<ApprovalRequirement>(() => ApprovalRequirement.Exempt(L.T("Changes production records only; nothing is posted")));
    static ApprovalRequirement MfgPosting => L.Cached<ApprovalRequirement>(() => ApprovalRequirement.Exempt(L.T("Production consumption, labor, output and subcontracting settlement vouchers keep the original no-approval behavior")));

    // ---------- Production BOM CRUD & Certification ----------

    public IReadOnlyList<ProductionBom> ListBoms(Caller caller, string? code = null, string? parentItemCode = null) =>
        exec.Read(caller, Permissions.GlRead, gl => Snapshot.CopyAll(store.ListBoms(caller.BookId, code, parentItemCode)));

    public ProductionBom CreateBom(Caller caller, CreateBomReq req) =>
        exec.Write(caller, Permissions.GlPost, NoPosting, AuditAction.MfgBomCreated, gl =>
    {
        var bookId = caller.BookId;
        var code = NormalizeCode(req.Code, L.T("BOM no."));
        var version = string.IsNullOrWhiteSpace(req.Version) ? "V1" : NormalizeCode(req.Version, L.T("BOM version"));
        var parentItem = NormalizeItemKey(req.ParentItemCode, L.T("Parent item code"));
        var status = string.IsNullOrWhiteSpace(req.Status) ? BomStatus.New : ParseBomStatus(req.Status);
        var lines = NormalizeAndValidateBomLines(parentItem, req.Lines);

        ProductionBom created;
        lock (_opLock)
        {
            if (store.FindBomByCodeVersion(bookId, code, version) != null)
                throw new ConflictDomainException(L.T("Production BOM already exists: {0} ({1})", code, version));

            var candidate = new ProductionBom
            {
                BookId = bookId,
                Code = code,
                Version = version,
                ParentItemCode = parentItem,
                Status = status,
                EffectiveFrom = (req.EffectiveFrom ?? exec.TodayInBook(bookId)).Date,
                Lines = lines
            };

            if (status == BomStatus.Certified)
                EnsureAcyclicBomGraph(bookId, candidate);

            created = store.AddBom(candidate);
        }

        return Snapshot.Copy(created);
    }, r => $"{r.Code}:{r.Version}");

    public ProductionBom UpdateBom(Caller caller, int bomId, UpdateBomReq req) =>
        exec.Write(caller, Permissions.GlPost, NoPosting, AuditAction.MfgBomUpdated, gl =>
    {
        var bookId = caller.BookId;
        ProductionBom saved;
        lock (_opLock)
        {
            var existing = store.FindBomById(bookId, bomId)
                ?? throw new NotFoundDomainException(L.T("Production BOM does not exist: #{0}", bomId));

            if (existing.Status == BomStatus.Closed && req.Status == null)
                throw new ArgumentException(L.T("Production BOM {0} ({1}) is closed and cannot be changed", existing.Code, existing.Version));

            if (req.ParentItemCode != null)
                existing.ParentItemCode = NormalizeItemKey(req.ParentItemCode, L.T("Parent item code"));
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

        return Snapshot.Copy(saved);
    }, r => $"{r.Code}:{r.Version}");

    public ProductionBom CertifyBom(Caller caller, int bomId) =>
        exec.Write(caller, Permissions.GlPost, NoPosting, AuditAction.MfgBomCertified, gl =>
    {
        var bookId = caller.BookId;
        ProductionBom saved;
        lock (_opLock)
        {
            var bom = store.FindBomById(bookId, bomId)
                ?? throw new NotFoundDomainException(L.T("Production BOM does not exist: #{0}", bomId));

            if (bom.Status == BomStatus.Closed)
                throw new ArgumentException(L.T("Production BOM {0} ({1}) is closed and cannot be certified", bom.Code, bom.Version));

            ValidateBomLines(bom.ParentItemCode, bom.Lines);
            bom.Status = BomStatus.Certified;
            EnsureAcyclicBomGraph(bookId, bom);
            saved = store.UpdateBom(bom);
        }

        return Snapshot.Copy(saved);
    }, r => $"{r.Code}:{r.Version}");

    public ProductionBom CloseBom(Caller caller, int bomId) =>
        exec.Write(caller, Permissions.GlPost, NoPosting, AuditAction.MfgBomClosed, gl =>
    {
        ProductionBom saved;
        lock (_opLock)
        {
            var bom = store.FindBomById(caller.BookId, bomId)
                ?? throw new NotFoundDomainException(L.T("Production BOM does not exist: #{0}", bomId));

            bom.Status = BomStatus.Closed;
            saved = store.UpdateBom(bom);
        }

        return Snapshot.Copy(saved);
    }, r => $"{r.Code}:{r.Version}");

    // ---------- Work Center CRUD ----------

    public IReadOnlyList<WorkCenter> ListWorkCenters(Caller caller) =>
        exec.Read(caller, Permissions.GlRead, gl => Snapshot.CopyAll(store.ListWorkCenters(caller.BookId)));

    public WorkCenter CreateWorkCenter(Caller caller, CreateWorkCenterReq req) =>
        exec.Write(caller, Permissions.GlPost, NoPosting, AuditAction.MfgWorkCenterCreated, gl =>
    {
        gl.M.RequireModuleFeature(ModuleFeature.Routings);
        var bookId = caller.BookId;

        var code = NormalizeCode(req.Code, L.T("Work center no."));
        var name = AccessControlService.NormalizeRequired(req.Name, L.T("Work center name"));
        ValidateWorkCenterRates(req.CapacityMinutesPerDay, req.DirectCostPerMinute, req.OverheadRatePct);

        WorkCenter created;
        lock (_opLock)
        {
            if (store.WorkCenterCodeExists(bookId, code))
                throw new ConflictDomainException(L.T("Work center no. already exists: {0}", code));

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

        return Snapshot.Copy(created);
    }, r => r.Code);

    public WorkCenter UpdateWorkCenter(Caller caller, int workCenterId, UpdateWorkCenterReq req) =>
        exec.Write(caller, Permissions.GlPost, NoPosting, AuditAction.MfgWorkCenterUpdated, gl =>
    {
        gl.M.RequireModuleFeature(ModuleFeature.Routings);

        WorkCenter saved;
        lock (_opLock)
        {
            var wc = store.FindWorkCenterById(caller.BookId, workCenterId)
                ?? throw new NotFoundDomainException(L.T("Work center does not exist: #{0}", workCenterId));

            if (req.Name != null) wc.Name = AccessControlService.NormalizeRequired(req.Name, L.T("Work center name"));
            if (req.CapacityMinutesPerDay is decimal cap) wc.CapacityMinutesPerDay = cap;
            if (req.DirectCostPerMinute is decimal direct) wc.DirectCostPerMinute = direct;
            if (req.OverheadRatePct is decimal ovhd) wc.OverheadRatePct = ovhd;
            if (req.Blocked is bool blk) wc.Blocked = blk;

            ValidateWorkCenterRates(wc.CapacityMinutesPerDay, wc.DirectCostPerMinute, wc.OverheadRatePct);
            saved = store.UpdateWorkCenter(wc);
        }

        return Snapshot.Copy(saved);
    }, r => r.Code);

    // ---------- Routing CRUD & Certification ----------

    public IReadOnlyList<Routing> ListRoutings(Caller caller, string? code = null) =>
        exec.Read(caller, Permissions.GlRead, gl => Snapshot.CopyAll(store.ListRoutings(caller.BookId, code)));

    public Routing CreateRouting(Caller caller, CreateRoutingReq req) =>
        exec.Write(caller, Permissions.GlPost, NoPosting, AuditAction.MfgRoutingCreated, gl =>
    {
        gl.M.RequireModuleFeature(ModuleFeature.Routings);
        var bookId = caller.BookId;

        var code = NormalizeCode(req.Code, L.T("Routing no."));
        var version = string.IsNullOrWhiteSpace(req.Version) ? "V1" : NormalizeCode(req.Version, L.T("Routing version"));
        var status = string.IsNullOrWhiteSpace(req.Status) ? BomStatus.New : ParseBomStatus(req.Status);

        Routing created;
        lock (_opLock)
        {
            if (store.FindRoutingByCodeVersion(bookId, code, version) != null)
                throw new ConflictDomainException(L.T("Routing already exists: {0} ({1})", code, version));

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

        return Snapshot.Copy(created);
    }, r => $"{r.Code}:{r.Version}");

    public Routing UpdateRouting(Caller caller, int routingId, UpdateRoutingReq req) =>
        exec.Write(caller, Permissions.GlPost, NoPosting, AuditAction.MfgRoutingUpdated, gl =>
    {
        gl.M.RequireModuleFeature(ModuleFeature.Routings);
        var bookId = caller.BookId;

        Routing saved;
        lock (_opLock)
        {
            var rtg = store.FindRoutingById(bookId, routingId)
                ?? throw new NotFoundDomainException(L.T("Routing does not exist: #{0}", routingId));

            if (rtg.Status == BomStatus.Closed && req.Status == null)
                throw new ArgumentException(L.T("Routing {0} ({1}) is closed and cannot be changed", rtg.Code, rtg.Version));

            if (req.Status != null)
                rtg.Status = ParseBomStatus(req.Status);
            if (req.Operations != null)
                rtg.Operations = NormalizeAndValidateRoutingOps(bookId, req.Operations, requireUnblockedWorkCenters: rtg.Status == BomStatus.Certified);
            else if (rtg.Status == BomStatus.Certified)
                ValidateExistingRoutingOps(bookId, rtg.Operations, requireUnblockedWorkCenters: true);

            saved = store.UpdateRouting(rtg);
        }

        return Snapshot.Copy(saved);
    }, r => $"{r.Code}:{r.Version}");

    public Routing CertifyRouting(Caller caller, int routingId) =>
        exec.Write(caller, Permissions.GlPost, NoPosting, AuditAction.MfgRoutingCertified, gl =>
    {
        gl.M.RequireModuleFeature(ModuleFeature.Routings);
        var bookId = caller.BookId;

        Routing saved;
        lock (_opLock)
        {
            var rtg = store.FindRoutingById(bookId, routingId)
                ?? throw new NotFoundDomainException(L.T("Routing does not exist: #{0}", routingId));

            if (rtg.Status == BomStatus.Closed)
                throw new ArgumentException(L.T("Routing {0} ({1}) is closed and cannot be certified", rtg.Code, rtg.Version));

            ValidateExistingRoutingOps(bookId, rtg.Operations, requireUnblockedWorkCenters: true);
            rtg.Status = BomStatus.Certified;
            saved = store.UpdateRouting(rtg);
        }

        return Snapshot.Copy(saved);
    }, r => $"{r.Code}:{r.Version}");

    // ---------- Standard Cost Rollup ----------

    /// Bottom-up standard cost roll-up: component unit cost × (1 + scrapPct/100) + work center setup/run minutes × direct/overhead + subcontract fees.
    public StandardCostRollupResult CalculateStandardCost(
        Caller caller,
        string bomCode,
        string? routingCode = null,
        decimal lotSize = 1m,
        DateTime? asOfDate = null) =>
        exec.Read(caller, Permissions.GlRead, gl => StandardCost(gl, caller.BookId, bomCode, routingCode, lotSize, asOfDate));

    StandardCostRollupResult StandardCost(
        GlBook gl,
        int bookId,
        string bomCode,
        string? routingCode,
        decimal lotSize,
        DateTime? asOfDate)
    {
        if (!string.IsNullOrWhiteSpace(routingCode)) gl.M.RequireModuleFeature(ModuleFeature.Routings, L.T("Cannot calculate cost by routing"));
        if (string.IsNullOrWhiteSpace(bomCode))
            throw new ArgumentException(L.T("The BOM no. (bomCode) cannot be empty"));
        if (lotSize <= 0m)
            throw new ArgumentException(L.T("The lot size (lotSize) must be greater than 0"));

        var asOf = (asOfDate ?? exec.TodayInBook(bookId)).Date;
        var normBomCode = NormalizeCode(bomCode, L.T("BOM no."));

        int decimals;
        Dictionary<string, decimal> itemCostMap;
        {
            decimals = Math.Clamp(gl.M.Company.AmountDecimals, 0, 4);
            itemCostMap = BuildLiveItemUnitCostMap(gl, decimals);
        }

        var bom = ResolveBomForUse(bookId, normBomCode, asOf, requireCertified: false)
            ?? throw new NotFoundDomainException(L.T("Production BOM not found: {0}", normBomCode));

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
            var normRtgCode = NormalizeCode(routingCode, L.T("Routing no."));
            var routing = ResolveRoutingForUse(bookId, normRtgCode, requireCertified: false)
                ?? throw new NotFoundDomainException(L.T("Routing not found: {0}", normRtgCode));

            resolvedRtgCode = routing.Code;
            resolvedRtgVersion = routing.Version;

            foreach (var op in routing.Operations.OrderBy(o => o.OpNo))
            {
                var wc = store.FindWorkCenterByCode(bookId, op.WorkCenterCode)
                    ?? throw new NotFoundDomainException(L.T("The work center referenced by operation {0} does not exist: {1}", op.OpNo, op.WorkCenterCode));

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
        Caller caller,
        List<MrpDemandInput>? demands = null,
        bool includeSystemOrders = true) =>
        exec.Read(caller, Permissions.GlRead, gl => Snapshot.CopyAll(Mrp(gl, caller.BookId, demands, includeSystemOrders)));

    IReadOnlyList<MrpSuggestion> Mrp(
        GlBook gl,
        int bookId,
        List<MrpDemandInput>? demands,
        bool includeSystemOrders)
    {
        gl.M.RequireModuleFeature(ModuleFeature.Mrp);
        var manualDemands = demands ?? [];
        if (!includeSystemOrders && manualDemands.Count == 0)
            return [];

        foreach (var d in manualDemands)
        {
            if (d.Quantity <= 0m)
                throw new ArgumentException(L.T("The MRP demand quantity must be greater than 0 (item: {0})", d.ItemCode));
        }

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
            manualDemands.Select(d => NormalizeItemKey(d.ItemCode, L.T("Material code"))),
            StringComparer.OrdinalIgnoreCase);

        var onHandByItem = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        var schedByItem = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        var safetyStockByItem = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        var leadTimeByItem = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var aliasToCanonical = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var canonicalToItem = new Dictionary<string, Item>(StringComparer.OrdinalIgnoreCase);
        var itemIdToCanonical = new Dictionary<int, string>();
        var systemDemands = new List<(string ItemCode, decimal Qty, DateTime DueDate)>();

        {
            foreach (var item in gl.M.Items.ScanAll())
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

            foreach (var p in gl.M.Plannings.ScanAll())
            {
                if (!itemIdToCanonical.TryGetValue(p.ItemId, out var key)) continue;
                safetyStockByItem[key] = Math.Max(0m, p.SafetyStock);
                leadTimeByItem[key] = Math.Max(0, p.LeadTimeDays);
            }

            if (includeSystemOrders)
            {
                foreach (var so in gl.M.Orders.OpenOfSide(OrderSide.Sales))
                {
                    var soDue = so.Date.Date;
                    foreach (var line in so.Lines)
                    {
                        if (line.OutstandingQty <= 0m) continue;
                        if (!itemIdToCanonical.TryGetValue(line.ItemId, out var key)) continue;
                        systemDemands.Add((key, line.OutstandingQty, soDue));
                    }
                }

                foreach (var po in gl.M.Orders.OpenOfSide(OrderSide.Purchase))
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
            var norm = NormalizeItemKey(raw, L.T("Material code"));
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
        var today = exec.TodayInBook(bookId);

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
                    throw new ArgumentException(L.T("The MRP BOM explosion exceeds the maximum level ({0}): {1}", MaxBomDepth, itemCode));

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

    public IReadOnlyList<ProductionOrder> ListOrders(Caller caller, string? status = null) =>
        exec.Read(caller, Permissions.GlRead, gl =>
    {
        ProductionOrderStatus? parsed = string.IsNullOrWhiteSpace(status) ? null : ParseOrderStatus(status);
        return Snapshot.CopyAll(store.ListProductionOrders(caller.BookId, parsed));
    });

    public ProductionOrder GetOrder(Caller caller, int orderId) =>
        exec.Read(caller, Permissions.GlRead, gl => Snapshot.Copy(store.FindProductionOrderById(caller.BookId, orderId)
            ?? throw new NotFoundDomainException(L.T("Production order does not exist: #{0}", orderId))));

    public ProductionOrder CreateOrder(Caller caller, CreateProductionOrderReq req) =>
        exec.Write(caller, Permissions.GlPost, NoPosting, AuditAction.MfgOrderCreated, gl =>
    {
        var bookId = caller.BookId;
        if (req.Quantity <= 0m)
            throw new ArgumentException(L.T("The production order quantity (Quantity) must be greater than 0"));

        var itemCode = NormalizeItemKey(req.ItemCode, L.T("Finished item code"));
        var bomCode = NormalizeCode(req.BomCode, L.T("BOM no."));
        var routingCode = string.IsNullOrWhiteSpace(req.RoutingCode) ? null : NormalizeCode(req.RoutingCode, L.T("Routing no."));
        if (routingCode != null) gl.M.RequireModuleFeature(ModuleFeature.Routings, L.T("A production order cannot carry a routing"));
        var initialStatus = string.IsNullOrWhiteSpace(req.Status)
            ? ProductionOrderStatus.Planned
            : ParseOrderStatus(req.Status);

        if (initialStatus is ProductionOrderStatus.Released or ProductionOrderStatus.Finished or ProductionOrderStatus.Cancelled)
            throw new ArgumentException(L.T("A new production order can only start as Planned or FirmPlanned; release or finish it through the dedicated process"));

        ProductionOrder created;
        lock (_opLock)
        {
            var bom = ResolveBomForUse(bookId, bomCode, req.DueDate.Date, requireCertified: false)
                ?? throw new NotFoundDomainException(L.T("Production BOM not found: {0}", bomCode));

            if (routingCode != null && ResolveRoutingForUse(bookId, routingCode, requireCertified: false) == null)
                throw new NotFoundDomainException(L.T("Routing not found: {0}", routingCode));

            var no = string.IsNullOrWhiteSpace(req.No)
                ? GenerateNextProductionOrderNo(bookId)
                : NormalizeCode(req.No, L.T("Production order no."));

            if (store.FindProductionOrderByNo(bookId, no) != null)
                throw new ConflictDomainException(L.T("Production order no. already exists: {0}", no));

            var locationCode = "";
            if (!string.IsNullOrWhiteSpace(req.LocationCode))
            {
                var locId = gl.M.RequireLocationId(req.LocationCode, L.T("Create production order {0}", no));
                var loc = gl.M.LocationById(locId.Value);
                locationCode = !string.IsNullOrWhiteSpace(loc?.Code) ? loc.Code : (loc?.Name ?? req.LocationCode.Trim());
            }

            decimal stdUnitCost;
            if (req.StandardUnitCostOverride is decimal ov)
            {
                if (ov < 0m) throw new ArgumentException(L.T("The standard unit cost cannot be negative"));
                stdUnitCost = ov;
            }
            else
            {
                var rollup = StandardCost(gl, bookId, bom.Code, routingCode, req.Quantity, req.DueDate.Date);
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

        return Snapshot.Copy(created);
    }, r => r.No);

    public ProductionOrder ReleaseOrder(Caller caller, int orderId) =>
        exec.Write(caller, Permissions.GlPost, NoPosting, AuditAction.MfgOrderReleased, gl =>
    {
        var bookId = caller.BookId;
        ProductionOrder saved;
        lock (_opLock)
        {
            var order = store.FindProductionOrderById(bookId, orderId)
                ?? throw new NotFoundDomainException(L.T("Production order does not exist: #{0}", orderId));

            if (order.Status is not (ProductionOrderStatus.Planned or ProductionOrderStatus.FirmPlanned))
                throw new ArgumentException(L.T("Production order {0} has status {1}; only Planned / FirmPlanned can be released", order.No, order.Status));

            var bom = store.FindLatestCertifiedBom(bookId, order.BomCode, order.DueDate)
                ?? store.FindLatestCertifiedBom(bookId, order.BomCode, null)
                ?? throw new ArgumentException(L.T("Production BOM {0} is not certified (Certified); the production order cannot be released", order.BomCode));

            if (!string.IsNullOrWhiteSpace(order.RoutingCode))
            {
                var rtg = store.FindLatestCertifiedRouting(bookId, order.RoutingCode)
                    ?? throw new ArgumentException(L.T("Routing {0} is not certified (Certified); the production order cannot be released", order.RoutingCode));
                ValidateExistingRoutingOps(bookId, rtg.Operations, requireUnblockedWorkCenters: true);
            }

            // Refresh standard unit cost from certified BOM/Routing if not yet set
            if (order.StandardUnitCost <= 0m)
            {
                var rollup = StandardCost(gl, bookId, bom.Code, order.RoutingCode, order.Quantity, order.DueDate);
                order.StandardUnitCost = rollup.TotalUnitCost;
            }

            order.Status = ProductionOrderStatus.Released;
            saved = store.UpdateProductionOrder(order);
        }

        return Snapshot.Copy(saved);
    }, r => r.No);

    public ProductionOrder ReportShopfloor(Caller caller, int orderId, ReportShopfloorReq req) =>
        exec.Write(caller, Permissions.GlPost, MfgPosting, AuditAction.MfgShopfloorReported, gl =>
    {
        var bookId = caller.BookId;
        if (req.GoodQty < 0m || req.ScrapQty < 0m || req.MaterialCost < 0m || req.SetupMinutes < 0m || req.RunMinutes < 0m)
            throw new ArgumentException(L.T("Output quantity, scrap quantity, material cost and hours cannot be negative"));
        if (req.CapacityCostOverride is < 0m)
            throw new ArgumentException(L.T("The capacity cost override cannot be negative"));

        var hasConsumptions = req.Consumptions is { Count: > 0 };
        if (hasConsumptions)
        {
            foreach (var c in req.Consumptions!)
            {
                if (string.IsNullOrWhiteSpace(c.ItemCode))
                    throw new ArgumentException(L.T("The item code (ItemCode) of a consumption line cannot be empty"));
                if (c.Qty <= 0m)
                    throw new ArgumentException(L.T("The consumption quantity must be greater than 0 (item: {0})", c.ItemCode));
            }
        }

        if (req.GoodQty == 0m && req.ScrapQty == 0m && req.MaterialCost == 0m && req.SetupMinutes == 0m && req.RunMinutes == 0m
            && (req.CapacityCostOverride ?? 0m) == 0m && !hasConsumptions)
            throw new ArgumentException(L.T("Shop-floor reporting needs at least one positive output, scrap, consumption, material cost or hours"));

        ProductionOrder saved;
        decimal addedMaterial;
        decimal addedCapacity;

        lock (_opLock)
        {
            var order = store.FindProductionOrderById(bookId, orderId)
                ?? throw new NotFoundDomainException(L.T("Production order does not exist: #{0}", orderId));

            if (order.Status != ProductionOrderStatus.Released)
                throw new ArgumentException(L.T("Production order {0} has status {1}; shop-floor reporting is only possible when it is Released", order.No, order.Status));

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
                        throw new ArgumentException(L.T("When reporting hours (SetupMinutes / RunMinutes), WorkCenterCode or the OperationNo of the routing must be given"));

                    var wc = store.FindWorkCenterByCode(bookId, wcCode)
                        ?? throw new NotFoundDomainException(L.T("Work center does not exist: {0}", wcCode));
                    if (wc.Blocked)
                        throw new ArgumentException(L.T("Work center {0} is blocked and cannot be reported to", wc.Code));

                    var direct = totalMins * wc.DirectCostPerMinute;
                    var overhead = direct * (wc.OverheadRatePct / 100m);
                    rawCapacity = direct + overhead;
                }
            }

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
                    var wipAcc = ResolveAccount(gl, req.WipAccountCode, L.T("Production cost/work in process (WIP)"), ["1401", "1403", "1405"], '1');

                    string? locName = null;
                    if (consumeEntries.Count > 0)
                    {
                        var requestedLoc = string.IsNullOrWhiteSpace(req.LocationCode) ? order.LocationCode : req.LocationCode;
                        var locId = gl.M.RequireLocationId(requestedLoc, L.T("Production consumption {0}", order.No));
                        locName = gl.M.LocName(locId.Value);
                    }

                    string? capOffsetAcc = null;
                    if (addedCapacity > 0m)
                    {
                        capOffsetAcc = ResolveAccount(gl, req.CapacityOffsetAccountCode, L.T("Production labor allocation/payroll payable"), ["2211", "6602", "2241"], '2');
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
                                L.T("Production consumption {0}", order.No),
                                Lot: e.Lot,
                                Serial: e.Serial,
                                OffsetAccount: wipAcc)).ToList();

                            var conDoc = GlOps.Post(gl, new DocReq("prod-consume", postingDate, null, locName, null, consumeLines));
                            conDoc.Origin = L.T("Production consumption {0}", order.No);
                            consumedDocNo = conDoc.No;
                            newIleNos.AddRange(conDoc.Lines.Select(l => l.IleNo).Where(n => n > 0).Distinct());
                            realMaterialCost = Round(
                                -gl.Values.OfDocNo(conDoc.No)
                                    .Where(v => !v.IsAdjustment && v.EntryType != ValueEntryType.Variance)
                                    .Sum(v => v.Amount),
                                decimals);
                        }

                        if (addedCapacity > 0m)
                        {
                            var capMemo = L.T("Production labor accumulation: {0} ({1}, capacity cost {2:N2})", order.No, order.ItemCode, addedCapacity);
                            using var sys = gl.SystemPosting();
                            var capDoc = GlOps.Post(gl, new DocReq("manual", postingDate, null, null, null,
                            [
                                JLine(wipAcc, addedCapacity, 0m, capMemo),
                                JLine(capOffsetAcc!, 0m, addedCapacity, capMemo)
                            ]));
                            capDoc.Origin = L.T("Production labor accumulation {0}", order.No);
                        }

                        return 0;
                    });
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

        return Snapshot.Copy(saved);
    }, r => r.No);

    /// Finishes a Released production order, posts real inventory production output (when finished item is an inventory item
    /// with positive completed qty) or falls back to a balanced G/L variance voucher for 100% scrapped / non-inventory orders.
    public FinishProductionOrderResult FinishOrder(Caller caller, int orderId, FinishProductionOrderReq? req = null) =>
        exec.Write(caller, Permissions.GlPost, MfgPosting, AuditAction.MfgOrderFinished, gl =>
    {
        var bookId = caller.BookId;
        lock (_opLock)
        {
            var order = store.FindProductionOrderById(bookId, orderId)
                ?? throw new NotFoundDomainException(L.T("Production order does not exist: #{0}", orderId));

            if (order.Status != ProductionOrderStatus.Released)
                throw new ArgumentException(L.T("Production order {0} has status {1}; it can only be finished when Released", order.No, order.Status));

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
                    var locId = gl.M.RequireLocationId(requestedLoc, L.T("Production output {0}", order.No));
                    var locName = gl.M.LocName(locId.Value);
                    var wipAcc = ResolveAccount(gl, req?.WipAccountCode, L.T("Production cost/work in process (WIP)"), ["1401", "1403", "1405"], '1');

                    var memo = string.IsNullOrWhiteSpace(req?.Description)
                        ? L.T("Production output receipt: {0} ({1} finished {2}, standard {3:N2}, actual {4:N2}, variance {5:N2})", order.No, order.ItemCode, order.QtyCompleted, stdOutputValue, totalActual, variance)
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
                    outDoc.Origin = L.T("Production output {0}", order.No);

                    var extraCost = Round(order.ActualCapacityCost + order.SubcontractCost, decimals);
                    var outIleNos = outDoc.Lines.Select(l => l.IleNo).Where(n => n > 0).Distinct().ToList();
                    if (extraCost != 0m && outIleNos.Count > 0)
                    {
                        foreach (var ileNo in outIleNos)
                        {
                            var ile = gl.Iles.Get(ileNo);
                            ile.ExtraOutputCost = ile.SourceIleNos is { Count: > 0 }
                                ? extraCost
                                : Round(extraCost * (Math.Abs(ile.Qty) / order.QtyCompleted), decimals);
                        }
                    }

                    outputDocNo = outDoc.No;
                    glDocNo = outDoc.No;
                }
                else if (stdOutputValue > 0m || totalActual > 0m)
                {
                    var postingDate = ResolvePostingDate(gl, bookId, req?.PostingDate);
                    var fgAcc = ResolveAccount(gl, req?.FinishedGoodsAccountCode, L.T("Finished goods inventory"), ["1405", "1403", "1401"], '1');
                    var wipAcc = ResolveAccount(gl, req?.WipAccountCode, L.T("Production cost/work in process (WIP)"), ["1401", "1403", "1405"], '1');
                    var varAcc = ResolveAccount(gl, req?.VarianceAccountCode, L.T("Production cost variance"), ["640101", "640103", "6602", "6711"], '6');

                    var memo = string.IsNullOrWhiteSpace(req?.Description)
                        ? L.T("Production output carry-forward and variance: {0} ({1} finished {2}, standard {3:N2}, actual {4:N2}, variance {5:N2})", order.No, order.ItemCode, order.QtyCompleted, stdOutputValue, totalActual, variance)
                        : req.Description.Trim();

                    var lines = new List<LineReq>();
                    if (stdOutputValue > 0m)
                        lines.Add(JLine(fgAcc, stdOutputValue, 0m, memo, req?.Dept, req?.Project));

                    if (variance > 0m)
                        lines.Add(JLine(varAcc, variance, 0m, L.T("{0} [unfavorable variance]", memo), req?.Dept, req?.Project));
                    else if (variance < 0m)
                        lines.Add(JLine(varAcc, 0m, Math.Abs(variance), L.T("{0} [favorable variance]", memo), req?.Dept, req?.Project));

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

                return Snapshot.Copy(new FinishProductionOrderResult(saved, stdOutputValue, totalActual, variance, glDocNo));
            }
        }
    }, r => $"{r.Order.No} → {r.FinishedGlDocNo ?? L.T("No voucher")}");

    // ---------- Subcontracting ----------

    public IReadOnlyList<SubcontractOrder> ListSubcontracts(Caller caller, int? productionOrderId = null) =>
        exec.Read(caller, Permissions.GlRead, gl => Snapshot.CopyAll(store.ListSubcontractOrders(caller.BookId, productionOrderId)));

    public SubcontractOrder CreateSubcontract(Caller caller, CreateSubcontractReq req) =>
        exec.Write(caller, Permissions.GlPost, NoPosting, AuditAction.MfgSubcontractCreated, gl =>
    {
        gl.M.RequireModuleFeature(ModuleFeature.Subcontracting);
        var bookId = caller.BookId;

        var vendorCode = AccessControlService.NormalizeRequired(req.VendorCode, L.T("Subcontractor code"));
        if (req.OperationNo <= 0)
            throw new ArgumentException(L.T("The subcontracting operation no. (OperationNo) must be greater than 0"));
        if (req.QtySent <= 0m)
            throw new ArgumentException(L.T("The subcontracting quantity sent (QtySent) must be greater than 0"));
        if (req.UnitFee < 0m)
            throw new ArgumentException(L.T("The subcontracting unit fee (UnitFee) cannot be negative"));

        var decimals = Math.Clamp(gl.M.Company.AmountDecimals, 0, 4);

        SubcontractOrder created;
        lock (_opLock)
        {
            var prodOrder = store.FindProductionOrderById(bookId, req.ProductionOrderId)
                ?? throw new NotFoundDomainException(L.T("Production order does not exist: #{0}", req.ProductionOrderId));

            if (prodOrder.Status is ProductionOrderStatus.Finished or ProductionOrderStatus.Cancelled)
                throw new ArgumentException(L.T("Production order {0} has status {1}; a subcontracting order cannot be created", prodOrder.No, prodOrder.Status));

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
                : NormalizeCode(req.No, L.T("Subcontracting order no."));

            if (store.FindSubcontractOrderByNo(bookId, no) != null)
                throw new ConflictDomainException(L.T("Subcontracting order no. already exists: {0}", no));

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

        return Snapshot.Copy(created);
    }, r => r.No);

    public SettleSubcontractResult ReceiveAndSettleSubcontract(Caller caller, int subcontractId, SettleSubcontractReq? req = null) =>
        exec.Write(caller, Permissions.GlPost, MfgPosting, AuditAction.MfgSubcontractSettled, gl =>
    {
        gl.M.RequireModuleFeature(ModuleFeature.Subcontracting);
        var bookId = caller.BookId;

        lock (_opLock)
        {
            var sub = store.FindSubcontractOrderById(bookId, subcontractId)
                ?? throw new NotFoundDomainException(L.T("Subcontracting order does not exist: #{0}", subcontractId));

            if (sub.Status is SubcontractOrderStatus.Settled or SubcontractOrderStatus.Cancelled)
                throw new ArgumentException(L.T("Subcontracting order {0} has status {1}; it cannot be settled again", sub.No, sub.Status));

            var prodOrder = store.FindProductionOrderById(bookId, sub.ProductionOrderId)
                ?? throw new NotFoundDomainException(L.T("The linked production order does not exist: #{0}", sub.ProductionOrderId));

            if (prodOrder.Status is ProductionOrderStatus.Finished or ProductionOrderStatus.Cancelled)
                throw new ArgumentException(L.T("The linked production order {0} is already {1}; the subcontracting fee cannot be settled", prodOrder.No, prodOrder.Status));

            var remaining = sub.QtySent - sub.QtyReceived;
            var qtyReceived = req?.QtyReceived ?? remaining;
            if (qtyReceived <= 0m)
                throw new ArgumentException(L.T("The subcontracting quantity received (QtyReceived) must be greater than 0"));
            if (qtyReceived > remaining)
                throw new ArgumentException(L.T("The subcontracting quantity received {0} exceeds the remaining quantity {1}", qtyReceived, remaining));

            var unitFee = req?.UnitFeeOverride ?? sub.UnitFee;
            if (unitFee < 0m)
                throw new ArgumentException(L.T("The subcontracting unit fee cannot be negative"));

            {
                var decimals = Math.Clamp(gl.M.Company.AmountDecimals, 0, 4);
                var fee = Round(qtyReceived * unitFee, decimals);

                string? glDocNo = null;
                if (fee > 0m)
                {
                    var postingDate = ResolvePostingDate(gl, bookId, req?.PostingDate);
                    var wipAcc = ResolveAccount(gl, req?.WipAccountCode, L.T("Subcontracting cost/WIP"), ["1401", "640101", "1403", "1405"], '1');
                    var apAcc = ResolveAccount(gl, req?.PayablesAccountCode, L.T("Subcontracting fee payable"), ["2202", "2241"], '2');

                    var memo = string.IsNullOrWhiteSpace(req?.Description)
                        ? L.T("Subcontracting receipt settlement: {0} (production order {1} operation {2}, vendor {3}, quantity {4} × {5:N2})", sub.No, prodOrder.No, sub.OperationNo, sub.VendorCode, qtyReceived, unitFee)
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

                return Snapshot.Copy(new SettleSubcontractResult(savedSub, savedOrder, fee, glDocNo));
            }
        }
    }, r => $"{r.Subcontract.No} → {r.SettledGlDocNo ?? L.T("No voucher")}");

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
            throw new ArgumentException(L.T("The BOM standard cost roll-up exceeds the maximum level ({0}): {1}", MaxBomDepth, componentItemCode));

        var subBom = store.FindCertifiedBomForItem(bookId, componentItemCode, asOf);
        if (subBom == null)
        {
            var purchased = itemCostMap.GetValueOrDefault(componentItemCode);
            memo[componentItemCode] = purchased;
            return (purchased, false);
        }

        if (!visiting.Add(componentItemCode))
            throw new ArgumentException(L.T("Circular BOM structure detected: {0}", componentItemCode));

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
        foreach (var item in gl.M.Items.ScanAll())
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
                throw new ArgumentException(L.T("The BOM level is too deep or has a circular reference: {0}", node));
            if (!visiting.Add(node))
                throw new ArgumentException(L.T("Circular BOM reference detected: {0}", node));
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
            throw new ArgumentException(L.T("A routing needs at least one operation (Operations)"));

        var ops = reqOps.Select(o => new RoutingOperation
        {
            OpNo = o.OpNo,
            WorkCenterCode = NormalizeCode(o.WorkCenterCode, L.T("Work center no.")),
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
            throw new ArgumentException(L.T("A routing needs at least one operation"));

        var seen = new HashSet<int>();
        foreach (var op in ops)
        {
            if (op.OpNo <= 0)
                throw new ArgumentException(L.T("The operation no. (OpNo) must be greater than 0: {0}", op.OpNo));
            if (!seen.Add(op.OpNo))
                throw new ArgumentException(L.T("The routing contains duplicate operation numbers: {0}", op.OpNo));
            if (op.SetupMinutes < 0m || op.RunMinutesPerUnit < 0m)
                throw new ArgumentException(L.T("The setup time and run time per unit of operation {0} cannot be negative", op.OpNo));
            if (op.SubcontractUnitFee < 0m)
                throw new ArgumentException(L.T("The subcontracting unit price of operation {0} cannot be negative", op.OpNo));

            var wc = store.FindWorkCenterByCode(bookId, op.WorkCenterCode)
                ?? throw new NotFoundDomainException(L.T("The work center referenced by operation {0} does not exist: {1}", op.OpNo, op.WorkCenterCode));
            if (requireUnblockedWorkCenters && wc.Blocked)
                throw new ArgumentException(L.T("The work center {1} referenced by operation {0} is blocked", op.OpNo, wc.Code));
        }
    }

    static List<ProductionBomLine> NormalizeAndValidateBomLines(string parentItemCode, List<BomLineReq>? reqLines)
    {
        if (reqLines == null || reqLines.Count == 0)
            throw new ArgumentException(L.T("A production BOM needs at least one component line (Lines)"));

        var lines = reqLines.Select(l => new ProductionBomLine
        {
            ComponentItemCode = NormalizeItemKey(l.ComponentItemCode, L.T("Component item code")),
            QtyPer = l.QtyPer,
            ScrapPct = l.ScrapPct
        }).ToList();

        ValidateBomLines(parentItemCode, lines);
        return lines;
    }

    static void ValidateBomLines(string parentItemCode, List<ProductionBomLine> lines)
    {
        if (lines.Count == 0)
            throw new ArgumentException(L.T("A production BOM needs at least one component line"));

        foreach (var l in lines)
        {
            if (l.ComponentItemCode.Equals(parentItemCode, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException(L.T("A production BOM cannot reference its own parent item: {0}", parentItemCode));
            if (l.QtyPer <= 0m)
                throw new ArgumentException(L.T("The quantity per (QtyPer) of component {0} must be greater than 0", l.ComponentItemCode));
            if (l.ScrapPct < 0m || l.ScrapPct > 100m)
                throw new ArgumentException(L.T("The scrap percentage (ScrapPct) of component {0} must be between 0 and 100", l.ComponentItemCode));
        }
    }

    static void ValidateWorkCenterRates(decimal capacityMinutesPerDay, decimal directCostPerMinute, decimal overheadRatePct)
    {
        if (capacityMinutesPerDay <= 0m)
            throw new ArgumentException(L.T("The available capacity per day (CapacityMinutesPerDay) must be greater than 0"));
        if (directCostPerMinute < 0m)
            throw new ArgumentException(L.T("The direct cost per minute (DirectCostPerMinute) cannot be negative"));
        if (overheadRatePct < 0m)
            throw new ArgumentException(L.T("The overhead rate (OverheadRatePct) cannot be negative"));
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
        return m.Items.ScanAll().FirstOrDefault(i =>
            i.No.Equals(key, StringComparison.OrdinalIgnoreCase) ||
            i.Name.Equals(key, StringComparison.OrdinalIgnoreCase));
    }

    static LineReq JLine(string accountCode, decimal debit, decimal credit, string memo, string? dept = null, string? project = null) =>
        new(null, 0m, 0m, null, accountCode, debit, credit, memo, Dept: dept, Project: project);

    /// The module's own voucher: it may post to inventory control accounts, so Direct posting is not checked.
    static GlDoc PostGlVoucher(GlBook gl, DateTime postingDate, List<LineReq> lines, string? dept = null, string? project = null)
    {
        using var _ = gl.SystemPosting();
        return GlOps.Post(gl, new DocReq("manual", postingDate.Date, null, null, null, lines, Dept: dept, Project: project));
    }

    DateTime ResolvePostingDate(GlBook gl, int bookId, DateTime? requested)
    {
        if (requested is DateTime d) return d.Date;
        var today = exec.TodayInBook(bookId);
        if (gl.InRange(today)) return today;
        return today < gl.AllowFrom ? gl.AllowFrom.Date : gl.AllowTo.Date;
    }

    static string ResolveAccount(GlBook gl, string? requested, string roleLabel, string[] fallbackCodes, char fallbackPrefix)
    {
        if (!string.IsNullOrWhiteSpace(requested))
        {
            var trimmed = requested.Trim();
            var acc = gl.M.Accounts.FirstOrDefault(a => a.Code.Equals(trimmed, StringComparison.OrdinalIgnoreCase))
                ?? throw new ArgumentException(L.T("The {0} G/L account does not exist: {1}", roleLabel, trimmed));
            if (gl.InfoOf(acc.Id).Type != AccType.Posting)
                throw new ArgumentException(L.T("The {0} G/L account {1} ({2}) is not a posting account", roleLabel, acc.Code, acc.Name));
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

        throw new ArgumentException(L.T("No usable posting account for {0} was found; give the account code explicitly", roleLabel));
    }

    // ---------- Normalization & Parsing Helpers ----------

    static string NormalizeCode(string? raw, string label)
    {
        var code = AccessControlService.NormalizeRequired(raw, label).ToUpperInvariant();
        if (code.Length > 32 || code.Any(c => !(char.IsLetterOrDigit(c) || c == '-' || c == '_' || c == '.')))
            throw new ArgumentException(L.T("{0} only allows 1-32 letters, digits, hyphens, underscores or dots", label));
        return code;
    }

    static string NormalizeItemKey(string? raw, string label) =>
        AccessControlService.NormalizeRequired(raw, label).ToUpperInvariant();

    static decimal Round(decimal value, int precision) =>
        Math.Round(value, Math.Clamp(precision, 0, 4), MidpointRounding.AwayFromZero);

    static decimal Round6(decimal value) =>
        Math.Round(value, 6, MidpointRounding.AwayFromZero);

    static BomStatus ParseBomStatus(string raw) => L.Norm(raw.Trim().ToLowerInvariant()) switch
    {
        "new" or "New" or "Draft" => BomStatus.New,
        "certified" or "Certified" or "Enabled" => BomStatus.Certified,
        "closed" or "Closed (alias)" => BomStatus.Closed,
        _ => throw new ArgumentException(L.T("Unsupported status: {0} (available: New / Certified / Closed)", raw))
    };

    static ProductionOrderStatus ParseOrderStatus(string raw) => L.Norm(raw.Trim().ToLowerInvariant()) switch
    {
        "planned" or "Planned" => ProductionOrderStatus.Planned,
        "firmplanned" or "firm_planned" or "firm-planned" or "Firm planned" => ProductionOrderStatus.FirmPlanned,
        "released" or "Released (alias)" => ProductionOrderStatus.Released,
        "finished" or "Finished" => ProductionOrderStatus.Finished,
        "cancelled" or "canceled" or "Cancelled" => ProductionOrderStatus.Cancelled,
        _ => throw new ArgumentException(L.T("Unsupported production order status: {0} (available: Planned / FirmPlanned / Released / Finished / Cancelled)", raw))
    };

    /// What this service holds that still uses a module feature: routings and work centers, subcontract orders not settled or cancelled.
    public List<string> ModuleFeatureUse(int bookId, ModuleFeature f) => f switch
    {
        ModuleFeature.Routings => FeatureSwitches.Few(store.ListRoutings(bookId).Select(r => L.T("Routing {0}", r.Code))
            .Concat(store.ListWorkCenters(bookId).Select(w => L.T("Work center {0}", w.Code)))),
        ModuleFeature.Subcontracting => FeatureSwitches.Few(store.ListSubcontractOrders(bookId)
            .Where(s => s.Status is SubcontractOrderStatus.Open or SubcontractOrderStatus.Sent or SubcontractOrderStatus.Received)
            .Select(s => L.T("Unsettled subcontracting order {0}", s.No))),
        _ => []
    };
}
