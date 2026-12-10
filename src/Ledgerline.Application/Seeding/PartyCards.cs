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
        Put(m, "countries", ("CN", "中国"), ("SG", "新加坡"), ("US", "美国"), ("GB", "英国"), ("TH", "泰国"), ("VN", "越南"), ("KH", "柬埔寨"), ("JP", "日本"));
        Put(m, "languages", ("ZHS", "中文（简体）"), ("ENU", "英语（美国）"), ("ENG", "英语（英国）"), ("THA", "泰语"), ("VIT", "越南语"), ("KHM", "高棉语"), ("JPN", "日语"));
        Put(m, "shipment-methods", ("EXW", "工厂交货"), ("FOB", "船上交货"), ("CIF", "成本、保险费加运费"), ("DAP", "目的地交货"), ("DDP", "完税后交货"),
            ("PICKUP", "客户自提"), ("DELIVERY", "送货上门"));
        Put(m, "customer-price-groups", ("RETAIL", "零售价"), ("WHOLESALE", "批发价"), ("EXPORT", "出口价"));
        Put(m, "customer-disc-groups", ("LARGE", "大客户折扣"), ("STANDARD", "标准折扣"));
        Put(m, "document-sending-profiles", ("EMAIL-PDF", "电子邮件发送 PDF"), ("PRINT", "打印后邮寄"), ("E-INVOICE", "电子发票平台"));
    }

    // ---------- DEMO (China) ----------
    static void Demo(GlBook gl)
    {
        var m = gl.M;
        Person(m, "ZW", "张伟", "销售经理", "zhang.wei@demo.cn", "138 0000 1001");
        Person(m, "LN", "李娜", "外贸业务员", "li.na@demo.cn", "138 0000 1002");
        Person(m, "QJ", "钱军", "采购经理", "qian.jun@demo.cn", "138 0000 1003");
        Person(m, "ZM", "周敏", "采购员", "zhou.min@demo.cn", "138 0000 1004");
        Method(m, "BANK", "银行转账", "银行账户", "工行");
        Method(m, "TT", "电汇（外币）", "银行账户", "中行美元户");
        Method(m, "ACCEPT", "银行承兑汇票");
        Method(m, "CASH", "现金");
        Agent(m, "SF", "顺丰速运", "https://www.sf-express.com", ("STD", "顺丰标快", "1D"), ("ECON", "顺丰特惠", "2D"));
        Agent(m, "DEPPON", "德邦物流", "https://www.deppon.com", ("LTL", "精准卡航（零担）", "3D"), ("FTL", "整车", "2D"));
        Agent(m, "DHL", "DHL 国际快递", "https://www.dhl.com", ("EXP", "Express Worldwide", "4D"), ("ECO", "Economy Select", "8D"));
        Put(m, "responsibility-centers", ("SH", "上海总部"), ("HZ", "杭州分公司"));
        Put(m, "service-zones", ("EAST", "华东"), ("NORTH", "华北"), ("OVERSEAS", "海外"));
        Put(m, "base-calendars", ("CN", "中国法定节假日"), ("US", "美国联邦假日"));

        Card(gl, "华东机械", new(Name2: "华东机械制造有限公司", SearchName: "HUADONG", Address: "浦东新区张江路 88 号", Address2: "3 号楼 5 层", City: "上海",
            PostCode: "201203", County: "上海市", Country: "CN", PhoneNo: "021-5080 1234", MobilePhoneNo: "138 1234 5678", Email: "ap@huadong-mach.cn",
            FaxNo: "021-5080 1235", HomePage: "www.huadong-mach.cn", LanguageCode: "ZHS", FormatRegion: "zh-CN", Gln: "6901234000017",
            Contacts: [new("CT000010", "王丽", "财务经理", "021-5080 1236", "139 1600 2233", "wang.li@huadong-mach.cn"),
                       new("CT000020", "陈刚", "采购主管", "021-5080 1237", "139 1600 4455", "chen.gang@huadong-mach.cn")],
            PrimaryContactNo: "CT000010",
            Customer: new(SalespersonPurchaserCode: "ZW", ResponsibilityCenter: "SH", ServiceZoneCode: "EAST", DocumentSendingProfile: "E-INVOICE",
                PriceGroup: "WHOLESALE", DiscGroup: "LARGE", AllowLineDisc: true, InvoiceDiscCode: "C00010", PricesIncludingVat: false, PrepaymentPercent: 0,
                InvoiceCopies: 1, CopySellToAddrToQteFrom: "company", PaymentMethodCode: "BANK", PartnerType: "company", CashFlowPaymentTermsCode: "30天",
                PrintStatements: true, LastStatementNo: 10, BlockPaymentTolerance: false, LocationCode: "主仓库", CombineShipments: true, Reserve: "optional",
                ShippingAdvice: "partial", ShipmentMethodCode: "DELIVERY", ShippingAgentCode: "DEPPON", ShippingAgentServiceCode: "LTL", ShippingTime: "2D",
                BaseCalendarCode: "CN",
                Addresses: [new("PD", "华东机械 浦东工厂", "浦东新区金海路 1000 号", "", "上海", "201206", "上海市", "CN", "陈刚", "021-5080 2001", "主仓库", "DELIVERY"),
                            new("KS", "华东机械 昆山工厂", "昆山开发区前进东路 66 号", "", "苏州", "215300", "江苏省", "CN", "吴涛", "0512-5771 3300", "主仓库", "DELIVERY")],
                ShipToCode: "PD",
                BankAccounts: [new("ICBC", "中国工商银行上海张江支行", "1001 2345 6789 0123 456", "", "ICBKCNBJSHI", "102290012345", "上海", "CN", "")],
                PreferredBankAccountCode: "ICBC"),
            DefaultDimensions: [new("部门", ValuePosting: "code-mandatory"), new("项目", ValuePosting: "same-code")]));

        Card(gl, "Pacific Trading", new(Name2: "Pacific Trading Pte. Ltd.", SearchName: "PACIFIC TRADING", Address: "10 Anson Road #20-05", Address2: "International Plaza",
            City: "Singapore", PostCode: "079903", Country: "SG", PhoneNo: "+65 6221 3344", Email: "accounts@pacifictrading.sg", FaxNo: "+65 6221 3345",
            HomePage: "www.pacifictrading.sg", LanguageCode: "ENU", FormatRegion: "en-SG",
            Contacts: [new("CT000030", "Tan Wei Ming", "Purchasing Manager", "+65 6221 3346", "+65 9123 4567", "weiming.tan@pacifictrading.sg")],
            PrimaryContactNo: "CT000030",
            Customer: new(SalespersonPurchaserCode: "LN", ResponsibilityCenter: "SH", ServiceZoneCode: "OVERSEAS", DocumentSendingProfile: "EMAIL-PDF",
                PriceGroup: "EXPORT", DiscGroup: "STANDARD", InvoiceDiscCode: "C00020", PrepaymentPercent: 30, InvoiceCopies: 2, PaymentMethodCode: "TT",
                PartnerType: "company", PrintStatements: true, LastStatementNo: 6, LocationCode: "主仓库", ShippingAdvice: "complete", ShipmentMethodCode: "FOB",
                ShippingTime: "12D", BaseCalendarCode: "CN",
                Addresses: [new("JURONG", "Pacific Trading Jurong Warehouse", "21 Penjuru Lane", "", "Singapore", "609189", "", "SG", "Kumar Raj", "+65 6265 7788", "", "CIF")],
                ShipToCode: "JURONG",
                BankAccounts: [new("DBS", "DBS Bank Ltd", "003-912345-6", "", "DBSSSGSG", "7171", "Singapore", "SG", "USD")],
                PreferredBankAccountCode: "DBS"),
            DefaultDimensions: [new("部门", ValuePosting: "code-mandatory")]));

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

        Card(gl, "杭州设计院", new(Name2: "杭州建筑设计研究院有限公司", SearchName: "HZSJY", Address: "西湖区文三路 259 号", City: "杭州", PostCode: "310012",
            County: "浙江省", Country: "CN", PhoneNo: "0571-8888 6666", Email: "caiwu@hzdesign.cn", HomePage: "www.hzdesign.cn", LanguageCode: "ZHS", FormatRegion: "zh-CN",
            Contacts: [new("CT000060", "赵敏", "财务主管", "0571-8888 6601", "137 5800 1122", "zhao.min@hzdesign.cn")],
            PrimaryContactNo: "CT000060",
            Customer: new(SalespersonPurchaserCode: "ZW", ResponsibilityCenter: "HZ", ServiceZoneCode: "EAST", DocumentSendingProfile: "E-INVOICE",
                PriceGroup: "RETAIL", InvoiceDiscCode: "C00040", PricesIncludingVat: true, InvoiceCopies: 1, PaymentMethodCode: "BANK", PartnerType: "company",
                CashFlowPaymentTermsCode: "30天", PrintStatements: false, ShipmentMethodCode: "PICKUP", BaseCalendarCode: "CN",
                BankAccounts: [new("CCB", "中国建设银行杭州文三支行", "3305 0161 6235 0000 1234", "", "PCBCCNBJZJX", "105331000123", "杭州", "CN", "")],
                PreferredBankAccountCode: "CCB")));

        Card(gl, "上海钢材供应", new(Name2: "上海钢材供应有限公司", SearchName: "SHGC", Address: "宝山区富锦路 1588 号", City: "上海", PostCode: "201906",
            County: "上海市", Country: "CN", PhoneNo: "021-5678 9000", MobilePhoneNo: "139 0177 6688", Email: "sales@shsteel.cn", FaxNo: "021-5678 9001",
            HomePage: "www.shsteel.cn", LanguageCode: "ZHS", FormatRegion: "zh-CN", Gln: "6909876000025",
            Contacts: [new("CT000070", "刘强", "销售经理", "021-5678 9010", "139 0177 6688", "liu.qiang@shsteel.cn"),
                       new("CT000080", "孙芳", "应收会计", "021-5678 9020", "", "sun.fang@shsteel.cn")],
            PrimaryContactNo: "CT000070",
            Vendor: new(SalespersonPurchaserCode: "QJ", ResponsibilityCenter: "SH", InvoiceDiscCode: "V00010", PricesIncludingVat: false, PrepaymentPercent: 0,
                PartnerType: "company", PaymentMethodCode: "BANK", Priority: 1, BlockPaymentTolerance: false, LocationCode: "主仓库", ShipmentMethodCode: "DELIVERY",
                LeadTimeCalculation: "7D", BaseCalendarCode: "CN",
                Addresses: [new("BS", "上海钢材供应 宝山仓库", "宝山区蕰川路 2288 号", "", "上海", "201908", "上海市", "CN", "刘强", "021-5678 9030")],
                BankAccounts: [new("ABC", "中国农业银行上海宝山支行", "0338 0104 0001 234", "", "ABOCCNBJ", "103290033801", "上海", "CN", "")],
                PreferredBankAccountCode: "ABC"),
            DefaultDimensions: [new("部门", ValuePosting: "same-code")]));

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
        Method(m, "BANK", "银行转账", "银行账户", "Bangkok Bank");
        Method(m, "CHEQUE", "支票");
        Method(m, "PROMPTPAY", "PromptPay 即时转账");
        Agent(m, "KERRY", "Kerry Express", "https://th.kerryexpress.com", ("STD", "Standard", "1D"), ("COD", "Cash on Delivery", "2D"));
        Agent(m, "FLASH", "Flash Express", "https://www.flashexpress.co.th", ("STD", "Standard", "2D"));
        Put(m, "responsibility-centers", ("BKK", "曼谷总部"));
        Put(m, "service-zones", ("BKK", "曼谷及周边"), ("UPC", "外府"), ("OVERSEAS", "海外"));
        Put(m, "base-calendars", ("TH", "泰国公众假日"));
        Rows(gl, new("THA", "th-TH", "SK", "PN", "BANK", "曼谷仓", "TH", "BKK", "BKK", "KERRY", "STD", ""),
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
            new("Nok Srisuk（自由译者）", "59/12 Soi Ari 4, Phaya Thai", "Bangkok", "10400", "Bangkok", "+66 81 234 5678", "nok.srisuk@gmail.com",
                "", "", "Kasikornbank", "078-2-11223-3", "KASITHBK"),
            new("CloudSoft Pte. Ltd.", "8 Marina View #30-01, Asia Square Tower 1", "Singapore", "018960", "", "+65 6800 1234", "billing@cloudsoft.sg",
                "Rachel Ng", "Billing Specialist", "DBS Bank", "072-012345-6", "DBSSSGSG"));
    }

    static void Vietnam(GlBook gl)
    {
        var m = gl.M;
        Person(m, "NLH", "Nguyễn Lan Hương", "Trưởng phòng kinh doanh", "huong.nl@saigontrading.vn", "+84 90 800 1001");
        Person(m, "TVD", "Trần Văn Đức", "Nhân viên mua hàng", "duc.tv@saigontrading.vn", "+84 90 800 1002");
        Method(m, "BANK", "银行转账（Chuyển khoản）", "银行账户", "Vietcombank");
        Method(m, "CASH", "现金（Tiền mặt）", "银行账户", "现金");
        Agent(m, "GHN", "Giao Hàng Nhanh", "https://ghn.vn", ("STD", "Chuẩn", "2D"), ("EXP", "Nhanh", "1D"));
        Agent(m, "VNPOST", "Vietnam Post", "https://www.vnpost.vn", ("EMS", "EMS", "2D"));
        Put(m, "responsibility-centers", ("HCM", "胡志明市总部"));
        Put(m, "service-zones", ("SOUTH", "南部"), ("NORTH", "北部"), ("OVERSEAS", "海外"));
        Put(m, "base-calendars", ("VN", "越南公众假日"));
        Rows(gl, new("VIT", "vi-VN", "NLH", "TVD", "BANK", "胡志明仓", "VN", "HCM", "SOUTH", "GHN", "STD", ""),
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
            new("Nguyễn Văn An（自由译者）", "12 Hẻm 34 Võ Văn Tần, Quận 3", "Hồ Chí Minh", "700000", "TP. Hồ Chí Minh", "+84 90 123 4567",
                "an.nguyen.translate@gmail.com", "", "", "Vietcombank", "0011004567890", "BFTVVNVX"));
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
