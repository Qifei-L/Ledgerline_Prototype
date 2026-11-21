namespace Ledgerline.Prototypes.GeneralLedger;

// 商品变体 (Item Variants), 商品参考 (Item References) and 商品供应商目录 (Item Vendor Catalog) of PurchPricing.cs.

public partial class GlBook
{
    // ================= 商品变体 (Item Variants) =================

    public static IReadOnlyList<ItemVariant> VariantsOf(Item i) => i.Variants;

    /// A variant code on a line: blank = none; else one of the item's variants, not blocked (BC: Variant Code validation).
    public static string? CheckVariant(Item item, string? code, string field)
    {
        if (string.IsNullOrWhiteSpace(code)) return null;
        var v = VariantsOf(item).FirstOrDefault(x => x.Code.Equals(code.Trim(), StringComparison.OrdinalIgnoreCase))
            ?? throw new UiFieldException(field, VariantsOf(item).Count == 0 ? $"商品 {item.No} {item.Name} 没有变体" : $"商品 {item.No} {item.Name} 没有变体「{code}」（有：{string.Join("、", VariantsOf(item).Select(x => x.Code))}）");
        if (v.Blocked) throw new UiFieldException(field, $"商品 {item.No} 的变体 {v.Code} 已冻结");
        return v.Code;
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
        item.Variants.Add(x);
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
        item.Variants.Remove(v);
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
