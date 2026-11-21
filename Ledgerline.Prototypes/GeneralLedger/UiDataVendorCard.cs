using Microsoft.Extensions.Primitives;

namespace Ledgerline.Prototypes.GeneralLedger;

// The vendor card's sources (writes: UiWriteVendorCard.cs): vendor (wrapped: raw codes for the editable fields, the open documents'
// FactBox figures), setup-codes?table= (the code lookups; other modules add tables), vendor-bank-accounts?vendor=,
// vendor-bank-account?vendor=&code=, vendor-order-addresses?vendor=, vendor-order-address?vendor=&code=, vendor-contacts?vendor=.

public static partial class UiData
{
    public static void RegisterVendorCard()
    {
        var vendor = Sources["vendor"];
        Sources["vendor"] = (gl, q) => VendorCardRecord(gl, q, vendor(gl, q));
        Sources["setup-codes"] = SetupCodes;
        // The lists take vendor= (BC opens them from a vendor); without it every vendor's rows.
        IEnumerable<Contact> Of(GlBook gl, IQueryCollection q) => Str(q, "vendor") is { } no ? [VendorByNo(gl, no)] : gl.M.Contacts.Where(c => c.IsVendor).OrderBy(c => c.Vend.No, StringComparer.Ordinal);
        Sources["vendor-bank-accounts"] = (gl, q) => List(Of(gl, q).SelectMany(c => VendorBankRows(gl, c)), q, ["vendorNo", "code", "name", "bankAccountNo", "iban"]);
        Sources["vendor-bank-account"] = (gl, q) => R(("record", VendorBankRows(gl, VendorByNo(gl, Str(q, "vendor"))).FirstOrDefault(r => (string?)r["code"] == Str(q, "code"))
            ?? throw new ArgumentException($"找不到供应商银行账户：{Str(q, "code")}")));
        Sources["vendor-order-addresses"] = (gl, q) => List(Of(gl, q).SelectMany(c => OrderAddressRows(gl, c)), q, ["vendorNo", "code", "name", "city", "contact"]);
        Sources["vendor-order-address"] = (gl, q) => R(("record", OrderAddressRows(gl, VendorByNo(gl, Str(q, "vendor"))).FirstOrDefault(r => (string?)r["code"] == Str(q, "code"))
            ?? throw new ArgumentException($"找不到订单地址：{Str(q, "code")}")));
        Sources["vendor-contacts"] = (gl, q) => List(VendorByNo(gl, Str(q, "vendor")).People.Select(p => R(("no", p.No), ("name", p.Name))), q, ["no", "name"]);
    }

    /// The vendor card's record (source "vendor") for a vendor, as the card writes answer it.
    public static object VendorCardOut(GlBook gl, Contact c) =>
        Sources["vendor"](gl, new QueryCollection(new Dictionary<string, StringValues> { ["no"] = c.Vend.No }));

    /// The editable fields carry their codes (BC shows the code; the lookup shows the description), plus BC's FactBox figures
    /// that come from the open purchase documents (drafts): 未结订单 / 未结发票 (incl. VAT, LCY) and the document counts.
    static object VendorCardRecord(GlBook gl, IQueryCollection q, object inner)
    {
        if (inner is not Row r || r.GetValueOrDefault("record") is not Row rec) return inner;
        var c = VendorByNo(gl, Str(q, "no"));
        var v = c.Vend;
        rec["purchaserCode"] = v.PersonCode;
        rec["responsibilityCenter"] = v.ResponsibilityCenter;
        rec["countryRegionCode"] = c.Country;
        rec["county"] = c.County;
        rec["languageCode"] = c.Language;
        rec["paymentTermsCode"] = c.PaymentTerms;
        rec["paymentMethodCode"] = v.PaymentMethod;
        rec["shipmentMethodCode"] = v.ShipmentMethod;
        rec["priority"] = v.Priority == 0 ? null : v.Priority;
        rec["cashFlowPaymentTermsCode"] = v.CashFlowPaymentTerms;
        // 采购额 (Purchases (LCY)): this year's invoices less credit memos excl. VAT, as 供应商 - 采购清单 counts them (reverse charge VAT kept).
        var asOf = gl.WorkDate;
        rec["purchasesLcy"] = PurchaseLcy(gl, gl.CvOf(CvSide.Vendor).Where(e => e.ContactId == c.Id && e.DocType is CvDocType.Invoice or CvDocType.CreditMemo
            && e.Date >= new DateTime(asOf.Year, 1, 1) && e.Date <= asOf));
        // 未结订单 / 未结发票 (BC: Outstanding Orders (LCY) / Outstanding Invoices (LCY)): Σ Outstanding Amount (LCY) of the order /
        // invoice lines = amount incl. VAT × outstanding quantity / quantity, at the rate of the document's posting date.
        decimal Outstanding(PurchDocType t) => gl.PurchDrafts.Where(d => d.Type == t && d.VendorId == c.Id).Sum(d => OutstandingLcy(gl, d, true));
        var orders = Outstanding(PurchDocType.Order);
        var invoices = Outstanding(PurchDocType.Invoice);
        rec["outstandingOrdersLcy"] = orders;
        rec["outstandingInvoicesLcy"] = invoices;
        rec["totalLcy"] = (decimal)(rec["balanceLcy"] ?? 0m) + orders + (decimal)(rec["amtRcdNotInvdLcy"] ?? 0m) + invoices;
        int Count(PurchDocType t) => gl.PurchDrafts.Count(d => d.Type == t && d.VendorId == c.Id);
        rec["quotes"] = Count(PurchDocType.Quote);
        rec["blanketOrders"] = Count(PurchDocType.BlanketOrder);
        rec["orders"] = Count(PurchDocType.Order);
        rec["invoices"] = Count(PurchDocType.Invoice);
        rec["returnOrders"] = Count(PurchDocType.ReturnOrder);
        rec["creditMemos"] = Count(PurchDocType.CreditMemo);
        rec["bankAccounts"] = v.BankAccounts.Count;
        rec["orderAddresses"] = v.Addresses.Count;
        return r;
    }

    /// A draft's outstanding amount in LCY (BC: Outstanding Amount (LCY) of its lines): per line the amount (incl. VAT when
    /// inclVat, else excl.) × (quantity − quantity received) / quantity, rounded in the document's currency, then at the rate of
    /// its posting date. byLine: (line, outstanding amount in the document's currency) for the order summary.
    static decimal OutstandingLcy(GlBook gl, PurchDraft d, bool inclVat) =>
        OutstandingLines(gl, d, inclVat).Sum(x => d.Currency == "" ? x.Amount : GlBook.ToLcy(x.Amount, gl.RateAt(d.Currency, d.PostingDate)));

    static List<(PurchDraftLine Line, decimal Amount)> OutstandingLines(GlBook gl, PurchDraft d, bool inclVat)
    {
        var (_, _, lines) = DraftTotals(gl, d);
        var dec = gl.DecimalsOf(d.Currency);
        var list = new List<(PurchDraftLine, decimal)>();
        for (var i = 0; i < d.Lines.Count; i++)
        {
            var l = d.Lines[i];
            var outQty = l.Quantity - l.QtyReceived;
            if (l.Quantity == 0 || outQty == 0) continue;
            var full = inclVat ? lines[i].Net + lines[i].Vat : lines[i].Net;
            list.Add((l, Money.Round(full * outQty / l.Quantity, dec)));
        }
        return list;
    }

    /// setup-codes?table=: the codes of a setup table as { code, label } (the vendor card's lookups).
    static object SetupCodes(GlBook gl, IQueryCollection q)
    {
        var m = gl.M;
        IEnumerable<(string Code, string Label)> rows = Str(q, "table") switch
        {
            "salespeople" => m.Salespeople.Select(x => (x.Code, x.Name)),
            "countries" => m.Countries.Select(x => (x.Code, x.Description)),
            "languages" => m.Languages.Select(x => (x.Code, x.Description)),
            "responsibility-centers" => m.ResponsibilityCenters.Select(x => (x.Code, x.Description)),
            "gen-bus-posting-groups" => m.GenBusGroups.Select(x => (x.Code, x.Description)),
            "vat-bus-posting-groups" => m.VatBusGroups.Select(x => (x.Code, x.Description)),
            "currencies" => m.Currencies.Select(x => (x.Code, x.Description)),
            "payment-terms" => m.PaymentTermsList.Select(x => (x.Code, x.Description)),
            "payment-methods" => m.PaymentMethods.Select(x => (x.Code, x.Description)),
            "shipment-methods" => m.ShipmentMethods.Select(x => (x.Code, x.Description)),
            "base-calendars" => m.BaseCalendars.Select(x => (x.Code, x.Description)),
            var t => throw new ArgumentException($"没有这个设置表：{t}")
        };
        return List(rows.Select(x => R(("code", x.Code), ("label", x.Label == "" ? x.Code : x.Label))), q, ["code", "label"]);
    }

    static IEnumerable<Row> VendorBankRows(GlBook gl, Contact c) => c.Vend.BankAccounts.Select(b => R(
        ("vendorNo", c.Vend.No), ("vendorName", c.Name), ("code", b.Code), ("name", b.Name), ("bankAccountNo", b.BankAccountNo), ("iban", b.Iban),
        ("swiftCode", b.SwiftCode), ("bankBranchNo", b.BankBranchNo), ("city", b.City), ("countryRegionCode", b.Country), ("currencyCode", b.Currency),
        ("preferred", b.Code == c.Vend.PreferredBankAccount ? "是" : "")));

    static IEnumerable<Row> OrderAddressRows(GlBook gl, Contact c) => c.Vend.Addresses.Select(a => R(
        ("vendorNo", c.Vend.No), ("vendorName", c.Name), ("code", a.Code), ("name", a.Name), ("address", a.Address), ("address2", a.Address2),
        ("city", a.City), ("postCode", a.PostCode), ("county", a.County), ("countryRegionCode", a.Country), ("contact", a.Contact), ("phoneNo", a.Phone)));

    /// Rows of the vendor's bank accounts / order addresses for a write's answer (the list shows rows, the card the record).
    /// all: the list shows every vendor's rows (no vendor filter), so the answer does too.
    public static object VendorBankOut(GlBook gl, Contact c, string? code, bool all) =>
        VendorSubOut((all ? gl.M.Contacts.Where(x => x.IsVendor).OrderBy(x => x.Vend.No, StringComparer.Ordinal).ToList() : [c]).SelectMany(x => VendorBankRows(gl, x)).ToList(), c, code);
    public static object OrderAddressOut(GlBook gl, Contact c, string? code, bool all) =>
        VendorSubOut((all ? gl.M.Contacts.Where(x => x.IsVendor).OrderBy(x => x.Vend.No, StringComparer.Ordinal).ToList() : [c]).SelectMany(x => OrderAddressRows(gl, x)).ToList(), c, code);

    static object VendorSubOut(List<Row> rows, Contact c, string? code) => R(("rows", rows), ("total", rows.Count),
        ("record", rows.FirstOrDefault(x => (string?)x["vendorNo"] == c.Vend.No && (string?)x["code"] == code)),
        ("key", code == null ? null : R(("vendorNo", c.Vend.No), ("code", code))));
}
