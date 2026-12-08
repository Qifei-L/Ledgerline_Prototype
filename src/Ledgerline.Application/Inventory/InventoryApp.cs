using Ledgerline.Application.BcConfig;
using Ledgerline.Application.Platform;
using Ledgerline.Application.Trade;
using Ledgerline.Domain.Platform;
using Ledgerline.Prototypes.GeneralLedger;

namespace Ledgerline.Application.Inventory;

/// 存货功能开关的请求：一个开关，或者一个档位（简单 / 标准 / 完整）。
public sealed record InvFeaturesReq(string? Level = null, string? Feature = null, bool? On = null);

/// 存货应用层：界面和 API 都从这里读写存货。每个方法先经过 BookCommandExecutor 授权（写还记审计），
/// 返回的是只读数据，不交出账本里的原对象。
public sealed class InventoryApp(BookCommandExecutor exec, BcConfigService cfg)
{
    static string D(DateTime d) => d.ToString("yyyy-MM-dd");

    // ---------- 商品附加费 ----------

    public IReadOnlyList<ItemChargeView> ItemCharges(Caller c) =>
        exec.Read(c, Permissions.InventoryRead, gl => { gl.M.RequireModule(BookModule.Inventory); return gl.M.ItemCharges.Select(x => Charge(gl, x)).ToList(); });

    public ItemChargeView PutItemCharge(Caller c, string no, ItemChargeReq r) =>
        exec.Write(c, Permissions.InventoryCost, ApprovalRequirement.Exempt("主数据维护"), AuditAction.InventoryItemChargeSaved, gl =>
        {
            gl.M.RequireModule(BookModule.Inventory);
            return Charge(gl, InventoryCostOps.PutCharge(gl.M, no, r));
        }, v => v.No);

    public DeletedView<string> DeleteItemCharge(Caller c, int id) =>
        exec.Write(c, Permissions.InventoryCost, ApprovalRequirement.Exempt("主数据维护"), AuditAction.InventoryItemChargeDeleted, gl =>
        {
            gl.M.RequireModule(BookModule.Inventory);
            return new DeletedView<string>(InventoryCostOps.DeleteCharge(gl, id).No);
        }, v => v.Deleted);

    // ---------- 存货设置、存货功能开关 ----------

    public InventorySettingsView InventorySettings(Caller c) => exec.Read(c, Permissions.InventoryRead, Settings);

    public InventorySettingsView SetInventorySettings(Caller c, InventorySettingsReq r) =>
        exec.Write(c, Permissions.InventoryCost, ApprovalRequirement.Exempt("设置变更"), AuditAction.InventorySettingsChanged, gl =>
        {
            InventoryCostOps.SetInventorySettings(gl.M, r);
            return Settings(gl);
        });

    public InvFeaturesView InvFeatures(Caller c) => exec.Read(c, Permissions.InventoryRead, gl => Features(gl, c.BookId));

    public InvFeaturesView SetInvFeatures(Caller c, InvFeaturesReq r) =>
        exec.Write(c, Permissions.InventoryCost, ApprovalRequirement.Exempt("设置变更"), AuditAction.InventoryFeaturesChanged, gl =>
        {
            var want = FeatureSwitches.Want<InvFeature>(r.Level, r.Feature, r.On, InvFeatureText.On, InvFeatureText.Text, "存货");
            gl.SetInvFeatures(want, f => cfg.InvFeatureUse(c.BookId, f));
            return Features(gl, c.BookId);
        }, v => v.LevelName);

    // ---------- 价值分录、商品应用 ----------

    public IReadOnlyList<ValueEntryView> ValueEntries(Caller c, string? item, int? itemLedgerEntry, string? doc) =>
        exec.Read(c, Permissions.InventoryRead, gl =>
        {
            var id = item == null ? (int?)null : GlOps.FindItem(gl.M, item).Id;
            return gl.Values.Where(v => (id == null || v.ItemId == id) && (itemLedgerEntry == null || v.IleNo == itemLedgerEntry)
                    && (doc == null || v.DocNo == doc || gl.Iles[v.IleNo - 1].DocNo == doc))
                .Select(v => Value(gl, v)).ToList();
        });

    public IReadOnlyList<ItemApplicationView> ItemApplications(Caller c, string? item, int? ileNo) =>
        exec.Read(c, Permissions.InventoryRead, gl =>
        {
            var itemId = item == null ? (int?)null : GlOps.FindItem(gl.M, item).Id;
            return gl.Applications
                .Where(a => (itemId == null || gl.Iles[a.InboundIleNo - 1].ItemId == itemId.Value)
                    && (ileNo == null || a.InboundIleNo == ileNo.Value || a.OutboundIleNo == ileNo.Value))
                .Select(a => new ItemApplicationView(a.No, a.InboundIleNo, gl.Iles[a.InboundIleNo - 1].DocNo,
                    a.OutboundIleNo, gl.Iles[a.OutboundIleNo - 1].DocNo, gl.M.ItemById(gl.Iles[a.InboundIleNo - 1].ItemId)?.Name,
                    a.Qty, a.CostAllocated, a.FillsNegative))
                .ToList();
        });

    // ---------- 存货报表 ----------

    public ReceivedNotInvoicedView ReceivedNotInvoiced(Caller c, DateTime asOf) =>
        exec.Read(c, Permissions.InventoryRead, gl =>
        {
            var rows = gl.ReceivedNotInvoiced(asOf);
            var (_, interim) = gl.InventoryAccounts();
            var accruals = gl.Iles.Where(e => e.FromReceipt).Select(e => e.AccrualAccountId).Where(a => a != 0).Distinct().ToList();
            return new ReceivedNotInvoicedView(D(asOf),
                rows.Select(r => new ReceivedNotInvoicedLine(r.Doc.No, D(r.Ile.Date), gl.M.ContactById(r.Doc.ContactId)?.Name,
                    gl.M.ItemById(r.Ile.ItemId)?.Name, IleNo.From(r.Ile.No), r.Qty, r.Invoiced, r.Open, r.ExpectedOpen)).ToList(),
                rows.Sum(r => r.ExpectedOpen),
                interim.Sum(a => gl.BalanceAt(a, asOf)),
                accruals.Sum(a => gl.BalanceAt(a, asOf)));
        });

    public InventoryValuationView InventoryValuation(Caller c, DateTime asOf) =>
        exec.Read(c, Permissions.InventoryRead, gl =>
        {
            var rows = gl.InventoryValuation(asOf);
            var (inv, interim) = gl.InventoryAccounts();
            decimal glInv = inv.Sum(a => gl.BalanceAt(a, asOf)), glInterim = interim.Sum(a => gl.BalanceAt(a, asOf));
            var expectedPosted = gl.ExpectedPostedToGl(asOf);
            return new InventoryValuationView(D(asOf),
                rows.Select(r => new InventoryValuationLine(r.Item.Name, r.Item.No, r.Qty, r.InvoicedQty, r.Expected, r.Actual, r.Total)).ToList(),
                rows.Sum(r => r.Expected), rows.Sum(r => r.Actual), rows.Sum(r => r.Total), expectedPosted,
                inv.Concat(interim).Select(a => new AccountBalanceView(gl.M.AccLabel(a), gl.BalanceAt(a, asOf))).ToList(),
                glInv, glInterim, glInv + glInterim,
                rows.Sum(r => r.Actual) + expectedPosted - glInv - glInterim);
        });

    public IReadOnlyList<LandedCostLine> LandedCosts(Caller c, string? doc) =>
        exec.Read(c, Permissions.InventoryRead, gl => gl.LandedCosts(doc).Select(r => new LandedCostLine(
            r.Doc.No, D(r.Ile.Date), IleNo.From(r.Ile.No), gl.M.ItemById(r.Ile.ItemId)?.Name, r.Ile.Qty,
            r.Goods, r.ExpectedPart, new Dictionary<string, decimal>(r.Charges), r.Total,
            r.Ile.Qty == 0 ? 0 : Math.Round(r.Total / r.Ile.Qty, 4, MidpointRounding.AwayFromZero), r.Adjust)).ToList());

    public ShippedNotInvoicedView ShippedNotInvoiced(Caller c, DateTime? asOf) =>
        exec.Read(c, Permissions.InventoryRead, gl =>
        {
            var rows = gl.ShippedNotInvoiced(asOf ?? DateTime.MaxValue);
            return new ShippedNotInvoicedView(asOf?.ToString("yyyy-MM-dd"),
                rows.Select(r => new ShippedNotInvoicedLine(r.Doc.No, D(r.Ile.Date), gl.M.ContactById(r.Doc.ContactId)?.Name,
                    gl.M.ItemById(r.Ile.ItemId)?.Name, IleNo.From(r.Ile.No), r.QtyShipped, r.QtyInvoiced, r.Open, r.ExpectedCogsOpen)).ToList(),
                rows.Sum(r => r.ExpectedCogsOpen));
        });

    public InventoryReconciliationView InventoryReconciliation(Caller c, DateTime? asOf) =>
        exec.Read(c, Permissions.InventoryRead, gl =>
        {
            var rows = gl.InventoryGlReconciliation(asOf ?? DateTime.MaxValue);
            return new InventoryReconciliationView(asOf?.ToString("yyyy-MM-dd"), rows.All(r => r.Difference == 0m), rows.Sum(r => r.Difference),
                rows.Select(r => new InventoryReconciliationLine(r.AccountCode, r.AccountName, r.Bucket, r.SubledgerValue, r.GlBalance, r.Difference)).ToList());
        });

    // ---------- 重估 ----------

    public InventoryRevalPreview PreviewRevaluation(Caller c, InventoryRevalReq r) =>
        exec.Read(c, Permissions.InventoryCost, gl => { gl.M.RequireModule(BookModule.Inventory); return gl.PreviewRevaluation(r); });

    public InventoryRevalResult PostRevaluation(Caller c, InventoryRevalReq r) =>
        exec.Write(c, Permissions.InventoryCost, ApprovalRequirement.Exempt("成本调整"), AuditAction.InventoryRevaluationPosted, gl =>
        {
            gl.M.RequireModule(BookModule.Inventory);
            return gl.PostRevaluation(r);
        }, v => v.DocNo);

    // ---------- 实物盘点 ----------

    public IReadOnlyList<PhysCountView> PhysCounts(Caller c) =>
        exec.Read(c, Permissions.InventoryRead, gl => { gl.M.RequireModule(BookModule.Inventory); return gl.M.PhysCounts.Select(x => Count(gl, x)).ToList(); });

    public PhysCountView PhysCount(Caller c, string no) =>
        exec.Read(c, Permissions.InventoryRead, gl =>
        {
            gl.M.RequireModule(BookModule.Inventory);
            return Count(gl, gl.M.PhysCounts.FirstOrDefault(x => x.No == no) ?? throw new ArgumentException($"找不到盘点单：{no}"));
        });

    public PhysCountView NewPhysCount(Caller c, PhysCountReq r) =>
        exec.Write(c, Permissions.InventoryWrite, ApprovalRequirement.Exempt("库存盘点"), AuditAction.InventoryPhysCountCreated, gl =>
        {
            gl.M.RequireModule(BookModule.Inventory);
            return Count(gl, WarehouseOps.NewCount(gl, r));
        }, v => v.No);

    public PhysCountView SetPhysCountLines(Caller c, string no, List<PhysCountLineReq> r) =>
        exec.Write(c, Permissions.InventoryWrite, ApprovalRequirement.Exempt("库存盘点"), AuditAction.InventoryPhysCountCounted, gl =>
        {
            gl.M.RequireModule(BookModule.Inventory);
            return Count(gl, WarehouseOps.SetCounted(gl, no, r));
        }, v => v.No);

    public DeletedView<string> DeletePhysCount(Caller c, string no) =>
        exec.Write(c, Permissions.InventoryWrite, ApprovalRequirement.Exempt("库存盘点"), AuditAction.InventoryPhysCountDeleted, gl =>
        {
            gl.M.RequireModule(BookModule.Inventory);
            return new DeletedView<string>(WarehouseOps.DeleteCount(gl.M, no).No);
        }, v => v.Deleted);

    public PhysCountView PostPhysCount(Caller c, string no) =>
        exec.Write(c, Permissions.InventoryWrite, ApprovalRequirement.Exempt("库存盘点"), AuditAction.InventoryPhysCountPosted, gl =>
        {
            gl.M.RequireModule(BookModule.Inventory);
            return Count(gl, WarehouseOps.PostCount(gl, no));
        }, v => v.No);

    // ---------- 库存收货单、库存发货单 ----------

    public IReadOnlyList<InvDocView> InvDocs(Caller c, string? kind) =>
        exec.Read(c, Permissions.InventoryRead, gl =>
        {
            gl.M.RequireModule(BookModule.Inventory);
            var k = kind == null ? (InvDocKind?)null : InvDocOps.ParseKind(kind);
            return gl.M.InvDocs.Where(d => k == null || d.Kind == k).Select(d => InvDoc(gl, d)).ToList();
        });

    public InvDocView InvDoc(Caller c, string no) =>
        exec.Read(c, Permissions.InventoryRead, gl =>
        {
            gl.M.RequireModule(BookModule.Inventory);
            return InvDoc(gl, gl.M.InvDocs.FirstOrDefault(x => x.No == no) ?? throw new ArgumentException($"找不到单据：{no}"));
        });

    /// no = null 新建；否则改这张未过账的单据。
    public InvDocView SaveInvDoc(Caller c, string? no, InvDocReq r) =>
        exec.Write(c, Permissions.InventoryWrite, ApprovalRequirement.Exempt("库存收发"), AuditAction.InventoryInvDocSaved,
            gl => InvDoc(gl, InvDocOps.SaveDoc(gl.M, no, r)), v => v.No);

    public DeletedView<string> DeleteInvDoc(Caller c, string no) =>
        exec.Write(c, Permissions.InventoryWrite, ApprovalRequirement.Exempt("库存收发"), AuditAction.InventoryInvDocDeleted,
            gl => new DeletedView<string>(InvDocOps.DeleteDoc(gl.M, no).No), v => v.Deleted);

    public InvDocView PostInvDoc(Caller c, string no) =>
        exec.Write(c, Permissions.InventoryWrite, ApprovalRequirement.Exempt("库存收发"), AuditAction.InventoryInvDocPosted,
            gl => InvDoc(gl, InvDocOps.PostDoc(gl, no)), v => v.No);

    // ---------- 调拨单 ----------

    public IReadOnlyList<TransferView> Transfers(Caller c) =>
        exec.Read(c, Permissions.InventoryRead, gl => { gl.M.RequireModule(BookModule.Inventory); return gl.M.Transfers.Select(t => Transfer(gl, t)).ToList(); });

    public TransferView Transfer(Caller c, string no) =>
        exec.Read(c, Permissions.InventoryRead, gl =>
        {
            gl.M.RequireModule(BookModule.Inventory);
            return Transfer(gl, gl.M.Transfers.FirstOrDefault(x => x.No == no) ?? throw new ArgumentException($"找不到调拨单：{no}"));
        });

    /// no = null 新建；否则改这张未过账的调拨单。
    public TransferView SaveTransfer(Caller c, string? no, TransferReq r) =>
        exec.Write(c, Permissions.InventoryWrite, ApprovalRequirement.Exempt("库存调拨"), AuditAction.InventoryTransferSaved,
            gl => Transfer(gl, InvDocOps.SaveTransfer(gl.M, no, r)), v => v.No);

    public DeletedView<string> DeleteTransfer(Caller c, string no) =>
        exec.Write(c, Permissions.InventoryWrite, ApprovalRequirement.Exempt("库存调拨"), AuditAction.InventoryTransferDeleted,
            gl => new DeletedView<string>(InvDocOps.DeleteTransfer(gl.M, no).No), v => v.Deleted);

    /// 一步调拨：直接从调出仓库到调入仓库。
    public TransferView PostTransfer(Caller c, string no) =>
        exec.Write(c, Permissions.InventoryWrite, ApprovalRequirement.Exempt("库存调拨"), AuditAction.InventoryTransferPosted,
            gl => Transfer(gl, InvDocOps.PostTransfer(gl, no)), v => v.No);

    /// 两步调拨第一步：调出仓库 → 在途仓库。
    public TransferView ShipTransfer(Caller c, string no) =>
        exec.Write(c, Permissions.InventoryWrite, ApprovalRequirement.Exempt("库存调拨"), AuditAction.InventoryTransferShipped,
            gl => Transfer(gl, InvDocOps.ShipTransfer(gl, no)), v => v.No);

    /// 两步调拨第二步：在途仓库 → 调入仓库。
    public TransferView ReceiveTransfer(Caller c, string no, DateTime date) =>
        exec.Write(c, Permissions.InventoryWrite, ApprovalRequirement.Exempt("库存调拨"), AuditAction.InventoryTransferReceived,
            gl => Transfer(gl, InvDocOps.ReceiveTransfer(gl, no, date)), v => v.No);

    // ---------- 组装 ----------

    public IReadOnlyList<BomView> Boms(Caller c) =>
        exec.Read(c, Permissions.InventoryRead, gl => { gl.M.RequireModule(BookModule.Manufacturing); return gl.M.Boms.Select(b => Bom(gl, b)).ToList(); });

    public BomView PutBom(Caller c, BomReq r) =>
        exec.Write(c, Permissions.InventoryWrite, ApprovalRequirement.Exempt("主数据维护"), AuditAction.InventoryBomSaved, gl =>
        {
            gl.M.RequireModule(BookModule.Manufacturing);
            return Bom(gl, WarehouseOps.PutBom(gl.M, r));
        }, v => v.Item);

    public DeletedView<int> DeleteBom(Caller c, int id) =>
        exec.Write(c, Permissions.InventoryWrite, ApprovalRequirement.Exempt("主数据维护"), AuditAction.InventoryBomDeleted, gl =>
        {
            gl.M.RequireModule(BookModule.Manufacturing);
            return new DeletedView<int>(WarehouseOps.DeleteBom(gl.M, id).Id);
        }, v => v.Deleted.ToString());

    public IReadOnlyList<AssemblyView> Assemblies(Caller c) =>
        exec.Read(c, Permissions.InventoryRead, gl => { gl.M.RequireModule(BookModule.Manufacturing); return gl.M.Assemblies.Select(a => Assembly(gl, a)).ToList(); });

    public AssemblyView Assemble(Caller c, AssemblyReq r) =>
        exec.Write(c, Permissions.InventoryWrite, ApprovalRequirement.Exempt("库存组装"), AuditAction.InventoryAssemblyPosted, gl =>
        {
            gl.M.RequireModule(BookModule.Manufacturing);
            return Assembly(gl, WarehouseOps.Assemble(gl, r));
        }, v => v.No);

    // ---------- 补货 ----------

    public IReadOnlyList<PlanningView> Plannings(Caller c) =>
        exec.Read(c, Permissions.InventoryRead, gl => gl.M.Plannings.Select(p => Planning(gl, p)).ToList());

    public PlanningView PutPlanning(Caller c, PlanningReq r) =>
        exec.Write(c, Permissions.InventoryWrite, ApprovalRequirement.Exempt("设置变更"), AuditAction.InventoryPlanningSaved,
            gl => Planning(gl, WarehouseOps.PutPlanning(gl.M, r)), v => v.Item);

    public DeletedView<int> DeletePlanning(Caller c, string item) =>
        exec.Write(c, Permissions.InventoryWrite, ApprovalRequirement.Exempt("设置变更"), AuditAction.InventoryPlanningDeleted,
            gl => new DeletedView<int>(WarehouseOps.DeletePlanning(gl.M, item).ItemId), _ => item);

    public IReadOnlyList<PlanningSuggestionView> PlanningSuggestions(Caller c) =>
        exec.Read(c, Permissions.InventoryRead, gl => WarehouseOps.Suggest(gl).Select(s => Suggestion(gl, s)).ToList());

    public IReadOnlyList<OrderView> CarryOutPlanning(Caller c, DateTime date, string? location) =>
        exec.Write(c, Permissions.InventoryWrite, ApprovalRequirement.Exempt("补货计划"), AuditAction.InventoryPlanningCarriedOut,
            gl => WarehouseOps.CarryOut(gl, date, location).Select(o => TradeViews.Order(gl, o)).ToList(),
            v => string.Join(",", v.Select(o => o.No)));

    // ---------- 仓库 ----------

    public LocationView AddLocation(Caller c, LocationReq r) =>
        exec.Write(c, Permissions.SettingsManage, ApprovalRequirement.Exempt("主数据维护"), AuditAction.InventoryLocationCreated,
            gl => Location(GlOps.AddLocation(gl.M, r)), v => v.Code);

    public LocationView SetLocation(Caller c, int id, LocationReq r) =>
        exec.Write(c, Permissions.SettingsManage, ApprovalRequirement.Exempt("主数据维护"), AuditAction.InventoryLocationSaved,
            gl => Location(GlOps.SetLocation(gl.M, id, r)), v => v.Code);

    public LocationCodeView RenameLocationCode(Caller c, int id, RenameCodeReq r) =>
        exec.Write(c, Permissions.SettingsManage, ApprovalRequirement.Exempt("主数据维护"), AuditAction.InventoryLocationCodeRenamed, gl =>
        {
            var l = GlOps.RenameLocationCode(gl.M, id, r.Code);
            return new LocationCodeView(l.Id, l.Code, l.Name);
        }, v => v.Code);

    // ---------- 商品类别、商品模板 ----------

    public IReadOnlyList<CategoryView> Categories(Caller c) =>
        exec.Read(c, Permissions.InventoryRead, gl =>
        {
            var (direct, total) = gl.M.CategoryCounts();
            return gl.M.CategoryTree().Select(x => new CategoryView(x.Cat.Id, x.Cat.Code, x.Cat.Description, x.Cat.ParentId, x.Cat.Parent, x.Depth,
                direct.GetValueOrDefault(x.Cat.Code), total.GetValueOrDefault(x.Cat.Code))).ToList();
        });

    public string AddCategory(Caller c, CategoryReq r) =>
        exec.Write(c, Permissions.SettingsManage, ApprovalRequirement.Exempt("主数据维护"), AuditAction.InventoryCategoryCreated,
            gl => GlOps.AddCategory(gl.M, r).Code, v => v);

    public string SetCategory(Caller c, int id, CategoryReq r) =>
        exec.Write(c, Permissions.SettingsManage, ApprovalRequirement.Exempt("主数据维护"), AuditAction.InventoryCategorySaved,
            gl => GlOps.SetCategory(gl.M, id, r).Code, v => v);

    public DeletedView<string> DeleteCategory(Caller c, int id) =>
        exec.Write(c, Permissions.SettingsManage, ApprovalRequirement.Exempt("主数据维护"), AuditAction.InventoryCategoryDeleted,
            gl => new DeletedView<string>(GlOps.DeleteCategory(gl.M, id).Code), v => v.Deleted);

    public string PutTemplate(Caller c, TemplateReq r) =>
        exec.Write(c, Permissions.SettingsManage, ApprovalRequirement.Exempt("主数据维护"), AuditAction.InventoryTemplateSaved,
            gl => GlOps.PutTemplate(gl.M, r).Code, v => v);

    public DeletedView<string> DeleteTemplate(Caller c, int id) =>
        exec.Write(c, Permissions.SettingsManage, ApprovalRequirement.Exempt("主数据维护"), AuditAction.InventoryTemplateDeleted,
            gl => new DeletedView<string>(GlOps.DeleteTemplate(gl.M, id).Code), v => v.Deleted);

    // ---------- 商品 ----------

    public ItemListView Items(Caller c, ItemFilter filter, string? view, string? sort, bool? desc, int? page, int? pageSize) =>
        exec.Read(c, Permissions.InventoryRead, gl =>
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var f = view != null ? ItemFilter.From(ViewFilters(gl, "items", view)) : filter;
            var rows = f.Apply(gl);
            var values = gl.ItemValues();
            IEnumerable<Item> sorted = sort switch
            {
                null or "no" => rows.OrderBy(i => i.No),
                "name" => rows.OrderBy(i => i.Name, StringComparer.Ordinal),
                "price" => rows.OrderBy(i => i.UnitPrice),
                "inventory" => rows.OrderBy(i => gl.ItemQty(i.Id)),
                "value" => rows.OrderBy(i => values.GetValueOrDefault(i.Id)),
                "category" => rows.OrderBy(i => i.Category),
                _ => throw new ArgumentException($"排序字段看不懂：{sort}（no / name / price / inventory / value / category）")
            };
            if (desc == true) sorted = sorted.Reverse();
            var size = Math.Clamp(pageSize ?? 100, 1, 1000);
            var p = Math.Max(1, page ?? 1);
            return new ItemListView(rows.Count, p, size, f.ToDict(), sw.ElapsedMilliseconds,
                sorted.Skip((p - 1) * size).Take(size).Select(i => new ItemListRow(i.No, i.Name, i.Type, i.Category, i.Unit, i.Costing,
                    i.GenProd, i.InvGroup, Taxes(gl, i.SalesTaxIds), Taxes(gl, i.PurchaseTaxIds),
                    i.UnitPrice, ItemFilter.BlockText(i), i.Tracking, gl.ItemQty(i.Id), values.GetValueOrDefault(i.Id))).ToList());
        });

    public ItemView Item(Caller c, string name) => exec.Read(c, Permissions.InventoryRead, gl => ItemOf(gl, GlOps.FindItem(gl.M, name)));

    public ItemView AddItem(Caller c, ItemReq r) =>
        exec.Write(c, Permissions.InventoryWrite, ApprovalRequirement.Exempt("主数据维护"), AuditAction.InventoryItemCreated, gl =>
        {
            var i = GlOps.AddItem(gl.M, r);
            if (r.Dept != null || r.Project != null) gl.ItemDims[i.Id] = (r.Dept, r.Project);
            return ItemOf(gl, i);
        }, v => v.No);

    public ItemSavedView SetItem(Caller c, string name, ItemReq r) =>
        exec.Write(c, Permissions.InventoryWrite, ApprovalRequirement.Exempt("主数据维护"), AuditAction.InventoryItemSaved, gl =>
        {
            var i = GlOps.FindItem(gl.M, name);
            GlOps.SetItem(gl.M, i, r);
            return new ItemSavedView(ItemOf(gl, i), "只影响以后过账");
        }, v => v.Item.No);

    public ItemView RenameItemCode(Caller c, int id, RenameCodeReq r) =>
        exec.Write(c, Permissions.InventoryWrite, ApprovalRequirement.Exempt("主数据维护"), AuditAction.InventoryItemCodeRenamed,
            gl => ItemOf(gl, GlOps.RenameItemCode(gl.M, id, r.Code)), v => v.No);

    public DeletedView<string> DeleteItem(Caller c, int id) =>
        exec.Write(c, Permissions.InventoryWrite, ApprovalRequirement.Exempt("主数据维护"), AuditAction.InventoryItemDeleted, gl =>
        {
            var i = GlOps.DeleteItem(gl, id);
            return new DeletedView<string>($"{i.No} {i.Name}");
        }, v => v.Deleted);

    /// 批量生成示例商品和进出（演示、压测用）。
    public object BulkItems(Caller c, BulkItemsReq? r) =>
        exec.Write(c, Permissions.InventoryWrite, ApprovalRequirement.Exempt("批量导入"), AuditAction.InventoryItemsBulkGenerated,
            gl => Ledgerline.Prototypes.GeneralLedger.BulkItems.Run(gl, r ?? new BulkItemsReq()), _ => $"{(r ?? new BulkItemsReq()).Count}");

    /// 商品台账：一个商品的数量、价值和每条商品分录（含价值分录）。
    public ItemLedgerView ItemLedger(Caller c, string item) =>
        exec.Read(c, Permissions.InventoryRead, gl =>
        {
            var i = GlOps.FindItem(gl.M, item);
            return new ItemLedgerView(i.Name, gl.ItemQty(i.Id), gl.ItemValue(i.Id),
                gl.ItemValueByAccount(i.Id).Where(kv => kv.Value != 0).ToDictionary(kv => gl.M.AccLabel(kv.Key), kv => kv.Value),
                gl.Iles.Where(e => e.ItemId == i.Id).Select(e =>
                {
                    var vs = gl.Values.Where(v => v.IleNo == e.No).ToList();
                    return new ItemLedgerEntryView(e.No, D(e.Date), e.DocNo, gl.M.LocName(e.LocationId), e.Qty, e.LotNo, e.SerialNo, e.Expiry?.ToString("yyyy-MM-dd"),
                        gl.M.AccLabel(e.InvAccountId), (e.FromReceipt || e.FromShipment) ? vs.Sum(v => v.InvoicedQty) : e.Qty,
                        vs.Sum(v => v.ExpectedAmount), vs.Sum(v => v.ActualAmount), vs.Select(v => Value(gl, v)).ToList());
                }).ToList());
        });

    /// 缺货检查：一个商品在一个仓库的库存，和要卖的数量比。
    public StockCheckView StockCheck(Caller c, string name, decimal? qty, string? location) =>
        exec.Read(c, Permissions.ArRead, gl =>
        {
            var item = GlOps.FindItem(gl.M, name);
            var loc = gl.M.RequireLocationId(location, "缺货检查");
            var onHand = gl.OnHand(item.Id, loc.Value);
            var isShort = item.Type == ItemType.Inventory && onHand < (qty ?? 0m);
            return new StockCheckView(item.Name, gl.M.LocName(loc.Value), onHand, qty ?? 0m, isShort ? (qty ?? 0m) - onHand : 0m,
                isShort && gl.M.SalesSetup.StockoutWarning, isShort && gl.M.InvSetup.PreventNegativeInventory);
        });

    // ---------- 存货过账设置、调整成本 ----------

    public int PutInventorySetup(Caller c, InventorySetupReq r) =>
        exec.Write(c, Permissions.SettingsManage, ApprovalRequirement.Exempt("设置变更"), AuditAction.InventoryPostingSetupSaved, gl =>
        {
            GlOps.PutInventorySetup(gl.M, r);
            return gl.M.InventorySetups.Count;
        });

    public AdjustCostView AdjustCost(Caller c, AdjustCostReq? r) =>
        exec.Write(c, Permissions.InventoryCost, ApprovalRequirement.Exempt("成本调整"), AuditAction.InventoryCostAdjusted, gl =>
        {
            var e0 = gl.Entries.Count;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var n = gl.AdjustCost(r?.Items is { Count: > 0 } its ? its.Select(x => GlOps.FindItem(gl.M, x).Id).ToHashSet() : null);
            return new AdjustCostView(sw.ElapsedMilliseconds, n, gl.Entries.Count - e0, n == 0 ? null : gl.Registers.Last().No);
        }, v => v.Register?.ToString() ?? "");

    // ---------- 抄数据（只在锁里调用） ----------

    static Dictionary<string, string> ViewFilters(GlBook gl, string page, string name) =>
        ItemFilter.Predefined.FirstOrDefault(p => p.Name == name).Filters
        ?? gl.Views.FirstOrDefault(v => v.Page == page && v.Name == name)?.Filters
        ?? throw new ArgumentException($"没有视图：{name}");

    static List<string> Taxes(GlBook gl, IEnumerable<int> ids) =>
        ids.Select(id => gl.M.Tax(id)?.Code).Where(x => x != null).Select(x => x!).ToList();

    static LocationView Location(Location l) => new(l.Id, l.Code, l.Name, l.Name2, l.Address, l.Address2, l.City, l.PostCode, l.County,
        l.Country, l.Contact, l.Phone, l.Fax, l.Email, l.HomePage);

    static ItemView ItemOf(GlBook gl, Item i) => new(i.Id, i.No, i.Name, i.Type, i.Unit, i.CategoryId, i.Category, i.Costing,
        i.GenProd, i.InvGroup, Taxes(gl, i.SalesTaxIds), Taxes(gl, i.PurchaseTaxIds),
        gl.UnitCost(i), gl.LastDirectCost(i), i.StandardCost, i.IndirectCostPercent, gl.CostAdjusted(i),
        i.UnitPrice, gl.ShownProfitPercent(i), i.PriceCalc, gl.EffectivePrice(i),
        i.Blocked, i.SalesBlocked, i.PurchaseBlocked, i.Tracking,
        gl.OnHand(i.Id).Select(x => new TrackingView(x.Lot, x.Serial, gl.M.LocName(x.Location), x.Qty, x.Expiry?.ToString("yyyy-MM-dd"))).ToList(),
        gl.ItemQty(i.Id), gl.ItemValue(i.Id), i.GrossWeight, i.NetWeight, i.UnitVolume, i.Barcode);

    static ItemChargeView Charge(GlBook gl, ItemCharge x) =>
        new(x.Id, x.No, x.Description, x.GenProd, x.TaxIds.Select(id => gl.M.Tax(id)?.Code).OfType<string>().ToList());

    static InventorySettingsView Settings(GlBook gl)
    {
        var s = gl.M.InvSetup;
        return new(s.ExpectedCostPostingToGl, s.DefaultLocationId, s.DefaultLocationId == 0 ? null : gl.M.LocName(s.DefaultLocationId),
            s.AverageCostCalcType, s.LocationMandatory, s.PreventNegativeInventory, s.DefaultCostingMethod, s.VariantMandatoryIfExists,
            s.TransferSteps, s.InTransitLocationId == 0 ? null : gl.M.LocName(s.InTransitLocationId));
    }

    static string? Blank(string s) => s == "" ? null : s;

    static InvDocView InvDoc(GlBook gl, InvDoc d) => new(d.Id, d.No, d.Kind.KindText(), D(d.Date), gl.M.LocName(d.LocationId), Blank(d.GenBus),
        d.ReasonCode, d.Memo, d.Status.StatusText(), Blank(d.PostedDocNo),
        d.Lines.Select(l => new InvDocLineView(l.LineNo, l.ItemId, gl.M.ItemById(l.ItemId)!.Name, l.Qty, l.UnitCost, l.LotNo, l.SerialNo, l.Expiry?.ToString("yyyy-MM-dd"))).ToList());

    static TransferView Transfer(GlBook gl, TransferDoc t) => new(t.Id, t.No, D(t.Date), t.ReceiptDate?.ToString("yyyy-MM-dd"),
        gl.M.LocName(t.FromLocationId), gl.M.LocName(t.ToLocationId), t.InTransitLocationId == 0 ? null : gl.M.LocName(t.InTransitLocationId),
        t.Memo, t.Status.StatusText(), Blank(t.ShipDocNo), Blank(t.ReceiveDocNo),
        t.Lines.Select(l => new TransferLineView(l.LineNo, l.ItemId, gl.M.ItemById(l.ItemId)!.Name, l.Qty, l.LotNo, l.SerialNo)).ToList());

    InvFeaturesView Features(GlBook gl, int bookId) => new(gl.M.CurrentInvLevel.ToString(), gl.M.CurrentInvLevel.Text(),
        Enum.GetValues<InvFeature>().Select(f => new InvFeatureView(f.ToString(), f.Text(), gl.M.InvFeatureOn(f),
            gl.InvFeatureUse(f).Concat(cfg.InvFeatureUse(bookId, f)).ToList())).ToList());

    internal static ValueEntryView Value(GlBook gl, ValueEntry v) => new(v.No, D(v.Date), D(v.ValuationDate), v.DocNo, v.IleNo,
        gl.M.ItemById(v.ItemId)?.Name, v.IleQty, v.InvoicedQty, v.ExpectedAmount, v.ActualAmount, v.ExpectedPostedToGl, v.ExpectedCost,
        v.EntryType.ToString(), v.ChargeNo, v.IsAdjustment, gl.M.AccLabel(v.InvAccountId));

    static PhysCountView Count(GlBook gl, PhysCount x) => new(x.Id, x.No, D(x.Date), gl.M.LocName(x.LocationId),
        x.Status == PhysCountStatus.Open ? "未过账" : "已过账", x.PostedDocNo == "" ? null : x.PostedDocNo,
        x.Lines.Select(l => new PhysCountLineView(l.LineNo, gl.M.ItemById(l.ItemId)!.Name, l.LotNo, l.SerialNo, l.QtyCalculated, l.QtyCounted, l.Difference)).ToList());

    static BomView Bom(GlBook gl, Bom b) => new(b.Id, gl.M.ItemById(b.ParentItemId)!.Name,
        b.Lines.Select(l => new BomLineView(gl.M.ItemById(l.ItemId)!.Name, l.QtyPer)).ToList());

    static AssemblyView Assembly(GlBook gl, AssemblyRecord a) => new(a.Id, a.No, D(a.Date), gl.M.ItemById(a.ItemId)!.Name, a.Qty,
        gl.M.LocName(a.LocationId), a.ConsumptionDocNo, a.OutputDocNo, a.Cost);

    static PlanningView Planning(GlBook gl, ItemPlanning p) => new(gl.M.ItemById(p.ItemId)!.Name,
        p.Policy == ReorderPolicy.FixedReorderQty ? "固定再订货数量" : "最大数量", p.ReorderPoint, p.ReorderQty,
        p.MaxInventory, p.VendorId == 0 ? null : gl.M.ContactById(p.VendorId)?.Name);

    static PlanningSuggestionView Suggestion(GlBook gl, PlanningSuggestion s) => new(gl.M.ItemById(s.ItemId)!.Name,
        s.VendorId == 0 ? null : gl.M.ContactById(s.VendorId)?.Name,
        s.OnHand, s.OnPurchaseOrder, s.OnSalesOrder, s.ProjectedAvailable, s.ReorderPoint, s.SuggestedQty);
}
