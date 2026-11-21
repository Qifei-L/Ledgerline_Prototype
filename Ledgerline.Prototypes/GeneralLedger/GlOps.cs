namespace Ledgerline.Prototypes.GeneralLedger;

public record ReverseReq(DateTime? Date, bool? Correction = null, string? ReasonCode = null);
public record PeriodReq(DateTime? From, DateTime? To);

/// Posting-side operations by name: reversing a posted document, a G/L account with its chart information, the allowed posting
/// period. Master data and setup: GlOpsMasterData.cs.
public static partial class GlOps
{
    // ---------- documents ----------
    /// Credit memo for an invoice, reversal for a manual journal, an adjustment or a transfer.
    public static GlDoc Reverse(GlBook gl, string no, ReverseReq? r)
    {
        var orig = gl.Doc(no) ?? throw new ArgumentException($"找不到单据：{no}");
        if (orig.AppliesToDocId != 0) throw new ArgumentException($"{no} 本身是冲销单");
        if (gl.CorrectedBy(orig) is { } by) throw new ArgumentException($"{no} 已经被 {by.No} 冲过");
        if (r?.ReasonCode != null && gl.M.ReasonCodes.All(x => x.Code != r.ReasonCode)) throw new ArgumentException($"找不到原因代码：{r.ReasonCode}");
        var d = gl.Correction(orig, r?.Date ?? orig.Date);
        d.Correction = r?.Correction ?? gl.CorrectionDefault;
        d.ReasonCode = r?.ReasonCode;
        return Posted(gl, d);
    }

    static GlDoc Posted(GlBook gl, GlDoc d)
    {
        if (gl.Post(d) is { } err) { gl.Docs.Remove(d); throw new ArgumentException(err); }
        return d;
    }

    // ---------- G/L features ----------
    public static Account AddGlAccount(GlBook gl, AccountReq r)
    {
        var a = AddAccount(gl.M, r);
        var i = gl.InfoOf(a.Id);
        i.Type = r.Type switch
        {
            null or "posting" or "过账" => AccType.Posting, "heading" or "标题" => AccType.Heading,
            "begin-total" or "合计起" => AccType.BeginTotal, "end-total" or "合计止" => AccType.EndTotal, "total" or "合计" => AccType.Total,
            _ => throw new ArgumentException($"科目类型看不懂：{r.Type}")
        };
        i.Totaling = r.Totaling ?? "";
        i.Dept = r.Dept; i.Project = r.Project;
        gl.M.Log("科目", a.Code, "类型", null, i.Type.Text(), "新增");
        return a;
    }

    public static void SetPeriod(GlBook gl, PeriodReq r)
    {
        if (r.From is { } f) { gl.M.Log("总账设置", "总账设置", "允许过账从", gl.AllowFrom.ToString("yyyy-MM-dd"), f.ToString("yyyy-MM-dd")); gl.AllowFrom = f; }
        if (r.To is { } t) { gl.M.Log("总账设置", "总账设置", "允许过账到", gl.AllowTo.ToString("yyyy-MM-dd"), t.ToString("yyyy-MM-dd")); gl.AllowTo = t; }
    }
}
