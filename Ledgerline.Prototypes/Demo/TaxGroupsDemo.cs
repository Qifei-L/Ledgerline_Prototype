using Ledgerline.Prototypes.GeneralLedger;
using static Ledgerline.Prototypes.Demo.Kit;

namespace Ledgerline.Prototypes.Demo;

/// 税组（借自 Odoo 的 group of taxes）on a BC VAT posting setup row: setup only, no documents.
/// KH: Public Lighting Tax (公共照明税, PLT) 5% on alcohol and tobacco, and VAT 10% on a base that includes the PLT.
/// Row 国内 × 酒类 = [PLT 5%, 计入后续税的税基 → 222105, tag PLT; VAT 10% → 222101 / 222102, tags S10 / P10].
/// A sale of 1,000: PLT 50, VAT 10% × 1,050 = 105, receivable 1,155. Buying: the PLT a supplier charges is part of the cost
/// (blank purchase account), the VAT 105 is input VAT. The monthly return gets a PLT block (by tag).
public static class TaxGroupsDemo
{
    public static void SeedKh(GlBook gl)
    {
        var m = gl.M;
        if (m.Accounts.All(a => a.Code != "222105")) GlOps.AddAccount(m, new("222105", "应交公共照明税（PLT）"));
        Groups(m, "vat-prod", ("酒类", "酒类、烟草（公共照明税 5% + 增值税 10%）"));
        TaxGroups.Put(m, "国内", "酒类",
        [
            new("公共照明税", "PLT", 5, [Sale("222105", "PLT"), Buy(100, null, "PLT-IN")], AffectsBase: true, Identifier: "PLT5"),
            new("增值税", "VAT", 10, [Sale("222101", "S10"), Buy(100, "222102", "P10")], Identifier: "VAT10"),
        ], identifier: "ALC", clause: "公共照明税 5%（酒类、烟草）；增值税 10% 的税基含公共照明税");
        GlOps.PutVatSetup(m, new("出口", "酒类", 0, VatIdentifier: "ZERO", Repartition: [Sale("222101", "S0")], VatClause: "出口货物 0%（不征公共照明税）"));
        GlOps.AddItem(m, new("啤酒", "箱", GenProdPostingGroup: "商品", InventoryPostingGroup: "商品", VatProdPostingGroup: "酒类"));

        // The monthly return: PLT on its own lines, by tag (appended after the VAT lines).
        var lines = m.VatStatementLines.Where(l => l.Template == "VAT" && l.Statement == "月度申报").ToList();
        if (lines.Count == 0) return;
        var no = lines.Max(l => l.LineNo);
        VatStatementLine L(string row, string desc, VatStmtLineType type, string tags = "", VatEntryType? pt = null, VatAmountType amt = VatAmountType.Amount, string box = "") =>
            new() { Template = "VAT", Statement = "月度申报", LineNo = no += 10000, RowNo = row, Description = desc, Type = type, Tags = tags, PostingType = pt,
                AmountType = amt, CalcOpposite = pt == VatEntryType.Sale, Print = true, BoxNo = box };
        m.VatStatementLines.AddRange(
        [
            L("", "公共照明税（PLT）", VatStmtLineType.Description),
            L("L1", "PLT 应税销售额（酒类、烟草）", VatStmtLineType.TagTotaling, "PLT", VatEntryType.Sale, VatAmountType.Base, "L1"),
            L("L2", "PLT 税额 5%", VatStmtLineType.TagTotaling, "PLT", VatEntryType.Sale, VatAmountType.Amount, "L2"),
            L("L3", "参考：采购时供应商收的 PLT（计入成本）", VatStmtLineType.TagTotaling, "PLT-IN", VatEntryType.Purchase, VatAmountType.NonDeductible),
        ]);
        gl.Notes.Add("税组（借自 Odoo）：增值税过账设置 国内 × 酒类 是一个税组——公共照明税（PLT）5%，计入后续税的税基，记 222105（标签 PLT）；"
            + "再增值税 10%，税基含 PLT，记 222101 / 222102（标签 S10 / P10）。卖 1,000 的啤酒：PLT 50，增值税 105，应收 1,155。"
            + "采购时供应商收的 PLT 没有可抵扣科目（分配行科目空），计入商品成本。月度申报的 L1 / L2 按标签 PLT 汇总。");
    }
}
