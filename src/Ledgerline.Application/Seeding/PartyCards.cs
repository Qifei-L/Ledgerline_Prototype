using Ledgerline.Domain.GeneralLedger;

namespace Ledgerline.Application.Seeding;

/// Starter data of the customer / vendor cards: the lookup tables (salespeople, payment methods, shipment methods, shipping agents,
/// price / discount groups, responsibility centers, languages, countries, ...) and the card fields of each company's customers and vendors.
/// Written after the sample documents; nothing here is read by posting, so no figure changes.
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
            m.Clock = gl.Company.Code == "DEMO" ? new DateTime(2026, 11, 10, 9, 0, 0) : new DateTime(2026, 10, 1, 9, 0, 0);
            Countries(m);
            switch (gl.Company.Code)
            {
                case "DEMO": Demo(gl); break;
                case "TH": Thai(gl); break;
                case "VN": Vietnam(gl); break;
                case "KH": Cambodia(gl); break;
            }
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

    static void Card(GlBook gl, string name, PartyCardReq r) => PartyCardOps.SetCard(gl, gl.M.Contacts.ScanAll().First(c => c.Name == name), r);

    static void Countries(BcMaster m)
    {
        Put(m, "countries", ("CN", L.T("China")), ("SG", L.T("Singapore")), ("US", L.T("United States")), ("GB", L.T("United Kingdom")), ("TH", L.T("Thailand")), ("VN", L.T("Vietnam")), ("KH", L.T("Cambodia")), ("JP", L.T("Japan")));
        Put(m, "languages", ("ZHS", L.T("Chinese (Simplified)")), ("ENU", L.T("English (US)")), ("ENG", L.T("English (UK)")), ("THA", L.T("Thai")), ("VIT", L.T("Vietnamese")), ("KHM", L.T("Khmer")), ("JPN", L.T("Japanese")));
        Put(m, "shipment-methods", ("EXW", L.T("Ex works")), ("FOB", L.T("Free on board")), ("CIF", L.T("Cost, insurance and freight")), ("DAP", L.T("Delivered at place")), ("DDP", L.T("Delivered duty paid")),
            ("PICKUP", L.T("Customer pickup")), ("DELIVERY", L.T("Home delivery")));
        Put(m, "customer-price-groups", ("RETAIL", L.T("Retail price")), ("WHOLESALE", L.T("Wholesale price")), ("EXPORT", L.T("Export price")));
        Put(m, "customer-disc-groups", ("LARGE", L.T("Key account discount")), ("STANDARD", L.T("Standard discount")));
        Put(m, "document-sending-profiles", ("EMAIL-PDF", L.T("Send PDF by email")), ("PRINT", L.T("Print and mail")), ("E-INVOICE", L.T("E-invoice platform")));
    }

    // ---------- DEMO (China) ----------
    static void Demo(GlBook gl)
    {
        var m = gl.M;
        Person(m, "ZW", L.T("Zhang Wei"), L.T("Sales manager"), "zhang.wei@demo.cn", "138 0000 1001");
        Person(m, "LN", L.T("Li Na"), L.T("Foreign trade salesperson"), "li.na@demo.cn", "138 0000 1002");
        Person(m, "QJ", L.T("Qian Jun"), L.T("Purchasing manager"), "qian.jun@demo.cn", "138 0000 1003");
        Person(m, "ZM", L.T("Zhou Min"), L.T("Purchaser"), "zhou.min@demo.cn", "138 0000 1004");
        Method(m, "BANK", L.T("Bank transfer"), L.T("Bank account"), L.T("ICBC"));
        Method(m, "TT", L.T("Telegraphic transfer (foreign currency)"), L.T("Bank account"), L.T("BOC USD account"));
        Method(m, "ACCEPT", L.T("Bank acceptance bill"));
        Method(m, "CASH", L.T("Cash"));
        Agent(m, "SF", L.T("SF Express"), "https://www.sf-express.com", ("STD", L.T("SF Standard Express"), "1D"), ("ECON", L.T("SF Economy Express"), "2D"));
        Agent(m, "DEPPON", L.T("Deppon Logistics"), "https://www.deppon.com", ("LTL", L.T("Precision truck freight (LTL)"), "3D"), ("FTL", L.T("Full truckload"), "2D"));
        Agent(m, "DHL", L.T("DHL International Express"), "https://www.dhl.com", ("EXP", "Express Worldwide", "4D"), ("ECO", "Economy Select", "8D"));
        Put(m, "responsibility-centers", ("SH", L.T("Shanghai head office")), ("HZ", L.T("Hangzhou branch")));
        Put(m, "service-zones", ("EAST", L.T("East China")), ("NORTH", L.T("North China")), ("OVERSEAS", L.T("Overseas")));
        Put(m, "base-calendars", ("CN", L.T("China public holidays")), ("US", L.T("US federal holidays")));

        Card(gl, L.T("East China Machinery"), new(Name2: L.T("East China Machinery Manufacturing Co., Ltd."), SearchName: "HUADONG", Address: L.T("88 Zhangjiang Road, Pudong New Area"), Address2: L.T("Building 3, 5th floor"), City: L.T("Shanghai"),
            PostCode: "201203", County: L.T("Shanghai city"), Country: "CN", PhoneNo: "021-5080 1234", MobilePhoneNo: "138 1234 5678", Email: "ap@huadong-mach.cn",
            FaxNo: "021-5080 1235", HomePage: "www.huadong-mach.cn", LanguageCode: "ZHS", FormatRegion: "zh-CN", Gln: "6901234000017",
            Contacts: [new("CT000010", L.T("Wang Li"), L.T("Finance manager"), "021-5080 1236", "139 1600 2233", "wang.li@huadong-mach.cn"),
                       new("CT000020", L.T("Chen Gang"), L.T("Purchasing supervisor"), "021-5080 1237", "139 1600 4455", "chen.gang@huadong-mach.cn")],
            PrimaryContactNo: "CT000010",
            Customer: new(SalespersonPurchaserCode: "ZW", ResponsibilityCenter: "SH", ServiceZoneCode: "EAST", DocumentSendingProfile: "E-INVOICE",
                PriceGroup: "WHOLESALE", DiscGroup: "LARGE", AllowLineDisc: true, InvoiceDiscCode: "C00010", PricesIncludingVat: false, PrepaymentPercent: 0,
                InvoiceCopies: 1, CopySellToAddrToQteFrom: "company", PaymentMethodCode: "BANK", PartnerType: "company", CashFlowPaymentTermsCode: L.T("30 days"),
                PrintStatements: true, LastStatementNo: 10, BlockPaymentTolerance: false, LocationCode: L.T("Main warehouse"), CombineShipments: true, Reserve: "optional",
                ShippingAdvice: "partial", ShipmentMethodCode: "DELIVERY", ShippingAgentCode: "DEPPON", ShippingAgentServiceCode: "LTL", ShippingTime: "2D",
                BaseCalendarCode: "CN",
                Addresses: [new("PD", L.T("East China Machinery Pudong Plant"), L.T("1000 Jinhai Road, Pudong New Area"), "", L.T("Shanghai"), "201206", L.T("Shanghai city"), "CN", L.T("Chen Gang"), "021-5080 2001", L.T("Main warehouse"), "DELIVERY"),
                            new("KS", L.T("East China Machinery Kunshan Plant"), L.T("66 Qianjin East Road, Kunshan Development Zone"), "", L.T("Suzhou"), "215300", L.T("Jiangsu Province"), "CN", L.T("Wu Tao"), "0512-5771 3300", L.T("Main warehouse"), "DELIVERY")],
                ShipToCode: "PD",
                BankAccounts: [new("ICBC", L.T("ICBC Shanghai Zhangjiang Branch"), "1001 2345 6789 0123 456", "", "ICBKCNBJSHI", "102290012345", L.T("Shanghai"), "CN", "")],
                PreferredBankAccountCode: "ICBC"),
            DefaultDimensions: [new(L.T("Department"), ValuePosting: "code-mandatory"), new(L.T("Project"), ValuePosting: "same-code")]));

        Card(gl, "Pacific Trading", new(Name2: "Pacific Trading Pte. Ltd.", SearchName: "PACIFIC TRADING", Address: "10 Anson Road #20-05", Address2: "International Plaza",
            City: "Singapore", PostCode: "079903", Country: "SG", PhoneNo: "+65 6221 3344", Email: "accounts@pacifictrading.sg", FaxNo: "+65 6221 3345",
            HomePage: "www.pacifictrading.sg", LanguageCode: "ENU", FormatRegion: "en-SG",
            Contacts: [new("CT000030", "Tan Wei Ming", "Purchasing Manager", "+65 6221 3346", "+65 9123 4567", "weiming.tan@pacifictrading.sg")],
            PrimaryContactNo: "CT000030",
            Customer: new(SalespersonPurchaserCode: "LN", ResponsibilityCenter: "SH", ServiceZoneCode: "OVERSEAS", DocumentSendingProfile: "EMAIL-PDF",
                PriceGroup: "EXPORT", DiscGroup: "STANDARD", InvoiceDiscCode: "C00020", PrepaymentPercent: 30, InvoiceCopies: 2, PaymentMethodCode: "TT",
                PartnerType: "company", PrintStatements: true, LastStatementNo: 6, LocationCode: L.T("Main warehouse"), ShippingAdvice: "complete", ShipmentMethodCode: "FOB",
                ShippingTime: "12D", BaseCalendarCode: "CN",
                Addresses: [new("JURONG", "Pacific Trading Jurong Warehouse", "21 Penjuru Lane", "", "Singapore", "609189", "", "SG", "Kumar Raj", "+65 6265 7788", "", "CIF")],
                ShipToCode: "JURONG",
                BankAccounts: [new("DBS", "DBS Bank Ltd", "003-912345-6", "", "DBSSSGSG", "7171", "Singapore", "SG", "USD")],
                PreferredBankAccountCode: "DBS"),
            DefaultDimensions: [new(L.T("Department"), ValuePosting: "code-mandatory")]));

        Card(gl, "Lakeside Engineering Inc.", new(Name2: "Lakeside Engineering, Inc.", SearchName: "LAKESIDE", Address: "1200 Lakeshore Drive", Address2: "Suite 400",
            City: "Chicago", PostCode: "60611", County: "IL", Country: "US", PhoneNo: "+1 312 555 0147", Email: "ap@lakeside-eng.com", HomePage: "www.lakeside-eng.com",
            LanguageCode: "ENU", FormatRegion: "en-US",
            Contacts: [new("CT000040", "Emily Carter", "AP Specialist", "+1 312 555 0148", "", "emily.carter@lakeside-eng.com"),
                       new("CT000050", "James Miller", "Project Director", "+1 312 555 0150", "+1 312 555 0190", "james.miller@lakeside-eng.com")],
            PrimaryContactNo: "CT000040",
            Customer: new(SalespersonPurchaserCode: "LN", ResponsibilityCenter: "SH", ServiceZoneCode: "OVERSEAS", DocumentSendingProfile: "EMAIL-PDF",
                PriceGroup: "EXPORT", InvoiceDiscCode: "C00030", InvoiceCopies: 1, PaymentMethodCode: "TT", PartnerType: "company", PrintStatements: true,
                LastStatementNo: 3, ShipmentMethodCode: "DAP", ShippingAgentCode: "DHL", ShippingAgentServiceCode: "EXP", ShippingTime: "5D", BaseCalendarCode: "US",
                BankAccounts: [new("CHASE", "JPMorgan Chase Bank, N.A.", "000123456789", "", "CHASUS33", "021000021", "Chicago", "US", "USD")],
                PreferredBankAccountCode: "CHASE")));

        Card(gl, L.T("Hangzhou Design Institute"), new(Name2: L.T("Hangzhou Architectural Design and Research Institute Co., Ltd."), SearchName: "HZSJY", Address: L.T("259 Wensan Road, Xihu District"), City: L.T("Hangzhou"), PostCode: "310012",
            County: L.T("Zhejiang Province"), Country: "CN", PhoneNo: "0571-8888 6666", Email: "caiwu@hzdesign.cn", HomePage: "www.hzdesign.cn", LanguageCode: "ZHS", FormatRegion: "zh-CN",
            Contacts: [new("CT000060", L.T("Zhao Min"), L.T("Finance supervisor"), "0571-8888 6601", "137 5800 1122", "zhao.min@hzdesign.cn")],
            PrimaryContactNo: "CT000060",
            Customer: new(SalespersonPurchaserCode: "ZW", ResponsibilityCenter: "HZ", ServiceZoneCode: "EAST", DocumentSendingProfile: "E-INVOICE",
                PriceGroup: "RETAIL", InvoiceDiscCode: "C00040", PricesIncludingVat: true, InvoiceCopies: 1, PaymentMethodCode: "BANK", PartnerType: "company",
                CashFlowPaymentTermsCode: L.T("30 days"), PrintStatements: false, ShipmentMethodCode: "PICKUP", BaseCalendarCode: "CN",
                BankAccounts: [new("CCB", L.T("China Construction Bank Hangzhou Wensan Branch"), "3305 0161 6235 0000 1234", "", "PCBCCNBJZJX", "105331000123", L.T("Hangzhou"), "CN", "")],
                PreferredBankAccountCode: "CCB")));

        Card(gl, L.T("Shanghai Steel Supply"), new(Name2: L.T("Shanghai Steel Supply Co., Ltd."), SearchName: "SHGC", Address: L.T("1588 Fujin Road, Baoshan District"), City: L.T("Shanghai"), PostCode: "201906",
            County: L.T("Shanghai city"), Country: "CN", PhoneNo: "021-5678 9000", MobilePhoneNo: "139 0177 6688", Email: "sales@shsteel.cn", FaxNo: "021-5678 9001",
            HomePage: "www.shsteel.cn", LanguageCode: "ZHS", FormatRegion: "zh-CN", Gln: "6909876000025",
            Contacts: [new("CT000070", L.T("Liu Qiang"), L.T("Sales manager"), "021-5678 9010", "139 0177 6688", "liu.qiang@shsteel.cn"),
                       new("CT000080", L.T("Sun Fang"), L.T("Accounts receivable accountant"), "021-5678 9020", "", "sun.fang@shsteel.cn")],
            PrimaryContactNo: "CT000070",
            Vendor: new(SalespersonPurchaserCode: "QJ", ResponsibilityCenter: "SH", InvoiceDiscCode: "V00010", PricesIncludingVat: false, PrepaymentPercent: 0,
                PartnerType: "company", PaymentMethodCode: "BANK", Priority: 1, BlockPaymentTolerance: false, LocationCode: L.T("Main warehouse"), ShipmentMethodCode: "DELIVERY",
                LeadTimeCalculation: "7D", BaseCalendarCode: "CN",
                Addresses: [new("BS", L.T("Shanghai Steel Supply Baoshan warehouse"), L.T("2288 Yunchuan Road, Baoshan District"), "", L.T("Shanghai"), "201908", L.T("Shanghai city"), "CN", L.T("Liu Qiang"), "021-5678 9030")],
                BankAccounts: [new("ABC", L.T("Agricultural Bank of China Shanghai Baoshan Branch"), "0338 0104 0001 234", "", "ABOCCNBJ", "103290033801", L.T("Shanghai"), "CN", "")],
                PreferredBankAccountCode: "ABC"),
            DefaultDimensions: [new(L.T("Department"), ValuePosting: "same-code")]));

        Card(gl, "Global Soft Ltd", new(Name2: "Global Soft Limited", SearchName: "GLOBAL SOFT", Address: "25 Old Broad Street", City: "London", PostCode: "EC2N 1HQ",
            Country: "GB", PhoneNo: "+44 20 7946 0321", Email: "billing@globalsoft.co.uk", HomePage: "www.globalsoft.co.uk", LanguageCode: "ENG", FormatRegion: "en-GB",
            EoriNumber: "GB123456789000",
            Contacts: [new("CT000090", "Oliver Smith", "Account Manager", "+44 20 7946 0322", "+44 7700 900123", "oliver.smith@globalsoft.co.uk")],
            PrimaryContactNo: "CT000090",
            Vendor: new(SalespersonPurchaserCode: "QJ", ResponsibilityCenter: "SH", InvoiceDiscCode: "V00020", PartnerType: "company", PaymentMethodCode: "TT",
                Priority: 2, CreditorNo: "GS-20931", BaseCalendarCode: "CN",
                BankAccounts: [new("NATWEST", "NatWest Bank plc", "31926819", "GB29 NWBK 6016 1331 9268 19", "NWBKGB2L", "60-16-13", "London", "GB", "")],
                PreferredBankAccountCode: "NATWEST")));

        Card(gl, "Global Freight Inc.", new(Name2: "Global Freight, Inc.", SearchName: "GLOBAL FREIGHT", Address: "455 Harbor Blvd", City: "Long Beach", PostCode: "90802",
            County: "CA", Country: "US", PhoneNo: "+1 562 555 0199", Email: "invoices@globalfreight.com", HomePage: "www.globalfreight.com", LanguageCode: "ENU", FormatRegion: "en-US",
            Contacts: [new("CT000100", "Carlos Diaz", "Billing Coordinator", "+1 562 555 0198", "", "carlos.diaz@globalfreight.com")],
            PrimaryContactNo: "CT000100",
            Vendor: new(SalespersonPurchaserCode: "ZM", ResponsibilityCenter: "SH", InvoiceDiscCode: "V00030", PartnerType: "company", PaymentMethodCode: "TT",
                Priority: 3, CreditorNo: "GF-88021", BaseCalendarCode: "US",
                Addresses: [new("LAX", "Global Freight LAX Office", "5757 W Century Blvd", "Suite 700", "Los Angeles", "90045", "CA", "US", "Carlos Diaz", "+1 310 555 0120")],
                BankAccounts: [new("WF", "Wells Fargo Bank, N.A.", "1234567890", "", "WFBIUS6S", "121000248", "San Francisco", "US", "USD")],
                PreferredBankAccountCode: "WF")));
    }

    // ---------- TH / VN / KH: one row per contact, plus the company's usual choices ----------
    record Row(string Name, string Address, string City, string PostCode, string County, string Phone, string Email, string Person, string Title,
        string Bank = "", string BankAccNo = "", string Swift = "", string Lang = "");

    record Defaults(string Lang, string Region, string Sales, string Purchaser, string Method, string Location, string Calendar, string Center, string Zone,
        string AgentCode, string AgentService, string BankCur);

    static void Rows(GlBook gl, Defaults d, params Row[] rows)
    {
        var n = 0;
        foreach (var r in rows)
        {
            var c = gl.M.Contacts.ScanAll().First(x => x.Name == r.Name);
            var person = gl.M.FiscalPositionById(c.FiscalPositionId)?.Code is "INDIVIDUAL" or "RES-IND";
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

    static void Thai(GlBook gl)
    {
        var m = gl.M;
        Person(m, "SK", "Somkiat Kittisak", "Sales Manager", "somkiat@siamtrading.co.th", "+66 81 900 1001");
        Person(m, "PN", "Pornthip Nakorn", "Purchasing Officer", "pornthip@siamtrading.co.th", "+66 81 900 1002");
        Method(m, "BANK", L.T("Bank transfer"), L.T("Bank account"), "Bangkok Bank");
        Method(m, "CHEQUE", L.T("Cheque"));
        Method(m, "PROMPTPAY", L.T("PromptPay instant transfer"));
        Agent(m, "KERRY", "Kerry Express", "https://th.kerryexpress.com", ("STD", "Standard", "1D"), ("COD", "Cash on Delivery", "2D"));
        Agent(m, "FLASH", "Flash Express", "https://www.flashexpress.co.th", ("STD", "Standard", "2D"));
        Put(m, "responsibility-centers", ("BKK", L.T("Bangkok head office")));
        Put(m, "service-zones", ("BKK", L.T("Bangkok and surroundings")), ("UPC", L.T("Other provinces")), ("OVERSEAS", L.T("Overseas")));
        Put(m, "base-calendars", ("TH", L.T("Thailand public holidays")));
        Rows(gl, new("THA", "th-TH", "SK", "PN", "BANK", L.T("Bangkok warehouse"), "TH", "BKK", "BKK", "KERRY", "STD", ""),
            new("Bangkok Retail Co., Ltd.", "999 Rama I Road, Pathum Wan", "Bangkok", "10330", "Bangkok", "+66 2 123 4501", "ap@bangkokretail.co.th",
                "Somchai Wongsakul", "Accounting Manager", "Kasikornbank", "012-3-45678-9", "KASITHBK"),
            new("Thai Fresh Market Co., Ltd.", "88 Phahonyothin Road, Chatuchak", "Bangkok", "10900", "Bangkok", "+66 2 123 4502", "finance@thaifresh.co.th",
                "Suda Kaewmanee", "Finance Officer", "Bangkok Bank", "101-2-34567-8", "BKKBTHBK"),
            new("Lion City Imports Pte. Ltd.", "51 Bras Basah Road #08-01", "Singapore", "189554", "", "+65 6333 1201", "ap@lioncityimports.sg",
                "Daniel Lim", "Procurement Lead", "OCBC Bank", "501-123456-001", "OCBCSGSG"),
            new("Siam Office Supply Co., Ltd.", "45 Sukhumvit Soi 21, Khlong Toei Nuea, Watthana", "Bangkok", "10110", "Bangkok", "+66 2 260 1101", "sales@siamoffice.co.th",
                "Niran Chaiyaporn", "Sales Manager", "Siam Commercial Bank", "403-1-23456-7", "SICOTHBK"),
            new("Chanthaburi Fruit Cooperative", "12 Moo 4, Tha Chang, Mueang Chanthaburi", "Chanthaburi", "22000", "Chanthaburi", "+66 39 311 222", "coop@chanfruit.or.th",
                "Prasit Boonmee", "Cooperative Secretary", "Krungthai Bank", "981-0-12345-6", "KRTHTHBK"),
            new("Krungthep Media Co., Ltd.", "200 Ratchadaphisek Road, Huai Khwang", "Bangkok", "10310", "Bangkok", "+66 2 641 5500", "billing@krungthepmedia.co.th",
                "Pimchanok Srisawat", "Account Executive", "Kasikornbank", "045-8-76543-2", "KASITHBK"),
            new("Speedy Logistics Co., Ltd.", "77 Bangna-Trad Road Km 5, Bang Phli", "Samut Prakan", "10540", "Samut Prakan", "+66 2 316 7700", "ar@speedylogistics.co.th",
                "Anan Thongdee", "AR Officer", "Bangkok Bank", "222-4-56789-0", "BKKBTHBK"),
            new("Rama Property Co., Ltd.", "1 Rama IV Road, Silom, Bang Rak", "Bangkok", "10500", "Bangkok", "+66 2 234 9000", "leasing@ramaproperty.co.th",
                "Kanya Phromma", "Leasing Manager", "Siam Commercial Bank", "111-2-33445-5", "SICOTHBK"),
            new("Sukhumvit Restaurant Co., Ltd.", "321 Sukhumvit Road, Khlong Tan Nuea", "Bangkok", "10110", "Bangkok", "+66 2 392 4455", "info@sukhumvitrestaurant.co.th",
                "Malee Suksan", "Owner"),
            new(L.T("Nok Srisuk (freelance translator)"), "59/12 Soi Ari 4, Phaya Thai", "Bangkok", "10400", "Bangkok", "+66 81 234 5678", "nok.srisuk@gmail.com",
                "", "", "Kasikornbank", "078-2-11223-3", "KASITHBK"),
            new("CloudSoft Pte. Ltd.", "8 Marina View #30-01, Asia Square Tower 1", "Singapore", "018960", "", "+65 6800 1234", "billing@cloudsoft.sg",
                "Rachel Ng", "Billing Specialist", "DBS Bank", "072-012345-6", "DBSSSGSG"));
    }

    static void Vietnam(GlBook gl)
    {
        var m = gl.M;
        Person(m, "NLH", "Nguyễn Lan Hương", "Trưởng phòng kinh doanh", "huong.nl@saigontrading.vn", "+84 90 800 1001");
        Person(m, "TVD", "Trần Văn Đức", "Nhân viên mua hàng", "duc.tv@saigontrading.vn", "+84 90 800 1002");
        Method(m, "BANK", L.T("Bank transfer (Chuyển khoản)"), L.T("Bank account"), "Vietcombank");
        Method(m, "CASH", L.T("Cash (Tiền mặt)"), L.T("Bank account"), L.T("Cash"));
        Agent(m, "GHN", "Giao Hàng Nhanh", "https://ghn.vn", ("STD", "Chuẩn", "2D"), ("EXP", "Nhanh", "1D"));
        Agent(m, "VNPOST", "Vietnam Post", "https://www.vnpost.vn", ("EMS", "EMS", "2D"));
        Put(m, "responsibility-centers", ("HCM", L.T("Ho Chi Minh City head office")));
        Put(m, "service-zones", ("SOUTH", L.T("South")), ("NORTH", L.T("North")), ("OVERSEAS", L.T("Overseas")));
        Put(m, "base-calendars", ("VN", L.T("Vietnam public holidays")));
        Rows(gl, new("VIT", "vi-VN", "NLH", "TVD", "BANK", L.T("Ho Chi Minh City warehouse"), "VN", "HCM", "SOUTH", "GHN", "STD", ""),
            new("Công ty TNHH Phú Thịnh", "123 Nguyễn Văn Linh, Phường Tân Phong, Quận 7", "Hồ Chí Minh", "700000", "TP. Hồ Chí Minh", "+84 28 3771 2345",
                "ketoan@phuthinh.vn", "Trần Thị Lan", "Kế toán trưởng", "Vietcombank", "0071001234567", "BFTVVNVX"),
            new("Phòng khám Tâm An", "45 Lê Lợi, Phường Bến Nghé, Quận 1", "Hồ Chí Minh", "700000", "TP. Hồ Chí Minh", "+84 28 3822 6789",
                "admin@tamanclinic.vn", "Lê Minh Tâm", "Giám đốc", "Techcombank", "19031234567012", "VTCBVNVX"),
            new("Tokyo Denki K.K.", "2-7-1 Marunouchi, Chiyoda-ku", "Tokyo", "100-0005", "Tokyo", "+81 3 1234 5678", "keiri@tokyodenki.co.jp",
                "Sato Hiroshi", "Purchasing Manager", "MUFG Bank", "1234567", "BOTKJPJT", "JPN"),
            new("Công ty TNHH Điện tử Minh Long", "56 Đường số 3, KCN Tân Tạo, Quận Bình Tân", "Hồ Chí Minh", "700000", "TP. Hồ Chí Minh", "+84 28 3754 1122",
                "sales@minhlong.com.vn", "Phạm Văn Hùng", "Trưởng phòng kinh doanh", "BIDV", "31410001234567", "BIDVVNVX"),
            new("Công ty CP Thép Hòa Bình", "KCN Phú Mỹ I, Thị xã Phú Mỹ", "Phú Mỹ", "790000", "Bà Rịa – Vũng Tàu", "+84 254 389 1234",
                "info@thephoabinh.vn", "Nguyễn Thị Hoa", "Kế toán", "VietinBank", "101010001234", "ICBVVNVX"),
            new("Công ty TNHH Thiết bị Y tế An Phát", "88 Cộng Hòa, Phường 4, Quận Tân Bình", "Hồ Chí Minh", "700000", "TP. Hồ Chí Minh", "+84 28 3811 5566",
                "sales@anphatmed.vn", "Võ Quốc Bảo", "Nhân viên kinh doanh", "ACB", "123456789", "ASCBVNVX"),
            new("Cửa hàng Văn phòng phẩm Hồng Hà", "25 Lý Thường Kiệt, Quận Hoàn Kiếm", "Hà Nội", "100000", "TP. Hà Nội", "+84 24 3825 1111",
                "hongha.vpp@gmail.com", "Đỗ Thu Hà", "Chủ cửa hàng"),
            new("Lion Consulting Pte. Ltd.", "1 Raffles Place #44-01", "Singapore", "048616", "", "+65 6510 8888", "finance@lionconsulting.sg",
                "Grace Tan", "Finance Manager", "United Overseas Bank", "451-301-234-5", "UOVBSGSG"),
            new(L.T("Nguyễn Văn An (freelance translator)"), "12 Hẻm 34 Võ Văn Tần, Quận 3", "Hồ Chí Minh", "700000", "TP. Hồ Chí Minh", "+84 90 123 4567",
                "an.nguyen.translate@gmail.com", "", "", "Vietcombank", "0011004567890", "BFTVVNVX"));
    }

    static void Cambodia(GlBook gl)
    {
        var m = gl.M;
        Person(m, "SV", "Sok Vichea", "Sales Manager", "vichea.sok@pptrading.com.kh", "+855 12 700 101");
        Person(m, "CR", "Chea Rithy", "Purchasing Officer", "rithy.chea@pptrading.com.kh", "+855 12 700 102");
        Method(m, "BANK", L.T("Bank transfer"), L.T("Bank account"), "ABA Bank");
        Method(m, "ABAPAY", L.T("ABA PAY QR"));
        Method(m, "CASH", L.T("Cash"));
        Agent(m, "JNT", "J&T Express Cambodia", "https://www.jtexpress.com.kh", ("STD", "Standard", "1D"));
        Agent(m, "CPOST", "Cambodia Post", "https://www.cambodiapost.post", ("EMS", "EMS", "2D"));
        Put(m, "responsibility-centers", ("PNH", L.T("Phnom Penh head office")));
        Put(m, "service-zones", ("PNH", L.T("Phnom Penh")), ("PROV", L.T("Provinces")), ("OVERSEAS", L.T("Overseas")));
        Put(m, "base-calendars", ("KH", L.T("Cambodia public holidays")));
        Rows(gl, new("KHM", "km-KH", "SV", "CR", "BANK", L.T("Phnom Penh warehouse"), "KH", "PNH", "PNH", "JNT", "STD", "USD"),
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
            new(L.T("Dara Chan (warehouse owner)"), "No. 45, Street 598, Sangkat Boeung Kak II, Khan Toul Kork", "Phnom Penh", "12152", "Phnom Penh", "+855 12 888 456",
                "dara.chan@gmail.com", "", "", "ABA Bank", "002 345 678", "ABAAKHPP"),
            new(L.T("Sophea Lim (consultant)"), "No. 9, Street 63, Sangkat Boeung Keng Kang I, Khan Chamkar Mon", "Phnom Penh", "12302", "Phnom Penh", "+855 17 222 333",
                "sophea.lim@gmail.com", "", "", "ABA Bank", "003 456 789", "ABAAKHPP"),
            new("Bangkok IT Services Co., Ltd.", "1000 Phahonyothin Road, Chatuchak", "Bangkok", "10900", "Bangkok", "+66 2 513 8000", "billing@bkkitservices.co.th",
                "Arthit Somboon", "Account Manager", "Siam Commercial Bank", "052-2-98765-4", "SICOTHBK"));
    }
}
