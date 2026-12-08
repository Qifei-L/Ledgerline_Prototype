using Ledgerline.Application.Platform;
using Ledgerline.Domain.Abstractions;
using Ledgerline.Domain.Platform;
using Ledgerline.Domain.Projects;
using Ledgerline.Prototypes.GeneralLedger;

namespace Ledgerline.Application.Projects;

// ---------- Request & Response DTOs ----------

public sealed record RenameEntityCodeReq(string Code);

public sealed record CreateResourceReq(
    string? Code,
    string Name,
    string? Type = null,
    string? BaseUom = null,
    decimal? DirectUnitCost = null,
    decimal? IndirectCostPct = null,
    decimal? UnitCost = null,
    decimal? UnitPrice = null,
    bool Blocked = false);

public sealed record UpdateResourceReq(
    string? Name = null,
    string? Type = null,
    string? BaseUom = null,
    decimal? DirectUnitCost = null,
    decimal? IndirectCostPct = null,
    decimal? UnitCost = null,
    decimal? UnitPrice = null,
    bool? Blocked = null);

public sealed record PostResourceUsageReq(
    DateTime PostingDate,
    decimal Quantity,
    string? EntryType = null,
    decimal? UnitCost = null,
    decimal? UnitPrice = null,
    int? ProjectId = null,
    string? ProjectCode = null,
    string? TaskCode = null,
    string? Description = null,
    bool Billable = true,
    bool SyncProjectLedger = true,
    bool PostToGl = false,
    string? CostAccountCode = null,
    string? OffsetAccountCode = null,
    string? Dept = null);

public sealed record PostResourceUsageResult(
    ResourceLedgerEntry ResourceEntry,
    ProjectLedgerEntry? ProjectEntry,
    string? GlDocNo);

public sealed record ResourceUtilizationRow(
    int ResourceId,
    string ResourceCode,
    string ResourceName,
    ResourceType Type,
    string BaseUom,
    bool Blocked,
    decimal UsageQuantity,
    decimal SaleQuantity,
    decimal BillableQuantity,
    decimal NonBillableQuantity,
    decimal AvailableCapacity,
    decimal UtilizationPct,
    decimal BillablePct,
    decimal TotalCost,
    decimal TotalPrice,
    decimal InvoicedPrice);

public sealed record ResourceUtilizationReport(
    int BookId,
    DateTime? From,
    DateTime? To,
    int ResourceCount,
    decimal TotalUsageQuantity,
    decimal TotalBillableQuantity,
    decimal TotalAvailableCapacity,
    decimal OverallUtilizationPct,
    decimal OverallBillablePct,
    decimal TotalCost,
    decimal TotalPrice,
    decimal TotalInvoicedPrice,
    IReadOnlyList<ResourceUtilizationRow> Resources);

public sealed record UpsertProjectTaskReq(
    string TaskCode,
    string? ParentTaskCode = null,
    string Name = "",
    decimal BudgetCost = 0m,
    decimal BudgetBillable = 0m,
    string? Status = null);

public sealed record CreateProjectReq(
    string? Code,
    string Name,
    string? CustomerCode = null,
    string? Status = null,
    string? WipMethod = null,
    DateTime? StartingDate = null,
    DateTime? EndingDate = null,
    string? WipAssetAccountCode = null,
    string? WipCostAccountCode = null,
    string? WipSalesAccountCode = null,
    List<UpsertProjectTaskReq>? Tasks = null);

public sealed record UpdateProjectReq(
    string? Name = null,
    string? CustomerCode = null,
    string? Status = null,
    string? WipMethod = null,
    DateTime? StartingDate = null,
    DateTime? EndingDate = null,
    string? WipAssetAccountCode = null,
    string? WipCostAccountCode = null,
    string? WipSalesAccountCode = null);

public sealed record PostProjectUsageReq(
    DateTime PostingDate,
    string? TaskCode,
    string SourceKind,
    string SourceCode,
    decimal Quantity,
    decimal? UnitCost = null,
    decimal? UnitPrice = null,
    bool Billable = true,
    string? Description = null,
    bool PostToGl = true,
    string? CostAccountCode = null,
    string? OffsetAccountCode = null,
    string? Dept = null);

public sealed record PostProjectUsageResult(
    ProjectLedgerEntry ProjectEntry,
    ResourceLedgerEntry? ResourceEntry,
    string? GlDocNo);

public sealed record PostProjectInvoiceReq(
    DateTime PostingDate,
    string? TaskCode = null,
    List<int>? UsageEntryIds = null,
    decimal? DirectAmount = null,
    string? Description = null,
    string? ReceivableAccountCode = null,
    string? RevenueAccountCode = null,
    bool PostResourceSaleEntries = true,
    string? Dept = null);

public sealed record PostProjectInvoiceResult(
    int ProjectId,
    string ProjectCode,
    DateTime PostingDate,
    string GlDocNo,
    decimal TotalInvoicedAmount,
    decimal TotalInvoicedCost,
    int InvoicedUsageCount,
    IReadOnlyList<ProjectLedgerEntry> SaleEntries,
    IReadOnlyList<ResourceLedgerEntry> ResourceSaleEntries);

public sealed record CalculateWipReq(
    DateTime? AsOfDate = null,
    string? Method = null);

public sealed record PostWipReq(
    DateTime? AsOfDate = null,
    string? Method = null,
    string? Description = null,
    string? WipAssetAccountCode = null,
    string? WipCostAccountCode = null,
    string? WipSalesAccountCode = null,
    string? Dept = null);

public sealed record ProjectTaskSummaryView(
    string TaskCode,
    string? ParentTaskCode,
    string Name,
    string Status,
    decimal BudgetCost,
    decimal ActualCost,
    decimal CostVariance,
    decimal BudgetBillable,
    decimal BillableUsageAmount,
    decimal InvoicedSales,
    decimal UnbilledAmount);

public sealed record ProjectSummaryView(
    ProjectMaster Project,
    DateTime AsOfDate,
    decimal BudgetCost,
    decimal ActualCost,
    decimal CostVariance,
    decimal CostCompletionPct,
    decimal BudgetBillable,
    decimal BillableUsageAmount,
    decimal UnbilledAmount,
    decimal InvoicedSales,
    decimal GrossMargin,
    decimal GrossMarginPct,
    decimal RecognizedCost,
    decimal RecognizedSales,
    decimal RecognizedMargin,
    decimal CalculatedWipBalance,
    decimal PostedWipBalance,
    ProjectWipEntry? LatestPostedWip,
    IReadOnlyList<ProjectTaskSummaryView> Tasks);

// ---------- Application Service ----------

/// Multi-book Projects (WBS tasks, project usage/sales ledger, 4 BC/Rust WIP recognition methods + G/L bridge)
/// and Resources (Person/Machine masters, cost/price rates, timesheet/usage ledger & utilization reporting) service.
public sealed class ProjectAndResourceService(
    IProjectAndResourceStore store,
    MultiBookManager books,
    AccessControlService access,
    IBookClock clock)
{
    readonly object _opLock = new();

    // ---------- Resource Master CRUD ----------

    public IReadOnlyList<ResourceMaster> ListResources(int bookId, string? type = null, bool? blocked = null)
    {
        EnsureBookExists(bookId);
        IEnumerable<ResourceMaster> q = store.ListResources(bookId);
        if (!string.IsNullOrWhiteSpace(type))
        {
            var parsed = ParseResourceType(type);
            q = q.Where(r => r.Type == parsed);
        }
        if (blocked is bool b)
            q = q.Where(r => r.Blocked == b);

        return q.ToList();
    }

    public ResourceMaster GetResource(int bookId, int resourceId)
    {
        EnsureBookExists(bookId);
        return store.FindResourceById(bookId, resourceId)
            ?? throw new NotFoundDomainException($"资源不存在：#{resourceId}");
    }

    public ResourceMaster CreateResource(int actorUserId, int bookId, CreateResourceReq req, string? ip = null)
    {
        var actor = access.RequireActiveUser(actorUserId);
        access.RequirePermission(actorUserId, bookId, Permissions.GlPost);
        EnsureBookExists(bookId);
        books.RequireModuleFeature(bookId, ModuleFeature.Resources);

        var name = AccessControlService.NormalizeRequired(req.Name, "资源名称");
        var resType = string.IsNullOrWhiteSpace(req.Type) ? ResourceType.Person : ParseResourceType(req.Type);
        var baseUom = string.IsNullOrWhiteSpace(req.BaseUom)
            ? "HOUR"
            : NormalizeCode(req.BaseUom, "基本计量单位");

        var (directCost, indirectPct, unitCost) = ComputeResourceCosts(
            req.DirectUnitCost,
            req.IndirectCostPct ?? 0m,
            req.UnitCost);
        var unitPrice = req.UnitPrice ?? 0m;
        if (unitPrice < 0m)
            throw new ArgumentException("资源单价不能为负数");

        ResourceMaster created;
        lock (_opLock)
        {
            var code = string.IsNullOrWhiteSpace(req.Code)
                ? GenerateNextResourceCode(bookId)
                : NormalizeCode(req.Code, "资源编号");

            if (store.ResourceCodeExists(bookId, code))
                throw new ConflictDomainException($"资源编号已存在：{code}");

            created = store.AddResource(new ResourceMaster
            {
                BookId = bookId,
                Code = code,
                Name = name,
                Type = resType,
                BaseUom = baseUom,
                DirectUnitCost = directCost,
                IndirectCostPct = indirectPct,
                UnitCost = unitCost,
                UnitPrice = unitPrice,
                Blocked = req.Blocked,
                CreatedAtUtc = DateTime.UtcNow
            });
        }

        access.Log(actor, bookId, "resource.created", created.Code, $"创建资源 #{created.Id} {created.Name}", true, ip);
        return created;
    }

    public ResourceMaster UpdateResource(int actorUserId, int bookId, int resourceId, UpdateResourceReq req, string? ip = null)
    {
        var actor = access.RequireActiveUser(actorUserId);
        access.RequirePermission(actorUserId, bookId, Permissions.GlPost);
        EnsureBookExists(bookId);

        ResourceMaster saved;
        lock (_opLock)
        {
            var res = store.FindResourceById(bookId, resourceId)
                ?? throw new NotFoundDomainException($"资源不存在：#{resourceId}");

            if (req.Name != null) res.Name = AccessControlService.NormalizeRequired(req.Name, "资源名称");
            if (req.Type != null) res.Type = ParseResourceType(req.Type);
            if (req.BaseUom != null) res.BaseUom = NormalizeCode(req.BaseUom, "基本计量单位");
            if (req.Blocked is bool blk) res.Blocked = blk;

            if (req.DirectUnitCost.HasValue || req.IndirectCostPct.HasValue || req.UnitCost.HasValue)
            {
                var indirect = req.IndirectCostPct ?? res.IndirectCostPct;
                decimal? direct = req.DirectUnitCost ?? (req.UnitCost.HasValue ? null : res.DirectUnitCost);
                var (d, ind, uc) = ComputeResourceCosts(direct, indirect, req.UnitCost);
                res.DirectUnitCost = d;
                res.IndirectCostPct = ind;
                res.UnitCost = uc;
            }

            if (req.UnitPrice is decimal up)
            {
                if (up < 0m) throw new ArgumentException("资源单价不能为负数");
                res.UnitPrice = up;
            }

            saved = store.UpdateResource(res);
        }

        access.Log(actor, bookId, "resource.updated", saved.Code, $"更新资源 #{saved.Id} {saved.Name}", true, ip);
        return saved;
    }

    /// Safely renames the user-facing resource Code while preserving its immutable Id and all ledger references.
    public ResourceMaster RenameResourceCode(int actorUserId, int bookId, int resourceId, string newCode, string? ip = null)
    {
        var actor = access.RequireActiveUser(actorUserId);
        access.RequirePermission(actorUserId, bookId, Permissions.GlPost);
        EnsureBookExists(bookId);

        var normalized = NormalizeCode(newCode, "资源编号");
        string oldCode;
        ResourceMaster renamed;
        lock (_opLock)
        {
            var existing = store.FindResourceById(bookId, resourceId)
                ?? throw new NotFoundDomainException($"资源不存在：#{resourceId}");
            oldCode = existing.Code;
            renamed = store.RenameResourceCode(bookId, resourceId, normalized);
        }

        access.Log(actor, bookId, "resource.renamed", renamed.Code, $"重命名资源 #{renamed.Id} 代码：{oldCode} -> {renamed.Code}", true, ip);
        return renamed;
    }

    // ---------- Resource Usage / Timesheet Ledger ----------

    /// Posts a resource Usage or Sale entry (BC Codeunit 212) with optional Project/Task link and G/L voucher.
    public PostResourceUsageResult PostResourceUsage(
        int actorUserId,
        int bookId,
        int resourceId,
        PostResourceUsageReq req,
        string? ip = null)
    {
        var actor = access.RequireActiveUser(actorUserId);
        access.RequirePermission(actorUserId, bookId, Permissions.GlPost);
        books.RequireModuleFeature(bookId, ModuleFeature.Resources);
        var gl = books.GetLiveBook(bookId);

        if (req.Quantity == 0m)
            throw new ArgumentException("资源数量不能为 0");

        var entryType = string.IsNullOrWhiteSpace(req.EntryType)
            ? ResourceEntryType.Usage
            : ParseResourceEntryType(req.EntryType);

        ResourceLedgerEntry resEntry;
        ProjectLedgerEntry? projEntry = null;
        string? glDocNo = null;
        string resourceCode;

        lock (_opLock)
        {
            var resource = store.FindResourceById(bookId, resourceId)
                ?? throw new NotFoundDomainException($"资源不存在：#{resourceId}");
            if (resource.Blocked)
                throw new ArgumentException($"资源 {resource.Code} 已冻结，无法过账");
            resourceCode = resource.Code;

            var unitCost = req.UnitCost ?? resource.UnitCost;
            var unitPrice = req.UnitPrice ?? resource.UnitPrice;
            if (unitCost < 0m) throw new ArgumentException("单位成本不能为负数");
            if (unitPrice < 0m) throw new ArgumentException("单位价格不能为负数");

            ProjectMaster? project = null;
            string? resolvedTaskCode = null;
            if (req.ProjectId is int pid && pid > 0)
            {
                project = store.FindProjectById(bookId, pid)
                    ?? throw new NotFoundDomainException($"项目不存在：#{pid}");
            }
            else if (!string.IsNullOrWhiteSpace(req.ProjectCode))
            {
                project = store.FindProjectByCode(bookId, req.ProjectCode)
                    ?? throw new NotFoundDomainException($"项目不存在：{req.ProjectCode}");
            }

            if (project != null)
            {
                if (entryType == ResourceEntryType.Usage && project.Status != ProjectStatus.Open)
                    throw new ArgumentException($"项目 {project.Code} 状态为 {project.Status}，仅 Open 状态可登记资源消耗");
                if (entryType == ResourceEntryType.Sale && project.Status is ProjectStatus.Planning or ProjectStatus.Quote)
                    throw new ArgumentException($"项目 {project.Code} 状态为 {project.Status}，无法登记销售分录");
                resolvedTaskCode = ResolveTaskCode(project, req.TaskCode);
            }
            else if (!string.IsNullOrWhiteSpace(req.TaskCode))
            {
                resolvedTaskCode = NormalizeCode(req.TaskCode, "任务编号");
            }

            var precision = GetAmountDecimals(gl);
            // BC Codeunit 212: Sale entries store negated quantity, total_cost, and total_price.
            var signedQty = entryType == ResourceEntryType.Sale ? -req.Quantity : req.Quantity;
            var totalCost = Round(signedQty * unitCost, precision);
            var totalPrice = Round(signedQty * unitPrice, precision);
            var description = string.IsNullOrWhiteSpace(req.Description)
                ? $"{resource.Name} ({entryType})"
                : req.Description.Trim();

            if (req.PostToGl && totalCost != 0m)
            {
                lock (gl)
                {
                    var absCost = Math.Abs(totalCost);
                    var costAcc = ResolveCostAccount(gl, FirstNonEmpty(req.CostAccountCode, project?.WipCostAccountCode));
                    var offsetAcc = ResolveOffsetAccount(gl, req.OffsetAccountCode, "资源成本对方科目", costAcc, "2241", "2202", "100201", "1001");
                    var lines = totalCost > 0m
                        ? new List<LineReq>
                        {
                            JLine(costAcc, absCost, 0m, description, req.Dept, project?.Code),
                            JLine(offsetAcc, 0m, absCost, description, req.Dept, project?.Code)
                        }
                        : new List<LineReq>
                        {
                            JLine(offsetAcc, absCost, 0m, description, req.Dept, project?.Code),
                            JLine(costAcc, 0m, absCost, description, req.Dept, project?.Code)
                        };
                    glDocNo = PostGlVoucher(gl, req.PostingDate, lines, req.Dept, project?.Code).No;
                }
            }

            resEntry = store.AddResourceLedgerEntry(new ResourceLedgerEntry
            {
                BookId = bookId,
                ResourceId = resource.Id,
                PostingDate = req.PostingDate.Date,
                EntryType = entryType,
                Quantity = signedQty,
                UnitCost = unitCost,
                TotalCost = totalCost,
                UnitPrice = unitPrice,
                TotalPrice = totalPrice,
                ProjectId = project?.Id,
                TaskCode = resolvedTaskCode,
                Description = description,
                GlDocNo = glDocNo
            });

            if (project != null && req.SyncProjectLedger)
            {
                var projCost = Round(req.Quantity * unitCost, precision);
                var projPrice = Round(req.Quantity * unitPrice, precision);
                projEntry = store.AddProjectLedgerEntry(new ProjectLedgerEntry
                {
                    BookId = bookId,
                    ProjectId = project.Id,
                    TaskCode = resolvedTaskCode ?? "",
                    PostingDate = req.PostingDate.Date,
                    EntryType = entryType == ResourceEntryType.Sale ? ProjectEntryType.Sale : ProjectEntryType.Usage,
                    SourceKind = "Resource",
                    SourceCode = resource.Code,
                    Quantity = req.Quantity,
                    UnitCost = unitCost,
                    TotalCost = projCost,
                    UnitPrice = unitPrice,
                    TotalPrice = projPrice,
                    Billable = req.Billable,
                    Invoiced = entryType == ResourceEntryType.Sale,
                    Description = description,
                    GlDocNo = glDocNo
                });
            }
        }

        access.Log(
            actor,
            bookId,
            "resource.usage.posted",
            resourceCode,
            $"资源过账 {entryType} 数量 {req.Quantity}（分录 #{resEntry.Id}）",
            true,
            ip);

        return new PostResourceUsageResult(resEntry, projEntry, glDocNo);
    }

    public IReadOnlyList<ResourceLedgerEntry> ListResourceLedger(
        int bookId,
        int? resourceId = null,
        int? projectId = null,
        DateTime? from = null,
        DateTime? to = null)
    {
        EnsureBookExists(bookId);
        if (from.HasValue && to.HasValue && from.Value.Date > to.Value.Date)
            throw new ArgumentException("起始日期不能晚于结束日期");
        return store.ListResourceLedgerEntries(bookId, resourceId, projectId, from, to);
    }

    public ResourceUtilizationReport GetResourceUtilization(int bookId, DateTime? from = null, DateTime? to = null)
    {
        var gl = books.GetLiveBook(bookId);
        var precision = GetAmountDecimals(gl);
        if (from.HasValue && to.HasValue && from.Value.Date > to.Value.Date)
            throw new ArgumentException("起始日期不能晚于结束日期");

        var resources = store.ListResources(bookId);
        var entries = store.ListResourceLedgerEntries(bookId, from: from, to: to);
        var projectEntries = store.ListProjectLedgerEntries(bookId);
        var entriesByResource = entries.GroupBy(e => e.ResourceId).ToDictionary(g => g.Key, g => g.ToList());

        var capacityHours = ComputeAvailableCapacityHours(from, to, entries);
        var rows = new List<ResourceUtilizationRow>(resources.Count);

        foreach (var res in resources)
        {
            entriesByResource.TryGetValue(res.Id, out var resEntries);
            resEntries ??= [];

            var usageEntries = resEntries.Where(e => e.EntryType == ResourceEntryType.Usage).ToList();
            var saleEntries = resEntries.Where(e => e.EntryType == ResourceEntryType.Sale).ToList();

            var usageQty = usageEntries.Sum(e => e.Quantity);
            // Sale entries store negated quantities/amounts per BC Codeunit 212
            var saleQty = saleEntries.Sum(e => -e.Quantity);

            // Count billable hours: linked to project (excluding non-billable project entries) or unlinked positive usage
            var nonBillableProjectQty = projectEntries
                .Where(pe =>
                    pe.EntryType == ProjectEntryType.Usage &&
                    !pe.Billable &&
                    pe.SourceKind.Equals("Resource", StringComparison.OrdinalIgnoreCase) &&
                    pe.SourceCode.Equals(res.Code, StringComparison.OrdinalIgnoreCase) &&
                    (!from.HasValue || pe.PostingDate.Date >= from.Value.Date) &&
                    (!to.HasValue || pe.PostingDate.Date <= to.Value.Date))
                .Sum(pe => pe.Quantity);

            var projectLinkedQty = usageEntries.Where(e => e.ProjectId.HasValue).Sum(e => e.Quantity);
            var billableQty = Math.Max(0m, projectLinkedQty - nonBillableProjectQty);
            var nonBillableQty = Math.Max(0m, usageQty - billableQty);

            var totalCost = Round(usageEntries.Sum(e => e.TotalCost), precision);
            var totalPrice = Round(usageEntries.Sum(e => e.TotalPrice), precision);
            var invoicedPrice = Round(saleEntries.Sum(e => -e.TotalPrice), precision);

            var avail = res.Blocked ? 0m : capacityHours;
            var utilPct = avail > 0m ? Round(usageQty * 100m / avail, 2) : 0m;
            var billablePct = usageQty > 0m ? Round(billableQty * 100m / usageQty, 2) : 0m;

            rows.Add(new ResourceUtilizationRow(
                res.Id,
                res.Code,
                res.Name,
                res.Type,
                res.BaseUom,
                res.Blocked,
                usageQty,
                saleQty,
                billableQty,
                nonBillableQty,
                avail,
                utilPct,
                billablePct,
                totalCost,
                totalPrice,
                invoicedPrice));
        }

        var sumUsage = rows.Sum(r => r.UsageQuantity);
        var sumBillable = rows.Sum(r => r.BillableQuantity);
        var sumAvail = rows.Sum(r => r.AvailableCapacity);
        var overallUtil = sumAvail > 0m ? Round(sumUsage * 100m / sumAvail, 2) : 0m;
        var overallBill = sumUsage > 0m ? Round(sumBillable * 100m / sumUsage, 2) : 0m;

        return new ResourceUtilizationReport(
            bookId,
            from?.Date,
            to?.Date,
            rows.Count,
            sumUsage,
            sumBillable,
            sumAvail,
            overallUtil,
            overallBill,
            Round(rows.Sum(r => r.TotalCost), precision),
            Round(rows.Sum(r => r.TotalPrice), precision),
            Round(rows.Sum(r => r.InvoicedPrice), precision),
            rows);
    }

    // ---------- Project Master & WBS Tasks ----------

    public IReadOnlyList<ProjectMaster> ListProjects(int bookId, string? status = null, string? customerCode = null)
    {
        EnsureBookExists(bookId);
        IEnumerable<ProjectMaster> q = store.ListProjects(bookId);
        if (!string.IsNullOrWhiteSpace(status))
        {
            var parsed = ParseProjectStatus(status);
            q = q.Where(p => p.Status == parsed);
        }
        if (!string.IsNullOrWhiteSpace(customerCode))
        {
            var cust = customerCode.Trim();
            q = q.Where(p => p.CustomerCode.Equals(cust, StringComparison.OrdinalIgnoreCase));
        }
        return q.ToList();
    }

    public ProjectMaster GetProject(int bookId, int projectId)
    {
        EnsureBookExists(bookId);
        return store.FindProjectById(bookId, projectId)
            ?? throw new NotFoundDomainException($"项目不存在：#{projectId}");
    }

    public ProjectMaster CreateProject(int actorUserId, int bookId, CreateProjectReq req, string? ip = null)
    {
        var actor = access.RequireActiveUser(actorUserId);
        access.RequirePermission(actorUserId, bookId, Permissions.GlPost);
        var gl = books.GetLiveBook(bookId);

        var name = AccessControlService.NormalizeRequired(req.Name, "项目名称");
        var status = string.IsNullOrWhiteSpace(req.Status) ? ProjectStatus.Open : ParseProjectStatus(req.Status);
        var wipMethod = string.IsNullOrWhiteSpace(req.WipMethod) ? WipMethod.PercentageOfCompletion : ParseWipMethod(req.WipMethod);

        if (req.StartingDate.HasValue && req.EndingDate.HasValue && req.StartingDate.Value.Date > req.EndingDate.Value.Date)
            throw new ArgumentException("项目开始日期不能晚于结束日期");

        var initialTasks = new List<ProjectTask>();
        if (req.Tasks is { Count: > 0 })
        {
            foreach (var t in req.Tasks)
                ApplyUpsertTask(initialTasks, t);
        }

        ProjectMaster created;
        lock (_opLock)
        {
            string assetAcc, costAcc, salesAcc;
            lock (gl)
            {
                assetAcc = string.IsNullOrWhiteSpace(req.WipAssetAccountCode)
                    ? ""
                    : ValidatePostingAccount(gl, req.WipAssetAccountCode, "在建工程 WIP 资产");
                costAcc = string.IsNullOrWhiteSpace(req.WipCostAccountCode)
                    ? ""
                    : ValidatePostingAccount(gl, req.WipCostAccountCode, "项目成本");
                salesAcc = string.IsNullOrWhiteSpace(req.WipSalesAccountCode)
                    ? ""
                    : ValidatePostingAccount(gl, req.WipSalesAccountCode, "项目收入");
            }

            var code = string.IsNullOrWhiteSpace(req.Code)
                ? GenerateNextProjectCode(bookId)
                : NormalizeCode(req.Code, "项目编号");

            if (store.ProjectCodeExists(bookId, code))
                throw new ConflictDomainException($"项目编号已存在：{code}");

            created = store.AddProject(new ProjectMaster
            {
                BookId = bookId,
                Code = code,
                Name = name,
                CustomerCode = req.CustomerCode?.Trim() ?? "",
                Status = status,
                WipMethod = wipMethod,
                StartingDate = req.StartingDate?.Date,
                EndingDate = req.EndingDate?.Date,
                WipAssetAccountCode = assetAcc,
                WipCostAccountCode = costAcc,
                WipSalesAccountCode = salesAcc,
                Tasks = initialTasks,
                CreatedAtUtc = DateTime.UtcNow
            });
        }

        access.Log(actor, bookId, "project.created", created.Code, $"创建项目 #{created.Id} {created.Name}（WIP：{created.WipMethod}）", true, ip);
        return created;
    }

    public ProjectMaster UpdateProject(int actorUserId, int bookId, int projectId, UpdateProjectReq req, string? ip = null)
    {
        var actor = access.RequireActiveUser(actorUserId);
        access.RequirePermission(actorUserId, bookId, Permissions.GlPost);
        var gl = books.GetLiveBook(bookId);

        ProjectMaster saved;
        lock (_opLock)
        {
            var project = store.FindProjectById(bookId, projectId)
                ?? throw new NotFoundDomainException($"项目不存在：#{projectId}");

            if (req.Name != null) project.Name = AccessControlService.NormalizeRequired(req.Name, "项目名称");
            if (req.CustomerCode != null) project.CustomerCode = req.CustomerCode.Trim();
            if (req.Status != null) project.Status = ParseProjectStatus(req.Status);
            if (req.WipMethod != null) project.WipMethod = ParseWipMethod(req.WipMethod);
            if (req.StartingDate.HasValue) project.StartingDate = req.StartingDate.Value.Date;
            if (req.EndingDate.HasValue) project.EndingDate = req.EndingDate.Value.Date;

            if (project.StartingDate.HasValue && project.EndingDate.HasValue && project.StartingDate.Value > project.EndingDate.Value)
                throw new ArgumentException("项目开始日期不能晚于结束日期");

            lock (gl)
            {
                if (req.WipAssetAccountCode != null)
                    project.WipAssetAccountCode = req.WipAssetAccountCode.Trim() == ""
                        ? ""
                        : ValidatePostingAccount(gl, req.WipAssetAccountCode, "在建工程 WIP 资产");
                if (req.WipCostAccountCode != null)
                    project.WipCostAccountCode = req.WipCostAccountCode.Trim() == ""
                        ? ""
                        : ValidatePostingAccount(gl, req.WipCostAccountCode, "项目成本");
                if (req.WipSalesAccountCode != null)
                    project.WipSalesAccountCode = req.WipSalesAccountCode.Trim() == ""
                        ? ""
                        : ValidatePostingAccount(gl, req.WipSalesAccountCode, "项目收入");
            }

            saved = store.UpdateProject(project);
        }

        access.Log(actor, bookId, "project.updated", saved.Code, $"更新项目 #{saved.Id} {saved.Name}（状态：{saved.Status}）", true, ip);
        return saved;
    }

    /// Safely renames the user-facing project Code while preserving its immutable Id and all ledger/WIP history.
    public ProjectMaster RenameProjectCode(int actorUserId, int bookId, int projectId, string newCode, string? ip = null)
    {
        var actor = access.RequireActiveUser(actorUserId);
        access.RequirePermission(actorUserId, bookId, Permissions.GlPost);
        EnsureBookExists(bookId);

        var normalized = NormalizeCode(newCode, "项目编号");
        string oldCode;
        ProjectMaster renamed;
        lock (_opLock)
        {
            var existing = store.FindProjectById(bookId, projectId)
                ?? throw new NotFoundDomainException($"项目不存在：#{projectId}");
            oldCode = existing.Code;
            renamed = store.RenameProjectCode(bookId, projectId, normalized);
        }

        access.Log(actor, bookId, "project.renamed", renamed.Code, $"重命名项目 #{renamed.Id} 代码：{oldCode} -> {renamed.Code}", true, ip);
        return renamed;
    }

    /// Creates or updates a WBS task inside a project, validating parent hierarchy and non-negative budgets.
    public ProjectMaster UpsertProjectTask(int actorUserId, int bookId, int projectId, UpsertProjectTaskReq req, string? ip = null)
    {
        var actor = access.RequireActiveUser(actorUserId);
        access.RequirePermission(actorUserId, bookId, Permissions.GlPost);
        EnsureBookExists(bookId);

        ProjectMaster saved;
        string taskCode;
        lock (_opLock)
        {
            var project = store.FindProjectById(bookId, projectId)
                ?? throw new NotFoundDomainException($"项目不存在：#{projectId}");

            taskCode = ApplyUpsertTask(project.Tasks, req);
            saved = store.UpdateProject(project);
        }

        access.Log(actor, bookId, "project.task.upserted", $"{saved.Code}/{taskCode}", $"维护项目 WBS 任务 {taskCode}", true, ip);
        return saved;
    }

    // ---------- Project Usage & Invoicing ----------

    /// Posts Resource, Item, or G/L Expense usage onto an Open project task and bridges cost to G/L via GlOps.Post.
    public PostProjectUsageResult PostProjectUsage(
        int actorUserId,
        int bookId,
        int projectId,
        PostProjectUsageReq req,
        string? ip = null)
    {
        var actor = access.RequireActiveUser(actorUserId);
        access.RequirePermission(actorUserId, bookId, Permissions.GlPost);
        var gl = books.GetLiveBook(bookId);

        if (req.Quantity <= 0m)
            throw new ArgumentException("项目消耗数量必须大于 0");

        var sourceKind = NormalizeSourceKind(req.SourceKind);
        if (sourceKind == "Resource") books.RequireModuleFeature(bookId, ModuleFeature.Resources, "项目消耗不能用资源");
        var sourceCodeRaw = AccessControlService.NormalizeRequired(req.SourceCode, "来源代码");

        ProjectLedgerEntry projEntry;
        ResourceLedgerEntry? resEntry = null;
        string? glDocNo = null;
        string projectCode;

        lock (_opLock)
        {
            var project = store.FindProjectById(bookId, projectId)
                ?? throw new NotFoundDomainException($"项目不存在：#{projectId}");
            if (project.Status != ProjectStatus.Open)
                throw new ArgumentException($"项目 {project.Code} 状态为 {project.Status}，仅 Open 状态可过账项目消耗");
            projectCode = project.Code;

            var taskCode = ResolveTaskCode(project, req.TaskCode);
            var precision = GetAmountDecimals(gl);

            ResourceMaster? resource = null;
            string sourceCode = sourceCodeRaw;
            decimal unitCost;
            decimal unitPrice;

            if (sourceKind == "Resource")
            {
                resource = store.FindResourceByCode(bookId, sourceCodeRaw)
                    ?? (int.TryParse(sourceCodeRaw, out var rid) ? store.FindResourceById(bookId, rid) : null)
                    ?? throw new NotFoundDomainException($"资源不存在：{sourceCodeRaw}");
                if (resource.Blocked)
                    throw new ArgumentException($"资源 {resource.Code} 已冻结，无法过账");
                sourceCode = resource.Code;
                unitCost = req.UnitCost ?? resource.UnitCost;
                unitPrice = req.UnitPrice ?? resource.UnitPrice;
            }
            else if (sourceKind == "Item")
            {
                Item? item;
                lock (gl)
                {
                    item = gl.M.Items.FirstOrDefault(i =>
                        i.No.Equals(sourceCodeRaw, StringComparison.OrdinalIgnoreCase) ||
                        i.Name.Equals(sourceCodeRaw, StringComparison.OrdinalIgnoreCase));
                }
                sourceCode = item != null ? item.No : sourceCodeRaw.Trim().ToUpperInvariant();
                unitCost = req.UnitCost ?? item?.StandardCost ?? 0m;
                unitPrice = req.UnitPrice ?? item?.UnitPrice ?? 0m;
            }
            else // GlExpense
            {
                sourceCode = sourceCodeRaw.Trim();
                unitCost = req.UnitCost ?? 0m;
                unitPrice = req.UnitPrice ?? 0m;
            }

            if (unitCost < 0m) throw new ArgumentException("单位成本不能为负数");
            if (unitPrice < 0m) throw new ArgumentException("单位价格不能为负数");

            var totalCost = Round(req.Quantity * unitCost, precision);
            var totalPrice = Round(req.Quantity * unitPrice, precision);
            var description = string.IsNullOrWhiteSpace(req.Description)
                ? $"项目 {project.Code} {(taskCode == "" ? "" : taskCode + " ")}{sourceKind} 消耗：{sourceCode}"
                : req.Description.Trim();

            if (req.PostToGl && totalCost > 0m)
            {
                lock (gl)
                {
                    var requestedCostAcc = !string.IsNullOrWhiteSpace(req.CostAccountCode)
                        ? req.CostAccountCode
                        : sourceKind == "GlExpense"
                            ? sourceCode
                            : !string.IsNullOrWhiteSpace(project.WipCostAccountCode)
                                ? project.WipCostAccountCode
                                : null;

                    var costAcc = ResolveCostAccount(gl, requestedCostAcc);
                    var offsetFallbacks = sourceKind == "Item"
                        ? new[] { "1405", "1403", "1406", "2241", "2202", "100201" }
                        : new[] { "2241", "2202", "100201", "1001" };
                    var offsetAcc = ResolveOffsetAccount(gl, req.OffsetAccountCode, "项目成本对方科目", costAcc, offsetFallbacks);

                    var lines = new List<LineReq>
                    {
                        JLine(costAcc, totalCost, 0m, description, req.Dept, project.Code),
                        JLine(offsetAcc, 0m, totalCost, description, req.Dept, project.Code)
                    };
                    glDocNo = PostGlVoucher(gl, req.PostingDate, lines, req.Dept, project.Code).No;
                }
            }

            if (resource != null)
            {
                resEntry = store.AddResourceLedgerEntry(new ResourceLedgerEntry
                {
                    BookId = bookId,
                    ResourceId = resource.Id,
                    PostingDate = req.PostingDate.Date,
                    EntryType = ResourceEntryType.Usage,
                    Quantity = req.Quantity,
                    UnitCost = unitCost,
                    TotalCost = totalCost,
                    UnitPrice = unitPrice,
                    TotalPrice = totalPrice,
                    ProjectId = project.Id,
                    TaskCode = taskCode == "" ? null : taskCode,
                    Description = description,
                    GlDocNo = glDocNo
                });
            }

            projEntry = store.AddProjectLedgerEntry(new ProjectLedgerEntry
            {
                BookId = bookId,
                ProjectId = project.Id,
                TaskCode = taskCode,
                PostingDate = req.PostingDate.Date,
                EntryType = ProjectEntryType.Usage,
                SourceKind = sourceKind,
                SourceCode = sourceCode,
                Quantity = req.Quantity,
                UnitCost = unitCost,
                TotalCost = totalCost,
                UnitPrice = unitPrice,
                TotalPrice = totalPrice,
                Billable = req.Billable,
                Invoiced = false,
                Description = description,
                GlDocNo = glDocNo
            });
        }

        access.Log(
            actor,
            bookId,
            "project.usage.posted",
            projectCode,
            $"项目消耗过账 {sourceKind} {projEntry.SourceCode} 成本 {projEntry.TotalCost:N2}（分录 #{projEntry.Id}）",
            true,
            ip);

        return new PostProjectUsageResult(projEntry, resEntry, glDocNo);
    }

    /// Marks billable project usage entries as invoiced, records Project Sale ledger entries,
    /// and posts a balanced revenue voucher (Dr Receivable / Cr Project Revenue) via GlOps.Post.
    public PostProjectInvoiceResult PostProjectInvoice(
        int actorUserId,
        int bookId,
        int projectId,
        PostProjectInvoiceReq req,
        string? ip = null)
    {
        var actor = access.RequireActiveUser(actorUserId);
        access.RequirePermission(actorUserId, bookId, Permissions.GlPost);
        var gl = books.GetLiveBook(bookId);

        if (req.DirectAmount is decimal da && da < 0m)
            throw new ArgumentException("直接开票金额不能为负数");

        ProjectMaster project;
        string glDocNo;
        decimal totalAmount;
        decimal totalCost;
        var saleEntries = new List<ProjectLedgerEntry>();
        var resSaleEntries = new List<ResourceLedgerEntry>();
        int invoicedUsageCount;

        lock (_opLock)
        {
            project = store.FindProjectById(bookId, projectId)
                ?? throw new NotFoundDomainException($"项目不存在：#{projectId}");
            if (project.Status is ProjectStatus.Planning or ProjectStatus.Quote)
                throw new ArgumentException($"项目 {project.Code} 状态为 {project.Status}，尚未启动，无法开票");

            var precision = GetAmountDecimals(gl);
            var selectedUsage = new List<ProjectLedgerEntry>();

            if (req.UsageEntryIds is { Count: > 0 })
            {
                foreach (var entryId in req.UsageEntryIds.Distinct())
                {
                    var e = store.FindProjectLedgerEntryById(bookId, entryId)
                        ?? throw new NotFoundDomainException($"项目分录不存在：#{entryId}");
                    if (e.ProjectId != projectId)
                        throw new ArgumentException($"项目分录 #{entryId} 不属于项目 {project.Code}");
                    if (e.EntryType != ProjectEntryType.Usage)
                        throw new ArgumentException($"项目分录 #{entryId} 不是消耗分录，无法开票");
                    if (!e.Billable)
                        throw new ArgumentException($"项目分录 #{entryId} 标记为不可计费，无法开票");
                    if (e.Invoiced)
                        throw new ConflictDomainException($"项目分录 #{entryId} 已开票，不能重复开票");
                    selectedUsage.Add(e);
                }
            }
            else if (!req.DirectAmount.HasValue || req.DirectAmount.Value <= 0m)
            {
                var normTask = string.IsNullOrWhiteSpace(req.TaskCode) ? null : NormalizeCode(req.TaskCode, "任务编号");
                selectedUsage = store.ListProjectLedgerEntries(bookId, projectId, normTask)
                    .Where(e => e.EntryType == ProjectEntryType.Usage && e.Billable && !e.Invoiced)
                    .ToList();
            }

            var directAmt = Round(req.DirectAmount ?? 0m, precision);
            totalAmount = Round(selectedUsage.Sum(e => e.TotalPrice) + directAmt, precision);
            totalCost = Round(selectedUsage.Sum(e => e.TotalCost), precision);
            invoicedUsageCount = selectedUsage.Count;

            if (totalAmount <= 0m)
                throw new ArgumentException("没有可开票的计费项目分录或正数开票金额");

            var description = string.IsNullOrWhiteSpace(req.Description)
                ? $"项目 {project.Code} 结算开票（{project.Name}）"
                : req.Description.Trim();

            lock (gl)
            {
                var recvAcc = ResolveReceivableAccount(gl, req.ReceivableAccountCode, project.CustomerCode);
                var revAcc = ResolveSalesAccount(gl, FirstNonEmpty(req.RevenueAccountCode, project.WipSalesAccountCode));
                if (recvAcc.Equals(revAcc, StringComparison.OrdinalIgnoreCase))
                    throw new ArgumentException($"应收科目与收入科目不能相同：{recvAcc}");

                var lines = new List<LineReq>
                {
                    JLine(recvAcc, totalAmount, 0m, description, req.Dept, project.Code),
                    JLine(revAcc, 0m, totalAmount, description, req.Dept, project.Code)
                };
                glDocNo = PostGlVoucher(gl, req.PostingDate, lines, req.Dept, project.Code).No;
            }

            // Mark selected usage entries as invoiced and generate corresponding Sale entries
            foreach (var usage in selectedUsage)
            {
                usage.Invoiced = true;
                store.UpdateProjectLedgerEntry(usage);

                var sale = store.AddProjectLedgerEntry(new ProjectLedgerEntry
                {
                    BookId = bookId,
                    ProjectId = projectId,
                    TaskCode = usage.TaskCode,
                    PostingDate = req.PostingDate.Date,
                    EntryType = ProjectEntryType.Sale,
                    SourceKind = usage.SourceKind,
                    SourceCode = usage.SourceCode,
                    Quantity = usage.Quantity,
                    UnitCost = usage.UnitCost,
                    TotalCost = usage.TotalCost,
                    UnitPrice = usage.UnitPrice,
                    TotalPrice = usage.TotalPrice,
                    Billable = true,
                    Invoiced = true,
                    Description = description,
                    GlDocNo = glDocNo
                });
                saleEntries.Add(sale);

                if (req.PostResourceSaleEntries &&
                    usage.SourceKind.Equals("Resource", StringComparison.OrdinalIgnoreCase))
                {
                    var res = store.FindResourceByCode(bookId, usage.SourceCode);
                    if (res != null && !res.Blocked)
                    {
                        // BC Codeunit 212: Sale entries negate quantity, total_cost, total_price
                        resSaleEntries.Add(store.AddResourceLedgerEntry(new ResourceLedgerEntry
                        {
                            BookId = bookId,
                            ResourceId = res.Id,
                            PostingDate = req.PostingDate.Date,
                            EntryType = ResourceEntryType.Sale,
                            Quantity = -usage.Quantity,
                            UnitCost = usage.UnitCost,
                            TotalCost = -usage.TotalCost,
                            UnitPrice = usage.UnitPrice,
                            TotalPrice = -usage.TotalPrice,
                            ProjectId = projectId,
                            TaskCode = usage.TaskCode == "" ? null : usage.TaskCode,
                            Description = description,
                            GlDocNo = glDocNo
                        }));
                    }
                }
            }

            if (directAmt > 0m)
            {
                var taskCode = string.IsNullOrWhiteSpace(req.TaskCode)
                    ? (project.Tasks.FirstOrDefault()?.TaskCode ?? "")
                    : ResolveTaskCode(project, req.TaskCode);

                saleEntries.Add(store.AddProjectLedgerEntry(new ProjectLedgerEntry
                {
                    BookId = bookId,
                    ProjectId = projectId,
                    TaskCode = taskCode,
                    PostingDate = req.PostingDate.Date,
                    EntryType = ProjectEntryType.Sale,
                    SourceKind = "Milestone",
                    SourceCode = project.Code,
                    Quantity = 1m,
                    UnitCost = 0m,
                    TotalCost = 0m,
                    UnitPrice = directAmt,
                    TotalPrice = directAmt,
                    Billable = true,
                    Invoiced = true,
                    Description = description,
                    GlDocNo = glDocNo
                }));
            }
        }

        access.Log(
            actor,
            bookId,
            "project.invoice.posted",
            project.Code,
            $"项目开票金额 {totalAmount:N2}（凭证 {glDocNo}，结算消耗 {invoicedUsageCount} 笔）",
            true,
            ip);

        return new PostProjectInvoiceResult(
            project.Id,
            project.Code,
            req.PostingDate.Date,
            glDocNo,
            totalAmount,
            totalCost,
            invoicedUsageCount,
            saleEntries,
            resSaleEntries);
    }

    // ---------- 4 WIP Recognition Methods + G/L Bridge ----------

    /// Calculates WIP as of <paramref name="asOfDate"/> using one of the 4 BC/Rust WIP methods
    /// (CostValue, SalesValue, PercentageOfCompletion, CompletedContract) and stages the unposted snapshot.
    public ProjectWipEntry CalculateWip(
        int bookId,
        int projectId,
        DateTime asOfDate,
        WipMethod? methodOverride = null)
    {
        books.RequireModuleFeature(bookId, ModuleFeature.Wip);
        var gl = books.GetLiveBook(bookId);
        var precision = GetAmountDecimals(gl);

        lock (_opLock)
        {
            var project = store.FindProjectById(bookId, projectId)
                ?? throw new NotFoundDomainException($"项目不存在：#{projectId}");

            var calc = ComputeWipSnapshot(bookId, project, asOfDate.Date, methodOverride ?? project.WipMethod, precision);
            store.RemoveUnpostedWipEntries(bookId, projectId);
            return store.AddProjectWipEntry(calc.Entry);
        }
    }

    /// Calculates WIP and atomically posts balanced WIP adjustment voucher to G/L via GlOps.Post
    /// (reversing any previously open posted WIP snapshot in the same G/L transaction).
    public ProjectWipEntry PostWipToGl(
        int actorUserId,
        int bookId,
        int projectId,
        DateTime asOfDate,
        PostWipReq? req = null,
        string? ip = null)
    {
        var actor = access.RequireActiveUser(actorUserId);
        access.RequirePermission(actorUserId, bookId, Permissions.GlPost);
        books.RequireModuleFeature(bookId, ModuleFeature.Wip);
        var gl = books.GetLiveBook(bookId);

        WipMethod? methodOverride = !string.IsNullOrWhiteSpace(req?.Method)
            ? ParseWipMethod(req.Method)
            : null;

        ProjectWipEntry saved;
        string projectCode;

        lock (_opLock)
        {
            var project = store.FindProjectById(bookId, projectId)
                ?? throw new NotFoundDomainException($"项目不存在：#{projectId}");
            projectCode = project.Code;

            var prior = store.FindLatestPostedWipEntry(bookId, projectId);
            if (prior != null && asOfDate.Date < prior.AsOfDate.Date)
                throw new ArgumentException($"WIP 过账日期 {asOfDate:yyyy-MM-dd} 不能早于上次 WIP 过账日期 {prior.AsOfDate:yyyy-MM-dd}");

            var precision = GetAmountDecimals(gl);
            var method = methodOverride ?? project.WipMethod;
            var calc = ComputeWipSnapshot(bookId, project, asOfDate.Date, method, precision);

            var prevCostWip = prior != null ? Round(prior.ActualCost - prior.RecognizedCost, precision) : 0m;
            var prevSalesWip = prior != null ? Round(prior.RecognizedSales - prior.InvoicedSales, precision) : 0m;

            var newCostWip = calc.WipCostBalance;
            var newSalesWip = calc.WipSalesBalance;

            if (prior == null && newCostWip == 0m && newSalesWip == 0m)
                throw new ArgumentException($"项目 {project.Code} 当前在建工程(WIP)调整金额为 0，无需过账");

            if (prior != null && prevCostWip == newCostWip && prevSalesWip == newSalesWip)
                throw new ArgumentException($"项目 {project.Code} 当前 WIP 余额与上次过账一致（无净变动），无需重复过账");

            string glDocNo;
            lock (gl)
            {
                var wipAssetAcc = ResolveWipAssetAccount(gl, FirstNonEmpty(req?.WipAssetAccountCode, project.WipAssetAccountCode));
                var wipCostAcc = ResolveCostAccount(gl, FirstNonEmpty(req?.WipCostAccountCode, project.WipCostAccountCode));
                var wipSalesAcc = ResolveSalesAccount(gl, FirstNonEmpty(req?.WipSalesAccountCode, project.WipSalesAccountCode));

                if (wipAssetAcc.Equals(wipCostAcc, StringComparison.OrdinalIgnoreCase) ||
                    wipAssetAcc.Equals(wipSalesAcc, StringComparison.OrdinalIgnoreCase))
                    throw new ArgumentException($"WIP 资产科目 ({wipAssetAcc}) 不能与项目成本/收入科目相同");

                var lines = new List<LineReq>();
                var memo = string.IsNullOrWhiteSpace(req?.Description)
                    ? $"项目 {project.Code} WIP 确认 ({method}, 截止 {asOfDate:yyyy-MM-dd})"
                    : req.Description.Trim();

                // Step 1: Reverse previously posted open WIP balances (matches Rust post_project_wip_to_gl)
                if (prior != null)
                {
                    var revMemo = $"冲销前期 WIP 余额 ({project.Code}, {prior.AsOfDate:yyyy-MM-dd})";
                    AppendWipSnapshotLines(lines, wipAssetAcc, wipCostAcc, wipSalesAcc, prevCostWip, prevSalesWip, reverse: true, revMemo, req?.Dept, project.Code);
                }

                // Step 2: Post new WIP snapshot balances
                AppendWipSnapshotLines(lines, wipAssetAcc, wipCostAcc, wipSalesAcc, newCostWip, newSalesWip, reverse: false, memo, req?.Dept, project.Code);

                if (lines.Count == 0)
                    throw new ArgumentException($"项目 {project.Code} 没有可过账的 WIP 凭证行");

                glDocNo = PostGlVoucher(gl, asOfDate.Date, lines, req?.Dept, project.Code).No;
            }

            store.RemoveUnpostedWipEntries(bookId, projectId);
            calc.Entry.GlDocNo = glDocNo;
            calc.Entry.PostedToGl = true;
            saved = store.AddProjectWipEntry(calc.Entry);
        }

        access.Log(
            actor,
            bookId,
            "project.wip.posted",
            projectCode,
            $"项目 WIP 过账 ({saved.Method}) 余额 {saved.WipBalance:N2}，确认成本 {saved.RecognizedCost:N2}，确认收入 {saved.RecognizedSales:N2}（凭证 {saved.GlDocNo}）",
            true,
            ip);

        return saved;
    }

    // ---------- Queries & Reporting ----------

    public IReadOnlyList<ProjectLedgerEntry> ListProjectLedger(
        int bookId,
        int? projectId = null,
        string? taskCode = null,
        DateTime? asOfDate = null)
    {
        EnsureBookExists(bookId);
        return store.ListProjectLedgerEntries(bookId, projectId, taskCode, asOfDate);
    }

    public IReadOnlyList<ProjectWipEntry> ListProjectWipEntries(int bookId, int? projectId = null)
    {
        EnsureBookExists(bookId);
        return store.ListProjectWipEntries(bookId, projectId);
    }

    public ProjectSummaryView GetProjectSummary(int bookId, int projectId, DateTime? asOfDate = null)
    {
        var gl = books.GetLiveBook(bookId);
        var precision = GetAmountDecimals(gl);
        var effectiveAsOf = (asOfDate ?? clock.TodayInBook(bookId)).Date;

        var project = store.FindProjectById(bookId, projectId)
            ?? throw new NotFoundDomainException($"项目不存在：#{projectId}");

        var entries = store.ListProjectLedgerEntries(bookId, projectId, asOfDate: effectiveAsOf);
        var wipCalc = ComputeWipSnapshot(bookId, project, effectiveAsOf, project.WipMethod, precision);
        var latestPostedWip = store.FindLatestPostedWipEntry(bookId, projectId);

        var budgetCost = Round(project.Tasks.Sum(t => t.BudgetCost), precision);
        var budgetBillable = Round(project.Tasks.Sum(t => t.BudgetBillable), precision);
        var usageEntries = entries.Where(e => e.EntryType == ProjectEntryType.Usage).ToList();
        var saleEntries = entries.Where(e => e.EntryType == ProjectEntryType.Sale).ToList();

        var actualCost = Round(usageEntries.Sum(e => e.TotalCost), precision);
        var billableUsage = Round(usageEntries.Where(e => e.Billable).Sum(e => e.TotalPrice), precision);
        var unbilled = Round(usageEntries.Where(e => e.Billable && !e.Invoiced).Sum(e => e.TotalPrice), precision);
        var invoicedSales = Round(saleEntries.Sum(e => e.TotalPrice), precision);

        var costVariance = Round(budgetCost - actualCost, precision);
        var costCompletionPct = budgetCost > 0m
            ? Math.Min(100m, Round(actualCost * 100m / budgetCost, 2))
            : 0m;
        var grossMargin = Round(invoicedSales - actualCost, precision);
        var grossMarginPct = invoicedSales > 0m
            ? Round(grossMargin * 100m / invoicedSales, 2)
            : 0m;

        var taskSummaries = project.Tasks
            .OrderBy(t => t.TaskCode, StringComparer.Ordinal)
            .Select(t =>
            {
                var tUsage = usageEntries.Where(e => e.TaskCode.Equals(t.TaskCode, StringComparison.OrdinalIgnoreCase)).ToList();
                var tSales = saleEntries.Where(e => e.TaskCode.Equals(t.TaskCode, StringComparison.OrdinalIgnoreCase)).ToList();
                var tActual = Round(tUsage.Sum(e => e.TotalCost), precision);
                var tBillable = Round(tUsage.Where(e => e.Billable).Sum(e => e.TotalPrice), precision);
                var tUnbilled = Round(tUsage.Where(e => e.Billable && !e.Invoiced).Sum(e => e.TotalPrice), precision);
                var tInvoiced = Round(tSales.Sum(e => e.TotalPrice), precision);
                return new ProjectTaskSummaryView(
                    t.TaskCode,
                    t.ParentTaskCode,
                    t.Name,
                    t.Status,
                    Round(t.BudgetCost, precision),
                    tActual,
                    Round(t.BudgetCost - tActual, precision),
                    Round(t.BudgetBillable, precision),
                    tBillable,
                    tInvoiced,
                    tUnbilled);
            })
            .ToList();

        return new ProjectSummaryView(
            project,
            effectiveAsOf,
            budgetCost,
            actualCost,
            costVariance,
            costCompletionPct,
            budgetBillable,
            billableUsage,
            unbilled,
            invoicedSales,
            grossMargin,
            grossMarginPct,
            wipCalc.Entry.RecognizedCost,
            wipCalc.Entry.RecognizedSales,
            Round(wipCalc.Entry.RecognizedSales - wipCalc.Entry.RecognizedCost, precision),
            wipCalc.Entry.WipBalance,
            latestPostedWip?.WipBalance ?? 0m,
            latestPostedWip,
            taskSummaries);
    }

    // ---------- WIP Core Engine (Ported from Rust projects/src/project_full/wip.rs) ----------

    readonly record struct WipCalcSnapshot(
        ProjectWipEntry Entry,
        decimal WipCostBalance,
        decimal WipSalesBalance);

    WipCalcSnapshot ComputeWipSnapshot(
        int bookId,
        ProjectMaster project,
        DateTime asOfDate,
        WipMethod method,
        int precision)
    {
        var entries = store.ListProjectLedgerEntries(bookId, project.Id, asOfDate: asOfDate);

        var budgetCost = Round(project.Tasks.Sum(t => t.BudgetCost), precision);
        var contractBillable = Round(project.Tasks.Sum(t => t.BudgetBillable), precision);

        var usageEntries = entries.Where(e => e.EntryType == ProjectEntryType.Usage).ToList();
        var saleEntries = entries.Where(e => e.EntryType == ProjectEntryType.Sale).ToList();

        var actualCost = Round(usageEntries.Sum(e => e.TotalCost), precision);
        var usageTotalPrice = Round(usageEntries.Where(e => e.Billable).Sum(e => e.TotalPrice), precision);
        var invoicedSales = Round(saleEntries.Sum(e => e.TotalPrice), precision);

        var isCompleted = project.Status == ProjectStatus.Completed;
        decimal recognizedCost;
        decimal recognizedSales;

        if (isCompleted)
        {
            // Completed project: recognize all actual costs and invoiced sales, clearing WIP to 0.
            recognizedCost = actualCost;
            recognizedSales = invoicedSales;
        }
        else
        {
            switch (method)
            {
                case WipMethod.CompletedContract:
                    // Defer all costs and sales until completion.
                    recognizedCost = 0m;
                    recognizedSales = 0m;
                    break;

                case WipMethod.CostValue:
                {
                    // BC / Rust CostValue formula:
                    // WIP Cost = (UsageCost * ContractBillable / ScheduleBillable) - (BudgetCost * InvoicedSales / ScheduleBillable)
                    // Since ScheduleBillable == ContractBillable in task WBS:
                    // WIP Cost = ActualCost - Round(BudgetCost * InvoicedSales / ContractBillable) when ContractBillable > 0, else ActualCost.
                    var wipCost = contractBillable == 0m
                        ? actualCost
                        : Round(actualCost - (budgetCost * invoicedSales / contractBillable), precision);
                    recognizedCost = Round(actualCost - wipCost, precision);
                    recognizedSales = invoicedSales;
                    break;
                }

                case WipMethod.SalesValue:
                {
                    // BC / Rust SalesValue formula:
                    // Earned Sales = UsagePrice * ContractBillable / ScheduleBillable (when ContractBillable > 0; else InvoicedSales).
                    // Recognized Cost = ActualCost; WIP Sales = Earned Sales - Invoiced Sales.
                    var wipSales = contractBillable == 0m
                        ? 0m
                        : Round(usageTotalPrice - invoicedSales, precision);
                    recognizedCost = actualCost;
                    recognizedSales = Round(invoicedSales + wipSales, precision);
                    break;
                }

                case WipMethod.PercentageOfCompletion:
                {
                    // BC / Rust PercentageOfCompletion formula:
                    // Earned Sales = ContractBillable * min(1, ActualCost / BudgetCost) when BudgetCost > 0, else 0.
                    // Recognized Cost = ActualCost.
                    decimal earned;
                    if (budgetCost == 0m)
                        earned = 0m;
                    else if (actualCost >= budgetCost)
                        earned = contractBillable;
                    else
                        earned = Round(actualCost * contractBillable / budgetCost, precision);

                    recognizedCost = actualCost;
                    recognizedSales = earned;
                    break;
                }

                default:
                    throw new ArgumentException($"不支持的 WIP 确认方法：{method}");
            }
        }

        // Positive wipCostBalance = deferred WIP cost asset; negative = accrued cost liability.
        var wipCostBalance = Round(actualCost - recognizedCost, precision);
        // Positive wipSalesBalance = accrued/unbilled sales asset; negative = deferred/invoiced sales liability.
        var wipSalesBalance = Round(recognizedSales - invoicedSales, precision);
        var wipBalance = Round(wipCostBalance + wipSalesBalance, precision);

        var entry = new ProjectWipEntry
        {
            BookId = bookId,
            ProjectId = project.Id,
            AsOfDate = asOfDate.Date,
            Method = method,
            ActualCost = actualCost,
            ContractBillable = contractBillable,
            InvoicedSales = invoicedSales,
            RecognizedCost = recognizedCost,
            RecognizedSales = recognizedSales,
            WipBalance = wipBalance,
            GlDocNo = null,
            PostedToGl = false,
            CreatedAtUtc = DateTime.UtcNow
        };

        return new WipCalcSnapshot(entry, wipCostBalance, wipSalesBalance);
    }

    static void AppendWipSnapshotLines(
        List<LineReq> lines,
        string wipAssetAcc,
        string wipCostAcc,
        string wipSalesAcc,
        decimal wipCostBalance,
        decimal wipSalesBalance,
        bool reverse,
        string memo,
        string? dept,
        string projectCode)
    {
        // Cost WIP leg: positive = Dr WIP Asset / Cr WIP Cost (deferral); negative = Dr WIP Cost / Cr WIP Asset (accrual)
        if (wipCostBalance > 0m)
        {
            var (dr, cr) = reverse ? (wipCostAcc, wipAssetAcc) : (wipAssetAcc, wipCostAcc);
            AddPair(lines, dr, cr, wipCostBalance, memo, dept, projectCode);
        }
        else if (wipCostBalance < 0m)
        {
            var (dr, cr) = reverse ? (wipAssetAcc, wipCostAcc) : (wipCostAcc, wipAssetAcc);
            AddPair(lines, dr, cr, -wipCostBalance, memo, dept, projectCode);
        }

        // Sales WIP leg: positive = Dr WIP Asset / Cr WIP Sales (unbilled revenue); negative = Dr WIP Sales / Cr WIP Asset (deferred revenue)
        if (wipSalesBalance > 0m)
        {
            var (dr, cr) = reverse ? (wipSalesAcc, wipAssetAcc) : (wipAssetAcc, wipSalesAcc);
            AddPair(lines, dr, cr, wipSalesBalance, memo, dept, projectCode);
        }
        else if (wipSalesBalance < 0m)
        {
            var (dr, cr) = reverse ? (wipAssetAcc, wipSalesAcc) : (wipSalesAcc, wipAssetAcc);
            AddPair(lines, dr, cr, -wipSalesBalance, memo, dept, projectCode);
        }
    }

    static void AddPair(
        List<LineReq> lines,
        string debitAcc,
        string creditAcc,
        decimal amount,
        string memo,
        string? dept,
        string projectCode)
    {
        if (amount <= 0m) return;
        lines.Add(JLine(debitAcc, amount, 0m, memo, dept, projectCode));
        lines.Add(JLine(creditAcc, 0m, amount, memo, dept, projectCode));
    }

    // ---------- G/L Bridge & Account Resolution Helpers ----------

    static LineReq JLine(string accountCode, decimal debit, decimal credit, string memo, string? dept = null, string? project = null) =>
        new(null, 0m, 0m, null, accountCode, debit, credit, memo, Dept: dept, Project: project);

    static GlDoc PostGlVoucher(GlBook gl, DateTime postingDate, List<LineReq> lines, string? dept = null, string? project = null)
    {
        var doc = GlOps.Post(gl, new DocReq("manual", postingDate.Date, null, null, null, lines, Dept: dept, Project: project));
        gl.Save();
        return doc;
    }

    static string ValidatePostingAccount(GlBook gl, string code, string roleLabel)
    {
        var trimmed = code.Trim();
        if (trimmed == "")
            throw new ArgumentException($"缺少{roleLabel} G/L 科目代码");
        var acc = gl.M.Accounts.FirstOrDefault(a => a.Code.Equals(trimmed, StringComparison.OrdinalIgnoreCase))
            ?? throw new ArgumentException($"{roleLabel} G/L 科目不存在：{trimmed}");
        if (gl.InfoOf(acc.Id).Type != AccType.Posting)
            throw new ArgumentException($"{roleLabel} G/L 科目 {acc.Code}（{acc.Name}）不是过账科目");
        return acc.Code;
    }

    static string? TryFindPostingAccount(GlBook gl, string? excludeCode, params string[] candidates)
    {
        foreach (var c in candidates)
        {
            if (string.IsNullOrWhiteSpace(c)) continue;
            var acc = gl.M.Accounts.FirstOrDefault(a => a.Code.Equals(c.Trim(), StringComparison.OrdinalIgnoreCase));
            if (acc != null &&
                gl.InfoOf(acc.Id).Type == AccType.Posting &&
                (excludeCode == null || !acc.Code.Equals(excludeCode, StringComparison.OrdinalIgnoreCase)))
                return acc.Code;
        }
        return null;
    }

    static string? TryFindFirstPostingByPrefix(GlBook gl, char prefix, string? excludeCode = null)
    {
        var acc = gl.M.Accounts
            .OrderBy(a => a.Code, StringComparer.Ordinal)
            .FirstOrDefault(a =>
                a.Code.StartsWith(prefix) &&
                gl.InfoOf(a.Id).Type == AccType.Posting &&
                (excludeCode == null || !a.Code.Equals(excludeCode, StringComparison.OrdinalIgnoreCase)));
        return acc?.Code;
    }

    static string ResolveWipAssetAccount(GlBook gl, string? requested)
    {
        if (!string.IsNullOrWhiteSpace(requested))
            return ValidatePostingAccount(gl, requested, "在建工程 WIP 资产");
        return TryFindPostingAccount(gl, null, "1406", "1405", "1401", "1122")
            ?? TryFindFirstPostingByPrefix(gl, '1')
            ?? throw new ArgumentException("找不到可用的 WIP 资产过账科目，请在项目卡片或请求中指定 WipAssetAccountCode");
    }

    static string ResolveCostAccount(GlBook gl, string? requested)
    {
        if (!string.IsNullOrWhiteSpace(requested))
            return ValidatePostingAccount(gl, requested, "项目成本");
        return TryFindPostingAccount(gl, null, "640101", "640103", "6602", "6601")
            ?? TryFindFirstPostingByPrefix(gl, '6')
            ?? throw new ArgumentException("找不到可用的项目成本过账科目，请显式指定 CostAccountCode");
    }

    static string ResolveSalesAccount(GlBook gl, string? requested)
    {
        if (!string.IsNullOrWhiteSpace(requested))
            return ValidatePostingAccount(gl, requested, "项目收入");
        return TryFindPostingAccount(gl, null, "600101", "600103", "600102", "6301")
            ?? TryFindFirstPostingByPrefix(gl, '6')
            ?? throw new ArgumentException("找不到可用的项目收入过账科目，请显式指定 RevenueAccountCode");
    }

    static string ResolveReceivableAccount(GlBook gl, string? requested, string customerCode)
    {
        if (!string.IsNullOrWhiteSpace(requested))
            return ValidatePostingAccount(gl, requested, "项目应收");

        if (!string.IsNullOrWhiteSpace(customerCode))
        {
            var contact = gl.M.Contacts.FirstOrDefault(c =>
                c.Code.Equals(customerCode, StringComparison.OrdinalIgnoreCase) ||
                c.Name.Equals(customerCode, StringComparison.OrdinalIgnoreCase));
            if (contact?.CustomerGroup != null)
            {
                var grp = gl.M.CustomerGroups.FirstOrDefault(g => g.Code == contact.CustomerGroup);
                if (grp != null && grp.AccountId > 0)
                {
                    var code = gl.M.Code(grp.AccountId);
                    if (!string.IsNullOrWhiteSpace(code))
                        return ValidatePostingAccount(gl, code, "客户应收");
                }
            }
        }

        return TryFindPostingAccount(gl, null, "1122", "100201", "1001")
            ?? TryFindFirstPostingByPrefix(gl, '1')
            ?? throw new ArgumentException("找不到可用的应收过账科目，请显式指定 ReceivableAccountCode");
    }

    static string ResolveOffsetAccount(GlBook gl, string? requested, string roleLabel, string excludeCode, params string[] fallbacks)
    {
        if (!string.IsNullOrWhiteSpace(requested))
        {
            var acc = ValidatePostingAccount(gl, requested, roleLabel);
            if (acc.Equals(excludeCode, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException($"{roleLabel} ({acc}) 不能与借方科目相同");
            return acc;
        }

        return TryFindPostingAccount(gl, excludeCode, fallbacks)
            ?? TryFindFirstPostingByPrefix(gl, '2', excludeCode)
            ?? TryFindFirstPostingByPrefix(gl, '1', excludeCode)
            ?? throw new ArgumentException($"找不到可用的{roleLabel}，请显式指定 OffsetAccountCode");
    }

    // ---------- Validation, Task Hierarchy & Helper Methods ----------

    void EnsureBookExists(int bookId) => _ = books.GetLiveBook(bookId);

    static int GetAmountDecimals(GlBook gl)
    {
        lock (gl)
        {
            return Math.Clamp(gl.M.Company.AmountDecimals, 0, 4);
        }
    }

    static (decimal DirectCost, decimal IndirectPct, decimal UnitCost) ComputeResourceCosts(
        decimal? directCost,
        decimal indirectPct,
        decimal? unitCost)
    {
        if (indirectPct < 0m)
            throw new ArgumentException("间接成本百分比不能为负数");
        if (directCost is decimal dc && dc < 0m)
            throw new ArgumentException("直接单位成本不能为负数");
        if (unitCost is decimal uc && uc < 0m)
            throw new ArgumentException("单位成本不能为负数");

        var factor = 1m + indirectPct / 100m;
        if (directCost.HasValue && !unitCost.HasValue)
        {
            var calcUc = Math.Round(directCost.Value * factor, 5, MidpointRounding.AwayFromZero);
            return (directCost.Value, indirectPct, calcUc);
        }
        if (unitCost.HasValue && !directCost.HasValue)
        {
            var calcDc = indirectPct == 0m
                ? unitCost.Value
                : Math.Round(unitCost.Value / factor, 5, MidpointRounding.AwayFromZero);
            return (calcDc, indirectPct, unitCost.Value);
        }
        return (directCost ?? 0m, indirectPct, unitCost ?? 0m);
    }

    static string ApplyUpsertTask(List<ProjectTask> tasks, UpsertProjectTaskReq req)
    {
        var taskCode = NormalizeCode(req.TaskCode, "任务编号");
        var parentCode = string.IsNullOrWhiteSpace(req.ParentTaskCode)
            ? null
            : NormalizeCode(req.ParentTaskCode, "上级任务编号");

        if (req.BudgetCost < 0m) throw new ArgumentException("任务预算成本不能为负数");
        if (req.BudgetBillable < 0m) throw new ArgumentException("任务预算计费金额不能为负数");
        if (parentCode != null && parentCode.Equals(taskCode, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException($"任务 {taskCode} 的上级任务不能是其自身");

        if (parentCode != null && !tasks.Any(t => t.TaskCode.Equals(parentCode, StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException($"找不到上级任务：{parentCode}");

        // Check for circular parent references
        var cursor = parentCode;
        var guard = 0;
        while (cursor != null && guard++ < 64)
        {
            var p = tasks.FirstOrDefault(t => t.TaskCode.Equals(cursor, StringComparison.OrdinalIgnoreCase));
            if (p == null) break;
            if (p.ParentTaskCode != null && p.ParentTaskCode.Equals(taskCode, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException($"任务层级存在循环引用：{taskCode} -> {parentCode}");
            cursor = p.ParentTaskCode;
        }

        var status = string.IsNullOrWhiteSpace(req.Status) ? "Open" : req.Status.Trim();
        var name = string.IsNullOrWhiteSpace(req.Name) ? taskCode : req.Name.Trim();

        var existing = tasks.FirstOrDefault(t => t.TaskCode.Equals(taskCode, StringComparison.OrdinalIgnoreCase));
        if (existing != null)
        {
            existing.ParentTaskCode = parentCode;
            existing.Name = name;
            existing.BudgetCost = req.BudgetCost;
            existing.BudgetBillable = req.BudgetBillable;
            existing.Status = status;
        }
        else
        {
            tasks.Add(new ProjectTask
            {
                TaskCode = taskCode,
                ParentTaskCode = parentCode,
                Name = name,
                BudgetCost = req.BudgetCost,
                BudgetBillable = req.BudgetBillable,
                Status = status
            });
        }

        tasks.Sort((a, b) => string.Compare(a.TaskCode, b.TaskCode, StringComparison.Ordinal));
        return taskCode;
    }

    static string ResolveTaskCode(ProjectMaster project, string? requestedTaskCode)
    {
        if (string.IsNullOrWhiteSpace(requestedTaskCode))
        {
            if (project.Tasks.Count == 0) return "";
            if (project.Tasks.Count == 1) return project.Tasks[0].TaskCode;
            throw new ArgumentException($"项目 {project.Code} 包含多个 WBS 任务，请指定 TaskCode");
        }

        var norm = NormalizeCode(requestedTaskCode, "任务编号");
        var task = project.Tasks.FirstOrDefault(t => t.TaskCode.Equals(norm, StringComparison.OrdinalIgnoreCase))
            ?? throw new NotFoundDomainException($"项目 {project.Code} 中不存在 WBS 任务：{norm}");
        if (task.Status.Equals("Closed", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException($"项目任务 {norm} 已关闭，无法继续过账");
        return task.TaskCode;
    }

    static decimal ComputeAvailableCapacityHours(
        DateTime? from,
        DateTime? to,
        IReadOnlyList<ResourceLedgerEntry> entries)
    {
        DateTime start;
        DateTime end;
        if (from.HasValue && to.HasValue)
        {
            start = from.Value.Date;
            end = to.Value.Date;
        }
        else if (entries.Count > 0)
        {
            start = (from ?? entries.Min(e => e.PostingDate)).Date;
            end = (to ?? entries.Max(e => e.PostingDate)).Date;
        }
        else
        {
            return 0m;
        }

        if (start > end) return 0m;

        var workdays = 0;
        for (var d = start; d <= end; d = d.AddDays(1))
        {
            if (d.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday))
                workdays++;
        }
        return workdays * 8m;
    }

    string GenerateNextResourceCode(int bookId)
    {
        var count = store.ListResources(bookId).Count;
        for (var i = count + 1; i < count + 10000; i++)
        {
            var candidate = $"RES-{i:0000}";
            if (!store.ResourceCodeExists(bookId, candidate))
                return candidate;
        }
        return $"RES-{DateTime.UtcNow:yyyyMMddHHmmss}";
    }

    string GenerateNextProjectCode(int bookId)
    {
        var count = store.ListProjects(bookId).Count;
        for (var i = count + 1; i < count + 10000; i++)
        {
            var candidate = $"PRJ-{i:0000}";
            if (!store.ProjectCodeExists(bookId, candidate))
                return candidate;
        }
        return $"PRJ-{DateTime.UtcNow:yyyyMMddHHmmss}";
    }

    static string? FirstNonEmpty(string? a, string? b) =>
        !string.IsNullOrWhiteSpace(a) ? a : !string.IsNullOrWhiteSpace(b) ? b : null;

    static string NormalizeCode(string? raw, string label)
    {
        var code = AccessControlService.NormalizeRequired(raw, label).ToUpperInvariant();
        if (code.Length > 32 || code.Any(c => !(char.IsLetterOrDigit(c) || c == '-' || c == '_' || c == '.')))
            throw new ArgumentException($"{label}仅允许 1-32 位字母、数字、连字符、下划线或点号");
        return code;
    }

    static decimal Round(decimal value, int precision) =>
        Math.Round(value, Math.Clamp(precision, 0, 4), MidpointRounding.AwayFromZero);

    static ResourceType ParseResourceType(string raw) => raw.Trim().ToLowerInvariant() switch
    {
        "person" or "staff" or "human" or "人员" => ResourceType.Person,
        "machine" or "equipment" or "机器" or "设备" => ResourceType.Machine,
        _ => throw new ArgumentException($"不支持的资源类型：{raw}（可选：Person / Machine）")
    };

    static ResourceEntryType ParseResourceEntryType(string raw) => raw.Trim().ToLowerInvariant() switch
    {
        "usage" or "消耗" or "工时" => ResourceEntryType.Usage,
        "sale" or "销售" or "计费" => ResourceEntryType.Sale,
        _ => throw new ArgumentException($"不支持的资源分录类型：{raw}（可选：Usage / Sale）")
    };

    static ProjectStatus ParseProjectStatus(string raw) => raw.Trim().ToLowerInvariant() switch
    {
        "planning" or "计划" or "规划" => ProjectStatus.Planning,
        "quote" or "报价" => ProjectStatus.Quote,
        "open" or "进行中" or "开启" => ProjectStatus.Open,
        "completed" or "已完成" or "完工" => ProjectStatus.Completed,
        _ => throw new ArgumentException($"不支持的项目状态：{raw}（可选：Planning / Quote / Open / Completed）")
    };

    public static WipMethod ParseWipMethod(string raw) => raw.Trim().ToLowerInvariant() switch
    {
        "costvalue" or "cost_value" or "cost-value" or "成本价值法" => WipMethod.CostValue,
        "salesvalue" or "sales_value" or "sales-value" or "销售价值法" => WipMethod.SalesValue,
        "percentageofcompletion" or "percentage_of_completion" or "poc" or "完工百分比法" => WipMethod.PercentageOfCompletion,
        "completedcontract" or "completed_contract" or "completed-contract" or "完工合同法" => WipMethod.CompletedContract,
        _ => throw new ArgumentException($"不支持的 WIP 方法：{raw}（可选：CostValue / SalesValue / PercentageOfCompletion / CompletedContract）")
    };

    static string NormalizeSourceKind(string raw) => raw.Trim().ToLowerInvariant() switch
    {
        "resource" or "资源" => "Resource",
        "item" or "存货" or "商品" or "物料" => "Item",
        "glexpense" or "gl_expense" or "gl-expense" or "gl" or "glaccount" or "gl_account" or "expense" or "费用" => "GlExpense",
        _ => throw new ArgumentException($"不支持的项目消耗来源类型：{raw}（可选：Resource / Item / GlExpense）")
    };

    /// What this service holds that still uses a 模块功能: resources, WIP entries of projects not yet completed.
    public List<string> ModuleFeatureUse(int bookId, ModuleFeature f)
    {
        switch (f)
        {
            case ModuleFeature.Resources:
                return FeatureSwitches.Few(store.ListResources(bookId).Select(r => $"资源 {r.Code}"));
            case ModuleFeature.Wip:
                var open = store.ListProjects(bookId).Where(p => p.Status != ProjectStatus.Completed).ToDictionary(p => p.Id, p => p.Code);
                return FeatureSwitches.Few(store.ListProjectWipEntries(bookId).Where(w => open.ContainsKey(w.ProjectId))
                    .Select(w => open[w.ProjectId]).Distinct().Select(c => $"未完工项目 {c} 有在制分录"));
            default:
                return [];
        }
    }
}
