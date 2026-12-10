using Ledgerline.Domain.Tables;
using Ledgerline.Application.BcConfig;
using Ledgerline.Application.Governance;
using Ledgerline.Application.Platform;
using Ledgerline.Application.Trade;
using Ledgerline.Domain.Platform;
using Ledgerline.Application.Bulk;
using Ledgerline.Domain.GeneralLedger;
using Ledgerline.Domain.Reporting;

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
        exec.Write(c, Permissions.InventoryCost, ApprovalRequirement.Exempt(L.T("Master data maintenance")), AuditAction.InventoryItemChargeSaved, gl =>
        {
            gl.M.RequireModule(BookModule.Inventory);
            return Charge(gl, InventoryCostOps.PutCharge(gl.M, no, r));
        }, v => v.No);

    public DeletedView<string> DeleteItemCharge(Caller c, int id) =>
        exec.Write(c, Permissions.InventoryCost, ApprovalRequirement.Exempt(L.T("Master data maintenance")), AuditAction.InventoryItemChargeDeleted, gl =>
        {
            gl.M.RequireModule(BookModule.Inventory);
            return new DeletedView<string>(InventoryCostOps.DeleteCharge(gl, id).No);
        }, v => v.Deleted);

    // ---------- 存货设置、存货功能开关 ----------

    public InventorySettingsView InventorySettings(Caller c) => exec.Read(c, Permissions.InventoryRead, Settings);

    /// 存货报表页的页脚：账簿允许过账的起止日期（界面只读，按存货读取权限）。
    public (DateTime From, DateTime To) PostingWindow(Caller c) =>
        exec.Read(c, Permissions.InventoryRead, gl => (gl.AllowFrom, gl.AllowTo));

    /// 系统设置页的存货部分（界面只读，按设置读取权限）：存货设置、全部仓库、全部商品。
    public SettingsInventoryData SettingsInventory(Caller c) =>
        exec.Read(c, Permissions.SettingsRead, gl => new SettingsInventoryData(Settings(gl), gl.M.Locations.ToList(), gl.M.Items.ScanAll().ToList()));

    public InventorySettingsView SetInventorySettings(Caller c, InventorySettingsReq r) =>
        exec.Write(c, Permissions.InventoryCost, ApprovalRequirement.Exempt(L.T("Setup change")), AuditAction.InventorySettingsChanged, gl =>
        {
            InventoryCostOps.SetInventorySettings(gl.M, r);
            return Settings(gl);
        });

    public InvFeaturesView InvFeatures(Caller c) => exec.Read(c, Permissions.InventoryRead, gl => Features(gl, c.BookId));

    public InvFeaturesView SetInvFeatures(Caller c, InvFeaturesReq r) =>
        exec.Write(c, Permissions.InventoryCost, ApprovalRequirement.Exempt(L.T("Setup change")), AuditAction.InventoryFeaturesChanged, gl =>
        {
            var want = FeatureSwitches.Want<InvFeature>(r.Level, r.Feature, r.On, InvFeatureText.On, InvFeatureText.Text, L.T("Inventory"));
            gl.SetInvFeatures(want, f => cfg.InvFeatureUse(c.BookId, f));
            return Features(gl, c.BookId);
        }, v => v.LevelName);

    // ---------- 价值分录、商品应用 ----------

    public IReadOnlyList<ValueEntryView> ValueEntries(Caller c, string? item, int? itemLedgerEntry, string? doc) =>
        exec.Read(c, Permissions.InventoryRead, gl =>
        {
            var id = item == null ? (int?)null : GlOps.FindItem(gl.M, item).Id;
            return gl.Values.ScanAll().Where(v => (id == null || v.ItemId == id) && (itemLedgerEntry == null || v.IleNo == itemLedgerEntry)
                    && (doc == null || v.DocNo == doc || gl.Iles.Get(v.IleNo).DocNo == doc))
                .Select(v => Value(gl, v)).ToList();
        });

    public IReadOnlyList<ItemApplicationView> ItemApplications(Caller c, string? item, int? ileNo) =>
        exec.Read(c, Permissions.InventoryRead, gl =>
        {
            var itemId = item == null ? (int?)null : GlOps.FindItem(gl.M, item).Id;
            return gl.Applications
                .Where(a => (itemId == null || gl.Iles.Get(a.InboundIleNo).ItemId == itemId.Value)
                    && (ileNo == null || a.InboundIleNo == ileNo.Value || a.OutboundIleNo == ileNo.Value))
                .Select(a => new ItemApplicationView(a.No, a.InboundIleNo, gl.Iles.Get(a.InboundIleNo).DocNo,
                    a.OutboundIleNo, gl.Iles.Get(a.OutboundIleNo).DocNo, gl.M.ItemById(gl.Iles.Get(a.InboundIleNo).ItemId)?.Name,
                    a.Qty, a.CostAllocated, a.FillsNegative))
                .ToList();
        });

    // ---------- 存货报表 ----------

    public ReceivedNotInvoicedView ReceivedNotInvoiced(Caller c, DateTime asOf) =>
        exec.Read(c, Permissions.InventoryRead, gl =>
        {
            var rows = gl.ReceivedNotInvoiced(asOf);
            var (_, interim) = gl.InventoryAccounts();
            var accruals = gl.Iles.AccrualAccounts(true);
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

    /// 存货报表页用的总账科目行：系统号、代码 / 名称（找不到科目时为 null）、显示文字、截至日余额。
    static InvAccountRow AccRow(GlBook gl, int a, DateTime asOf) =>
        gl.M.Acc(a) is { } acc ? new InvAccountRow(a, acc.Code, acc.Name, gl.M.AccLabel(a), gl.BalanceAt(a, asOf))
            : new InvAccountRow(a, null, null, gl.M.AccLabel(a), gl.BalanceAt(a, asOf));

    /// 存货估值—成本构成表页（界面只读）：截至估值日按商品（按仓库时按商品 + 仓库）拆直接成本 / 间接成本 / 重估 / 尾差 / 差异，
    /// 价值分录按成本日期或过账日期取数；另给存货科目余额和仓库名称。算法照原页面搬来，没有改。
    public CostSpecData InventoryCostSpec(Caller c, DateTime asOf, bool byValuation, bool byLoc) =>
        exec.Read(c, Permissions.InventoryRead, gl =>
        {
            var invq = gl.InvoicedQtys(asOf);
            var qty = new Dictionary<(int, int), decimal>();
            var invoiced = new Dictionary<(int, int), decimal>();
            var locOf = gl.Iles.ScanAll().ToDictionary(e => e.No, e => (int)e.LocationId);
            (int, int) K(int item, int loc) => (item, byLoc ? loc : 0);
            foreach (var e in gl.Iles.UpTo(asOf))
            {
                var ek = K(e.ItemId, e.LocationId);
                qty[ek] = qty.GetValueOrDefault(ek) + e.Qty;
                invoiced[ek] = invoiced.GetValueOrDefault(ek)
                    + (e.FromReceipt || e.FromShipment || e.FromReturnReceipt || e.FromReturnShipment
                        ? invq.GetValueOrDefault(e.No)
                        : e.Qty);
            }

            var direct = new Dictionary<(int, int), decimal>();
            var indirect = new Dictionary<(int, int), decimal>();
            var inbInd = new Dictionary<(int, int), decimal>();
            var inbCost = new Dictionary<(int, int), decimal>();
            var reval = new Dictionary<(int, int), decimal>();
            var rounding = new Dictionary<(int, int), decimal>();
            var variance = new Dictionary<(int, int), decimal>();
            var touched = new HashSet<(int, int)>(qty.Keys);

            foreach (var v in byValuation ? gl.Values.UpToValuation(asOf) : gl.Values.UpTo(asOf))
            {
                var vk = K(v.ItemId, locOf.GetValueOrDefault(v.IleNo.Value));
                touched.Add(vk);
                switch (v.EntryType)
                {
                    case ValueEntryType.Revaluation:
                        reval[vk] = reval.GetValueOrDefault(vk) + v.ActualAmount;
                        break;
                    case ValueEntryType.Rounding:
                        rounding[vk] = rounding.GetValueOrDefault(vk) + v.ActualAmount;
                        break;
                    case ValueEntryType.Variance:
                        variance[vk] = variance.GetValueOrDefault(vk) + v.ActualAmount;
                        break;
                    case ValueEntryType.IndirectCost:
                        direct[vk] = direct.GetValueOrDefault(vk) + v.ActualAmount;
                        inbInd[vk] = inbInd.GetValueOrDefault(vk) + v.ActualAmount;
                        inbCost[vk] = inbCost.GetValueOrDefault(vk) + v.ActualAmount;
                        break;
                    default:
                        direct[vk] = direct.GetValueOrDefault(vk) + v.ActualAmount;
                        if (!v.IsAdjustment && gl.Iles.Find(v.IleNo.Value) is { Qty: > 0 })
                            inbCost[vk] = inbCost.GetValueOrDefault(vk) + v.ActualAmount;
                        break;
                }
            }
            // Outbound entries take cost out as one amount, so the cumulative 间接成本 entries overstate what is still in stock.
            // The stock on hand carries indirect cost in the share the purchases did (indirect ÷ (direct + indirect) of what came in).
            foreach (var (k, ind) in inbInd)
            {
                var basis = inbCost.GetValueOrDefault(k);
                var share = basis == 0 ? 0 : Money.Round(direct.GetValueOrDefault(k) * ind / basis);
                indirect[k] = share;
                direct[k] = direct.GetValueOrDefault(k) - share;
            }

            var rows = touched
                .Select(k => new CostSpecRow(
                    gl.M.ItemById(k.Item1)!,
                    qty.GetValueOrDefault(k),
                    invoiced.GetValueOrDefault(k),
                    direct.GetValueOrDefault(k),
                    indirect.GetValueOrDefault(k),
                    reval.GetValueOrDefault(k),
                    rounding.GetValueOrDefault(k),
                    variance.GetValueOrDefault(k),
                    k.Item2))
                .Where(r => r.Qty != 0m || r.InventoryTotal != 0m || r.Variance != 0m)
                .OrderBy(r => r.Item.No, StringComparer.Ordinal)
                .ToList();
            var (inv, _) = gl.InventoryAccounts();
            return new CostSpecData(rows, inv.Select(a => AccRow(gl, a, asOf)).ToList(),
                gl.M.Locations.ToDictionary(l => (int)l.Id, l => gl.M.LocName(l.Id)));
        });

    /// 收货未开票明细表页（界面只读）：未开票收货行、暂估存货科目、全部应计科目（按代码排）、收货用到的应计科目系统号、
    /// 是否「预期成本过账到总账」、行里的商品（按系统号）和供应商名称（按联系人系统号）。
    public RniPageData ReceivedNotInvoicedPage(Caller c, DateTime asOf) =>
        exec.Read(c, Permissions.InventoryRead, gl =>
        {
            var rows = gl.ReceivedNotInvoiced(asOf);
            var (_, interim) = gl.InventoryAccounts();
            var accruals = gl.Iles.AccrualAccounts(false)
                .OrderBy(a => gl.M.Acc(a)?.Code, StringComparer.Ordinal)
                .ToList();
            var receiptAccruals = gl.Iles.AccrualAccounts(true);
            var items = new Dictionary<int, Item>();
            foreach (var r in rows)
                if (gl.M.ItemById(r.Ile.ItemId) is { } it) items[it.Id] = it;
            var vendors = rows.Select(r => (int)r.Doc.ContactId).Distinct()
                .ToDictionary(id => id, id => gl.M.ContactById(id)?.Name ?? "");
            return new RniPageData(rows, interim.Select(a => AccRow(gl, a, asOf)).ToList(), accruals.Select(a => AccRow(gl, a, asOf)).ToList(),
                receiptAccruals, gl.M.InvSetup.ExpectedCostPostingToGl, items, vendors);
        });

    /// 存货估值报表页（界面只读）：截至日的估值行（含零库存时补上没有分录的库存商品）、存货科目和暂估科目、已过账到总账的预期成本；
    /// 按仓库时另给按仓库拆开的行（数量看商品分类账的仓库，金额看价值分录所属分类账分录的仓库）。算法照原页面搬来，没有改。
    public InvValPageData InventoryValuationPage(Caller c, DateTime asOf, bool includeZero, bool byLoc) =>
        exec.Read(c, Permissions.InventoryRead, gl =>
        {
            var baseRows = gl.InventoryValuation(asOf);
            List<ValuationRow> rows;
            if (includeZero)
            {
                var byId = baseRows.ToDictionary(r => r.Item.Id);
                rows = gl.M.Items.ScanAll()
                    .Where(i => i.Type == ItemType.Inventory || byId.ContainsKey(i.Id))
                    .Select(i => byId.TryGetValue(i.Id, out var r) ? r : new ValuationRow(i, 0m, 0m, 0m, 0m))
                    .OrderBy(r => r.Item.No, StringComparer.Ordinal)
                    .ToList();
            }
            else
            {
                rows = baseRows;
            }

            List<(string Key, List<ValuationRow> Rows)>? locGroups = null;
            if (byLoc)
            {
                var inv = gl.InvoicedQtys(asOf);
                var itemIds = rows.Select(r => (int)r.Item.Id).ToHashSet();
                var iles = gl.Iles.UpTo(asOf).Where(e => itemIds.Contains(e.ItemId)).ToList();
                var locOf = gl.Iles.ScanAll().ToDictionary(e => e.No, e => (int)e.LocationId);
                var cells = new Dictionary<(int Loc, int Item), (decimal Qty, decimal Inv, decimal Exp, decimal Act)>();
                foreach (var e in iles)
                {
                    var k = ((int)e.LocationId, (int)e.ItemId);
                    var cl = cells.GetValueOrDefault(k);
                    var invQ = e.FromReceipt || e.FromShipment || e.FromReturnReceipt || e.FromReturnShipment ? inv.GetValueOrDefault(e.No) : e.Qty;
                    cells[k] = (cl.Qty + e.Qty, cl.Inv + invQ, cl.Exp, cl.Act);
                }
                foreach (var v in gl.Values.UpTo(asOf).Where(v => v.EntryType != ValueEntryType.Variance && itemIds.Contains(v.ItemId)))
                {
                    var k = (locOf.GetValueOrDefault(v.IleNo.Value), (int)v.ItemId);
                    var cl = cells.GetValueOrDefault(k);
                    cells[k] = (cl.Qty, cl.Inv, cl.Exp + v.ExpectedAmount, cl.Act + v.ActualAmount);
                }
                var byItem = rows.ToDictionary(r => (int)r.Item.Id, r => r.Item);
                locGroups = cells.Where(x => x.Value.Qty != 0 || x.Value.Exp + x.Value.Act != 0)
                    .GroupBy(x => x.Key.Loc)
                    .OrderBy(g => gl.M.LocName(g.Key), StringComparer.Ordinal)
                    .Select(g => (gl.M.LocName(g.Key) is { Length: > 0 } n ? n : L.T("(No warehouse)"),
                        g.OrderBy(x => byItem[x.Key.Item].No, StringComparer.Ordinal)
                         .Select(x => new ValuationRow(byItem[x.Key.Item], x.Value.Qty, x.Value.Inv, x.Value.Exp, x.Value.Act)).ToList()))
                    .ToList();
            }

            var (invAcc, interim) = gl.InventoryAccounts();
            return new InvValPageData(rows, invAcc.Select(a => AccRow(gl, a, asOf)).ToList(), interim.Select(a => AccRow(gl, a, asOf)).ToList(),
                gl.ExpectedPostedToGl(asOf), locGroups);
        });

    /// 商品附加费分配明细表页（界面只读）：期间内已过账的采购附加费价值分录（不含调整）、行里的商品（按系统号）、
    /// 每笔分录的费用单据 / 供应商 / 目标入库分录 / 分摊方法和分摊基数文字（按价值分录号）、附加费描述（按编号）。
    /// 分摊基数文字照原页面算法搬来，没有改。
    public ChargeSpecData ItemChargesSpec(Caller c, DateTime? from, DateTime? to) =>
        exec.Read(c, Permissions.InventoryRead, gl =>
        {
            var rows = gl.Values.Charged(from, to).ToList();
            var items = new Dictionary<int, Item>();
            foreach (var v in rows)
                if (gl.M.ItemById(v.ItemId) is { } it) items[it.Id] = it;
            var details = new Dictionary<int, ChargeSpecDetail>();
            foreach (var v in rows)
            {
                var inv = gl.Doc(v.DocNo);
                var ile = gl.Iles.Get(v.IleNo);
                var line = inv?.Lines.FirstOrDefault(l => l.ChargeNo == v.ChargeNo && l.Assign.Any(a => a.IleNo == v.IleNo));
                details[v.No] = new ChargeSpecDetail(inv?.Id, inv == null ? null : gl.M.ContactById(inv.ContactId)?.Name, ile.DocId, ile.DocNo,
                    line == null ? "" : ChargeMethod(line.AssignMethod), line == null ? "" : ChargeBaseText(gl, line, ile));
            }
            var desc = gl.M.ItemCharges.GroupBy(x => x.No).ToDictionary(g => g.Key, g => g.First().Description ?? "");
            return new ChargeSpecData(rows, items, details, desc);
        });

    static string ChargeMethod(ChargeAssignMethod m) => m switch
    {
        ChargeAssignMethod.Equally => L.T("Average"),
        ChargeAssignMethod.Amount => L.T("Allocate by amount"),
        ChargeAssignMethod.Weight => L.T("Allocate by weight"),
        ChargeAssignMethod.Volume => L.T("Allocate by volume"),
        ChargeAssignMethod.Manual => L.T("Manually"),
        _         => ""
    };

    /// What this entry counted for in the split: its quantity × weight / volume, or its goods amount; with its share of the charge line.
    static string ChargeBaseText(GlBook gl, GlLine line, Ile ile)
    {
        var item = gl.M.ItemById(ile.ItemId)!;
        decimal Weight(Ile e) => line.AssignMethod switch
        {
            ChargeAssignMethod.Amount => e.FixedAmount ?? 0,
            ChargeAssignMethod.Weight => e.Qty * (gl.M.ItemById(e.ItemId)?.GrossWeight ?? 0),
            ChargeAssignMethod.Volume => e.Qty * (gl.M.ItemById(e.ItemId)?.UnitVolume ?? 0),
            _        => 1
        };
        var own = Weight(ile);
        var text = line.AssignMethod switch
        {
            ChargeAssignMethod.Amount => L.T("{0:N2} (goods amount)", own),
            ChargeAssignMethod.Weight => L.T("{0:#,0.###} {1} × gross weight {2:#,0.###} kg = {3:#,0.###} kg", ile.Qty, item.Unit, item.GrossWeight, own),
            ChargeAssignMethod.Volume => L.T("{0:#,0.###} {1} × unit volume {2:#,0.#####} m³ = {3:#,0.###} m³", ile.Qty, item.Unit, item.UnitVolume, own),
            ChargeAssignMethod.Equally => L.T("1 share (of {0})", line.Assign.Count),
            _         => L.T("Allocated quantity {0:0.#####}", line.Assign.First(a => a.IleNo == ile.No).Qty)
        };
        if (line.AssignMethod is ChargeAssignMethod.Manual or ChargeAssignMethod.Equally) return text;
        var total = line.Assign.Sum(a => Weight(gl.Iles.Get(a.IleNo)));
        return total == 0 ? text : L.T("{0}, {1:0.##%}", text, own / total);
    }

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
        exec.Write(c, Permissions.InventoryCost, ApprovalRequirement.Exempt(L.T("Cost adjustment")), AuditAction.InventoryRevaluationPosted, gl =>
        {
            gl.M.RequireModule(BookModule.Inventory);
            return gl.PostRevaluation(r);
        }, v => v.DocNo);

    // ---------- 存货重估草稿（存货重估页：先存草稿，再过账；过账走上面同一个 PostRevaluation） ----------

    public RevalDraftView RevalDraft(Caller c, string no) =>
        exec.Read(c, Permissions.InventoryRead, gl =>
        {
            gl.M.RequireModule(BookModule.Inventory);
            return RevalDraft(gl, gl.M.RevalDrafts.ByNo(no) ?? throw new ArgumentException(L.T("Inventory revaluation not found: {0}", no)));
        });

    /// no = null 新建；否则改这张未过账的存货重估。
    public RevalDraftView SaveRevalDraft(Caller c, string? no, RevalDraftReq r) =>
        exec.Write(c, Permissions.InventoryCost, ApprovalRequirement.Exempt(L.T("Cost adjustment")), AuditAction.InventoryRevaluationDraftSaved,
            gl => RevalDraft(gl, RevalDraftOps.SaveDraft(gl.M, no, r)), v => v.No);

    public DeletedView<string> DeleteRevalDraft(Caller c, string no) =>
        exec.Write(c, Permissions.InventoryCost, ApprovalRequirement.Exempt(L.T("Cost adjustment")), AuditAction.InventoryRevaluationDraftDeleted,
            gl => new DeletedView<string>(RevalDraftOps.DeleteDraft(gl.M, no).No), v => v.Deleted);

    /// 过账存货重估：和直接过账重估同一权限、同一审批口径、同一审计动作；有差额的行各生成一张重估单据，一起成功或一起不过账。
    public RevalDraftView PostRevalDraft(Caller c, string no) =>
        exec.Write(c, Permissions.InventoryCost, ApprovalRequirement.Exempt(L.T("Cost adjustment")), AuditAction.InventoryRevaluationPosted, gl =>
        {
            gl.M.RequireModule(BookModule.Inventory);
            return RevalDraft(gl, RevalDraftOps.PostDraft(gl, no).Draft);
        }, v => string.Join(",", v.PostedDocuments));

    // ---------- 实物盘点 ----------

    public IReadOnlyList<PhysCountView> PhysCounts(Caller c) =>
        exec.Read(c, Permissions.InventoryRead, gl => { gl.M.RequireModule(BookModule.Inventory); return gl.M.PhysCounts.ScanAll().Select(x => Count(gl, x)).ToList(); });

    public PhysCountView PhysCount(Caller c, string no) =>
        exec.Read(c, Permissions.InventoryRead, gl =>
        {
            gl.M.RequireModule(BookModule.Inventory);
            return Count(gl, gl.M.PhysCounts.ByNo(no) ?? throw new ArgumentException(L.T("Count document not found: {0}", no)));
        });

    public PhysCountView NewPhysCount(Caller c, PhysCountReq r) =>
        exec.Write(c, Permissions.InventoryWrite, ApprovalRequirement.Exempt(L.T("Physical inventory")), AuditAction.InventoryPhysCountCreated, gl =>
        {
            gl.M.RequireModule(BookModule.Inventory);
            return Count(gl, gl.Atomic(() => WarehouseOps.NewCount(gl, r)));
        }, v => v.No);

    public PhysCountView SetPhysCountLines(Caller c, string no, List<PhysCountLineReq> r, int? version = null) =>
        exec.Write(c, Permissions.InventoryWrite, ApprovalRequirement.Exempt(L.T("Physical inventory")), AuditAction.InventoryPhysCountCounted, gl =>
        {
            gl.M.RequireModule(BookModule.Inventory);
            return Count(gl, gl.Atomic(() => WarehouseOps.SetCounted(gl, no, r, version)));
        }, v => v.No);

    /// 盘点单表头：原因代码、部门、项目、对方科目（草稿保存，过账时才检查）。
    public PhysCountView SetPhysCountHeader(Caller c, string no, PhysCountHeaderReq r) =>
        exec.Write(c, Permissions.InventoryWrite, ApprovalRequirement.Exempt(L.T("Physical inventory")), AuditAction.InventoryPhysCountCounted, gl =>
        {
            gl.M.RequireModule(BookModule.Inventory);
            return Count(gl, gl.Atomic(() => WarehouseOps.SetCountHeader(gl, no, r)));
        }, v => v.No);

    public DeletedView<string> DeletePhysCount(Caller c, string no) =>
        exec.Write(c, Permissions.InventoryWrite, ApprovalRequirement.Exempt(L.T("Physical inventory")), AuditAction.InventoryPhysCountDeleted, gl =>
        {
            gl.M.RequireModule(BookModule.Inventory);
            return new DeletedView<string>(WarehouseOps.DeleteCount(gl.M, no).No);
        }, v => v.Deleted);

    public PhysCountView PostPhysCount(Caller c, string no) =>
        exec.Write(c, Permissions.InventoryWrite, ApprovalRequirement.Exempt(L.T("Physical inventory")), AuditAction.InventoryPhysCountPosted, gl =>
        {
            gl.M.RequireModule(BookModule.Inventory);
            return Count(gl, WarehouseOps.PostCount(gl, no));
        }, v => v.No);

    /// 盘点单页的「过账」：先存还没保存的实盘数，再过账；一起成功或一起不做。
    public PhysCountView SaveAndPostPhysCount(Caller c, string no, List<PhysCountLineReq> r, int? version = null) =>
        exec.Write(c, Permissions.InventoryWrite, ApprovalRequirement.Exempt(L.T("Physical inventory")), AuditAction.InventoryPhysCountPosted, gl =>
        {
            gl.M.RequireModule(BookModule.Inventory);
            return Count(gl, gl.Atomic(() => { WarehouseOps.SetCounted(gl, no, r, version); return WarehouseOps.PostCount(gl, no); }));
        }, v => v.No);

    // ---------- 库存收货单、库存发货单 ----------

    public IReadOnlyList<InvDocView> InvDocs(Caller c, string? kind) =>
        exec.Read(c, Permissions.InventoryRead, gl =>
        {
            gl.M.RequireModule(BookModule.Inventory);
            var k = kind == null ? (InvDocKind?)null : InvDocOps.ParseKind(kind);
            return gl.M.InvDocs.ScanAll().Where(d => k == null || d.Kind == k).Select(d => InvDoc(gl, d)).ToList();
        });

    public InvDocView InvDoc(Caller c, string no) =>
        exec.Read(c, Permissions.InventoryRead, gl =>
        {
            gl.M.RequireModule(BookModule.Inventory);
            return InvDoc(gl, gl.M.InvDocs.ByNo(no) ?? throw new ArgumentException(L.T("Document not found: {0}", no)));
        });

    /// no = null 新建；否则改这张未过账的单据。
    public InvDocView SaveInvDoc(Caller c, string? no, InvDocReq r) =>
        exec.Write(c, Permissions.InventoryWrite, ApprovalRequirement.Exempt(L.T("Inventory receipts and issues")), AuditAction.InventoryInvDocSaved,
            gl => InvDoc(gl, InvDocOps.SaveDoc(gl.M, no, r)), v => v.No);

    public DeletedView<string> DeleteInvDoc(Caller c, string no) =>
        exec.Write(c, Permissions.InventoryWrite, ApprovalRequirement.Exempt(L.T("Inventory receipts and issues")), AuditAction.InventoryInvDocDeleted,
            gl => new DeletedView<string>(InvDocOps.DeleteDoc(gl.M, no).No), v => v.Deleted);

    public InvDocView PostInvDoc(Caller c, string no) =>
        exec.Write(c, Permissions.InventoryWrite, ApprovalRequirement.Exempt(L.T("Inventory receipts and issues")), AuditAction.InventoryInvDocPosted,
            gl => InvDoc(gl, InvDocOps.PostDoc(gl, no)), v => v.No);

    // ---------- 调拨单 ----------

    public IReadOnlyList<TransferView> Transfers(Caller c) =>
        exec.Read(c, Permissions.InventoryRead, gl => { gl.M.RequireModule(BookModule.Inventory); return gl.M.Transfers.ScanAll().Select(t => Transfer(gl, t)).ToList(); });

    public TransferView Transfer(Caller c, string no) =>
        exec.Read(c, Permissions.InventoryRead, gl =>
        {
            gl.M.RequireModule(BookModule.Inventory);
            return Transfer(gl, gl.M.Transfers.ByNo(no) ?? throw new ArgumentException(L.T("Transfer order not found: {0}", no)));
        });

    /// no = null 新建；否则改这张未过账的调拨单。
    public TransferView SaveTransfer(Caller c, string? no, TransferReq r) =>
        exec.Write(c, Permissions.InventoryWrite, ApprovalRequirement.Exempt(L.T("Inventory transfer")), AuditAction.InventoryTransferSaved,
            gl => Transfer(gl, InvDocOps.SaveTransfer(gl.M, no, r)), v => v.No);

    public DeletedView<string> DeleteTransfer(Caller c, string no) =>
        exec.Write(c, Permissions.InventoryWrite, ApprovalRequirement.Exempt(L.T("Inventory transfer")), AuditAction.InventoryTransferDeleted,
            gl => new DeletedView<string>(InvDocOps.DeleteTransfer(gl.M, no).No), v => v.Deleted);

    /// 一步调拨：直接从调出仓库到调入仓库。
    public TransferView PostTransfer(Caller c, string no) =>
        exec.Write(c, Permissions.InventoryWrite, ApprovalRequirement.Exempt(L.T("Inventory transfer")), AuditAction.InventoryTransferPosted,
            gl => Transfer(gl, InvDocOps.PostTransfer(gl, no)), v => v.No);

    /// 两步调拨第一步：调出仓库 → 在途仓库。
    public TransferView ShipTransfer(Caller c, string no) =>
        exec.Write(c, Permissions.InventoryWrite, ApprovalRequirement.Exempt(L.T("Inventory transfer")), AuditAction.InventoryTransferShipped,
            gl => Transfer(gl, InvDocOps.ShipTransfer(gl, no)), v => v.No);

    /// 两步调拨第二步：在途仓库 → 调入仓库。
    public TransferView ReceiveTransfer(Caller c, string no, DateTime date) =>
        exec.Write(c, Permissions.InventoryWrite, ApprovalRequirement.Exempt(L.T("Inventory transfer")), AuditAction.InventoryTransferReceived,
            gl => Transfer(gl, InvDocOps.ReceiveTransfer(gl, no, date)), v => v.No);

    // ---------- 组装 ----------

    public IReadOnlyList<BomView> Boms(Caller c) =>
        exec.Read(c, Permissions.InventoryRead, gl => { gl.M.RequireModule(BookModule.Manufacturing); return gl.M.Boms.ScanAll().Select(b => Bom(gl, b)).ToList(); });

    public BomView PutBom(Caller c, BomReq r) =>
        exec.Write(c, Permissions.InventoryWrite, ApprovalRequirement.Exempt(L.T("Master data maintenance")), AuditAction.InventoryBomSaved, gl =>
        {
            gl.M.RequireModule(BookModule.Manufacturing);
            return Bom(gl, WarehouseOps.PutBom(gl.M, r));
        }, v => v.Item);

    public DeletedView<int> DeleteBom(Caller c, int id) =>
        exec.Write(c, Permissions.InventoryWrite, ApprovalRequirement.Exempt(L.T("Master data maintenance")), AuditAction.InventoryBomDeleted, gl =>
        {
            gl.M.RequireModule(BookModule.Manufacturing);
            return new DeletedView<int>(WarehouseOps.DeleteBom(gl.M, id).Id);
        }, v => v.Deleted.ToString());

    public IReadOnlyList<AssemblyView> Assemblies(Caller c) =>
        exec.Read(c, Permissions.InventoryRead, gl => { gl.M.RequireModule(BookModule.Manufacturing); return gl.M.Assemblies.ScanAll().Select(a => Assembly(gl, a)).ToList(); });

    public AssemblyView Assemble(Caller c, AssemblyReq r) =>
        exec.Write(c, Permissions.InventoryWrite, ApprovalRequirement.Exempt(L.T("Inventory assembly")), AuditAction.InventoryAssemblyPosted, gl =>
        {
            gl.M.RequireModule(BookModule.Manufacturing);
            return Assembly(gl, gl.Atomic(() => WarehouseOps.Assemble(gl, r)));
        }, v => v.No);

    // ---------- 补货 ----------

    public IReadOnlyList<PlanningView> Plannings(Caller c) =>
        exec.Read(c, Permissions.InventoryRead, gl => gl.M.Plannings.ScanAll().Select(p => Planning(gl, p)).ToList());

    public PlanningView PutPlanning(Caller c, PlanningReq r) =>
        exec.Write(c, Permissions.InventoryWrite, ApprovalRequirement.Exempt(L.T("Setup change")), AuditAction.InventoryPlanningSaved,
            gl => Planning(gl, WarehouseOps.PutPlanning(gl.M, r)), v => v.Item);

    public DeletedView<int> DeletePlanning(Caller c, string item) =>
        exec.Write(c, Permissions.InventoryWrite, ApprovalRequirement.Exempt(L.T("Setup change")), AuditAction.InventoryPlanningDeleted,
            gl => new DeletedView<int>(WarehouseOps.DeletePlanning(gl.M, item).ItemId), _ => item);

    public IReadOnlyList<PlanningSuggestionView> PlanningSuggestions(Caller c) =>
        exec.Read(c, Permissions.InventoryRead, gl => WarehouseOps.Suggest(gl).Select(s => Suggestion(gl, s)).ToList());

    public IReadOnlyList<OrderView> CarryOutPlanning(Caller c, DateTime date, string? location) =>
        exec.Write(c, Permissions.InventoryWrite, ApprovalRequirement.Exempt(L.T("Replenishment plan")), AuditAction.InventoryPlanningCarriedOut,
            gl => WarehouseOps.CarryOut(gl, date, location).Select(o => TradeViews.Order(gl, o)).ToList(),
            v => string.Join(",", v.Select(o => o.No)));

    /// 补货计划页的「生成采购订单」：全部订单一起生成，有一张出错就都不生成；返回订单号。
    public List<string> CarryOutPlanningAll(Caller c, DateTime date, string? location) =>
        exec.Write(c, Permissions.InventoryWrite, ApprovalRequirement.Exempt(L.T("Replenishment plan")), AuditAction.InventoryPlanningCarriedOut,
            gl => gl.Atomic(() => WarehouseOps.CarryOut(gl, date, location)).Select(o => o.No).ToList(), v => string.Join(",", v));

    // ---------- 仓库 ----------

    public LocationView AddLocation(Caller c, LocationReq r) =>
        exec.Write(c, Permissions.SettingsManage, ApprovalRequirement.Exempt(L.T("Master data maintenance")), AuditAction.InventoryLocationCreated,
            gl => Location(GlOps.AddLocation(gl.M, r)), v => v.Code);

    public LocationView SetLocation(Caller c, int id, LocationReq r) =>
        exec.Write(c, Permissions.SettingsManage, ApprovalRequirement.Exempt(L.T("Master data maintenance")), AuditAction.InventoryLocationSaved,
            gl => Location(GlOps.SetLocation(gl.M, id, r)), v => v.Code);

    public LocationCodeView RenameLocationCode(Caller c, int id, RenameCodeReq r) =>
        exec.Write(c, Permissions.SettingsManage, ApprovalRequirement.Exempt(L.T("Master data maintenance")), AuditAction.InventoryLocationCodeRenamed, gl =>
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
        exec.Write(c, Permissions.SettingsManage, ApprovalRequirement.Exempt(L.T("Master data maintenance")), AuditAction.InventoryCategoryCreated,
            gl => GlOps.AddCategory(gl.M, r).Code, v => v);

    public string SetCategory(Caller c, int id, CategoryReq r) =>
        exec.Write(c, Permissions.SettingsManage, ApprovalRequirement.Exempt(L.T("Master data maintenance")), AuditAction.InventoryCategorySaved,
            gl => GlOps.SetCategory(gl.M, id, r).Code, v => v);

    public DeletedView<string> DeleteCategory(Caller c, int id) =>
        exec.Write(c, Permissions.SettingsManage, ApprovalRequirement.Exempt(L.T("Master data maintenance")), AuditAction.InventoryCategoryDeleted,
            gl => new DeletedView<string>(GlOps.DeleteCategory(gl.M, id).Code), v => v.Deleted);

    public string PutTemplate(Caller c, TemplateReq r) =>
        exec.Write(c, Permissions.SettingsManage, ApprovalRequirement.Exempt(L.T("Master data maintenance")), AuditAction.InventoryTemplateSaved,
            gl => GlOps.PutTemplate(gl.M, r).Code, v => v);

    public DeletedView<string> DeleteTemplate(Caller c, int id) =>
        exec.Write(c, Permissions.SettingsManage, ApprovalRequirement.Exempt(L.T("Master data maintenance")), AuditAction.InventoryTemplateDeleted,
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
                _ => throw new ArgumentException(L.T("Unknown sort field: {0} (no / name / price / inventory / value / category)", sort))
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
        exec.Write(c, Permissions.InventoryWrite, ApprovalRequirement.Exempt(L.T("Master data maintenance")), AuditAction.InventoryItemCreated, gl =>
        {
            var i = GlOps.AddItem(gl.M, r);
            if (r.Dept != null || r.Project != null) gl.ItemDims.Set(i.Id, (r.Dept, r.Project));
            return ItemOf(gl, i);
        }, v => v.No);

    public ItemSavedView SetItem(Caller c, string name, ItemReq r) =>
        exec.Write(c, Permissions.InventoryWrite, ApprovalRequirement.Exempt(L.T("Master data maintenance")), AuditAction.InventoryItemSaved, gl =>
        {
            var i = GlOps.FindItem(gl.M, name);
            GlOps.SetItem(gl.M, i, r);
            return new ItemSavedView(ItemOf(gl, i), L.T("Affects later postings only"));
        }, v => v.Item.No);

    /// 新建 / 编辑商品页的「保存」：新建（id 为空）或按系统号改商品，再存或删它的补货参数（planning 为空且 removePlanning 时删掉已有的）；
    /// 一起成功或一起不做。
    public ItemView SaveItemCard(Caller c, int? id, ItemReq r, PlanningReq? planning, bool removePlanning) =>
        exec.Write(c, Permissions.InventoryWrite, ApprovalRequirement.Exempt(L.T("Master data maintenance")),
            id == null ? AuditAction.InventoryItemCreated : AuditAction.InventoryItemSaved, gl => gl.Atomic(() =>
        {
            Item i;
            if (id is { } x)
            {
                i = gl.M.ItemById(x) ?? throw new ArgumentException(L.T("Item #{0} not found", x));
                GlOps.SetItem(gl.M, i, r);
            }
            else
            {
                i = GlOps.AddItem(gl.M, r);
                if (r.Dept != null || r.Project != null) gl.ItemDims.Set(i.Id, (r.Dept, r.Project));
            }
            if (planning != null) WarehouseOps.PutPlanning(gl.M, planning with { Item = i.Name });
            else if (removePlanning && (gl.M.Plannings.OfItem(i.Id) != null)) WarehouseOps.DeletePlanning(gl.M, i.Name);
            return ItemOf(gl, i);
        }), v => v.No);

    /// 商品卡片页（界面只读）：没有这个商品时为 null。给出卡片上要显示的全部数字和名称：成本是否已调整、库存数量 / 价值 / 单位成本、
    /// 按仓库的库存、按科目的库存价值、最近直接成本、利润率、带出的单价、税种文字、价格行、物料清单与用作组件、补货参数、
    /// 今年（year）和全部的统计、在库批号 / 序列号、采购在途、销售待发、最近 5 笔进出、仓库和联系人名称。
    public ItemCardData? ItemCard(Caller c, int id, int year) =>
        exec.Read(c, Permissions.InventoryRead, gl =>
        {
            if (gl.M.ItemById(id) is not { } item) return null;
            var iles = gl.ItemIles(id).ToList();
            var bom = gl.M.Boms.OfParent(id);
            var plan = gl.M.Plannings.OfItem(id);
            var prices = gl.M.PriceLines.OfItem(id).OrderBy(p => p.Side).ThenBy(p => p.ContactId).ThenBy(p => p.MinQty).ToList();
            return new ItemCardData(item, gl.CostAdjusted(item), gl.ItemQty(id), gl.ItemValue(id), gl.UnitCost(item),
                gl.M.Locations.Select(l => (l.Name, iles.Where(e => e.LocationId == l.Id).Sum(e => e.Qty))).ToList(),
                gl.ItemValueByAccount(id).Where(kv => kv.Value != 0).Select(kv => (gl.M.AccLabel(kv.Key), kv.Value)).ToList(),
                gl.LastDirectCost(item), gl.ShownProfitPercent(item), gl.EffectivePrice(item),
                gl.M.TaxLabels(item.SalesTaxIds), gl.M.TaxLabels(item.PurchaseTaxIds),
                prices, prices.Select(p => (int)p.ContactId).Distinct().ToDictionary(x => x, x => gl.M.ContactById(x)?.Name),
                bom == null ? null : string.Join(L.T(" · "), bom.Lines.Select(l => $"{gl.M.ItemById(l.ItemId)?.Name} × {l.QtyPer:0.###}")),
                gl.M.Boms.ScanAll().Where(b => b.Lines.Any(l => l.ItemId == id))
                    .Select(b => L.T("{0} uses {1:0.###} each", gl.M.ItemById(b.ParentItemId)?.Name, b.Lines.First(l => l.ItemId == id).QtyPer)).ToList(),
                plan, plan == null || plan.VendorId == 0 ? null : gl.M.ContactById(plan.VendorId)?.Name,
                gl.Stats(item, new DateTime(year, 1, 1), new DateTime(year, 12, 31)), gl.Stats(item, DateTime.MinValue, DateTime.MaxValue),
                gl.OnHand(id).Select(x => (x.Serial ?? x.Lot, gl.M.LocName(x.Location), x.Qty, x.Expiry)).ToList(),
                OrderOps.Outstanding(gl.M, OrderSide.Purchase, id), OrderOps.Outstanding(gl.M, OrderSide.Sales, id),
                iles.OrderByDescending(e => e.Date).ThenByDescending(e => e.No).Take(5)
                    .Select(e => (e.Date, gl.M.LocName(e.LocationId), (int)e.DocId, e.DocNo, e.Qty)).ToList());
        });

    public ItemView RenameItemCode(Caller c, int id, RenameCodeReq r) =>
        exec.Write(c, Permissions.InventoryWrite, ApprovalRequirement.Exempt(L.T("Master data maintenance")), AuditAction.InventoryItemCodeRenamed,
            gl => ItemOf(gl, GlOps.RenameItemCode(gl.M, id, r.Code)), v => v.No);

    public DeletedView<string> DeleteItem(Caller c, int id) =>
        exec.Write(c, Permissions.InventoryWrite, ApprovalRequirement.Exempt(L.T("Master data maintenance")), AuditAction.InventoryItemDeleted, gl =>
        {
            var i = GlOps.DeleteItem(gl, id);
            return new DeletedView<string>($"{i.No} {i.Name}");
        }, v => v.Deleted);

    /// 批量生成示例商品和进出（演示、压测用）。
    public object BulkItems(Caller c, BulkItemsReq? r) =>
        exec.Write(c, Permissions.InventoryWrite, ApprovalRequirement.Exempt(L.T("Bulk import")), AuditAction.InventoryItemsBulkGenerated,
            gl => Ledgerline.Application.Bulk.BulkItems.Run(gl, r ?? new BulkItemsReq()), _ => $"{(r ?? new BulkItemsReq()).Count}");

    /// 商品台账：一个商品的数量、价值和每条商品分录（含价值分录）。
    public ItemLedgerView ItemLedger(Caller c, string item) =>
        exec.Read(c, Permissions.InventoryRead, gl =>
        {
            var i = GlOps.FindItem(gl.M, item);
            return new ItemLedgerView(i.Name, gl.ItemQty(i.Id), gl.ItemValue(i.Id),
                gl.ItemValueByAccount(i.Id).Where(kv => kv.Value != 0).ToDictionary(kv => gl.M.AccLabel(kv.Key), kv => kv.Value),
                gl.Iles.OfItem(i.Id).Select(e =>
                {
                    var vs = gl.Values.OfIle(e.No).ToList();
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
            var loc = gl.M.RequireLocationId(location, L.T("Out-of-stock check"));
            var onHand = gl.OnHand(item.Id, loc.Value);
            var isShort = item.Type == ItemType.Inventory && onHand < (qty ?? 0m);
            return new StockCheckView(item.Name, gl.M.LocName(loc.Value), onHand, qty ?? 0m, isShort ? (qty ?? 0m) - onHand : 0m,
                isShort && gl.M.SalesSetup.StockoutWarning, isShort && gl.M.InvSetup.PreventNegativeInventory);
        });

    // ---------- 存货过账设置、调整成本 ----------

    public int PutInventorySetup(Caller c, InventorySetupReq r) =>
        exec.Write(c, Permissions.SettingsManage, ApprovalRequirement.Exempt(L.T("Setup change")), AuditAction.InventoryPostingSetupSaved, gl =>
        {
            gl.RequireKind(r.Inventory, AccKind.Inventory, L.T("Inventory account of the inventory posting setup"));
            GlOps.PutInventorySetup(gl.M, r);
            return gl.M.InventorySetups.Count;
        });

    public AdjustCostView AdjustCost(Caller c, AdjustCostReq? r) =>
        exec.Write(c, Permissions.InventoryCost, ApprovalRequirement.Exempt(L.T("Cost adjustment")), AuditAction.InventoryCostAdjusted, gl =>
        {
            var e0 = gl.Entries.Count;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var n = gl.AdjustCost(r?.Items is { Count: > 0 } its ? its.Select(x => GlOps.FindItem(gl.M, x).Id).ToHashSet() : null);
            return new AdjustCostView(sw.ElapsedMilliseconds, n, gl.Entries.Count - e0, n == 0 ? null : gl.Registers.Last()!.No);
        }, v => v.Register?.ToString() ?? "");

    /// 库存调整单页的「过账」：调整单不走审批；整张单一处出错整笔退回。返回单号。
    public string PostAdjustment(Caller c, DocReq r) =>
        exec.Write(c, Permissions.InventoryWrite, ApprovalRequirement.Exempt(L.T("Stock adjustment")), AuditAction.LedgerDocumentPosted,
            gl => gl.Atomic(() => GlOps.Post(gl, r)).No, v => v);

    // ---------- 界面 ----------

    /// 选商品用：全部商品（界面只读）。
    public IReadOnlyList<Item> ItemChoices(Caller c) =>
        exec.Read(c, Permissions.InventoryRead, gl => gl.M.Items.ScanAll().ToList());

    /// 存货过账设置页：设置行（按仓库、存货过账组排，界面只读）、存货过账组、用到的科目名（按科目系统号）。
    public InventorySetupListData InventorySetupList(Caller c) =>
        exec.Read(c, Permissions.SettingsRead, gl =>
        {
            var rows = gl.M.InventorySetups.OrderBy(x => x.Location).ThenBy(x => x.InvGroup).ToList();
            return new InventorySetupListData(rows, gl.M.InvGroups.ToList(),
                rows.SelectMany(x => new[] { (int)x.InventoryAccountId, (int)x.InterimAccountId }).Distinct().ToDictionary(a => a, a => gl.M.AccLabel(a)));
        });

    /// 盘点表打印页：盘点单（界面只读）、行上的商品（按商品系统号）、仓库名；没有时为 null。
    public PhysCountPrintData? PhysCountPrint(Caller c, string no) =>
        exec.Read(c, Permissions.InventoryRead, gl =>
        {
            if (gl.M.PhysCounts.ByNo(no) is not { } count) return null;
            var items = new Dictionary<int, Item>();
            foreach (var l in count.Lines) if (gl.M.ItemById(l.ItemId) is { } it) items[it.Id] = it;
            return new PhysCountPrintData(count, items, gl.M.LocName(count.LocationId));
        });

    /// 仓库页：仓库（界面只读）、每个仓库每个商品不为零的结存数量、国家/地区、名称表、商品单位（按商品系统号）。
    public LocationListData LocationList(Caller c) =>
        exec.Read(c, Permissions.InventoryRead, gl =>
        {
            var stock = gl.Iles.NonZeroStock();
            var items = stock.Select(s => s.Item).Distinct().ToList();   // 页面上只有有结存的商品：名称和单位按这些取
            return new LocationListData(gl.M.Locations.ToList(), stock, gl.M.Countries.ToList(), Ledger.NamesView.Of(gl, items, []),
                gl.M.Items.ByIds(items).ToDictionary(i => (int)i.Id, i => i.Unit));
        });

    /// 商品分类账列表：按筛选取商品分类账分录（新的在前，已作废的按「显示已冲销」隐藏，界面只读）、分析模式的字段，
    /// 每条分录的成本合计 / 预期成本 / 已开票数量（按分录号），入库分录的剩余数量，名称表。
    /// 剩余数量：先进先出 / 指定成本读成本应用记录；平均 / 标准成本按仓库先进先出冲减（与 BC 一样）。
    public IleListData IleList(Caller c, string? doc, int? item, int? location, DateTime? from, DateTime? to) =>
        exec.Read(c, Permissions.InventoryRead, gl =>
        {
            var cancelled = gl.CancelledDocs();
            var queried = gl.Iles.Filter(new IleQuery(doc, item, location, from, to));
            var rows = queried.OrderByDescending(e => e.Date).ThenByDescending(e => e.No).Where(e => gl.ShowReversed || !gl.Hidden(e, cancelled)).ToList();
            // 只算筛出来的这些分录（含被隐藏的已作废分录）要用的：成本 / 预期 / 已开票数量按分录号在数据库里汇总；剩余数量要同商品的全部分录
            // （先进先出 / 指定成本读成本应用记录，平均 / 标准成本按仓库先进先出冲减），所以只取这些商品的分录。
            var (cost, exp, inv) = gl.Values.SumsByIle(queried.Select(e => (int)e.No).Append(0).ToHashSet());   // 0 = 没有商品分类账分录的价值分录（原来的合计里有这一项）
            var byItem = new Dictionary<int, List<Ile>>();
            void LoadItem(int itemId) { if (!byItem.ContainsKey(itemId)) byItem[itemId] = gl.Iles.OfItem(itemId).ToList(); }
            foreach (var itemId in queried.Select(e => (int)e.ItemId).Distinct().ToList()) LoadItem(itemId);
            for (var grew = true; grew;)
            {
                grew = false;
                foreach (var e in byItem.Values.SelectMany(x => x).Where(e => e.ApplyFromIle != 0).ToList())
                    if (gl.Iles.Find(e.ApplyFromIle) is { } src && !byItem.ContainsKey(src.ItemId)) { LoadItem(src.ItemId); grew = true; }
            }
            var scope = byItem.Values.SelectMany(x => x).ToList();
            var rem = scope.OrderBy(e => e.No).Where(e => e.Qty > 0m).ToDictionary(e => (int)e.No, e => e.Qty);
            var applied = new Lazy<Dictionary<int, decimal>>(() => gl.Applications.GroupBy(a => a.InboundIleNo.Value).ToDictionary(g => g.Key, g => g.Sum(a => a.Qty)));
            foreach (var g in scope.OrderBy(e => e.No).GroupBy(e => (e.ItemId, e.LocationId)))
            {
                var it = gl.M.ItemById(g.Key.ItemId);
                if (it != null && it.Costing is CostingMethod.Fifo or CostingMethod.Specific)
                {
                    foreach (var e in g.Where(e => e.Qty > 0)) rem[e.No] = e.Qty - applied.Value.GetValueOrDefault(e.No);
                    continue;
                }
                var open = new List<Ile>();
                foreach (var e in g.OrderBy(e => e.No))
                {
                    if (e.Qty > 0) { open.Add(e); continue; }
                    var need = -e.Qty;
                    if (e.ApplyFromIle != 0 && rem.ContainsKey(e.ApplyFromIle))
                    {
                        var take = Math.Min(need, rem[e.ApplyFromIle]); rem[e.ApplyFromIle] -= take; need -= take;
                    }
                    foreach (var o in open)
                    {
                        if (need <= 0) break;
                        var take = Math.Min(need, rem[o.No]); rem[o.No] -= take; need -= take;
                    }
                }
            }
            return new IleListData(rows, Ledger.AnalysisApp.Materialized(Analysis.For(gl, "ile"), rows), cost, exp, inv, rem,
                Ledger.NamesView.Of(gl));   // 全部商品 / 往来方的名称，但只读 id + 名称两列（不载入对象）；测试台基线的 ile list 步骤转储了整份名称表，所以不能只带页面上出现的
        });

    /// 价值分录列表：按筛选取价值分录（新的在前，已作废的按「显示已冲销」隐藏，界面只读）和分析模式的字段；
    /// ile 有值时带上那条商品分类账分录、它的商品名和全部价值分录。
    public ValueListData ValueList(Caller c, string? doc, int? item, int? ile, string? charge, DateTime? from, DateTime? to) =>
        exec.Read(c, Permissions.InventoryRead, gl =>
        {
            var iles = ile != null ? new HashSet<int> { ile.Value } : doc == null ? null : gl.Iles.OfDocNo(doc).Select(e => (int)e.No).ToHashSet();
            var cancelled = gl.CancelledDocs();
            var rows = gl.Values.Filter(iles, ile == null ? doc : null, item, charge, from, to)
                .OrderByDescending(v => v.Date).ThenByDescending(v => v.No).Where(v => gl.ShowReversed || !gl.Hidden(v, cancelled)).ToList();
            Ile? one = null; string? oneItem = null; List<ValueEntry> oneValues = [];
            if (ile is int n && gl.Iles.Find(n) is { } found)
            {
                one = found;
                oneItem = gl.M.ItemById(one.ItemId)?.Name;
                oneValues = gl.Values.OfIle(n).ToList();
            }
            return new ValueListData(rows, Ledger.AnalysisApp.Materialized(Analysis.For(gl, "values"), rows), one, oneItem, oneValues);
        });

    /// 商品类别页（界面只读）：全部类别、类别树（带层级）、本级和含下级的商品数（按类别代码）、每个类别到根的路径、商品总数、没有类别的商品数。
    public CategoryPageData CategoryPage(Caller c) =>
        exec.Read(c, Permissions.InventoryRead, gl =>
        {
            var (direct, total) = gl.M.CategoryCounts();
            return new CategoryPageData(gl.M.Categories.ToList(), gl.M.CategoryTree(), direct, total,
                gl.M.Categories.ToDictionary(x => x.Code, x => gl.M.CategoryPath(x.Code)),
                gl.M.Items.Count, gl.M.Items.ScanAll().Count(i => i.Category == null));
        });

    /// 商品模板页（界面只读）：模板、类别树、一般产品 / 存货过账组、税种、每个模板的销售 / 采购税种文字（按代码）、默认成本核算方法。
    public TemplatePageData TemplatePage(Caller c) =>
        exec.Read(c, Permissions.InventoryRead, gl => new TemplatePageData(gl.M.Templates.ToList(), gl.M.CategoryTree(),
            gl.M.GenProdGroups.ToList(), gl.M.InvGroups.ToList(), gl.M.Taxes.ToList(),
            gl.M.Templates.ToDictionary(t => t.Code, t => (gl.M.TaxLabels(t.SalesTaxIds), gl.M.TaxLabels(t.PurchaseTaxIds))),
            gl.M.InvSetup.DefaultCostingMethod));

    /// 商品列表页（界面只读）：按筛选的商品、这些商品的分析字段（在读里算好）、每个商品的库存价值 / 数量 / 单位成本 / 税种文字、
    /// 未完成订单的采购在途和销售待发、按（商品, 仓库）的库存、再订货点、仓库、类别树和含下级的商品数、没有类别的商品数、
    /// 过账组和税种代码、保存的视图。
    public ItemListData ItemList(Caller c, ItemFilter f) =>
        exec.Read(c, Permissions.InventoryRead, gl =>
        {
            var rows = f.Apply(gl);
            var onPo = new Dictionary<int, decimal>();
            var onSo = new Dictionary<int, decimal>();
            foreach (var o in gl.M.Orders.Open())
                foreach (var l in o.Lines.Where(l => l.ItemId != 0 && l.OutstandingQty != 0))
                {
                    var d = o.Side == OrderSide.Purchase ? onPo : onSo;
                    d[l.ItemId] = d.GetValueOrDefault(l.ItemId) + l.OutstandingQty;
                }
            return new ItemListData(rows, Ledger.AnalysisApp.Materialized(Analysis.For(gl, "items"), rows),
                new Dictionary<int, decimal>(gl.ItemValues()),
                gl.M.Items.ScanAll().ToDictionary(i => (int)i.Id, i => gl.ItemQty(i.Id)),
                gl.M.Items.ScanAll().ToDictionary(i => (int)i.Id, gl.UnitCost),
                gl.M.Items.ScanAll().ToDictionary(i => (int)i.Id, i => (gl.M.TaxLabels(i.SalesTaxIds), gl.M.TaxLabels(i.PurchaseTaxIds))),
                onPo, onSo,
                gl.Iles.QtyByItemLocation(),
                gl.M.Plannings.ScanAll().GroupBy(p => (int)p.ItemId).ToDictionary(g => g.Key, g => g.First().ReorderPoint),
                gl.M.Locations.Select(l => ((int)l.Id, l.Name)).ToList(),
                gl.M.CategoryTree(), gl.M.CategoryCounts().Total, gl.M.Items.ScanAll().Count(i => i.Category == null),
                gl.M.GenProdGroups.Select(g => g.Code).ToArray(), gl.M.InvGroups.Select(g => g.Code).ToArray(), gl.M.Taxes.Select(t => t.Code).ToArray(),
                gl.Views.Where(v => v.Page == "items").Select(v => (v.Name, new Dictionary<string, string>(v.Filters))).ToList());
        });

    /// 新建 / 编辑商品页（界面只读）：要编辑的商品（id 为空或找不到时为 null）和它的补货参数、补货供应商名、模板、类别树、
    /// 一般产品 / 存货过账组、税种、供应商名称（按名称排）、补货计划开关、默认成本核算方法。
    public ItemEditFormData ItemEditForm(Caller c, int? id) =>
        exec.Read(c, Permissions.InventoryRead, gl =>
        {
            var item = id is { } x ? gl.M.ItemById(x) : null;
            var pl = item == null ? null : gl.M.Plannings.OfItem(item.Id);
            return new ItemEditFormData(item, pl, pl == null || pl.VendorId == 0 ? null : gl.M.ContactById(pl.VendorId)?.Name,
                gl.M.Templates.ToList(), gl.M.CategoryTree(), gl.M.GenProdGroups.ToList(), gl.M.InvGroups.ToList(), gl.M.Taxes.ToList(),
                gl.M.Contacts.Vendors().OrderBy(v => v.Name).Select(v => v.Name).ToList(),
                gl.M.InvFeatureOn(InvFeature.Planning), gl.M.InvSetup.DefaultCostingMethod);
        });

    /// 实物盘点页（界面只读）：盘点单（日期、编号新的在前）、仓库名称、默认仓库、类别树和每个类别到根的路径、商品（按系统号）、
    /// 存货商品当前单位成本、已过账盘点单按（单号, 商品）的调整单据金额、有没有批号 / 序列号行、名称表。
    public PhysCountPageData PhysCountPage(Caller c) =>
        exec.Read(c, Permissions.InventoryRead, gl =>
        {
            var posted = new Dictionary<(string, int), decimal>();
            foreach (var pc in gl.M.PhysCounts.ScanAll().Where(x => x.Status == PhysCountStatus.Posted && x.PostedDocNo != ""))
                foreach (var id in pc.Lines.Select(l => (int)l.ItemId).Distinct())
                    posted[(pc.No, id)] = gl.Values.OfDocNo(pc.PostedDocNo).Where(v => v.ItemId == id).Sum(v => v.Amount);
            return new PhysCountPageData(gl.M.PhysCounts.ScanAll().OrderByDescending(x => x.Date).ThenByDescending(x => x.No).ToList(),
                gl.M.Locations.Select(l => l.Name).ToList(),
                gl.M.LocationById(gl.M.InvSetup.DefaultLocationId)?.Name ?? gl.M.Locations.FirstOrDefault()?.Name,
                gl.M.CategoryTree(), gl.M.Categories.ToDictionary(x => x.Code, x => gl.M.CategoryPath(x.Code)),
                gl.M.Items.ScanAll().ToDictionary(i => (int)i.Id), gl.M.Items.ScanAll().ToDictionary(i => (int)i.Id, gl.UnitCost), posted,
                gl.M.PhysCounts.ScanAll().Any(x => x.Lines.Any(l => l.LotNo != null)), gl.M.PhysCounts.ScanAll().Any(x => x.Lines.Any(l => l.SerialNo != null)),
                Ledger.NamesView.Of(gl));
        });

    /// 库存调整单页（界面只读）：已过账的调整单（日期新的在前）和每张单的仓库、来源和来源链接、增加 / 减少金额、冲销文字；
    /// 新建时用的仓库、原因代码、默认仓库、每个仓库（"" = 全部）每个商品的现有数量、每个商品的当前单位成本。
    public AdjustmentPageData AdjustmentPage(Caller c) =>
        exec.Read(c, Permissions.InventoryRead, gl =>
        {
            var docs = gl.Docs.PostedOfKind(GlKind.Adjustment).OrderByDescending(d => d.Date).ThenByDescending(d => d.Id).ToList();
            var rows = docs.Select(d =>
            {
                var count = gl.M.PhysCounts.ByPostedDocNo(d.No);
                var asm = gl.M.Assemblies.ByDocNo(d.No);
                var inv = gl.M.InvDocs.ByPostedDocNo(d.No);
                var source = count != null ? L.T("Count {0}", count.No) : asm != null ? L.T("Assembly {0}", asm.No)
                    : inv != null ? $"{(inv.Kind == InvDocKind.Receipt ? L.T("Receipt") : L.T("Shipment"))} {inv.No}"
                    : d.AppliesToDocId != 0 ? L.T("Reversal") : L.T("Manual");
                var href = count != null ? $"/items/counts/{count.No}" : asm != null ? "/items/assembly"
                    : inv != null ? $"/items/{(inv.Kind == InvDocKind.Receipt ? "receipts" : "shipments")}/{inv.No}" : null;
                var corr = d.AppliesToDocId != 0 ? L.T("Reversing document") : gl.CorrectedBy(d) is { } by ? L.T("Reversed by {0}", by.No) : "";
                return new AdjustmentListRow(d, gl.M.LocName(d.LocationId), source, href,
                    gl.Values.OfDocNo(d.No).Where(v => v.Amount > 0).Sum(v => v.Amount),
                    gl.Values.OfDocNo(d.No).Where(v => v.Amount < 0).Sum(v => v.Amount), corr);
            }).ToList();
            var stock = new Dictionary<string, IReadOnlyDictionary<int, decimal>>
            {
                [""] = gl.Iles.QtyByItem(),
            };
            foreach (var l in gl.M.Locations)
                stock.TryAdd(l.Name, gl.Iles.QtyByItem(l.Id));
            return new AdjustmentPageData(rows, gl.M.Locations.Select(l => l.Name).ToList(), gl.M.ReasonCodes.ToList(),
                gl.M.LocationById(gl.M.InvSetup.DefaultLocationId)?.Name ?? gl.M.Locations.FirstOrDefault()?.Name, stock,
                gl.M.Items.ScanAll().ToDictionary(i => (int)i.Id, gl.UnitCost));
        });

    /// 库存收货单 / 发货单页（界面只读）：仓库名称、一般业务过账组、原因代码、默认仓库（库存设置的默认仓库，没有时为第一个）、
    /// 商品（按系统号）的「编号 名称」。
    public InvDocPageData InvDocPage(Caller c) =>
        exec.Read(c, Permissions.InventoryRead, gl => new InvDocPageData(gl.M.Locations.Select(l => l.Name).ToList(),
            gl.M.GenBusGroups.ToList(), gl.M.ReasonCodes.ToList(),
            gl.M.LocationById(gl.M.InvSetup.DefaultLocationId)?.Name ?? gl.M.Locations.FirstOrDefault()?.Name,
            gl.M.Items.ScanAll().ToDictionary(i => (int)i.Id, i => $"{i.No} {i.Name}")));

    /// 调拨单页（界面只读）：多仓库功能开没开、调拨步数、在途仓库名称、仓库名称、默认仓库（库存设置的，没有时为空）、
    /// 商品（按系统号）的「编号 名称」。
    public TransferPageData TransferPage(Caller c) =>
        exec.Read(c, Permissions.InventoryRead, gl =>
        {
            var s = gl.M.InvSetup;
            return new TransferPageData(gl.M.InvFeatureOn(InvFeature.MultiLocation), s.TransferSteps,
                s.InTransitLocationId == 0 ? null : gl.M.LocName(s.InTransitLocationId),
                gl.M.Locations.Select(l => l.Name).ToList(),
                gl.M.LocationById(s.DefaultLocationId)?.Name, gl.M.Items.ScanAll().ToDictionary(i => (int)i.Id, i => $"{i.No} {i.Name}"));
        });

    /// 一个商品在某仓库（名称找不到或为空时 = 全部仓库）的现有数量，和它的当前单位成本（找不到商品时为 0）。
    public (decimal OnHand, decimal UnitCost) ItemStock(Caller c, int itemId, string? location) =>
        exec.Read(c, Permissions.InventoryRead, gl =>
        {
            var loc = gl.M.Locations.FirstOrDefault(l => l.Name == location)?.Id;
            var item = gl.M.ItemById(itemId);
            return (gl.Iles.Qty(itemId, loc),
                item == null ? 0m : gl.UnitCost(item));
        });

    /// 一张已过账单据按商品记的价值金额（取正数）。
    public Dictionary<int, decimal> DocValueAmounts(Caller c, string? docNo) =>
        exec.Read(c, Permissions.InventoryRead, gl =>
            gl.Values.OfDocNo(docNo).GroupBy(v => v.ItemId.Value).ToDictionary(g => g.Key, g => Math.Abs(g.Sum(v => v.Amount))));

    /// 物料清单与组装页（界面只读）：物料清单、组装记录（日期新的在前）、仓库、默认仓库（库存设置的默认仓库，没有时为第一个）、
    /// 每个仓库（键为仓库名，"" 为全部）每个商品的现有数量、商品（按系统号）、名称表。
    public AssemblyPageData AssemblyPage(Caller c) =>
        exec.Read(c, Permissions.InventoryRead, gl =>
        {
            var stock = new Dictionary<string, IReadOnlyDictionary<int, decimal>>
            {
                [""] = gl.Iles.QtyByItem(),
            };
            foreach (var l in gl.M.Locations)
                stock.TryAdd(l.Name, gl.Iles.QtyByItem(l.Id));
            return new AssemblyPageData(gl.M.Boms.ScanAll().ToList(), gl.M.Assemblies.ScanAll().OrderByDescending(a => a.Date).ThenByDescending(a => a.No).ToList(),
                gl.M.Locations.Select(l => l.Name).ToList(),
                gl.M.LocationById(gl.M.InvSetup.DefaultLocationId)?.Name ?? gl.M.Locations.FirstOrDefault()?.Name,
                stock, gl.M.Items.ScanAll().ToDictionary(i => (int)i.Id), Ledger.NamesView.Of(gl));
        });

    /// 补货计划页（界面只读）：补货建议、补货参数、供应商名称（按名称）、仓库名称、默认收货仓库（库存设置的默认仓库，没有时为第一个）、
    /// 用到的商品（按系统号）、往来方名称。
    public PlanningPageData PlanningPage(Caller c) =>
        exec.Read(c, Permissions.InventoryRead, gl => new PlanningPageData(WarehouseOps.Suggest(gl), gl.M.Plannings.ScanAll().ToList(),
            gl.M.Contacts.Vendors().OrderBy(x => x.Name).Select(x => x.Name).ToList(),
            gl.M.Locations.Select(l => l.Name).ToList(),
            gl.M.LocationById(gl.M.InvSetup.DefaultLocationId)?.Name ?? gl.M.Locations.FirstOrDefault()?.Name,
            gl.M.Items.ScanAll().ToDictionary(i => (int)i.Id), gl.M.Contacts.ScanAll().ToDictionary(x => (int)x.Id, x => x.Name)));

    /// 调整成本页（界面只读）：待调整的成本差额和已过账的调整（item 有值时只看这个商品），待调整的在前、日期新的在前；
    /// 那个商品的编号和名称、名称表。待调整的「原因」是商品最近一次在这条分录日期以前、但在它的成本定下之后过账的入库成本变化。
    public AdjustListData AdjustList(Caller c, int? item) =>
        exec.Read(c, Permissions.InventoryRead, gl =>
        {
            string PendingReason(Ile e)
            {
                var own = gl.Values.OfIle(e.No).Select(v => v.No).DefaultIfEmpty(0).Max();
                var cause = gl.Values.OfItem(e.ItemId).Where(v => !v.IsAdjustment && v.No > own && v.ValuationDate <= e.Date)
                    .OrderByDescending(v => v.No).FirstOrDefault();
                if (cause == null) return L.T("The inbound cost has changed");
                var what = cause.ChargeNo != null ? L.T("Additional fee {0}", cause.ChargeNo)
                    : cause.EntryType == ValueEntryType.Revaluation ? L.T("Inventory revaluation")
                    : L.T("Inbound cost");
                return L.T("{0} changed {1} ({2:N2})", cause.DocNo, what, cause.Amount);
            }
            var list = new List<AdjustRow>();
            foreach (var p in gl.PendingAdjustments().Where(p => item == null || p.Ile.ItemId == item))
            {
                var reason = PendingReason(p.Ile) + (p.Date != p.Ile.Date ? L.T("; the period of the original date is closed, posted on {0:yyyy-MM-dd} instead", p.Date) : "");
                list.Add(new(L.T("To adjust"), p.Date, p.Ile.DocNo, $"/gl/doc/{p.Ile.DocId}", p.Ile.ItemId, reason, p.Acc, p.Ile.OffsetAccountId, p.Diff, p.Ile.No));
            }
            foreach (var v in gl.Values.Adjustments(item))
            {
                var src = gl.Iles.Find(v.IleNo.Value);
                list.Add(new(L.T("Posted"), v.Date, v.DocNo, src != null ? $"/gl/doc/{src.DocId}" : null, v.ItemId, L.T("Recalculated at the latest inbound cost"), v.InvAccountId, v.OffsetAccountId, v.Amount, v.IleNo.Value));
            }
            var it = item is { } id ? gl.M.ItemById(id) : null;
            return new AdjustListData(list.OrderBy(r => L.Norm(r.Status) == "To adjust" ? 0 : 1).ThenByDescending(r => r.Date).ToList(), it?.No, it?.Name, Ledger.NamesView.Of(gl, list.Select(r => r.ItemId), []));
        });

    /// 新建重估页的选项（界面只读）：仓库、原因代码、科目（按代码）、商品类别、存货商品（按编号）。
    public RevaluationFormData RevaluationForm(Caller c) =>
        exec.Read(c, Permissions.InventoryRead, gl => new RevaluationFormData(gl.M.Locations.ToList(), gl.M.ReasonCodes.ToList(),
            gl.M.Accounts.OrderBy(a => a.Code).ToList(),
            gl.M.Items.ScanAll().Select(i => i.Category).OfType<string>().Where(x => x != "").Distinct().OrderBy(x => x).ToList(),
            gl.M.Items.Inventory().OrderBy(i => i.No, StringComparer.Ordinal).ToList()));

    /// 商品附加费页（界面只读）：附加费、一般产品过账组、税种、每个附加费已分配到商品的金额（按编号）。
    public ItemChargeListData ItemChargeList(Caller c) =>
        exec.Read(c, Permissions.InventoryRead, gl => new ItemChargeListData(gl.M.ItemCharges.ToList(), gl.M.GenProdGroups.ToList(), gl.M.Taxes.ToList(),
            gl.Values.ScanAll().Where(v => v.ChargeNo != null).GroupBy(v => v.ChargeNo!).ToDictionary(g => g.Key, g => g.Sum(v => v.Amount)),
            gl.M.ItemCharges.ToDictionary(x => x.No, x => gl.M.TaxLabels(x.TaxIds))));

    /// 存货重估列表（界面只读，新的在前）：每张存货重估（草稿，未过账或已过账）一行；不是从存货重估过账的重估单据（如经接口直接过账的）
    /// 也各列一行、算已过账。商品、仓库、原因代码、重估金额（已过账的，按过账单据记的价值合计）、差异科目、过账单据。
    public IReadOnlyList<RevalListRow> RevaluationList(Caller c) =>
        exec.Read(c, Permissions.InventoryRead, gl =>
        {
            string ItemText(int id) => gl.M.ItemById(id) is { } i ? $"{i.No} {i.Name}" : "";
            var rows = new List<RevalListRow>();
            var fromDrafts = new HashSet<string>();
            foreach (var d in gl.M.RevalDrafts.ScanAll())
            {
                var ids = d.Lines.Select(l => l.ItemId).Where(id => id != 0).Distinct().ToList();
                var vals = gl.Values.OfDocNos(d.PostedDocNos).ToList();
                fromDrafts.UnionWith(d.PostedDocNos);
                var variance = d.Status == RevalDraftStatus.Posted
                    ? string.Join(L.T(" · "), vals.Select(v => (int)v.OffsetAccountId).Distinct().Select(a => gl.M.AccLabel(a)))
                    : d.VarianceAccount is { } code && gl.M.Accounts.FirstOrDefault(a => a.Code == code) is { } acc ? acc.Label : "";
                rows.Add(new RevalListRow(d.No, d.Id, d.Date, d.Status.StatusText(), d.Status == RevalDraftStatus.Open,
                    d.LocationId == 0 ? "" : gl.M.LocName(d.LocationId), d.ReasonCode ?? "", string.Join(L.T(" · "), ids.Select(ItemText)), ids,
                    d.Lines.Count, d.Status == RevalDraftStatus.Posted ? vals.Sum(v => v.Amount) : null, variance, d.PostedDocNos.ToList()));
            }
            foreach (var doc in gl.Docs.Posted().Where(x => x.Kind == GlKind.Revaluation && !fromDrafts.Contains(x.No)))
            {
                var vals = gl.Values.OfDocNo(doc.No).ToList();
                var ids = vals.Select(v => (int)v.ItemId).Distinct().ToList();
                var locs = string.Join(L.T(" · "), vals.Select(v => gl.Iles.Find(v.IleNo.Value)?.LocationId ?? 0).Distinct()
                    .Select(id => gl.M.LocName(id)).Where(n => n.Length > 0));
                var variance = string.Join(L.T(" · "), vals.Select(v => (int)v.OffsetAccountId).Distinct().Select(a => gl.M.AccLabel(a)));
                rows.Add(new RevalListRow(null, doc.Id, doc.Date, RevalDraftStatus.Posted.StatusText(), false, locs, doc.ReasonCode ?? "",
                    string.Join(L.T(" · "), ids.Select(ItemText)), ids, ids.Count, vals.Sum(v => v.Amount), variance, [doc.No]));
            }
            return (IReadOnlyList<RevalListRow>)rows.OrderByDescending(r => r.Date).ThenByDescending(r => r.Id).ToList();
        });

    /// 收发存汇总表：期间内每个商品的期初、收入、发出、期末（界面只读）。
    public List<MovementRow> InventoryMovement(Caller c, DateTime from, DateTime to) =>
        exec.Read(c, Permissions.InventoryRead, gl => gl.InventoryMovement(from, to));

    /// 商品销售毛利表：期间内每个商品的销售收入、成本、毛利（界面只读）。
    public List<SalesMarginRow> SalesMargin(Caller c, DateTime from, DateTime to) =>
        exec.Read(c, Permissions.InventoryRead, gl => gl.SalesMargin(from, to));

    /// 存货明细账：存货商品（按编号）和选中商品的明细账；没选时为全部存货商品中期间内有结存或有收发的（界面只读）。
    public StockCardsData StockCards(Caller c, DateTime from, DateTime to, IReadOnlyCollection<int> selected) =>
        exec.Read(c, Permissions.InventoryRead, gl =>
        {
            var items = gl.M.Items.Inventory().OrderBy(i => i.No, StringComparer.Ordinal).ToList();
            var picked = selected.Count > 0 ? items.Where(i => selected.Contains(i.Id)).ToList() : items;
            var cards = picked
                .Select(i => (Item: i, Card: gl.StockCard(i.Id, from, to)))
                .Where(x => selected.Count > 0 || x.Card.OpenQty != 0m || x.Card.OpenValue != 0m || x.Card.Lines.Count > 0)
                .ToList();
            return new StockCardsData(items, cards);
        });

    /// 库龄分析表：截至日期（空时为工作日期）和那天的库龄行（界面只读）。
    public InventoryAgingData InventoryAging(Caller c, DateTime? asOf) =>
        exec.Read(c, Permissions.InventoryRead, gl =>
        {
            var date = asOf ?? gl.WorkDate;
            return new InventoryAgingData(date, gl.InventoryAging(date));
        });

    /// 批号/序列号列表：按批号或序列号追踪的商品（按编号，界面只读），在库的批号 / 序列号个数、在库数量、最近到期日。
    public IReadOnlyList<TrackingItemRow> TrackingList(Caller c) =>
        exec.Read(c, Permissions.InventoryRead, gl => gl.M.Items.ScanAll()
            .Where(i => i.Tracking != TrackingCode.None)
            .Select(i =>
            {
                var on = gl.OnHand(i.Id).Where(x => x.Qty > 0).ToList();
                return new TrackingItemRow(i, on.Select(x => x.Serial ?? x.Lot).Distinct().Count(), on.Sum(x => x.Qty), on.Where(x => x.Expiry != null).Min(x => x.Expiry));
            })
            .OrderBy(r => r.Item.No).ToList());

    /// 批号/序列号页：商品（界面只读）、在库的批 / 序列号（带按批和仓库合计的成本）、有批号或序列号的商品分录和每条的成本、仓库名；没有这个商品时为 null。
    public TrackingData? Tracking(Caller c, int itemId) =>
        exec.Read(c, Permissions.InventoryRead, gl =>
        {
            if (gl.M.ItemById(itemId) is not { } item) return null;
            var costByKey = gl.Values.OfItem(itemId).GroupBy(v => (gl.Iles.Get(v.IleNo).SerialNo ?? gl.Iles.Get(v.IleNo).LotNo, gl.Iles.Get(v.IleNo).LocationId.Value)).ToDictionary(g => g.Key, g => g.Sum(v => v.Amount));
            var lots = gl.OnHand(itemId).Select(x => new TrackingLot(x.Serial ?? x.Lot ?? "", x.Location, x.Qty, x.Expiry, costByKey.GetValueOrDefault((x.Serial ?? x.Lot, x.Location)))).ToList();
            var rows = gl.ItemIles(itemId).Where(e => e.LotNo != null || e.SerialNo != null).ToList();
            var cost = gl.Values.OfItem(itemId).GroupBy(v => v.IleNo.Value).ToDictionary(g => g.Key, g => g.Sum(v => v.Amount));
            var locs = lots.Select(l => l.Location).Concat(rows.Select(e => (int)e.LocationId)).Distinct().ToDictionary(l => l, l => gl.M.LocName(l));
            return new TrackingData(item, lots, rows, cost, locs);
        });

    /// 选仓库用：全部仓库（界面只读）。
    public IReadOnlyList<Location> LocationChoices(Caller c) =>
        exec.Read(c, Permissions.InventoryRead, gl => gl.M.Locations.ToList());

    /// 价值分录表上的单据链接：价值分录号 → 打开的单据系统号。
    /// 和商品分类账分录同一张单据的、或调整分录（「调整成本 SI-033」），打开做出那条商品分类账分录的单据；其余按单号找。
    public IReadOnlyDictionary<int, int> ValueDocIds(Caller c, IReadOnlyCollection<ValueEntry> rows) =>
        exec.Read(c, Permissions.InventoryRead, gl =>
        {
            var ids = new Dictionary<int, int>();
            foreach (var v in rows)
            {
                if (gl.Iles.Find(v.IleNo) is { } s && (v.DocNo == s.DocNo || v.IsAdjustment)) ids[v.No] = s.DocId;
                else if (!v.IsAdjustment && gl.Doc(v.DocNo) is { } d) ids[v.No] = d.Id;
            }
            return (IReadOnlyDictionary<int, int>)ids;
        });

    /// 面包屑上的商品名：编号 + 名称；没有这个商品时为 null。
    public string? ItemTitle(Caller c, int id) =>
        exec.Read(c, Permissions.InventoryRead, gl => gl.M.ItemById(id) is { } i ? $"{i.No} {i.Name}".Trim() : null);

    /// 扫条码：条码完全相同的第一个商品；没有时为 null。
    public ItemRefView? ItemByBarcode(Caller c, string barcode) =>
        exec.Read(c, Permissions.InventoryRead, gl => gl.M.Items.ByBarcode(barcode) is { } i
            ? new ItemRefView(i.Id, i.No, i.Name, i.Barcode)
            : null);

    // ---------- 抄数据（只在锁里调用） ----------

    static Dictionary<string, string> ViewFilters(GlBook gl, string page, string name) =>
        ItemFilter.Predefined.FirstOrDefault(p => p.Name == name).Filters
        ?? gl.Views.FirstOrDefault(v => v.Page == page && v.Name == name)?.Filters
        ?? throw new ArgumentException(L.T("No such view: {0}", name));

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

    static InvDocView InvDoc(GlBook gl, InvDoc d) => new InvDocView(d.Id, d.No, d.Kind.KindText(), D(d.Date), gl.M.LocName(d.LocationId), Blank(d.GenBus),
        d.ReasonCode, d.Memo, d.Status.StatusText(), Blank(d.PostedDocNo),
        d.Lines.Select(l => new InvDocLineView(l.LineNo, l.ItemId, gl.M.ItemById(l.ItemId)?.Name ?? "", l.Qty, l.UnitCost, l.LotNo, l.SerialNo, l.Expiry?.ToString("yyyy-MM-dd"),
            l.Dept, l.Project)).ToList(), d.Dept, d.Project, d.DocumentDate?.ToString("yyyy-MM-dd")) with { Version = d.Version };

    /// 存货重估草稿：录入的内容；过账后每行带上它生成的重估单据和重估金额（这张单据记的价值合计）。
    static RevalDraftView RevalDraft(GlBook gl, RevalDraft d)
    {
        var posted = d.PostedDocNos.ToHashSet();
        var byItem = gl.Values.OfDocNos(posted).GroupBy(v => (int)v.ItemId)
            .ToDictionary(g => g.Key, g => (Doc: g.First().DocNo, Amount: g.Sum(v => v.Amount)));
        return new RevalDraftView(d.Id, d.No, D(d.Date), d.LocationId == 0 ? null : gl.M.LocName(d.LocationId), d.ReasonCode, d.VarianceAccount,
            d.Status.StatusText(), d.PostedDocNos.ToList(),
            d.Lines.Select(l => new RevalDraftLineView(l.LineNo, l.ItemId, gl.M.ItemById(l.ItemId) is { } i ? $"{i.No} {i.Name}" : "", l.NewUnitCost,
                byItem.TryGetValue(l.ItemId, out var p) ? p.Doc : null, byItem.TryGetValue(l.ItemId, out p) ? p.Amount : null, l.ApplyToIleNo)).ToList(),
            d.Reason, d.Dept, d.Project, d.UpdateStandardCost) with { Version = d.Version };
    }

    static TransferView Transfer(GlBook gl, TransferDoc t) => new TransferView(t.Id, t.No, D(t.Date), t.ReceiptDate?.ToString("yyyy-MM-dd"),
        gl.M.LocName(t.FromLocationId), gl.M.LocName(t.ToLocationId), t.InTransitLocationId == 0 ? null : gl.M.LocName(t.InTransitLocationId),
        t.Memo, t.Status.StatusText(), Blank(t.ShipDocNo), Blank(t.ReceiveDocNo),
        t.Lines.Select(l => new TransferLineView(l.LineNo, l.ItemId, gl.M.ItemById(l.ItemId)?.Name ?? "", l.Qty, l.LotNo, l.SerialNo, l.Dept, l.Project)).ToList(),
        t.ReasonCode, t.Dept, t.Project, t.DocumentDate?.ToString("yyyy-MM-dd")) with { Version = t.Version };

    InvFeaturesView Features(GlBook gl, int bookId) => new(gl.M.CurrentInvLevel.ToString(), gl.M.CurrentInvLevel.Text(),
        Enum.GetValues<InvFeature>().Select(f => new InvFeatureView(f.ToString(), f.Text(), gl.M.InvFeatureOn(f),
            gl.InvFeatureUse(f).Concat(cfg.InvFeatureUse(bookId, f)).ToList())).ToList());

    internal static ValueEntryView Value(GlBook gl, ValueEntry v) => new(v.No, D(v.Date), D(v.ValuationDate), v.DocNo, v.IleNo,
        gl.M.ItemById(v.ItemId)?.Name, v.IleQty, v.InvoicedQty, v.ExpectedAmount, v.ActualAmount, v.ExpectedPostedToGl, v.ExpectedCost,
        v.EntryType.ToString(), v.ChargeNo, v.IsAdjustment, gl.M.AccLabel(v.InvAccountId));

    static PhysCountView Count(GlBook gl, PhysCount x) => new PhysCountView(x.Id, x.No, D(x.Date), gl.M.LocName(x.LocationId),
        x.Status == PhysCountStatus.Open ? L.T("Not posted") : L.T("Posted"), x.PostedDocNo == "" ? null : x.PostedDocNo,
        x.Lines.Select(l => new PhysCountLineView(l.LineNo, gl.M.ItemById(l.ItemId)!.Name, l.LotNo, l.SerialNo, l.QtyCalculated, l.QtyCounted, l.Difference,
            l.UnitCost)).ToList(),
        x.ReasonCode, x.Dept, x.Project, x.OffsetAccountId == 0 ? null : gl.M.Code(x.OffsetAccountId)) with { Version = x.Version };

    static BomView Bom(GlBook gl, Bom b) => new(b.Id, gl.M.ItemById(b.ParentItemId)!.Name,
        b.Lines.Select(l => new BomLineView(gl.M.ItemById(l.ItemId)!.Name, l.QtyPer)).ToList());

    static AssemblyView Assembly(GlBook gl, AssemblyRecord a) => new(a.Id, a.No, D(a.Date), gl.M.ItemById(a.ItemId)!.Name, a.Qty,
        gl.M.LocName(a.LocationId), a.ConsumptionDocNo, a.OutputDocNo, a.Cost);

    static PlanningView Planning(GlBook gl, ItemPlanning p) => new(gl.M.ItemById(p.ItemId)!.Name,
        p.Policy == ReorderPolicy.FixedReorderQty ? L.T("Fixed reorder quantity") : L.T("Maximum quantity"), p.ReorderPoint, p.ReorderQty,
        p.MaxInventory, p.VendorId == 0 ? null : gl.M.ContactById(p.VendorId)?.Name);

    static PlanningSuggestionView Suggestion(GlBook gl, PlanningSuggestion s) => new(gl.M.ItemById(s.ItemId)!.Name,
        s.VendorId == 0 ? null : gl.M.ContactById(s.VendorId)?.Name,
        s.OnHand, s.OnPurchaseOrder, s.OnSalesOrder, s.ProjectedAvailable, s.ReorderPoint, s.SuggestedQty);
}
