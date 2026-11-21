namespace Ledgerline.Prototypes.GeneralLedger;

/// Writes and runs of PurchPricing.cs (sources: UiDataPurchPricing.cs):
///   write price-list (key code), price-list-line (key lineNo, params code), vendor-invoice-disc (key id), purchases-setup,
///         purchases-setup-line (key genBus, genProd), item-variant (key code, params item), item-reference (key id, params item),
///         item-vendor (key id, params item / vendor)
///   run price-list-new, purchase-calc-inv-discount { no }
public static partial class UiData
{
    public static void RegisterPurchPricingWrites()
    {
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
