using Ledgerline.Domain.Reporting;

namespace Ledgerline.Domain.GeneralLedger;

// The rest of BC's Customer Card / Vendor Card: address and contact, invoicing, payments, shipping / receiving, and the
// related lists (ship-to / order addresses, bank accounts, contact persons, default dimension rules).
// These fields are stored and shown; posting does not read them yet (blocked, bill-to / pay-to, payment method,
// prices including VAT, prepayment %, value posting rules and so on change nothing in this step).

/// 冻结 (Blocked). Customers: 发货 / 开票 / 全部; vendors: 付款 / 全部.
public enum PartyBlocked { None, Ship, Invoice, Payment, All }

/// 维度值过账 (Value Posting) of a default dimension.
public enum DimValuePosting { None, CodeMandatory, SameCode, NoCode }

/// 预留 (Reserve).
public enum ReserveMode { Never, Optional, Always }

/// 发货通知 (Shipping Advice): ship what is available, or only the whole order.
public enum ShippingAdvice { Partial, Complete }

/// 合作伙伴类型 (Partner Type), used by direct debit / SEPA formats.
public enum PartnerType { None, Company, Person }

/// 从何处复制销售地址到报价单 (Copy Sell-to Addr. to Qte From).
public enum CopySellToAddr { Company, Person }

public static class PartyCardText
{
    public static string Text(this PartyBlocked b) => b switch
    {
        PartyBlocked.Ship => L.T("Shipping"), PartyBlocked.Invoice => L.T("Invoicing"), PartyBlocked.Payment => L.T("Payment"), PartyBlocked.All => L.T("All"), _ => ""
    };
    public static string Text(this DimValuePosting v) => v switch
    {
        DimValuePosting.CodeMandatory => L.T("Code must be present"), DimValuePosting.SameCode => L.T("Same code"), DimValuePosting.NoCode => L.T("No code"), _ => ""
    };
    public static string Text(this ReserveMode r) => r switch { ReserveMode.Optional => L.T("Optional"), ReserveMode.Always => L.T("Always"), _ => L.T("Never") };
    public static string Text(this ShippingAdvice s) => s == ShippingAdvice.Complete ? L.T("Full") : L.T("Partial");
    public static string Text(this PartnerType p) => p switch { PartnerType.Company => L.T("Company"), PartnerType.Person => L.T("Person"), _ => "" };
    public static string Text(this CopySellToAddr c) => c == CopySellToAddr.Person ? L.T("Person") : L.T("Company");

    public static PartyBlocked Blocked(string s, bool customer)
    {
        var b = L.Norm(s) switch
        {
            "" or "none" => PartyBlocked.None, "ship" or "Shipping" => PartyBlocked.Ship, "invoice" or "Invoicing" => PartyBlocked.Invoice,
            "payment" or "Payment" => PartyBlocked.Payment, "all" or "All" => PartyBlocked.All,
            _ => throw new ArgumentException(L.T("Unknown block: {0} ({1})", s, (customer ? "ship / invoice / all" : "payment / all")))
        };
        if (customer && b == PartyBlocked.Payment) throw new ArgumentException(L.T("A customer can only be blocked for Shipping / Invoicing / All"));
        if (!customer && b is PartyBlocked.Ship or PartyBlocked.Invoice) throw new ArgumentException(L.T("A vendor can only be blocked for Payment / All"));
        return b;
    }
    public static DimValuePosting ValuePosting(string s) => L.Norm(s) switch
    {
        "" or "none" => DimValuePosting.None, "code-mandatory" or "Code must be present" => DimValuePosting.CodeMandatory,
        "same-code" or "Same code" => DimValuePosting.SameCode, "no-code" or "No code" => DimValuePosting.NoCode,
        _ => throw new ArgumentException(L.T("Unknown dimension value posting: {0} (code-mandatory / same-code / no-code)", s))
    };
    public static ReserveMode Reserve(string s) => L.Norm(s) switch
    {
        "never" or "Never" => ReserveMode.Never, "optional" or "Optional" => ReserveMode.Optional, "always" or "Always" => ReserveMode.Always,
        _ => throw new ArgumentException(L.T("Unknown reservation: {0} (never / optional / always)", s))
    };
    public static ShippingAdvice Advice(string s) => L.Norm(s) switch
    {
        "partial" or "Partial" => ShippingAdvice.Partial, "complete" or "Full" => ShippingAdvice.Complete,
        _ => throw new ArgumentException(L.T("Unknown shipping advice: {0} (partial / complete)", s))
    };
    public static PartnerType Partner(string s) => L.Norm(s) switch
    {
        "" or "none" => PartnerType.None, "company" or "Company" => PartnerType.Company, "person" or "Person" => PartnerType.Person,
        _ => throw new ArgumentException(L.T("Unknown partner type: {0} (company / person)", s))
    };
    public static CopySellToAddr CopyFrom(string s) => L.Norm(s) switch
    {
        "company" or "Company" => CopySellToAddr.Company, "person" or "Person" => CopySellToAddr.Person,
        _ => throw new ArgumentException(L.T("Unknown copy sell-to address option: {0} (company / person)", s))
    };
}

/// 收货地址 (Ship-to Address) of a customer, or 订单地址 (Order Address) of a vendor.
public class PartyAddress
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string Address { get; set; } = "";
    public string Address2 { get; set; } = "";
    public string City { get; set; } = "";
    public string PostCode { get; set; } = "";
    public string County { get; set; } = "";
    public string Country { get; set; } = "";
    public string Contact { get; set; } = "";
    public string Phone { get; set; } = "";
    /// Ship-to only: 仓库代码 (Location Code) and 运输方式 (Shipment Method Code) for orders shipped there.
    public string LocationCode { get; set; } = "";
    public string ShipmentMethod { get; set; } = "";
}

/// 客户银行账户 / 供应商银行账户 (Customer / Vendor Bank Account).
public class PartyBankAccount
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string BankAccountNo { get; set; } = "";
    public string Iban { get; set; } = "";
    public string SwiftCode { get; set; } = "";
    public string BankBranchNo { get; set; } = "";
    public string City { get; set; } = "";
    public string Country { get; set; } = "";
    public string Currency { get; set; } = "";
}

/// 联系人 (Contact person of a company contact).
public class PartyPerson
{
    public string No { get; set; } = "";
    public string Name { get; set; } = "";
    public string JobTitle { get; set; } = "";
    public string Phone { get; set; } = "";
    public string Mobile { get; set; } = "";
    public string Email { get; set; } = "";
}

/// 默认维度的维度值过账规则 (the value itself is the contact's default dimension, Gl.ContactDims).
public class PartyDimRule
{
    /// 部门 or 项目.
    public string Dimension { get; set; } = "";
    public DimValuePosting ValuePosting { get; set; }
}

/// One side of a contact: the customer card or the vendor card. Fields that only one side has stay empty on the other.
public class PartySide
{
    /// 编号 (No.): C00010, ... / V00010, ...
    public string No { get; set; } = "";
    public PartyBlocked Blocked { get; set; }
    /// 销售员代码 / 采购员代码 (Salesperson / Purchaser Code).
    public string PersonCode { get; set; } = "";
    public string ResponsibilityCenter { get; set; } = "";
    /// 账单客户编号 / 付款供应商编号 (Bill-to Customer No. / Pay-to Vendor No.).
    public string BillPayToNo { get; set; } = "";
    public bool PricesIncludingVat { get; set; }
    public decimal PrepaymentPct { get; set; }
    public string PaymentMethod { get; set; } = "";
    public PartnerType PartnerType { get; set; }
    public bool BlockPaymentTolerance { get; set; }
    public string PreferredBankAccount { get; set; } = "";
    public string LocationCode { get; set; } = "";
    public string ShipmentMethod { get; set; } = "";
    public string BaseCalendar { get; set; } = "";
    /// 发票折扣代码 (Invoice Disc. Code).
    public string InvoiceDiscCode { get; set; } = "";
    // ---------- customer only ----------
    public string ServiceZone { get; set; } = "";
    public string DocSendingProfile { get; set; } = "";
    public string PriceGroup { get; set; } = "";
    public string DiscGroup { get; set; } = "";
    public bool AllowLineDisc { get; set; } = true;
    public int InvoiceCopies { get; set; }
    public CopySellToAddr CopySellToAddr { get; set; }
    public string CashFlowPaymentTerms { get; set; } = "";
    public bool PrintStatements { get; set; }
    public int LastStatementNo { get; set; }
    public string ShipToCode { get; set; } = "";
    public bool CombineShipments { get; set; }
    public ReserveMode Reserve { get; set; } = ReserveMode.Optional;
    public ShippingAdvice ShippingAdvice { get; set; }
    public string ShippingAgent { get; set; } = "";
    public string ShippingAgentService { get; set; } = "";
    /// 运输时间 (Shipping Time), a date formula (2D, 1W).
    public string ShippingTime { get; set; } = "";
    // ---------- vendor only ----------
    public int Priority { get; set; }
    /// 债权人编号 (Creditor No.).
    public string CreditorNo { get; set; } = "";
    /// 提前期计算 (Lead Time Calculation), a date formula.
    public string LeadTime { get; set; } = "";
    /// 收货地址 (customer) or 订单地址 (vendor).
    public List<PartyAddress> Addresses { get; set; } = new();
    public List<PartyBankAccount> BankAccounts { get; set; } = new();
}

// ---------- lookup tables (starter data per company) ----------

/// 销售员/采购员 (Salesperson/Purchaser).
public class Salesperson : IMasterEntity
{
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string JobTitle { get; set; } = "";
    public string Email { get; set; } = "";
    public string Phone { get; set; } = "";
}

/// 付款方式 (Payment Method): the balancing account is shown only.
public class PaymentMethod : IMasterEntity
{
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string Description { get; set; } = "";
    /// 对方科目类型 (Bal. Account Type): 总账科目 / 银行账户, or blank.
    public string BalAccountType { get; set; } = "";
    public string BalAccountNo { get; set; } = "";
    public bool DirectDebit { get; set; }
}

/// 承运商 (Shipping Agent) and its services.
public class ShippingAgent : IMasterEntity
{
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string Url { get; set; } = "";
    public List<AgentService> Services { get; set; } = new();
}

public class AgentService
{
    public string Code { get; set; } = "";
    public string Description { get; set; } = "";
    public string ShippingTime { get; set; } = "";
}

// ---------- requests ----------

/// Card fields of a customer / vendor (null = unchanged; "" clears a code). Lists replace the whole list when given.
public record PartyCardReq(string? Name2 = null, string? SearchName = null, string? Address = null, string? Address2 = null, string? City = null,
    string? PostCode = null, string? County = null, string? Country = null, string? PhoneNo = null, string? MobilePhoneNo = null, string? Email = null,
    string? FaxNo = null, string? HomePage = null, string? LanguageCode = null, string? FormatRegion = null, string? PrimaryContactNo = null,
    string? EoriNumber = null, string? Gln = null, bool? PrivacyBlocked = null,
    PartySideReq? Customer = null, PartySideReq? Vendor = null, List<PartyPersonReq>? Contacts = null, List<DefaultDimReq>? DefaultDimensions = null);

public record PartySideReq(string? No = null, string? Blocked = null, string? SalespersonPurchaserCode = null, string? ResponsibilityCenter = null,
    string? BillPayToNo = null, bool? PricesIncludingVat = null, decimal? PrepaymentPercent = null, string? PaymentMethodCode = null,
    string? PartnerType = null, bool? BlockPaymentTolerance = null, string? PreferredBankAccountCode = null, string? LocationCode = null,
    string? ShipmentMethodCode = null, string? BaseCalendarCode = null, string? InvoiceDiscCode = null,
    string? ServiceZoneCode = null, string? DocumentSendingProfile = null, string? PriceGroup = null, string? DiscGroup = null,
    bool? AllowLineDisc = null, int? InvoiceCopies = null, string? CopySellToAddrToQteFrom = null, string? CashFlowPaymentTermsCode = null,
    bool? PrintStatements = null, int? LastStatementNo = null, string? ShipToCode = null, bool? CombineShipments = null, string? Reserve = null,
    string? ShippingAdvice = null, string? ShippingAgentCode = null, string? ShippingAgentServiceCode = null, string? ShippingTime = null,
    int? Priority = null, string? CreditorNo = null, string? LeadTimeCalculation = null,
    List<PartyAddressReq>? Addresses = null, List<PartyBankAccountReq>? BankAccounts = null);

public record PartyAddressReq(string Code, string? Name = null, string? Address = null, string? Address2 = null, string? City = null, string? PostCode = null,
    string? County = null, string? Country = null, string? Contact = null, string? PhoneNo = null, string? LocationCode = null, string? ShipmentMethodCode = null);
public record PartyBankAccountReq(string Code, string? Name = null, string? BankAccountNo = null, string? Iban = null, string? SwiftCode = null,
    string? BankBranchNo = null, string? City = null, string? Country = null, string? CurrencyCode = null);
public record PartyPersonReq(string No, string Name, string? JobTitle = null, string? PhoneNo = null, string? MobilePhoneNo = null, string? Email = null);
/// dimension: 部门 / 项目 (or dept / project); value: the default value (blank clears); valuePosting: code-mandatory / same-code / no-code / "".
public record DefaultDimReq(string Dimension, string? Value = null, string? ValuePosting = null);

/// One row of a lookup table. Which fields count depends on the table.
public record LookupReq(string? Description = null, string? JobTitle = null, string? Email = null, string? PhoneNo = null, string? BalAccountType = null,
    string? BalAccountNo = null, bool? DirectDebit = null, string? Url = null, List<AgentServiceReq>? Services = null);
public record AgentServiceReq(string Code, string? Description = null, string? ShippingTime = null);

/// Writes the card fields and the lookup tables (shared by the API and the starter data).
public static class PartyCardOps
{
    /// Lookup tables by their API name; the simple ones are code + description.
    public static readonly string[] Tables =
    [
        "salespeople", "payment-methods", "shipment-methods", "shipping-agents", "customer-price-groups", "customer-disc-groups",
        "responsibility-centers", "languages", "countries", "service-zones", "document-sending-profiles", "base-calendars"
    ];

    public static List<GroupCode>? Simple(BcMaster m, string table) => table switch
    {
        "shipment-methods" => m.ShipmentMethods, "customer-price-groups" => m.CustomerPriceGroups, "customer-disc-groups" => m.CustomerDiscGroups,
        "responsibility-centers" => m.ResponsibilityCenters, "languages" => m.Languages, "countries" => m.Countries,
        "service-zones" => m.ServiceZones, "document-sending-profiles" => m.DocSendingProfiles, "base-calendars" => m.BaseCalendars,
        _ => null
    };

    public static object PutLookup(BcMaster m, string table, string code, LookupReq r)
    {
        if (string.IsNullOrWhiteSpace(code)) throw new ArgumentException(L.T("Code mandatory"));
        switch (table)
        {
            case "salespeople":
                var s = m.Salespeople.FirstOrDefault(x => x.Code == code);
                if (s == null) m.Salespeople.Add(s = new Salesperson { Id = m.NextId(), Code = code });
                if (r.Description != null) s.Name = r.Description;
                if (r.JobTitle != null) s.JobTitle = r.JobTitle;
                if (r.Email != null) s.Email = r.Email;
                if (r.PhoneNo != null) s.Phone = r.PhoneNo;
                return s;
            case "payment-methods":
                var p = m.PaymentMethods.FirstOrDefault(x => x.Code == code);
                if (p == null) m.PaymentMethods.Add(p = new PaymentMethod { Id = m.NextId(), Code = code });
                if (r.Description != null) p.Description = r.Description;
                if (r.BalAccountType != null)
                    p.BalAccountType = L.Norm(r.BalAccountType) switch
                    {
                        "" => "", "gl-account" or "G/L account" => L.T("G/L account"), "bank-account" or "Bank account" => L.T("Bank account"),
                        _ => throw new ArgumentException(L.T("Unknown balancing account type: {0} (gl-account / bank-account)", r.BalAccountType))
                    };
                if (r.BalAccountNo != null) p.BalAccountNo = r.BalAccountNo;
                if (r.DirectDebit is { } dd) p.DirectDebit = dd;
                return p;
            case "shipping-agents":
                var a = m.ShippingAgents.FirstOrDefault(x => x.Code == code);
                if (a == null) m.ShippingAgents.Add(a = new ShippingAgent { Id = m.NextId(), Code = code });
                if (r.Description != null) a.Name = r.Description;
                if (r.Url != null) a.Url = r.Url;
                if (r.Services != null)
                    a.Services = r.Services.Select(x => new AgentService { Code = x.Code, Description = x.Description ?? "", ShippingTime = x.ShippingTime ?? "" }).ToList();
                return a;
        }
        var list = Simple(m, table) ?? throw new ArgumentException(L.T("No such setup table: {0} ({1})", table, string.Join(" / ", Tables)));
        var g = list.FirstOrDefault(x => x.Code == code);
        if (g == null) list.Add(g = new GroupCode { Id = m.NextId(), Code = code });
        if (r.Description != null) g.Description = r.Description;
        return g;
    }

    static string Code<T>(string? v, List<T> list, Func<T, string> code, string what, string current)
    {
        if (v == null) return current;
        if (v != "" && list.All(x => code(x) != v)) throw new ArgumentException(L.T("{0} not found: {1}", what, v));
        return v;
    }

    static string Gc(string? v, List<GroupCode> list, string what, string current) => Code(v, list, x => x.Code, what, current);

    public static Contact SetCard(GlBook gl, Contact c, PartyCardReq r)
    {
        var m = gl.M;
        // 维度规则 (模块功能开关) first, before anything changes: a default dimension value or a value-posting rule.
        if ((r.DefaultDimensions ?? []).Any(d => !string.IsNullOrEmpty(d.Value) || d.ValuePosting != null))
            m.RequireModuleFeature(ModuleFeature.DimensionRules, L.T("Customer/vendor {0} cannot have default dimensions", c.Name));
        // 1. Common fields: names, address, communication, tax identifiers.
        if (r.Name2 != null) c.Name2 = r.Name2;
        if (r.SearchName != null) c.SearchName = r.SearchName;
        if (r.Address != null) c.Address = r.Address;
        if (r.Address2 != null) c.Address2 = r.Address2;
        if (r.City != null) c.City = r.City;
        if (r.PostCode != null) c.PostCode = r.PostCode;
        if (r.County != null) c.County = r.County;
        if (r.Country != null) { m.Log(L.T("Customer/vendor"), c.Name, L.T("Country"), c.Country == "" ? null : c.Country, r.Country); c.Country = Gc(r.Country, m.Countries, L.T("Country/region"), c.Country); }
        if (r.PhoneNo != null) c.Phone = r.PhoneNo;
        if (r.MobilePhoneNo != null) c.Mobile = r.MobilePhoneNo;
        if (r.Email != null) c.Email = r.Email;
        if (r.FaxNo != null) c.Fax = r.FaxNo;
        if (r.HomePage != null) c.HomePage = r.HomePage;
        c.Language = Gc(r.LanguageCode, m.Languages, L.T("Language"), c.Language);
        if (r.FormatRegion != null) c.FormatRegion = r.FormatRegion;
        if (r.EoriNumber != null) c.Eori = r.EoriNumber;
        if (r.Gln != null) c.Gln = r.Gln;
        if (r.PrivacyBlocked is { } pb) { m.Log(L.T("Customer/vendor"), c.Name, L.T("Privacy blocked"), c.PrivacyBlocked ? L.T("Yes") : L.T("No"), pb ? L.T("Yes") : L.T("No")); c.PrivacyBlocked = pb; }
        // 2. Contact persons, then the primary one (must be one of them).
        if (r.Contacts != null)
            c.People = r.Contacts.Select(x => new PartyPerson { No = x.No, Name = x.Name, JobTitle = x.JobTitle ?? "", Phone = x.PhoneNo ?? "", Mobile = x.MobilePhoneNo ?? "", Email = x.Email ?? "" }).ToList();
        if (r.PrimaryContactNo != null)
        {
            if (r.PrimaryContactNo != "" && c.People.All(x => x.No != r.PrimaryContactNo)) throw new ArgumentException(L.T("{0} has no contact {1}", c.Name, r.PrimaryContactNo));
            c.PrimaryContactNo = r.PrimaryContactNo;
        }
        // 3. Each side's card.
        if (r.Customer != null) { if (!c.IsCustomer) throw new ArgumentException(L.T("{0} is not a customer", c.Name)); SetSide(m, c, c.Cust, r.Customer, true); }
        if (r.Vendor != null) { if (!c.IsVendor) throw new ArgumentException(L.T("{0} is not a vendor", c.Name)); SetSide(m, c, c.Vend, r.Vendor, false); }
        // 4. Default dimensions: the value is the contact's default dimension; the rule is kept on the card.
        foreach (var d in r.DefaultDimensions ?? [])
        {
            var dim = L.Norm(d.Dimension) switch { "Department" or "dept" or "DEPT" => L.T("Department"), "Project" or "project" or "PROJECT" => L.T("Project"), _ => throw new ArgumentException(L.T("Unknown dimension: {0} (department / project)", d.Dimension)) };
            if (d.Value != null)
            {
                var cur = gl.ContactDims.Get(c.Id);
                var v = d.Value == "" ? null : d.Value;
                m.Log(L.T("Default dimensions"), L.T("Customer/vendor {0}", c.Name), dim, L.Norm(dim) == "Department" ? cur.Dept : cur.Project, v);
                gl.ContactDims.Set(c.Id, L.Norm(dim) == "Department" ? (v, cur.Project) : (cur.Dept, v));
            }
            if (d.ValuePosting != null)
            {
                var rule = c.DimRules.FirstOrDefault(x => x.Dimension == dim);
                if (rule == null) c.DimRules.Add(rule = new PartyDimRule { Dimension = dim });
                rule.ValuePosting = PartyCardText.ValuePosting(d.ValuePosting);
            }
        }
        c.LastModified = (m.Clock ?? DateTime.UtcNow).Date;
        return c;
    }

    static void SetSide(BcMaster m, Contact c, PartySide s, PartySideReq r, bool cust)
    {
        var who = cust ? L.T("Customer") : L.T("Vendor");
        if (r.No != null)
        {
            if (r.No == "") throw new ArgumentException(L.T("No. cannot be empty"));
            if (m.Contacts.ScanAll().Any(x => x != c && (cust ? x.Cust.No : x.Vend.No) == r.No)) throw new ArgumentException(L.T("{0} no. {1} already exists", who, r.No));
            s.No = r.No;
        }
        if (r.Blocked != null)
        {
            var b = PartyCardText.Blocked(r.Blocked, cust);
            m.Log(L.T("Customer/vendor"), c.Name, L.T("{0} blocked", who), s.Blocked == PartyBlocked.None ? null : s.Blocked.Text(), b == PartyBlocked.None ? null : b.Text());
            s.Blocked = b;
        }
        s.PersonCode = Code(r.SalespersonPurchaserCode, m.Salespeople, x => x.Code, cust ? L.T("Salesperson") : L.T("Purchaser"), s.PersonCode);
        s.ResponsibilityCenter = Gc(r.ResponsibilityCenter, m.ResponsibilityCenters, L.T("Responsibility center"), s.ResponsibilityCenter);
        if (r.BillPayToNo != null)
        {
            if (r.BillPayToNo != "" && m.Contacts.ScanAll().All(x => (cust ? x.Cust.No : x.Vend.No) != r.BillPayToNo)) throw new ArgumentException(L.T("{0} no. not found: {1}", who, r.BillPayToNo));
            s.BillPayToNo = r.BillPayToNo;
        }
        if (r.PricesIncludingVat is { } piv) s.PricesIncludingVat = piv;
        if (r.PrepaymentPercent is { } pp) s.PrepaymentPct = pp is < 0 or > 100 ? throw new ArgumentException(L.T("Prepayment % must be between 0 and 100")) : pp;
        s.PaymentMethod = Code(r.PaymentMethodCode, m.PaymentMethods, x => x.Code, L.T("Payment method"), s.PaymentMethod);
        if (r.PartnerType != null) s.PartnerType = PartyCardText.Partner(r.PartnerType);
        if (r.BlockPaymentTolerance is { } bpt) s.BlockPaymentTolerance = bpt;
        // 1. Bank accounts first: the preferred one must be among them.
        if (r.BankAccounts != null)
            s.BankAccounts = r.BankAccounts.Select(x => new PartyBankAccount
            {
                Code = x.Code, Name = x.Name ?? "", BankAccountNo = x.BankAccountNo ?? "", Iban = x.Iban ?? "", SwiftCode = x.SwiftCode ?? "",
                BankBranchNo = x.BankBranchNo ?? "", City = x.City ?? "", Country = Gc(x.Country, m.Countries, L.T("Country/region"), ""),
                Currency = x.CurrencyCode is null or "" ? "" : m.Currencies.Any(k => k.Code == x.CurrencyCode) || x.CurrencyCode == m.Company.Currency ? x.CurrencyCode : throw new ArgumentException(L.T("Currency not found: {0}", x.CurrencyCode))
            }).ToList();
        s.PreferredBankAccount = Code(r.PreferredBankAccountCode, s.BankAccounts, x => x.Code, L.T("{0} bank account", who), s.PreferredBankAccount);
        s.LocationCode = Code(r.LocationCode, m.Locations, x => x.Name, L.T("Warehouse"), s.LocationCode);
        s.ShipmentMethod = Gc(r.ShipmentMethodCode, m.ShipmentMethods, L.T("Shipment method"), s.ShipmentMethod);
        s.BaseCalendar = Gc(r.BaseCalendarCode, m.BaseCalendars, L.T("Base calendar"), s.BaseCalendar);
        if (r.InvoiceDiscCode != null) s.InvoiceDiscCode = r.InvoiceDiscCode;
        // 2. Customer-only fields.
        if (cust)
        {
            s.ServiceZone = Gc(r.ServiceZoneCode, m.ServiceZones, L.T("Service zone"), s.ServiceZone);
            s.DocSendingProfile = Gc(r.DocumentSendingProfile, m.DocSendingProfiles, L.T("Document sending profile"), s.DocSendingProfile);
            s.PriceGroup = Gc(r.PriceGroup, m.CustomerPriceGroups, L.T("Customer price group"), s.PriceGroup);
            s.DiscGroup = Gc(r.DiscGroup, m.CustomerDiscGroups, L.T("Customer discount group"), s.DiscGroup);
            if (r.AllowLineDisc is { } ald) s.AllowLineDisc = ald;
            if (r.InvoiceCopies is { } ic) s.InvoiceCopies = ic < 0 ? throw new ArgumentException(L.T("Number of invoice copies cannot be negative")) : ic;
            if (r.CopySellToAddrToQteFrom != null) s.CopySellToAddr = PartyCardText.CopyFrom(r.CopySellToAddrToQteFrom);
            s.CashFlowPaymentTerms = Code(r.CashFlowPaymentTermsCode, m.PaymentTermsList, x => x.Code, L.T("Payment terms"), s.CashFlowPaymentTerms);
            if (r.PrintStatements is { } ps) s.PrintStatements = ps;
            if (r.LastStatementNo is { } ls) s.LastStatementNo = ls;
            if (r.CombineShipments is { } cs) s.CombineShipments = cs;
            if (r.Reserve != null) s.Reserve = PartyCardText.Reserve(r.Reserve);
            if (r.ShippingAdvice != null) s.ShippingAdvice = PartyCardText.Advice(r.ShippingAdvice);
            s.ShippingAgent = Code(r.ShippingAgentCode, m.ShippingAgents, x => x.Code, L.T("Carrier"), s.ShippingAgent);
            if (r.ShippingAgentServiceCode != null)
            {
                var agent = m.ShippingAgents.FirstOrDefault(x => x.Code == s.ShippingAgent);
                if (r.ShippingAgentServiceCode != "" && (agent == null || agent.Services.All(x => x.Code != r.ShippingAgentServiceCode)))
                    throw new ArgumentException(L.T("Carrier {0} has no service {1}", s.ShippingAgent, r.ShippingAgentServiceCode));
                s.ShippingAgentService = r.ShippingAgentServiceCode;
            }
            if (r.ShippingTime != null) s.ShippingTime = r.ShippingTime;
        }
        // 3. Vendor-only fields.
        else
        {
            if (r.Priority is { } pr) s.Priority = pr;
            if (r.CreditorNo != null) s.CreditorNo = r.CreditorNo;
            if (r.LeadTimeCalculation != null) s.LeadTime = r.LeadTimeCalculation;
        }
        // 4. Ship-to / order addresses, then the default ship-to code (must be one of them).
        if (r.Addresses != null)
            s.Addresses = r.Addresses.Select(x => new PartyAddress
            {
                Code = x.Code, Name = x.Name ?? "", Address = x.Address ?? "", Address2 = x.Address2 ?? "", City = x.City ?? "", PostCode = x.PostCode ?? "",
                County = x.County ?? "", Country = Gc(x.Country, m.Countries, L.T("Country/region"), ""), Contact = x.Contact ?? "", Phone = x.PhoneNo ?? "",
                LocationCode = Code(x.LocationCode, m.Locations, l => l.Name, L.T("Warehouse"), ""), ShipmentMethod = Gc(x.ShipmentMethodCode, m.ShipmentMethods, L.T("Shipment method"), "")
            }).ToList();
        if (cust) s.ShipToCode = Code(r.ShipToCode, s.Addresses, x => x.Code, L.T("Ship-to address"), s.ShipToCode);
    }

    /// The next free customer / vendor number (C00010, C00020, ... / V00010, ...).
    public static string NextNo(BcMaster m, bool cust)
    {
        var prefix = cust ? "C" : "V";
        var used = m.Contacts.ScanAll().Select(x => cust ? x.Cust.No : x.Vend.No).Where(n => n.StartsWith(prefix) && int.TryParse(n[1..], out _)).Select(n => int.Parse(n[1..])).ToList();
        return $"{prefix}{(used.Count == 0 ? 10 : used.Max() / 10 * 10 + 10):00000}";
    }
}
