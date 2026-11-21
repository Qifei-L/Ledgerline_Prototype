using Ledgerline.Prototypes.GeneralLedger;

namespace Ledgerline.Prototypes.Demo;

/// Starter data of the customer / vendor cards: the lookup tables (salespeople, payment methods, shipment methods, shipping agents,
/// price / discount groups, responsibility centers, languages, countries, ...) and the card fields of each company's customers and vendors.
/// Nothing here is read by posting.
public static class PartyCards
{
    public static void Fill(GlBook gl)
    {
        var m = gl.M;
        var keepClock = m.Clock;
        // Starter data: no change log rows for it.
        m.Quiet = true;
        try
        {
            m.Clock = new DateTime(2026, 10, 1, 9, 0, 0);
            Countries(m);
            if (gl.Company.Code == "KH") Cambodia(gl);
        }
        finally { m.Quiet = false; m.Clock = keepClock; }
    }

    static void Put(BcMaster m, string table, params (string Code, string Desc)[] rows)
    {
        foreach (var (code, desc) in rows) PartyCardOps.PutLookup(m, table, code, new(desc));
    }

    static void Person(BcMaster m, string code, string name, string title, string email, string phone) =>
        PartyCardOps.PutLookup(m, "salespeople", code, new(name, title, email, phone));

    static void Method(BcMaster m, string code, string desc, string balType = "", string balNo = "", bool directDebit = false) =>
        PartyCardOps.PutLookup(m, "payment-methods", code, new(desc, BalAccountType: balType, BalAccountNo: balNo, DirectDebit: directDebit));

    static void Agent(BcMaster m, string code, string name, string url, params (string Code, string Desc, string Time)[] services) =>
        PartyCardOps.PutLookup(m, "shipping-agents", code, new(name, Url: url, Services: services.Select(s => new AgentServiceReq(s.Code, s.Desc, s.Time)).ToList()));

    static void Card(GlBook gl, string name, PartyCardReq r) => PartyCardOps.SetCard(gl, gl.M.Contacts.First(c => c.Name == name), r);

    static void Countries(BcMaster m)
    {
        Put(m, "countries", ("CN", "中国"), ("SG", "新加坡"), ("US", "美国"), ("GB", "英国"), ("TH", "泰国"), ("VN", "越南"), ("KH", "柬埔寨"), ("JP", "日本"));
        Put(m, "languages", ("ZHS", "中文（简体）"), ("ENU", "英语（美国）"), ("ENG", "英语（英国）"), ("THA", "泰语"), ("VIT", "越南语"), ("KHM", "高棉语"), ("JPN", "日语"));
        Put(m, "shipment-methods", ("EXW", "工厂交货"), ("FOB", "船上交货"), ("CIF", "成本、保险费加运费"), ("DAP", "目的地交货"), ("DDP", "完税后交货"),
            ("PICKUP", "客户自提"), ("DELIVERY", "送货上门"));
        Put(m, "customer-price-groups", ("RETAIL", "零售价"), ("WHOLESALE", "批发价"), ("EXPORT", "出口价"));
        Put(m, "customer-disc-groups", ("LARGE", "大客户折扣"), ("STANDARD", "标准折扣"));
        Put(m, "document-sending-profiles", ("EMAIL-PDF", "电子邮件发送 PDF"), ("PRINT", "打印后邮寄"), ("E-INVOICE", "电子发票平台"));
    }

    // ---------- one row per contact, plus the company's usual choices ----------
    record Row(string Name, string Address, string City, string PostCode, string County, string Phone, string Email, string Person, string Title,
        string Bank = "", string BankAccNo = "", string Swift = "", string Lang = "");

    record Defaults(string Lang, string Region, string Sales, string Purchaser, string Method, string Location, string Calendar, string Center, string Zone,
        string AgentCode, string AgentService, string BankCur);

    static void Rows(GlBook gl, Defaults d, params Row[] rows)
    {
        var n = 0;
        foreach (var r in rows)
        {
            var c = gl.M.Contacts.First(x => x.Name == r.Name);
            var person = c.VatBus == "个人";
            var abroad = c.Country != gl.Company.Country;
            var lang = r.Lang != "" ? r.Lang : abroad ? "ENU" : d.Lang;
            var region = lang switch { "ENU" => "en-" + c.Country, "JPN" => "ja-JP", _ => d.Region };
            var no = $"CT{(++n) * 10:000000}";
            List<PartyBankAccountReq> banks = r.Bank == "" ? [] : [new("MAIN", r.Bank, r.BankAccNo, "", r.Swift, "", r.City, c.Country, abroad ? "" : d.BankCur)];
            var bankCode = banks.Count == 0 ? "" : "MAIN";
            List<PartyPersonReq> people = r.Person == "" ? [] : [new(no, r.Person, r.Title, r.Phone, "", r.Email)];
            PartySideReq? cust = c.IsCustomer
                ? new(SalespersonPurchaserCode: d.Sales, ResponsibilityCenter: d.Center, ServiceZoneCode: abroad ? "OVERSEAS" : d.Zone,
                    DocumentSendingProfile: abroad ? "EMAIL-PDF" : "E-INVOICE", PriceGroup: abroad ? "EXPORT" : "WHOLESALE", DiscGroup: "STANDARD",
                    InvoiceDiscCode: c.Cust.No, InvoiceCopies: 1, PaymentMethodCode: d.Method, PartnerType: "company", PrintStatements: true,
                    LastStatementNo: 1, LocationCode: d.Location, ShipmentMethodCode: abroad ? "CIF" : "DELIVERY", ShippingAgentCode: abroad ? "" : d.AgentCode,
                    ShippingAgentServiceCode: abroad ? "" : d.AgentService, ShippingTime: abroad ? "7D" : "1D", BaseCalendarCode: d.Calendar,
                    BankAccounts: banks, PreferredBankAccountCode: bankCode)
                : null;
            PartySideReq? vend = c.IsVendor
                ? new(SalespersonPurchaserCode: d.Purchaser, ResponsibilityCenter: d.Center, InvoiceDiscCode: c.Vend.No, PartnerType: person ? "person" : "company",
                    PaymentMethodCode: d.Method, Priority: 0, LocationCode: d.Location, ShipmentMethodCode: abroad ? "" : "DELIVERY", LeadTimeCalculation: abroad ? "" : "3D",
                    BaseCalendarCode: d.Calendar, BankAccounts: banks, PreferredBankAccountCode: bankCode)
                : null;
            Card(gl, r.Name, new(SearchName: r.Name.ToUpperInvariant(), Address: r.Address, City: r.City, PostCode: r.PostCode, County: r.County, Country: c.Country,
                PhoneNo: person ? "" : r.Phone, MobilePhoneNo: person ? r.Phone : "", Email: r.Email, LanguageCode: lang, FormatRegion: region,
                Contacts: people, PrimaryContactNo: people.Count == 0 ? "" : no, Customer: cust, Vendor: vend));
        }
    }

    static void Cambodia(GlBook gl)
    {
        var m = gl.M;
        Person(m, "SV", "Sok Vichea", "Sales Manager", "vichea.sok@pptrading.com.kh", "+855 12 700 101");
        Person(m, "CR", "Chea Rithy", "Purchasing Officer", "rithy.chea@pptrading.com.kh", "+855 12 700 102");
        Method(m, "BANK", "银行转账", "银行账户", "ABA Bank");
        Method(m, "ABAPAY", "ABA PAY 扫码");
        Method(m, "CASH", "现金");
        Agent(m, "JNT", "J&T Express Cambodia", "https://www.jtexpress.com.kh", ("STD", "Standard", "1D"));
        Agent(m, "CPOST", "Cambodia Post", "https://www.cambodiapost.post", ("EMS", "EMS", "2D"));
        Put(m, "responsibility-centers", ("PNH", "金边总部"));
        Put(m, "service-zones", ("PNH", "金边"), ("PROV", "外省"), ("OVERSEAS", "海外"));
        Put(m, "base-calendars", ("KH", "柬埔寨公众假日"));
        Rows(gl, new("KHM", "km-KH", "SV", "CR", "BANK", "金边仓", "KH", "PNH", "PNH", "JNT", "STD", "USD"),
            new("Angkor Build Co., Ltd.", "No. 215, Street 271, Sangkat Tuol Tumpung II, Khan Chamkar Mon", "Phnom Penh", "12310", "Phnom Penh", "+855 23 220 101",
                "finance@angkorbuild.com.kh", "Sok Vanna", "Finance Manager", "ABA Bank", "000 123 456", "ABAAKHPP"),
            new("Phnom Penh Fresh Mart", "No. 88, Monivong Blvd, Sangkat Srah Chak, Khan Daun Penh", "Phnom Penh", "12201", "Phnom Penh", "+855 23 990 222",
                "ap@ppfreshmart.com.kh", "Chan Sreymom", "Purchasing Officer", "ACLEDA Bank", "0001-01-123456-1-1", "ACLBKHPP"),
            new("Bangkok Import Co., Ltd.", "150 Silom Road, Suriyawong, Bang Rak", "Bangkok", "10500", "Bangkok", "+66 2 637 1500", "ap@bangkokimport.co.th",
                "Wichai Rattana", "Import Manager", "Bangkok Bank", "145-3-12345-6", "BKKBTHBK"),
            new("Golden Cement Co., Ltd.", "National Road 3, Sangkat Chom Chao, Khan Por Senchey", "Phnom Penh", "120902", "Phnom Penh", "+855 23 866 300",
                "sales@goldencement.com.kh", "Heng Dara", "Sales Manager", "Canadia Bank", "001-0000123456", "CADIKHPP"),
            new("Kampot Farm", "Phum Kampong Bay, Sangkat Kampong Bay", "Kampot", "070101", "Kampot", "+855 33 932 111", "kampotfarm@gmail.com",
                "Keo Sophal", "Farm Manager", "ACLEDA Bank", "0700-01-234567-1-2", "ACLBKHPP"),
            new("Riverside Restaurant", "No. 1, Sisowath Quay, Sangkat Chey Chumneah, Khan Daun Penh", "Phnom Penh", "12206", "Phnom Penh", "+855 12 345 678",
                "riverside.pp@gmail.com", "Lina Meas", "Manager"),
            new("Dara Chan（仓库业主）", "No. 45, Street 598, Sangkat Boeung Kak II, Khan Toul Kork", "Phnom Penh", "12152", "Phnom Penh", "+855 12 888 456",
                "dara.chan@gmail.com", "", "", "ABA Bank", "002 345 678", "ABAAKHPP"),
            new("Sophea Lim（顾问）", "No. 9, Street 63, Sangkat Boeung Keng Kang I, Khan Chamkar Mon", "Phnom Penh", "12302", "Phnom Penh", "+855 17 222 333",
                "sophea.lim@gmail.com", "", "", "ABA Bank", "003 456 789", "ABAAKHPP"),
            new("Bangkok IT Services Co., Ltd.", "1000 Phahonyothin Road, Chatuchak", "Bangkok", "10900", "Bangkok", "+66 2 513 8000", "billing@bkkitservices.co.th",
                "Arthit Somboon", "Account Manager", "Siam Commercial Bank", "052-2-98765-4", "SICOTHBK"));
    }
}
