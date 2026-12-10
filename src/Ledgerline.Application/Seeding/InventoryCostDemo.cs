using Ledgerline.Domain.GeneralLedger;

namespace Ledgerline.Application.Seeding;

/// DEMO: item charges on an imported steel batch, and a receipt invoiced in the next month (goods received, invoice not yet received).
/// VAT is placed so that the tax amounts of the existing returns stay the same: the goods vendor is foreign (0%, the import VAT
/// is customs' business), international freight is zero-rated, customs duty is not VAT, and the steel is exported (0%).
public static class InventoryCostDemo
{
    static DateTime D(int y, int m, int d) => new(y, m, d);
    static LineReq Ln(string item, decimal qty, decimal price) => new(item, qty, price, null, null, 0, 0, null);

    static string Cr => L.T("Imported cold-rolled coil");
    static string Ss => L.T("Imported stainless steel plate");
    static string Pipe => L.T("Galvanized steel pipe");
    const string Mill = "Overseas Steel Mill Ltd.";
    static string Forwarder => L.T("Yuanhang International Freight Forwarding");
    static string Customs => L.T("Shanghai Customs (duty)");

    /// Starter data: interim accounts and expected cost posting, item charges and their posting setup, the steel items' weights,
    /// the vendors of the import story.
    public static void Setup(GlBook gl)
    {
        var m = gl.M;
        GlOps.PutGroup(m, new("gen-prod", L.T("Additional fee"), L.T("Item charge (freight, insurance, duty, handling)")));
        GlOps.PutTax(m, new("IMP0", L.T("Imported goods (invoice excludes domestic tax)"), 0, SalesAccount: "222101", PurchaseAccount: "222102", Clause: L.T("VAT on imported goods is collected by customs")));
        GlOps.PutTax(m, new("ZERO", L.T("International transport zero rate"), 0, SalesAccount: "222101", PurchaseAccount: "222102", Clause: L.T("International transport services are zero-rated for VAT")));
        GlOps.PutTax(m, new("NOVAT", L.T("No VAT (customs duty etc.)"), 0, SalesAccount: "222101", PurchaseAccount: "222102", Clause: L.T("Customs duty is not VAT")));
        GlOps.PutFiscalPosition(m, new("IMPORT", L.T("Overseas goods import vendor"), L.T("Imported goods invoice excludes Chinese VAT, collected by customs"),
            [new(SourceCategory: TaxCategory.Vat, DestTax: "IMP0")]));
        GlOps.PutFiscalPosition(m, new("CUSTOMS", L.T("Customs (duty and import VAT)"), L.T("Customs duty is not subject to VAT; import VAT uses the full-tax type"),
            [new(SourceTax: "VAT13", DestTax: "NOVAT"), new(SourceTax: "VAT6", DestTax: "NOVAT")]));
        // A foreign goods vendor posts its goods with the Import business group.
        GlOps.PutGeneralSetup(m, new(L.T("Import"), L.T("Steel"), null, "640103", "1401", "1901", OverheadApplied: "640190"));
        // Item charges: purchase account and direct cost applied account (the same clearing account).
        foreach (var bus in new[] { L.T("Domestic"), L.T("Import") })
            GlOps.PutGeneralSetup(m, new(bus, L.T("Additional fee"), null, null, "1401", null, DirectCostApplied: "1401"));
        InventoryCostOps.StarterInterim(gl, ("1409", L.T("Inventory (provisional)")), ("220202", L.T("Accounts payable - accrued")));
        foreach (var (no, desc, tax) in new[] { ("FREIGHT", L.T("Freight"), "VAT6"), ("INSURANCE", L.T("Insurance"), "VAT6"), ("CUSTOMS", L.T("Customs duty"), "NOVAT"), ("HANDLING", L.T("Handling"), "VAT6") })
            InventoryCostOps.PutCharge(m, no, new(desc, L.T("Additional fee"), [tax]));

        // Steel by the ton: 1,000 kg a ton, about 0.127 m³ a ton.
        GlOps.SetItem(m, GlOps.FindItem(m, L.T("Hot-rolled steel plate")), new(L.T("Hot-rolled steel plate"), GrossWeight: 1000, NetWeight: 1000, UnitVolume: 0.127m));
        foreach (var name in new[] { Cr, Ss, Pipe })
            GlOps.AddItem(m, new(name, L.T("Ton"), Template: L.T("Steel"), GrossWeight: 1000, NetWeight: 1000, UnitVolume: 0.127m));

        GlOps.AddContact(m, new(Mill, GenBusPostingGroup: L.T("Import"), FiscalPosition: "IMPORT", VendorPostingGroup: L.T("Overseas vendor"),
            VatRegistrationNo: "KR-DEMO-0008", Country: "KR", PaymentTermsCode: L.T("60 days")));
        GlOps.AddContact(m, new(Forwarder, GenBusPostingGroup: L.T("Domestic"), VendorPostingGroup: L.T("Domestic vendors"),
            VatRegistrationNo: "91310000DEMO00009F", Country: "CN", PaymentTermsCode: L.T("30 days")));
        GlOps.AddContact(m, new(Customs, GenBusPostingGroup: L.T("Domestic"), FiscalPosition: "CUSTOMS", VendorPostingGroup: L.T("Domestic vendors"), Country: "CN"));
    }

    /// October (while October is open): the batch received with its expected cost, invoiced at the same price, part exported.
    public static void October(GlBook gl)
    {
        var rc = GlOps.Post(gl, new("receipt", D(2026, 10, 8), Mill, L.T("Main warehouse"), null, [Ln(Cr, 60, 4000), Ln(Ss, 40, 9000)], ExternalDocNo: "OSM-DN-2610"));
        GlOps.Post(gl, new("purchase", D(2026, 10, 15), Mill, L.T("Main warehouse"), null,
            [new(null, 0, 4000, null, null, 0, 0, null, ReceiptNo: rc.No, ReceiptLine: 1), new(null, 0, 9000, null, null, 0, 0, null, ReceiptNo: rc.No, ReceiptLine: 2)],
            ExternalDocNo: "OSM-INV-2610"));
        GlOps.Post(gl, new("sale", D(2026, 10, 20), "Pacific Trading", L.T("Main warehouse"), null, [Ln(Cr, 20, 4800), Ln(Ss, 10, 10500)], ExternalDocNo: "PT-PO-1020"));
    }

    /// November / December (October closed for posting): a second export, the forwarder's and customs' invoices assigned to the
    /// October receipt, Adjust Cost for the two steel items; then the goods received, invoice not yet received case.
    public static void NovemberDecember(GlBook gl)
    {
        var m = gl.M;
        var rc = gl.Docs.Posted().First(d => d.Kind == GlKind.PurchaseReceipt && d.ExtDocNo == "OSM-DN-2610").No;
        GlOps.Post(gl, new("sale", D(2026, 11, 10), "Pacific Trading", L.T("Main warehouse"), null, [Ln(Cr, 25, 4800), Ln(Ss, 15, 10500)], ExternalDocNo: "PT-PO-1110"));
        GlOps.Post(gl, new("purchase", D(2026, 11, 12), Forwarder, L.T("Main warehouse"), null,
            [new(null, 1, 15000, "ZERO", null, 0, 0, null, Charge: "FREIGHT", AssignMethod: ChargeAssignMethod.Weight, AssignTo: [rc])],
            ExternalDocNo: "YH-2611-088"));
        GlOps.Post(gl, new("purchase", D(2026, 11, 14), Customs, L.T("Main warehouse"), null,
            [new(null, 1, 36000, null, null, 0, 0, null, Charge: "CUSTOMS", AssignMethod: ChargeAssignMethod.Amount, AssignTo: [rc])],
            ExternalDocNo: L.T("Customs payment certificate 2611-0042")));
        gl.AdjustCost([GlOps.FindItem(m, Cr).Id, GlOps.FindItem(m, Ss).Id]);

        // Goods received, invoice not yet received: received 11-28 at the order price; one part exported 12-01; the invoice comes 12-05 at 5,050.
        var pipe = GlOps.Post(gl, new("receipt", D(2026, 11, 28), L.T("Shanghai Steel Supply"), L.T("Main warehouse"), null, [Ln(Pipe, 20, 5000)], ExternalDocNo: "SHGC-DN-1128"));
        GlOps.Post(gl, new("sale", D(2026, 12, 1), "Pacific Trading", L.T("Main warehouse"), null, [Ln(Pipe, 8, 6500)], ExternalDocNo: "PT-PO-1201"));
        GlOps.Post(gl, new("purchase", D(2026, 12, 5), L.T("Shanghai Steel Supply"), L.T("Main warehouse"), null,
            [new(null, 20, 5050, null, null, 0, 0, null, ReceiptNo: pipe.No, ReceiptLine: 1)], ExternalDocNo: "SHGC-INV-1205"));
        gl.AdjustCost([GlOps.FindItem(m, Pipe).Id]);

        gl.Notes.Add(L.T("Item charges: {0} received on 10-08 {1} (cold-rolled coil 60 tons x 4,000, stainless steel plate 40 tons x 9,000, expected cost first booked to 1409 / 220202); invoiced on 10-15 by receipt line at the same price, reversing the accrual and booking actual cost. 10-20 and 11-10 exports to Pacific Trading (cold-rolled 20 + 25 tons, stainless 10 + 15 tons). On 11-12 forwarder freight of 15,000 is allocated by weight (60% / 40%: 9,000 / 6,000); on 11-14 duty of 36,000 is allocated by amount (240,000 : 360,000 gives 14,400 / 21,600). Unit cost: cold-rolled 4,000 becomes (240,000 + 9,000 + 14,400) / 60 = 4,390; stainless 9,000 becomes (360,000 + 6,000 + 21,600) / 40 = 9,690. On 11-14 cost is adjusted for these two items only: cold-rolled 45 tons sold x 390 = 17,550 (7,800 for October booked on the first allowed posting day 11-01, 9,750 for November booked on 11-10), stainless 25 tons x 690 = 17,250 (6,900 booked on 11-01, 10,350 on 11-10); remaining cold-rolled 15 tons 65,850 and stainless 15 tons 145,350. See Inventory > Receipt cost details and item charge details.", Mill, rc));
        gl.Notes.Add(L.T("Goods received, invoice not yet received: on 11-28 Shanghai Steel Supply delivered 20 tons of galvanized steel pipe {0}, with expected cost of 100,000 booked at the order price of 5,000 (debit 1409 Inventory (accrued), credit 220202 Accounts payable - accrued), so the 11-30 balance sheet shows the accrual; on 12-01 8 tons are exported with cost booked at 5,000 = 40,000; on 12-05 the invoice unit price is 5,050 (101,000 + 13% tax), reversing the accrual and booking actual cost, with the difference of 1,000 left in inventory; adjusting cost adds the difference of 8 x 50 = 400 on the 8 tons already sold to the 12-01 cost of sales, leaving 12 tons at 60,600. See Inventory > Received not invoiced and inventory valuation (11-30 and 12-31).", pipe.No));
    }
}
