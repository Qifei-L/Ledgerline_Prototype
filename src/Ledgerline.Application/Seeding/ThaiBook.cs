using Ledgerline.Domain.GeneralLedger;
using Ledgerline.Domain.Reporting;
using static Ledgerline.Application.Seeding.Kit;

namespace Ledgerline.Application.Seeding;

/// Thailand (THB): a small trading and service company, VAT 7%, export 0%, exempt sales, PP36 on an imported licence,
/// WHT on PND3 / PND53 / PND54 and WHT withheld by a customer. October 2026 posted; the PP36 VAT paid on 7 November, which
/// realizes the PP36 input VAT for the November PP30.
public static class ThaiBook
{
    public static BcMaster Basic() => BcMaster.Basic(
    [
        ("1002", L.T("Bank deposits (Bangkok Bank)")), ("1122", L.T("Accounts receivable (ลูกหนี้การค้า)")), ("1221", L.T("Prepaid income tax - withheld by customers (ภาษีถูกหัก ณ ที่จ่าย)")),
        ("1401", L.T("Merchandise purchases")), ("1405", L.T("Merchandise (สินค้าคงเหลือ)")),
        ("2202", L.T("Accounts payable (เจ้าหนี้การค้า)")), ("2241", L.T("Other payables")),
        ("222101", L.T("Output VAT (ภาษีขาย)")), ("222102", L.T("Input VAT (ภาษีซื้อ)")), ("222103", L.T("VAT payable (settlement)")), ("222104", L.T("PP36 VAT payable (ภ.พ.36)")),
        ("222105", L.T("Input VAT pending - PP36 unpaid (unrealized)")),
        ("222121", L.T("Withholding tax payable PND3 (individuals)")), ("222122", L.T("Withholding tax payable PND53 (companies)")), ("222123", L.T("Withholding tax payable PND54 (overseas)")),
        ("4104", L.T("Retained earnings")),
        ("600101", L.T("Merchandise sales revenue")), ("600102", L.T("Merchandise sales revenue - export")), ("600104", L.T("Service revenue")),
        ("640101", L.T("Cost of sales")), ("6601", L.T("Selling expenses - advertising")), ("660102", L.T("Selling expenses - transport")), ("6602", L.T("Administrative expenses")),
        ("660201", L.T("Administrative expenses - entertainment")), ("660202", L.T("Administrative expenses - rent")), ("660203", L.T("Administrative expenses - professional fees")), ("660204", L.T("Administrative expenses - software license fees")),
    ], "Bangkok Bank");

    public static void Load(GlBook gl)
    {
        gl.M.Clock = new DateTime(2026, 9, 1, 9, 0, 0);
        Setup(gl);
        gl.CreateVatPeriods(2026);
        October(gl);
        OpenReturn(gl, "2026-10");
        November(gl);
        gl.M.Clock = null;
        gl.Notes.Add(L.T("Thailand company (THB, amounts with two decimals). One set of taxes: the VAT posting setup (business group x product group) decides which tax applies, the allocation line of each line decides which account the tax goes to and which tags it carries; the PP30 / PP36 / withholding tax reports are totaled by tag."));
        gl.Notes.Add(L.T("For PP30, see Tax > VAT report (PP30) or VAT return VATR-2026-10; box 8 is tax payable, box 9 is excess paid, box 10 takes box 12 of the previous return (credit carried forward). For withholding tax, see the VAT report \"Withholding tax\" (PND3 / PND53 / PND54 / withheld by customers) or Tax > Withholding tax entries."));
        gl.Notes.Add(L.T("The CloudSoft software license of 10-20 is reverse charged under PP36: the payable 7,000 is booked to 222104 in the current month; the input tax of 7,000 is first booked to 222105 (unrealized) and transferred to input tax only when PP36 is paid on 11-07, so it counts in the November PP30."));
        gl.Notes.Add(L.T("The November Speedy Logistics freight invoice of 32,100 (includes 7% VAT) is paid in two parts: on 11-10 half, 16,050, is paid with 1% withholding tax of 150 deducted proportionally, and the bank pays 15,900; on 11-20 the rest is paid with the remaining 150 withheld. Both payments are applied to the same invoice (Payables > vendor ledger entries; click an entry for details)."));
        gl.Notes.Add(L.T("Payments on October 25 (JV-) deduct tax according to the withholding tax posting setup: advertising 2%, transport 1%, rent 5% (PND53), individual translator 3% (PND3), overseas software license 15% (PND54); on October 28 the customer withheld 3% when paying the consulting fee."));
    }

    static void Setup(GlBook gl)
    {
        var m = gl.M;
        GlOps.AddLocation(m, new(L.T("Bangkok warehouse")));
        GlOps.PutPartyGroup(m, m.CustomerGroups, new(L.T("Domestic customers"), "1122"));
        GlOps.PutPartyGroup(m, m.CustomerGroups, new(L.T("Overseas customers"), "1122"));
        GlOps.PutPartyGroup(m, m.VendorGroups, new(L.T("Domestic vendors"), "2202"));
        GlOps.PutPartyGroup(m, m.VendorGroups, new(L.T("Overseas vendor"), "2202"));
        Kit.Groups(m, "inventory", (L.T("Item"), L.T("Goods bought for resale")));
        foreach (var loc in new[] { "", L.T("Bangkok warehouse") }) GlOps.PutInventorySetup(m, new(loc, L.T("Item"), "1405"));

        Kit.Groups(m, "gen-bus", (L.T("Domestic"), L.T("Domestic customers and vendors")), (L.T("Export"), L.T("Overseas customers (export sales)")), (L.T("Import"), L.T("Overseas vendors (import purchases)")));
        Kit.Groups(m, "gen-prod", (L.T("Item"), L.T("Goods bought for resale")), (L.T("Agricultural products"), L.T("Agricultural products (exempt)")), (L.T("Service"), L.T("Services provided or purchased")),
            (L.T("Advertising"), L.T("Advertising services")), (L.T("Transport"), L.T("Transport services")), (L.T("Rent"), L.T("Building and warehouse rent")), (L.T("Entertainment"), L.T("Business entertainment (input VAT not deductible)")),
            (L.T("Professional services"), L.T("Professional services such as translation and design")), (L.T("Software"), L.T("Software license (royalties)")));
        // General posting setup: what each kind of goods / service posts to (sales, COGS, purchase).
        foreach (var bus in new[] { L.T("Domestic"), L.T("Export"), L.T("Import"), "" })
        {
            var sales = bus == L.T("Export") ? "600102" : bus == "" ? null : "600101";
            GlOps.PutGeneralSetup(m, new(bus, L.T("Item"), sales, "640101", "1401", "640101"));
            GlOps.PutGeneralSetup(m, new(bus, L.T("Agricultural products"), sales, "640101", "1401", "640101"));
            if (bus == "") continue;
            GlOps.PutGeneralSetup(m, new(bus, L.T("Service"), "600104", null, "660203", null));
            foreach (var (prod, acc) in new[] { (L.T("Advertising"), "6601"), (L.T("Transport"), "660102"), (L.T("Rent"), "660202"), (L.T("Entertainment"), "660201"), (L.T("Professional services"), "660203"), (L.T("Software"), "660204") })
                GlOps.PutGeneralSetup(m, new(bus, prod, "600104", null, acc, null));
        }

        // Expected cost (receipt before invoice): interim accounts in the chart and the posting setup, posted to G/L (starter data).
        InventoryCostOps.StarterInterim(gl, ("1409", L.T("Inventory (provisional)")), ("220202", L.T("Accounts payable - accrued")));

        // Purely configurable VAT + WHT Taxes and Fiscal Positions (zero 2D posting-group matrices!)
        GlOps.PutTax(m, new("VAT7", L.T("Thailand VAT 7%"), 7, Repartition: [Sale("222101", "S7"), Buy(100, "222102", "P7")]));
        GlOps.PutTax(m, new("EXEMPT", L.T("Exempt 0% (agricultural products / real estate rental)"), 0, Repartition: [Sale("222101", "SEX"), Buy(100, "222102", "PEX")],
            Clause: L.T("Exempt (Revenue Code, Section 81: unprocessed agricultural products, real estate rental)")));
        GlOps.PutTax(m, new("VAT7ND", L.T("Entertainment 7% (input VAT not deductible)"), 7, Repartition: [Sale("222101", "S7"), Buy(100, null, "ND")],
            Clause: L.T("Input VAT on entertainment is not deductible (Revenue Code, Section 82/5) and is expensed")));
        GlOps.PutTax(m, new("ZERO", L.T("Export zero rate 0%"), 0, Repartition: [Sale("222101", "S0")], Clause: L.T("Exported goods zero rate (Revenue Code, Section 80/1)")));
        GlOps.PutTax(m, new("PP36", L.T("Overseas services PP36 (7% deductible after payment)"), 7, Trigger: TaxTrigger.TaxPayment, UnrealizedPurchaseAccount: "222105", TaxPaymentForm: "PP36",
            Repartition: [Sale("222101"), BuyLater(100, "222102", "P7"), Buy(-100, "222104", "PP36")],
            Clause: L.T("Overseas services: the payer files and pays 7% under PP36 (Revenue Code, Section 83/6); the input tax is deducted in the month PP36 is paid")));
        GlOps.PutTax(m, new("NOVAT", L.T("Seller not VAT registered 0%"), 0, Repartition: [Buy(100, "222102")], Clause: L.T("The seller is not VAT registered and the invoice carries no tax")));
        GlOps.SetVatSettings(m, new(UseVatDate: true, MaxVatDifference: 0, SettlementAccount: "222103"));

        // WHT Taxes (same Tax master entity with Category = "wht", realized at payment)
        foreach (var (code, pct, type) in new[] { ("WHT53-SVC", 3m, L.T("Service fee")), ("WHT53-AD", 2m, L.T("Advertising fee")), ("WHT53-TRANS", 1m, L.T("Transport fee")), ("WHT53-RENT", 5m, L.T("Rent")) })
            GlOps.PutTax(m, new(code, $"PND53 {type} {pct}%", pct, Category: TaxCategory.Wht, Trigger: TaxTrigger.Payment, ReturnForm: "PND53", RevenueType: $"{type} {pct}%",
                Repartition: [new(TaxUse.Purchase, 100, "222122", ["PND53"]), new(TaxUse.Sale, 100, "1221", ["WHT-IN"])]));
        GlOps.PutTax(m, new("WHT3-SVC", L.T("PND3 individual service fee 3%"), 3, Category: TaxCategory.Wht, Trigger: TaxTrigger.Payment, ReturnForm: "PND3", RevenueType: L.T("Service fee 3% (Section 40(2) income)"),
            Repartition: [new(TaxUse.Purchase, 100, "222121", ["PND3"]), new(TaxUse.Sale, 100, "1221", ["WHT-IN"])]));
        GlOps.PutTax(m, new("WHT3-RENT", L.T("PND3 individual rent 5%"), 5, Category: TaxCategory.Wht, Trigger: TaxTrigger.Payment, ReturnForm: "PND3", RevenueType: L.T("Rent 5% (Section 40(5) income)"),
            Repartition: [new(TaxUse.Purchase, 100, "222121", ["PND3"]), new(TaxUse.Sale, 100, "1221", ["WHT-IN"])]));
        GlOps.PutTax(m, new("WHT54-ROY", L.T("PND54 overseas royalties 15%"), 15, Category: TaxCategory.Wht, Trigger: TaxTrigger.Payment, ReturnForm: "PND54", RevenueType: L.T("Royalties 15% (Section 70)"),
            Repartition: [new(TaxUse.Purchase, 100, "222123", ["PND54"])]));
        GlOps.PutTax(m, new("WHT54-SVC", L.T("PND54 overseas service fee 15%"), 15, Category: TaxCategory.Wht, Trigger: TaxTrigger.Payment, ReturnForm: "PND54", RevenueType: L.T("Service fee 15% (Section 70)"),
            Repartition: [new(TaxUse.Purchase, 100, "222123", ["PND54"])]));

        // Fiscal Positions: only non-standard counterparties need mapping rules!
        GlOps.PutFiscalPosition(m, new("EXPORT", L.T("Export customer (zero rate)"), L.T("Export sales are zero-rated and not subject to domestic withholding tax"),
            [new(SourceCategory: TaxCategory.Vat, DestTax: "ZERO"), new(SourceCategory: TaxCategory.Wht, DestTax: null)]));
        GlOps.PutFiscalPosition(m, new("INDIVIDUAL", L.T("Thai individual (not VAT registered / PND3)"), L.T("An individual seller charges no VAT; withholding tax is filed under PND3"),
            [new(SourceCategory: TaxCategory.Vat, DestTax: "NOVAT"), new("WHT53-SVC", DestTax: "WHT3-SVC"), new("WHT53-RENT", DestTax: "WHT3-RENT")]));
        GlOps.PutFiscalPosition(m, new("FOREIGN", L.T("Overseas vendor (PP36 + PND54)"), L.T("Overseas services are filed under PP36, and withholding tax under PND54"),
            [new(SourceCategory: TaxCategory.Vat, DestTax: "PP36"), new("WHT53-SVC", DestTax: "WHT54-SVC")]));

        // Customers and vendors
        GlOps.AddContact(m, new("Bangkok Retail Co., Ltd.", GenBusPostingGroup: L.T("Domestic"), CustomerPostingGroup: L.T("Domestic customers"), VatRegistrationNo: "0105556000011", Country: "TH"));
        GlOps.AddContact(m, new("Thai Fresh Market Co., Ltd.", GenBusPostingGroup: L.T("Domestic"), CustomerPostingGroup: L.T("Domestic customers"), VatRegistrationNo: "0105556000022", Country: "TH"));
        GlOps.AddContact(m, new("Lion City Imports Pte. Ltd.", GenBusPostingGroup: L.T("Export"), FiscalPosition: "EXPORT", CustomerPostingGroup: L.T("Overseas customers"), VatRegistrationNo: "SG201912345K", Country: "SG"));
        GlOps.AddContact(m, new("Siam Office Supply Co., Ltd.", GenBusPostingGroup: L.T("Domestic"), VendorPostingGroup: L.T("Domestic vendors"), VatRegistrationNo: "0105556000033", Country: "TH"));
        GlOps.AddContact(m, new("Chanthaburi Fruit Cooperative", GenBusPostingGroup: L.T("Domestic"), VendorPostingGroup: L.T("Domestic vendors"), VatRegistrationNo: "0225556000044", Country: "TH"));
        GlOps.AddContact(m, new("Krungthep Media Co., Ltd.", GenBusPostingGroup: L.T("Domestic"), VendorPostingGroup: L.T("Domestic vendors"), VatRegistrationNo: "0105556000055", Country: "TH"));
        GlOps.AddContact(m, new("Speedy Logistics Co., Ltd.", GenBusPostingGroup: L.T("Domestic"), VendorPostingGroup: L.T("Domestic vendors"), VatRegistrationNo: "0105556000066", Country: "TH"));
        GlOps.AddContact(m, new("Rama Property Co., Ltd.", GenBusPostingGroup: L.T("Domestic"), VendorPostingGroup: L.T("Domestic vendors"), VatRegistrationNo: "0105556000077", Country: "TH"));
        GlOps.AddContact(m, new("Sukhumvit Restaurant Co., Ltd.", GenBusPostingGroup: L.T("Domestic"), VendorPostingGroup: L.T("Domestic vendors"), VatRegistrationNo: "0105556000088", Country: "TH"));
        GlOps.AddContact(m, new(L.T("Nok Srisuk (freelance translator)"), GenBusPostingGroup: L.T("Domestic"), FiscalPosition: "INDIVIDUAL", VendorPostingGroup: L.T("Domestic vendors"), VatRegistrationNo: "3100500000099", Country: "TH"));
        GlOps.AddContact(m, new("CloudSoft Pte. Ltd.", GenBusPostingGroup: L.T("Import"), FiscalPosition: "FOREIGN", VendorPostingGroup: L.T("Overseas vendor"), VatRegistrationNo: "SG201800001C", Country: "SG"));

        // Items carry their default Taxes directly (multi-tax: VAT + WHT on the same item!)
        GlOps.AddItem(m, new(L.T("Office equipment"), L.T("Unit (machine)"), GenProdPostingGroup: L.T("Item"), InventoryPostingGroup: L.T("Item"), Taxes: ["VAT7"]));
        GlOps.AddItem(m, new(L.T("Fresh durian"), L.T("Kilogram"), GenProdPostingGroup: L.T("Agricultural products"), InventoryPostingGroup: L.T("Item"), Taxes: ["EXEMPT"]));
        GlOps.AddItem(m, new(L.T("Consulting service"), L.T("Trip"), Type: ItemType.Service, GenProdPostingGroup: L.T("Service"), Taxes: ["VAT7", "WHT53-SVC"]));
        GlOps.AddItem(m, new(L.T("Advertising services"), L.T("Trip"), Type: ItemType.Service, GenProdPostingGroup: L.T("Advertising"), Taxes: ["VAT7", "WHT53-AD"]));
        GlOps.AddItem(m, new(L.T("Transport services"), L.T("Trip"), Type: ItemType.Service, GenProdPostingGroup: L.T("Transport"), Taxes: ["VAT7", "WHT53-TRANS"]));
        GlOps.AddItem(m, new(L.T("Office rent"), L.T("months"), Type: ItemType.Service, GenProdPostingGroup: L.T("Rent"), Taxes: ["EXEMPT", "WHT53-RENT"]));
        GlOps.AddItem(m, new(L.T("Business entertainment"), L.T("Trip"), Type: ItemType.Service, GenProdPostingGroup: L.T("Entertainment"), Taxes: ["VAT7ND"]));
        GlOps.AddItem(m, new(L.T("Translation service"), L.T("Trip"), Type: ItemType.Service, GenProdPostingGroup: L.T("Professional services"), Taxes: ["VAT7", "WHT53-SVC"]));
        GlOps.AddItem(m, new(L.T("Software license"), L.T("Year"), Type: ItemType.Service, GenProdPostingGroup: L.T("Software"), Taxes: ["VAT7", "WHT54-ROY"]));

        Statements(m);
    }

    /// PP30 laid out by its boxes (tags and formulas), PP36, and the month's WHT forms.
    static void Statements(BcMaster m)
    {
        GlOps.PutVatStatement(m, "VAT", "PP30", new(L.T("ภ.พ.30 monthly VAT return (PP30)"),
        [
            Text(L.T("Sales")),
            F("1", L.T("1. Total sales this month"), "[2] + [3] + [4]", "1"),
            Tag("2", L.T("2. Less: zero-rated sales"), "S0", "base", "sale", "2"),
            Tag("3", L.T("3. Less: exempt sales"), "SEX", "base", "sale", "3"),
            Tag("4", L.T("4. Taxable sales"), "S7", "base", "sale", "4"),
            Tag("5", L.T("5. Output tax this month"), "S7", "amount", "sale", "5"),
            Text(L.T("Purchases")),
            Tag("6", L.T("6. Purchases with deductible input tax"), "P7", "base", "purchase", "6"),
            Tag("7", L.T("7. Input tax this month"), "P7", "amount", "purchase", "7"),
            Text(L.T("Tax payable")),
            F("8", L.T("8. Payable this month (output > input)"), "max(0, [5] - [7])", "8"),
            F("9", L.T("9. Overpaid this month (input > output)"), "max(0, [7] - [5])", "9"),
            Carry("10", L.T("10. Overpaid tax carried forward from last month"), "12", "10"),
            F("11", L.T("11. Tax to pay"), "max(0, [8] - [10])", "11"),
            F("12", L.T("12. Overpaid tax carried forward to next month"), "max(0, [9] + [10] - [8])", "12"),
            Tag("ND", L.T("Reference: non-deductible input tax (entertainment fees, expensed)"), "ND", "non-deductible", "purchase"),
            new("95", L.T("Check: G/L 222101..222102 net"), "account", AccountTotaling: "222101..222102", CalcOppositeSign: true),
        ]));
        GlOps.PutVatStatement(m, "VAT", "PP36", new(L.T("ภ.พ.36 self-assessment of overseas services (PP36)"),
        [
            Tag("1", L.T("Service fees / license fees paid overseas"), "PP36", "base", "sale", "1"),
            Tag("2", L.T("VAT payable 7%"), "PP36", "amount", "sale", "2"),
        ]));
        GlOps.PutVatStatement(m, "VAT", L.T("Withholding tax"), new(L.T("Monthly withholding tax report (ภ.ง.ด.3 / 53 / 54) and tax withheld by customers"),
        [
            Tag("53B", L.T("PND53 income"), "PND53", "base", null, "53B"), Tag("53T", L.T("PND53 tax withheld"), "PND53", "amount", null, "53T"),
            Tag("3B", L.T("PND3 income"), "PND3", "base", null, "3B"), Tag("3T", L.T("PND3 tax withheld"), "PND3", "amount", null, "3T"),
            Tag("54B", L.T("PND54 income"), "PND54", "base", null, "54B"), Tag("54T", L.T("PND54 tax withheld"), "PND54", "amount", null, "54T"),
            Tag("WB", L.T("Income withheld by customers (50 ทวิ received)"), "WHT-IN", "base", null, "WB"), Tag("WT", L.T("Tax withheld by customers (credited against corporate income tax)"), "WHT-IN", "amount", null, "WT"),
        ]));
    }

    /// November 2026: a freight invoice paid in two parts; each payment withholds its share of the 1% WHT (BC APAC: WHT at payment).
    static void November(GlBook gl)
    {
        gl.M.Clock = new DateTime(2026, 11, 20, 16, 0, 0);
        var freight = Bc(gl, "purchase", D(11, 3), "Speedy Logistics Co., Ltd.", Ln(L.T("Transport services"), 1, 30000));
        Pay(gl, freight, D(11, 10), amount: 16050);
        Pay(gl, freight, D(11, 20));
    }

    /// October 2026: documents with VAT from the posting setup, WHT at payment; PP36 paid on 7 November.
    static void October(GlBook gl)
    {
        gl.M.Clock = new DateTime(2026, 10, 31, 17, 0, 0);
        Bc(gl, "purchase", D(10, 2), "Siam Office Supply Co., Ltd.", Ln(L.T("Office equipment"), 80, 8000));
        Bc(gl, "purchase", D(10, 3), "Chanthaburi Fruit Cooperative", Ln(L.T("Fresh durian"), 1200, 70));
        var rent = Bc(gl, "purchase", D(10, 1), "Rama Property Co., Ltd.", Ln(L.T("Office rent"), 1, 60000));
        Bc(gl, "sale", D(10, 5), "Bangkok Retail Co., Ltd.", Ln(L.T("Office equipment"), 50, 14000));
        Bc(gl, "sale", D(10, 8), "Lion City Imports Pte. Ltd.", Ln(L.T("Office equipment"), 20, 11500));
        Bc(gl, "sale", D(10, 10), "Thai Fresh Market Co., Ltd.", Ln(L.T("Fresh durian"), 1000, 120));
        var ad = Bc(gl, "purchase", D(10, 12), "Krungthep Media Co., Ltd.", Ln(L.T("Advertising services"), 1, 50000));
        var freight = Bc(gl, "purchase", D(10, 14), "Speedy Logistics Co., Ltd.", Ln(L.T("Transport services"), 1, 20000));
        Bc(gl, "purchase", D(10, 16), "Sukhumvit Restaurant Co., Ltd.", Ln(L.T("Business entertainment"), 1, 15000));
        var tr = Bc(gl, "purchase", D(10, 18), L.T("Nok Srisuk (freelance translator)"), Ln(L.T("Translation service"), 1, 10000));
        var lic = Bc(gl, "purchase", D(10, 20), "CloudSoft Pte. Ltd.", Ln(L.T("Software license"), 1, 100000));
        var fee = Bc(gl, "sale", D(10, 22), "Bangkok Retail Co., Ltd.", Ln(L.T("Consulting service"), 1, 80000));
        foreach (var inv in new[] { rent, ad, freight, tr, lic }) Pay(gl, inv, D(10, 25));
        Pay(gl, fee, D(10, 28));


        // PP36 for October paid on 7 November: the 7,000 owed is paid and the input VAT is realized (credited on the November PP30).
        gl.M.Clock = new DateTime(2026, 11, 7, 10, 0, 0);
        gl.PostTaxPayment(new("PP36", D(10, 1), D(10, 31), D(11, 7)));
    }
}
