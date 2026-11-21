using System.Text.Json;
using System.Text.Json.Serialization;

namespace Ledgerline.Prototypes.GeneralLedger;

// 采购价格和折扣、商品参考、商品变体 (docs/ui-skeleton.md §8, §6), BC style:
// - 价格列表 (Price Lists, BC's current price experience, price type 采购): a header (来源类型 所有供应商 / 供应商, 币种, 日期, 状态,
//   定义 = 价格和折扣 / 价格 / 折扣) and lines (商品, 变体, 单位, 最小数量, 日期, 币种, 直接单位成本, 行折扣 %). Only 有效 (Active)
//   price lists are used. A purchase line gets the best price and the best discount the BC way (Price Calculation - V16):
//   lowest valid cost, highest valid discount; a line with the document's currency (or the line's variant) beats one without;
//   an LCY price is converted at the document date's rate; no price = the item card's 上次直接成本 (Last Direct Cost).
// - 供应商发票折扣 (Vendor Invoice Discounts) by the pay-to vendor's 发票折扣代码, 计算发票折扣 on purchase documents, 采购和应付设置
//   (Purchases & Payables Setup: 折扣过账, 计算发票折扣). Separate discount posting: Dr 采购科目 / Cr 采购发票（行）折扣科目.
// - 商品参考 (Item References: 供应商 / 条码), 商品供应商目录 (Item Vendor Catalog), 商品变体 (Item Variants).
// Everything here is master data: a company without any of it (empty BcMaster.Pricing / Item.Variants) posts as without the feature.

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

/// What a company has of all this (BcMaster.Pricing).
public class PurchPricingData
{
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
    /// The company's pricing data (PpEdit: the same, for a change).
    public PurchPricingData Pp => M.Pricing;
    public PurchPricingData PpEdit() => M.Pricing;

    record PricingState(PurchPricingData Pricing, List<List<ItemVariant>> Variants);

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
}
