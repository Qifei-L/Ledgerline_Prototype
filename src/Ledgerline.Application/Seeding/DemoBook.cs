using Ledgerline.Domain.GeneralLedger;
using Ledgerline.Domain.Reporting;

namespace Ledgerline.Application.Seeding;

/// The demo book that POST /api/reset loads: three fiscal years (2024 and 2025 closed, 2026 open).
/// Change it freely; it only calls the same operations as the API.
public static class DemoBook
{
    static DateTime D(int y, int m, int d) => new(y, m, d);
    static LineReq Ln(string item, decimal qty, decimal price = 0) => new(item, qty, price, null, null, 0, 0, null);
    /// A line with item tracking: a lot (with expiry) or a serial.
    static LineReq T(string item, decimal qty, decimal price, string? lot = null, DateTime? expiry = null, string? serial = null) =>
        new(item, qty, price, null, null, 0, 0, null, Lot: lot, Serial: serial, Expiry: expiry);
    static LineReq J(string acc, decimal debit, decimal credit, string memo, List<AllocReq>? alloc = null) =>
        new(null, 0, 0, null, acc, debit, credit, memo, Allocations: alloc);

    /// A voucher line on the ICBC bank account: the bank ledger records it and posts its G/L account (1002 is a control account).
    static LineReq B(decimal debit, decimal credit, string memo) => new(null, 0, 0, null, null, debit, credit, memo, Bank: L.T("ICBC"));

    /// Move the allowed posting period the way an accountant would (logged in the change log).
    static void Period(GlBook gl, DateTime? from, DateTime? to, DateTime when)
    {
        gl.M.Clock = when.AddHours(9);
        GlOps.SetPeriod(gl, new(from, to));
    }

    /// Monthly office rent posted as a regular voucher with 60%/40% department allocation (using voucher template pattern instead of recurring journal).
    static void PostMonthlyRent(GlBook gl, DateTime date) => GlOps.Post(gl, new("manual", date, null, null, null,
    [
        J("6602", 1500, 0, L.T("Office rent"), [new("6602", 60, L.T("Sales department"), null), new("6602", 40, L.T("Administration department"), null)]),
        J("2241", 0, 1500, L.T("Office rent"))
    ]));

    /// One month of VAT: return created, lines suggested, released, submitted (simulated), then the settlement posted on the last day.
    static void VatMonth(GlBook gl, int y, int m)
    {
        var keep = gl.M.Clock;
        var p = gl.VatPeriod($"{y}-{m:00}");
        gl.M.Clock = p.End.AddDays(8).AddHours(10);
        var r = gl.CreateVatReturn(p.No);
        gl.SuggestReturnLines(r.No);
        gl.ReleaseReturn(r.No);
        gl.M.Clock = p.End.AddDays(10).AddHours(16);
        gl.SubmitReturn(r.No);
        if (gl.VatEntries.VatDateBetween(p.Start, p.End).Any(v => !v.Closed && v.Type != VatEntryType.Settlement))
            gl.SettleVat(p.Start, p.End, p.End, null, true);
        else p.Status = VatPeriodStatus.Closed;
        gl.M.Clock = keep;
    }

    public static void Load(GlBook gl)
    {
        gl.M.Clock = D(2024, 1, 2).AddHours(9);
        Master(gl);
        Period(gl, D(2024, 1, 1), D(2026, 12, 31), D(2024, 1, 2));
        foreach (var y in new[] { 2024, 2025, 2026 }) gl.CreateVatPeriods(y);

        // ---------- 2024 ----------
        Year(gl, 2024, 0m);
        gl.M.Clock = D(2024, 6, 15).AddHours(10);
        GlOps.RenameAccount(gl.M, "6602", L.T("Administrative expenses - general"));
        gl.AdjustCost();
        for (var m = 1; m <= 12; m++) VatMonth(gl, 2024, m);
        gl.CloseYear(2024, gl.RetainedEarningsId);
        Period(gl, D(2025, 1, 1), null, D(2025, 1, 10));

        // Setup changes during 2025 (they show in the change log; postings keep what they used)
        gl.M.Clock = D(2025, 3, 1).AddHours(14);
        GlOps.AddAccount(gl.M, new("1402", L.T("Goods in transit")));
        GlOps.PutGeneralSetup(gl.M, new(L.T("Domestic"), L.T("Steel"), Purchase: "1402"));
        gl.M.Clock = D(2025, 7, 1).AddHours(11);
        GlOps.SetItem(gl.M, GlOps.FindItem(gl.M, L.T("Silver ingot")), new(L.T("Silver ingot"), InventoryPostingGroup: L.T("Merchandise")));

        // ---------- 2025 ----------
        Year(gl, 2025, 100m);
        // Late in December: sell silver, then enter a purchase dated before the sale.
        // Adjust Cost is NOT run before the year is closed, so the sale's cost difference is still pending.
        GlOps.Post(gl, new("sale", D(2025, 12, 5), L.T("East China Machinery"), L.T("Main warehouse"), null, [Ln(L.T("Silver ingot"), 800, 7.5m)]));
        GlOps.Post(gl, new("purchase", D(2025, 12, 1), L.T("Shanghai Steel Supply"), L.T("Main warehouse"), null, [T(L.T("Silver ingot"), 1000, 6.5m, "AG202512", D(2028, 12, 1))], ExternalDocNo: "SG-251201"));
        for (var m = 1; m <= 12; m++) VatMonth(gl, 2025, m);
        gl.CloseYear(2025, gl.RetainedEarningsId);
        Period(gl, D(2026, 1, 1), null, D(2026, 1, 5));

        // A 2025 invoice found in 2026: refused, because 2025 is outside the allowed posting period.
        try { GlOps.Post(gl, new("purchase", D(2025, 12, 28), L.T("Shanghai Steel Supply"), L.T("Main warehouse"), null, [Ln(L.T("Precision bearing"), 10, 80)], ExternalDocNo: "SG-251228")); }
        catch (Exception e) when (e is ArgumentException or Ledgerline.Domain.Platform.DomainException) { gl.Notes.Add(L.T("A purchase invoice dated 2025-12-28 entered in 2026 was rejected ({0}).", e.Message)); }

        // Adjust Cost now: the 2025-12-05 sale's difference lands on the first allowed date, 2026-01-01.
        var before = gl.Values.Count;
        gl.AdjustCost();
        var adj = gl.Values.After(before).FirstOrDefault(v => v.ValuationDate.Year == 2025);
        if (adj != null) gl.Notes.Add(L.T("The cost difference of {0:N2} on the 2025-12-05 silver sale is booked on {1:yyyy-MM-dd} when cost is adjusted in 2026 (2025 is closed).", adj.Amount, adj.Date));

        // ---------- 2026 ----------
        for (var m = 1; m <= 10; m++) PostMonthlyRent(gl, D(2026, m, 1));
        Year2026(gl);
        InventoryCostDemo.October(gl);
        for (var m = 1; m <= 10; m++) VatMonth(gl, 2026, m);
        Period(gl, D(2026, 11, 1), D(2026, 12, 31), D(2026, 11, 2));
        InventoryCostDemo.NovemberDecember(gl);
        BankStatements(gl);
        // November is the open VAT period: a return with suggested lines, not released yet.
        gl.M.Clock = D(2026, 11, 20).AddHours(17);
        gl.SuggestReturnLines(gl.CreateVatReturn("2026-11").No);

        // Silver is blocked for sales: a new sale is refused.
        gl.M.Clock = D(2026, 11, 19).AddHours(16);
        GlOps.SetItem(gl.M, GlOps.FindItem(gl.M, L.T("Silver ingot")), new(L.T("Silver ingot"), SalesBlocked: true));
        try { GlOps.Post(gl, new("sale", D(2026, 11, 20), "Pacific Trading", L.T("Main warehouse"), null, [Ln(L.T("Silver ingot"), 100, 7.2m)])); }
        catch (Exception e) when (e is ArgumentException or Ledgerline.Domain.Platform.DomainException) { gl.Notes.Add(L.T("Silver ingot has a sales block; a sales invoice for it was rejected: {0}", e.Message)); }
        gl.Notes.Add(L.T("Precision instruments are tracked by serial number with specific costing: three units bought at 12,000 / 12,500 / 13,000, SN-002 sold on 2026-11-21, so the cost of sales is exactly 12,500. Silver ingot is tracked by lot and expiry date; a sale without a lot number picks the lot with the earliest expiry date (FEFO)."));
        gl.Notes.Add(L.T("The 2026-11-18 sales invoice SI has one installation service line (service) and one precision bearing line (inventory): the service line has revenue and tax only, with no inventory or cost of sales; unit prices are taken from the item cards."));
        gl.Notes.Add(L.T("VAT: every month from 2024-01 to 2026-10 is filed (submitted) with the VAT settlement posted, and the periods are closed; 2026-11 is an open period, with the return lines suggested but not yet published."));
        gl.Notes.Add(L.T("VAT special cases in 2026-11: 11-07 overseas software service (reverse charge, output and input tax both recorded); 11-09 staff welfare goods (input tax 100% non-deductible, expensed to administrative expenses); 11-15 equipment maintenance fee on a direct voucher (includes 6% tax, input tax split out on posting); 11-16 customs import VAT (full tax)."));

        // Warehouse setup for Assembly and Replenishment plan: galvanized pipe is made from hot-rolled plate; two items have reorder rules,
        // and Precision bearing (274 in stock, reorder point 300) already shows a suggestion.
        gl.M.Clock = D(2026, 11, 25).AddHours(10);
        try
        {
            WarehouseOps.PutBom(gl.M, new(L.T("Galvanized steel pipe"), [new(L.T("Hot-rolled steel plate"), 1.05m)]));
            WarehouseOps.PutPlanning(gl.M, new(L.T("Precision bearing"), "fixed", 300, ReorderQty: 200, Vendor: L.T("Shanghai Steel Supply"), LeadTimeDays: 7, SafetyStock: 50));
            WarehouseOps.PutPlanning(gl.M, new(L.T("Hot-rolled steel plate"), "max", 30, MaxInventory: 80, Vendor: L.T("Shanghai Steel Supply"), LeadTimeDays: 10));
        }
        catch (Exception e) when (e is ArgumentException or Ledgerline.Domain.Platform.DomainException) { gl.Notes.Add(L.T("Assembly / replenishment examples were not created: {0}", e.Message)); }

        gl.M.Clock = null;
        gl.Notes.Add(L.T("Profit and loss was carried forward for 2024 and 2025 (C date 12-31) but not yet for 2026. Allowed posting period is 2026-11-01 to 2026-12-31."));
        gl.Notes.Add(L.T("The duplicate courier fee of 2026-11-12 is reversed in the opposite direction; the wrong batch of 2026-11-13 is reversed with a negative (correction) entry. Compare the debit and credit turnover of 6602 in the chart of accounts."));
    }

    /// Business Central setup: posting groups, posting setup tables, categories, templates, parties, items.
    /// Public so the bulk loader builds the same structure.
    public static void Master(GlBook gl)
    {
        var m = gl.M;
        GlOps.AddLocation(m, new(L.T("Main warehouse")));
        GlOps.AddLocation(m, new(L.T("Consignment warehouse")));

        // Customer / vendor posting groups → receivables / payables account
        GlOps.PutPartyGroup(m, m.CustomerGroups, new(L.T("Domestic customers"), "1122"));
        GlOps.PutPartyGroup(m, m.CustomerGroups, new(L.T("Overseas customers"), "1122"));
        GlOps.PutPartyGroup(m, m.VendorGroups, new(L.T("Domestic vendors"), "2202"));
        GlOps.PutPartyGroup(m, m.VendorGroups, new(L.T("Overseas vendor"), "2202"));

        // General business posting groups: Domestic both ways, Export = foreign customers, Import = foreign vendors.
        Kit.Groups(m, "gen-bus", (L.T("Domestic"), L.T("Domestic customers and vendors")), (L.T("Export"), L.T("Overseas customers (export sales)")), (L.T("Import"), L.T("Overseas vendors (import purchases)")));
        Kit.Groups(m, "gen-prod", (L.T("Steel"), L.T("Steel such as plates and sections")), (L.T("Precious metals"), L.T("Precious metals such as gold and silver")), (L.T("Finished goods"), L.T("Finished goods that can be sold directly")),
            (L.T("Service"), L.T("Services provided or purchased")), (L.T("Auxiliary materials"), L.T("Auxiliary materials such as packaging (not stocked)")), (L.T("Welfare"), L.T("Staff welfare supplies (input tax not deductible)")));
        Kit.Groups(m, "inventory", (L.T("Raw materials"), L.T("Raw materials for production")), (L.T("Merchandise"), L.T("Goods that can be sold directly")));
        // General posting setup: gen. bus × gen. prod (blank bus = item journals such as adjustments)
        foreach (var (bus, sales) in new[] { (L.T("Domestic"), (string?)null), (L.T("Export"), "600102"), ("", null) })
        {
            GlOps.PutGeneralSetup(m, new(bus, L.T("Steel"), sales ?? (bus == "" ? null : "600103"), "640103", "1401", "1901"));
            GlOps.PutGeneralSetup(m, new(bus, L.T("Precious metals"), sales ?? (bus == "" ? null : "600101"), "640101", "1401", "1901"));
            GlOps.PutGeneralSetup(m, new(bus, L.T("Finished goods"), sales ?? (bus == "" ? null : "600101"), "640101", "1401", "1901"));
        }
        // Overhead Applied: the credit side of Hot-rolled steel plate's 2% indirect cost put into inventory on each purchase;
        // kept with the cost of sales accounts (as BC's CRONUS does) and set against the real overheads at period end.
        GlOps.AddAccount(m, new("640190", L.T("Overhead applied")));
        foreach (var bus in new[] { L.T("Domestic"), L.T("Export"), "" })
            GlOps.PutGeneralSetup(m, new(bus, L.T("Steel"), OverheadApplied: "640190"));

        // Inventory posting setup: location × inventory posting group (blank location is its own row)
        foreach (var loc in new[] { "", L.T("Main warehouse") })
        {
            GlOps.PutInventorySetup(m, new(loc, L.T("Raw materials"), "1403"));
            GlOps.PutInventorySetup(m, new(loc, L.T("Merchandise"), "1405"));
        }
        GlOps.PutInventorySetup(m, new(L.T("Consignment warehouse"), L.T("Raw materials"), "1406"));
        GlOps.PutInventorySetup(m, new(L.T("Consignment warehouse"), L.T("Merchandise"), "1406"));

        // Purely configurable Taxes + Fiscal Positions (replaces BC VAT Bus/Prod posting groups & 2D setup matrix)
        GlOps.PutTax(m, new("VAT13", L.T("Domestic VAT 13%"), 13, SalesAccount: "222101", PurchaseAccount: "222102", SalesTags: ["S13"], PurchaseTags: ["P13"]));
        GlOps.PutTax(m, new("VAT6", L.T("Modern services VAT 6%"), 6, SalesAccount: "222101", PurchaseAccount: "222102", SalesTags: ["S6"], PurchaseTags: ["P6"]));
        GlOps.PutTax(m, new("EXP0", L.T("Export zero rate 0%"), 0, SalesAccount: "222101", PurchaseAccount: "222102", SalesTags: ["S0"], Clause: L.T("Exported goods are zero-rated for VAT")));
        GlOps.PutTax(m, new("RC6", L.T("Overseas services reverse charge 6%"), 6, SalesAccount: "222101", PurchaseAccount: "222102", ReverseChargeAccount: "222104",
            PurchaseTags: ["RCIN"], ReverseChargeTags: ["RC"], Clause: L.T("Services provided by overseas entities; the buyer withholds and pays the VAT")));
        GlOps.PutTax(m, new("VAT13ND", L.T("Collective welfare 13% (not deductible)"), 13, SalesAccount: "222101", PurchaseAccount: "222102", NonDeductiblePercent: 100,
            SalesTags: ["S13"], NonDeductibleTags: ["ND"], Clause: L.T("Input tax on goods purchased for collective welfare is not deductible")));
        GlOps.PutTax(m, new("IMPVAT", L.T("Customs import VAT (full tax)"), 13, AmountType: TaxAmountType.FullTax, SalesAccount: "222101", PurchaseAccount: "222102", PurchaseTags: ["IMP"]));
        GlOps.PutTax(m, new("VAT13P", L.T("13% partial deduction (60% deducted / 40% to cost)"), 13,
            Repartition: [new(TaxUse.Sale, 100, "222101", ["S13"]), new(TaxUse.Purchase, 60, "222102", ["P13"]), new(TaxUse.Purchase, 40, null, ["ND"], NonDeductible: true)],
            Clause: L.T("Purchases also used for exempt items; input tax is deducted at 60%")));
        GlOps.PutTax(m, new("VAT13C", L.T("13% realized on receipt (cash basis)"), 13, Trigger: TaxTrigger.Payment, UnrealizedSalesAccount: "222105",
            Repartition: [new(TaxUse.Sale, 100, "222101", ["S13C"], Unrealized: true), new(TaxUse.Purchase, 100, "222102", ["P13"])],
            Clause: L.T("Output tax is realized on receipt")));
        GlOps.PutTax(m, new("OUT0", L.T("Cross-border taxable services exempt 0%"), 0, Repartition: [new(TaxUse.Sale, 100, "222101")], Clause: L.T("Cross-border taxable services are exempt from VAT")));

        GlOps.PutFiscalPosition(m, new("EXPORT", L.T("Export customer (zero rate)"), L.T("Exported goods/services automatically use the 0% zero rate"),
            [new(SourceCategory: TaxCategory.Vat, DestTax: "EXP0")]));
        GlOps.PutFiscalPosition(m, new("FOREIGN-SVC", L.T("Overseas service vendor (reverse charge)"), L.T("Services from overseas entities automatically use 6% reverse charge"),
            [new(SourceCategory: TaxCategory.Vat, DestTax: "RC6")]));
        GlOps.PutFiscalPosition(m, new("CROSS-BORDER", L.T("Overseas customer (cross-border exempt)"), L.T("Cross-border taxable services are exempt from VAT and are not in the domestic VAT return"),
            [new(SourceCategory: TaxCategory.Vat, DestTax: "OUT0")]));

        GlOps.SetVatSettings(m, new(UseVatDate: true, MaxVatDifference: 0, SettlementAccount: "222103"));
        VatStatement(m);

        // Item categories (classification only) and item templates
        GlOps.AddCategory(m, new(L.T("Raw materials"), null, L.T("Raw materials for production")));
        GlOps.AddCategory(m, new(L.T("Steel"), L.T("Raw materials"), L.T("Steel such as plates and sections")));
        GlOps.AddCategory(m, new(L.T("Precious metals"), L.T("Raw materials"), L.T("Precious metals such as gold and silver")));
        GlOps.AddCategory(m, new(L.T("Finished goods"), null, L.T("Finished goods that can be sold directly")));
        GlOps.PutTemplate(m, new(L.T("Steel"), L.T("Steel"), CostingMethod.Average, L.T("Steel"), L.T("Raw materials"), Taxes: ["VAT13"]));
        GlOps.PutTemplate(m, new(L.T("Precious metals"), L.T("Precious metals"), CostingMethod.Fifo, L.T("Precious metals"), L.T("Raw materials"), Taxes: ["VAT13"]));
        GlOps.PutTemplate(m, new(L.T("Finished goods"), L.T("Finished goods"), CostingMethod.Average, L.T("Finished goods"), L.T("Merchandise"), Taxes: ["VAT13"]));

        // Customers and vendors (domestic contacts need NO FiscalPosition at all!)
        GlOps.AddContact(m, new(L.T("East China Machinery"), GenBusPostingGroup: L.T("Domestic"), CustomerPostingGroup: L.T("Domestic customers"), VatRegistrationNo: "91310115DEMO00001X"));
        GlOps.AddContact(m, new("Pacific Trading", GenBusPostingGroup: L.T("Export"), FiscalPosition: "EXPORT", CustomerPostingGroup: L.T("Overseas customers"), VatRegistrationNo: "SG-DEMO-0002"));
        GlOps.AddContact(m, new(L.T("Shanghai Steel Supply"), GenBusPostingGroup: L.T("Domestic"), VendorPostingGroup: L.T("Domestic vendors"), VatRegistrationNo: "91310112DEMO00003Y"));
        GlOps.AddContact(m, new("Global Soft Ltd", GenBusPostingGroup: L.T("Import"), FiscalPosition: "FOREIGN-SVC", VendorPostingGroup: L.T("Overseas vendor"), VatRegistrationNo: "GB-DEMO-0004"));
        GlOps.SetDefaultDims(gl, new("contact", L.T("East China Machinery"), L.T("Sales department"), L.T("Project A")));
        GlOps.SetDefaultDims(gl, new("contact", "Pacific Trading", L.T("Sales department"), L.T("Project B")));
        GlOps.SetDefaultDims(gl, new("contact", L.T("Shanghai Steel Supply"), L.T("Purchasing department"), null));

        // Items, created from templates
        GlOps.AddItem(m, new(L.T("Hot-rolled steel plate"), L.T("Ton"), Template: L.T("Steel")));
        GlOps.AddItem(m, new(L.T("Silver ingot"), L.T("Gram"), Template: L.T("Precious metals")));
        GlOps.AddItem(m, new(L.T("Precision bearing"), L.T("Piece"), Template: L.T("Finished goods")));
        GlOps.SetItem(m, GlOps.FindItem(m, L.T("Hot-rolled steel plate")), new(L.T("Hot-rolled steel plate"), PriceProfitCalc: PriceProfitCalc.PriceFromProfit, ProfitPercent: 15, IndirectCostPercent: 2));
        GlOps.SetItem(m, GlOps.FindItem(m, L.T("Silver ingot")), new(L.T("Silver ingot"), UnitPrice: 7.2m, ProfitPercent: 20, PriceProfitCalc: PriceProfitCalc.None, TrackingCode: TrackingCode.LotExpiry));
        GlOps.AddItem(m, new(L.T("Precision instruments"), L.T("Unit (machine)"), Template: L.T("Finished goods"), CostingMethod: CostingMethod.Specific, TrackingCode: TrackingCode.Serial, UnitPrice: 18000, PriceProfitCalc: PriceProfitCalc.None));
        GlOps.SetItem(m, GlOps.FindItem(m, L.T("Precision bearing")), new(L.T("Precision bearing"), UnitPrice: 150, PriceProfitCalc: PriceProfitCalc.ProfitFromPrice, StandardCost: 80));

        // Services and non-inventory items: assign their default Taxes directly!
        GlOps.PutGeneralSetup(m, new(L.T("Domestic"), L.T("Service"), "600104", null, "6601", null));
        GlOps.PutGeneralSetup(m, new(L.T("Export"), L.T("Service"), "600104", null, "6601", null));
        GlOps.PutGeneralSetup(m, new(L.T("Domestic"), L.T("Auxiliary materials"), "600101", null, "6601", null));
        GlOps.AddItem(m, new(L.T("Installation service"), L.T("Trip"), Type: ItemType.Service, GenProdPostingGroup: L.T("Service"), Taxes: ["VAT6"], UnitPrice: 2000, PriceProfitCalc: PriceProfitCalc.None));
        GlOps.AddItem(m, new(L.T("Packaging materials"), L.T("Box"), Type: ItemType.NonInventory, GenProdPostingGroup: L.T("Auxiliary materials"), Taxes: ["VAT13"]));
        GlOps.PutGeneralSetup(m, new(L.T("Import"), L.T("Service"), "600104", null, "6602", null));
        GlOps.PutGeneralSetup(m, new(L.T("Domestic"), L.T("Welfare"), "600101", null, "6602", null));
        GlOps.AddItem(m, new(L.T("Overseas software service"), L.T("Year"), Type: ItemType.Service, GenProdPostingGroup: L.T("Service"), Taxes: ["VAT6"]));
        GlOps.AddItem(m, new(L.T("Staff welfare goods"), L.T("Box"), Type: ItemType.NonInventory, GenProdPostingGroup: L.T("Welfare"), Taxes: ["VAT13ND"]));
        GlOps.SetDefaultDims(gl, new("item", L.T("Hot-rolled steel plate"), null, L.T("Project A")));
        GlOps.SetDefaultDims(gl, new("account", "6602", L.T("Administration department"), null));

        FinanceSetup(gl);
        InventoryCostDemo.Setup(gl);
    }

    // ---------- receivables, payables, bank, currencies ----------
    /// Starter data for receivables / payables / bank / currencies: accounts, posting group accounts, payment / reminder / finance
    /// charge terms, payment tolerance, the USD currency and a USD bank account, the customers' and vendors' finance fields.
    static void FinanceSetup(GlBook gl)
    {
        var m = gl.M;
        foreach (var (code, name) in new[]
        {
            ("100202", L.T("Bank deposits - BOC USD account")), ("6051", L.T("Other operating income - reminder fees")), ("660301", L.T("Finance costs - interest income and expense")),
            ("660302", L.T("Finance costs - exchange gains and losses (realized)")), ("660303", L.T("Finance costs - exchange gains and losses (unrealized)")), ("660304", L.T("Finance costs - cash discounts")),
            ("660305", L.T("Finance costs - bank charges")), ("660306", L.T("Finance costs - payment tolerance")),
            ("112201", L.T("Accounts receivable - exchange rate revaluation")), ("220201", L.T("Accounts payable - exchange rate revaluation")),
        })
            GlOps.AddGlAccount(gl, new(code, name));
        // Month-end FX valuation of open items goes next to receivables / payables (they take subledger lines only).
        GlOps.SetAccountSettings(gl, "1122", new(FxValuationAccount: "112201"));
        GlOps.SetAccountSettings(gl, "2202", new(FxValuationAccount: "220201"));
        foreach (var g in new[] { L.T("Domestic customers"), L.T("Overseas customers") })
            FinanceOps.PutGroup(m, true, new(g, "1122", "660304", "660304", "660306", "660306", "660301", "6051"));
        foreach (var g in new[] { L.T("Domestic vendors"), L.T("Overseas vendor") })
            FinanceOps.PutGroup(m, false, new(g, "2202", "660304", "660304", "660306", "660306"));
        FinanceOps.PutPaymentTerms(m, "COD", new(L.T("Cash on delivery"), "0D"));
        FinanceOps.PutPaymentTerms(m, L.T("30 days"), new(L.T("Payment within 30 days"), "30D"));
        FinanceOps.PutPaymentTerms(m, L.T("60 days"), new(L.T("Payment within 60 days"), "60D"));
        FinanceOps.PutPaymentTerms(m, L.T("2% 10 days net 30"), new(L.T("2% discount for payment within 10 days, due in full within 30 days"), "30D", "10D", 2));
        FinanceOps.PutReminderTerms(m, L.T("Standard"), new(L.T("Standard reminder: three levels"), 3,
            [new("5D", "7D", 50), new("7D", "7D", 100), new("7D", "7D", 200)]));
        FinanceOps.PutFinChargeTerms(m, L.T("1.5% per month"), new(L.T("Overdue interest of 1.5% per 30 days"), 1.5m, 30, "5D", 0, 10, "15D"));
        FinanceOps.SetTolerance(m, new(0.5m, 10));
        FinanceOps.PutCurrency(m, "USD", new(L.T("US dollar"), 2, "660303", "660302", "660303", "660302"));
        FinanceOps.PutBankGroup(m, new(L.T("USD account"), "100202"));
        FinanceOps.PutBank(gl, L.T("BOC USD account"), new(L.T("Bank of China USD account"), "4567-8901-USD", "USD", L.T("USD account")));
        FinanceOps.PutBank(gl, L.T("ICBC"), new(L.T("ICBC main account"), "1001-2026-0001"));
        FinanceOps.SetFinance(m, m.Contacts.ScanAll().First(c => c.Name == L.T("East China Machinery")), new(PaymentTermsCode: L.T("2% 10 days net 30"), ReminderTermsCode: L.T("Standard"), FinChargeTermsCode: L.T("1.5% per month"), CreditLimit: 200000));
        FinanceOps.SetFinance(m, m.Contacts.ScanAll().First(c => c.Name == "Pacific Trading"), new(PaymentTermsCode: L.T("60 days"), ApplicationMethod: "apply-to-oldest"));
        FinanceOps.SetFinance(m, m.Contacts.ScanAll().First(c => c.Name == L.T("Shanghai Steel Supply")), new(PaymentTermsCode: L.T("60 days")));
        FinanceOps.SetFinance(m, m.Contacts.ScanAll().First(c => c.Name == "Global Soft Ltd"), new(PaymentTermsCode: "COD"));
        // A USD customer (cross-border services: exempt 0%, not on the CN statement) and a USD vendor (freight).
        GlOps.AddContact(m, new("Lakeside Engineering Inc.", GenBusPostingGroup: L.T("Export"), FiscalPosition: "CROSS-BORDER", CustomerPostingGroup: L.T("Overseas customers"),
            VatRegistrationNo: "US-DEMO-0005", Country: "US", CurrencyCode: "USD", PaymentTermsCode: L.T("30 days")));
        GlOps.AddContact(m, new("Global Freight Inc.", GenBusPostingGroup: L.T("Import"), FiscalPosition: "FOREIGN-SVC", VendorPostingGroup: L.T("Overseas vendor"),
            VatRegistrationNo: "US-DEMO-0006", Country: "US", CurrencyCode: "USD", PaymentTermsCode: L.T("30 days")));
        GlOps.AddContact(m, new(L.T("Hangzhou Design Institute"), GenBusPostingGroup: L.T("Domestic"), CustomerPostingGroup: L.T("Domestic customers"),
            VatRegistrationNo: "91330100DEMO00007Z", Country: "CN", PaymentTermsCode: L.T("30 days")));
    }

    static List<int> OpenNos(GlBook gl, CvSide side, string name, DateTime upTo) =>
        gl.CvEntries.OfSide(side).Where(e => e.Open && e.Date <= upTo && gl.M.ContactById(e.ContactId)!.Name == name).Select(e => e.No).ToList();

    static CvEntry Entry(GlBook gl, CvSide side, string docNo) => gl.CvEntries.OfSide(side).First(e => e.DocNo == docNo);

    /// Year end: each customer pays, and each vendor is paid, what is open (direct receipt / payment voucher applied to all open entries).
    static void SettleYear(GlBook gl, int y)
    {
        var date = D(y, 12, 20);
        foreach (var (side, type) in new[] { (CvSide.Customer, "customer"), (CvSide.Vendor, "vendor") })
            foreach (var g in gl.CvEntries.OfSide(side).Where(e => e.Open && e.Date <= date).GroupBy(e => e.ContactId).ToList())
            {
                var net = g.Sum(e => e.Remaining);
                var payAmt = side == CvSide.Customer ? net : -net;
                if (payAmt <= 0) continue;
                var name = gl.M.ContactById(g.Key)!.Name;
                gl.PostDirectPayment(new(type, name, date, payAmt, L.T("ICBC"), L.T("Year-end closing of {0} {1}", y, name),
                    AppliesToEntries: g.Select(e => e.No).ToList()));
            }
    }

    /// 2026: receivables, payables, bank and currency stories (before the VAT months are closed; none of it touches the CN VAT returns'
    /// boxes: payments carry no VAT, the USD customer's VAT bus. group is not on the statement, the USD vendor's bills come by journal).
    static void Finance2026(GlBook gl)
    {
        var m = gl.M;
        DateTime d(int mo, int dd) => D(2026, mo, dd);
        string Si(int mo, int dd, string who) => gl.Docs.Posted().First(x => x.Kind == GlKind.SalesInvoice && x.Date == d(mo, dd) && m.ContactById(x.ContactId)!.Name == who).No;
        string Pi(int mo, int dd, string who) => gl.Docs.Posted().First(x => x.Kind == GlKind.PurchaseInvoice && x.Date == d(mo, dd) && m.ContactById(x.ContactId)!.Name == who).No;

        // 1. USD rates (the rate on each date; the adjustment rate is the same).
        gl.M.Clock = d(8, 1).AddHours(9);
        FinanceOps.PutRates(m, "USD", [new(d(8, 1), 7.10m), new(d(9, 1), 7.15m), new(d(9, 30), 7.20m), new(d(10, 31), 7.05m), new(d(11, 1), 7.08m), new(d(11, 15), 7.12m)]);

        // 2. East China Machinery: receipts applied to several invoices, a partial payment, a wrong application unapplied and applied again.
        var aug = Si(8, 25, L.T("East China Machinery")); var sep = Si(9, 25, L.T("East China Machinery")); var oct = Si(10, 25, L.T("East China Machinery"));
        // The June receipt paid December 2025 and January to April, and 6,260 of May; the rest of May, June and July paid on 08-10.
        gl.PostDirectPayment(new("customer", L.T("East China Machinery"), d(8, 10), 6460, L.T("ICBC"), L.T("Received from East China Machinery: service fee May-Jul"),
            AppliesToEntries: OpenNos(gl, CvSide.Customer, L.T("East China Machinery"), d(7, 31))));
        Receipt(gl, d(9, 15), L.T("East China Machinery"), 3000, L.T("Received from East China Machinery: service fee Aug (partial)"), aug);
        // 10-16: 2,120 meant for September was applied to August by mistake; unapplied the next day and applied to September.
        var wrong = Receipt(gl, d(10, 16), L.T("East China Machinery"), 2120, L.T("Received from East China Machinery: service fee Sep"), aug);
        var wrongEntry = gl.CvEntries.OfSide(CvSide.Customer).First(e => e.DocNo == wrong && e.DocType == CvDocType.Payment);
        gl.Unapply(CvSide.Customer, wrongEntry.No, new(d(10, 17)));
        gl.PostApplication(new("customer", wrongEntry.No, [new(Entry(gl, CvSide.Customer, sep).No)], d(10, 17)));

        // 3. Reminders (level 1 and 2, issued with fees) and a finance charge memo (interest) for the August invoice.
        gl.M.Clock = d(10, 5).AddHours(10);
        foreach (var r in gl.CreateReminders(new(d(10, 5), L.T("East China Machinery")))) gl.Issue(r.No, null);
        gl.M.Clock = d(10, 20).AddHours(10);
        foreach (var r in gl.CreateReminders(new(d(10, 20), L.T("East China Machinery")))) gl.Issue(r.No, null);
        gl.M.Clock = d(10, 31).AddHours(10);
        foreach (var r in gl.CreateFinChargeMemos(new(d(10, 31), L.T("East China Machinery")))) gl.Issue(r.No, null);

        // 4. Payment discount taken: the October invoice (2% within 10 days) paid on 11-02.
        Receipt(gl, d(11, 2), L.T("East China Machinery"), gl.DueOn(Entry(gl, CvSide.Customer, oct), d(11, 2)), L.T("Received from East China Machinery: service fee Oct (less 2% cash discount)"), oct);

        // 5. Payment tolerance: Pacific Trading pays the 11-05 export invoice 5 short (bank charge); 5 ≤ 0.5%, max 10 → written off.
        Receipt(gl, d(11, 19), "Pacific Trading", 7195, L.T("Received from Pacific Trading: silver payment (their bank deducted 5)"), Si(11, 5, "Pacific Trading"));

        // 6. Unrealized VAT (realized on receipt): Hangzhou Design Institute pays half; half of the output VAT is realized on 11-19.
        var hz = GlOps.Post(gl, new("sale", d(11, 6), L.T("Hangzhou Design Institute"), L.T("Main warehouse"), null, [new(L.T("Installation service"), 3, 2000, "VAT13C", null, 0, 0, null)]));
        Receipt(gl, d(11, 19), L.T("Hangzhou Design Institute"), 3390, L.T("Received from Hangzhou Design Institute: design fee (half)"), hz.No);

        // 7. Vendor: the June payment's remainder (a prepayment) applied to November invoices; due invoices settled in October.
        var junePay = gl.CvEntries.OfSide(CvSide.Vendor).First(e => e.Date == d(6, 30) && e.DocType == CvDocType.Payment);
        var novInv = gl.CvEntries.OfSide(CvSide.Vendor).Where(e => e.Open && e.DocType == CvDocType.Invoice && e.Date >= d(11, 1) && e.Date <= d(11, 2)
            && m.ContactById(e.ContactId)!.Name == L.T("Shanghai Steel Supply")).Select(e => new ApplyEntryReq(e.No)).ToList();
        gl.PostApplication(new("vendor", junePay.No, novInv, d(11, 10)));
        foreach (var e in gl.CvEntries.OfSide(CvSide.Vendor).Where(e => e.Open && e.Remaining < 0 && e.Date <= d(10, 15) && e.DueDate <= d(10, 31)
                     && m.ContactById(e.ContactId)!.Name == L.T("Shanghai Steel Supply")).OrderBy(e => e.DueDate).ThenBy(e => e.No).ToList())
            gl.PostDirectPayment(new("vendor", L.T("Shanghai Steel Supply"), d(10, 15), gl.DueOn(e, d(10, 15)), L.T("ICBC"), L.T("Paid {0}", e.DocNo), AppliesToEntries: [e.No]));

        // 8. USD: Lakeside invoices, Global Freight direct expense bill, receipts / payments through the USD bank, month-end adjustments.
        var l1 = GlOps.Post(gl, new("sale", d(8, 5), "Lakeside Engineering Inc.", L.T("Main warehouse"), null, [new(L.T("Installation service"), 5, 2000, null, null, 0, 0, null)], ExternalDocNo: "PO-LK-0815"));
        var gfDoc = gl.PostDirectBill(new("vendor", "Global Freight Inc.", d(8, 20), "6601", 5000, L.T("Ocean freight for Aug (USD 5,000)"), ExternalDocNo: "GF-8817"));
        Receipt(gl, d(9, 5), "Lakeside Engineering Inc.", 4000, L.T("Received from Lakeside: service fee USD 4,000"), l1.No, L.T("BOC USD account"));
        gl.PostDirectPayment(new("vendor", "Global Freight Inc.", d(9, 20), 2000, L.T("BOC USD account"), L.T("Paid Global Freight: freight USD 2,000"), AppliesToDocNo: gfDoc.No));
        GlOps.Post(gl, new("sale", d(10, 10), "Lakeside Engineering Inc.", L.T("Main warehouse"), null, [new(L.T("Installation service"), 3, 1000, null, null, 0, 0, null)], ExternalDocNo: "PO-LK-1002"));
        gl.M.Clock = d(9, 30).AddHours(18);
        gl.AdjustExchRates(new(d(9, 30)));
        gl.M.Clock = d(10, 31).AddHours(18);
        gl.AdjustExchRates(new(d(10, 31)));

        // 9. Open payments: a vendor payment with no applies-to stays open as a prepayment; a payment larger than the invoice it is
        //    applied to closes the invoice and keeps the rest open. The same on the customer side.
        gl.PostDirectPayment(new("vendor", L.T("Shanghai Steel Supply"), d(11, 12), 10000, L.T("ICBC"), L.T("Prepayment to Shanghai Steel Supply (no invoice specified)")));
        gl.PostDirectPayment(new("vendor", L.T("Shanghai Steel Supply"), d(11, 16), 15000, L.T("ICBC"), L.T("Paid Shanghai Steel Supply 11-03 silver ingot invoice (overpaid)"), AppliesToDocNo: Pi(11, 3, L.T("Shanghai Steel Supply"))));
        gl.PostDirectPayment(new("customer", L.T("East China Machinery"), d(11, 17), 5000, L.T("ICBC"), L.T("Received from East China Machinery: prepayment (no invoice specified)")));
        Receipt(gl, d(11, 21), L.T("East China Machinery"), 9000, L.T("Received from East China Machinery: 11-14 invoice (overpaid)"), Si(11, 14, L.T("East China Machinery")));

        gl.Notes.Add(L.T("Receivables (East China Machinery, payment terms 2% 10 days net 30): the 06-30 receipt is applied to the invoices from 2025-12 to May; one receipt on 08-10 settles the three May-Jul invoices; a partial payment of 3,000 on 09-15 (the August invoice has 3,360 left); the 2,120 received on 10-16 was wrongly applied to the August invoice, the application was unapplied on 10-17 (both lines are marked \"reversed\" in the details) and then applied to the September invoice; two reminder levels on 10-05 / 10-20 (additional fees 50 and 100); a finance charge memo on 10-31 (interest 62.16); on 11-02 the October invoice is paid within the discount period, taking a 2% discount of 84.80. See Receivables > Customers > East China Machinery and click an entry number for details."));
        gl.Notes.Add(L.T("Payment tolerance: Pacific Trading paid 7,195 on 11-19 (invoice 7,200, their bank deducted 5); 5 is within the tolerance (0.5%, at most 10), so the difference is posted to 660306 and the invoice is settled. Unrealized VAT: the Hangzhou Design Institute invoice of 11-06 uses \"13% on receipt\"; half was received on 11-19 and half of the output tax, 390, is realized (the VAT entry has a realization entry of type \"payment/receipt\"); boxes 1 and 4 of the November return include this realized base of 3,000 and tax of 390 (report lines 15 and 45); the unrealized half is not in the return."));
        gl.Notes.Add(L.T("Payables: the 50,000 payment document of 06-30 for Shanghai Steel Supply is first applied to the invoices unpaid at the time, and the remaining prepayment is applied on 11-10 to the two November invoices with \"post and apply\"; the direct payment of 10-15 settles the invoices due in July and August."));
        gl.Notes.Add(L.T("Unapplied / overpaid payments (the remaining amount on the payment entry is not 0; it stays in open entries and reduces the balance and aging): Shanghai Steel Supply was paid 10,000 on 11-12 with no application target, so the whole amount stays open; 15,000 paid on 11-16 is applied to PI-026 (13,108), the invoice is settled, and the overpaid 1,892 stays on the payment entry. East China Machinery paid 5,000 on 11-17 with no application target; 9,000 received on 11-21 is applied to SI-024 (8,475) within the discount period with a 2% discount of 169.50 taken, and the extra 694.50 stays on the receipt entry. See \"Open entries\" under Payables > Vendors > Shanghai Steel Supply and Receivables > Customers > East China Machinery."));
        gl.Notes.Add(L.T("Foreign currency (USD, rates 08-01 7.10, 09-01 7.15, 09-30 7.20, 10-31 7.05, 11-15 7.12): Lakeside Engineering invoice of 08-05 USD 10,000 (71,000); on 09-05 receive 4,000 (realized gain 200); on 09-30 adjust the remaining 6,000 (unrealized gain 600), adjust again on 10-31 (unrealized loss 900); on 11-15 receive 6,000 (reverse unrealized 300, realized gain 120). Global Freight (expense bill 08-20 USD 5,000) goes through the same steps in the opposite direction. The BOC USD account is also adjusted monthly. The 11-30 adjustment is not posted: preview it under General ledger > Currency revaluation."));
        gl.M.Clock = null;
    }

    /// Direct customer receipt voucher applied to one document; returns its document no.
    static string Receipt(GlBook gl, DateTime date, string customer, decimal amount, string desc, string appliesTo, string? bank = null) =>
        gl.PostDirectPayment(new("customer", customer, date, amount, bank ?? L.T("ICBC"), desc, AppliesToDocNo: appliesTo)).No;

    /// Bank statements: ICBC to September and October (imported, matched, posted), November imported with a bank fee and interest the
    /// books don't have yet (left open); the USD account's September statement, and November through the payment reconciliation journal.
    static void BankStatements(GlBook gl)
    {
        string Lines(string bank, DateTime from, DateTime to, params StmtLineReq[] extra) => System.Text.Json.JsonSerializer.Serialize(
            gl.BankEntries.OfAccount(gl.Bank(bank).Id).Where(e => e.Open && !e.Reversed && e.Amount != 0 && e.Date >= from && e.Date <= to)
                .Select(e => new StmtLineReq(e.Date, e.Description, e.Amount, e.DocNo)).Concat(extra).OrderBy(x => x.Date).ToList(),
            new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
        void Statement(string bank, string no, DateTime from, DateTime to, bool post, params StmtLineReq[] extra)
        {
            var json = Lines(bank, from, to, extra);
            var total = System.Text.Json.JsonSerializer.Deserialize<List<StmtLineReq>>(json, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web))!.Sum(x => x.Amount);
            gl.NewRec(new(bank, no, to, gl.Bank(bank).BalanceLastStatement + total));
            gl.ImportStatement(bank, no, json);
            gl.MatchBankRec(bank, no, new(1));
            if (post) gl.PostRec(bank, no);
        }
        Statement(L.T("ICBC"), "2026-09", D(2024, 1, 1), D(2026, 9, 30), true);
        Statement(L.T("ICBC"), "2026-10", D(2026, 10, 1), D(2026, 10, 31), true);
        Statement(L.T("BOC USD account"), "2026-09", D(2026, 9, 1), D(2026, 9, 30), true);

        // USD, November: the bank file in CSV; the payment reconciliation journal matches Lakeside and Global Freight by name / doc. no.
        gl.NewRec(new(L.T("BOC USD account"), "2026-11", D(2026, 11, 30), gl.Bank(L.T("BOC USD account")).BalanceLastStatement + 6000 - 3000 - 15, "payment"));
        var si = gl.Docs.Posted().Where(x => x.Kind == GlKind.SalesInvoice && x.ContactId == gl.M.Contacts.ScanAll().First(c => c.Name == "Lakeside Engineering Inc.").Id).OrderBy(x => x.Date).First().No;
        gl.ImportStatement(L.T("BOC USD account"), "2026-11", $"""
            date,description,amount,reference,name
            2026-11-15,LAKESIDE ENGINEERING INC PAYMENT {si} BALANCE,6000.00,TT2611150012,Lakeside Engineering Inc.
            2026-11-16,OUTWARD TT GLOBAL FREIGHT INC GF-8817,-3000.00,TT2611160044,Global Freight Inc.
            2026-11-17,OUTWARD TT CHARGES,-15.00,CHG2611170001,
            """);
        gl.MatchPaymentRec(L.T("BOC USD account"), "2026-11");
        gl.MatchLine(L.T("BOC USD account"), "2026-11", 30000, new(AccountType: "gl", AccountNo: "660305"));
        gl.PostRec(L.T("BOC USD account"), "2026-11");

        gl.Notes.Add(L.T("Bank reconciliation: the ICBC statements up to and including 2026-09 and for 2026-10 are imported, auto-matched and posted; the 2026-11 import has two extra lines (account management fee -25, interest 8.60) that are not in the books yet, so they are left unposted. For the BOC USD account in November, payment reconciliation is used: lines are auto-matched by name / document number to the Lakeside and Global Freight entries, the bank charge is manually assigned to 660305, and posting creates the payment and applies it. See Banking > Bank reconciliation."));
        // ICBC, November: imported and matched, not posted: the fee and the interest are still to be booked.
        Statement(L.T("ICBC"), "2026-11", D(2026, 11, 1), D(2026, 11, 20), false,
            new StmtLineReq(D(2026, 11, 20), L.T("Account management fee"), -25, "FEE202611"), new StmtLineReq(D(2026, 11, 20), L.T("Interest credited"), 8.6m, "INT202611"));
    }

    /// Pure tag-based VAT statement: every line pulls directly from TaxRep report tags.
    static void VatStatement(BcMaster m)
    {
        VatStmtLineReq Tag(string row, string desc, string type, string tags, string amount, bool opp, string box) =>
            new(row, desc, "tag", PostingType: type, Tags: tags, AmountType: amount, CalcOppositeSign: opp, BoxNo: box);
        VatStmtLineReq Row(string row, string desc, string totaling, string box = "", bool opp = false, bool print = true) =>
            new(row, desc, "row", RowTotaling: totaling, CalcOppositeSign: opp, Print: print, BoxNo: box);
        VatStmtLineReq Text(string desc) => new(null, desc, "description");
        GlOps.PutVatStatement(m, "VAT", "DEFAULT", new(L.T("Standard VAT report (monthly)"),
        [
            Text(L.T("I. Output tax")),
            Tag("10", L.T("Sales - domestic 13% (realized on invoicing)"), "sale", "S13", "base", true, ""),
            Tag("15", L.T("Sales - domestic 13% (realized on receipt)"), "sale", "S13C", "base", true, ""),
            Row("18", L.T("Sales - domestic 13%"), "10|15", "1"),
            Tag("20", L.T("Sales - domestic 6%"), "sale", "S6", "base", true, "2"),
            Tag("30", L.T("Export sales (zero rate)"), "sale", "S0", "base", true, "3"),
            Tag("40", L.T("Output tax 13% (realized on invoicing)"), "sale", "S13", "amount", true, ""),
            Tag("45", L.T("Output tax 13% (realized on receipt)"), "sale", "S13C", "amount", true, ""),
            Row("48", L.T("Output tax 13%"), "40|45", "4"),
            Tag("50", L.T("Output tax 6%"), "sale", "S6", "amount", true, "5"),
            Tag("60", L.T("Reverse-charge tax payable (overseas services)"), "sale", "RC", "amount", true, "6"),
            Row("70", L.T("Total tax payable"), "48|50|60", "7"),
            Text(L.T("II. Input tax")),
            Tag("80", L.T("Purchases (tax base)"), "purchase", "P13|P6|RCIN|IMP|ND", "base", false, "8"),
            Tag("90", L.T("Input tax 13%"), "purchase", "P13", "amount", false, "9"),
            Tag("100", L.T("Input tax 6%"), "purchase", "P6", "amount", false, "10"),
            Tag("110", L.T("Reverse-charge deductible input tax"), "purchase", "RCIN", "amount", false, "11"),
            Tag("120", L.T("Customs import VAT"), "purchase", "IMP", "amount", false, "12"),
            Row("130", L.T("Total deductible input tax"), "90..120", "13"),
            Tag("140", L.T("Non-deductible input tax (included in cost)"), "purchase", "ND", "non-deductible", false, "14"),
            Text(L.T("III. Net tax payable")),
            Row("150", L.T("Deductible input tax (negative, to be added on the next line)"), "130", opp: true, print: false),
            Row("160", L.T("Net tax payable (payable - deductible)"), "70|150", "15"),
            new("170", L.T("Check: G/L tax payable accounts (222101..222104) net"), "account", AccountTotaling: "222101..222104", CalcOppositeSign: true),
        ]));
    }

    /// A small, ordinary year: about 25 documents. Prices move a little each year.
    static void Year(GlBook gl, int y, decimal up)
    {
        for (var m = 1; m <= 12; m++) PostMonthlyRent(gl, D(y, m, 1));
        GlOps.Post(gl, new("purchase", D(y, 1, 10), L.T("Shanghai Steel Supply"), L.T("Main warehouse"), null, [Ln(L.T("Hot-rolled steel plate"), 20, 4000 + up)], ExternalDocNo: $"SG-{y % 100}0110"));
        GlOps.Post(gl, new("purchase", D(y, 1, 12), L.T("Shanghai Steel Supply"), L.T("Main warehouse"), null, [Ln(L.T("Precision bearing"), 200, 78)], ExternalDocNo: $"SG-{y % 100}0112"));
        GlOps.Post(gl, new("purchase", D(y, 1, 15), L.T("Shanghai Steel Supply"), L.T("Main warehouse"), null, [T(L.T("Silver ingot"), 3000, 5.5m + up / 1000, $"AG{y}01", D(y + 3, 1, 15))], ExternalDocNo: $"SG-{y % 100}0115"));
        GlOps.Post(gl, new("sale", D(y, 3, 20), L.T("East China Machinery"), L.T("Main warehouse"), null, [Ln(L.T("Hot-rolled steel plate"), 8, 5600 + up)]));
        GlOps.Post(gl, new("sale", D(y, 4, 15), L.T("East China Machinery"), L.T("Main warehouse"), null, [Ln(L.T("Precision bearing"), 60, 140)]));
        GlOps.Post(gl, new("sale", D(y, 5, 10), "Pacific Trading", L.T("Main warehouse"), null, [Ln(L.T("Silver ingot"), 1000, 7m)]));
        GlOps.Post(gl, new("adjustment", D(y, 6, 30), null, L.T("Main warehouse"), null, [Ln(L.T("Precision bearing"), -2)]));
        GlOps.Post(gl, new("purchase", D(y, 7, 5), L.T("Shanghai Steel Supply"), L.T("Main warehouse"), null, [Ln(L.T("Hot-rolled steel plate"), 10, 4100 + up)], ExternalDocNo: $"SG-{y % 100}0705"));
        GlOps.Post(gl, new("sale", D(y, 8, 20), "Pacific Trading", L.T("Main warehouse"), null, [Ln(L.T("Hot-rolled steel plate"), 10, 5800 + up)]));
        GlOps.Post(gl, new("transfer", D(y, 9, 10), null, L.T("Main warehouse"), L.T("Consignment warehouse"), [Ln(L.T("Precision bearing"), 20)]));
        GlOps.Post(gl, new("sale", D(y, 10, 15), L.T("East China Machinery"), L.T("Consignment warehouse"), null, [Ln(L.T("Precision bearing"), 15, 145)]));
        GlOps.Post(gl, new("manual", D(y, 11, 10), null, null, null,
        [
            J("6602", 3600, 0, L.T("Electricity"), [new("6602", 50, L.T("Sales department"), null), new("6602", 30, L.T("Purchasing department"), null), new("6602", 20, L.T("Administration department"), null)]),
            B(0, 3600, L.T("Electricity"))
        ]));
        var dup = GlOps.Post(gl, new("manual", D(y, 11, 20), null, null, null, [J("6602", 450, 0, L.T("Duplicate courier fee")), B(0, 450, L.T("Duplicate courier fee"))]));
        gl.ReverseTransaction(gl.Entries.OfDoc(dup.Id).First().No, reason: "CORRECT");

        // Direct mid-year receipts, payments, bank fee voucher, and year-end wage accrual voucher
        var mid = D(y, 6, 30);
        gl.PostDirectPayment(new("customer", L.T("East China Machinery"), mid, 40000, L.T("ICBC"), L.T("Received from East China Machinery: payment")));
        gl.PostDirectPayment(new("vendor", L.T("Shanghai Steel Supply"), mid, 60000, L.T("ICBC"), L.T("Paid Shanghai Steel Supply: payment")));
        GlOps.Post(gl, new("manual", mid, null, null, null,
        [
            new(null, 0, 0, null, "6602", 200, 0, L.T("Bank charges"), Dept: L.T("Administration department")),
            new(null, 0, 0, null, null, 0, 200, L.T("Bank charges"), Bank: L.T("ICBC"))
        ]));
        var end = D(y, 12, 28);
        GlOps.Post(gl, new("manual", end, null, null, null,
        [
            new(null, 0, 0, null, "6601", 7000, 0, L.T("Year-end sales staff salary accrual"), Dept: L.T("Sales department")),
            new(null, 0, 0, null, "6602", 5000, 0, L.T("Year-end management staff salary accrual"), Dept: L.T("Administration department")),
            new(null, 0, 0, null, "2211", 0, 12000, L.T("Year-end salary accrual"))
        ], ReasonCode: "ACCRUAL"));
        SettleYear(gl, y);
    }

    /// 2026 so far: the November story (backdated bill, wrong invoice, transfers, silver sold before bought, reversals, budget).
    static void Year2026(GlBook gl)
    {
        // January to October: a monthly installation service and packaging purchase (so every VAT return has something)
        for (var m = 1; m <= 10; m++)
        {
            GlOps.Post(gl, new("purchase", D(2026, m, 6), L.T("Shanghai Steel Supply"), L.T("Main warehouse"), null, [Ln(L.T("Packaging materials"), 20 + m * 5, 5)], ExternalDocNo: $"SG-26{m:00}06"));
            GlOps.Post(gl, new("sale", D(2026, m, 25), L.T("East China Machinery"), L.T("Main warehouse"), null, [Ln(L.T("Installation service"), 1 + m % 3)]));
        }
        // November VAT cases: reverse charge, non-deductible, direct VAT expense voucher, import VAT (full VAT)
        GlOps.Post(gl, new("purchase", D(2026, 11, 7), "Global Soft Ltd", L.T("Main warehouse"), null, [Ln(L.T("Overseas software service"), 1, 30000)], ExternalDocNo: "GS-2026-1107"));
        GlOps.Post(gl, new("purchase", D(2026, 11, 9), L.T("Shanghai Steel Supply"), L.T("Main warehouse"), null, [Ln(L.T("Staff welfare goods"), 50, 200)], ExternalDocNo: "SG-261109"));
        GlOps.Post(gl, new("manual", D(2026, 11, 15), null, null, null,
        [
            new(null, 0, 0, "VAT6", "6602", 1060, 0, L.T("Equipment maintenance service fee (includes 6% VAT)"), Dept: L.T("Administration department"), GenPostingType: "purchase"),
            new(null, 0, 0, null, null, 0, 1060, L.T("Equipment maintenance service fee (includes 6% VAT)"), Bank: L.T("ICBC"))
        ]));
        GlOps.Post(gl, new("manual", D(2026, 11, 16), null, null, null,
        [
            new(null, 0, 0, "IMPVAT", "222102", 13000, 0, L.T("Customs import VAT payment certificate"), GenPostingType: "purchase"),
            new(null, 0, 0, null, null, 0, 13000, L.T("Customs import VAT payment certificate"), Bank: L.T("ICBC"))
        ]));
        GlOps.Post(gl, new("purchase", D(2026, 11, 2), L.T("Shanghai Steel Supply"), L.T("Main warehouse"), null, [Ln(L.T("Hot-rolled steel plate"), 10, 4200)], ExternalDocNo: "SG-261102"));
        GlOps.Post(gl, new("purchase", D(2026, 11, 1), L.T("Shanghai Steel Supply"), L.T("Main warehouse"), null, [Ln(L.T("Precision bearing"), 100, 80)], ExternalDocNo: "SG-261101"));
        GlOps.Post(gl, new("sale", D(2026, 11, 20), L.T("East China Machinery"), L.T("Main warehouse"), null, [Ln(L.T("Hot-rolled steel plate"), 5, 5000)]));
        GlOps.Post(gl, new("purchase", D(2026, 11, 8), L.T("Shanghai Steel Supply"), L.T("Main warehouse"), null, [Ln(L.T("Hot-rolled steel plate"), 10, 4500)], ExternalDocNo: "SG-261108"));   // entered late, dated early
        gl.AdjustCost();
        GlOps.Post(gl, new("transfer", D(2026, 11, 9), null, L.T("Main warehouse"), L.T("Consignment warehouse"), [Ln(L.T("Precision bearing"), 10)]));
        var wrong = GlOps.Post(gl, new("sale", D(2026, 11, 12), L.T("East China Machinery"), L.T("Main warehouse"), null, [Ln(L.T("Precision bearing"), 50, 160)]));
        GlOps.Reverse(gl, wrong.No, new(D(2026, 11, 14)));
        GlOps.Post(gl, new("sale", D(2026, 11, 14), L.T("East China Machinery"), L.T("Main warehouse"), null, [Ln(L.T("Precision bearing"), 50, 150)]));
        GlOps.Post(gl, new("sale", D(2026, 11, 5), "Pacific Trading", L.T("Main warehouse"), null, [Ln(L.T("Silver ingot"), 1000, 7.2m)]));
        GlOps.Post(gl, new("purchase", D(2026, 11, 3), L.T("Shanghai Steel Supply"), L.T("Main warehouse"), null, [T(L.T("Silver ingot"), 2000, 5.8m, "AG202611", D(2029, 11, 3))], ExternalDocNo: "SG-261103"));   // left for Adjust Cost
        // Three serial numbers bought at different prices; selling SN-002 costs exactly its own 12,500.
        GlOps.Post(gl, new("purchase", D(2026, 11, 4), L.T("Shanghai Steel Supply"), L.T("Main warehouse"), null,
            [T(L.T("Precision instruments"), 1, 12000, serial: "SN-001"), T(L.T("Precision instruments"), 1, 12500, serial: "SN-002"), T(L.T("Precision instruments"), 1, 13000, serial: "SN-003")], ExternalDocNo: "SG-261104"));
        GlOps.Post(gl, new("sale", D(2026, 11, 21), L.T("East China Machinery"), L.T("Main warehouse"), null, [T(L.T("Precision instruments"), 1, 18000, serial: "SN-002")]));
        PostMonthlyRent(gl, D(2026, 11, 1));
        // Non-inventory purchase and a service sale: compare their entries with a stock item's (no inventory, no COGS)
        GlOps.Post(gl, new("purchase", D(2026, 11, 6), L.T("Shanghai Steel Supply"), L.T("Main warehouse"), null, [Ln(L.T("Packaging materials"), 100, 5)], ExternalDocNo: "SG-261106"));
        GlOps.Post(gl, new("sale", D(2026, 11, 18), L.T("East China Machinery"), L.T("Main warehouse"), null, [Ln(L.T("Installation service"), 1), Ln(L.T("Precision bearing"), 2)]));   // prices from the item cards
        GlOps.Post(gl, new("manual", D(2026, 11, 10), null, null, null,
        [
            J("6602", 3000, 0, L.T("Electricity"), [new("6602", 50, L.T("Sales department"), null), new("6602", 30, L.T("Purchasing department"), null), new("6602", 20, L.T("Administration department"), null)]),
            B(0, 3000, L.T("Electricity"))
        ]));
        // Two reversals to compare turnover: opposite side (credit 500) and red ink (debit −800).
        var dup = GlOps.Post(gl, new("manual", D(2026, 11, 12), null, null, null, [J("6602", 500, 0, L.T("Duplicate courier fee")), B(0, 500, L.T("Duplicate courier fee"))]));
        gl.ReverseTransaction(gl.Entries.OfDoc(dup.Id).First().No, correction: false, reason: "CORRECT");
        var batch = GlOps.Post(gl, new("manual", D(2026, 11, 13), null, null, null, [J("6602", 800, 0, L.T("Wrong batch")), J("2241", 0, 800, L.T("Wrong batch"))]));
        gl.ReverseRegister(batch.RegisterNo, correction: true, reason: "CORRECT");
        // 2026 mid-year receipts and payments (direct payment vouchers)
        var mid = D(2026, 6, 30);
        // Both applied to everything open up to the day (the vendor payment leaves a prepayment, applied in November).
        gl.PostDirectPayment(new("customer", L.T("East China Machinery"), mid, 30000, L.T("ICBC"), L.T("Received from East China Machinery: payment"),
            AppliesToEntries: OpenNos(gl, CvSide.Customer, L.T("East China Machinery"), mid)));
        gl.PostDirectPayment(new("vendor", L.T("Shanghai Steel Supply"), mid, 50000, L.T("ICBC"), L.T("Paid Shanghai Steel Supply: payment"),
            AppliesToEntries: OpenNos(gl, CvSide.Vendor, L.T("Shanghai Steel Supply"), mid)));
        Finance2026(gl);
        gl.M.Clock = D(2026, 1, 3).AddHours(9);
        foreach (var (acc, amt) in new[] { ("6602", 5000m), ("6601", 1000m), ("600101", 10000m), ("600103", 30000m), ("640103", 25000m), ("640101", 6000m) })
            for (var m = 1; m <= 12; m++)
                GlOps.SetBudget(gl, new(acc, $"2026-{m:00}", amt));
        // Budget by department for 6602 (so the balance / budget matrix can filter by department)
        for (var m = 1; m <= 12; m++)
        {
            GlOps.SetBudget(gl, new("6602", $"2026-{m:00}", 3000, L.T("Sales department")));
            GlOps.SetBudget(gl, new("6602", $"2026-{m:00}", 2000, L.T("Administration department")));
        }
    }
}
