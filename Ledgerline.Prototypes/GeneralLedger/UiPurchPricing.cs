using System.Text.Json.Nodes;

namespace Ledgerline.Prototypes.GeneralLedger;

/// Desktop sources, writes and actions of PurchPricing.cs (registered from UiWrite):
///   price-lists?status=                       采购价格列表 (Purchase Price Lists)
///   price-list?code=                          one price list: header and lines (Purchase Price List)
///   purchase-prices?item=&vendor=             采购价格 (Purchase Prices / Price List Line Review) from the item or vendor card
///   vendor-invoice-discs?code=                供应商发票折扣 (Vendor Invoice Discounts)
///   purchases-setup                           采购和应付设置: 折扣过账, 计算发票折扣 and the general posting setup's discount accounts
///   item-variants?item=                       商品变体 (Item Variants; also the 变体代码 lookups)
///   item-references?item=                     商品参考 (Item References)
///   item-vendors?item=&vendor=                商品供应商目录 (Item Vendor Catalog)
///   item-availability-by-variant?item=        商品可用量（按变体）(Item Availability by Variant)
///   purchase-line-references?no=             商品参考编号 lookup of a purchase line (the buy-from vendor's references and bar codes)
///   write price-list (key code), price-list-line (key lineNo, params code), vendor-invoice-disc (key id), purchases-setup,
///         purchases-setup-line (key genBus, genProd), item-variant (key code, params item), item-reference (key id, params item),
///         item-vendor (key id, params item / vendor)
///   run price-list-new, purchase-calc-inv-discount { no }
public static partial class UiData
{
    public static void RegisterPricing()
    {
        Sources["price-lists"] = PriceLists;
        Sources["price-list"] = (gl, q) => PriceListOut(gl, gl.PriceList(Str(q, "code")));
        Sources["purchase-prices"] = PurchasePrices;
        Sources["vendor-invoice-discs"] = VendorInvoiceDiscs;
        Sources["purchases-setup"] = (gl, q) => PurchasesSetupOut(gl);
        Sources["item-variants"] = ItemVariants;
        Sources["item-references"] = ItemReferences;
        Sources["item-vendors"] = ItemVendors;
        Sources["item-availability-by-variant"] = AvailabilityByVariant;
        Sources["purchase-line-references"] = PurchaseLineReferences;
        UiWrite.Writes["price-list"] = PriceListWrite;
        UiWrite.Writes["price-list-line"] = PriceListLineWrite;
        UiWrite.Writes["vendor-invoice-disc"] = VendorInvoiceDiscWrite;
        UiWrite.Writes["purchases-setup"] = PurchasesSetupWrite;
        UiWrite.Writes["purchases-setup-line"] = PurchasesSetupLineWrite;
        UiWrite.Writes["item-variant"] = ItemVariantWrite;
        UiWrite.Writes["item-reference"] = ItemReferenceWrite;
        UiWrite.Writes["item-vendor"] = ItemVendorWrite;
        UiWrite.Runs["price-list-new"] = (gl, r) => gl.PricingUnit(() =>
        {
            var h = gl.NewPriceList();
            if (r.Params.Str("vendor") is { Length: > 0 } v) { h.SourceType = PriceSourceType.Vendor; h.SourceNo = v; }
            return (object)new { message = $"已新建采购价格列表 {h.Code}", open = new { page = "ap.price-list", @params = new Dictionary<string, string> { ["code"] = h.Code } } };
        });
        UiWrite.Runs["purchase-calc-inv-discount"] = (gl, r) => gl.PurchUnit(() =>
        {
            var d = gl.Draft(r.Params.Str("no"));
            if (d.Status != PurchStatus.Open) throw new ArgumentException($"{d.Type.Text()} {d.No} 的状态是「{d.Status.Text()}」，必须是「未结」才能计算发票折扣");
            if (d.Lines.Any(l => l.QtyInvoiced != 0)) throw new ArgumentException($"{d.No} 已经开过票，不能再计算发票折扣");
            var msg = gl.CalcInvDiscount(d);
            return (object)new { message = msg, open = new { page = d.Type.Page(), @params = new Dictionary<string, string> { ["no"] = d.No } } };
        });
    }

    static string VendorName(GlBook gl, string no) => gl.M.Contacts.FirstOrDefault(c => c.IsVendor && c.Vend.No == no)?.Name ?? "";

    // ---------- 价格列表 ----------

    static Row PriceListRow(GlBook gl, PriceListHeader h) => R(("code", h.Code), ("description", h.Description), ("sourceType", h.SourceType.Text()),
        ("sourceNo", h.SourceNo == "" ? null : h.SourceNo), ("sourceName", h.SourceNo == "" ? null : VendorName(gl, h.SourceNo)),
        ("currencyCode", h.CurrencyCode), ("startingDate", D(h.StartingDate)), ("endingDate", D(h.EndingDate)), ("status", h.Status.Text()),
        ("statusKey", h.Status.ToString().ToLowerInvariant()), ("amountType", h.AmountType.Text()), ("allowUpdatingDefaults", YesNoText(h.AllowUpdatingDefaults)),
        ("linesCount", h.Lines.Count), ("isDraft", h.Status != PriceStatus.Active), ("priceType", "采购"));

    static object PriceLists(GlBook gl, IQueryCollection q)
    {
        var st = Str(q, "status");
        var rows = gl.Pp.PriceLists.Where(h => st == null || h.Status.ToString().Equals(st, StringComparison.OrdinalIgnoreCase))
            .OrderBy(h => h.Code, StringComparer.Ordinal).Select(h => PriceListRow(gl, h));
        return List(rows, q, ["code", "description", "sourceNo", "sourceName"]);
    }

    static Row PriceLineRow(GlBook gl, PriceListHeader h, PriceListLine l)
    {
        var item = l.ItemNo == "" ? null : gl.M.Items.FirstOrDefault(i => i.No == l.ItemNo);
        return R(("priceListCode", h.Code), ("priceListDescription", h.Description), ("status", h.Status.Text()), ("lineNo", l.LineNo),
            ("sourceType", l.SourceType.Text()), ("sourceNo", l.SourceNo == "" ? null : l.SourceNo), ("sourceName", l.SourceNo == "" ? null : VendorName(gl, l.SourceNo)),
            ("assetType", "商品"), ("productNo", l.ItemNo == "" ? null : l.ItemNo), ("itemNo", l.ItemNo == "" ? null : l.ItemNo), ("description", item?.Name),
            ("variantCode", l.VariantCode == "" ? null : l.VariantCode), ("unitOfMeasureCode", l.UnitOfMeasure == "" ? null : l.UnitOfMeasure),
            ("minimumQuantity", l.MinimumQuantity), ("startingDate", D(l.StartingDate)), ("endingDate", D(l.EndingDate)), ("currencyCode", l.CurrencyCode),
            ("directUnitCost", l.AmountType == PriceAmountType.Discount ? null : l.DirectUnitCost),
            ("lineDiscountPercent", l.AmountType == PriceAmountType.Price ? null : l.LineDiscountPct), ("amountType", l.AmountType.Text()),
            ("isDraft", h.Status != PriceStatus.Active));
    }

    public static Row PriceListOut(GlBook gl, PriceListHeader h)
    {
        var lines = h.Lines.Select(l => PriceLineRow(gl, h, l)).ToList();
        return R(("record", PriceListRow(gl, h)), ("lines", lines), ("rows", lines));
    }

    static object PurchasePrices(GlBook gl, IQueryCollection q)
    {
        var item = Str(q, "item") is { } ino ? GlOps.FindItem(gl.M, ino) : null;
        var vendor = Str(q, "vendor") is { } vno ? VendorByNo(gl, vno) : null;
        var rows = gl.Pp.PriceLists.SelectMany(h => h.Lines.Select(l => (h, l)))
            .Where(x => (item == null || x.l.ItemNo == item.No) && (vendor == null || x.l.SourceType == PriceSourceType.Vendor && x.l.SourceNo == vendor.Vend.No))
            .OrderBy(x => x.l.ItemNo, StringComparer.Ordinal).ThenBy(x => x.h.Code, StringComparer.Ordinal).ThenBy(x => x.l.LineNo)
            .Select(x => PriceLineRow(gl, x.h, x.l)).ToList();
        var res = List(rows, q, ["priceListCode", "productNo", "description", "sourceNo", "sourceName"]);
        res["record"] = R(("item", item?.No), ("itemName", item?.Name), ("vendor", vendor?.Vend.No), ("vendorName", vendor?.Name));
        return res;
    }

    static object PriceListWrite(GlBook gl, WriteReq r) => gl.PricingUnit(() =>
    {
        PriceListHeader h;
        switch (r.Op)
        {
            case "insert": h = gl.NewPriceList(); break;
            case "update": h = gl.PriceList(r.Key.Str("code")); break;
            case "delete":
                h = gl.PriceList(r.Key.Str("code"));
                gl.DeletePriceList(h);
                return (object)new { record = (object?)null, rows = new List<object>(), deleted = h.Code };
            default: throw new UiFieldException("op", $"op 看不懂：{r.Op}（insert / update / delete）");
        }
        var v = r.Values;
        // Source before its no., status last (activation checks the rest).
        var order = new[] { "sourceType", "sourceNo", "allowUpdatingDefaults" };
        foreach (var k in (v?.Select(kv => kv.Key).ToList() ?? []).OrderBy(k => k == "status" ? 99 : Array.IndexOf(order, k) is var i && i >= 0 ? i : 10))
            gl.SetPriceListField(h, k, v);
        return (object)PriceListOut(gl, h);
    });

    static object PriceListLineWrite(GlBook gl, WriteReq r) => gl.PricingUnit(() =>
    {
        var h = gl.PriceList(r.Params.Str("code") ?? r.Key.Str("priceListCode"));
        PriceListLine l;
        PriceListLine Find() => h.Lines.FirstOrDefault(x => x.LineNo == r.Key.Int("lineNo")) ?? throw new UiFieldException("lineNo", $"价格列表 {h.Code} 没有第 {r.Key.Int("lineNo")} 行");
        switch (r.Op)
        {
            case "insert": l = gl.NewPriceListLine(h); break;
            case "update": l = Find(); break;
            case "delete":
                l = Find();
                if (h.Status == PriceStatus.Active) throw new ArgumentException($"价格列表 {h.Code} 是「有效」：先改成「草稿」再删行");
                h.Lines.Remove(l);
                return (object)PriceListOut(gl, h);
            default: throw new UiFieldException("op", $"op 看不懂：{r.Op}（insert / update / delete）");
        }
        var v = r.Values;
        var order = new[] { "amountType", "productNo", "itemNo", "variantCode", "unitOfMeasureCode", "sourceType", "sourceNo" };
        foreach (var k in (v?.Select(kv => kv.Key).ToList() ?? []).OrderBy(k => Array.IndexOf(order, k) is var i && i >= 0 ? i : order.Length))
            gl.SetPriceListLine(h, l, k, v);
        var o = PriceListOut(gl, h);
        o["key"] = new Dictionary<string, object> { ["lineNo"] = l.LineNo };
        return (object)o;
    });

    // ---------- 供应商发票折扣 ----------

    static Row InvDiscRow(VendorInvoiceDisc x) => R(("id", x.Id), ("code", x.Code), ("currencyCode", x.CurrencyCode), ("minimumAmount", x.MinimumAmount),
        ("discountPercent", x.DiscountPct), ("serviceCharge", x.ServiceCharge));

    static object VendorInvoiceDiscs(GlBook gl, IQueryCollection q)
    {
        var code = Str(q, "code");
        var rows = gl.Pp.VendorInvoiceDiscs.Where(x => code == null || x.Code.Equals(code, StringComparison.OrdinalIgnoreCase))
            .OrderBy(x => x.Code, StringComparer.Ordinal).ThenBy(x => x.CurrencyCode, StringComparer.Ordinal).ThenBy(x => x.MinimumAmount).Select(InvDiscRow);
        return List(rows, q ?? Query(), ["code", "currencyCode"]);
    }

    static object VendorInvoiceDiscWrite(GlBook gl, WriteReq r) => gl.PricingUnit(() =>
    {
        var p = gl.PpEdit();
        VendorInvoiceDisc x;
        VendorInvoiceDisc Find() => p.VendorInvoiceDiscs.FirstOrDefault(d => d.Id == r.Key.Int("id")) ?? throw new UiFieldException("id", "找不到这一行（请刷新）");
        switch (r.Op)
        {
            case "insert":
                x = new VendorInvoiceDisc { Id = p.NextId(), Code = r.Params.Str("code") ?? "" };
                p.VendorInvoiceDiscs.Add(x);
                break;
            case "update": x = Find(); break;
            case "delete":
                x = Find();
                p.VendorInvoiceDiscs.Remove(x);
                gl.M.Log("供应商发票折扣", x.Code, "最小金额", x.MinimumAmount.ToString("N2"), null, "删除");
                return (object)new { rows = ((Row)VendorInvoiceDiscs(gl, Query(("code", r.Params.Str("code")))))["rows"], deleted = x.Id };
            default: throw new UiFieldException("op", $"op 看不懂：{r.Op}（insert / update / delete）");
        }
        var v = r.Values;
        foreach (var k in v?.Select(kv => kv.Key).ToList() ?? [])
        {
            var n = v.Dec(k);
            switch (k)
            {
                case "code":
                    var c = (v.Str(k) ?? "").ToUpperInvariant();
                    if (c == "") throw new UiFieldException(k, "发票折扣代码不能为空");
                    x.Code = c;
                    break;
                case "currencyCode":
                    var cur = v.Str(k) ?? "";
                    if (cur != "" && cur != gl.Company.Currency) gl.Cur(cur);
                    x.CurrencyCode = cur == gl.Company.Currency ? "" : cur;
                    break;
                case "minimumAmount": if ((n ?? 0) < 0) throw new UiFieldException(k, "最小金额不能是负数"); x.MinimumAmount = n ?? 0; break;
                case "discountPercent": if (n is < 0 or > 100) throw new UiFieldException(k, "折扣 % 要在 0 ~ 100"); x.DiscountPct = n ?? 0; break;
                case "serviceCharge": if ((n ?? 0) < 0) throw new UiFieldException(k, "服务费不能是负数"); x.ServiceCharge = n ?? 0; break;
                case "id": break;
                default: throw new UiFieldException(k, $"这一列不能改：{k}");
            }
        }
        if (x.Code == "") throw new UiFieldException("code", "发票折扣代码不能为空（先在上面选代码，或在行上填）");
        if (p.VendorInvoiceDiscs.Any(o => o != x && o.Code == x.Code && o.CurrencyCode == x.CurrencyCode && o.MinimumAmount == x.MinimumAmount))
            throw new UiFieldException("minimumAmount", $"发票折扣代码 {x.Code}{(x.CurrencyCode == "" ? "" : " " + x.CurrencyCode)} 已有最小金额 {x.MinimumAmount:N2} 的一行");
        gl.M.Log("供应商发票折扣", $"{x.Code} {x.CurrencyCode} {x.MinimumAmount:N2}", "折扣 % / 服务费", null, $"{x.DiscountPct:0.##}% / {x.ServiceCharge:N2}");
        return (object)new { rows = ((Row)VendorInvoiceDiscs(gl, Query(("code", r.Params.Str("code")))))["rows"], key = new Dictionary<string, object> { ["id"] = x.Id } };
    });

    // ---------- 采购和应付设置 ----------

    static Row PurchasesSetupOut(GlBook gl)
    {
        var m = gl.M;
        var s = gl.Pp.Setup;
        string? Acc(int id) => id == 0 ? null : m.Code(id);
        var lines = m.GeneralSetups.Where(g => g.GenBus != "").OrderBy(g => g.GenBus, StringComparer.Ordinal).ThenBy(g => g.GenProd, StringComparer.Ordinal)
            .Select(g => R(("genBus", g.GenBus), ("genProd", g.GenProd), ("purchaseAccount", Acc(g.PurchaseAccountId)),
                ("purchaseAccountName", g.PurchaseAccountId == 0 ? null : m.Acc(g.PurchaseAccountId)?.Name),
                ("purchInvDiscAccount", Acc(g.PurchInvDiscAccountId)), ("purchLineDiscAccount", Acc(g.PurchLineDiscAccountId)))).ToList();
        var rec = R(("discountPosting", s.DiscountPosting.Text()), ("calcInvDiscount", YesNoText(s.CalcInvDiscount)),
            ("priceListNos", "P00001…"), ("serviceChargeAccounts", string.Join("；", m.VendorGroups.Select(g => $"{g.Code}：{(g.ServiceChargeAccId == 0 ? "（未填）" : m.AccLabel(g.ServiceChargeAccId))}"))));
        return R(("record", rec), ("lines", lines), ("rows", lines));
    }

    static object PurchasesSetupWrite(GlBook gl, WriteReq r) => gl.PricingUnit(() =>
    {
        var s = gl.PpEdit().Setup;
        var v = r.Values;
        foreach (var k in v?.Select(kv => kv.Key).ToList() ?? [])
            switch (k)
            {
                case "discountPosting":
                    var dp = PricingText.ParseDiscountPosting(v.Str(k), k);
                    gl.M.Log("采购和应付设置", "采购和应付设置", "折扣过账", s.DiscountPosting.Text(), dp.Text());
                    s.DiscountPosting = dp;
                    break;
                case "calcInvDiscount":
                    var b = v.Bool(k) ?? false;
                    gl.M.Log("采购和应付设置", "采购和应付设置", "计算发票折扣", YesNoText(s.CalcInvDiscount), YesNoText(b));
                    s.CalcInvDiscount = b;
                    break;
                default: throw new UiFieldException(k, $"字段 {k} 不能在这里修改");
            }
        return (object)PurchasesSetupOut(gl);
    });

    static object PurchasesSetupLineWrite(GlBook gl, WriteReq r) => gl.PricingUnit(() =>
    {
        if (r.Op != "update") throw new ArgumentException("一般过账设置的行在「一般过账设置」里新建 / 删除；这里只改折扣科目");
        var bus = r.Key.Str("genBus") ?? ""; var prod = r.Key.Str("genProd") ?? "";
        var v = r.Values;
        string? Get(string k) => v.Has(k) ? (v.Str(k) ?? "") : null;
        foreach (var k in v?.Select(kv => kv.Key).ToList() ?? [])
            if (k is not ("purchInvDiscAccount" or "purchLineDiscAccount" or "genBus" or "genProd")) throw new UiFieldException(k, $"这一列不能在这里改：{k}");
        try { GlOps.PutGeneralSetup(gl.M, new(bus, prod, PurchInvDisc: Get("purchInvDiscAccount"), PurchLineDisc: Get("purchLineDiscAccount"))); }
        catch (ArgumentException e) when (e is not UiFieldException) { throw new UiFieldException(v!.First().Key, e.Message); }
        return (object)PurchasesSetupOut(gl);
    });

    // ---------- 商品变体 ----------

    static List<Row> VariantRows(GlBook gl, Item i)
    {
        var inv = gl.InventoryByVariant(i);
        var onOrder = gl.PurchDrafts.Where(d => d.Type == PurchDocType.Order).SelectMany(d => d.Lines)
            .Where(l => l.Type == PurchLineType.Item && l.No == i.No).GroupBy(l => l.VariantCode ?? "")
            .ToDictionary(g => g.Key, g => g.Sum(l => Uom.Base(l.Quantity - l.QtyReceived, l.QtyPerUom)));
        return GlBook.VariantsOf(i).Select(v => R(("itemNo", i.No), ("code", v.Code), ("description", v.Description), ("blocked", YesNoText(v.Blocked)),
            ("inventory", inv.GetValueOrDefault(v.Code).Qty), ("inventoryValue", inv.GetValueOrDefault(v.Code).Value),
            ("qtyOnPurchOrder", onOrder.GetValueOrDefault(v.Code)), ("label", v.Description == "" ? v.Code : $"{v.Code} {v.Description}"))).ToList();
    }

    static Item? ItemParam(GlBook gl, IQueryCollection? q) => q == null ? null : Str(q, "item") is { } no ? gl.M.Items.FirstOrDefault(i => i.No == no) ?? gl.M.ItemByName(no) : null;

    static object ItemVariants(GlBook gl, IQueryCollection q)
    {
        var item = ItemParam(gl, q);
        var res = List(item == null ? [] : VariantRows(gl, item), q, ["code", "description"], "inventory", "inventoryValue");
        if (item != null) res["record"] = R(("itemNo", item.No), ("itemName", item.Name));
        return res;
    }

    static Item ItemOfWrite(GlBook gl, WriteReq r) =>
        GlOps.FindItem(gl.M, r.Params.Str("item") ?? r.Key.Str("itemNo") ?? throw new UiFieldException("item", "请先选商品（item）"));

    static object ItemVariantWrite(GlBook gl, WriteReq r) => gl.PricingUnit(() =>
    {
        var item = ItemOfWrite(gl, r);
        ItemVariant Find() => GlBook.VariantsOf(item).FirstOrDefault(v => v.Code.Equals(r.Key.Str("code") ?? "", StringComparison.OrdinalIgnoreCase))
            ?? throw new UiFieldException("code", $"商品 {item.Name} 没有变体 {r.Key.Str("code")}");
        ItemVariant x;
        var v = r.Values;
        switch (r.Op)
        {
            case "insert": x = gl.AddVariant(item, v.Str("code")); v?.Remove("code"); break;
            case "update": x = Find(); break;
            case "delete":
                x = Find();
                gl.DeleteVariant(item, x);
                return (object)new { rows = VariantRows(gl, item), deleted = x.Code };
            default: throw new UiFieldException("op", $"op 看不懂：{r.Op}（insert / update / delete）");
        }
        foreach (var k in (v?.Select(kv => kv.Key).ToList() ?? []).OrderBy(k => k == "code" ? 0 : 1)) gl.SetVariant(item, x, k, v);
        return (object)new { rows = VariantRows(gl, item), key = new Dictionary<string, object> { ["code"] = x.Code } };
    });

    /// 商品可用量（按变体）: per variant (and the item without a variant) the inventory, purchase orders not received, and what is left.
    static object AvailabilityByVariant(GlBook gl, IQueryCollection q)
    {
        var item = ItemParam(gl, q);
        if (item == null) return List([], q, ["code"]);
        var loc = Str(q, "location") is { } lc ? gl.M.Locations.FirstOrDefault(l => l.Name == lc)?.Id ?? -1 : (int?)null;
        var inv = gl.InventoryByVariant(item, loc);
        var orders = gl.PurchDrafts.Where(d => d.Type == PurchDocType.Order && (loc == null || d.LocationId == loc)).SelectMany(d => d.Lines)
            .Where(l => l.Type == PurchLineType.Item && l.No == item.No).GroupBy(l => l.VariantCode ?? "")
            .ToDictionary(g => g.Key, g => g.Sum(l => Uom.Base(l.Quantity - l.QtyReceived, l.QtyPerUom)));
        var outTransfers = gl.TransferOrders.Where(t => loc == null || t.FromId == loc).SelectMany(t => t.Lines).Where(l => l.ItemId == item.Id)
            .GroupBy(l => l.VariantCode ?? "").ToDictionary(g => g.Key, g => g.Sum(l => Uom.Base(l.Quantity - l.QtyShipped, l.QtyPerUom)));
        var inTransfers = gl.TransferOrders.Where(t => loc == null || t.ToId == loc).SelectMany(t => t.Lines).Where(l => l.ItemId == item.Id)
            .GroupBy(l => l.VariantCode ?? "").ToDictionary(g => g.Key, g => g.Sum(l => Uom.Base(l.Quantity - l.QtyReceived, l.QtyPerUom)));
        var codes = GlBook.VariantsOf(item).Select(v => v.Code).ToList();
        if (inv.ContainsKey("") || orders.ContainsKey("") || codes.Count == 0) codes.Insert(0, "");
        var rows = codes.Select(c =>
        {
            var v = GlBook.VariantsOf(item).FirstOrDefault(x => x.Code == c);
            var i = inv.GetValueOrDefault(c);
            var po = orders.GetValueOrDefault(c);
            var tin = loc == null ? 0 : inTransfers.GetValueOrDefault(c);
            var tout = loc == null ? 0 : outTransfers.GetValueOrDefault(c);
            return R(("code", c == "" ? null : c), ("description", v?.Description ?? "（无变体）"), ("inventory", i.Qty), ("inventoryValue", i.Value),
                ("unitCost", i.Qty > 0 ? Math.Round(i.Value / i.Qty, 4, MidpointRounding.AwayFromZero) : (decimal?)null),
                ("scheduledReceipt", po + tin), ("grossRequirement", tout), ("projectedAvailableBalance", i.Qty + po + tin - tout), ("unit", item.Unit));
        }).ToList();
        var res = List(rows, q, ["code", "description"], "inventory", "inventoryValue", "scheduledReceipt", "grossRequirement", "projectedAvailableBalance");
        res["record"] = R(("itemNo", item.No), ("itemName", item.Name));
        return res;
    }

    // ---------- 商品参考 ----------

    static Row RefRow(GlBook gl, ItemReference x) => R(("id", x.Id), ("itemNo", x.ItemNo), ("variantCode", x.VariantCode == "" ? null : x.VariantCode),
        ("unitOfMeasure", x.UnitOfMeasure == "" ? null : x.UnitOfMeasure), ("referenceType", x.ReferenceType.Text()),
        ("referenceTypeNo", x.ReferenceTypeNo == "" ? null : x.ReferenceTypeNo), ("referenceTypeName", x.ReferenceTypeNo == "" ? null : VendorName(gl, x.ReferenceTypeNo)),
        ("referenceNo", x.ReferenceNo), ("description", x.Description), ("itemName", gl.M.Items.FirstOrDefault(i => i.No == x.ItemNo)?.Name),
        ("label", $"{x.ReferenceNo} {(x.Description == "" ? gl.M.Items.FirstOrDefault(i => i.No == x.ItemNo)?.Name : x.Description)}"));

    static object ItemReferences(GlBook gl, IQueryCollection q)
    {
        var item = ItemParam(gl, q);
        var rows = gl.Pp.ItemReferences.Where(x => item == null || x.ItemNo == item.No).OrderBy(x => x.ItemNo, StringComparer.Ordinal)
            .ThenBy(x => x.ReferenceType).ThenBy(x => x.ReferenceTypeNo, StringComparer.Ordinal).ThenBy(x => x.ReferenceNo, StringComparer.Ordinal).Select(x => RefRow(gl, x));
        var res = List(rows, q, ["referenceNo", "description", "referenceTypeNo", "itemNo"]);
        if (item != null) res["record"] = R(("itemNo", item.No), ("itemName", item.Name));
        return res;
    }

    /// The 商品参考编号 lookup on a purchase line: the buy-from vendor's references and every bar code.
    static object PurchaseLineReferences(GlBook gl, IQueryCollection q)
    {
        var d = Str(q, "no") is { } no ? gl.PurchDrafts.FirstOrDefault(x => x.No == no) : null;
        var vno = d == null ? null : gl.M.ContactById(d.VendorId)?.Vend.No;
        var rows = gl.Pp.ItemReferences.Where(x => x.ReferenceType == ItemRefType.BarCode || x.ReferenceTypeNo == vno).Select(x => RefRow(gl, x));
        return List(rows, q, ["referenceNo", "description", "itemNo"]);
    }

    static object ItemReferenceWrite(GlBook gl, WriteReq r) => gl.PricingUnit(() =>
    {
        var p = gl.PpEdit();
        var itemNo = r.Params.Str("item") is { Length: > 0 } pi ? GlOps.FindItem(gl.M, pi).No : null;
        ItemReference Find() => p.ItemReferences.FirstOrDefault(x => x.Id == r.Key.Int("id")) ?? throw new UiFieldException("id", "找不到这个商品参考（请刷新）");
        object Out() => ((Row)ItemReferences(gl, Query(("item", itemNo))))["rows"]!;
        ItemReference x;
        switch (r.Op)
        {
            case "insert":
                x = new ItemReference { Id = p.NextId(), ItemNo = itemNo ?? throw new UiFieldException("item", "请先在上面选商品") };
                p.ItemReferences.Add(x);
                break;
            case "update": x = Find(); break;
            case "delete":
                x = Find();
                p.ItemReferences.Remove(x);
                gl.M.Log("商品参考", $"{x.ItemNo} {x.ReferenceNo}", "参考编号", x.ReferenceNo, null, "删除");
                return (object)new { rows = Out(), deleted = x.Id };
            default: throw new UiFieldException("op", $"op 看不懂：{r.Op}（insert / update / delete）");
        }
        var v = r.Values;
        var item = GlOps.FindItem(gl.M, x.ItemNo);
        var order = new[] { "referenceType", "referenceTypeNo" };
        foreach (var k in (v?.Select(kv => kv.Key).ToList() ?? []).OrderBy(k => Array.IndexOf(order, k) is var i && i >= 0 ? i : 9))
        {
            var s = v.Str(k) ?? "";
            switch (k)
            {
                case "referenceType":
                    x.ReferenceType = PricingText.ParseRefType(s, k);
                    if (x.ReferenceType == ItemRefType.BarCode) x.ReferenceTypeNo = "";
                    break;
                case "referenceTypeNo":
                    if (x.ReferenceType == ItemRefType.BarCode && s != "") throw new UiFieldException(k, "条码参考没有参考类型编号");
                    x.ReferenceTypeNo = s == "" ? "" : VendorByNo(gl, s).Vend.No;
                    break;
                case "referenceNo":
                    if (s == "") throw new UiFieldException(k, "参考编号不能为空");
                    if (s.Length > 50) throw new UiFieldException(k, "参考编号最多 50 个字符");
                    x.ReferenceNo = s;
                    break;
                case "variantCode": x.VariantCode = GlBook.CheckVariant(item, s, k) ?? ""; break;
                case "unitOfMeasure": x.UnitOfMeasure = s == "" ? "" : item.UomOf(s, k).Code; break;
                case "description": x.Description = s; break;
                case "id": case "itemNo": case "itemName": case "referenceTypeName": case "label": break;
                default: throw new UiFieldException(k, $"这一列不能改：{k}");
            }
        }
        if (x.ReferenceType == ItemRefType.Vendor && x.ReferenceTypeNo == "" && x.ReferenceNo != "")
            throw new UiFieldException("referenceTypeNo", "供应商参考要填参考类型编号（供应商编号）");
        gl.CheckReference(x);
        gl.M.Log("商品参考", $"{x.ItemNo} {x.ReferenceNo}", "参考", null, $"{x.ReferenceType.Text()} {x.ReferenceTypeNo} {x.ReferenceNo} {x.VariantCode} {x.UnitOfMeasure}".Trim());
        return (object)new { rows = Out(), key = new Dictionary<string, object> { ["id"] = x.Id } };
    });

    // ---------- 商品供应商目录 ----------

    static Row ItemVendorRow(GlBook gl, ItemVendor x) => R(("id", x.Id), ("vendorNo", x.VendorNo), ("vendorName", VendorName(gl, x.VendorNo)),
        ("itemNo", x.ItemNo), ("itemName", gl.M.Items.FirstOrDefault(i => i.No == x.ItemNo)?.Name), ("variantCode", x.VariantCode == "" ? null : x.VariantCode),
        ("leadTimeCalculation", x.LeadTimeCalculation == "" ? null : x.LeadTimeCalculation), ("vendorItemNo", x.VendorItemNo == "" ? null : x.VendorItemNo));

    static object ItemVendors(GlBook gl, IQueryCollection q)
    {
        var item = ItemParam(gl, q);
        var vendor = Str(q, "vendor") is { } vno ? VendorByNo(gl, vno) : null;
        var rows = gl.Pp.ItemVendors.Where(x => (item == null || x.ItemNo == item.No) && (vendor == null || x.VendorNo == vendor.Vend.No))
            .OrderBy(x => x.VendorNo, StringComparer.Ordinal).ThenBy(x => x.ItemNo, StringComparer.Ordinal).ThenBy(x => x.VariantCode, StringComparer.Ordinal)
            .Select(x => ItemVendorRow(gl, x));
        var res = List(rows, q, ["vendorNo", "vendorName", "itemNo", "itemName", "vendorItemNo"]);
        res["record"] = R(("item", item?.No), ("vendor", vendor?.Vend.No));
        return res;
    }

    static object ItemVendorWrite(GlBook gl, WriteReq r) => gl.PricingUnit(() =>
    {
        var p = gl.PpEdit();
        var pItem = r.Params.Str("item") is { Length: > 0 } pi ? GlOps.FindItem(gl.M, pi).No : null;
        var pVendor = r.Params.Str("vendor") is { Length: > 0 } pv ? VendorByNo(gl, pv).Vend.No : null;
        ItemVendor Find() => p.ItemVendors.FirstOrDefault(x => x.Id == r.Key.Int("id")) ?? throw new UiFieldException("id", "找不到这一行（请刷新）");
        object Out() => ((Row)ItemVendors(gl, Query(("item", pItem), ("vendor", pVendor))))["rows"]!;
        ItemVendor x;
        string? oldRef = null;
        switch (r.Op)
        {
            case "insert":
                x = new ItemVendor { Id = p.NextId(), ItemNo = pItem ?? "", VendorNo = pVendor ?? "" };
                // BC: the lead time defaults from the vendor card.
                if (pVendor != null && gl.M.Contacts.FirstOrDefault(c => c.IsVendor && c.Vend.No == pVendor) is { } vc) x.LeadTimeCalculation = vc.Vend.LeadTime;
                p.ItemVendors.Add(x);
                break;
            case "update": x = Find(); oldRef = x.VendorItemNo; break;
            case "delete":
                x = Find();
                p.ItemVendors.Remove(x);
                var vi = x.VendorItemNo; x.VendorItemNo = "";
                gl.SyncVendorReference(x, vi);
                gl.M.Log("商品供应商目录", $"{x.VendorNo} {x.ItemNo}", "供应商商品编号", vi, null, "删除");
                return (object)new { rows = Out(), deleted = x.Id };
            default: throw new UiFieldException("op", $"op 看不懂：{r.Op}（insert / update / delete）");
        }
        var v = r.Values;
        var order = new[] { "vendorNo", "itemNo", "variantCode" };
        var oldKey = (x.VendorNo, x.ItemNo, x.VariantCode);
        foreach (var k in (v?.Select(kv => kv.Key).ToList() ?? []).OrderBy(k => Array.IndexOf(order, k) is var i && i >= 0 ? i : 9))
        {
            var s = v.Str(k) ?? "";
            switch (k)
            {
                case "vendorNo": x.VendorNo = s == "" ? "" : VendorByNo(gl, s).Vend.No; break;
                case "itemNo": x.ItemNo = s == "" ? "" : GlOps.FindItem(gl.M, s).No; break;
                case "variantCode": x.VariantCode = x.ItemNo == "" ? throw new UiFieldException(k, "先填商品编号") : GlBook.CheckVariant(GlOps.FindItem(gl.M, x.ItemNo), s, k) ?? ""; break;
                case "leadTimeCalculation":
                    if (s != "") DateFormula.Calc(s.ToUpperInvariant(), DateTime.Today);
                    x.LeadTimeCalculation = s.ToUpperInvariant();
                    break;
                case "vendorItemNo": x.VendorItemNo = s; break;
                case "id": case "vendorName": case "itemName": break;
                default: throw new UiFieldException(k, $"这一列不能改：{k}");
            }
        }
        if (x.VendorNo != "" && x.ItemNo != "" && p.ItemVendors.Any(o => o != x && o.VendorNo == x.VendorNo && o.ItemNo == x.ItemNo && o.VariantCode == x.VariantCode))
            throw new UiFieldException("vendorNo", $"商品供应商目录已有 {x.VendorNo} × {x.ItemNo}{(x.VariantCode == "" ? "" : " " + x.VariantCode)}");
        // BC keeps the catalog's 供应商商品编号 as an item reference (moving it along when vendor / item / variant change).
        if (oldKey != (x.VendorNo, x.ItemNo, x.VariantCode) && oldRef is { Length: > 0 })
        {
            var cur = (x.VendorNo, x.ItemNo, x.VariantCode, x.VendorItemNo);
            (x.VendorNo, x.ItemNo, x.VariantCode, x.VendorItemNo) = (oldKey.VendorNo, oldKey.ItemNo, oldKey.VariantCode, "");
            gl.SyncVendorReference(x, oldRef);
            (x.VendorNo, x.ItemNo, x.VariantCode, x.VendorItemNo) = cur;
            oldRef = null;
        }
        if (x.VendorNo != "" && x.ItemNo != "") gl.SyncVendorReference(x, oldRef);
        gl.M.Log("商品供应商目录", $"{x.VendorNo} {x.ItemNo} {x.VariantCode}".Trim(), "供应商商品编号 / 提前期", null, $"{x.VendorItemNo} / {x.LeadTimeCalculation}");
        return (object)new { rows = Out(), key = new Dictionary<string, object> { ["id"] = x.Id } };
    });
}

public static partial class UiData
{
    /// 存货估价 with 按变体细分 (BC report Inventory Valuation, Breakdown by Variants): the same rules as the item rows (quantity by
    /// item ledger entry date, value by value entry posting date), one row per item and variant (blank = the entries without one).
    static object InventoryValuationByVariant(GlBook gl, IQueryCollection q, DateTime asOf, DateTime? start)
    {
        var inv = gl.InvoicedQtys(asOf);
        var acc = new Dictionary<(int Item, string Var), decimal[]>();
        // [0 startQty, 1 startValue, 2 incQty, 3 incValue, 4 decQty, 5 decValue, 6 endQty, 7 endValue, 8 expected, 9 actual, 10 invoicedQty]
        decimal[] A(int item, string? v) => acc.TryGetValue((item, v ?? ""), out var a) ? a : acc[(item, v ?? "")] = new decimal[11];
        bool Before(DateTime d) => start != null && d < start;
        bool In(DateTime d) => (start == null || d >= start) && d <= asOf;
        foreach (var e in gl.Iles.Where(e => e.Date <= asOf))
        {
            var a = A(e.ItemId, e.VariantCode);
            a[6] += e.Qty;
            a[10] += e.FromReceipt || e.FromShipment ? inv.GetValueOrDefault(e.No) : e.Qty;
            if (Before(e.Date)) a[0] += e.Qty;
            if (In(e.Date)) { if (e.Qty >= 0) a[2] += e.Qty; else a[4] -= e.Qty; }
        }
        foreach (var v in gl.Values.Where(v => v.Date <= asOf))
        {
            var e = gl.Iles[v.IleNo - 1];
            var a = A(v.ItemId, e.VariantCode);
            a[7] += v.Amount; a[8] += v.ExpectedAmount; a[9] += v.ActualAmount;
            if (Before(v.Date)) a[1] += v.Amount;
            if (In(v.Date)) { if (e.Qty >= 0) a[3] += v.Amount; else a[5] -= v.Amount; }
        }
        var rows = acc.Where(kv => kv.Value.Take(8).Any(x => x != 0))
            .Select(kv => (Item: gl.M.ItemById(kv.Key.Item)!, kv.Key.Var, A: kv.Value))
            .OrderBy(x => x.Item.No, StringComparer.Ordinal).ThenBy(x => x.Var, StringComparer.Ordinal)
            .Select(x => R(("no", x.Item.No), ("description", x.Var == "" ? x.Item.Name : $"{x.Item.Name}（{GlBook.VariantsOf(x.Item).FirstOrDefault(v => v.Code == x.Var)?.Description ?? x.Var}）"),
                ("variantCode", x.Var == "" ? null : x.Var), ("unit", x.Item.Unit), ("costingMethod", x.Item.Costing.Text()),
                ("startQty", x.A[0]), ("startValue", x.A[1]), ("incQty", x.A[2]), ("incValue", x.A[3]), ("decQty", x.A[4]), ("decValue", x.A[5]),
                ("endQty", x.A[6]), ("endValue", x.A[7]), ("expected", x.A[8]), ("actual", x.A[9]), ("invoicedQty", x.A[10]), ("asOf", D(asOf)), ("from", D(start))));
        return List(rows, q, ["no", "description", "variantCode"], "startValue", "incValue", "decValue", "endValue", "expected", "actual");
    }
}
