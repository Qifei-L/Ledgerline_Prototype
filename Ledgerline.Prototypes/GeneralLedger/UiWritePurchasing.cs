using System.Text.Json.Nodes;

namespace Ledgerline.Prototypes.GeneralLedger;

/// Purchasing's writes and actions for the desktop (docs/ui-skeleton.md §7), on the drafts of PurchaseDocs.cs.
///   write purchase-draft       key { no }; insert takes params / values.type; values keyed like the document page's fields
///   write purchase-draft-line  key { no, lineNo }; values keyed like the lines' columns
///   run purchase-release / purchase-reopen / purchase-make-order          { no }
///   run purchase-copy-document     { no, fromNo, includeHeader }
///   run purchase-get-posted-lines  { no, from: "RCPT-001,PI-002" }
///   run purchase-post              { no, option: receive | invoice | receiveAndInvoice | ship | shipAndInvoice } (preview supported)
///   run purchase-post-prepayment   { no, option: invoice | creditMemo } (预付款发票 / 预付款贷项通知单 of an order; preview supported)
///   approvals (send / cancel / approve / reject / delegate, approval user setup): UiWriteApprovals.cs
/// Writes answer the document as the purchase-draft source does ({ record, lines, rows }).
public static class UiWritePurchasing
{
    public static void Register()
    {
        UiWrite.Writes["purchase-draft"] = Header;
        UiWrite.Writes["purchase-draft-line"] = Line;
        UiWrite.Runs["purchase-new"] = (gl, r) => gl.PurchUnit(() =>
        {
            var d = gl.NewDraft(PurchText.ParseType(r.Params.Str("type")));
            return (object)new { message = $"已新建{d.Type.Text()} {d.No}", open = new { page = d.Type.Page(), @params = new Dictionary<string, string> { ["no"] = d.No } } };
        });
        UiWrite.Runs["purchase-release"] = (gl, r) => Run(gl, r, d => gl.Release(d));
        UiWrite.Runs["purchase-reopen"] = (gl, r) => Run(gl, r, d => gl.Reopen(d));
        UiWrite.Runs["purchase-make-order"] = (gl, r) => Run(gl, r, d => gl.MakeOrder(d));
        UiWrite.Runs["purchase-copy-document"] = (gl, r) => Run(gl, r, d => gl.CopyDocument(d,
            r.Params.Str("fromNo") ?? throw new UiFieldException("fromNo", "请填要复制的单据编号"), r.Params.Bool("includeHeader") ?? true));
        UiWrite.Runs["purchase-get-posted-lines"] = (gl, r) => Run(gl, r, d => gl.GetPostedLinesToReverse(d, FromList(r.Params)));
        UiWrite.Runs["purchase-post"] = (gl, r) => Run(gl, r, d => gl.PostDraft(d, r.Params.Str("option")));
        UiWrite.Runs["purchase-post-prepayment"] = (gl, r) => Run(gl, r, d => gl.PostPrepayment(d, r.Params.Str("option") switch
        {
            null or "" or "invoice" => false, "creditMemo" => true,
            var o => throw new UiFieldException("option", $"预付款过账选项看不懂：{o}（invoice / creditMemo）")
        }));
        // 审批 (Approvals.cs, UiWriteApprovals.cs)
        UiWriteApprovals.Register();
        // 核销 / 撤销核销 / 冲销交易 on vendor ledger entries (VendorApply.cs)
        UiWriteVendorApply.Register();
        // 商品追踪行, 获取收货 / 退货发货行, 撤销收货 / 退货发货, 更正 / 取消已过账发票 (PurchTracking.cs, UiWritePurchTracking.cs)
        UiWritePurchTracking.Register();
    }

    static IEnumerable<string> FromList(JsonObject? p) => p.Get("from") switch
    {
        JsonArray a => a.Select(x => x?.ToString() ?? ""),
        _ => (p.Str("from") ?? throw new UiFieldException("from", "请填要获取行的已过账单据编号")).Split(',', '，', ' ', ';', '；')
    };

    static object Run(GlBook gl, RunReq r, Func<PurchDraft, PurchResult> f) => gl.PurchUnit(() =>
    {
        var res = f(gl.Draft(r.Params.Str("no")));
        return (object)new { message = res.Message, open = res.Open };
    });

    /// A refusal while setting a field belongs to that field (the desktop marks it).
    static void OnField(string k, Action set)
    {
        try { set(); }
        catch (ArgumentException e) when (e is not UiFieldException) { throw new UiFieldException(k, e.Message); }
    }

    // ---------- header ----------

    /// Fields that may change on a released document too (BC lets you set what to post and its posting date without reopening).
    static readonly HashSet<string> ReleasedOk = ["sourceDocNo", "postingDate", "vendorInvoiceNo", "vendorCrMemoNo", "vendorShipmentNo", "vendorAuthorizationNo", "assignedUserId",
        "yourReference", "postingDescription",
        "qtyToReceive", "qtyToInvoice", "returnQtyToShip", "binCode"];

    static void CheckStatus(PurchDraft d, IEnumerable<string> keys)
    {
        if (d.Status == PurchStatus.Open) return;
        var bad = keys.FirstOrDefault(k => d.Status == PurchStatus.PendingApproval || !ReleasedOk.Contains(k));
        if (bad != null)
            throw new UiFieldException(bad, $"{d.Type.Text()} {d.No} 的状态是「{d.Status.Text()}」，必须是「未结」才能修改（BC：Status must be equal to 'Open'）");
    }

    static object Header(GlBook gl, WriteReq r) => gl.PurchUnit(() =>
    {
        var v = r.Values;
        PurchDraft d;
        switch (r.Op)
        {
            case "insert":
                d = gl.NewDraft(PurchText.ParseType(r.Params.Str("type") ?? v.Str("type") ?? r.Key.Str("type")));
                break;
            case "update":
                d = gl.Draft(r.Key.Str("no"));
                break;
            case "delete":
                d = gl.Draft(r.Key.Str("no"));
                if (d.Status == PurchStatus.PendingApproval) throw new ArgumentException($"{d.No} 正在等待审批，先取消审批请求才能删除");
                if (d.Status != PurchStatus.Open) throw new ArgumentException($"{d.No} 的状态是「{d.Status.Text()}」，先重新打开才能删除");
                gl.DeleteDraft(d);
                return (object)new { record = (object?)null, rows = new List<object>(), deleted = d.No };
            default:
                throw new UiFieldException("op", $"op 看不懂：{r.Op}（insert / update / delete）");
        }
        var keys = v?.Select(kv => kv.Key).Where(k => k != "type").ToList() ?? [];
        CheckStatus(d, keys);
        // The vendor first: it fills currency, payment terms and location that the other fields may then change.
        // The vendors first: they fill currency, payment terms, prepayment % and location that the other fields may then change.
        foreach (var k in keys.OrderBy(k => k is "buyFromVendorNo" or "buyFromVendorName" ? 0 : k == "payToVendorNo" ? 1 : k == "documentDate" ? 2 : 3)) OnField(k, () => SetHeader(gl, d, k, v));
        gl.CheckPrepmt(d);
        return UiData.DraftOut(gl, d, r.Params.Str("user"));
    });

    static void SetHeader(GlBook gl, PurchDraft d, string k, JsonObject? v)
    {
        var m = gl.M;
        string S() => v.Str(k) ?? "";
        DateTime Dt() => v.Date(k) ?? throw new UiFieldException(k, "日期不能为空");
        switch (k)
        {
            case "buyFromVendorNo":
            case "buyFromVendorName":
                if (S() != "") gl.SetVendor(d, S());
                break;
            case "payToVendorNo":
                gl.SetPayTo(d, S());
                break;
            case "yourReference": d.YourReference = S() == "" ? null : S(); break;
            case "postingDescription": d.PostingDescription = S() == "" ? null : S(); break;
            case "prepaymentPercent": gl.SetPrepaymentPct(d, v.Dec(k) ?? 0); break;
            case "compressPrepayment":
                if (d.Type != PurchDocType.Order) throw new UiFieldException(k, "只有采购订单有预付款");
                d.CompressPrepayment = v.Bool(k) ?? true;
                break;
            case "prepmtPaymentTermsCode":
                if (d.Type != PurchDocType.Order) throw new UiFieldException(k, "只有采购订单有预付款");
                if (S() != "") gl.Terms(S());
                d.PrepmtPaymentTerms = S() == "" ? null : S(); gl.CalcDueDate(d);
                break;
            case "prepaymentDueDate":
                if (d.Type != PurchDocType.Order) throw new UiFieldException(k, "只有采购订单有预付款");
                d.PrepaymentDueDate = v.Date(k);
                break;
            case "orderDate":
                d.OrderDate = Dt();
                // 采购价格 (PurchPricing.cs): the price date of quotes / orders is the order date.
                if (d.Type is not (PurchDocType.Invoice or PurchDocType.CreditMemo)) gl.RepriceLines(d);
                break;
            case "documentDate": d.DocumentDate = Dt(); gl.CalcDueDate(d); break;
            case "postingDate":
                d.PostingDate = Dt();
                // Invoices / credit memos are priced at their posting date (open documents only).
                if (d.Type is PurchDocType.Invoice or PurchDocType.CreditMemo && d.Status == PurchStatus.Open) gl.RepriceLines(d);
                break;
            case "dueDate": d.DueDate = v.Date(k); break;
            case "expectedReceiptDate":
                var old = d.ExpectedReceiptDate;
                d.ExpectedReceiptDate = v.Date(k);
                foreach (var l in d.Lines.Where(l => l.ExpectedReceiptDate == old)) l.ExpectedReceiptDate = d.ExpectedReceiptDate;
                break;
            case "locationCode":
                if (d.Lines.Any(l => l.QtyReceived != 0 || l.ReturnQtyShipped != 0)) throw new UiFieldException(k, "已经收货（发货）的单据不能改位置");
                d.LocationId = S() == "" ? 0 : (m.Locations.FirstOrDefault(x => x.Name == S()) ?? throw new UiFieldException(k, $"找不到位置：{S()}")).Id;
                // BC updates the lines' 位置代码 to the header's; 库位 (Warehouse.cs): the item lines take the new location's default bins.
                foreach (var l in d.Lines) l.LocationId = null;
                foreach (var l in d.Lines.Where(l => l.Type == PurchLineType.Item && l.No != ""))
                    l.BinCode = m.Items.FirstOrDefault(i => i.No == l.No) is { Type: ItemType.Inventory } it ? gl.DefaultBin(it.Id, d.LocationId) : null;
                break;
            case "currencyCode":
                if (d.Lines.Any(l => l.QtyReceived != 0 || l.QtyInvoiced != 0 || l.ReturnQtyShipped != 0)) throw new UiFieldException(k, "已经过账过的单据不能改币种");
                if (S() != "" && S() != gl.Company.Currency) gl.Cur(S());
                var newCur = S() == gl.Company.Currency ? "" : S();
                if (newCur != d.Currency) { d.Currency = newCur; gl.RepriceLines(d); }
                break;
            case "invDiscountAmount": gl.SetInvDiscountAmount(d, v.Dec(k) ?? 0); break;
            case "paymentTermsCode":
                gl.Terms(S());
                d.PaymentTerms = S(); gl.CalcDueDate(d);
                break;
            case "vendorInvoiceNo": d.VendorInvoiceNo = S(); break;
            case "vendorCrMemoNo": d.VendorCrMemoNo = S(); break;
            case "vendorOrderNo": d.VendorOrderNo = S(); break;
            case "vendorShipmentNo": d.VendorShipmentNo = S(); break;
            case "vendorAuthorizationNo": d.VendorAuthorizationNo = S(); break;
            case "assignedUserId": d.AssignedUser = S(); break;
            case "sourceDocNo": d.SourceDocNo = S(); break;
            case "shortcutDimension1Code": d.Dept = S() == "" ? null : S(); break;
            case "shortcutDimension2Code": d.Project = S() == "" ? null : S(); break;
            case "appliesToDocNo":
                if (d.Type is not (PurchDocType.CreditMemo or PurchDocType.ReturnOrder)) throw new UiFieldException(k, "只有贷项通知单和退货订单有核销到单据编号");
                if (S() != "" && !(gl.Doc(S()) is { Posted: true, Kind: GlKind.PurchaseInvoice } inv && inv.ContactId == d.PayTo))
                    throw new UiFieldException(k, $"{S()} 不是这个供应商的已过账采购发票");
                d.AppliesToDocNo = S() == "" ? "" : gl.Doc(S())!.No;
                break;
            default:
                throw new UiFieldException(k, $"字段 {k} 不能在这里修改");
        }
    }

    // ---------- lines ----------

    static readonly string[] LineOrder = ["type", "itemReferenceNo", "no", "variantCode", "description", "locationCode", "unitOfMeasureCode", "quantity", "directUnitCost", "lineDiscountPercent"];

    static object Line(GlBook gl, WriteReq r) => gl.PurchUnit(() =>
    {
        // The document from params (the page fills it from the record); the line's own "no" is its item / account no.
        var d = gl.Draft(r.Params.Str("no") ?? r.Key.Str("docNo"));
        var v = r.Values;
        var keys = v?.Select(kv => kv.Key).ToList() ?? [];
        PurchDraftLine l;
        switch (r.Op)
        {
            case "insert":
                if (d.Status != PurchStatus.Open) CheckStatus(d, ["no"]);
                l = gl.NewDraftLine(d, r.Key.Int("lineNo"));
                break;
            case "update":
                l = gl.DraftLine(d, r.Key.Int("lineNo") ?? throw new UiFieldException("lineNo", "请给行号（lineNo）"));
                CheckStatus(d, keys);
                GlBook.CheckLineEdit(l, keys);
                break;
            case "delete":
                l = gl.DraftLine(d, r.Key.Int("lineNo") ?? throw new UiFieldException("lineNo", "请给行号（lineNo）"));
                CheckStatus(d, ["no"]);
                if (l.QtyReceived != 0 || l.QtyInvoiced != 0 || l.ReturnQtyShipped != 0) throw new ArgumentException($"第 {l.LineNo} 行已经过账过（已收货 / 已开票），不能删除");
                if (l.PrepmtAmtInv != 0) throw new ArgumentException($"第 {l.LineNo} 行的预付款已经开票，不能删除（BC：先过账预付款贷项通知单）");
                if (gl.PurchDrafts.Any(o => o.Lines.Any(x => x.BlanketOrderNo == d.No && x.BlanketOrderLineNo == l.LineNo)))
                    throw new ArgumentException($"第 {l.LineNo} 行已经生成了订单，不能删除");
                d.Lines.Remove(l);
                gl.RedistributeInvDisc(d);
                return UiData.DraftOut(gl, d, r.Params.Str("user"));
            default:
                throw new UiFieldException("op", $"op 看不懂：{r.Op}（insert / update / delete）");
        }
        foreach (var k in keys.OrderBy(k => Array.IndexOf(LineOrder, k) is var i && i >= 0 ? i : LineOrder.Length)) OnField(k, () => SetLine(gl, d, l, k, v));
        // 发票折扣 (PurchPricing.cs): spread again over the changed lines.
        OnField(keys.FirstOrDefault() ?? "quantity", () => gl.RedistributeInvDisc(d));
        // BC: a line whose prepayment is invoiced cannot go below it.
        OnField(keys.FirstOrDefault() ?? "quantity", () => gl.CheckPrepmt(d));
        var o = UiData.DraftOut(gl, d, r.Params.Str("user"));
        o["key"] = new Dictionary<string, object> { ["lineNo"] = l.LineNo };
        return o;
    });

    static void SetLine(GlBook gl, PurchDraft d, PurchDraftLine l, string k, JsonObject? v)
    {
        string S() => v.Str(k) ?? "";
        decimal N() => v.Dec(k) ?? 0;
        switch (k)
        {
            case "type":
                var t = PurchText.ParseLineType(S());
                if (t != l.Type && l.No != "") throw new UiFieldException(k, "行已经有编号，不能再改类型：删掉这一行重新加");
                l.Type = t;
                break;
            case "no":
                if (S() == "") throw new UiFieldException(k, "编号不能为空");
                var oldNo = l.No;
                gl.SetLineNo(d, l, S());
                // 变体, 商品参考 and the best price (PurchPricing.cs; BC: No. → item reference, ApplyPrice).
                if (l.No != oldNo) l.VariantCode = null;
                gl.UpdateLineReference(d, l);
                gl.ApplyPurchPrice(d, l);
                break;
            case "itemReferenceNo":
                if (l.QtyReceived != 0 || l.QtyInvoiced != 0 || l.ReturnQtyShipped != 0) throw new UiFieldException(k, "这一行已经过账过，不能改商品参考编号");
                gl.SetLineReference(d, l, S());
                gl.ApplyPurchPrice(d, l);
                break;
            case "variantCode":
                if (l.Type != PurchLineType.Item || l.No == "") throw new UiFieldException(k, "只有商品行有变体代码（先填编号）");
                if (l.QtyReceived != 0 || l.QtyInvoiced != 0 || l.ReturnQtyShipped != 0) throw new UiFieldException(k, "这一行已经过账过，不能改变体代码");
                l.VariantCode = GlBook.CheckVariant(GlOps.FindItem(gl.M, l.No), S(), k);
                gl.UpdateLineReference(d, l);
                gl.ApplyPurchPrice(d, l);
                break;
            case "vendorItemNo": l.VendorItemNo = S() == "" ? null : S(); break;
            case "allowInvoiceDisc":
                l.AllowInvDisc = v.Bool(k) != false;
                if (l.AllowInvDisc == false) l.InvDiscAmount = l.InvDiscInvoiced;
                break;
            case "description": l.Description = S(); break;
            case "unitOfMeasureCode":
                gl.SetLineUom(d, l, S());
                gl.UpdateLineReference(d, l);
                gl.ApplyPurchPrice(d, l);
                break;
            case "quantity":
                gl.SetQuantity(d, l, N());
                gl.ApplyPurchPrice(d, l);
                break;
            case "directUnitCost":
                if (N() < 0) throw new UiFieldException(k, "直接单位成本不能是负数");
                l.DirectUnitCost = N();
                break;
            case "lineDiscountPercent":
                if (N() is < 0 or > 100) throw new UiFieldException(k, "行折扣 % 要在 0 ~ 100");
                l.LineDiscountPct = N();
                break;
            case "qtyToReceive":
                if (d.Type is not (PurchDocType.Order or PurchDocType.BlanketOrder)) throw new UiFieldException(k, "只有订单和一揽子订单有待收货数量");
                gl.SetQtyToReceive(d, l, N());
                break;
            case "qtyToInvoice":
                if (d.Type is not (PurchDocType.Order or PurchDocType.ReturnOrder)) throw new UiFieldException(k, "只有订单和退货订单有待开票数量");
                gl.SetQtyToInvoice(d, l, N());
                break;
            case "returnQtyToShip":
                if (d.Type != PurchDocType.ReturnOrder) throw new UiFieldException(k, "只有退货订单有待退货发货数量");
                gl.SetReturnQtyToShip(l, N());
                break;
            case "expectedReceiptDate": l.ExpectedReceiptDate = v.Date(k); break;
            case "prepaymentPercent": gl.SetLinePrepaymentPct(d, l, N()); break;
            case "locationCode":
            {
                // BC: Location Code per line (default the header's); a line already received / shipped keeps its location.
                if (S() != "" && (l.Type != PurchLineType.Item || l.No == "")) throw new UiFieldException(k, "只有商品行有位置代码（先填编号）");
                if (l.QtyReceived != 0 || l.ReturnQtyShipped != 0) throw new UiFieldException(k, $"第 {l.LineNo} 行已经{(d.Type == PurchDocType.ReturnOrder ? "退货发货" : "收货")}，不能改位置代码");
                var loc = S() == "" ? 0 : (gl.M.Locations.FirstOrDefault(x => x.Name == S()) ?? throw new UiFieldException(k, $"找不到位置：{S()}")).Id;
                if (loc != GlBook.LineLoc(d, l) && l.Tracking.Any(t => t.ApplToItemEntry != 0)) throw new UiFieldException(k, "商品追踪行已经应用到这个位置的分录：先删掉追踪行再改位置");
                l.LocationId = loc == d.LocationId ? null : loc;
                l.BinCode = GlOps.FindItem(gl.M, l.No) is { Type: ItemType.Inventory } li ? gl.DefaultBin(li.Id, loc) : null;
                break;
            }
            case "binCode":
                if (S() != "" && (l.Type != PurchLineType.Item || l.No == "")) throw new UiFieldException(k, "只有商品行有库位代码（先填编号）");
                if (l.QtyReceived != 0 && l.QtyReceived == l.Quantity || l.ReturnQtyShipped != 0 && l.ReturnQtyShipped == l.Quantity) throw new UiFieldException(k, "这一行已经全部收发");
                l.BinCode = gl.CheckBinCode(GlBook.LineLoc(d, l), S(), k);
                break;
            case "vatProdPostingGroup":
                if (S() != "" && gl.M.VatProdGroups.All(g => g.Code != S())) throw new UiFieldException(k, $"找不到增值税产品过账组：{S()}");
                l.VatProd = S();
                break;
            case "shortcutDimension1Code": l.Dept = S() == "" ? null : S(); break;
            case "shortcutDimension2Code": l.Project = S() == "" ? null : S(); break;
            case "applToItemEntry":
                if (d.Type is not (PurchDocType.CreditMemo or PurchDocType.ReturnOrder)) throw new UiFieldException(k, "只有贷项通知单和退货订单的行有应用到商品分录");
                var n = v.Int(k) ?? 0;
                if (n != 0)
                {
                    if (n < 1 || n > gl.Iles.Count) throw new UiFieldException(k, $"没有商品分类账分录 {n}");
                    var e = gl.Iles[n - 1];
                    if (e.Qty <= 0 || gl.M.ItemById(e.ItemId)?.No != l.No) throw new UiFieldException(k, $"商品分类账分录 {n} 不是这一行商品的入库分录");
                }
                l.ApplToItemEntry = n;
                break;
            case "assignTo":
                if (l.Type != PurchLineType.ChargeItem) throw new UiFieldException(k, "只有附加费行要分配");
                l.AssignTo = S();
                break;
            case "assignMethod":
                if (l.Type != PurchLineType.ChargeItem) throw new UiFieldException(k, "只有附加费行要分配");
                if (S() is not ("" or "equally" or "amount" or "weight" or "volume")) throw new UiFieldException(k, "分配方法：equally（平均）/ amount（按金额）/ weight（按重量）/ volume（按体积）");
                l.AssignMethod = S();
                break;
            case "lineNo": break;
            default:
                throw new UiFieldException(k, $"行字段 {k} 不能在这里修改");
        }
    }
}
