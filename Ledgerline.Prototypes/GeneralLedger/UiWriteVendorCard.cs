using System.Text.Json.Nodes;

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

public static class UiWriteVendorCard
{
    /// Vendor card fields another module writes (e.g. 付款供应商编号): key → setter(book, vendor, values). Checked before the card's own.
    public static readonly Dictionary<string, Action<GlBook, Contact, JsonObject>> Fields = new();

    public static void Register()
    {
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
    public static Contact NewVendor(GlBook gl, string? typedNo = null)
    {
        var m = gl.M;
        var no = PartyCardOps.NextNo(m, false, typedNo);
        var c = new Contact { Id = m.NextId(), Name = "", IsVendor = true, LastModified = (m.Clock ?? DateTime.Now).Date };
        c.Vend.No = no;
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
            // 编号 typed on a new card: accepted only with 手工编号 on the vendor series (BC: TestManual on No.).
            case "insert":
                try { c = NewVendor(gl, r.Values.Str("no")); }
                catch (ArgumentException e) when (e is not UiFieldException) { throw new UiFieldException("no", e.Message); }
                r.Values?.Remove("no");
                break;
            case "update": c = Vendor(gl, r.Key.Str("no")); break;
            default: throw new UiFieldException("op", UiI18n.T(Msg.OpNotSupported));
        }
        var v = r.Values ?? new JsonObject();
        foreach (var k in v.Select(kv => kv.Key).ToList()) OnField(k, () => SetField(gl, c, k, v));
        c.LastModified = (gl.M.Clock ?? DateTime.Now).Date;
        return UiData.VendorCardOut(gl, c);
    }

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
