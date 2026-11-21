using System.Text.Json.Nodes;

namespace Ledgerline.Prototypes.GeneralLedger;

// Writes and runs of 收款日记账 and 核销客户分录 (CashReceipts.cs): write cash-receipt-lines, customer-apply-entry;
// run customer-apply-set-id, customer-post-application.

public static class UiWriteCashReceipts
{
    public static void Register()
    {
        UiWrite.Writes["cash-receipt-lines"] = Lines;
        UiWrite.Writes["customer-apply-entry"] = (gl, r) =>
        {
            if (r.Op != "update") throw new UiFieldException("op", "核销分录页只能修改核销金额");
            var a = gl.CustApplyContext(r.Params);
            var e = gl.Cv(CvSide.Customer, r.Key.Int("entryNo") ?? throw new UiFieldException("entryNo", "请指定分录号（entryNo）"));
            foreach (var k in r.Values?.Select(kv => kv.Key).ToList() ?? [])
                switch (k)
                {
                    case "amountToApply": gl.CustSetAmountToApply(a, e, r.Values.Dec(k) ?? 0); break;
                    default: throw new UiFieldException(k, $"核销分录页上只能改核销金额（{k} 不能改）");
                }
            return UiData.CustApplyOut(gl, gl.CustApplyContext(r.Params));
        };
        UiWrite.Runs["customer-apply-set-id"] = (gl, r) =>
        {
            var a = gl.CustApplyContext(r.Params);
            var e = gl.Cv(CvSide.Customer, r.Params.Int("entryNo") ?? throw new UiFieldException("entryNo", "请先选一行"));
            gl.CustToggleAppliesToId(a, e);
            var on = GlBook.Marked(a, e);
            return new { message = on ? $"分录 #{e.No} {e.DocNo} 已设置核销 ID {a.Id}，核销金额 {Math.Abs(GlBook.ToApply(e)):N2}" : $"分录 #{e.No} {e.DocNo} 已取消核销 ID" };
        };
        UiWrite.Runs["customer-post-application"] = (gl, r) =>
        {
            var a = gl.CustApplyContext(r.Params);
            var app = gl.CustPostApplyWorksheet(a, r.Params.Date("postingDate"));
            var n = gl.DtlEntries.Count(x => x.Side == CvSide.Customer && x.ApplicationNo == app);
            return new { message = $"已过账核销 #{app}（{n} 条明细分录）" };
        };
    }

    /// The cash receipt journal's line write: the general journal-lines write on the template 收款, with the page's 收款 read back as
    /// BC's Payment (付款) and, on a new line, the balancing bank chosen on the page (BC: the batch's Bal. Account).
    static object Lines(GlBook gl, WriteReq req)
    {
        var p = req.Params?.DeepClone() as JsonObject ?? new JsonObject();
        p["template"] = GlBook.CashReceiptTemplate;
        if (p.Str("batch") is not { Length: > 0 }) p["batch"] = GlBook.CashReceiptTemplate;
        var values = req.Values?.DeepClone() as JsonObject ?? new JsonObject();
        if (values.Has("documentType")) values["documentType"] = UiData.ReceiptDocTypeIn(values.Str("documentType"));
        if (req.Op == "insert" && !values.Has("balAccountNo") && p.Str("bank") is { Length: > 0 } bank)
        {
            values["balAccountType"] = JnlAccType.Bank.Text();
            values["balAccountNo"] = bank;
        }
        var res = UiWrite.Writes["journal-lines"](gl, req with { Params = p, Values = values });
        var row = new UiData.Row();
        foreach (var (k, v) in (Dictionary<string, object?>)res) row[k] = v;
        return UiData.DecorateReceipts(gl, row);
    }
}
