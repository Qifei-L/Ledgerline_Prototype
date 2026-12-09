using Ledgerline.Domain.Reporting;

namespace Ledgerline.Domain.GeneralLedger;

public record ItemChargeReq(string? Description = null, string? GenProdPostingGroup = null, List<string>? Taxes = null);
public record InventorySettingsReq(bool? ExpectedCostPostingToGl = null, string? DefaultLocation = null, AverageCostCalcType? AverageCostCalcType = null,
    bool? LocationMandatory = null, bool? PreventNegativeInventory = null, CostingMethod? DefaultCostingMethod = null, bool? VariantMandatoryIfExists = null,
    int? TransferSteps = null, string? InTransitLocation = null);
public record AdjustCostReq(List<string>? Items = null);

/// 商品附加费分配到入库分录的方法（BC: Item Charge Assignment）。代码就是 API 和账本存档里的字符串。
[System.Text.Json.Serialization.JsonConverter(typeof(CodeEnumJsonConverter<ChargeAssignMethod>))]
public enum ChargeAssignMethod
{
    /// 不是附加费行，或请求里没给。
    None,
    [System.Text.Json.Serialization.JsonStringEnumMemberName("equally")] Equally,
    [System.Text.Json.Serialization.JsonStringEnumMemberName("amount")] Amount,
    [System.Text.Json.Serialization.JsonStringEnumMemberName("weight")] Weight,
    [System.Text.Json.Serialization.JsonStringEnumMemberName("volume")] Volume,
    /// 逐条给了分配数量（assignments）。
    [System.Text.Json.Serialization.JsonStringEnumMemberName("manual")] Manual
}

/// Name-based operations for item charges, receipts and the inventory setup (API and demo seed share them).
public static class InventoryCostOps
{
    public static string MethodText(ChargeAssignMethod m) => m switch
    {
        ChargeAssignMethod.Equally => "平均 (Equally)", ChargeAssignMethod.Amount => "按金额 (By Amount)",
        ChargeAssignMethod.Weight => "按重量 (By Weight)", ChargeAssignMethod.Volume => "按体积 (By Volume)",
        ChargeAssignMethod.Manual => "手动", _ => ""
    };

    /// 商品附加费: create or change (no., description, gen. prod. / VAT prod. posting group).
    public static ItemCharge PutCharge(BcMaster m, string no, ItemChargeReq r)
    {
        var c = m.ItemCharges.FirstOrDefault(x => x.No.Equals(no, StringComparison.OrdinalIgnoreCase));
        var isNew = c == null;
        if (isNew) m.RequireInvFeature(InvFeature.ItemCharges);
        if (c == null) m.ItemCharges.Add(c = new ItemCharge { Id = m.NextId(), No = no.ToUpperInvariant() });
        var before = (c.Description, c.GenProd, Taxes: m.TaxLabels(c.TaxIds));
        if (r.Description != null) c.Description = r.Description;
        if (r.GenProdPostingGroup != null) c.GenProd = GlOps.Group(m, m.GenProdGroups, r.GenProdPostingGroup);
        if (r.Taxes != null) c.TaxIds = r.Taxes.Select(code => m.TaxByCode(code).Id).ToList();
        var t = isNew ? "新增" : "修改";
        m.Log("商品附加费", c.No, "描述", isNew ? null : before.Description, c.Description, t);
        m.Log("商品附加费", c.No, "一般产品过账组", isNew ? null : before.GenProd, c.GenProd, t);
        m.Log("商品附加费", c.No, "税种", isNew ? null : before.Taxes, m.TaxLabels(c.TaxIds), t);
        return c;
    }

    /// 删除商品附加费: not once a document, value entry or note draft carries it (each one named in the error).
    public static ItemCharge DeleteCharge(GlBook gl, int id)
    {
        var m = gl.M;
        var c = m.ItemCharges.FirstOrDefault(x => x.Id == id) ?? throw new ArgumentException($"找不到商品附加费 #{id}");
        var used = new List<string>();
        used.AddRange(gl.Docs.Where(d => d.Lines.Any(l => l.ChargeId == id || l.ChargeNo == c.No)).Select(d => $"单据 {d.No}"));
        if (gl.Values.Any(v => v.ChargeNo == c.No)) used.Add("价值分录");
        used.AddRange(m.NoteDrafts.Where(d => d.Lines.Any(l => l.ChargeNo == c.No)).Select(d => $"通知单草稿 {d.No}"));
        if (used.Count > 0)
            throw new ArgumentException($"商品附加费 {c.No} 已经用过，不能删除：{string.Join("；", used.Take(10))}{(used.Count > 10 ? $" 等 {used.Count} 处" : "")}");
        m.ItemCharges.Remove(c);
        m.Log("商品附加费", c.No, "附加费", $"{c.No} {c.Description}", null, "删除");
        return c;
    }

    public static InventorySettings SetInventorySettings(BcMaster m, InventorySettingsReq r)
    {
        // 存货功能开关 first, before anything changes.
        if (r.DefaultCostingMethod is { } dc) m.CheckCosting(dc, "存货设置的默认成本核算方法");
        if (r.ExpectedCostPostingToGl is { } e)
        {
            m.Log("存货设置", "存货设置", "预期成本过账到总账", m.InvSetup.ExpectedCostPostingToGl ? "是" : "否", e ? "是" : "否");
            m.InvSetup.ExpectedCostPostingToGl = e;
        }
        if (r.DefaultLocation != null)
        {
            var oldLoc = m.LocName(m.InvSetup.DefaultLocationId);
            if (string.IsNullOrWhiteSpace(r.DefaultLocation))
            {
                m.InvSetup.DefaultLocationId = 0;
                m.Log("存货设置", "存货设置", "默认仓库", oldLoc, "");
            }
            else
            {
                var locId = m.RequireLocationId(r.DefaultLocation, "存货设置默认仓库");
                m.InvSetup.DefaultLocationId = locId.Value;
                m.Log("存货设置", "存货设置", "默认仓库", oldLoc, m.LocName(locId.Value));
            }
        }
        if (r.AverageCostCalcType is { } next)
        {
            if (m.InvSetup.AverageCostCalcType != next)
            {
                m.Log("存货设置", "存货设置", "平均成本计算类型", m.InvSetup.AverageCostCalcType.ToString(), next.ToString());
                m.InvSetup.AverageCostCalcType = next;
            }
        }
        var s = m.InvSetup;
        void Flag(bool? v, bool old, string field, Action<bool> set)
        {
            if (v is not { } b || b == old) return;
            m.Log("存货设置", "存货设置", field, old ? "是" : "否", b ? "是" : "否");
            set(b);
        }
        Flag(r.LocationMandatory, s.LocationMandatory, "必须指定仓库", v => s.LocationMandatory = v);
        Flag(r.PreventNegativeInventory, s.PreventNegativeInventory, "禁止负库存", v => s.PreventNegativeInventory = v);
        Flag(r.VariantMandatoryIfExists, s.VariantMandatoryIfExists, "有变体必须选变体", v => s.VariantMandatoryIfExists = v);
        if (r.DefaultCostingMethod is { } c)
        {
            if (c != s.DefaultCostingMethod)
            {
                m.Log("存货设置", "存货设置", "默认成本核算方法", s.DefaultCostingMethod.Text(), c.Text());
                s.DefaultCostingMethod = c;
            }
        }
        if (r.InTransitLocation != null)
        {
            var id = string.IsNullOrWhiteSpace(r.InTransitLocation) ? 0 : m.RequireLocationId(r.InTransitLocation, "存货设置在途仓库").Value;
            if (id != s.InTransitLocationId)
            {
                if (id != 0 && m.Transfers.Any(t => t.Status == TransferStatus.Open && (t.FromLocationId == id || t.ToLocationId == id)))
                    throw new ArgumentException($"{m.LocName(id)} 还用在未过账的调拨单上，不能设为在途仓库");
                m.Log("存货设置", "存货设置", "在途仓库", m.LocName(s.InTransitLocationId), m.LocName(id));
                s.InTransitLocationId = id;
            }
        }
        if (r.TransferSteps is { } steps && steps != s.TransferSteps)
        {
            if (steps is not (1 or 2)) throw new ArgumentException("调拨步数只能是 1 或 2");
            if (steps == 2 && s.InTransitLocationId == 0) throw new ArgumentException("两步调拨要先选在途仓库");
            if (m.Transfers.Any(t => t.Status == TransferStatus.Shipped))
                throw new ArgumentException("还有已发货未收货的调拨单，收完货再改调拨步数");
            m.Log("存货设置", "存货设置", "调拨步数", s.TransferSteps.ToString(), steps.ToString());
            s.TransferSteps = steps;
        }
        return m.InvSetup;
    }

    /// Starter data for expected cost: the interim accounts in the chart, on every inventory posting setup row and on every
    /// general posting setup row that has a COGS account (the item rows), and 预期成本过账到总账 = 是.
    public static void StarterInterim(GlBook gl, (string Code, string Name) interim, (string Code, string Name) accrual)
    {
        var m = gl.M;
        foreach (var (code, name) in new[] { interim, accrual })
            if (m.Accounts.All(a => a.Code != code)) GlOps.AddGlAccount(gl, new(code, name));
        foreach (var s in m.InventorySetups.ToList())
            GlOps.PutInventorySetup(m, new(s.Location, s.InvGroup, m.Code(s.InventoryAccountId)!, interim.Code));
        foreach (var g in m.GeneralSetups.Where(g => g.CogsAccountId != 0).ToList())
            GlOps.PutGeneralSetup(m, new(g.GenBus, g.GenProd, InvtAccrualInterim: accrual.Code));
        SetInventorySettings(m, new(true));
    }

    /// A 附加费 (Charge (Item)) line on a purchase invoice, with its assignment: explicit lines (entry + qty to assign), or suggested
    /// over the given receipts / invoices / entries by a method (BC: 建议商品附加费分配 / Suggest Item Charge Assignment).
    public static GlLine ChargeLine(GlBook gl, GlDoc d, LineReq l)
    {
        var m = gl.M;
        var ch = m.Charge(l.Charge!);
        if (d.Kind is not (GlKind.PurchaseInvoice or GlKind.PurchaseDebitNote))
            throw new ArgumentException("商品附加费行只能开在采购发票或采购借项通知单上");
        if (l.Qty <= 0) throw new ArgumentException("附加费行数量要大于 0");
        var contact = m.ContactById(d.ContactId)!;
        var line = new GlLine
        {
            ChargeId = ch.Id, ChargeNo = ch.No, Qty = l.Qty, Price = l.Price, LineDiscountPct = GlBook.DiscPct(l.LineDiscountPct),
            Dept = l.Dept, Project = l.Project, Memo = l.Memo ?? "",
            TaxIds = GlOps.ResolveLineTaxes(m, l, ch.TaxIds, contact, TaxUse.Purchase)
        };
        if (l.Assignments is { Count: > 0 } given)
        {
            foreach (var a in given) Target(gl, a.Entry);
            line.Assign = given.Select(a => new ChargeAssign { IleNo = IleNo.From(a.Entry), Qty = a.Qty }).ToList();
            line.AssignMethod = ChargeAssignMethod.Manual;
            return line;
        }
        var target = new List<Ile>();
        foreach (var rawTarget in l.AssignTo ?? throw new ArgumentException($"附加费 {ch.No} 要分配：给 assignTo（收货单/发票号或分录号）或 assignments"))
        {
            if (string.IsNullOrWhiteSpace(rawTarget))
                throw new Ledgerline.Domain.Platform.ValidationDomainException($"附加费 {ch.No} 的分配目标（assignTo）不能为空");
            var t = rawTarget.Trim();
            if (int.TryParse(t.TrimStart('#'), out var no)) { target.Add(Target(gl, no)); continue; }
            var doc = gl.Doc(t) ?? throw new ArgumentException($"找不到单据：{t}");
            var iles = gl.Iles.Where(e => e.DocId == doc.Id && e.Qty > 0).Select(e => Target(gl, e.No)).ToList();
            if (iles.Count == 0) throw new ArgumentException($"{t} 没有可以分配附加费的入库商品分类账分录");
            target.AddRange(iles);
        }
        var targets = target;
        var method = l.AssignMethod != ChargeAssignMethod.None ? l.AssignMethod
            : targets.Count == 1 ? ChargeAssignMethod.Equally
            : throw new ArgumentException("分配到多行时要给 assignMethod：equally / amount / weight / volume");        line.AssignMethod = method;
        line.Assign = Suggest(gl, targets.DistinctBy(e => e.No).ToList(), l.Qty, method);
        return line;
    }

    /// Only inbound purchase entries (posted receipts, or invoices that received the goods) take a purchase item charge here.
    static Ile Target(GlBook gl, int no)
    {
        var e = no >= 1 && no <= gl.Iles.Count ? gl.Iles[no - 1] : throw new ArgumentException($"没有商品分类账分录 {no}");
        var doc = gl.Doc(e.DocId);
        if (e.Qty <= 0 || doc == null || doc.Kind is not (GlKind.PurchaseReceipt or GlKind.PurchaseInvoice))
            throw new ArgumentException($"商品分类账分录 {no}（{e.DocNo}）不是采购入库：本原型的采购附加费只分配到采购收货 / 采购发票的入库分录");
        return e;
    }

    /// 分配数量 per entry by the method: 平均, 按金额 (the receipt line's amount), 按重量 (quantity × 毛重), 按体积 (quantity × 单位体积).
    /// Rounded to 5 decimals; the last line takes what is left, so the line is fully assigned.
    public static List<ChargeAssign> Suggest(GlBook gl, List<Ile> targets, decimal qty, ChargeAssignMethod method)
    {
        decimal W(Ile e) => method switch
        {
            ChargeAssignMethod.Equally => 1,
            ChargeAssignMethod.Amount => e.FixedAmount ?? 0,
            ChargeAssignMethod.Weight => e.Qty * gl.M.ItemById(e.ItemId)!.GrossWeight,
            ChargeAssignMethod.Volume => e.Qty * gl.M.ItemById(e.ItemId)!.UnitVolume,
            _ => throw new ArgumentException($"这个分配方法不能自动算：{InventoryCostOps.MethodText(method)}（equally / amount / weight / volume）")
        };
        var total = targets.Sum(W);
        if (total == 0) throw new ArgumentException(method switch
        {
            ChargeAssignMethod.Weight => "按重量分配：这些商品的卡片上没有填毛重",
            ChargeAssignMethod.Volume => "按体积分配：这些商品的卡片上没有填单位体积",
            _ => "分配基数合计为 0"
        });
        var list = new List<ChargeAssign>();
        var left = qty;
        for (var i = 0; i < targets.Count; i++)
        {
            var q = i == targets.Count - 1 ? left : Math.Round(qty * W(targets[i]) / total, 5, MidpointRounding.AwayFromZero);
            left -= q;
            list.Add(new ChargeAssign { IleNo = IleNo.From(targets[i].No), Qty = q });
        }
        return list;
    }

    /// A line on a sales invoice invoicing a posted sales shipment line (BC: Get Shipment Lines).
    public static GlLine ShipmentLine(GlBook gl, GlDoc d, LineReq l)
    {
        var m = gl.M;
        if (d.Kind != GlKind.SalesInvoice) throw new ArgumentException("只有销售发票能引用发货行");
        var shp = gl.Doc(l.ShipmentNo!) ?? throw new ArgumentException($"找不到销售发货单：{l.ShipmentNo}");
        if (!shp.Posted || shp.Kind != GlKind.SalesShipment) throw new ArgumentException($"{l.ShipmentNo} 不是已过账的销售发货单");
        var idx = (l.ShipmentLine ?? 1) - 1;
        if (idx < 0 || idx >= shp.Lines.Count) throw new ArgumentException($"{shp.No} 没有第 {idx + 1} 行");
        var sl = shp.Lines[idx];
        var ile = gl.Iles[sl.IleNo - 1];
        var item = m.ItemById(ile.ItemId)!;
        var open = Math.Abs(ile.Qty) - Math.Abs(gl.Values.Where(v => v.IleNo == ile.No).Sum(v => v.InvoicedQty));
        var qty = l.Qty > 0 ? l.Qty : open;
        if (qty <= 0 || qty > open) throw new ArgumentException($"{shp.No} 第 {idx + 1} 行剩 {open:0.####} 未开票，不能开 {qty:0.####}");
        var contact = m.ContactById(d.ContactId)!;
        var price = l.Price > 0 ? l.Price : sl.Price > 0 ? sl.Price : gl.PriceFor(OrderSide.Sales, item, contact.Id, d.Currency, qty, d.Date) ?? gl.EffectivePriceIn(item, d.Currency, d.Date, d.EnteredRate);
        return new GlLine
        {
            ItemId = ItemId.From(item.Id), Qty = qty, Price = price, ShipmentIleNo = ile.No,
            LineDiscountPct = l.LineDiscountPct != null || l.Price > 0 ? GlBook.DiscPct(l.LineDiscountPct) : sl.LineDiscountPct,
            Dept = l.Dept ?? sl.Dept, Project = l.Project ?? sl.Project, Memo = l.Memo ?? "",
            LotNo = ile.LotNo, SerialNo = ile.SerialNo, Expiry = ile.Expiry,
            TaxIds = GlOps.ResolveLineTaxes(m, l, item.SalesTaxIds, contact, TaxUse.Sale),
            VatBase = l.VatBaseAmount
        };
    }

    /// An invoice line from a posted receipt line (BC: 获取收货行 / Get Receipt Lines): no new item ledger entry; the invoice's cost
    /// replaces the receipt's expected cost on the receipt's entry.
    public static GlLine ReceiptLine(GlBook gl, GlDoc d, LineReq l)
    {
        var m = gl.M;
        if (d.Kind != GlKind.PurchaseInvoice) throw new ArgumentException("只有采购发票能从收货行开票");
        var rc = gl.Doc(l.ReceiptNo!) ?? throw new ArgumentException($"找不到收货单：{l.ReceiptNo}");
        if (rc.Kind != GlKind.PurchaseReceipt || !rc.Posted) throw new ArgumentException($"{rc.No} 不是已过账的采购收货");
        if (rc.ContactId != d.ContactId) throw new ArgumentException($"{rc.No} 是 {m.ContactById(rc.ContactId)?.Name} 的收货，不能开到别的供应商的发票上");
        if (rc.Currency != d.Currency) throw new ArgumentException($"{rc.No} 的币种和发票不同");
        var invoiced = gl.InvoicedQtys();
        decimal Open(GlLine x) => gl.Iles[x.IleNo - 1].Qty - invoiced.GetValueOrDefault(x.IleNo) - d.Lines.Where(y => y.ReceiptIleNo == x.IleNo).Sum(y => y.Qty);
        var src = l.ReceiptLine is int n
            ? rc.Lines.ElementAtOrDefault(n - 1) ?? throw new ArgumentException($"{rc.No} 没有第 {n} 行")
            : rc.Lines.FirstOrDefault(x => (l.Item == null || GlOps.FindItem(m, l.Item).Id == x.ItemId) && Open(x) > 0)
              ?? throw new ArgumentException($"{rc.No} 没有还没开票的{(l.Item == null ? "" : " " + l.Item + " ")}行");
        var open = Open(src);
        var qty = l.Qty > 0 ? l.Qty : open;
        if (qty > open) throw new ArgumentException($"{rc.No} 的这一行只剩 {open:0.###} 没开票");
        var item = m.ItemById(src.ItemId)!;
        var contact = m.ContactById(d.ContactId);
        return new GlLine
        {
            ItemId = ItemId.From(item.Id), Qty = qty, Price = l.Price != 0 ? l.Price : src.Price, ReceiptIleNo = src.IleNo,
            LineDiscountPct = l.LineDiscountPct != null || l.Price != 0 ? GlBook.DiscPct(l.LineDiscountPct) : src.LineDiscountPct,
            LotNo = src.LotNo, SerialNo = src.SerialNo, Expiry = src.Expiry, Dept = l.Dept, Project = l.Project, Memo = l.Memo ?? "",
            TaxIds = GlOps.ResolveLineTaxes(m, l, item.PurchaseTaxIds, contact, TaxUse.Purchase)
        };
    }
}
