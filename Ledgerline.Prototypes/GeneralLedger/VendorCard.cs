using System.Text.Json.Nodes;
using Microsoft.Extensions.Primitives;

namespace Ledgerline.Prototypes.GeneralLedger;

// 供应商卡片录入 (BC: Vendor Card, Vendor Bank Account List / Card, Order Address List / Card) for the desktop:
//   run   vendor-new                                       新建供应商 (BC: New on the Vendor List): next number of the series, BC's defaults
//   run   vendor-new-purchase-doc   { vendor, type }       新建单据 on the vendor card: a purchase draft with the vendor filled in
//   write vendor-card               key { no }             the card's fields (values keyed like the vendor source's record)
//   write vendor-bank-account       key { vendorNo, code } insert / update / delete, params { vendor }
//   write vendor-order-address      key { vendorNo, code } insert / update / delete, params { vendor }
// Sources: vendor (wrapped: raw codes for the editable fields, the open documents' FactBox figures), setup-codes?table=,
// vendor-bank-accounts?vendor=, vendor-bank-account?vendor=&code=, vendor-order-addresses?vendor=, vendor-order-address?vendor=&code=,
// vendor-contacts?vendor=. The card fields are PartyCard.cs's; validation is PartyCardOps / FinanceOps plus BC's rules below.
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
        RegisterVendorPurchReports();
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

public static class UiWriteVendorCard
{
    /// Vendor card fields another module writes (e.g. 付款供应商编号): key → setter(book, vendor, values). Checked before the card's own.
    public static readonly Dictionary<string, Action<GlBook, Contact, JsonObject>> Fields = new();

    public static void Register()
    {
        UiData.RegisterVendorCard();
        UiWrite.Writes["vendor-card"] = Card;
        UiWrite.Writes["vendor-bank-account"] = BankAccount;
        UiWrite.Writes["vendor-order-address"] = OrderAddress;
        UiWrite.Runs["vendor-new"] = (gl, r) =>
        {
            var c = NewVendor(gl);
            return new { message = $"已新建供应商 {c.Vend.No}：请填名称、过账组和付款条件", open = new { page = "ap.vendor.card", @params = new Dictionary<string, string> { ["no"] = c.Vend.No } } };
        };
        UiWrite.Runs["vendor-new-purchase-doc"] = (gl, r) => gl.PurchUnit(() =>
        {
            var c = Vendor(gl, r.Params.Str("vendor"));
            var type = PurchText.ParseType(r.Params.Str("type"));
            // BC (Vendor.CheckBlockedVendOnDocs): a vendor blocked for 全部 takes no documents.
            if (c.Vend.Blocked == PartyBlocked.All) throw new ArgumentException($"供应商 {c.Vend.No} {c.Name} 的冻结是「全部」，不能新建采购单据");
            var d = gl.NewDraft(type);
            gl.SetVendor(d, c.Vend.No);
            return (object)new { message = $"已为 {c.Name} 新建{d.Type.Text()} {d.No}", open = new { page = d.Type.Page(), @params = new Dictionary<string, string> { ["no"] = d.No } } };
        });
    }

    /// The vendor card write's messages (multi-language pilot, UiI18n.cs): an id and BC-style English source; the language
    /// files (UiPages/i18n/{lang}.json, section "messages") translate them, {0}.. are parameters.
    static class Msg
    {
        public static readonly UiText OpNotSupported = new("vendor-card/opNotSupported", "A vendor card can only be inserted or updated (deleting a vendor is not implemented in the prototype).");
        public static readonly UiText VendorNotFound = new("vendor-card/vendorNotFound", "Vendor {0} does not exist.");
        public static readonly UiText YesNo = new("vendor-card/yesNo", "Choose Yes or No: {0}");
        public static readonly UiText NameBlank = new("vendor-card/nameBlank", "Name must have a value.");
        public static readonly UiText NameTaken = new("vendor-card/nameTaken", "There is already a contact named \"{0}\" (the prototype identifies contacts by name, so names must be unique).");
        public static readonly UiText EmailInvalid = new("vendor-card/emailInvalid", "The email address is not valid: {0}");
        public static readonly UiText GenBusNotFound = new("vendor-card/genBusPostingGroupNotFound", "Gen. Bus. Posting Group {0} does not exist.");
        public static readonly UiText VatBusNotFound = new("vendor-card/vatBusPostingGroupNotFound", "VAT Bus. Posting Group {0} does not exist.");
        public static readonly UiText VendorPostingGroupNotFound = new("vendor-card/vendorPostingGroupNotFound", "Vendor Posting Group {0} does not exist.");
        public static readonly UiText CurrencyOpenEntries = new("vendor-card/currencyOpenEntries", "You cannot change Currency Code because there are one or more open ledger entries for vendor {0}.");
        public static readonly UiText CurrencyOpenCustomerEntries = new("vendor-card/currencyOpenCustomerEntries", "{0} is also a customer and has open customer ledger entries, so the currency cannot be changed (customers and vendors share one currency in the prototype).");
        public static readonly UiText PriorityNegative = new("vendor-card/priorityNegative", "Priority must not be negative.");
        public static readonly UiText PaymentTermsNotFound = new("vendor-card/paymentTermsNotFound", "Payment Terms {0} does not exist.");
        public static readonly UiText FieldNotEditable = new("vendor-card/fieldNotEditable", "The field {0} cannot be changed on the vendor card.");
    }

    static Contact Vendor(GlBook gl, string? no) =>
        gl.M.Contacts.FirstOrDefault(c => c.IsVendor && c.Vend.No == no) ?? throw new ArgumentException(UiI18n.T(Msg.VendorNotFound, no));

    /// 新建 (BC: Vendor.OnInsert): the next number of the vendor series, Invoice Disc. Code = the number, application method 手动;
    /// everything else blank until filled in (BC without vendor templates). Name blank too: the card asks for it.
    public static Contact NewVendor(GlBook gl)
    {
        var m = gl.M;
        var c = new Contact { Id = m.NextId(), Name = "", IsVendor = true, LastModified = (m.Clock ?? DateTime.Now).Date };
        c.Vend.No = PartyCardOps.NextNo(m, false);
        c.Vend.InvoiceDiscCode = c.Vend.No;
        m.Contacts.Add(c);
        m.Log("供应商", c.Vend.No, "编号", null, c.Vend.No, "新增");
        return c;
    }

    /// A refusal while setting a field belongs to that field (the desktop marks it).
    static void OnField(string k, Action set)
    {
        try { set(); }
        catch (ArgumentException e) when (e is not UiFieldException) { throw new UiFieldException(k, e.Message); }
    }

    static object Card(GlBook gl, WriteReq r)
    {
        Contact c;
        switch (r.Op)
        {
            case "insert": c = NewVendor(gl); break;
            case "update": c = Vendor(gl, r.Key.Str("no")); break;
            default: throw new UiFieldException("op", UiI18n.T(Msg.OpNotSupported));
        }
        var v = r.Values ?? new JsonObject();
        foreach (var k in v.Select(kv => kv.Key).ToList()) OnField(k, () => SetField(gl, c, k, v));
        c.LastModified = (gl.M.Clock ?? DateTime.Now).Date;
        return UiData.VendorCardOut(gl, c);
    }

    static string YesNo(bool b) => b ? "是" : "否";

    static bool ParseYesNo(string k, string? s) => s switch
    {
        "是" or "true" or "1" => true, "否" or "false" or "0" or "" or null => false,
        _ => throw new UiFieldException(k, UiI18n.T(Msg.YesNo, s))
    };

    static void SetField(GlBook gl, Contact c, string k, JsonObject values)
    {
        var m = gl.M;
        var s = values.Str(k) ?? "";
        void Card(PartyCardReq req) => PartyCardOps.SetCard(gl, c, req);
        void Side(PartySideReq req) => PartyCardOps.SetCard(gl, c, new PartyCardReq(Vendor: req));
        if (Fields.TryGetValue(k, out var other)) { other(gl, c, values); return; }
        switch (k)
        {
            case "name":
                if (s == "") throw new UiFieldException(k, UiI18n.T(Msg.NameBlank));
                if (m.Contacts.Any(x => x != c && x.Name == s)) throw new UiFieldException(k, UiI18n.T(Msg.NameTaken, s));
                m.Log("往来方", c.Name == "" ? c.Vend.No : c.Name, "名称", c.Name == "" ? null : c.Name, s);
                c.Name = s;
                break;
            // ---------- 常规 ----------
            case "blocked": Side(new(Blocked: s == "（空）" ? "" : s)); break;
            case "privacyBlocked": Card(new(PrivacyBlocked: ParseYesNo(k, s))); break;
            case "purchaserCode": Side(new(SalespersonPurchaserCode: s)); break;
            case "responsibilityCenter": Side(new(ResponsibilityCenter: s)); break;
            // ---------- 地址和联系人 ----------
            case "address": Card(new(Address: s)); break;
            case "address2": Card(new(Address2: s)); break;
            case "city": Card(new(City: s)); break;
            case "postCode": Card(new(PostCode: s)); break;
            case "county": Card(new(County: s)); break;
            case "countryRegionCode": Card(new(Country: s)); break;
            case "phoneNo": Card(new(PhoneNo: s)); break;
            case "mobilePhoneNo": Card(new(MobilePhoneNo: s)); break;
            case "email":
                if (s != "" && !s.Contains('@')) throw new UiFieldException(k, UiI18n.T(Msg.EmailInvalid, s));
                Card(new(Email: s));
                break;
            case "homePage": Card(new(HomePage: s)); break;
            case "languageCode": Card(new(LanguageCode: s)); break;
            case "primaryContactNo": Card(new(PrimaryContactNo: s)); break;
            // ---------- 开票 ----------
            case "vatRegistrationNo":
                m.Log("往来方", c.Name, "增值税登记号", c.VatRegNo == "" ? null : c.VatRegNo, s == "" ? null : s);
                c.VatRegNo = s;
                break;
            case "gln": Card(new(Gln: s)); break;
            case "invoiceDiscCode": Side(new(InvoiceDiscCode: s)); break;
            case "pricesIncludingVat": Side(new(PricesIncludingVat: ParseYesNo(k, s))); break;
            case "genBusPostingGroup":
                if (s != "" && m.GenBusGroups.All(g => g.Code != s)) throw new UiFieldException(k, UiI18n.T(Msg.GenBusNotFound, s));
                m.Log("往来方", c.Name, "一般业务过账组", c.GenBus == "" ? null : c.GenBus, s == "" ? null : s);
                c.GenBus = s;
                break;
            case "vatBusPostingGroup":
                if (s != "" && m.VatBusGroups.All(g => g.Code != s)) throw new UiFieldException(k, UiI18n.T(Msg.VatBusNotFound, s));
                m.Log("往来方", c.Name, "增值税业务过账组", c.VatBus == "" ? null : c.VatBus, s == "" ? null : s);
                c.VatBus = s;
                break;
            case "vendorPostingGroup":
                // Posted entries keep the group they were posted with (CvEntry.PostingGroup); new postings use the new one.
                if (s != "" && m.VendorGroups.All(g => g.Code != s)) throw new UiFieldException(k, UiI18n.T(Msg.VendorPostingGroupNotFound, s));
                m.Log("往来方", c.Name, "供应商过账组", c.VendorGroup, s == "" ? null : s);
                c.VendorGroup = s == "" ? null : s;
                break;
            // ---------- 付款 ----------
            case "currencyCode":
            {
                var cur = s == gl.Company.Currency ? "" : s;
                if (cur == c.Currency) break;
                // BC: you cannot change the currency while the vendor has open ledger entries (they stay in the old currency).
                if (gl.CvOf(CvSide.Vendor).Any(e => e.ContactId == c.Id && e.Open))
                    throw new UiFieldException(k, UiI18n.T(Msg.CurrencyOpenEntries, c.Vend.No));
                // The prototype keeps one currency per contact: a contact that is also a customer has it on the customer card too.
                if (c.IsCustomer && gl.CvOf(CvSide.Customer).Any(e => e.ContactId == c.Id && e.Open))
                    throw new UiFieldException(k, UiI18n.T(Msg.CurrencyOpenCustomerEntries, c.Name));
                FinanceOps.SetFinance(m, c, new PartyFinanceReq(CurrencyCode: cur));
                break;
            }
            case "prepaymentPercent":
                Side(new(PrepaymentPercent: values.Dec(k) ?? 0));
                break;
            case "applicationMethod": FinanceOps.SetFinance(m, c, new PartyFinanceReq(ApplicationMethod: s)); break;
            case "partnerType": Side(new(PartnerType: s == "（空）" ? "" : s)); break;
            case "paymentTermsCode": FinanceOps.SetFinance(m, c, new PartyFinanceReq(PaymentTermsCode: s)); break;
            case "paymentMethodCode": Side(new(PaymentMethodCode: s)); break;
            case "priority":
                var p = values.Int(k) ?? 0;
                if (p < 0) throw new UiFieldException(k, UiI18n.T(Msg.PriorityNegative));
                Side(new(Priority: p));
                break;
            case "cashFlowPaymentTermsCode":
                if (s != "" && m.PaymentTermsList.All(t => t.Code != s)) throw new UiFieldException(k, UiI18n.T(Msg.PaymentTermsNotFound, s));
                c.Vend.CashFlowPaymentTerms = s;
                break;
            case "blockPaymentTolerance": Side(new(BlockPaymentTolerance: ParseYesNo(k, s))); break;
            case "preferredBankAccountCode": Side(new(PreferredBankAccountCode: s)); break;
            case "creditorNo": Side(new(CreditorNo: s)); break;
            // ---------- 收货 ----------
            case "locationCode": Side(new(LocationCode: s)); break;
            case "shipmentMethodCode": Side(new(ShipmentMethodCode: s)); break;
            case "leadTimeCalculation":
                var f = s.ToUpperInvariant();
                if (f != "") DateFormula.Calc(f, DateTime.Today);   // refuses what it cannot read
                Side(new(LeadTimeCalculation: f));
                break;
            case "baseCalendarCode": Side(new(BaseCalendarCode: s)); break;
            default:
                throw new UiFieldException(k, UiI18n.T(Msg.FieldNotEditable, k));
        }
    }

    // ---------- 供应商银行账户 / 订单地址 ----------

    /// The list had no vendor filter (the card always names its vendor in the key).
    static bool All(WriteReq r) => r.Params.Has("vendor") && string.IsNullOrEmpty(r.Params.Str("vendor"));

    static Contact Owner(GlBook gl, WriteReq r) => (r.Key.Str("vendorNo") ?? r.Params.Str("vendor")) is { Length: > 0 } no ? Vendor(gl, no)
        : throw new UiFieldException("vendor", "先在上面选供应商，再新建");

    /// A new code nobody uses yet: NEW, NEW2, ... (BC asks for the code; the desktop inserts the row, then the code is typed over).
    static string FreeCode(IEnumerable<string> used)
    {
        var set = used.ToHashSet();
        for (var i = 1; ; i++) { var code = i == 1 ? "NEW" : $"NEW{i}"; if (!set.Contains(code)) return code; }
    }

    static string NewCode(string k, string s, IEnumerable<string> others)
    {
        var code = s.Trim().ToUpperInvariant();
        if (code == "") throw new UiFieldException(k, "代码不能为空");
        if (code.Length > 20) throw new UiFieldException(k, "代码最多 20 个字符");
        if (others.Contains(code)) throw new UiFieldException(k, $"代码 {code} 已有");
        return code;
    }

    static object BankAccount(GlBook gl, WriteReq r)
    {
        var c = Owner(gl, r);
        var list = c.Vend.BankAccounts;
        var m = gl.M;
        if (r.Op == "insert")
        {
            var b = new PartyBankAccount { Code = FreeCode(list.Select(x => x.Code)), Currency = c.Currency, Country = c.Country };
            list.Add(b);
            m.Log("供应商银行账户", $"{c.Vend.No} {b.Code}", "代码", null, b.Code, "新增");
            return UiData.VendorBankOut(gl, c, b.Code, All(r));
        }
        var code = r.Key.Str("code");
        var a = list.FirstOrDefault(x => x.Code == code) ?? throw new ArgumentException($"{c.Vend.No} 没有银行账户 {code}");
        if (r.Op == "delete")
        {
            list.Remove(a);
            // The preferred account must be one of the vendor's accounts (BC's table relation): deleting it clears the field.
            if (c.Vend.PreferredBankAccount == a.Code) c.Vend.PreferredBankAccount = "";
            m.Log("供应商银行账户", $"{c.Vend.No} {a.Code}", "代码", a.Code, null, "删除");
            return UiData.VendorBankOut(gl, c, null, All(r));
        }
        if (r.Op != "update") throw new UiFieldException("op", $"op 看不懂：{r.Op}（insert / update / delete）");
        var v = r.Values ?? new JsonObject();
        foreach (var k in v.Select(kv => kv.Key).ToList())
            OnField(k, () =>
            {
                var s = v.Str(k) ?? "";
                switch (k)
                {
                    case "code":
                        var n = NewCode(k, s, list.Where(x => x != a).Select(x => x.Code));
                        if (c.Vend.PreferredBankAccount == a.Code) c.Vend.PreferredBankAccount = n;   // BC renames what refers to it
                        m.Log("供应商银行账户", $"{c.Vend.No} {a.Code}", "代码", a.Code, n);
                        a.Code = n;
                        break;
                    case "name": a.Name = s; break;
                    case "bankAccountNo": a.BankAccountNo = s; break;
                    case "iban":
                        var iban = s.Replace(" ", "").ToUpperInvariant();
                        if (iban != "" && (iban.Length < 15 || !char.IsLetter(iban[0]) || !char.IsLetter(iban[1]))) throw new UiFieldException(k, $"IBAN 看不懂：{s}（两位国家代码开头，至少 15 位）");
                        a.Iban = iban;
                        break;
                    case "swiftCode": a.SwiftCode = s.ToUpperInvariant(); break;
                    case "bankBranchNo": a.BankBranchNo = s; break;
                    case "city": a.City = s; break;
                    case "countryRegionCode":
                        if (s != "" && m.Countries.All(x => x.Code != s)) throw new UiFieldException(k, $"找不到国家/地区：{s}");
                        a.Country = s;
                        break;
                    case "currencyCode":
                        var cur = s == gl.Company.Currency ? "" : s;
                        if (cur != "" && m.Currencies.All(x => x.Code != cur)) throw new UiFieldException(k, $"找不到币种：{s}");
                        a.Currency = cur;
                        break;
                    default: throw new UiFieldException(k, $"供应商银行账户上没有这个字段：{k}");
                }
            });
        c.LastModified = (m.Clock ?? DateTime.Now).Date;
        return UiData.VendorBankOut(gl, c, a.Code, All(r));
    }

    static object OrderAddress(GlBook gl, WriteReq r)
    {
        var c = Owner(gl, r);
        var list = c.Vend.Addresses;
        var m = gl.M;
        if (r.Op == "insert")
        {
            // BC (Order Address.OnInsert): starts from nothing but the vendor's country; the code is typed over.
            var na = new PartyAddress { Code = FreeCode(list.Select(x => x.Code)), Country = c.Country };
            list.Add(na);
            m.Log("订单地址", $"{c.Vend.No} {na.Code}", "代码", null, na.Code, "新增");
            return UiData.OrderAddressOut(gl, c, na.Code, All(r));
        }
        var code = r.Key.Str("code");
        var a = list.FirstOrDefault(x => x.Code == code) ?? throw new ArgumentException($"{c.Vend.No} 没有订单地址 {code}");
        if (r.Op == "delete")
        {
            list.Remove(a);
            m.Log("订单地址", $"{c.Vend.No} {a.Code}", "代码", a.Code, null, "删除");
            return UiData.OrderAddressOut(gl, c, null, All(r));
        }
        if (r.Op != "update") throw new UiFieldException("op", $"op 看不懂：{r.Op}（insert / update / delete）");
        var v = r.Values ?? new JsonObject();
        foreach (var k in v.Select(kv => kv.Key).ToList())
            OnField(k, () =>
            {
                var s = v.Str(k) ?? "";
                switch (k)
                {
                    case "code":
                        var n = NewCode(k, s, list.Where(x => x != a).Select(x => x.Code));
                        m.Log("订单地址", $"{c.Vend.No} {a.Code}", "代码", a.Code, n);
                        a.Code = n;
                        break;
                    case "name": a.Name = s; break;
                    case "address": a.Address = s; break;
                    case "address2": a.Address2 = s; break;
                    case "city": a.City = s; break;
                    case "postCode": a.PostCode = s; break;
                    case "county": a.County = s; break;
                    case "countryRegionCode":
                        if (s != "" && m.Countries.All(x => x.Code != s)) throw new UiFieldException(k, $"找不到国家/地区：{s}");
                        a.Country = s;
                        break;
                    case "contact": a.Contact = s; break;
                    case "phoneNo": a.Phone = s; break;
                    default: throw new UiFieldException(k, $"订单地址上没有这个字段：{k}");
                }
            });
        c.LastModified = (m.Clock ?? DateTime.Now).Date;
        return UiData.OrderAddressOut(gl, c, a.Code, All(r));
    }
}
