using Ledgerline.Domain.GeneralLedger;
using Ledgerline.Domain.Reporting;
using static Ledgerline.Application.Seeding.Kit;

namespace Ledgerline.Application.Seeding;

/// Vietnam (VND, no decimals): VAT 10%, the temporary 8% (Resolution 204/2025/QH15, Decree 174/2025, to 31 Dec 2026),
/// 5%, 0% export, not subject; a cash purchase ≥ 5 million whose input VAT can't be deducted; a foreign contractor (FCT VAT + CIT);
/// PIT withheld from an individual. October 2026 posted.
public static class VietnamBook
{
    public static BcMaster Basic() => BcMaster.Basic(
    [
        ("1001", L.T("Cash on hand (Tiền mặt)")), ("1002", L.T("Bank deposits (Tiền gửi ngân hàng)")), ("1122", L.T("Accounts receivable (Phải thu khách hàng)")),
        ("1401", L.T("Merchandise purchases")), ("1405", L.T("Merchandise (Hàng hóa)")),
        ("2202", L.T("Accounts payable (Phải trả người bán)")), ("2241", L.T("Other payables")),
        ("222101", L.T("Output VAT (Thuế GTGT đầu ra)")), ("222102", L.T("Input VAT (Thuế GTGT được khấu trừ)")), ("222103", L.T("VAT payable (settlement)")),
        ("222121", L.T("Foreign contractor VAT payable (Thuế GTGT nhà thầu)")), ("222122", L.T("Foreign contractor corporate income tax payable (Thuế TNDN nhà thầu)")),
        ("222123", L.T("Personal income tax payable - withheld (Thuế TNCN)")),
        ("4104", L.T("Retained earnings")),
        ("600101", L.T("Merchandise sales revenue")), ("600102", L.T("Merchandise sales revenue - export")), ("600104", L.T("Service revenue (training)")),
        ("640101", L.T("Cost of sales")), ("6602", L.T("Administrative expenses")), ("660203", L.T("Administrative expenses - professional fees")), ("660204", L.T("Administrative expenses - overseas consulting fees")), ("660205", L.T("Administrative expenses - office supplies")),
    ], "Vietcombank");

    public static void Load(GlBook gl)
    {
        gl.M.Clock = new DateTime(2026, 9, 1, 9, 0, 0);
        Setup(gl);
        gl.CreateVatPeriods(2026);
        Months(gl);
        OpenReturn(gl, "2026-10");
        gl.M.Clock = null;
        gl.Notes.Add(L.T("Vietnam company (VND, amounts without decimals, rounded to whole dong, half away from zero). One set of taxes: the VAT posting setup decides which tax applies, the allocation lines decide the account and tags, and 01/GTGT is totaled by tag and formula."));
        gl.Notes.Add(L.T("For 01/GTGT, see Tax > VAT report (01-GTGT) or VAT return VATR-2026-10; [22] takes [43] of the previous return; the tax reduction in the Nghị định 174 schedule = sales at the reduced 8% x 2%. For foreign contractor tax and personal income tax, see the VAT report \"FCT-PIT\" or Tax > Withholding tax entries."));
        gl.Notes.Add(L.T("On 10-16 office supplies of 6,123,457 dong are paid in cash (at least 5 million); this line changes the VAT product posting group to \"8%-ND\", so the input tax is not deductible and is expensed. On 10-20 the foreign contractor contract price is 100,000,000 (tax included): VAT posting setup \"overseas x FCT\" uses tax-inclusive pricing, back-calculating 5% = 5,000,000, +100% input tax, -100% foreign contractor VAT payable; at payment, 5% corporate income tax is withheld on 95,000,000."));
        gl.Notes.Add(L.T("Pending: in [23] the foreign contractor amount is counted at 95,000,000 (excluding VAT); the owner has not decided between 95,000,000 and 100,000,000."));
    }

    static void Setup(GlBook gl)
    {
        var m = gl.M;
        FinanceOps.PutBankGroup(m, new(L.T("Cash"), "1001"));
        FinanceOps.PutBank(gl, L.T("Cash"), new(L.T("Cash on hand"), PostingGroup: L.T("Cash")));
        GlOps.AddLocation(m, new(L.T("Ho Chi Minh City warehouse")));
        GlOps.PutPartyGroup(m, m.CustomerGroups, new(L.T("Domestic customers"), "1122"));
        GlOps.PutPartyGroup(m, m.CustomerGroups, new(L.T("Overseas customers"), "1122"));
        GlOps.PutPartyGroup(m, m.VendorGroups, new(L.T("Domestic vendors"), "2202"));
        GlOps.PutPartyGroup(m, m.VendorGroups, new(L.T("Overseas vendor"), "2202"));
        Kit.Groups(m, "inventory", (L.T("Item"), L.T("Goods bought for resale")));
        foreach (var loc in new[] { "", L.T("Ho Chi Minh City warehouse") }) GlOps.PutInventorySetup(m, new(loc, L.T("Item"), "1405"));
        Kit.Groups(m, "gen-bus", (L.T("Domestic"), L.T("Domestic customers and vendors")), (L.T("Export"), L.T("Overseas customers (export sales)")), (L.T("Import"), L.T("Overseas vendors (import purchases)")));
        Kit.Groups(m, "gen-prod", (L.T("Item"), L.T("Goods bought for resale")), (L.T("Service"), L.T("Services provided or purchased")), (L.T("Office supplies"), L.T("Office supplies (not stocked)")),
            (L.T("Overseas services"), L.T("Services provided by overseas vendors")));
        foreach (var bus in new[] { L.T("Domestic"), L.T("Export"), L.T("Import"), "" })
        {
            GlOps.PutGeneralSetup(m, new(bus, L.T("Item"), bus == L.T("Export") ? "600102" : bus == "" ? null : "600101", "640101", "1401", "640101"));
            if (bus == "") continue;
            foreach (var (prod, acc) in new[] { (L.T("Service"), "660203"), (L.T("Office supplies"), "660205"), (L.T("Overseas services"), "660204") })
                GlOps.PutGeneralSetup(m, new(bus, prod, "600104", null, acc, null));
        }

        // Expected cost (receipt before invoice): interim accounts in the chart and the posting setup, posted to G/L (starter data).
        InventoryCostOps.StarterInterim(gl, ("1409", L.T("Inventory (provisional)")), ("220202", L.T("Accounts payable - accrued")));

        // Purely configurable VAT + WHT Taxes and Fiscal Positions
        GlOps.PutTax(m, new("VAT10", L.T("Vietnam VAT 10%"), 10, Repartition: [Sale("222101", "S10"), Buy(100, "222102", "P")]));
        GlOps.PutTax(m, new("VAT8", L.T("VAT reduced to 8%"), 8, Repartition: [Sale("222101", "S10", "S8"), Buy(100, "222102", "P")],
            Clause: L.T("Reduced to 8% (Resolution 204/2025/QH15, Decree 174/2025/NĐ-CP, 2025-07-01 to 2026-12-31)")));
        GlOps.PutTax(m, new("VAT5", L.T("Vietnam VAT 5% (medical devices etc.)"), 5, Repartition: [Sale("222101", "S5"), Buy(100, "222102", "P")]));
        GlOps.PutTax(m, new("KCT", L.T("Not subject to VAT (Không chịu thuế)"), 0, Repartition: [Sale("222101", "KCT"), Buy(100, "222102")],
            Clause: L.T("Not subject to VAT (VAT Law 48/2024/QH15, Article 5)")));
        GlOps.PutTax(m, new("VAT8ND", L.T("8% input not deductible (cash of 5 million or more)"), 8, Repartition: [Sale("222101", "S10", "S8"), Buy(100, null, "ND")],
            Clause: L.T("A single invoice of 5 million dong or more including tax without a non-cash payment document: input tax is not deductible (Decree 181/2025/NĐ-CP)")));
        GlOps.PutTax(m, new("VAT0", L.T("Export zero rate 0%"), 0, Repartition: [Sale("222101", "S0")], Clause: L.T("Exported goods 0%")));
        GlOps.PutTax(m, new("FCTVAT", L.T("Foreign contractor VAT 5% (back-calculated, tax included)"), 5, AmountType: TaxAmountType.Division, PriceIncluded: true,
            Repartition: [Sale("222101"), Buy(100, "222102", "P"), Buy(-100, "222121", "FCT-VAT")],
            Clause: L.T("Foreign contractor VAT (services 5% x tax-inclusive contract price), paid by the payer and then deducted as input tax")));
        GlOps.PutTax(m, new("NOVAT", L.T("Individual without VAT invoice 0%"), 0, Repartition: [Buy(100, "222102")]));
        GlOps.SetVatSettings(m, new(UseVatDate: true, MaxVatDifference: 0, SettlementAccount: "222103"));

        GlOps.PutTax(m, new("FCT-CIT", L.T("Foreign contractor corporate income tax 5%"), 5, Category: TaxCategory.Wht, Trigger: TaxTrigger.Payment, ReturnForm: "FCT", RevenueType: L.T("Corporate income tax 5% (services)"),
            Repartition: [new(TaxUse.Purchase, 100, "222122", ["FCT-CIT"])]));
        GlOps.PutTax(m, new("PIT", L.T("Personal income tax withheld 10%"), 10, Category: TaxCategory.Wht, Trigger: TaxTrigger.Payment, ReturnForm: "PIT", RevenueType: L.T("Individual service income 10% (single payment of 5 million dong or more)"),
            Repartition: [new(TaxUse.Purchase, 100, "222123", ["PIT"])]));

        GlOps.PutFiscalPosition(m, new("EXPORT", L.T("Export customer (0%)"), L.T("Exported goods use the 0% zero rate"), [new(SourceCategory: TaxCategory.Vat, DestTax: "VAT0")]));
        GlOps.PutFiscalPosition(m, new("INDIVIDUAL", L.T("Individual (no VAT invoice)"), L.T("An individual seller charges no VAT"), [new(SourceCategory: TaxCategory.Vat, DestTax: "NOVAT")]));

        GlOps.AddContact(m, new("Công ty TNHH Phú Thịnh", GenBusPostingGroup: L.T("Domestic"), CustomerPostingGroup: L.T("Domestic customers"), VatRegistrationNo: "0301234567", Country: "VN"));
        GlOps.AddContact(m, new("Phòng khám Tâm An", GenBusPostingGroup: L.T("Domestic"), CustomerPostingGroup: L.T("Domestic customers"), VatRegistrationNo: "0302345678", Country: "VN"));
        GlOps.AddContact(m, new("Tokyo Denki K.K.", GenBusPostingGroup: L.T("Export"), FiscalPosition: "EXPORT", CustomerPostingGroup: L.T("Overseas customers"), VatRegistrationNo: "JP-T1234567890123", Country: "JP"));
        GlOps.AddContact(m, new("Công ty TNHH Điện tử Minh Long", GenBusPostingGroup: L.T("Domestic"), VendorPostingGroup: L.T("Domestic vendors"), VatRegistrationNo: "0303456789", Country: "VN"));
        GlOps.AddContact(m, new("Công ty CP Thép Hòa Bình", GenBusPostingGroup: L.T("Domestic"), VendorPostingGroup: L.T("Domestic vendors"), VatRegistrationNo: "0304567890", Country: "VN"));
        GlOps.AddContact(m, new("Công ty TNHH Thiết bị Y tế An Phát", GenBusPostingGroup: L.T("Domestic"), VendorPostingGroup: L.T("Domestic vendors"), VatRegistrationNo: "0305678901", Country: "VN"));
        GlOps.AddContact(m, new("Cửa hàng Văn phòng phẩm Hồng Hà", GenBusPostingGroup: L.T("Domestic"), VendorPostingGroup: L.T("Domestic vendors"), VatRegistrationNo: "0306789012", Country: "VN"));
        GlOps.AddContact(m, new("Lion Consulting Pte. Ltd.", GenBusPostingGroup: L.T("Import"), VendorPostingGroup: L.T("Overseas vendor"), VatRegistrationNo: "SG201700002D", Country: "SG"));
        GlOps.AddContact(m, new(L.T("Nguyễn Văn An (freelance translator)"), GenBusPostingGroup: L.T("Domestic"), FiscalPosition: "INDIVIDUAL", VendorPostingGroup: L.T("Domestic vendors"), VatRegistrationNo: "079012345678", Country: "VN"));

        GlOps.AddItem(m, new(L.T("Laptop"), L.T("Unit (machine)"), GenProdPostingGroup: L.T("Item"), InventoryPostingGroup: L.T("Item"), Taxes: ["VAT8"]));
        GlOps.AddItem(m, new(L.T("Steel pipe"), L.T("Piece (long)"), GenProdPostingGroup: L.T("Item"), InventoryPostingGroup: L.T("Item"), Taxes: ["VAT10"]));
        GlOps.AddItem(m, new(L.T("Medical devices"), L.T("Set"), GenProdPostingGroup: L.T("Item"), InventoryPostingGroup: L.T("Item"), Taxes: ["VAT5"]));
        GlOps.AddItem(m, new(L.T("Vocational training"), L.T("periods"), Type: ItemType.Service, GenProdPostingGroup: L.T("Service"), Taxes: ["KCT"]));
        GlOps.AddItem(m, new(L.T("Office supplies"), L.T("Lot"), Type: ItemType.NonInventory, GenProdPostingGroup: L.T("Office supplies"), Taxes: ["VAT8"]));
        GlOps.AddItem(m, new(L.T("Overseas consulting service"), L.T("Trip"), Type: ItemType.Service, GenProdPostingGroup: L.T("Overseas services"), Taxes: ["FCTVAT", "FCT-CIT"]));
        GlOps.AddItem(m, new(L.T("Translation service"), L.T("Trip"), Type: ItemType.Service, GenProdPostingGroup: L.T("Service"), Taxes: ["NOVAT", "PIT"]));

        Statement(m);
    }

    /// 01/GTGT (Circular 89/2026 layout; the indicator numbers are the ones on the form), and the FCT / PIT withheld.
    static void Statement(BcMaster m)
    {
        GlOps.PutVatStatement(m, "VAT", "01-GTGT", new(L.T("VAT return 01/GTGT (Tờ khai thuế GTGT, credit method)"),
        [
            Carry("22", L.T("[22] Input tax credit carried from the previous period ([43] of the previous return)"), "[43]", "[22]"),
            Text(L.T("I. Input")),
            Tag("23", L.T("[23] Value of goods and services purchased (pending: foreign contractor counted at 95,000,000)"), "P", "base", "purchase", "[23]"),
            Tag("24", L.T("[24] Input tax on purchases"), "P", "amount", "purchase", "[24]"),
            F("25", L.T("[25] Deductible input tax this period"), "[24]", "[25]"),
            Text(L.T("II. Output")),
            Tag("26", L.T("[26] Sales not subject to VAT"), "KCT", "base", "sale", "[26]"),
            F("27", L.T("[27] Taxable sales = [29] + [30] + [32]"), "[29] + [30] + [32]", "[27]"),
            F("28", L.T("[28] Output tax = [31] + [33]"), "[31] + [33]", "[28]"),
            Tag("29", L.T("[29] Sales at 0%"), "S0", "base", "sale", "[29]"),
            Tag("30", L.T("[30] Sales at 5%"), "S5", "base", "sale", "[30]"),
            Tag("31", L.T("[31] Output tax at 5%"), "S5", "amount", "sale", "[31]"),
            Tag("32", L.T("[32] Sales at 10% (including those reduced to 8%)"), "S10", "base", "sale", "[32]"),
            Tag("33", L.T("[33] Output tax at 10% (including that computed at 8%)"), "S10", "amount", "sale", "[33]"),
            F("34", L.T("[34] Total sales = [26] + [27]"), "[26] + [27]", "[34]"),
            F("35", L.T("[35] Total output tax = [28]"), "[28]", "[35]"),
            Text(L.T("III. Net tax payable")),
            F("36", L.T("[36] VAT arising this period = [35] - [25]"), "[35] - [25]", "[36]"),
            F("40a", L.T("[40a] VAT payable = [36] - [22] (positive)"), "max(0, [36] - [22])", "[40a]"),
            F("40", L.T("[40] VAT to pay this period"), "[40a]", "[40]"),
            F("41", L.T("[41] VAT not fully deducted = [22] - [36] (positive)"), "max(0, [22] - [36])", "[41]"),
            F("43", L.T("[43] Carried forward to the next period"), "[41]", "[43]"),
            Text(L.T("Schedule Nghị định 174: sales reduced to 8% and the tax reduction (= sales x 10% x 20%)")),
            Tag("PL8", L.T("Sales reduced to 8%"), "S8", "base", "sale", "PL-174"),
            F("PL8R", L.T("VAT reduction"), "[PL8] * 0.02", "PL-174R"),
            Tag("ND", L.T("Reference: non-deductible input tax (expensed)"), "ND", "non-deductible", "purchase"),
            new("95", L.T("Check: G/L 222101..222102 net"), "account", AccountTotaling: "222101..222102", CalcOppositeSign: true),
        ]));
        GlOps.PutVatStatement(m, "VAT", "FCT-PIT", new(L.T("Foreign contractor tax (01/NTNN) and personal income tax withheld (05/KK-TNCN)"),
        [
            Tag("FV", L.T("Foreign contractor VAT"), "FCT-VAT", "amount", "sale", "FCT-VAT"),
            Tag("FB", L.T("Foreign contractor corporate income tax income"), "FCT-CIT", "base", null, "FCT-CIT-B"),
            Tag("FC", L.T("Foreign contractor corporate income tax"), "FCT-CIT", "amount", null, "FCT-CIT"),
            Tag("PB", L.T("Individual service income (withheld)"), "PIT", "base", null, "PIT-B"),
            Tag("PT", L.T("Personal income tax withheld"), "PIT", "amount", null, "PIT"),
        ]));
    }

    static void Months(GlBook gl)
    {
        gl.M.Clock = new DateTime(2026, 10, 31, 17, 0, 0);
        Bc(gl, "purchase", D(10, 2), "Công ty TNHH Điện tử Minh Long", Ln(L.T("Laptop"), 150, 11_000_000));
        Bc(gl, "purchase", D(10, 3), "Công ty CP Thép Hòa Bình", Ln(L.T("Steel pipe"), 250, 1_800_000));
        Bc(gl, "purchase", D(10, 4), "Công ty TNHH Thiết bị Y tế An Phát", Ln(L.T("Medical devices"), 15, 22_000_013));
        Bc(gl, "sale", D(10, 6), "Công ty TNHH Phú Thịnh", Ln(L.T("Laptop"), 100, 16_000_000));
        Bc(gl, "sale", D(10, 8), "Công ty TNHH Phú Thịnh", Ln(L.T("Steel pipe"), 200, 3_000_000));
        Bc(gl, "sale", D(10, 10), "Phòng khám Tâm An", Ln(L.T("Medical devices"), 10, 30_000_000));
        Bc(gl, "sale", D(10, 12), "Tokyo Denki K.K.", Ln(L.T("Laptop"), 50, 14_000_000));
        Bc(gl, "sale", D(10, 15), "Công ty TNHH Phú Thịnh", Ln(L.T("Vocational training"), 1, 40_000_000));
        var cash = Bc(gl, "purchase", D(10, 16), "Cửa hàng Văn phòng phẩm Hồng Hà", Ln(L.T("Office supplies"), 1, 6_123_457, tax: "VAT8ND"));
        var fct = Bc(gl, "purchase", D(10, 20), "Lion Consulting Pte. Ltd.", Ln(L.T("Overseas consulting service"), 1, 100_000_000));
        var pit = Bc(gl, "purchase", D(10, 22), L.T("Nguyễn Văn An (freelance translator)"), Ln(L.T("Translation service"), 1, 8_000_000));
        Pay(gl, cash, D(10, 16), L.T("Cash"));
        Pay(gl, fct, D(10, 25));
        Pay(gl, pit, D(10, 25));
    }
}
