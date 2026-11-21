namespace Ledgerline.Prototypes.GeneralLedger;

// Writes and runs of 核销供应商分录 (VendorApply.cs): write vendor-apply-entry; run vendor-apply-set-id, vendor-post-application,
// vendor-unapply, vendor-reverse-transaction.

public static class UiWriteVendorApply
{
    public static void Register()
    {
        // 付款供应商编号 (Pay-to Vendor No.) on the vendor card: new purchase documents of this vendor are paid to and posted to that
        // vendor (PurchaseDocs.cs). A vendor no. or name; blank = itself. It must exist and cannot be the vendor itself.
        UiWriteVendorCard.Fields["payToVendorNo"] = (gl, c, values) =>
        {
            var s = values.Str("payToVendorNo") ?? "";
            var to = s == "" ? null : gl.M.Contacts.FirstOrDefault(x => x.IsVendor && (x.Vend.No == s || x.Name == s))
                ?? throw new UiFieldException("payToVendorNo", $"找不到供应商：{s}");
            if (to != null && to.Id == c.Id) throw new UiFieldException("payToVendorNo", $"付款供应商不能是供应商 {c.Vend.No} 自己（不填就是付给自己）");
            PartyCardOps.SetCard(gl, c, new PartyCardReq(Vendor: new PartySideReq(BillPayToNo: to?.Vend.No ?? "")));
        };
        UiWrite.Writes["vendor-apply-entry"] = (gl, r) =>
        {
            if (r.Op != "update") throw new UiFieldException("op", "核销分录页只能修改核销金额");
            var a = gl.ApplyContext(r.Params);
            var e = gl.Cv(CvSide.Vendor, r.Key.Int("entryNo") ?? throw new UiFieldException("entryNo", "请指定分录号（entryNo）"));
            foreach (var k in r.Values?.Select(kv => kv.Key).ToList() ?? [])
                switch (k)
                {
                    case "amountToApply": gl.SetAmountToApply(a, e, r.Values.Dec(k) ?? 0); break;
                    default: throw new UiFieldException(k, $"核销分录页上只能改核销金额（{k} 不能改）");
                }
            return UiData.ApplyOut(gl, gl.ApplyContext(r.Params));
        };
        UiWrite.Runs["vendor-apply-set-id"] = (gl, r) =>
        {
            var a = gl.ApplyContext(r.Params);
            var e = gl.Cv(CvSide.Vendor, r.Params.Int("entryNo") ?? throw new UiFieldException("entryNo", "请先选一行"));
            gl.ToggleAppliesToId(a, e);
            var on = GlBook.Marked(a, e);
            return new { message = on ? $"分录 #{e.No} {e.DocNo} 已设置核销 ID {a.Id}，核销金额 {Math.Abs(GlBook.ToApply(e)):N2}" : $"分录 #{e.No} {e.DocNo} 已取消核销 ID" };
        };
        UiWrite.Runs["vendor-post-application"] = (gl, r) =>
        {
            var a = gl.ApplyContext(r.Params);
            var app = gl.PostApplyWorksheet(a, r.Params.Date("postingDate"));
            var n = gl.DtlEntries.Count(x => x.Side == CvSide.Vendor && x.ApplicationNo == app);
            return new { message = $"已过账核销 #{app}（{n} 条明细分录）", open = new { page = "ap.applied-entries", @params = new Dictionary<string, string> { ["entry"] = a.Entry!.No.ToString() } } };
        };
        UiWrite.Runs["vendor-unapply"] = (gl, r) =>
        {
            var no = r.Params.Int("entryNo") ?? throw new UiFieldException("entryNo", "请先选一行");
            var app = gl.Unapply(CvSide.Vendor, no, new UnapplyReq(r.Params.Date("postingDate")), r.Params.Int("application") is int x && x != 0 ? x : null);
            return new { message = $"已撤销核销 #{app}（分录重新打开）" };
        };
        UiWrite.Runs["vendor-reverse-transaction"] = (gl, r) =>
        {
            var no = r.Params.Int("entryNo") ?? throw new UiFieldException("entryNo", "请先选一行");
            var reg = gl.ReverseVendorEntry(no);
            return new { message = $"已冲销：过账记录 #{reg.No}（{reg.What}）" };
        };
    }
}
