namespace Ledgerline.Prototypes.GeneralLedger;

public record ItemChargeReq(string? Description = null, string? GenProdPostingGroup = null, string? VatProdPostingGroup = null);
/// automaticCostAdjustment: never / day / week / month / quarter / year / always (or 从不 / 天 / 周 / 月 / 季度 / 年 / 始终).
public record InventorySettingsReq(bool? ExpectedCostPostingToGl = null, bool? AutomaticCostPosting = null, string? AutomaticCostAdjustment = null);
public record AdjustCostReq(List<string>? Items = null);

/// Name-based operations for item charges, receipts and the inventory setup (API and demo seed share them).
public static class InventoryCostOps
{
    public static string MethodText(string m) => m switch
    {
        "equally" => "平均 (Equally)", "amount" => "按金额 (By Amount)", "weight" => "按重量 (By Weight)", "volume" => "按体积 (By Volume)",
        "manual" => "手动", _ => m
    };

    /// 商品附加费: create or change (no., description, gen. prod. / VAT prod. posting group).
    public static ItemCharge PutCharge(BcMaster m, string no, ItemChargeReq r)
    {
        var c = m.ItemCharges.FirstOrDefault(x => x.No.Equals(no, StringComparison.OrdinalIgnoreCase));
        var isNew = c == null;
        if (c == null) m.ItemCharges.Add(c = new ItemCharge { No = no.ToUpperInvariant() });
        var before = (c.Description, c.GenProd, c.VatProd);
        if (r.Description != null) c.Description = r.Description;
        if (r.GenProdPostingGroup != null) c.GenProd = GlOps.Group(m.GenProdGroups, r.GenProdPostingGroup);
        if (r.VatProdPostingGroup != null) c.VatProd = GlOps.Group(m.VatProdGroups, r.VatProdPostingGroup);
        var t = isNew ? "新增" : "修改";
        m.Log("商品附加费", c.No, "描述", isNew ? null : before.Description, c.Description, t);
        m.Log("商品附加费", c.No, "一般产品过账组", isNew ? null : before.GenProd, c.GenProd, t);
        m.Log("商品附加费", c.No, "增值税产品过账组", isNew ? null : before.VatProd, c.VatProd, t);
        return c;
    }

    public static InventorySettings SetInventorySettings(BcMaster m, InventorySettingsReq r)
    {
        if (r.ExpectedCostPostingToGl is { } e)
        {
            m.Log("存货设置", "存货设置", "预期成本过账到总账", m.InvSetup.ExpectedCostPostingToGl ? "是" : "否", e ? "是" : "否");
            m.InvSetup.ExpectedCostPostingToGl = e;
        }
        if (r.AutomaticCostPosting is { } a)
        {
            m.Log("存货设置", "存货设置", "自动成本过账", m.InvSetup.AutoCostPosting ? "是" : "否", a ? "是" : "否");
            // On = the field's old meaning: written as absent, so a book that never turned it off saves as before.
            m.InvSetup.AutomaticCostPosting = a ? null : false;
        }
        if (r.AutomaticCostAdjustment is { } t)
        {
            var v = ParseAutoAdjust(t);
            m.Log("存货设置", "存货设置", "自动调整成本", m.InvSetup.AutoAdjust.Text(), v.Text());
            m.InvSetup.AutomaticCostAdjustment = v == AutoCostAdjustment.Never ? null : v;
        }
        return m.InvSetup;
    }

    public static string Text(this AutoCostAdjustment a) => a switch
    {
        AutoCostAdjustment.Day => "天", AutoCostAdjustment.Week => "周", AutoCostAdjustment.Month => "月", AutoCostAdjustment.Quarter => "季度",
        AutoCostAdjustment.Year => "年", AutoCostAdjustment.Always => "始终", _ => "从不"
    };

    public static AutoCostAdjustment ParseAutoAdjust(string s) => Enum.GetValues<AutoCostAdjustment>()
        .FirstOrDefault(x => x.Text() == s.Trim() || x.ToString().Equals(s.Trim(), StringComparison.OrdinalIgnoreCase), (AutoCostAdjustment)(-1)) is var v && (int)v >= 0
        ? v : throw new UiFieldException("automaticCostAdjustment", $"自动调整成本看不懂：{s}（从不 / 天 / 周 / 月 / 季度 / 年 / 始终）");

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
        if (d.Kind != GlKind.PurchaseInvoice) throw new ArgumentException("商品附加费行只能开在采购发票上（本原型）");
        if (l.Qty <= 0) throw new ArgumentException("附加费行数量要大于 0");
        var contact = m.ContactById(d.ContactId)!;
        var line = new GlLine
        {
            ChargeNo = ch.No, Qty = l.Qty, Price = l.Price, Dept = l.Dept, Project = l.Project,
            TaxCodeId = m.VatRow(contact.VatBus, l.VatProdPostingGroup ?? ch.VatProd).Id
        };
        if (l.Assignments is { Count: > 0 } given)
        {
            foreach (var a in given) Target(gl, a.Entry);
            line.Assign = given.Select(a => new ChargeAssign { IleNo = a.Entry, Qty = a.Qty }).ToList();
            line.AssignMethod = "manual";
            return line;
        }
        var targets = new List<Ile>();
        foreach (var t in l.AssignTo ?? throw new ArgumentException($"附加费 {ch.No} 要分配：给 assignTo（收货单/发票号或分录号）或 assignments"))
        {
            if (int.TryParse(t.TrimStart('#'), out var no)) { targets.Add(Target(gl, no)); continue; }
            var doc = gl.Doc(t) ?? throw new ArgumentException($"找不到单据：{t}");
            var iles = gl.Iles.Where(e => e.DocId == doc.Id && e.Qty > 0).Select(e => Target(gl, e.No)).ToList();
            if (iles.Count == 0) throw new ArgumentException($"{t} 没有可以分配附加费的入库商品分类账分录");
            targets.AddRange(iles);
        }
        var method = l.AssignMethod ?? (targets.Count == 1 ? "equally" : throw new ArgumentException("分配到多行时要给 assignMethod：equally / amount / weight / volume"));
        line.AssignMethod = method;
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
    public static List<ChargeAssign> Suggest(GlBook gl, List<Ile> targets, decimal qty, string method)
    {
        decimal W(Ile e) => method switch
        {
            "equally" => 1,
            "amount" => e.FixedAmount ?? 0,
            "weight" => e.Qty * gl.M.ItemById(e.ItemId)!.GrossWeight,
            "volume" => e.Qty * gl.M.ItemById(e.ItemId)!.UnitVolume,
            _ => throw new ArgumentException($"分配方法看不懂：{method}（equally / amount / weight / volume）")
        };
        var total = targets.Sum(W);
        if (total == 0) throw new ArgumentException(method switch
        {
            "weight" => "按重量分配：这些商品的卡片上没有填毛重", "volume" => "按体积分配：这些商品的卡片上没有填单位体积", _ => "分配基数合计为 0"
        });
        var list = new List<ChargeAssign>();
        var left = qty;
        for (var i = 0; i < targets.Count; i++)
        {
            var q = i == targets.Count - 1 ? left : Math.Round(qty * W(targets[i]) / total, 5, MidpointRounding.AwayFromZero);
            left -= q;
            list.Add(new ChargeAssign { IleNo = targets[i].No, Qty = q });
        }
        return list;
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
        // The invoice line keeps the receipt line's unit of measure (qty and price in it); the receipt's entry counts base units.
        var per = src.QtyPerUom ?? 1;
        var openUom = Uom.FromBase(open, per);
        var qtyUom = l.Qty > 0 ? l.Qty : openUom;
        var qty = qtyUom == openUom ? open : Uom.Base(qtyUom, per);
        if (qty > open) throw new ArgumentException($"{rc.No} 的这一行只剩 {openUom:0.###} 没开票");
        var item = m.ItemById(src.ItemId)!;
        var contact = m.ContactById(d.ContactId);
        return new GlLine
        {
            Uom = src.Uom, QtyPerUom = src.QtyPerUom, UomQty = src.Uom == null ? null : qtyUom,
            ItemId = item.Id, Qty = qty, Price = l.Price != 0 ? l.Price : src.Price, ReceiptIleNo = src.IleNo,
            LotNo = src.LotNo, SerialNo = src.SerialNo, Expiry = src.Expiry, Dept = l.Dept, Project = l.Project,
            TaxCodeId = l.VatProdPostingGroup != null ? m.VatRow(contact?.VatBus ?? "", l.VatProdPostingGroup).Id : m.VatRow(item, contact).Id,
            WhtProd = l.WhtProdPostingGroup ?? (item.WhtProd == "" ? null : item.WhtProd)
        };
    }
}
