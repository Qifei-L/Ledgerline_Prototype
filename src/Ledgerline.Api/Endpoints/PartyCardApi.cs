using Ledgerline.Domain.Platform;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
namespace Ledgerline.Prototypes.GeneralLedger;

/// The full customer / vendor card and its lookup tables.
public static partial class FinanceApi
{
    static string? N(string s) => s == "" ? null : s;

    static object SideOut(PartySide s, bool cust) => cust
        ? new
        {
            no = s.No, blocked = N(s.Blocked.Text()), salespersonCode = N(s.PersonCode), responsibilityCenter = N(s.ResponsibilityCenter),
            serviceZoneCode = N(s.ServiceZone), documentSendingProfile = N(s.DocSendingProfile),
            billToCustomerNo = N(s.BillPayToNo), copySellToAddrToQteFrom = s.CopySellToAddr.Text(), customerPriceGroup = N(s.PriceGroup),
            customerDiscGroup = N(s.DiscGroup), allowLineDisc = s.AllowLineDisc, invoiceDiscCode = N(s.InvoiceDiscCode),
            pricesIncludingVat = s.PricesIncludingVat, prepaymentPercent = s.PrepaymentPct, invoiceCopies = s.InvoiceCopies,
            partnerType = N(s.PartnerType.Text()), paymentMethodCode = N(s.PaymentMethod), cashFlowPaymentTermsCode = N(s.CashFlowPaymentTerms),
            printStatements = s.PrintStatements, lastStatementNo = s.LastStatementNo, blockPaymentTolerance = s.BlockPaymentTolerance,
            preferredBankAccountCode = N(s.PreferredBankAccount), shipToCode = N(s.ShipToCode), locationCode = N(s.LocationCode),
            combineShipments = s.CombineShipments, reserve = s.Reserve.Text(), shippingAdvice = s.ShippingAdvice.Text(),
            shipmentMethodCode = N(s.ShipmentMethod), shippingAgentCode = N(s.ShippingAgent), shippingAgentServiceCode = N(s.ShippingAgentService),
            shippingTime = N(s.ShippingTime), baseCalendarCode = N(s.BaseCalendar), shipToAddresses = s.Addresses, bankAccounts = s.BankAccounts
        }
        : (object)new
        {
            no = s.No, blocked = N(s.Blocked.Text()), purchaserCode = N(s.PersonCode), responsibilityCenter = N(s.ResponsibilityCenter),
            payToVendorNo = N(s.BillPayToNo), invoiceDiscCode = N(s.InvoiceDiscCode), pricesIncludingVat = s.PricesIncludingVat,
            prepaymentPercent = s.PrepaymentPct, partnerType = N(s.PartnerType.Text()), paymentMethodCode = N(s.PaymentMethod), priority = s.Priority,
            blockPaymentTolerance = s.BlockPaymentTolerance, preferredBankAccountCode = N(s.PreferredBankAccount), creditorNo = N(s.CreditorNo),
            locationCode = N(s.LocationCode), shipmentMethodCode = N(s.ShipmentMethod), leadTimeCalculation = N(s.LeadTime),
            baseCalendarCode = N(s.BaseCalendar), orderAddresses = s.Addresses, bankAccounts = s.BankAccounts
        };

    static object CardOut(GlBook gl, Contact c)
    {
        var dims = gl.ContactDims.GetValueOrDefault(c.Id);
        return new
        {
            name = c.Name, name2 = N(c.Name2), searchName = c.SearchName == "" ? c.Name.ToUpperInvariant() : c.SearchName,
            address = N(c.Address), address2 = N(c.Address2), city = N(c.City), postCode = N(c.PostCode), county = N(c.County), country = N(c.Country),
            phoneNo = N(c.Phone), mobilePhoneNo = N(c.Mobile), email = N(c.Email), faxNo = N(c.Fax), homePage = N(c.HomePage),
            languageCode = N(c.Language), formatRegion = N(c.FormatRegion), primaryContactNo = N(c.PrimaryContactNo),
            contactName = c.People.FirstOrDefault(p => p.No == c.PrimaryContactNo)?.Name,
            vatRegistrationNo = N(c.VatRegNo), eoriNumber = N(c.Eori), gln = N(c.Gln), privacyBlocked = c.PrivacyBlocked,
            id = c.Id, code = c.Code, lastDateModified = D(c.LastModified), genBusPostingGroup = c.GenBus, fiscalPosition = gl.M.FiscalPositionById(c.FiscalPositionId)?.Code,
            customerPostingGroup = c.CustomerGroup, vendorPostingGroup = c.VendorGroup, currencyCode = N(c.Currency),
            paymentTermsCode = N(c.PaymentTerms), reminderTermsCode = N(c.ReminderTerms), finChargeTermsCode = N(c.FinChargeTerms),
            creditLimitLcy = c.CreditLimit, applicationMethod = c.ApplyToOldest ? "apply-to-oldest" : "manual",
            customer = c.IsCustomer ? SideOut(c.Cust, true) : null, vendor = c.IsVendor ? SideOut(c.Vend, false) : null,
            contacts = c.People,
            defaultDimensions = new[] { ("部门", dims.Dept), ("项目", dims.Project) }
                .Select(d => new { dimension = d.Item1, value = d.Item2, valuePosting = N(c.DimRules.FirstOrDefault(r => r.Dimension == d.Item1)?.ValuePosting.Text() ?? "") })
                .Where(d => d.value != null || d.valuePosting != null)
        };
    }

    static object LookupsOut(BcMaster m) => new
    {
        salespeople = m.Salespeople, paymentMethods = m.PaymentMethods, shipmentMethods = m.ShipmentMethods, shippingAgents = m.ShippingAgents,
        customerPriceGroups = m.CustomerPriceGroups, customerDiscGroups = m.CustomerDiscGroups, responsibilityCenters = m.ResponsibilityCenters,
        languages = m.Languages, countries = m.Countries, serviceZones = m.ServiceZones, documentSendingProfiles = m.DocSendingProfiles,
        baseCalendars = m.BaseCalendars
    };

    public static void MapPartyCardApi(this WebApplication app)
    {
        var api = app.MapGroup("/api");
        Contact Named(GlBook gl, string name) => gl.M.Contacts.FirstOrDefault(x => x.Name == name) ?? throw new ArgumentException($"找不到往来方：{name}");
        api.MapGet("/contacts/{name}/card", (HttpContext http, string name) => Do(http, Permissions.ArRead, gl => CardOut(gl, Named(gl, name))));
        api.MapPut("/contacts/{name}/card", (HttpContext http, string name, PartyCardReq r) => WExempt(http,
            r.Vendor != null && r.Customer == null ? Permissions.ApWrite : Permissions.ArWrite,
            "主数据维护",
            gl => CardOut(gl, PartyCardOps.SetCard(gl, Named(gl, name), r))));
        api.MapGet("/party-setup", (HttpContext http) => Do(http, Permissions.SettingsRead, gl => LookupsOut(gl.M)));
        api.MapPut("/party-setup/{table}/{code}", (HttpContext http, string table, string code, LookupReq r) => WExempt(http, Permissions.SettingsManage, "设置变更", gl => PartyCardOps.PutLookup(gl.M, table, code, r)));
    }
}
