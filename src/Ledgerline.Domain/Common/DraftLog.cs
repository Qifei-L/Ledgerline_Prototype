using System.Collections;
using System.Reflection;

namespace Ledgerline.Domain.GeneralLedger;

/// 草稿单据（还没过账的凭证单、收货单、发货单、调拨单、盘点单、存货重估、贷项 / 借项通知单、退货订单、订单、催款单）的变更日志：
/// 新建一行（谁、何时、哪张单据），之后每改一个字段（含行上的字段）一行、写原值和新值，加一行、删一行各一行，删除单据一行。
/// 新建时不按字段逐个记。行按行号（没有行号时按顺序）对上；编号、科目、商品、仓库、往来方显示成名称。只追加，不改不删。
public static class DraftLog
{
    /// 单据和行上要记的字段和它们的中文名；不在这里的（状态、过账后的单号、内部关联号）不记。
    static readonly Dictionary<string, string> Labels = new()
    {
        ["Date"] = "日期", ["ReceiptDate"] = "收货日期", ["PostingDate"] = "过账日期", ["DocumentDate"] = "单据日期", ["DueDate"] = "到期日",
        ["ContactId"] = "往来方", ["LocationId"] = "仓库", ["FromLocationId"] = "调出仓库", ["ToLocationId"] = "调入仓库",
        ["GenBus"] = "一般业务过账组", ["ReasonCode"] = "原因代码", ["Memo"] = "备注", ["Comment"] = "备注", ["Currency"] = "币种",
        ["ExtDocNo"] = "外部单据号", ["AppliesToDocNo"] = "原单据", ["OrigInvoiceNo"] = "原发票", ["ExactCostReversing"] = "按原成本冲回",
        ["Terms"] = "条件", ["Level"] = "级别",
        ["LineType"] = "行类型", ["ItemId"] = "商品", ["AccountId"] = "科目", ["ChargeNo"] = "附加费", ["Description"] = "说明",
        ["Qty"] = "数量", ["QtyCounted"] = "实盘数量", ["UnitPrice"] = "单价", ["Price"] = "单价", ["UnitCost"] = "单位成本", ["Amount"] = "金额",
        ["Debit"] = "借方", ["Credit"] = "贷方",
        ["LotNo"] = "批号", ["SerialNo"] = "序列号", ["Expiry"] = "到期日期", ["UnitOfMeasure"] = "单位", ["VariantCode"] = "变体",
        ["Dept"] = "部门", ["Project"] = "项目", ["DiscountPct"] = "折扣 %", ["Type"] = "类型", ["DocNo"] = "单据号", ["Days"] = "天数",
        ["NewUnitCost"] = "新单位成本", ["VarianceAccount"] = "重估差异科目",
        ["EntryNo"] = "分录号", ["VatDate"] = "增值税日期",
        ["BankAccountId"] = "银行账户", ["FromBankAccountId"] = "转出银行账户", ["ToBankAccountId"] = "转入银行账户", ["AmountIn"] = "转入金额",
        ["TaxType"] = "进项 / 销项", ["TaxIds"] = "税种", ["VatBaseAmount"] = "增值税基数", ["Allocations"] = "分摊",
        ["PaymentTerms"] = "付款条件", ["SourceDocNo"] = "来源单据", ["SourceLineNo"] = "来源行", ["Assignments"] = "逐条分摊",
        ["PrepaymentPct"] = "预付款 %", ["OffsetAccountId"] = "对方科目", ["Reason"] = "重估说明", ["ApplyToIleNo"] = "只重估分录",
        ["UpdateStandardCost"] = "同时更新标准成本", ["Applies"] = "核销到",
        ["CurrencyRate"] = "汇率",["LineDiscountPct"] = "行折扣 %", ["PricesIncludeTax"] = "价格含税",
        ["Salesperson"] = "销售员 / 采购员", ["ShipTo"] = "收货地址", ["BillTo"] = "开票地址",
        ["ParallelRates"] = "平行币种汇率",
        ["PaymentMethod"] = "付款方式", ["ShipmentMethod"] = "运输方式", ["ShippingAgent"] = "承运商", ["PackageTrackingNo"] = "运单号",
        ["InvoiceDiscountPct"] = "整单折扣 %", ["PartyGroup"] = "客户 / 供应商过账组",
        ["DeferralCode"] = "递延模板", ["DeferralStart"] = "递延开始日期", ["DeferralPeriods"] = "递延期数",
    };

    /// 新建草稿：一行。
    public static void Created(BcMaster m, string table, string no)
    {
        if (!m.Quiet) m.AppendChange(table, no, "单据", null, no, "新增");
    }

    /// 删除草稿：一行。
    public static void Deleted(BcMaster m, string table, string no)
    {
        if (!m.Quiet) m.AppendChange(table, no, "单据", no, null, "删除");
    }

    /// 改前的样子：单据头和每一行上要记的字段（显示文字）。
    public static Dictionary<string, string?> Snap(BcMaster m, object doc)
    {
        var d = new Dictionary<string, string?>();
        foreach (var p in Props(doc.GetType()))
        {
            if (p.Name == "Lines")
            {
                if (p.GetValue(doc) is not IEnumerable lines) continue;
                var i = 0;
                foreach (var line in lines)
                {
                    i++;
                    if (line == null) continue;
                    var key = line.GetType().GetProperty("LineNo")?.GetValue(line) is int n && n > 0 ? n : i;
                    d[$"行 {key}"] = "";
                    foreach (var lp in Props(line.GetType()))
                        if (Labels.TryGetValue(lp.Name, out var label)) d[$"行 {key} · {label}"] = Text(m, lp.Name, lp.GetValue(line));
                }
            }
            else if (Labels.TryGetValue(p.Name, out var label)) d[label] = Text(m, p.Name, p.GetValue(doc));
        }
        return d;
    }

    /// 改了以后：和改前比，每个改了的字段一行（原值、新值），加的行、删的行各一行。
    public static void Changed(BcMaster m, string table, string no, Dictionary<string, string?> before, object doc)
    {
        if (m.Quiet) return;
        var after = Snap(m, doc);
        bool IsLine(string k) => k.StartsWith("行 ") && !k.Contains(" · ");
        var added = after.Keys.Where(k => IsLine(k) && !before.ContainsKey(k)).ToList();
        var removed = before.Keys.Where(k => IsLine(k) && !after.ContainsKey(k)).ToList();
        foreach (var k in removed) m.AppendChange(table, no, k, k, null, "删除");
        foreach (var k in added) m.AppendChange(table, no, k, null, k, "新增");
        bool InLine(string k, List<string> lines) => lines.Any(l => k.StartsWith(l + " · "));
        foreach (var (k, v) in after)
        {
            if (IsLine(k) || InLine(k, added) || !before.TryGetValue(k, out var old)) continue;
            if (old != v) m.AppendChange(table, no, k, old, v, "修改");
        }
    }

    static IEnumerable<PropertyInfo> Props(Type t) =>
        t.GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p.CanRead && p.GetIndexParameters().Length == 0);

    /// 显示文字：编号换成名称（科目、商品、仓库、往来方），日期按日，金额数量去掉多余的零。
    static string? Text(BcMaster m, string name, object? v)
    {
        if (v == null) return null;
        var id = v switch { int i => i, ContactId c => c.Value, LocationId l => l.Value, _ => (int?)null };
        if (id is int x && name is "ContactId" or "LocationId" or "FromLocationId" or "ToLocationId" or "ItemId" or "AccountId"
            or "BankAccountId" or "FromBankAccountId" or "ToBankAccountId" or "OffsetAccountId")
        {
            if (x == 0) return "";
            return name switch
            {
                "ContactId" => m.ContactById(x)?.Name ?? $"#{x}",
                "BankAccountId" or "FromBankAccountId" or "ToBankAccountId" => m.BankById(x)?.Code ?? $"#{x}",
                "ItemId" => m.ItemById(x) is { } it ? $"{it.No} {it.Name}" : $"#{x}",
                "AccountId" or "OffsetAccountId" => m.AccLabel(x),
                _ => m.LocationById(x)?.Name ?? $"#{x}",
            };
        }
        // 列表（税种、分摊、逐条分摊）：每项一段文字，顿号隔开；税种按代码显示。
        if (v is IEnumerable list and not string)
        {
            var parts = list.Cast<object?>().Select(o => o switch
            {
                int t when name == "TaxIds" => m.Tax(t)?.Code ?? $"#{t}",
                AssignReq a => $"#{a.Entry} × {a.Qty:0.######}",
                PaymentApply p => p.Amount is { } amt ? $"#{p.EntryNo} {amt:0.######}" : $"#{p.EntryNo} 全部",
                KeyValuePair<string, decimal> kv => $"{kv.Key} {kv.Value:0.######}",
                null => "",
                _ => Text(m, "", o) ?? ""
            }).ToList();
            return parts.Count == 0 ? "" : string.Join("、", parts);
        }
        return v switch
        {
            DateTime dt => dt.TimeOfDay == TimeSpan.Zero ? dt.ToString("yyyy-MM-dd") : dt.ToString("yyyy-MM-dd HH:mm"),
            decimal dec => dec.ToString("0.######"),
            bool b => b ? "是" : "否",
            VatEntryType t => t.Text(),
            _ => v.ToString()
        };
    }
}
