namespace Ledgerline.Prototypes.GeneralLedger;

/// 存货's item and ledger sources: items and the item card, categories, templates, item charges, locations, item ledger entries,
/// value entries and the inventory reports (valuation, received not invoiced, landed cost). Read from the book; nothing is posted here.
public static partial class UiData
{
    public static void RegisterItems()
    {
        Sources["items"] = Items;
        Sources["item"] = ItemRecord;
        Sources["item-categories"] = ItemCategories;
        Sources["item-templates"] = ItemTemplates;
        Sources["item-charges"] = ItemChargeRows;
        Sources["locations"] = Locations;
        Sources["item-ledger"] = ItemLedger;
        Sources["value-entries"] = ValueEntries;
        Sources["inventory-valuation"] = InventoryValuation;
        Sources["received-not-invoiced"] = ReceivedNotInvoiced;
        Sources["landed-cost"] = LandedCost;
    }

    // ---------- 存货 ----------
    // Item ledger entries, value entries and the inventory reports, read from the book (nothing is posted here).

    static Item ItemOf(GlBook gl, string? no) => no == null ? throw new ArgumentException("请指定商品编号（no）") : GlOps.FindItem(gl.M, no);

    /// BC's Item Ledger Entry Type (项目分类账分录类型) from the document that posted the entry.
    static string IleType(GlDoc? d, decimal qty) => d?.Kind switch
    {
        GlKind.PurchaseInvoice or GlKind.PurchaseReceipt or GlKind.PurchaseCreditMemo or GlKind.ReturnShipment => "采购",
        GlKind.SalesInvoice or GlKind.SalesCreditMemo or GlKind.SalesShipment or GlKind.SalesReturnReceipt => "销售",
        GlKind.Transfer or GlKind.TransferShipment or GlKind.TransferReceipt => "调拨",
        GlKind.Assembly => qty < 0 ? "组装消耗" : "组装产出",
        _ => qty >= 0 ? "正调整" : "负调整"
    };

    static string IleTypeKey(string text) => text switch { "采购" => "purchase", "销售" => "sale", "调拨" => "transfer", "正调整" => "positiveAdjmt", "组装消耗" => "assemblyConsumption", "组装产出" => "assemblyOutput", _ => "negativeAdjmt" };

    static Dictionary<int, GlDoc> DocsById(GlBook gl) => gl.Docs.GroupBy(d => d.Id).ToDictionary(g => g.Key, g => g.First());

    /// The items list (存货 › 商品) and the item lookups: type / category / blocked filter like the item views (ItemFilter).
    static object Items(GlBook gl, IQueryCollection q)
    {
        var f = GeneralLedger.ItemFilter.From(new() { ["type"] = Str(q, "type") ?? "", ["category"] = Str(q, "category") ?? "", ["blocked"] = Str(q, "blocked") ?? "" });
        var values = gl.ItemValues();
        var m = gl.M;
        return List(f.Apply(gl).OrderBy(i => i.No, StringComparer.Ordinal).Select(i => R(("no", i.No), ("name", i.Name), ("label", $"{i.No} {i.Name}"),
            ("type", i.Type.Text()), ("category", CodeName(i.Category, m.Categories.FirstOrDefault(c => c.Code == i.Category)?.Description)),
            ("baseUnit", i.Unit), ("costingMethod", i.Costing.Text()), ("unitPrice", i.UnitPrice),
            ("inventory", gl.ItemQty(i.Id)), ("value", values.GetValueOrDefault(i.Id)), ("blocked", GeneralLedger.ItemFilter.BlockText(i) is var b && b != "否" ? b : ""))),
            q, ["no", "name"], "value");
    }

    /// Everything the item card shows: the item's fields, its stock and cost figures, and the FactBox counts.
    static object ItemRecord(GlBook gl, IQueryCollection q)
    {
        var i = ItemOf(gl, Str(q, "no"));
        var m = gl.M;
        var asOf = gl.WorkDate;
        string YesNo(bool b) => b ? "是" : "否";
        var iles = gl.ItemIles(i.Id);
        var values = gl.Values.Where(v => v.ItemId == i.Id).ToList();
        var invoiced = gl.InvoicedQtys();
        var y = gl.Stats(i, new DateTime(asOf.Year, 1, 1), asOf);
        var cat = m.Categories.FirstOrDefault(c => c.Code == i.Category);
        var lastPost = iles.Count == 0 ? null : (DateTime?)iles.Max(e => e.Date);
        var rec = R(
            ("no", i.No), ("name", i.Name), ("type", i.Type.Text()), ("baseUnit", i.Unit),
            ("blocked", i.Blocked ? "已冻结" : i.SalesBlocked && i.PurchaseBlocked ? "销售和采购冻结" : i.SalesBlocked ? "销售冻结" : i.PurchaseBlocked ? "采购冻结" : ""),
            ("blockedYesNo", YesNo(i.Blocked)), ("category", CodeName(i.Category, cat?.Description)),
            // 库存
            ("inventory", gl.ItemQty(i.Id)), ("inventoryValue", gl.ItemValue(i.Id)), ("searchDescription", i.Name.ToUpperInvariant()),
            ("netWeight", i.NetWeight), ("grossWeight", i.GrossWeight), ("unitVolume", i.UnitVolume),
            ("lotLines", gl.OnHand(i.Id).Count(x => x.Qty != 0)),
            // 变体 (PurchPricing.cs): how many, and the inventory of each.
            ("variantsCount", GlBook.VariantsOf(i).Count),
            ("inventoryByVariant", GlBook.VariantsOf(i).Count == 0 ? null : string.Join("；", gl.InventoryByVariant(i).OrderBy(x => x.Key, StringComparer.Ordinal)
                .Select(x => $"{(x.Key == "" ? "无变体" : x.Key)} {x.Value.Qty:0.#####}"))),
            // 成本和过账
            ("costingMethod", i.Costing.Text()),
            ("purchVarianceAccount", PurchVarianceText(gl, i)),
            ("standardCost", i.StandardCost), ("unitCost", gl.UnitCost(i)), ("indirectCostPercent", i.IndirectCostPercent),
            ("lastDirectCost", gl.LastDirectCost(i)),
            ("netInvoicedQty", iles.Sum(e => e.FromReceipt ? invoiced.GetValueOrDefault(e.No) : e.Qty)),
            ("costIsAdjusted", YesNo(gl.CostAdjusted(i))), ("costIsPostedToGl", YesNo(gl.CostQueue.All(x => x.ItemId != i.Id))),
            ("genProd", CodeName(i.GenProd, m.GenProdGroups.FirstOrDefault(g => g.Code == i.GenProd)?.Description)),
            ("vatProd", CodeName(i.VatProd, m.VatProdGroups.FirstOrDefault(g => g.Code == i.VatProd)?.Description)),
            ("invGroup", CodeName(i.InvGroup, m.InvGroups.FirstOrDefault(g => g.Code == i.InvGroup)?.Description)),
            ("whtProd", i.WhtProd),
            // 价格和销售
            ("unitPrice", i.UnitPrice), ("priceProfitCalc", i.PriceCalc.Text()), ("profitPercent", gl.ShownProfitPercent(i)),
            ("priceForSales", gl.EffectivePrice(i)), ("salesBlocked", YesNo(i.SalesBlocked)),
            // 补货
            ("purchasingBlocked", YesNo(i.PurchaseBlocked)),
            // 计量单位 (ItemUoms.cs): the defaults of purchase / sales lines
            ("purchUnitOfMeasure", i.PurchUom == "" ? i.Unit : i.PurchUom), ("salesUnitOfMeasure", i.SalesUom == "" ? i.Unit : i.SalesUom),
            // 商品跟踪
            ("trackingCode", i.Tracking.Text()),
            // FactBox: statistics this year (to the work date) and counts
            ("asOf", D(asOf)), ("year", asOf.Year), ("salesThisYear", y.Sales), ("cogsThisYear", y.Cogs), ("profitThisYear", y.Profit),
            ("qtySoldThisYear", y.QtySold), ("qtyBoughtThisYear", y.QtyBought),
            ("ileCount", iles.Count), ("valueEntryCount", values.Count), ("lastPostingDate", D(lastPost)),
            ("pendingAdjustments", gl.PendingAdjustments([i.Id]).Count));
        return R(("record", rec), ("lines", ItemUomRows(gl, i)));
    }

    static object ItemCategories(GlBook gl, IQueryCollection q)
    {
        var (direct, total) = gl.M.CategoryCounts();
        var tree = gl.M.CategoryTree();
        var rows = tree.Select((x, k) => R(("code", x.Cat.Code), ("description", x.Cat.Description), ("parent", x.Cat.Parent), ("indent", x.Depth),
            ("heading", k + 1 < tree.Count && tree[k + 1].Depth > x.Depth),
            ("items", direct.GetValueOrDefault(x.Cat.Code)), ("itemsIncludingChildren", total.GetValueOrDefault(x.Cat.Code))));
        return List(rows, q, ["code", "description"]);
    }

    static object ItemTemplates(GlBook gl, IQueryCollection q)
    {
        var m = gl.M;
        var rows = m.Templates.OrderBy(t => t.Code, StringComparer.Ordinal).Select(t => R(("code", t.Code),
            ("category", CodeName(t.Category, m.Categories.FirstOrDefault(c => c.Code == t.Category)?.Description)), ("costingMethod", t.Costing.Text()),
            ("genProd", t.GenProd), ("invGroup", t.InvGroup), ("vatProd", t.VatProd),
            ("items", m.Items.Count(i => i.Category == t.Category && i.Costing == t.Costing && i.GenProd == t.GenProd && i.InvGroup == t.InvGroup && i.VatProd == t.VatProd))));
        return List(rows, q, ["code", "category"]);
    }

    static object ItemChargeRows(GlBook gl, IQueryCollection q)
    {
        var m = gl.M;
        var assigned = gl.Values.Where(v => v.ChargeNo != null).GroupBy(v => v.ChargeNo!).ToDictionary(g => g.Key, g => g.Sum(v => v.Amount));
        var rows = m.ItemCharges.Select(c => R(("no", c.No), ("description", c.Description),
            ("genProd", CodeName(c.GenProd, m.GenProdGroups.FirstOrDefault(g => g.Code == c.GenProd)?.Description)),
            ("vatProd", CodeName(c.VatProd, m.VatProdGroups.FirstOrDefault(g => g.Code == c.VatProd)?.Description)),
            ("assigned", assigned.GetValueOrDefault(c.No))));
        return List(rows, q, ["no", "description"], "assigned");
    }

    static object Locations(GlBook gl, IQueryCollection q)
    {
        // 库位强制 / 默认库位 / 库位数 (UiWriteWarehouse.cs).
        return List(LocationRows(gl), q, ["code", "name"]);
    }

    /// Large: filtered and sorted on the entries, only the asked page becomes rows (like gl-entries).
    static object ItemLedger(GlBook gl, IQueryCollection q)
    {
        DateTime? from = Date(q, "from"), to = Date(q, "to");
        string? doc = Str(q, "doc"), s = Str(q, "search"), sort = Str(q, "sort"), type = Str(q, "entryType"), loc = Str(q, "location");
        var item = Str(q, "item") is { } no ? ItemOf(gl, no) : null;
        var locId = loc == null ? (int?)null : gl.M.Locations.FirstOrDefault(l => l.Name == loc)?.Id ?? -1;
        int? only = int.TryParse(Str(q, "entryNo"), out var en) ? en : null;
        // entries=1,2,3: the entries of one document line (商品追踪行 on a posted receipt / invoice line).
        var among = Str(q, "entries") is { Length: > 0 } el ? el.Split(',', '，').Select(x => int.TryParse(x.Trim(), out var k) ? k : 0).ToHashSet() : null;
        // 变体代码 filter (PurchPricing.cs): "-" = entries without a variant.
        var variant = Str(q, "variant") is { } vf ? vf == "-" ? "" : vf : null;
        var docs = DocsById(gl);
        var items = gl.M.Items.ToDictionary(i => i.Id);
        GlDoc? DocOf(Ile e) => docs.GetValueOrDefault(e.DocId);
        var rows = (item == null ? (IEnumerable<Ile>)gl.Iles : gl.ItemIles(item.Id))
            .Where(e => (from == null || e.Date >= from) && (to == null || e.Date <= to) && (doc == null || e.DocNo == doc) && (locId == null || e.LocationId == locId)
                && (only == null || e.No == only) && (among == null || among.Contains(e.No)) && (variant == null || (e.VariantCode ?? "") == variant))
            .Where(e => type == null || IleTypeKey(IleType(DocOf(e), e.Qty)) == type)
            .Where(e => s == null || e.DocNo.Contains(s, StringComparison.OrdinalIgnoreCase)
                || items.GetValueOrDefault(e.ItemId)?.Name.Contains(s, StringComparison.OrdinalIgnoreCase) == true
                || items.GetValueOrDefault(e.ItemId)?.No.Contains(s, StringComparison.OrdinalIgnoreCase) == true
                || (e.LotNo ?? e.SerialNo ?? "").Contains(s, StringComparison.OrdinalIgnoreCase))
            .ToList();
        var ids = rows.Select(e => e.No).ToHashSet();
        var vals = gl.Values.Where(v => ids.Contains(v.IleNo)).GroupBy(v => v.IleNo)
            .ToDictionary(g => g.Key, g => (Exp: g.Sum(v => v.ExpectedAmount), Act: g.Sum(v => v.Amount - v.ExpectedAmount), Inv: g.Sum(v => v.InvoicedQty)));
        decimal Invoiced(Ile e) => e.FromReceipt ? vals.GetValueOrDefault(e.No).Inv : e.Qty;
        // 剩余数量 / 未结 (ItemJournals.cs RemainingQtys), worked out for the items on the page only.
        Dictionary<int, decimal>? remaining = null;
        IEnumerable<Ile> sorted = sort switch
        {
            null or "entryNo" => rows.OrderBy(e => e.No),
            "postingDate" => rows.OrderBy(e => e.Date).ThenBy(e => e.No),
            "documentNo" => rows.OrderBy(e => e.DocNo, StringComparer.Ordinal).ThenBy(e => e.No),
            "itemNo" => rows.OrderBy(e => items.GetValueOrDefault(e.ItemId)?.No, StringComparer.Ordinal).ThenBy(e => e.No),
            "quantity" => rows.OrderBy(e => e.Qty).ThenBy(e => e.No),
            "costAmountActual" => rows.OrderBy(e => vals.GetValueOrDefault(e.No).Act).ThenBy(e => e.No),
            _ => throw new ArgumentException($"不能按这一列排序：{sort}")
        };
        if (Bool(q, "desc") == true) sorted = sorted.Reverse();
        var size = Math.Clamp(int.TryParse(Str(q, "pageSize"), out var z) ? z : 200, 1, 1000);
        var p = Math.Max(1, int.TryParse(Str(q, "page"), out var pp) ? pp : 1);
        var pageIles = sorted.Skip((p - 1) * size).Take(size).ToList();
        remaining = pageIles.Select(e => e.ItemId).Distinct().SelectMany(id => gl.RemainingQtys(id)).ToDictionary(kv => kv.Key, kv => kv.Value);
        var page = pageIles.Select(e =>
        {
            var d = DocOf(e);
            var it = items.GetValueOrDefault(e.ItemId);
            var rem = remaining.GetValueOrDefault(e.No);
            var v = vals.GetValueOrDefault(e.No);
            return R(("entryNo", e.No), ("postingDate", D(e.Date)), ("entryType", IleType(d, e.Qty)), ("documentType", gl.DocTypeText(d)), ("documentNo", e.DocNo),
                ("docPage", DocPage(d)), ("itemNo", it?.No), ("description", it?.Name), ("location", gl.M.LocName(e.LocationId)),
                ("lotNo", e.LotNo), ("serialNo", e.SerialNo), ("expirationDate", D(e.Expiry)),
                ("quantity", e.Qty), ("invoicedQuantity", Invoiced(e)), ("unit", it?.Unit),
                ("costAmountExpected", v.Exp), ("costAmountActual", v.Act), ("costAmount", v.Exp + v.Act),
                ("completelyInvoiced", Invoiced(e) == e.Qty ? "是" : "否"), ("account", gl.M.AccLabel(e.InvAccountId)), ("sourceCode", e.SourceCode),
                ("remainingQuantity", rem), ("open", rem != 0 ? "是" : "否"),
                // 来源类型 / 来源编号 (Source Type / No.): the buy-from vendor of a purchase (not its pay-to vendor), the customer of a sale.
                ("sourceType", SourceOf(gl, d).Type), ("sourceNo", SourceOf(gl, d).No), ("variantCode", e.VariantCode));
        }).ToList();
        return R(("total", rows.Count), ("rows", page), ("totals", R(("quantity", rows.Sum(e => e.Qty)), ("invoicedQuantity", rows.Sum(Invoiced)),
            ("costAmountExpected", rows.Sum(e => vals.GetValueOrDefault(e.No).Exp)), ("costAmountActual", rows.Sum(e => vals.GetValueOrDefault(e.No).Act)))));
    }

    static (string? Type, string? No) SourceOf(GlBook gl, GlDoc? d)
    {
        if (d == null || gl.M.ContactById(d.BuyFrom) is not { } c) return (null, null);
        return d.Kind switch
        {
            GlKind.PurchaseInvoice or GlKind.PurchaseCreditMemo or GlKind.PurchaseReceipt or GlKind.ReturnShipment => ("供应商", c.Vend.No),
            GlKind.SalesInvoice or GlKind.SalesCreditMemo or GlKind.SalesShipment or GlKind.SalesReturnReceipt => ("客户", c.Cust.No),
            _ => (null, null)
        };
    }

    /// Large: like item-ledger. Filter by item, item ledger entry, document (the value entry's or its item ledger entry's).
    static object ValueEntries(GlBook gl, IQueryCollection q)
    {
        DateTime? from = Date(q, "from"), to = Date(q, "to");
        string? doc = Str(q, "doc"), s = Str(q, "search"), sort = Str(q, "sort");
        var item = Str(q, "item") is { } no ? ItemOf(gl, no) : null;
        int? ile = int.TryParse(Str(q, "itemLedgerEntryNo"), out var n) ? n : null;
        var kind = Str(q, "kind");
        var docs = DocsById(gl);
        var docsByNo = gl.Docs.GroupBy(d => d.No).ToDictionary(g => g.Key, g => g.First());
        var items = gl.M.Items.ToDictionary(i => i.Id);
        // 存货 - 总账对账 drill-down (reconRow, location) and 总账 - 商品分类账关系 (glEntryNo), InventoryPosting.cs.
        var reconAccs = Str(q, "reconRow") is { } rr ? gl.ReconRowAccounts(rr).ToHashSet() : null;
        var loc = Str(q, "location") is { } ln ? gl.M.Locations.FirstOrDefault(l => l.Name == ln)?.Id ?? -1 : (int?)null;
        var byGl = int.TryParse(Str(q, "glEntryNo"), out var gn) ? gl.Relations().ByGl[gn].ToHashSet() : null;
        var pending = gl.PendingNos();
        var rows = gl.Values
            .Where(v => (item == null || v.ItemId == item.Id) && (ile == null || v.IleNo == ile) && (from == null || v.Date >= from) && (to == null || v.Date <= to))
            .Where(v => (reconAccs == null || gl.IntendedGl(v).Any(x => reconAccs.Contains(x.Acc))) && (loc == null || gl.Iles[v.IleNo - 1].LocationId == loc) && (byGl == null || byGl.Contains(v.No)))
            .Where(v => doc == null || v.DocNo == doc || gl.Iles[v.IleNo - 1].DocNo == doc)
            .Where(v => kind switch { "adjustment" => v.IsAdjustment, "charge" => v.ChargeNo != null, "expected" => v.ExpectedAmount != 0,
                "variance" => v.EntryType == ValueEntryType.Variance, "revaluation" => v.EntryType == ValueEntryType.Revaluation,
                "notPosted" => pending.Contains(v.No), _ => true })
            .Where(v => s == null || v.DocNo.Contains(s, StringComparison.OrdinalIgnoreCase) || items.GetValueOrDefault(v.ItemId)?.Name.Contains(s, StringComparison.OrdinalIgnoreCase) == true
                || items.GetValueOrDefault(v.ItemId)?.No.Contains(s, StringComparison.OrdinalIgnoreCase) == true || (v.ChargeNo ?? "").Contains(s, StringComparison.OrdinalIgnoreCase))
            .ToList();
        IEnumerable<ValueEntry> sorted = sort switch
        {
            null or "entryNo" => rows.OrderBy(v => v.No),
            "postingDate" => rows.OrderBy(v => v.Date).ThenBy(v => v.No),
            "documentNo" => rows.OrderBy(v => v.DocNo, StringComparer.Ordinal).ThenBy(v => v.No),
            "itemNo" => rows.OrderBy(v => items.GetValueOrDefault(v.ItemId)?.No, StringComparer.Ordinal).ThenBy(v => v.No),
            "itemLedgerEntryNo" => rows.OrderBy(v => v.IleNo).ThenBy(v => v.No),
            "costAmountActual" => rows.OrderBy(v => v.ActualAmount).ThenBy(v => v.No),
            _ => throw new ArgumentException($"不能按这一列排序：{sort}")
        };
        if (Bool(q, "desc") == true) sorted = sorted.Reverse();
        var size = Math.Clamp(int.TryParse(Str(q, "pageSize"), out var z) ? z : 200, 1, 1000);
        var p = Math.Max(1, int.TryParse(Str(q, "page"), out var pp) ? pp : 1);
        // 销售金额（实际）(Sales Amount (Actual)): a sales line's net amount (LCY) on the value entry that posted its item ledger entry; minus on a credit memo.
        var firstValue = gl.Values.Where(v => !v.IsAdjustment).GroupBy(v => v.IleNo).ToDictionary(g => g.Key, g => g.First().No);
        var salesAmount = new Dictionary<int, decimal>();
        foreach (var sd in gl.Docs.Where(x => x.Posted && x.Kind is GlKind.SalesInvoice or GlKind.SalesCreditMemo))
            foreach (var l in sd.Lines.Where(x => x.IleNo != 0 && firstValue.ContainsKey(x.IleNo)))
                salesAmount[firstValue[l.IleNo]] = salesAmount.GetValueOrDefault(firstValue[l.IleNo]) + (sd.Kind == GlKind.SalesInvoice ? l.NetAmount : -l.NetAmount);
        var page = sorted.Skip((p - 1) * size).Take(size).Select(v =>
        {
            var e = gl.Iles[v.IleNo - 1];
            var d = docsByNo.GetValueOrDefault(v.DocNo) ?? docs.GetValueOrDefault(e.DocId);
            var it = items.GetValueOrDefault(v.ItemId);
            var valued = v.InvoicedQty != 0 ? v.InvoicedQty : v.IleQty;
            return R(("entryNo", v.No), ("postingDate", D(v.Date)), ("valuationDate", D(v.ValuationDate)), ("itemLedgerEntryType", IleType(docs.GetValueOrDefault(e.DocId), e.Qty)),
                ("entryType", v.EntryType.Text()), ("entryTypeKey", v.EntryType.Key()), ("adjustment", v.IsAdjustment ? "是" : "否"), ("isAdjustment", v.IsAdjustment),
                ("documentType", docsByNo.ContainsKey(v.DocNo) ? gl.DocTypeText(d) : v.IsAdjustment ? "成本调整" : v.EntryType == ValueEntryType.Revaluation ? "重估" : null), ("documentNo", v.DocNo),
                ("docPage", DocPage(docsByNo.GetValueOrDefault(v.DocNo))), ("itemNo", it?.No), ("description", it?.Name), ("location", gl.M.LocName(e.LocationId)),
                ("itemLedgerEntryQuantity", v.IleQty), ("invoicedQuantity", v.InvoicedQty), ("valuedQuantity", valued),
                // BC: Cost per Unit = the actual cost of an invoiced entry, else its expected cost, over the valued quantity.
                ("costPerUnit", valued == 0 ? null : Math.Round((v.InvoicedQty != 0 ? v.ActualAmount : v.ExpectedAmount) / valued, 4, MidpointRounding.AwayFromZero)),
                ("salesAmountActual", salesAmount.GetValueOrDefault(v.No)),
                ("costAmountExpected", v.ExpectedAmount), ("costAmountActual", v.ActualAmount),
                // 成本金额（非存货）: no non-inventoriable costs (BC: assembly resources / services) are valued in this prototype.
                ("costAmountNonInvtbl", 0m),
                ("costPostedToGl", GlBook.CostPostedToGl(v, pending)), ("expectedCostPostedToGl", GlBook.ExpectedCostPostedToGl(v, pending)), ("expectedCost", v.ExpectedCost ? "是" : "否"),
                ("itemChargeNo", v.ChargeNo), ("itemLedgerEntryNo", v.IleNo), ("account", gl.M.AccLabel(v.InvAccountId)), ("sourceCode", v.SourceCode),
                ("variantCode", v.VariantCode ?? e.VariantCode));
        }).ToList();
        return R(("total", rows.Count), ("rows", page), ("totals", R(("costAmountExpected", rows.Sum(v => v.ExpectedAmount)), ("costAmountActual", rows.Sum(v => v.ActualAmount)),
            ("costPostedToGl", rows.Sum(v => GlBook.CostPostedToGl(v, pending))), ("expectedCostPostedToGl", rows.Sum(v => GlBook.ExpectedCostPostedToGl(v, pending))),
            ("itemLedgerEntryQuantity", rows.Sum(v => v.IleQty)), ("invoicedQuantity", rows.Sum(v => v.InvoicedQty)))));
    }

    /// 存货估价 (BC report 1001 Inventory Valuation): per item, at the starting date, increases and decreases in the period, and at the ending date.
    /// Quantity by item ledger entry date, value by value entry posting date (its total = 期末价值 here).
    static object InventoryValuation(GlBook gl, IQueryCollection q)
    {
        var asOf = Date(q, "asOf") ?? gl.WorkDate;
        var start = Date(q, "from");
        if (start > asOf) throw new ArgumentException("起始日期晚于结束日期");
        // 按变体细分 (Breakdown by Variants, PurchPricing.cs): one row per item and variant.
        if (Bool(q, "byVariant") == true) return InventoryValuationByVariant(gl, q, asOf, start);
        var end = gl.InventoryValuation(asOf).ToDictionary(r => r.Item.Id);
        var before = start is { } f ? gl.InventoryValuation(f.AddDays(-1)).ToDictionary(r => r.Item.Id) : new Dictionary<int, ValuationRow>();
        var inbound = new Dictionary<int, (decimal Qty, decimal Value)>();
        var outbound = new Dictionary<int, (decimal Qty, decimal Value)>();
        bool In(DateTime d) => (start == null || d >= start) && d <= asOf;
        foreach (var e in gl.Iles.Where(e => In(e.Date)))
        {
            var t = e.Qty >= 0 ? inbound : outbound;
            var x = t.GetValueOrDefault(e.ItemId);
            t[e.ItemId] = (x.Qty + Math.Abs(e.Qty), x.Value);
        }
        foreach (var v in gl.Values.Where(v => In(v.Date)))
        {
            var t = gl.Iles[v.IleNo - 1].Qty >= 0 ? inbound : outbound;
            var x = t.GetValueOrDefault(v.ItemId);
            t[v.ItemId] = (x.Qty, x.Value + (t == inbound ? v.Amount : -v.Amount));
        }
        var ids = end.Keys.Union(before.Keys).Union(inbound.Keys).Union(outbound.Keys).ToHashSet();
        var rows = gl.M.Items.Where(i => ids.Contains(i.Id)).OrderBy(i => i.No, StringComparer.Ordinal).Select(i =>
        {
            var b = before.GetValueOrDefault(i.Id);
            var e = end.GetValueOrDefault(i.Id);
            var inc = inbound.GetValueOrDefault(i.Id);
            var dec = outbound.GetValueOrDefault(i.Id);
            return R(("no", i.No), ("description", i.Name), ("unit", i.Unit), ("costingMethod", i.Costing.Text()),
                ("startQty", b?.Qty ?? 0), ("startValue", b?.Total ?? 0), ("incQty", inc.Qty), ("incValue", inc.Value), ("decQty", dec.Qty), ("decValue", dec.Value),
                ("endQty", e?.Qty ?? 0), ("endValue", e?.Total ?? 0), ("expected", e?.Expected ?? 0), ("actual", e?.Actual ?? 0), ("invoicedQty", e?.InvoicedQty ?? 0),
                ("asOf", D(asOf)), ("from", D(start)));
        }).Where(r => new[] { "startQty", "startValue", "incQty", "incValue", "decQty", "decValue", "endQty", "endValue" }.Any(k => r[k] is decimal d && d != 0));
        return List(rows, q, ["no", "description"], "startValue", "incValue", "decValue", "endValue", "expected", "actual");
    }

    static object ReceivedNotInvoiced(GlBook gl, IQueryCollection q)
    {
        var asOf = Date(q, "asOf") ?? gl.WorkDate;
        var rows = gl.ReceivedNotInvoiced(asOf).Select(r =>
        {
            var it = gl.M.ItemById(r.Ile.ItemId);
            var c = gl.M.ContactById(r.Doc.BuyFrom);
            return R(("receipt", r.Doc.No), ("docPage", DocPage(r.Doc)), ("date", D(r.Ile.Date)), ("vendorNo", c?.Vend.No), ("vendor", c?.Name),
                ("itemNo", it?.No), ("item", it?.Name), ("itemLedgerEntryNo", r.Ile.No), ("location", gl.M.LocName(r.Ile.LocationId)),
                ("quantity", r.Qty), ("invoicedQuantity", r.Invoiced), ("quantityNotInvoiced", r.Open), ("unit", it?.Unit), ("expectedCost", r.ExpectedOpen),
                ("asOf", D(asOf)));
        });
        return List(rows, q, ["receipt", "vendor", "item", "itemNo"], "expectedCost");
    }

    static object LandedCost(GlBook gl, IQueryCollection q)
    {
        var names = gl.M.ItemCharges.ToDictionary(c => c.No, c => c.Description);
        var rows = gl.LandedCosts(Str(q, "doc")).Select(r =>
        {
            var it = gl.M.ItemById(r.Ile.ItemId);
            return R(("doc", r.Doc.No), ("docPage", DocPage(r.Doc)), ("docType", gl.DocTypeText(r.Doc)), ("date", D(r.Ile.Date)), ("itemLedgerEntryNo", r.Ile.No),
                ("itemNo", it?.No), ("item", it?.Name), ("quantity", r.Ile.Qty), ("unit", it?.Unit),
                ("goods", r.Goods), ("expectedPart", r.ExpectedPart), ("charges", r.Charges.Values.Sum()),
                ("chargeDetail", string.Join("；", r.Charges.Select(kv => $"{names.GetValueOrDefault(kv.Key, kv.Key)} {kv.Value:0.##}"))),
                ("total", r.Total), ("unitCost", r.Ile.Qty == 0 ? 0 : Math.Round(r.Total / r.Ile.Qty, 4, MidpointRounding.AwayFromZero)),
                ("laterAdjustments", r.Adjust));
        });
        return List(rows, q, ["doc", "item", "itemNo", "chargeDetail"], "goods", "expectedPart", "charges", "total", "laterAdjustments");
    }
}
