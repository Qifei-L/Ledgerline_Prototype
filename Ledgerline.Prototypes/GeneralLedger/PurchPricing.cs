using System.Text.Json;
using System.Text.Json.Serialization;

namespace Ledgerline.Prototypes.GeneralLedger;

// 采购价格和折扣、商品参考、商品变体 (docs/ui-skeleton.md §5 三e, §6), BC style:
// - 价格列表 (Price Lists, BC's current price experience, price type 采购): a header (来源类型 所有供应商 / 供应商, 币种, 日期, 状态,
//   定义 = 价格和折扣 / 价格 / 折扣) and lines (商品, 变体, 单位, 最小数量, 日期, 币种, 直接单位成本, 行折扣 %). Only 有效 (Active)
//   price lists are used. A purchase line gets the best price and the best discount the BC way (Price Calculation - V16):
//   lowest valid cost, highest valid discount; a line with the document's currency (or the line's variant) beats one without;
//   an LCY price is converted at the document date's rate; no price = the item card's 上次直接成本 (Last Direct Cost).
// - 供应商发票折扣 (Vendor Invoice Discounts) by the pay-to vendor's 发票折扣代码, 计算发票折扣 on purchase documents, 采购和应付设置
//   (Purchases & Payables Setup: 折扣过账, 计算发票折扣). Separate discount posting: Dr 采购科目 / Cr 采购发票（行）折扣科目.
// - 商品参考 (Item References: 供应商 / 条码), 商品供应商目录 (Item Vendor Catalog), 商品变体 (Item Variants).
// Everything here is master data: older books have none of it (BcMaster.Pricing / Item.Variants null) and post exactly as before.

/// BC: Price Source Type (the purchase ones the prototype has).
public enum PriceSourceType { AllVendors, Vendor }

/// BC: Price Amount Type — a price list / line 定义 (Defines) 价格和折扣 (Any), 价格 (Price) or 折扣 (Discount).
public enum PriceAmountType { Any, Price, Discount }

/// BC: Price Status.
public enum PriceStatus { Draft, Active, Inactive }

/// BC: Item Reference Type (the two the prototype has).
public enum ItemRefType { Vendor, BarCode }

/// BC: Purchases & Payables Setup."Discount Posting".
public enum DiscountPosting { NoDiscounts, InvoiceDiscounts, LineDiscounts, AllDiscounts }

/// BC: Purchase Header."Invoice Discount Calculation" (none / % / amount) with "Invoice Discount Value".
public enum InvDiscCalc { None, Percent, Amount }

public static class PricingText
{
    public static string Text(this PriceSourceType t) => t == PriceSourceType.Vendor ? "供应商" : "所有供应商";
    public static string Key(this PriceSourceType t) => t == PriceSourceType.Vendor ? "vendor" : "allVendors";
    public static PriceSourceType ParseSource(string? s, string field) => s switch
    {
        "vendor" or "供应商" => PriceSourceType.Vendor,
        null or "" or "allVendors" or "所有供应商" => PriceSourceType.AllVendors,
        _ => throw new UiFieldException(field, $"来源类型看不懂：{s}（所有供应商 / 供应商）")
    };

    public static string Text(this PriceAmountType t) => t switch { PriceAmountType.Price => "价格", PriceAmountType.Discount => "折扣", _ => "价格和折扣" };
    public static PriceAmountType ParseAmountType(string? s, string field) => s switch
    {
        null or "" or "any" or "价格和折扣" => PriceAmountType.Any,
        "price" or "价格" => PriceAmountType.Price,
        "discount" or "折扣" => PriceAmountType.Discount,
        _ => throw new UiFieldException(field, $"定义看不懂：{s}（价格和折扣 / 价格 / 折扣）")
    };

    public static string Text(this PriceStatus s) => s switch { PriceStatus.Active => "有效", PriceStatus.Inactive => "无效", _ => "草稿" };
    public static PriceStatus ParseStatus(string? s, string field) => s switch
    {
        null or "" or "draft" or "草稿" => PriceStatus.Draft,
        "active" or "有效" => PriceStatus.Active,
        "inactive" or "无效" => PriceStatus.Inactive,
        _ => throw new UiFieldException(field, $"状态看不懂：{s}（草稿 / 有效 / 无效）")
    };

    public static string Text(this ItemRefType t) => t == ItemRefType.BarCode ? "条码" : "供应商";
    public static ItemRefType ParseRefType(string? s, string field) => s switch
    {
        null or "" or "vendor" or "供应商" => ItemRefType.Vendor,
        "barCode" or "barcode" or "条码" => ItemRefType.BarCode,
        _ => throw new UiFieldException(field, $"参考类型看不懂：{s}（供应商 / 条码）")
    };

    public static string Text(this DiscountPosting p) => p switch
    {
        DiscountPosting.InvoiceDiscounts => "发票折扣", DiscountPosting.LineDiscounts => "行折扣", DiscountPosting.AllDiscounts => "所有折扣", _ => "无折扣"
    };
    public static DiscountPosting ParseDiscountPosting(string? s, string field) => s switch
    {
        null or "" or "noDiscounts" or "无折扣" => DiscountPosting.NoDiscounts,
        "invoiceDiscounts" or "发票折扣" => DiscountPosting.InvoiceDiscounts,
        "lineDiscounts" or "行折扣" => DiscountPosting.LineDiscounts,
        "allDiscounts" or "所有折扣" => DiscountPosting.AllDiscounts,
        _ => throw new UiFieldException(field, $"折扣过账看不懂：{s}（无折扣 / 发票折扣 / 行折扣 / 所有折扣）")
    };
}

/// 价格列表 (Price List Header), price type 采购 (Purchase).
public class PriceListHeader
{
    public string Code { get; set; } = "";
    public string Description { get; set; } = "";
    public PriceSourceType SourceType { get; set; }
    /// 分配给编号 (Assign-to No.): the vendor no. when the source type is 供应商.
    public string SourceNo { get; set; } = "";
    public string CurrencyCode { get; set; } = "";
    public DateTime? StartingDate { get; set; }
    public DateTime? EndingDate { get; set; }
    public PriceStatus Status { get; set; }
    /// 定义 (Defines / Amount Type): what the lines may hold.
    public PriceAmountType AmountType { get; set; }
    /// 允许更新默认值 (Allow Updating Defaults): lines may have their own source, currency and dates; otherwise they follow the header.
    public bool AllowUpdatingDefaults { get; set; }
    public List<PriceListLine> Lines { get; set; } = new();
}

/// 价格列表行 (Price List Line), asset type 商品 (Item).
public class PriceListLine
{
    public int LineNo { get; set; }
    public PriceSourceType SourceType { get; set; }
    public string SourceNo { get; set; } = "";
    /// 产品编号 (Product No. / Asset No.): the item no.
    public string ItemNo { get; set; } = "";
    public string VariantCode { get; set; } = "";
    /// 计量单位代码 (Unit of Measure Code): blank = per base unit.
    public string UnitOfMeasure { get; set; } = "";
    public decimal MinimumQuantity { get; set; }
    public DateTime? StartingDate { get; set; }
    public DateTime? EndingDate { get; set; }
    public string CurrencyCode { get; set; } = "";
    public decimal DirectUnitCost { get; set; }
    public decimal LineDiscountPct { get; set; }
    public PriceAmountType AmountType { get; set; }
}

/// 供应商发票折扣 (Vendor Invoice Disc.): one row per 发票折扣代码, 币种 and 最小金额.
public class VendorInvoiceDisc
{
    /// Row id (the prototype's key for the desktop's writes).
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string CurrencyCode { get; set; } = "";
    public decimal MinimumAmount { get; set; }
    public decimal DiscountPct { get; set; }
    public decimal ServiceCharge { get; set; }
}

/// 商品变体 (Item Variant).
public class ItemVariant
{
    public string Code { get; set; } = "";
    public string Description { get; set; } = "";
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Blocked { get; set; }
}

/// 商品参考 (Item Reference).
public class ItemReference
{
    public int Id { get; set; }
    public string ItemNo { get; set; } = "";
    public string VariantCode { get; set; } = "";
    /// 计量单位 (Unit of Measure): blank = any unit of the item.
    public string UnitOfMeasure { get; set; } = "";
    public ItemRefType ReferenceType { get; set; }
    /// 参考类型编号 (Reference Type No.): the vendor no. of a 供应商 reference; blank for a 条码.
    public string ReferenceTypeNo { get; set; } = "";
    public string ReferenceNo { get; set; } = "";
    public string Description { get; set; } = "";
}

/// 商品供应商 (Item Vendor, the Item Vendor Catalog).
public class ItemVendor
{
    public int Id { get; set; }
    public string VendorNo { get; set; } = "";
    public string ItemNo { get; set; } = "";
    public string VariantCode { get; set; } = "";
    /// 提前期计算 (Lead Time Calculation), a date formula.
    public string LeadTimeCalculation { get; set; } = "";
    public string VendorItemNo { get; set; } = "";
}

/// 采购和应付设置 (Purchases & Payables Setup), the fields this part uses.
public class PurchPayablesSetup
{
    public DiscountPosting DiscountPosting { get; set; }
    /// 计算发票折扣 (Calc. Inv. Discount): documents get their invoice discount from the vendor's terms automatically.
    public bool CalcInvDiscount { get; set; }
}

/// What a company has of all this (BcMaster.Pricing; null in older books).
public class PurchPricingData
{
    public static readonly PurchPricingData Empty = new();
    public PurchPayablesSetup Setup { get; set; } = new();
    public List<PriceListHeader> PriceLists { get; set; } = new();
    public int PriceListSeq { get; set; }
    public List<VendorInvoiceDisc> VendorInvoiceDiscs { get; set; } = new();
    public List<ItemReference> ItemReferences { get; set; } = new();
    public List<ItemVendor> ItemVendors { get; set; } = new();
    public int LastId { get; set; }
    public int NextId() => ++LastId;
}

public partial class GlBook
{
    /// Read: the company's pricing data (an empty one in older books); edit: created on first change.
    public PurchPricingData Pp => M.Pricing ?? PurchPricingData.Empty;
    public PurchPricingData PpEdit() => M.Pricing ??= new();

    record PricingState(PurchPricingData? Pricing, List<List<ItemVariant>?> Variants);

    /// One change to pricing data / variants as a unit: if it throws, everything is as before.
    public T PricingUnit<T>(Func<T> f)
    {
        var mark = MarkNow();
        _depth++;
        try
        {
            var json = JsonSerializer.Serialize(new PricingState(M.Pricing, M.Items.Select(i => i.Variants).ToList()));
            OnUndo(() =>
            {
                var s = JsonSerializer.Deserialize<PricingState>(json)!;
                M.Pricing = s.Pricing;
                for (var i = 0; i < M.Items.Count && i < s.Variants.Count; i++) M.Items[i].Variants = s.Variants[i];
            });
            return f();
        }
        catch (ArgumentException) { Rollback(mark, true); throw; }
        finally { _depth--; if (_depth == 0) _undo.Clear(); }
    }

    // ================= 商品变体 (Item Variants) =================

    public static IReadOnlyList<ItemVariant> VariantsOf(Item i) => i.Variants ?? (IReadOnlyList<ItemVariant>)[];

    /// A variant code on a line: blank = none; else one of the item's variants, not blocked (BC: Variant Code validation).
    public static string? CheckVariant(Item item, string? code, string field)
    {
        if (string.IsNullOrWhiteSpace(code)) return null;
        var v = VariantsOf(item).FirstOrDefault(x => x.Code.Equals(code.Trim(), StringComparison.OrdinalIgnoreCase))
            ?? throw new UiFieldException(field, VariantsOf(item).Count == 0 ? $"商品 {item.No} {item.Name} 没有变体" : $"商品 {item.No} {item.Name} 没有变体「{code}」（有：{string.Join("、", VariantsOf(item).Select(x => x.Code))}）");
        if (v.Blocked) throw new UiFieldException(field, $"商品 {item.No} 的变体 {v.Code} 已冻结");
        return v.Code;
    }

    /// Posting: the line's variant must be one of the item's (the draft checked it; a variant deleted since is refused).
    void CheckPostedVariant(Item item, GlLine l)
    {
        if (l.VariantCode == null) return;
        if (VariantsOf(item).All(v => v.Code != l.VariantCode)) throw new ArgumentException($"商品 {item.Name} 没有变体 {l.VariantCode}");
    }

    /// Where a variant is used (BC refuses to delete or rename a variant with entries or document lines).
    public string? VariantInUse(Item item, string code)
    {
        bool Is(string? c) => c != null && c.Equals(code, StringComparison.OrdinalIgnoreCase);
        if (Iles.FirstOrDefault(e => e.ItemId == item.Id && Is(e.VariantCode)) is { } e) return $"商品分类账分录 {e.No}（{e.DocNo}）";
        if (PurchDrafts.FirstOrDefault(d => d.Lines.Any(l => l.Type == PurchLineType.Item && l.No == item.No && Is(l.VariantCode))) is { } pd) return $"{pd.Type.Text()} {pd.No}";
        if (ItemJnlBatches.FirstOrDefault(b => b.Lines.Any(l => l.ItemId == item.Id && Is(l.VariantCode))) is { } b) return $"{b.Template.Origin()}批 {b.Name}";
        if (TransferOrders.FirstOrDefault(t => t.Lines.Any(l => l.ItemId == item.Id && Is(l.VariantCode))) is { } t) return $"调拨单 {t.No}";
        if (Pp.PriceLists.FirstOrDefault(h => h.Lines.Any(l => l.ItemNo == item.No && Is(l.VariantCode))) is { } h) return $"价格列表 {h.Code}";
        if (Pp.ItemReferences.Any(r => r.ItemNo == item.No && Is(r.VariantCode))) return "商品参考";
        if (Pp.ItemVendors.Any(r => r.ItemNo == item.No && Is(r.VariantCode))) return "商品供应商目录";
        return null;
    }

    public ItemVariant AddVariant(Item item, string? code)
    {
        code = code?.Trim();
        if (string.IsNullOrEmpty(code))
        {
            var n = 1;
            while (VariantsOf(item).Any(v => v.Code == $"NEW{n}")) n++;
            code = $"NEW{n}";
        }
        if (code.Length > 10) throw new UiFieldException("code", "变体代码最多 10 个字符（BC：Code[10]）");
        if (VariantsOf(item).Any(v => v.Code.Equals(code, StringComparison.OrdinalIgnoreCase))) throw new UiFieldException("code", $"商品 {item.Name} 已有变体 {code}");
        var x = new ItemVariant { Code = code.ToUpperInvariant(), Description = item.Name };
        (item.Variants ??= new()).Add(x);
        M.Log("商品变体", $"{item.No} {x.Code}", "代码", null, x.Code, "新增");
        return x;
    }

    public void SetVariant(Item item, ItemVariant v, string k, System.Text.Json.Nodes.JsonObject? values)
    {
        switch (k)
        {
            case "code":
                var code = (values.Str(k) ?? "").ToUpperInvariant();
                if (code == "") throw new UiFieldException(k, "代码不能为空");
                if (code == v.Code) break;
                if (code.Length > 10) throw new UiFieldException(k, "变体代码最多 10 个字符（BC：Code[10]）");
                if (VariantsOf(item).Any(x => x != v && x.Code == code)) throw new UiFieldException(k, $"商品 {item.Name} 已有变体 {code}");
                if (VariantInUse(item, v.Code) is { } where) throw new UiFieldException(k, $"变体 {v.Code} 已用在 {where} 上，不能改代码");
                M.Log("商品变体", $"{item.No} {v.Code}", "代码", v.Code, code);
                v.Code = code;
                break;
            case "description":
                M.Log("商品变体", $"{item.No} {v.Code}", "说明", v.Description, values.Str(k) ?? "");
                v.Description = values.Str(k) ?? "";
                break;
            case "blocked":
                var b = values.Bool(k) ?? false;
                M.Log("商品变体", $"{item.No} {v.Code}", "已冻结", v.Blocked ? "是" : "否", b ? "是" : "否");
                v.Blocked = b;
                break;
            case "itemNo": case "inventory": case "inventoryValue": case "qtyOnPurchOrder": break;
            default: throw new UiFieldException(k, $"这一列不能改：{k}");
        }
    }

    public void DeleteVariant(Item item, ItemVariant v)
    {
        if (VariantInUse(item, v.Code) is { } where) throw new ArgumentException($"变体 {v.Code} 已用在 {where} 上，不能删除（BC：有分录或单据行的变体不能删除）");
        item.Variants!.Remove(v);
        if (item.Variants.Count == 0) item.Variants = null;
        M.Log("商品变体", $"{item.No} {v.Code}", "代码", v.Code, null, "删除");
    }

    /// Inventory and value of an item per variant ("" = no variant), from the item ledger and value entries.
    public Dictionary<string, (decimal Qty, decimal Value)> InventoryByVariant(Item item, int? locationId = null)
    {
        var res = new Dictionary<string, (decimal Qty, decimal Value)>();
        var iles = ItemIles(item.Id).Where(e => locationId == null || e.LocationId == locationId).ToList();
        var byNo = iles.ToDictionary(e => e.No);
        foreach (var e in iles) { var k = e.VariantCode ?? ""; var x = res.GetValueOrDefault(k); res[k] = (x.Qty + e.Qty, x.Value); }
        foreach (var v in Values.Where(v => v.ItemId == item.Id && byNo.ContainsKey(v.IleNo)))
        {
            var k = byNo[v.IleNo].VariantCode ?? "";
            var x = res.GetValueOrDefault(k); res[k] = (x.Qty, x.Value + v.Amount);
        }
        return res;
    }

    /// Cost units of the replay (GlBook.Replay): an item's entries, split by variant when any entry has one (BC's cost key is
    /// item + variant + location; the prototype's FIFO layers are per location already, average pools per inventory account).
    /// An item without variants is one unit holding all its entries, exactly as before variants.
    static IEnumerable<IEnumerable<Ile>> VariantUnits(IEnumerable<Ile> g)
    {
        var list = g as IReadOnlyCollection<Ile> ?? g.ToList();
        if (list.All(e => e.VariantCode == null)) { yield return list; yield break; }
        foreach (var grp in list.GroupBy(e => e.VariantCode ?? "")) yield return grp.ToList();
    }

    /// The revaluations of one cost unit (all of them when the item has no variants).
    List<ValueEntry>? RevalsOfUnit(List<ValueEntry>? revals, IEnumerable<Ile> unit)
    {
        if (revals == null) return null;
        var first = unit.FirstOrDefault();
        if (first == null || !(_byItem.GetValueOrDefault(first.ItemId)?.Any(e => e.VariantCode != null) ?? false)) return revals;
        return revals.Where(v => Iles[v.IleNo - 1].VariantCode == first.VariantCode).ToList();
    }

    // ================= 价格列表 (Price Lists) =================

    public PriceListHeader PriceList(string? code) => Pp.PriceLists.FirstOrDefault(h => h.Code.Equals(code ?? "", StringComparison.OrdinalIgnoreCase))
        ?? throw new UiFieldException("code", $"找不到价格列表：{code}");

    /// 新建: the next number of the purchase price list series (BC: Purchases & Payables Setup → Price List Nos., S-PRC / P-PRC).
    public PriceListHeader NewPriceList()
    {
        var p = PpEdit();
        string code;
        do code = $"P{++p.PriceListSeq:00000}"; while (p.PriceLists.Any(h => h.Code == code));
        var h = new PriceListHeader { Code = code, Status = PriceStatus.Draft };
        p.PriceLists.Add(h);
        M.Log("价格列表", code, "代码", null, code, "新增");
        return h;
    }

    Contact VendorByVendNo(string no, string field) =>
        M.Contacts.FirstOrDefault(c => c.IsVendor && (c.Vend.No.Equals(no, StringComparison.OrdinalIgnoreCase) || c.Name == no))
        ?? throw new UiFieldException(field, $"找不到供应商：{no}");

    string CurrencyOrBlank(string? s, string field)
    {
        s = s?.Trim() ?? "";
        if (s == "" || s == Company.Currency) return "";
        Cur(s);
        return M.Currencies.First(c => c.Code.Equals(s, StringComparison.OrdinalIgnoreCase)).Code;
    }

    static void CheckEditable(PriceListHeader h, string k)
    {
        if (h.Status == PriceStatus.Active && k is not ("status" or "description" or "endingDate"))
            throw new UiFieldException(k, $"价格列表 {h.Code} 是「有效」：先把状态改回「草稿」再改（BC 默认不允许编辑有效的价格列表）");
    }

    /// A header field; the lines follow the header's source, currency and dates unless 允许更新默认值 (BC).
    public void SetPriceListField(PriceListHeader h, string k, System.Text.Json.Nodes.JsonObject? v)
    {
        string S() => v.Str(k) ?? "";
        if (k is not ("code" or "lines")) CheckEditable(h, k);
        string old;
        switch (k)
        {
            case "description": old = h.Description; h.Description = S(); break;
            case "sourceType":
                old = h.SourceType.Text();
                h.SourceType = PricingText.ParseSource(S(), k);
                if (h.SourceType == PriceSourceType.AllVendors) h.SourceNo = "";
                break;
            case "sourceNo":
                old = h.SourceNo;
                if (S() == "") { h.SourceNo = ""; break; }
                h.SourceNo = VendorByVendNo(S(), k).Vend.No;
                h.SourceType = PriceSourceType.Vendor;
                break;
            case "currencyCode": old = h.CurrencyCode; h.CurrencyCode = CurrencyOrBlank(S(), k); break;
            case "startingDate": old = h.StartingDate?.ToString("yyyy-MM-dd") ?? ""; h.StartingDate = v.Date(k); break;
            case "endingDate": old = h.EndingDate?.ToString("yyyy-MM-dd") ?? ""; h.EndingDate = v.Date(k); break;
            case "amountType":
                old = h.AmountType.Text();
                h.AmountType = PricingText.ParseAmountType(S(), k);
                if (h.AmountType != PriceAmountType.Any)
                    foreach (var l in h.Lines) l.AmountType = h.AmountType;
                break;
            case "allowUpdatingDefaults": old = h.AllowUpdatingDefaults ? "是" : "否"; h.AllowUpdatingDefaults = v.Bool(k) ?? false; break;
            case "status":
                old = h.Status.Text();
                var st = PricingText.ParseStatus(S(), k);
                if (st == PriceStatus.Active) CheckActivate(h);
                h.Status = st;
                break;
            case "code": case "lines": case "linesCount": case "sourceName": return;
            default: throw new UiFieldException(k, $"字段 {k} 不能在这里修改");
        }
        if (h.EndingDate != null && h.StartingDate != null && h.EndingDate < h.StartingDate) throw new UiFieldException(k, "结束日期不能早于开始日期");
        if (!h.AllowUpdatingDefaults) foreach (var l in h.Lines) CopyHeaderDefaults(h, l);
        M.Log("价格列表", h.Code, k, old, v.Str(k));
    }

    static void CopyHeaderDefaults(PriceListHeader h, PriceListLine l)
    {
        l.SourceType = h.SourceType; l.SourceNo = h.SourceNo; l.CurrencyCode = h.CurrencyCode;
        l.StartingDate = h.StartingDate; l.EndingDate = h.EndingDate;
    }

    /// BC (Price List Management.ActivateDraftLines): the header needs its source; every line needs a product.
    void CheckActivate(PriceListHeader h)
    {
        if (h.SourceType == PriceSourceType.Vendor && h.SourceNo == "") throw new UiFieldException("sourceNo", "来源类型是「供应商」：请填分配给编号（供应商编号）");
        foreach (var l in h.Lines)
        {
            if (l.ItemNo == "") throw new UiFieldException("status", $"第 {l.LineNo} 行没有产品编号：填上或删掉这一行再改成「有效」");
            if (l.SourceType == PriceSourceType.Vendor && l.SourceNo == "") throw new UiFieldException("status", $"第 {l.LineNo} 行来源类型是「供应商」但没有编号");
        }
    }

    public PriceListLine NewPriceListLine(PriceListHeader h)
    {
        CheckEditable(h, "lines");
        var l = new PriceListLine
        {
            LineNo = (h.Lines.Select(x => x.LineNo).DefaultIfEmpty(0).Max() / 10000 + 1) * 10000,
            AmountType = h.AmountType
        };
        CopyHeaderDefaults(h, l);
        h.Lines.Add(l);
        return l;
    }

    public void SetPriceListLine(PriceListHeader h, PriceListLine l, string k, System.Text.Json.Nodes.JsonObject? v)
    {
        CheckEditable(h, k);
        string S() => v.Str(k) ?? "";
        decimal N() => v.Dec(k) ?? 0;
        void Default(string what)
        {
            if (!h.AllowUpdatingDefaults) throw new UiFieldException(k, $"价格列表 {h.Code} 没有勾「允许更新默认值」：行上的{what}跟着表头（BC：Allow Updating Defaults）");
        }
        Item ItemOf() => l.ItemNo == "" ? throw new UiFieldException(k, "先填产品编号") : GlOps.FindItem(M, l.ItemNo);
        switch (k)
        {
            case "assetType": if (S() is not ("" or "商品" or "item")) throw new UiFieldException(k, "本原型的采购价格只有资产类型「商品」"); break;
            case "productNo":
            case "itemNo":
                if (S() == "") { l.ItemNo = ""; l.VariantCode = ""; l.UnitOfMeasure = ""; break; }
                var it = GlOps.FindItem(M, S());
                if (l.ItemNo != it.No) { l.VariantCode = ""; l.UnitOfMeasure = it.PurchUom; }
                l.ItemNo = it.No;
                break;
            case "variantCode": l.VariantCode = CheckVariant(ItemOf(), S(), k) ?? ""; break;
            case "unitOfMeasureCode": l.UnitOfMeasure = S() == "" ? "" : ItemOf().UomOf(S(), k).Code; break;
            case "minimumQuantity":
                if (N() < 0) throw new UiFieldException(k, "最小数量不能是负数");
                l.MinimumQuantity = N();
                break;
            case "directUnitCost":
                if (l.AmountType == PriceAmountType.Discount) throw new UiFieldException(k, "这一行定义的是「折扣」，没有直接单位成本");
                if (N() < 0) throw new UiFieldException(k, "直接单位成本不能是负数");
                l.DirectUnitCost = N();
                break;
            case "lineDiscountPercent":
                if (l.AmountType == PriceAmountType.Price) throw new UiFieldException(k, "这一行定义的是「价格」，没有行折扣 %");
                if (N() is < 0 or > 100) throw new UiFieldException(k, "行折扣 % 要在 0 ~ 100");
                l.LineDiscountPct = N();
                break;
            case "amountType":
                var at = PricingText.ParseAmountType(S(), k);
                if (h.AmountType != PriceAmountType.Any && at != h.AmountType) throw new UiFieldException(k, $"价格列表定义的是「{h.AmountType.Text()}」，行也只能是它");
                l.AmountType = at;
                if (at == PriceAmountType.Price) l.LineDiscountPct = 0;
                if (at == PriceAmountType.Discount) l.DirectUnitCost = 0;
                break;
            case "sourceType":
                Default("来源");
                l.SourceType = PricingText.ParseSource(S(), k);
                if (l.SourceType == PriceSourceType.AllVendors) l.SourceNo = "";
                break;
            case "sourceNo":
                Default("来源");
                if (S() == "") { l.SourceNo = ""; break; }
                l.SourceNo = VendorByVendNo(S(), k).Vend.No; l.SourceType = PriceSourceType.Vendor;
                break;
            case "currencyCode": Default("币种"); l.CurrencyCode = CurrencyOrBlank(S(), k); break;
            case "startingDate": Default("日期"); l.StartingDate = v.Date(k); break;
            case "endingDate": Default("日期"); l.EndingDate = v.Date(k); break;
            case "lineNo": case "description": case "priceListCode": case "status": case "sourceName": case "label": break;
            default: throw new UiFieldException(k, $"行字段 {k} 不能在这里修改");
        }
        if (l.EndingDate != null && l.StartingDate != null && l.EndingDate < l.StartingDate) throw new UiFieldException(k, "结束日期不能早于开始日期");
    }

    public void DeletePriceList(PriceListHeader h)
    {
        if (h.Status == PriceStatus.Active) throw new ArgumentException($"价格列表 {h.Code} 是「有效」：先改成「无效」或「草稿」再删除");
        Pp.PriceLists.Remove(h);
        M.Log("价格列表", h.Code, "代码", h.Code, null, "删除");
    }

    // ---------- the best price (BC: Price Calculation - V16, purchase line) ----------

    /// The document date of the price (BC PurchaseLinePrice.GetDocumentDate): invoices / credit memos the posting date, else the order date.
    static DateTime PriceDate(PurchDraft d) => d.Type is PurchDocType.Invoice or PurchDocType.CreditMemo ? d.PostingDate : d.OrderDate;

    public record PriceFound(decimal Cost, decimal Discount, string PriceFrom, string DiscountFrom);

    /// The valid lines for an item on a purchase line: active price lists, all vendors or the buy-from vendor, the document's currency
    /// or none, the date within the line's dates, the variant or none, the unit or none, minimum quantity ≤ the line's quantity.
    public List<(PriceListHeader H, PriceListLine L)> ValidPriceLines(string vendorNo, Item item, string? variant, string uom, decimal qty, string currency, DateTime date) =>
        Pp.PriceLists.Where(h => h.Status == PriceStatus.Active).SelectMany(h => h.Lines.Select(l => (H: h, L: l)))
            .Where(x => x.L.ItemNo == item.No
                && (x.L.SourceType == PriceSourceType.AllVendors || x.L.SourceNo.Equals(vendorNo, StringComparison.OrdinalIgnoreCase))
                && (x.L.CurrencyCode == "" || x.L.CurrencyCode == currency)
                && (x.L.StartingDate == null || x.L.StartingDate <= date) && (x.L.EndingDate == null || x.L.EndingDate >= date)
                && (x.L.VariantCode == "" || x.L.VariantCode == (variant ?? ""))
                && (x.L.UnitOfMeasure == "" || x.L.UnitOfMeasure.Equals(uom, StringComparison.OrdinalIgnoreCase))
                && x.L.MinimumQuantity <= qty)
            .ToList();

    /// Best cost and discount for the line (null when the line is not priced: not an item, or already posted from).
    public PriceFound? FindPurchPrice(PurchDraft d, PurchDraftLine l)
    {
        if (l.Type != PurchLineType.Item || l.No == "") return null;
        var item = GlOps.FindItem(M, l.No);
        var vendor = M.ContactById(d.VendorId);
        var date = PriceDate(d);
        var uom = l.Uom == "" ? item.Unit : l.Uom;
        var cands = ValidPriceLines(vendor?.Vend.No ?? "", item, l.VariantCode, uom, l.Quantity, d.Currency, date);
        var rate = d.Currency == "" ? 1 : RateAt(d.Currency, date);
        // The amount in the line's unit and the document's currency (BC: ConvertAmountByUnitOfMeasure, ConvertAmountByCurrency).
        decimal Conv(PriceListLine x)
        {
            var a = x.DirectUnitCost;
            if (x.UnitOfMeasure == "") a *= l.QtyPerUom;
            if (x.CurrencyCode == "" && d.Currency != "") a /= rate;
            return Math.Round(a, 5, MidpointRounding.AwayFromZero);
        }
        // BC: a line with the currency (or the variant) improves on one without; one without degrades a best line that has it.
        static bool Improved(PriceListLine x, PriceListLine? best) => best != null && (x.CurrencyCode != "" && best.CurrencyCode == "" || x.VariantCode != "" && best.VariantCode == "");
        static bool Degraded(PriceListLine x, PriceListLine? best) => best != null && (x.CurrencyCode == "" && best.CurrencyCode != "" || x.VariantCode == "" && best.VariantCode != "");
        PriceListLine? bestP = null, bestD = null;
        PriceListHeader? hp = null, hd = null;
        decimal cost = 0;
        foreach (var (h, x) in cands.Where(c => c.L.AmountType != PriceAmountType.Discount))
        {
            if (!Improved(x, bestP) && Degraded(x, bestP)) continue;
            var c = Conv(x);
            if (bestP == null || Improved(x, bestP) || c < cost) { bestP = x; hp = h; cost = c; }
        }
        foreach (var (h, x) in cands.Where(c => c.L.AmountType != PriceAmountType.Price))
        {
            if (!Improved(x, bestD) && Degraded(x, bestD)) continue;
            if (bestD == null || Improved(x, bestD) || x.LineDiscountPct > bestD.LineDiscountPct) { bestD = x; hd = h; }
        }
        string from;
        if (bestP == null)
        {
            // No price: the item card's 上次直接成本 (Last Direct Cost, per base unit, LCY) in the line's unit and currency.
            var ldc = LastDirectCost(item) * l.QtyPerUom;
            cost = Math.Round(d.Currency == "" ? ldc : ldc / rate, 5, MidpointRounding.AwayFromZero);
            from = "商品卡片的上次直接成本";
        }
        else from = $"价格列表 {hp!.Code} 第 {bestP.LineNo} 行";
        return new(cost, bestD?.LineDiscountPct ?? 0, from, bestD == null ? "无" : $"价格列表 {hd!.Code} 第 {bestD.LineNo} 行");
    }

    /// BC (Purchase Line: No., Quantity, Unit of Measure Code, Variant Code, Order Date, Currency Code → ApplyPrice / ApplyDiscount):
    /// the line gets the best cost and discount. Lines that posted something, lines from a blanket order and return lines applied to
    /// an item entry keep their cost.
    public void ApplyPurchPrice(PurchDraft d, PurchDraftLine l)
    {
        if (l.QtyReceived != 0 || l.QtyInvoiced != 0 || l.ReturnQtyShipped != 0 || l.PrepmtAmtInv != 0 || l.BlanketOrderNo != "" || l.ApplToItemEntry != 0) return;
        if (FindPurchPrice(d, l) is not { } p) return;
        l.DirectUnitCost = p.Cost;
        l.LineDiscountPct = p.Discount;
    }

    /// Order date / posting date / currency changed on the header: every line is priced again.
    public void RepriceLines(PurchDraft d)
    {
        foreach (var l in d.Lines) ApplyPurchPrice(d, l);
        RedistributeInvDisc(d);
    }

    // ================= 发票折扣 (Invoice Discount) =================

    /// Lines that take part in the invoice discount (BC: Allow Invoice Disc.; the service charge line itself does not).
    static bool InvDiscLine(PurchDraftLine l) => !l.SystemCreated && l.No != "" && l.AllowInvDisc != false;

    /// 发票折扣基数: the line amounts of the lines that allow invoice discount.
    public decimal InvDiscBase(PurchDraft d) => d.Lines.Where(InvDiscLine).Sum(l => LineAmount(d, l));

    /// Spread an invoice discount amount over the lines by line amount (BC: PurchLine.UpdateInvoiceDiscount / CalcInvDiscToInvoice):
    /// each line its share, rounded, the last line the rest.
    void DistributeInvDisc(PurchDraft d, decimal total)
    {
        var lines = d.Lines.Where(InvDiscLine).Where(l => LineAmount(d, l) != 0).ToList();
        foreach (var l in d.Lines.Where(l => !lines.Contains(l))) l.InvDiscAmount = l.InvDiscInvoiced;
        var baseAmt = lines.Sum(l => LineAmount(d, l));
        if (total != 0 && baseAmt == 0) throw new UiFieldException("invDiscountAmount", "没有可以给发票折扣的行");
        if (Math.Abs(total) > Math.Abs(baseAmt)) throw new UiFieldException("invDiscountAmount", $"发票折扣金额 {total:N2} 不能大于发票折扣基数 {baseAmt:N2}");
        var dec = DecimalsOf(d.Currency);
        decimal left = total;
        for (var i = 0; i < lines.Count; i++)
        {
            var part = i == lines.Count - 1 ? left : Money.Round(total * LineAmount(d, lines[i]) / baseAmt, dec);
            lines[i].InvDiscAmount = part;
            left -= part;
        }
    }

    /// After lines changed (BC: the subform redistributes the invoice discount): % again on the new base, an amount spread again,
    /// or, with 计算发票折扣 in the setup and nothing entered by hand, the vendor's terms again.
    public void RedistributeInvDisc(PurchDraft d)
    {
        // A document that invoiced already keeps its discount (the invoices took their shares).
        if (d.Lines.Any(l => l.QtyInvoiced != 0)) return;
        switch (d.InvDiscCalc)
        {
            case InvDiscCalc.Percent: DistributeInvDisc(d, Money.Round(InvDiscBase(d) * d.InvDiscValue / 100, DecimalsOf(d.Currency))); break;
            case InvDiscCalc.Amount: DistributeInvDisc(d, Math.Min(d.InvDiscValue, InvDiscBase(d))); break;
            default:
                if (Pp.Setup.CalcInvDiscount && d.VendorId != 0) CalcInvDiscount(d);
                break;
        }
    }

    /// 发票折扣金额 entered by hand (BC: Invoice Discount Amount on the document totals): the calculation becomes 金额.
    public void SetInvDiscountAmount(PurchDraft d, decimal amount)
    {
        if (amount < 0) throw new UiFieldException("invDiscountAmount", "发票折扣金额不能是负数");
        if (d.Lines.Any(l => l.QtyInvoiced != 0)) throw new UiFieldException("invDiscountAmount", "单据已经开过票，不能再改发票折扣");
        DistributeInvDisc(d, amount);
        d.InvDiscCalc = amount == 0 ? null : InvDiscCalc.Amount;
        d.InvDiscValue = amount;
    }

    /// The vendor's invoice discount terms for a base amount (BC Vendor Invoice Disc.GetRec): rows of the code in the document's currency
    /// with the highest minimum amount not above the base; with none in the currency, the LCY rows converted at the document date's rate.
    public (decimal Pct, decimal ServiceCharge, VendorInvoiceDisc? Row) VendorInvDiscFor(string code, string currency, decimal baseAmt, DateTime date)
    {
        var rows = Pp.VendorInvoiceDiscs.Where(x => x.Code.Equals(code, StringComparison.OrdinalIgnoreCase)).ToList();
        var cur = rows.Where(x => x.CurrencyCode == currency).ToList();
        if (cur.Count > 0 || currency == "")
        {
            var r = cur.Where(x => x.MinimumAmount <= baseAmt).OrderByDescending(x => x.MinimumAmount).FirstOrDefault();
            return (r?.DiscountPct ?? 0, r?.ServiceCharge ?? 0, r);
        }
        var rate = RateAt(currency, date);
        var dec = DecimalsOf(currency);
        var lcy = rows.Where(x => x.CurrencyCode == "" && Money.Round(x.MinimumAmount / rate, dec) <= baseAmt).OrderByDescending(x => x.MinimumAmount).FirstOrDefault();
        return (lcy?.DiscountPct ?? 0, lcy == null ? 0 : Money.Round(lcy.ServiceCharge / rate, dec), lcy);
    }

    /// 计算发票折扣 (Calculate Invoice Discount, BC codeunit Purch.-Calc.Discount): base = the lines that allow invoice discount; the
    /// pay-to vendor's 发票折扣代码 gives the discount % and service charge; the discount is spread over the lines, the service charge
    /// is a system-created G/L account line (the vendor posting group's 服务费科目). Returns what it did.
    public string CalcInvDiscount(PurchDraft d)
    {
        var vendor = PayToOf(d);
        d.Lines.RemoveAll(l => l.SystemCreated && l.QtyInvoiced == 0);
        var baseAmt = InvDiscBase(d);
        var code = vendor.Vend.InvoiceDiscCode;
        var (pct, svc, row) = code == "" ? (0m, 0m, null) : VendorInvDiscFor(code, d.Currency, baseAmt, PriceDate(d));
        DistributeInvDisc(d, Money.Round(baseAmt * pct / 100, DecimalsOf(d.Currency)));
        d.InvDiscCalc = pct == 0 ? null : InvDiscCalc.Percent;
        d.InvDiscValue = pct;
        if (svc != 0)
        {
            var g = M.VendorGroups.FirstOrDefault(x => x.Code == vendor.VendorGroup) ?? throw new ArgumentException($"{vendor.Name} 没有供应商过账组");
            if (g.ServiceChargeAccId == 0) throw new ArgumentException($"供应商过账组 {g.Code} 没有填服务费科目（BC：Service Charge Acc.），不能加服务费 {svc:N2}");
            var l = NewDraftLine(d);
            l.Type = PurchLineType.GlAccount; l.No = M.Code(g.ServiceChargeAccId)!; l.Description = $"服务费（发票折扣代码 {code}）";
            l.VatProd = d.Lines.FirstOrDefault(x => x.VatProd != "")?.VatProd ?? "";
            l.SystemCreated = true; l.AllowInvDisc = false;
            l.Quantity = 1; l.DirectUnitCost = svc;
            SetQuantity(d, l, 1);
        }
        return code == "" ? $"付款供应商 {vendor.Name} 没有发票折扣代码：发票折扣为 0"
            : row == null ? $"发票折扣代码 {code} 没有适用的条件（基数 {baseAmt:N2}）：发票折扣为 0"
            : $"发票折扣：基数 {baseAmt:N2} × {pct:0.##}% = {d.Lines.Sum(l => l.InvDiscAmount):N2}（发票折扣代码 {code}，最小金额 {row.MinimumAmount:N2}{(row.CurrencyCode == "" ? "" : " " + row.CurrencyCode)}）" + (svc != 0 ? $"；服务费 {svc:N2}" : "");
    }

    /// Before release and posting: with 计算发票折扣 in the setup the discount is worked out again (BC: Purch.-Post / Release check
    /// PurchSetup."Calc. Inv. Discount"), unless the user entered an amount or the document invoiced already.
    public void AutoInvDisc(PurchDraft d)
    {
        if (!Pp.Setup.CalcInvDiscount || d.InvDiscCalc == InvDiscCalc.Amount || d.Lines.Any(l => l.QtyInvoiced != 0) || d.VendorId == 0) return;
        CalcInvDiscount(d);
    }

    /// A draft line posted as several document lines (lots / serials, receipts): the invoice discount spread over them by quantity.
    static void SplitInvDisc(List<GlLine> lines, int from, decimal total, int decimals)
    {
        var parts = lines.Skip(from).Where(x => x.InvDiscAmount != null).ToList();
        if (parts.Count < 2 || total == 0) return;
        var sum = parts.Sum(x => Math.Abs(x.PriceQty));
        decimal left = total;
        for (var i = 0; i < parts.Count; i++)
        {
            var share = i == parts.Count - 1 ? left : sum == 0 ? 0 : Money.Round(total * Math.Abs(parts[i].PriceQty) / sum, decimals);
            parts[i].InvDiscAmount = share; left -= share;
        }
    }

    /// The invoice discount a posting of q (in the line's unit) takes: the line's share, everything left with the last quantity.
    public static decimal InvDiscToPost(PurchDraftLine l, decimal q, int decimals)
    {
        if (l.InvDiscAmount == 0 || l.Quantity == 0) return 0;
        var left = l.InvDiscAmount - l.InvDiscInvoiced;
        return q == l.Quantity - l.QtyInvoiced ? left : Money.Round(l.InvDiscAmount * q / l.Quantity, decimals);
    }

    // ---------- separate discount posting (PostCore) ----------

    /// 折扣过账 (Discount Posting) in 采购和应付设置: with 发票折扣 / 行折扣 / 所有折扣 a purchase invoice (credit memo) line posts its
    /// discount on the general posting setup's 采购发票折扣科目 / 采购行折扣科目, the purchase account taking the amount before it
    /// (BC: Purch. Account gross, Purch. Inv. Disc. Account / Purch. Line Disc. Account credit). The prototype's inventory lines debit
    /// the inventory account directly (no purchase / direct cost applied pair), so the discount is a pair of its own: Dr 采购科目,
    /// Cr 折扣科目 (reversed on a credit memo). G/L account lines keep their discounts in the line amount (the prototype's accounts
    /// have no 一般产品过账组 to find a discount account by).
    void PostPurchDiscounts(GlDoc d, GlLine l, Item item, Contact? contact, bool fcy)
    {
        var mode = Pp.Setup.DiscountPosting;
        if (mode == DiscountPosting.NoDiscounts || l.PrepmtDeduction) return;
        if (l.ItemId == 0 && l.ChargeNo == null) return;
        var sign = d.Kind == GlKind.PurchaseInvoice ? 1 : -1;
        var dec = DecimalsOf(d.Currency);
        var inv = mode is DiscountPosting.InvoiceDiscounts or DiscountPosting.AllDiscounts ? l.InvDiscAmount ?? 0 : 0;
        var line = mode is DiscountPosting.LineDiscounts or DiscountPosting.AllDiscounts && l.DirectUnitCost is decimal duc
            ? Money.Round(Math.Abs(l.PriceQty) * duc, dec) - Money.Round(Math.Abs(l.PriceQty) * l.Price, dec) : 0;
        foreach (var (amtF, isInv) in new[] { (inv, true), (line, false) })
        {
            if (amtF == 0) continue;
            var lcy = fcy ? ToLcy(amtF, d.Rate) : amtF;
            var bus = contact?.GenBus ?? "";
            var row = M.GeneralRow(bus, item.GenProd);
            var acc = isInv ? row.PurchInvDiscAccountId : row.PurchLineDiscAccountId;
            var what = isInv ? "采购发票折扣" : "采购行折扣";
            if (acc == 0) throw new ArgumentException($"一般过账设置 {(bus == "" ? "（空）" : bus)} × {(item.GenProd == "" ? "（空）" : item.GenProd)} 没有填{what}科目（采购和应付设置的折扣过账是「{mode.Text()}」）");
            Gl(d, d.Date, M.Purchase(item, contact), sign * lcy, $"{item.Name} 采购（{what}前）", 0, item.Id, l);
            Gl(d, d.Date, new Cell(acc, $"一般过账设置 {(bus == "" ? "（空）" : bus)} × {item.GenProd} · {what}"), -sign * lcy, $"{item.Name} {what}", 0, item.Id, l);
        }
    }

    // ================= 商品参考 / 商品供应商目录 (Item References / Item Vendors) =================

    /// BC ItemReferenceMgt.ReferenceLookupPurchaseItem: the reference no. as the buy-from vendor's reference, else a bar code.
    public ItemReference? FindPurchReference(string vendorNo, string refNo)
    {
        var rs = Pp.ItemReferences.Where(r => r.ReferenceNo.Equals(refNo, StringComparison.OrdinalIgnoreCase)).ToList();
        return rs.FirstOrDefault(r => r.ReferenceType == ItemRefType.Vendor && r.ReferenceTypeNo.Equals(vendorNo, StringComparison.OrdinalIgnoreCase))
            ?? rs.FirstOrDefault(r => r.ReferenceType == ItemRefType.BarCode);
    }

    /// BC ItemReferenceMgt.EnterPurchaseItemReference: the vendor's reference for the item, variant and unit (else for any unit).
    public ItemReference? VendorReferenceFor(string vendorNo, string itemNo, string? variant, string uom)
    {
        var rs = Pp.ItemReferences.Where(r => r.ReferenceType == ItemRefType.Vendor && r.ReferenceTypeNo.Equals(vendorNo, StringComparison.OrdinalIgnoreCase)
            && r.ItemNo == itemNo && r.VariantCode == (variant ?? "")).ToList();
        return rs.FirstOrDefault(r => r.UnitOfMeasure.Equals(uom, StringComparison.OrdinalIgnoreCase)) ?? rs.FirstOrDefault(r => r.UnitOfMeasure == "");
    }

    /// 供应商商品编号 (Vendor Item No.) of a purchase line: the item vendor catalog (vendor, item, variant), else (no variant) its row
    /// without variant (BC Item Vendor.FindItemVendor).
    public string? VendorItemNoFor(string vendorNo, string itemNo, string? variant) =>
        (Pp.ItemVendors.FirstOrDefault(x => x.VendorNo == vendorNo && x.ItemNo == itemNo && x.VariantCode == (variant ?? ""))
         ?? Pp.ItemVendors.FirstOrDefault(x => x.VendorNo == vendorNo && x.ItemNo == itemNo && x.VariantCode == ""))?.VendorItemNo is { Length: > 0 } s ? s : null;

    /// The item reference fields of a purchase line after its item / variant / unit changed (BC: Purchase Line.UpdateItemReference).
    public void UpdateLineReference(PurchDraft d, PurchDraftLine l)
    {
        if (l.Type != PurchLineType.Item || l.No == "") { l.ItemRefNo = null; l.VendorItemNo = null; return; }
        var vendor = M.ContactById(d.VendorId);
        var item = GlOps.FindItem(M, l.No);
        var r = vendor == null ? null : VendorReferenceFor(vendor.Vend.No, item.No, l.VariantCode, l.Uom == "" ? item.Unit : l.Uom);
        l.ItemRefNo = r?.ReferenceNo;
        if (r != null && r.Description != "") l.Description = r.Description;
        l.VendorItemNo = vendor == null ? null : VendorItemNoFor(vendor.Vend.No, item.No, l.VariantCode);
    }

    /// 商品参考编号 entered on a purchase line (BC: Item Reference No. OnValidate): the reference gives the item, variant and unit;
    /// the line is then filled as for its item (and priced again).
    public void SetLineReference(PurchDraft d, PurchDraftLine l, string refNo)
    {
        if (refNo == "") { l.ItemRefNo = null; return; }
        var vendor = VendorOf(d);
        var r = FindPurchReference(vendor.Vend.No, refNo)
            ?? throw new UiFieldException("itemReferenceNo", $"找不到商品参考 {refNo}（供应商 {vendor.Vend.No} 的参考或条码）");
        if (l.Type != PurchLineType.Item) { if (l.No != "") throw new UiFieldException("itemReferenceNo", "只有商品行有商品参考编号"); l.Type = PurchLineType.Item; }
        if (l.No != r.ItemNo) SetLineNo(d, l, r.ItemNo);
        var item = GlOps.FindItem(M, r.ItemNo);
        l.VariantCode = r.VariantCode == "" ? null : CheckVariant(item, r.VariantCode, "itemReferenceNo");
        if (r.UnitOfMeasure != "") SetLineUom(d, l, r.UnitOfMeasure);
        l.ItemRefNo = r.ReferenceNo;
        if (r.Description != "") l.Description = r.Description;
        l.VendorItemNo = VendorItemNoFor(vendor.Vend.No, item.No, l.VariantCode);
    }

    public void CheckReference(ItemReference r, string field = "referenceNo")
    {
        var item = GlOps.FindItem(M, r.ItemNo);
        if (r.VariantCode != "") CheckVariant(item, r.VariantCode, "variantCode");
        if (r.UnitOfMeasure != "") item.UomOf(r.UnitOfMeasure, "unitOfMeasure");
        if (r.ReferenceType == ItemRefType.Vendor && r.ReferenceTypeNo != "") VendorByVendNo(r.ReferenceTypeNo, "referenceTypeNo");
        if (r.ReferenceType == ItemRefType.BarCode && r.ReferenceTypeNo != "") throw new UiFieldException("referenceTypeNo", "条码参考没有参考类型编号");
        if (Pp.ItemReferences.Any(x => x != r && x.ItemNo == r.ItemNo && x.VariantCode == r.VariantCode && x.UnitOfMeasure == r.UnitOfMeasure
                && x.ReferenceType == r.ReferenceType && x.ReferenceTypeNo == r.ReferenceTypeNo && x.ReferenceNo.Equals(r.ReferenceNo, StringComparison.OrdinalIgnoreCase)))
            throw new UiFieldException(field, $"商品 {r.ItemNo} 已有这个参考：{r.ReferenceType.Text()} {r.ReferenceTypeNo} {r.ReferenceNo}");
    }

    /// BC ItemVendor.OnInsert / OnModify / OnDelete (Item Reference Mgt.): the catalog's 供应商商品编号 is kept as a 供应商 item reference.
    public void SyncVendorReference(ItemVendor iv, string? oldVendorItemNo)
    {
        var p = PpEdit();
        var old = oldVendorItemNo is { Length: > 0 } o
            ? p.ItemReferences.FirstOrDefault(r => r.ReferenceType == ItemRefType.Vendor && r.ReferenceTypeNo == iv.VendorNo && r.ItemNo == iv.ItemNo && r.VariantCode == iv.VariantCode && r.ReferenceNo == o)
            : null;
        if (iv.VendorItemNo == "") { if (old != null) p.ItemReferences.Remove(old); return; }
        if (old != null) { old.ReferenceNo = iv.VendorItemNo; return; }
        if (p.ItemReferences.Any(r => r.ReferenceType == ItemRefType.Vendor && r.ReferenceTypeNo == iv.VendorNo && r.ItemNo == iv.ItemNo && r.VariantCode == iv.VariantCode && r.ReferenceNo == iv.VendorItemNo)) return;
        p.ItemReferences.Add(new ItemReference
        {
            Id = p.NextId(), ItemNo = iv.ItemNo, VariantCode = iv.VariantCode, ReferenceType = ItemRefType.Vendor, ReferenceTypeNo = iv.VendorNo, ReferenceNo = iv.VendorItemNo,
            Description = ""
        });
    }
}
