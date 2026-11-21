namespace Ledgerline.Prototypes.GeneralLedger;

/// write vendor-entry: key { entryNo }; values { onHold } (BC: the On Hold field of Vendor Ledger Entries, up to 3 characters;
/// blank releases the entry). An entry on hold is left out of 建议供应商付款 and listed by 暂挂付款.
public static class UiWriteVendorEntries
{
    public static void Register() => UiWrite.Writes["vendor-entry"] = Write;

    static object Write(GlBook gl, WriteReq r)
    {
        if (r.Op != "update") throw new UiFieldException("op", "供应商分类账分录只能修改（暂挂），不能新建或删除");
        var no = r.Key.Int("entryNo") ?? throw new UiFieldException("entryNo", "请指定分录号（entryNo）");
        var e = gl.Cv(CvSide.Vendor, no);
        foreach (var k in r.Values?.Select(kv => kv.Key).ToList() ?? [])
            switch (k)
            {
                case "onHold":
                    gl.SetOnHold(e, r.Values.Str(k));
                    break;
                default:
                    throw new UiFieldException(k, $"供应商分类账分录上只能改「暂挂」（{k} 不能改）");
            }
        return new { record = new Dictionary<string, object?> { ["entryNo"] = e.No, ["onHold"] = e.OnHold } };
    }
}
