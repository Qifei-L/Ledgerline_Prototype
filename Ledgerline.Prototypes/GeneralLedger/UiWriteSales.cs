using System.Text.Json.Nodes;

namespace Ledgerline.Prototypes.GeneralLedger;

/// Sales's writes and actions for the desktop, on the drafts of SalesDocs.cs (mirrors UiWritePurchasing.cs):
///   write sales-draft            key { no }; insert takes params / values.type; values keyed like the document page's fields
///   write sales-draft-line       key { lineNo }, params { no }; values keyed like the lines' columns
///   write sales-tracking-line    key { entryNo }, params { no, lineNo }   (商品追踪行, SalesTracking.cs)
///   run sales-new { type, customer? } / customer-new-sales-doc { customer, type }
///   run sales-release / sales-reopen { no }
///   run sales-copy-document { no, fromNo, includeHeader }
///   run sales-get-posted-lines { no, from: "SI-001,SHPT-001" }
///   run sales-post { no, option: ship | invoice | shipAndInvoice; return order: receive | invoice | receiveAndInvoice } (preview supported)
///   run sales-make-order { no }                       销售报价 → 销售订单 (SalesReturns.cs)
///   run sales-undo-shipment / sales-undo-return-receipt { no, lineNo }   on a posted shipment / return receipt line
///   run sales-tracking-open { no, lineNo } / sales-tracking-select { no, lineNo, serialNo | lotNo }
/// Read sources: UiDataSalesDrafts.cs.
public static class UiWriteSales
{
    public static void Register()
    {
        UiWrite.Writes["sales-draft"] = Header;
        UiWrite.Writes["sales-draft-line"] = Line;
        UiWrite.Writes["sales-tracking-line"] = TrackingWrite;
        UiWrite.Runs["sales-new"] = (gl, r) => gl.SalesUnit(() => New(gl, r.Params.Str("type"), r.Params.Str("customer")));
        UiWrite.Runs["customer-new-sales-doc"] = (gl, r) => gl.SalesUnit(() => New(gl, r.Params.Str("type"),
            r.Params.Str("customer") ?? r.Params.Str("no") ?? throw new UiFieldException("customer", "请先选一个客户")));
        UiWrite.Runs["sales-release"] = (gl, r) => Run(gl, r, d => gl.ReleaseSales(d));
        UiWrite.Runs["sales-reopen"] = (gl, r) => Run(gl, r, d => gl.ReopenSales(d));
        UiWrite.Runs["sales-copy-document"] = (gl, r) => Run(gl, r, d => gl.CopySalesDocument(d,
            r.Params.Str("fromNo") ?? throw new UiFieldException("fromNo", "请在「来源单据编号」填要复制的单据编号"), r.Params.Bool("includeHeader") ?? true));
        UiWrite.Runs["sales-get-posted-lines"] = (gl, r) => Run(gl, r, d => gl.GetSalesLinesToReverse(d, FromList(r.Params)));
        UiWrite.Runs["sales-post"] = (gl, r) => Run(gl, r, d => gl.PostSalesDraft(d, r.Params.Str("option")));
        UiWrite.Runs["sales-make-order"] = (gl, r) => Run(gl, r, d => gl.MakeSalesOrder(d));
        UiWrite.Runs["sales-undo-shipment"] = (gl, r) => Undo(gl, r, GlKind.SalesShipment);
        UiWrite.Runs["sales-undo-return-receipt"] = (gl, r) => Undo(gl, r, GlKind.SalesReturnReceipt);
        UiWrite.Runs["sales-tracking-open"] = (gl, r) => Line(gl, r, (d, l) =>
        {
            gl.SalesTrackedItem(d, l);
            return new { message = $"打开第 {l.LineNo} 行的商品追踪行", open = TrackingPage(d, l) };
        });
        UiWrite.Runs["sales-tracking-select"] = (gl, r) => Line(gl, r, (d, l) =>
        {
            var t = gl.SelectSalesTrackEntry(d, l, r.Params.Str("lotNo"), r.Params.Str("serialNo"));
            return new { message = $"已选择 {t.SerialNo ?? t.LotNo}（{t.Qty:0.#####}）", open = (object?)null };
        });
    }

    static object New(GlBook gl, string? type, string? customer)
    {
        var d = gl.NewSalesDraft(SalesText.ParseSalesType(type));
        if (!string.IsNullOrEmpty(customer)) gl.SetCustomer(d, customer);
        return new { message = $"已新建{d.Type.Text()} {d.No}", open = new { page = d.Type.Page(), @params = new Dictionary<string, string> { ["no"] = d.No } } };
    }

    static object TrackingPage(SalesDraft d, SalesDraftLine l) =>
        new { page = "ar.item-tracking-lines", @params = new Dictionary<string, string> { ["no"] = d.No, ["lineNo"] = l.LineNo.ToString() } };

    static IEnumerable<string> FromList(JsonObject? p) => p.Get("from") switch
    {
        JsonArray a => a.Select(x => x?.ToString() ?? ""),
        _ => (p.Str("from") ?? p.Str("sourceDocNo") ?? throw new UiFieldException("from", "请在「来源单据编号」填要获取行的已过账销售发票 / 发货编号")).Split(',', '，', ' ', ';', '；')
    };

    static object Run(GlBook gl, RunReq r, Func<SalesDraft, PurchResult> f) => gl.SalesUnit(() =>
    {
        var res = f(gl.SalesDraft(r.Params.Str("no")));
        return (object)new { message = res.Message, open = res.Open };
    });

    static object Undo(GlBook gl, RunReq r, GlKind kind) => gl.SalesUnit(() =>
    {
        var doc = gl.Doc(r.Params.Str("no") ?? "") is { Posted: true } x && x.Kind == kind ? x : throw new UiFieldException("no", $"找不到已过账的{kind.Text()}：{r.Params.Str("no")}");
        var res = gl.SalesUndoLine(doc, r.Params.Int("lineNo") ?? throw new UiFieldException("lineNo", "请先选一行"));
        return (object)new { message = res.Message, open = res.Open };
    });

    static object Line(GlBook gl, RunReq r, Func<SalesDraft, SalesDraftLine, object> f) => gl.SalesUnit(() =>
    {
        var d = gl.SalesDraft(r.Params.Str("no"));
        return f(d, gl.SalesLine(d, r.Params.Int("lineNo") ?? throw new UiFieldException("lineNo", "请先选一行")));
    });

    static void OnField(string k, Action set)
    {
        try { set(); }
        catch (ArgumentException e) when (e is not UiFieldException) { throw new UiFieldException(k, e.Message); }
    }

    // ---------- header ----------

    /// Fields that may change on a released document (BC lets you set what to post and its posting date without reopening).
    static readonly HashSet<string> ReleasedOk = ["sourceDocNo", "postingDate", "externalDocumentNo", "assignedUserId", "yourReference", "postingDescription",
        "qtyToShip", "qtyToInvoice", "returnQtyToReceive", "binCode", "shipmentDate"];

    static void CheckStatus(SalesDraft d, IEnumerable<string> keys)
    {
        if (d.Status == SalesStatus.Open) return;
        if (keys.FirstOrDefault(k => !ReleasedOk.Contains(k)) is { } bad)
            throw new UiFieldException(bad, $"{d.Type.Text()} {d.No} 的状态是「{d.Status.Text()}」，必须是「未结」才能修改（BC：Status must be equal to 'Open'）");
    }

    static object Header(GlBook gl, WriteReq r) => gl.SalesUnit(() =>
    {
        var v = r.Values;
        SalesDraft d;
        switch (r.Op)
        {
            case "insert":
                // 编号 typed on a new document: only with 手工编号 on the series (BC: TestManual on No.).
                var type = SalesText.ParseSalesType(r.Params.Str("type") ?? v.Str("type") ?? r.Key.Str("type"));
                try { d = gl.NewSalesDraft(type, v.Str("no")); }
                catch (ArgumentException e) when (e is not UiFieldException) { throw new UiFieldException("no", e.Message); }
                v?.Remove("no");
                break;
            case "update": d = gl.SalesDraft(r.Key.Str("no")); break;
            case "delete":
                d = gl.SalesDraft(r.Key.Str("no"));
                if (d.Status != SalesStatus.Open) throw new ArgumentException($"{d.No} 的状态是「{d.Status.Text()}」，先重新打开才能删除");
                gl.DeleteSalesDraft(d);
                return (object)new { record = (object?)null, rows = new List<object>(), deleted = d.No };
            default: throw new UiFieldException("op", $"op 看不懂：{r.Op}（insert / update / delete）");
        }
        var keys = v?.Select(kv => kv.Key).Where(k => k != "type").ToList() ?? [];
        CheckStatus(d, keys);
        // The customers first: they fill currency, payment terms, prices incl. VAT and location that other fields may then change.
        foreach (var k in keys.OrderBy(k => k is "sellToCustomerNo" or "sellToCustomerName" ? 0 : k == "billToCustomerNo" ? 1 : k == "documentDate" ? 2 : 3))
            OnField(k, () => SetHeader(gl, d, k, v));
        return UiData.SalesDraftOut(gl, d);
    });

    static void SetHeader(GlBook gl, SalesDraft d, string k, JsonObject? v)
    {
        var m = gl.M;
        string S() => v.Str(k) ?? "";
        DateTime Dt() => v.Date(k) ?? throw new UiFieldException(k, "日期不能为空");
        switch (k)
        {
            case "sellToCustomerNo":
            case "sellToCustomerName":
                if (S() != "") gl.SetCustomer(d, S());
                break;
            case "billToCustomerNo": gl.SetBillTo(d, S()); break;
            case "orderDate": d.OrderDate = Dt(); break;
            case "documentDate": d.DocumentDate = Dt(); gl.CalcSalesDueDate(d); break;
            case "postingDate": d.PostingDate = Dt(); break;
            case "dueDate": d.DueDate = v.Date(k); break;
            case "shipmentDate":
                var old = d.ShipmentDate;
                d.ShipmentDate = v.Date(k);
                foreach (var l in d.Lines.Where(l => l.ShipmentDate == old)) l.ShipmentDate = d.ShipmentDate;
                break;
            case "locationCode":
                if (d.Lines.Any(l => l.QtyShipped != 0 || l.ReturnQtyReceived != 0 || l.Tracking.Count > 0)) throw new UiFieldException(k, "已经发货或选了序列号 / 批号的单据不能改位置");
                d.LocationId = S() == "" ? 0 : (m.Locations.FirstOrDefault(x => x.Name == S()) ?? throw new UiFieldException(k, $"找不到位置：{S()}")).Id;
                foreach (var l in d.Lines.Where(l => l.Type == SalesLineType.Item && l.No != ""))
                    l.BinCode = m.Items.FirstOrDefault(i => i.No == l.No) is { Type: ItemType.Inventory } it ? gl.DefaultBin(it.Id, d.LocationId) : null;
                break;
            case "currencyCode":
                if (d.Lines.Any(l => l.QtyShipped != 0 || l.QtyInvoiced != 0 || l.ReturnQtyReceived != 0)) throw new UiFieldException(k, "已经过账过的单据不能改币种");
                if (d.Lines.Any(l => l.No != "")) throw new UiFieldException(k, "单据已经有行：先删掉行再改币种（BC 会按新币种重算行）");
                if (S() != "" && S() != gl.Company.Currency) gl.Cur(S());
                d.Currency = S() == gl.Company.Currency ? "" : S();
                break;
            case "pricesIncludingVat": gl.SetPricesInclVat(d, v.Bool(k) ?? S() is "是" or "true"); break;
            case "paymentTermsCode": gl.Terms(S()); d.PaymentTerms = S(); gl.CalcSalesDueDate(d); break;
            case "externalDocumentNo": d.ExternalDocNo = S(); break;
            case "yourReference": d.YourReference = S() == "" ? null : S(); break;
            case "postingDescription": d.PostingDescription = S() == "" ? null : S(); break;
            case "assignedUserId": d.AssignedUser = S(); break;
            case "sellToContact": d.ContactName = S() == "" ? null : S(); break;
            case "quoteValidUntilDate":
                if (d.Type != SalesDocType.Quote) throw new UiFieldException(k, "只有销售报价有报价有效期至");
                d.QuoteValidUntil = v.Date(k);
                break;
            case "sourceDocNo": d.SourceDocNo = S(); break;
            case "shortcutDimension1Code": d.Dept = S() == "" ? null : S(); break;
            case "shortcutDimension2Code": d.Project = S() == "" ? null : S(); break;
            case "appliesToDocNo":
                if (!d.Type.Inbound()) throw new UiFieldException(k, "只有销售贷项通知单和销售退货订单有核销到单据编号");
                if (S() != "" && !(gl.Doc(S()) is { Posted: true, Kind: GlKind.SalesInvoice } inv && inv.ContactId == d.BillTo))
                    throw new UiFieldException(k, $"{S()} 不是这个客户的已过账销售发票");
                d.AppliesToDocNo = S() == "" ? "" : gl.Doc(S())!.No;
                break;
            default: throw new UiFieldException(k, $"字段 {k} 不能在这里修改");
        }
    }

    // ---------- lines ----------

    static readonly string[] LineOrder = ["type", "no", "variantCode", "description", "unitOfMeasureCode", "quantity", "unitPrice", "lineDiscountPercent"];

    static object Line(GlBook gl, WriteReq r) => gl.SalesUnit(() =>
    {
        var d = gl.SalesDraft(r.Params.Str("no") ?? r.Key.Str("docNo"));
        var v = r.Values;
        var keys = v?.Select(kv => kv.Key).ToList() ?? [];
        SalesDraftLine l;
        switch (r.Op)
        {
            case "insert":
                CheckStatus(d, ["no"]);
                l = gl.NewSalesLine(d, r.Key.Int("lineNo"));
                break;
            case "update":
                l = gl.SalesLine(d, r.Key.Int("lineNo") ?? throw new UiFieldException("lineNo", "请给行号（lineNo）"));
                CheckStatus(d, keys);
                if (l.Type == SalesLineType.Comment && keys.FirstOrDefault(k => k is not ("description" or "lineNo" or "type")) is { } bad)
                    throw new UiFieldException(bad, "这是说明行（类型为空），只能改说明");
                break;
            case "delete":
                l = gl.SalesLine(d, r.Key.Int("lineNo") ?? throw new UiFieldException("lineNo", "请给行号（lineNo）"));
                CheckStatus(d, ["no"]);
                if (l.QtyShipped != 0 || l.QtyInvoiced != 0 || l.ReturnQtyReceived != 0) throw new ArgumentException($"第 {l.LineNo} 行已经过账过（已发货 / 已收货 / 已开票），不能删除");
                d.Lines.Remove(l);
                return UiData.SalesDraftOut(gl, d);
            default: throw new UiFieldException("op", $"op 看不懂：{r.Op}（insert / update / delete）");
        }
        foreach (var k in keys.OrderBy(k => Array.IndexOf(LineOrder, k) is var i && i >= 0 ? i : LineOrder.Length)) OnField(k, () => SetLine(gl, d, l, k, v));
        var o = UiData.SalesDraftOut(gl, d);
        o["key"] = new Dictionary<string, object> { ["lineNo"] = l.LineNo };
        return o;
    });

    static void SetLine(GlBook gl, SalesDraft d, SalesDraftLine l, string k, JsonObject? v)
    {
        string S() => v.Str(k) ?? "";
        decimal N() => v.Dec(k) ?? 0;
        switch (k)
        {
            case "type":
                var t = SalesText.ParseSalesLineType(S());
                if (t != l.Type && l.No != "") throw new UiFieldException(k, "行已经有编号，不能再改类型：删掉这一行重新加");
                l.Type = t;
                break;
            case "no":
                if (S() == "") throw new UiFieldException(k, "编号不能为空");
                gl.SetSalesLineNo(d, l, S());
                break;
            case "variantCode":
                if (l.Type != SalesLineType.Item || l.No == "") throw new UiFieldException(k, "只有商品行有变体代码（先填编号）");
                if (l.QtyShipped != 0 || l.QtyInvoiced != 0 || l.ReturnQtyReceived != 0) throw new UiFieldException(k, "这一行已经过账过，不能改变体代码");
                l.VariantCode = GlBook.CheckVariant(GlOps.FindItem(gl.M, l.No), S(), k);
                break;
            case "description": l.Description = S(); break;
            case "unitOfMeasureCode": gl.SetSalesLineUom(d, l, S()); break;
            case "quantity": gl.SetSalesQuantity(d, l, N()); break;
            case "unitPrice":
                if (N() < 0) throw new UiFieldException(k, "单价不能是负数");
                l.UnitPrice = N();
                break;
            case "unitCostLcy":
                if (N() < 0) throw new UiFieldException(k, "单位成本不能是负数");
                l.UnitCostLcy = N();
                break;
            case "lineDiscountPercent":
                if (N() is < 0 or > 100) throw new UiFieldException(k, "行折扣 % 要在 0 ~ 100");
                l.LineDiscountPct = N();
                break;
            case "qtyToShip": gl.SetQtyToShip(d, l, N()); break;
            case "qtyToInvoice": gl.SetSalesQtyToInvoice(d, l, N()); break;
            case "returnQtyToReceive": gl.SetReturnQtyToReceive(d, l, N()); break;
            case "shipmentDate": l.ShipmentDate = v.Date(k); break;
            case "binCode":
                if (S() != "" && (l.Type != SalesLineType.Item || l.No == "")) throw new UiFieldException(k, "只有商品行有库位代码（先填编号）");
                l.BinCode = gl.CheckBinCode(d.LocationId, S(), k);
                break;
            case "vatProdPostingGroup":
                if (S() != "" && gl.M.VatProdGroups.All(g => g.Code != S())) throw new UiFieldException(k, $"找不到增值税产品过账组：{S()}");
                l.VatProd = S();
                break;
            case "shortcutDimension1Code": l.Dept = S() == "" ? null : S(); break;
            case "shortcutDimension2Code": l.Project = S() == "" ? null : S(); break;
            case "applToItemEntry":
            {
                if (d.Type.Inbound()) throw new UiFieldException(k, "贷项通知单 / 退货订单的行用「应用自商品分录」");
                var n = v.Int(k) ?? 0;
                if (n != 0 && (n < 1 || n > gl.Iles.Count || gl.Iles[n - 1].Qty <= 0 || gl.M.ItemById(gl.Iles[n - 1].ItemId)?.No != l.No))
                    throw new UiFieldException(k, $"商品分类账分录 {n} 不是这一行商品的入库分录");
                l.ApplToItemEntry = n;
                break;
            }
            case "applFromItemEntry":
            {
                if (!d.Type.Inbound()) throw new UiFieldException(k, "只有销售贷项通知单和销售退货订单的行有应用自商品分录");
                var n = v.Int(k) ?? 0;
                if (n != 0 && (n < 1 || n > gl.Iles.Count || gl.Iles[n - 1].Qty >= 0 || gl.M.ItemById(gl.Iles[n - 1].ItemId)?.No != l.No))
                    throw new UiFieldException(k, $"商品分类账分录 {n} 不是这一行商品的出库（销售）分录");
                l.ApplFromItemEntry = n;
                break;
            }
            case "lineNo": break;
            default: throw new UiFieldException(k, $"行字段 {k} 不能在这里修改");
        }
    }

    // ---------- 商品追踪行 ----------

    static object TrackingWrite(GlBook gl, WriteReq r) => gl.SalesUnit(() =>
    {
        var d = gl.SalesDraft(r.Params.Str("no"));
        var l = gl.SalesLine(d, r.Params.Int("lineNo") ?? throw new UiFieldException("lineNo", "请先选一行"));
        if (d.Status != SalesStatus.Open && r.Op != "update") throw new ArgumentException($"{d.No} 已发布：先重新打开才能增删追踪行");
        PurchTrackLine t;
        switch (r.Op)
        {
            case "insert": t = gl.NewSalesTrackLine(d, l); break;
            case "update": t = gl.SalesTrackLine(l, r.Key.Int("entryNo") ?? throw new UiFieldException("entryNo", "请给追踪行号（entryNo）")); break;
            case "delete":
                gl.DeleteSalesTrackLine(l, gl.SalesTrackLine(l, r.Key.Int("entryNo") ?? throw new UiFieldException("entryNo", "请给追踪行号（entryNo）")));
                return (object)UiData.SalesTrackingOut(gl, d, l);
            default: throw new UiFieldException("op", $"op 看不懂：{r.Op}（insert / update / delete）");
        }
        var v = r.Values;
        foreach (var k in (v?.Select(kv => kv.Key).ToList() ?? []).OrderBy(k => k is "serialNo" or "lotNo" ? 0 : k == "applToItemEntry" ? 1 : 2))
            gl.SetSalesTrackField(d, l, t, k, v.Str(k), k is "quantityBase" or "qtyToHandleBase" or "qtyToInvoiceBase" or "applToItemEntry" ? v.Dec(k) ?? 0 : null, k == "expirationDate" ? v.Date(k) : null);
        var o = UiData.SalesTrackingOut(gl, d, l);
        o["key"] = new Dictionary<string, object> { ["entryNo"] = t.EntryNo };
        return o;
    });
}
