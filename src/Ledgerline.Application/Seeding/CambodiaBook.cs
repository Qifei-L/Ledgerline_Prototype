using Ledgerline.Domain.GeneralLedger;
using Ledgerline.Domain.Reporting;
using static Ledgerline.Application.Seeding.Kit;

namespace Ledgerline.Application.Seeding;

/// Cambodia (books in USD, KHR as a parallel currency): VAT 10%, 0% export, non-taxable supplies, entertainment input VAT not creditable,
/// reverse charge on an imported service (Sub-Decree 49/2024), WHT 10% rent / 15% services to unregistered residents / 14% non-residents.
/// October 2026 posted; every entry in KHR at its own date's NBC rate. November: an import where GDCE's customs value differs from
/// the invoice price (duty = item charge into cost; import VAT = Full VAT line with the customs-based VAT base, deductible).
public static class CambodiaBook
{
    const string Steel = "Siam Steel Coil Co., Ltd.";
    static string Gdce => L.T("General Department of Customs and Excise (GDCE)");
    static string Coil => L.T("Imported steel coil");
    static string ImportVat => L.T("Import VAT (collected by customs)");

    public static BcMaster Basic() => BcMaster.Basic(
    [
        ("1002", L.T("Bank deposit (ABA Bank)")), ("1122", L.T("Accounts receivable")), ("1401", L.T("Merchandise purchases")), ("1405", L.T("Merchandise")),
        ("2202", L.T("Accounts payable")), ("2241", L.T("Other payables")),
        ("222101", L.T("Output VAT")), ("222102", L.T("Input VAT")), ("222103", L.T("VAT payable (settlement)")), ("222104", L.T("Reverse-charge VAT (overseas services)")),
        ("222121", L.T("Withholding tax payable - resident")), ("222122", L.T("Withholding tax payable - non-resident")),
        ("4104", L.T("Retained earnings")),
        ("600101", L.T("Merchandise sales revenue")), ("600102", L.T("Merchandise sales revenue - export")), ("600104", L.T("Service revenue")),
        ("640101", L.T("Cost of sales")), ("6602", L.T("Administrative expenses")), ("660201", L.T("Administrative expenses - entertainment")), ("660202", L.T("Administrative expenses - rent")),
        ("660203", L.T("Administrative expenses - professional fees")), ("660204", L.T("Administrative expenses - overseas IT services")),
    ], "ABA Bank");

    public static void Load(GlBook gl)
    {
        gl.M.Clock = new DateTime(2026, 9, 1, 9, 0, 0);
        Setup(gl);
        gl.CreateVatPeriods(2026);
        October(gl);
        OpenReturn(gl, "2026-10");
        November(gl);
        gl.M.Clock = null;
        gl.Notes.Add(L.T("Cambodia company: the books are kept in USD (2 decimals); Cambodian riel (KHR, 0 decimals) is a parallel currency. Every G/L entry and VAT entry is converted to riel at posting, at the NBC rate of its own posting date (the rate table's rate for that day, or the nearest earlier day on holidays) and rounded to a whole number. The few riel of rounding difference in a batch of entries, and the riel exchange difference on USD documents at payment or receipt, are posted to 6602 Administrative expenses (riel amount only). The rates are real NBC rates fetched through Frankfurter, for example 2026-10-30 1 USD = 4,081 KHR (the rate table stores 4081 KHR = 1 USD as two amounts)."));
        gl.Notes.Add(L.T("For VAT, see Tax > VAT report (monthly return; choosing currency KHR adds up the riel amounts on the entries directly, with no month-end re-conversion) or VAT return VATR-2026-10 (USD). P2 prepaid profit tax = turnover x 1%; V12 takes V14 of the previous return (credit carried forward). For withholding tax, see the VAT report \"Withholding tax\" or Tax > Withholding tax entries (WHT-R resident, WHT-NR non-resident). The trial balance can be viewed in the KHR parallel currency."));
        gl.Notes.Add(L.T("Pending: input VAT on reverse charge (V9) is deductible in the current month; the owner has not decided yet."));
        gl.Notes.Add(L.T("Import (customs value differs from invoice value): on 11-03 buy 100 tons of imported steel coil from Siam Steel Coil, Thailand, at 500 = 50,000 USD (overseas vendor charges no Cambodian VAT, 0%); debit 1405 Merchandise 50,000, credit 2202 Accounts payable 50,000. On 11-06 customs (GDCE) assesses on a dutiable value of 55,000 (5,000 above the invoice): duty 7% x 55,000 = 3,850, allocated by amount to the 11-03 receipt as item charge CUSTOMS and included in item cost; import VAT 10% x (55,000 + 3,850) = 5,885, posted on a \"full tax\" line (the whole line is tax, not cost), debit 222102 Input VAT, with the VAT entry base set to the customs figure 58,850. On 11-10 pay customs 3,850 + 5,885 = 9,735 from ABA Bank. Result: steel coil unit cost = (50,000 + 3,850) / 100 = 538.50; the extra 5,000 of customs value is not in cost and only enlarges the VAT base. The November return shows V15 import taxable value 58,850 and V16 import VAT 5,885, counted in V10 deductible input tax; there is no output tax this month, so V14 carries the credit forward (riel amounts are converted per entry at the NBC rate of its own date, for example 4,088 for the 11-06 customs document). See VAT return VATR-2026-11, inventory valuation, receipt cost details and item charge details; on the customs document click \"Navigate\" to see the VAT entries, G/L entries and value entries."));
    }

    static void Setup(GlBook gl)
    {
        var m = gl.M;
        GlOps.AddLocation(m, new(L.T("Phnom Penh warehouse")));
        GlOps.PutPartyGroup(m, m.CustomerGroups, new(L.T("Domestic customers"), "1122"));
        GlOps.PutPartyGroup(m, m.CustomerGroups, new(L.T("Overseas customers"), "1122"));
        GlOps.PutPartyGroup(m, m.VendorGroups, new(L.T("Domestic vendors"), "2202"));
        GlOps.PutPartyGroup(m, m.VendorGroups, new(L.T("Overseas vendor"), "2202"));
        Kit.Groups(m, "inventory", (L.T("Item"), L.T("Goods bought for resale")));
        foreach (var loc in new[] { "", L.T("Phnom Penh warehouse") }) GlOps.PutInventorySetup(m, new(loc, L.T("Item"), "1405"));
        Kit.Groups(m, "gen-bus", (L.T("Domestic"), L.T("Domestic customers and vendors")), (L.T("Export"), L.T("Overseas customers (export sales)")), (L.T("Import"), L.T("Overseas vendors (import purchases)")));
        Kit.Groups(m, "gen-prod", (L.T("Item"), L.T("Goods bought for resale")), (L.T("Agricultural products"), L.T("Agricultural products (exempt)")), (L.T("Service"), L.T("Services provided or purchased")),
            (L.T("Entertainment"), L.T("Business entertainment (input VAT not deductible)")), (L.T("Rent"), L.T("Building and warehouse rent")), (L.T("Overseas services"), L.T("Services provided by overseas vendors")));
        foreach (var bus in new[] { L.T("Domestic"), L.T("Export"), L.T("Import"), "" })
        {
            var sales = bus == L.T("Export") ? "600102" : bus == "" ? null : "600101";
            GlOps.PutGeneralSetup(m, new(bus, L.T("Item"), sales, "640101", "1401", "640101"));
            GlOps.PutGeneralSetup(m, new(bus, L.T("Agricultural products"), sales, "640101", "1401", "640101"));
            if (bus == "") continue;
            foreach (var (prod, acc) in new[] { (L.T("Service"), "660203"), (L.T("Entertainment"), "660201"), (L.T("Rent"), "660202"), (L.T("Overseas services"), "660204") })
                GlOps.PutGeneralSetup(m, new(bus, prod, "600104", null, acc, null));
        }

        // Expected cost (receipt before invoice): interim accounts in the chart and the posting setup, posted to G/L (starter data).
        InventoryCostOps.StarterInterim(gl, ("1409", L.T("Inventory (provisional)")), ("220202", L.T("Accounts payable - accrued")));
        // Purely configurable VAT + WHT Taxes and Fiscal Positions
        GlOps.PutTax(m, new("VAT10", L.T("Cambodia VAT 10%"), 10, Repartition: [Sale("222101", "S10"), Buy(100, "222102", "P10")]));
        GlOps.PutTax(m, new("NONTAX", L.T("No VAT 0% (agricultural products etc.)"), 0, Repartition: [Sale("222101", "NT"), Buy(100, "222102")], Clause: L.T("No VAT (2023 Law, Article 63)")));
        GlOps.PutTax(m, new("VAT10ND", L.T("Entertainment 10% (input VAT not deductible)"), 10, Repartition: [Sale("222101", "S10"), Buy(100, null, "ND")], Clause: L.T("Input VAT on entertainment is not deductible (Law, Article 70)")));
        GlOps.PutTax(m, new("ZERO", L.T("Export zero rate 0%"), 0, Repartition: [Sale("222101", "S0")], Clause: L.T("Exported goods 0%")));
        GlOps.PutTax(m, new("RC10", L.T("Non-resident services reverse charge 10%"), 10, Repartition: [Sale("222101"), Buy(100, "222102", "RCIN"), Buy(-100, "222104", "RC")],
            Clause: L.T("Services from non-residents are reverse charged by the buyer at 10% (Sub-Decree 49/2024, Article 23(3))")));
        GlOps.PutTax(m, new("NOVAT", L.T("Unregistered seller / customs duty not taxed 0%"), 0, Repartition: [Buy(100, "222102")], Clause: L.T("No VAT")));
        GlOps.PutTax(m, new("IMP0", L.T("Imported goods (invoice excludes Cambodian tax)"), 0, Repartition: [Buy(100, "222102")], Clause: L.T("VAT on imported goods is collected by customs at import, not on the vendor invoice")));
        GlOps.PutTax(m, new("IMP10", L.T("Customs import VAT 10% (full tax)"), 10, AmountType: TaxAmountType.FullTax, Repartition: [Buy(100, "222102", "IMP")],
            Clause: L.T("Import VAT 10%, base = customs dutiable value + duty (deductible input tax)")));
        GlOps.SetVatSettings(m, new(UseVatDate: true, MaxVatDifference: 0, SettlementAccount: "222103"));
        Riel(gl);

        GlOps.PutTax(m, new("WHT-R-SVC", L.T("Resident individual service withholding 15%"), 15, Category: TaxCategory.Wht, Trigger: TaxTrigger.Payment, ReturnForm: "WHT-R", RevenueType: L.T("Service fee 15%"),
            Repartition: [new(TaxUse.Purchase, 100, "222121", ["WHT-R"])]));
        GlOps.PutTax(m, new("WHT-R-RENT", L.T("Resident individual rent withholding 10%"), 10, Category: TaxCategory.Wht, Trigger: TaxTrigger.Payment, ReturnForm: "WHT-R", RevenueType: L.T("Rent 10%"),
            Repartition: [new(TaxUse.Purchase, 100, "222121", ["WHT-R"])]));
        GlOps.PutTax(m, new("WHT-NR", L.T("Non-resident withholding 14%"), 14, Category: TaxCategory.Wht, Trigger: TaxTrigger.Payment, ReturnForm: "WHT-NR", RevenueType: L.T("Non-resident 14%"),
            Repartition: [new(TaxUse.Purchase, 100, "222122", ["WHT-NR"])]));

        GlOps.PutFiscalPosition(m, new("EXPORT", L.T("Export customer (0%)"), L.T("Exported goods 0% zero rate"), [new(SourceCategory: TaxCategory.Vat, DestTax: "ZERO")]));
        GlOps.PutFiscalPosition(m, new("FOREIGN", L.T("Non-resident service vendor (RC10 + WHT-NR)"), L.T("Non-resident services reverse charge 10% + withholding 14%"),
            [new(SourceCategory: TaxCategory.Vat, DestTax: "RC10"), new(SourceCategory: TaxCategory.Wht, DestTax: "WHT-NR")]));
        GlOps.PutFiscalPosition(m, new("RES-IND", L.T("Unregistered resident individual (no VAT)"), L.T("Resident individual without VAT"), [new(SourceCategory: TaxCategory.Vat, DestTax: "NOVAT")]));
        GlOps.PutFiscalPosition(m, new("IMPORT", L.T("Overseas goods import vendor"), L.T("Invoice excludes Cambodian VAT"), [new(SourceCategory: TaxCategory.Vat, DestTax: "IMP0")]));
        GlOps.PutFiscalPosition(m, new("CUSTOMS", L.T("General Department of Customs and Excise (GDCE)"), L.T("Customs duty is not subject to VAT; import VAT uses full tax"), [new("VAT10", DestTax: "NOVAT")]));

        Groups(m, "gen-prod", (L.T("Additional fee"), L.T("Item charge (customs duty, freight)")), (L.T("Import VAT"), L.T("Import VAT collected by customs (full tax, not in cost)")));
        GlOps.PutGeneralSetup(m, new(L.T("Domestic"), L.T("Additional fee"), null, null, "1401", null, DirectCostApplied: "1401"));
        InventoryCostOps.PutCharge(m, "CUSTOMS", new(L.T("Customs duty"), L.T("Additional fee"), ["NOVAT"]));

        GlOps.AddContact(m, new("Angkor Build Co., Ltd.", GenBusPostingGroup: L.T("Domestic"), CustomerPostingGroup: L.T("Domestic customers"), VatRegistrationNo: "K001-901234567", Country: "KH"));
        GlOps.AddContact(m, new("Phnom Penh Fresh Mart", GenBusPostingGroup: L.T("Domestic"), CustomerPostingGroup: L.T("Domestic customers"), VatRegistrationNo: "K001-902345678", Country: "KH"));
        GlOps.AddContact(m, new("Bangkok Import Co., Ltd.", GenBusPostingGroup: L.T("Export"), FiscalPosition: "EXPORT", CustomerPostingGroup: L.T("Overseas customers"), VatRegistrationNo: "0105556000999", Country: "TH"));
        GlOps.AddContact(m, new("Golden Cement Co., Ltd.", GenBusPostingGroup: L.T("Domestic"), VendorPostingGroup: L.T("Domestic vendors"), VatRegistrationNo: "K001-903456789", Country: "KH"));
        GlOps.AddContact(m, new("Kampot Farm", GenBusPostingGroup: L.T("Domestic"), VendorPostingGroup: L.T("Domestic vendors"), VatRegistrationNo: "K002-904567890", Country: "KH"));
        GlOps.AddContact(m, new("Riverside Restaurant", GenBusPostingGroup: L.T("Domestic"), VendorPostingGroup: L.T("Domestic vendors"), VatRegistrationNo: "K001-905678901", Country: "KH"));
        GlOps.AddContact(m, new(L.T("Dara Chan (warehouse owner)"), GenBusPostingGroup: L.T("Domestic"), FiscalPosition: "RES-IND", VendorPostingGroup: L.T("Domestic vendors"), Country: "KH"));
        GlOps.AddContact(m, new(L.T("Sophea Lim (consultant)"), GenBusPostingGroup: L.T("Domestic"), FiscalPosition: "RES-IND", VendorPostingGroup: L.T("Domestic vendors"), Country: "KH"));
        GlOps.AddContact(m, new("Bangkok IT Services Co., Ltd.", GenBusPostingGroup: L.T("Import"), FiscalPosition: "FOREIGN", VendorPostingGroup: L.T("Overseas vendor"), VatRegistrationNo: "0105556000888", Country: "TH"));
        GlOps.AddContact(m, new(Steel, GenBusPostingGroup: L.T("Import"), FiscalPosition: "IMPORT", VendorPostingGroup: L.T("Overseas vendor"), VatRegistrationNo: "0105556000777", Country: "TH"));
        GlOps.AddContact(m, new(Gdce, GenBusPostingGroup: L.T("Domestic"), FiscalPosition: "CUSTOMS", VendorPostingGroup: L.T("Domestic vendors"), Country: "KH"));

        GlOps.AddItem(m, new(L.T("Cement"), L.T("Ton"), GenProdPostingGroup: L.T("Item"), InventoryPostingGroup: L.T("Item"), Taxes: ["VAT10"]));
        GlOps.AddItem(m, new(L.T("Fresh vegetables"), L.T("Kilogram"), GenProdPostingGroup: L.T("Agricultural products"), InventoryPostingGroup: L.T("Item"), Taxes: ["NONTAX"]));
        GlOps.AddItem(m, new(L.T("Installation service"), L.T("Trip"), Type: ItemType.Service, GenProdPostingGroup: L.T("Service"), Taxes: ["VAT10"]));
        GlOps.AddItem(m, new(L.T("Business entertainment"), L.T("Trip"), Type: ItemType.Service, GenProdPostingGroup: L.T("Entertainment"), Taxes: ["VAT10ND"]));
        GlOps.AddItem(m, new(L.T("Warehouse rent"), L.T("months"), Type: ItemType.Service, GenProdPostingGroup: L.T("Rent"), Taxes: ["VAT10", "WHT-R-RENT"]));
        GlOps.AddItem(m, new(L.T("Consulting service"), L.T("Trip"), Type: ItemType.Service, GenProdPostingGroup: L.T("Service"), Taxes: ["VAT10", "WHT-R-SVC"]));
        GlOps.AddItem(m, new(L.T("IT support service"), L.T("months"), Type: ItemType.Service, GenProdPostingGroup: L.T("Overseas services"), Taxes: ["VAT10", "WHT-R-SVC"]));
        GlOps.AddItem(m, new(Coil, L.T("Ton"), GenProdPostingGroup: L.T("Item"), InventoryPostingGroup: L.T("Item"), Taxes: ["VAT10"]));
        GlOps.AddItem(m, new(ImportVat, L.T("Trip"), Type: ItemType.Service, GenProdPostingGroup: L.T("Import VAT"), Taxes: ["IMP10"]));

        GlOps.PutVatStatement(m, "VAT", L.T("Monthly return"), MonthlyReturn(false));
        GlOps.PutVatStatement(m, "VAT", L.T("Withholding tax"), new(L.T("Monthly withholding tax report"),
        [
            Tag("RB", L.T("Resident: income"), "WHT-R", "base", null, "WHT-R-B"), Tag("RT", L.T("Resident: tax withheld"), "WHT-R", "amount", null, "WHT-R"),
            Tag("NB", L.T("Non-resident: income"), "WHT-NR", "base", null, "WHT-NR-B"), Tag("NT", L.T("Non-resident: tax withheld"), "WHT-NR", "amount", null, "WHT-NR"),
        ]));
    }

    /// The USD/KHR rate published by the NBC (1 USD = ? KHR, real figures taken through Frankfurter v2), each published day from 2026-09-30 to 2026-12-04;
    /// there are no figures on weekends and holidays, and posting uses the nearest earlier day.
    static readonly (int M, int D, decimal Khr)[] NbcUsdKhr =
    [
        (9, 30, 4055), (10, 1, 4054), (10, 2, 4056), (10, 5, 4057), (10, 6, 4061), (10, 7, 4062), (10, 8, 4066), (10, 9, 4069),
        (10, 13, 4070), (10, 14, 4070), (10, 16, 4067), (10, 19, 4067), (10, 20, 4070), (10, 21, 4072), (10, 22, 4077), (10, 23, 4079),
        (10, 26, 4084), (10, 27, 4084), (10, 28, 4083), (10, 30, 4081), (11, 2, 4080), (11, 3, 4084), (11, 4, 4085), (11, 5, 4086),
        (11, 6, 4088), (11, 10, 4090), (11, 11, 4084), (11, 12, 4078), (11, 13, 4073), (11, 16, 4066), (11, 17, 4065), (11, 18, 4067),
        (11, 19, 4066), (11, 20, 4063), (11, 26, 4059), (11, 27, 4060), (11, 30, 4061), (12, 1, 4064), (12, 2, 4068), (12, 3, 4071),
        (12, 4, 4072),
    ];

    /// Riel: currency KHR (0 decimals) and the NBC rate (the rate table stores things like 1 KHR = 1/4081 USD), then set as a parallel currency (position 1, converted by the transaction currency amount and
    /// the rate on the posting date; rounding differences and exchange differences go to 6602 administrative expenses). Set before the first posting, after which every entry and VAT entry carries a riel amount.
    static void Riel(GlBook gl)
    {
        var m = gl.M;
        // The exchange difference of USD documents in riel on receipts / payments (each by the rate on its own date) is recorded to the exchange gain / loss account of the KHR currency card; the book has no separate exchange gain / loss account, so it also goes to 6602.
        FinanceOps.PutCurrency(m, "KHR", new(L.T("Cambodian riel"), 0, "6602", "6602", "6602", "6602"));
        FinanceOps.PutRates(m, "KHR", NbcUsdKhr.Select(r => ExchRateReq.Pair(D(r.M, r.D), r.Khr, 1m)).ToList(),
            RateSource.Download, L.T("Frankfurter (NBC)"));
        gl.AddParallelCurrency(new(1, "KHR", 0, "transaction", "posting", "6602", "6602"));
    }

    /// The monthly return. The import rows (V15 / V16) were added in November, when the first import came: October's return was
    /// already suggested without them.
    static VatStatementReq MonthlyReturn(bool imports) => new(L.T("Monthly return (prepaid profit tax and VAT sections)"),
    [
        Text(L.T("Prepaid profit tax")),
        F("P1", L.T("Turnover (excluding VAT)"), "[V1] + [V3] + [V4]", "P1"),
        F("P2", L.T("Prepaid profit tax 1%"), "[P1] * 0.01", "P2"),
        Text(L.T("VAT")),
        Tag("V1", L.T("Taxable sales (10%)"), "S10", "base", "sale", "V1"),
        Tag("V2", L.T("Output tax amount"), "S10", "amount", "sale", "V2"),
        Tag("V3", L.T("Zero-rated sales (export)"), "S0", "base", "sale", "V3"),
        Tag("V4", L.T("Non-taxable sales"), "NT", "base", "sale", "V4"),
        Tag("V5", L.T("Reverse charge: non-resident services amount"), "RC", "base", "sale", "V5"),
        Tag("V6", L.T("Reverse charge: VAT payable"), "RC", "amount", "sale", "V6"),
        Tag("V7", L.T("Local purchases (deductible)"), "P10", "base", "purchase", "V7"),
        Tag("V8", L.T("Local purchases input tax"), "P10", "amount", "purchase", "V8"),
        Tag("V9", L.T("Reverse-charge input tax (pending: deductible in the current month?)"), "RCIN", "amount", "purchase", "V9"),
        .. (imports ? new[]
        {
            Tag("V15", L.T("Imported goods taxable value (customs dutiable value + duty)"), "IMP", "base", "purchase", "V15"),
            Tag("V16", L.T("Import VAT (collected by customs, deductible)"), "IMP", "amount", "purchase", "V16"),
            F("V10", L.T("Total deductible input tax"), "[V8] + [V9] + [V16]", "V10"),
        } : [F("V10", L.T("Total deductible input tax"), "[V8] + [V9]", "V10")]),
        Carry("V12", L.T("Credit carried forward from last month"), "V14", "V12"),
        F("V11", L.T("VAT payable this month"), "max(0, [V2] + [V6] - [V10] - [V12])", "V11"),
        F("V14", L.T("Credit carried forward to next month"), "max(0, [V10] + [V12] - [V2] - [V6])", "V14"),
        Tag("ND", L.T("Reference: non-deductible input tax (entertainment, expensed)"), "ND", "non-deductible", "purchase"),
        new("95", L.T("Check: G/L 222101..222104 net"), "account", AccountTotaling: "222101..222104", CalcOppositeSign: true),
    ]);

    static void October(GlBook gl)
    {
        gl.M.Clock = new DateTime(2026, 10, 31, 17, 0, 0);
        Bc(gl, "purchase", D(10, 2), "Golden Cement Co., Ltd.", Ln(L.T("Cement"), 150, 160));
        Bc(gl, "purchase", D(10, 3), "Kampot Farm", Ln(L.T("Fresh vegetables"), 1000, 1.5m));
        var rent = Bc(gl, "purchase", D(10, 1), L.T("Dara Chan (warehouse owner)"), Ln(L.T("Warehouse rent"), 1, 1500));
        Bc(gl, "sale", D(10, 6), "Angkor Build Co., Ltd.", Ln(L.T("Cement"), 100, 250));
        Bc(gl, "sale", D(10, 9), "Bangkok Import Co., Ltd.", Ln(L.T("Cement"), 40, 240));
        Bc(gl, "sale", D(10, 11), "Phnom Penh Fresh Mart", Ln(L.T("Fresh vegetables"), 800, 2.5m));
        Bc(gl, "sale", D(10, 15), "Angkor Build Co., Ltd.", Ln(L.T("Installation service"), 1, 3000));
        Bc(gl, "purchase", D(10, 16), "Riverside Restaurant", Ln(L.T("Business entertainment"), 1, 812.35m));
        var advice = Bc(gl, "purchase", D(10, 18), L.T("Sophea Lim (consultant)"), Ln(L.T("Consulting service"), 1, 1000));
        var it = Bc(gl, "purchase", D(10, 20), "Bangkok IT Services Co., Ltd.", Ln(L.T("IT support service"), 1, 5000));
        foreach (var inv in new[] { rent, advice, it }) Pay(gl, inv, D(10, 25));
    }

    /// November: an import whose customs value (GDCE) is higher than the invoice price. Duty is an item charge (into cost);
    /// import VAT is a full-VAT line (deductible, not cost) whose VAT base is the customs value + duty. Then the November return.
    static void November(GlBook gl)
    {
        var m = gl.M;
        gl.M.Clock = new DateTime(2026, 11, 30, 17, 0, 0);
        // 1. The first import: the return gets its import rows (October's return was suggested before, without them).
        GlOps.PutVatStatement(m, "VAT", L.T("Monthly return"), MonthlyReturn(true));
        // 2. Goods: 100 t × 500 = 50,000, received and invoiced; the foreign supplier charges no Cambodian VAT.
        var goods = GlOps.Post(gl, new("purchase", D(11, 3), Steel, m.Locations[0].Name, null, [Ln(Coil, 100, 500)], ExternalDocNo: "SSC-INV-2611-015"));
        // 3. Customs declaration: customs value 55,000; duty 7% × 55,000 = 3,850 (item charge, by amount, to the goods);
        //    import VAT 10% × (55,000 + 3,850) = 5,885, the whole line is VAT, base 58,850.
        const decimal customsValue = 55000m, duty = 3850m;
        var customs = GlOps.Post(gl, new("purchase", D(11, 6), Gdce, null, null,
        [
            new(null, 1, duty, null, null, 0, 0, null, Charge: "CUSTOMS", AssignMethod: ChargeAssignMethod.Amount, AssignTo: [goods.No]),
            new(ImportVat, 1, Money.Round((customsValue + duty) * 0.10m), null, null, 0, 0, null, VatBaseAmount: customsValue + duty),
        ], ExternalDocNo: "GDCE SAD 2611-00873"));
        // 4. Paid to GDCE from the bank: 3,850 + 5,885 = 9,735.
        Pay(gl, customs, D(11, 10));
        gl.M.Clock = new DateTime(2026, 12, 5, 10, 0, 0);
        gl.SuggestReturnLines(gl.CreateVatReturn("2026-11").No);
    }
}
