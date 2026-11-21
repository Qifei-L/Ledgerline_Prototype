using Ledgerline.Prototypes.GeneralLedger;

namespace Ledgerline.Prototypes.Demo;

/// 预扣税 (WHT) setup for Cambodia (KH), on the generic model in Wht.cs: WHT bus. group (the payee: resident individual / resident
/// enterprise / non-resident) × WHT prod. group (what is paid for) → %, minimum, payable account + report tag, revenue type and the
/// section of the monthly WHT return. Withheld when the payment posts (payment journal or GlBook.PostPayment). Idempotent: it puts
/// the groups and rows whether or not the company's book already has them.
///
/// Rates (Law on Taxation art. 25–26, as commonly applied; the demo's assumptions, not tax advice):
///   resident, no tax invoice (individual / unregistered): services, royalties 15%, interest (non-bank) 15%, rent 10%;
///   resident enterprise (VAT-registered, issues tax invoices): services 0% (a row, so the combination is known); royalties 15%,
///   rent 10%, interest (non-bank) 15%;
///   non-resident: services, royalties, interest, rent 14%. No minimum amount in Cambodia (0 = always withhold).
/// The monthly WHT return (filed with the monthly tax return by the 20th of the next month) has a resident and a non-resident part:
/// return forms WHT-R and WHT-NR, tags WHT-R / WHT-NR for the VAT statement's 标签汇总 lines.
/// A Thai setup would use the same fields: bus. 公司 / 个人 / 境外, form PND53 / PND3 / PND54, minimum 1,000 THB, prepaid account
/// with tag WHT-IN for what customers withhold.
public static class WhtDemo
{
    public static void Seed(GlBook gl)
    {
        if (gl.Company.Country != "KH") return;
        var m = gl.M;
        foreach (var (code, name) in new[] { ("222121", "应交预扣税—居民"), ("222122", "应交预扣税—非居民") })
            if (m.Accounts.All(a => a.Code != code)) GlOps.AddAccount(m, new(code, name));

        foreach (var (code, desc) in new[] { ("居民个人", "居民，不能开税务发票（个人、未登记的）"), ("居民企业", "已登记增值税、开税务发票的居民企业"), ("非居民", "非居民（柬埔寨来源所得 14%）") })
            GlOps.PutGroup(m, new("wht-bus", code, desc));
        foreach (var (code, desc) in new[] { ("服务", "服务费、管理费、技术服务费"), ("租金", "动产、不动产租金"), ("特许权", "特许权使用费、无形资产"), ("利息", "利息（非银行）") })
            GlOps.PutGroup(m, new("wht-prod", code, desc));

        void Row(string bus, string prod, decimal pct, string form, string revenue, string desc)
        {
            var w = GlOps.PutWhtSetup(m, new(bus, prod, pct, form == "WHT-NR" ? "222122" : "222121", null, revenue, form, PayableTags: [form]));
            w.Description = desc;
            w.MinimumAmount = 0;
        }
        Row("居民个人", "服务", 15, "WHT-R", "服务费 15%", "居民提供服务，没有税务发票");
        Row("居民个人", "特许权", 15, "WHT-R", "特许权使用费 15%", "付给居民的特许权使用费");
        Row("居民个人", "利息", 15, "WHT-R", "利息 15%", "非银行居民的利息");
        Row("居民个人", "租金", 10, "WHT-R", "租金 10%", "付给居民的动产、不动产租金");
        Row("居民企业", "服务", 0, "WHT-R", "服务费（开税务发票，不扣）", "居民企业开了税务发票的服务：不扣");
        Row("居民企业", "特许权", 15, "WHT-R", "特许权使用费 15%", "付给居民企业的特许权使用费");
        Row("居民企业", "租金", 10, "WHT-R", "租金 10%", "付给居民企业的租金（开了税务发票也要扣）");
        Row("居民企业", "利息", 15, "WHT-R", "利息 15%", "非银行居民企业的利息");
        foreach (var prod in new[] { "服务", "特许权", "利息", "租金" })
            Row("非居民", prod, 14, "WHT-NR", $"非居民 14%（{prod}）", "付给非居民的柬埔寨来源所得");
    }
}
