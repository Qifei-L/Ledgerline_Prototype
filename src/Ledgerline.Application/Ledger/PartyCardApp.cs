using Ledgerline.Application.Governance;
using Ledgerline.Application.Platform;
using Ledgerline.Domain.Platform;
using Ledgerline.Domain.GeneralLedger;
using Ledgerline.Domain.Reporting;

namespace Ledgerline.Application.Ledger;

public sealed record PartyCardView(string Name, string? Name2, string SearchName, string? Address, string? Address2, string? City, string? PostCode,
    string? County, string? Country, string? PhoneNo, string? MobilePhoneNo, string? Email, string? FaxNo, string? HomePage, string? LanguageCode,
    string? FormatRegion, string? PrimaryContactNo, string? ContactName, string? VatRegistrationNo, string? EoriNumber, string? Gln, bool PrivacyBlocked,
    int Id, string Code, string? LastDateModified, string GenBusPostingGroup, string? FiscalPosition, string? CustomerPostingGroup,
    string? VendorPostingGroup, string? CurrencyCode, string? PaymentTermsCode, string? ReminderTermsCode, string? FinChargeTermsCode,
    decimal CreditLimitLcy, string ApplicationMethod, CustomerSideView? Customer, VendorSideView? Vendor, IReadOnlyList<PartyPerson> Contacts,
    IReadOnlyList<DefaultDimensionView> DefaultDimensions);
public sealed record CustomerSideView(string No, string? Blocked, string? SalespersonCode, string? ResponsibilityCenter, string? ServiceZoneCode,
    string? DocumentSendingProfile, string? BillToCustomerNo, string CopySellToAddrToQteFrom, string? CustomerPriceGroup, string? CustomerDiscGroup,
    bool AllowLineDisc, string? InvoiceDiscCode, bool PricesIncludingVat, decimal PrepaymentPercent, int InvoiceCopies, string? PartnerType,
    string? PaymentMethodCode, string? CashFlowPaymentTermsCode, bool PrintStatements, int LastStatementNo, bool BlockPaymentTolerance,
    string? PreferredBankAccountCode, string? ShipToCode, string? LocationCode, bool CombineShipments, string Reserve, string ShippingAdvice,
    string? ShipmentMethodCode, string? ShippingAgentCode, string? ShippingAgentServiceCode, string? ShippingTime, string? BaseCalendarCode,
    IReadOnlyList<PartyAddress> ShipToAddresses, IReadOnlyList<PartyBankAccount> BankAccounts);
public sealed record VendorSideView(string No, string? Blocked, string? PurchaserCode, string? ResponsibilityCenter, string? PayToVendorNo,
    string? InvoiceDiscCode, bool PricesIncludingVat, decimal PrepaymentPercent, string? PartnerType, string? PaymentMethodCode, int Priority,
    bool BlockPaymentTolerance, string? PreferredBankAccountCode, string? CreditorNo, string? LocationCode, string? ShipmentMethodCode,
    string? LeadTimeCalculation, string? BaseCalendarCode, IReadOnlyList<PartyAddress> OrderAddresses, IReadOnlyList<PartyBankAccount> BankAccounts);
public sealed record DefaultDimensionView(string Dimension, string? Value, string? ValuePosting);
public sealed record PartyLookupsView(IReadOnlyList<Salesperson> Salespeople, IReadOnlyList<PaymentMethod> PaymentMethods,
    IReadOnlyList<GroupCode> ShipmentMethods, IReadOnlyList<ShippingAgent> ShippingAgents, IReadOnlyList<GroupCode> CustomerPriceGroups,
    IReadOnlyList<GroupCode> CustomerDiscGroups, IReadOnlyList<GroupCode> ResponsibilityCenters, IReadOnlyList<GroupCode> Languages,
    IReadOnlyList<GroupCode> Countries, IReadOnlyList<GroupCode> ServiceZones, IReadOnlyList<GroupCode> DocumentSendingProfiles,
    IReadOnlyList<GroupCode> BaseCalendars);

/// The complete customer / vendor card and the lookup tables it uses (salesperson, payment method, shipping method ...).
public sealed class PartyCardApp(BookCommandExecutor exec)
{
    static string? N(string s) => s == "" ? null : s;

    public PartyCardView Card(Caller c, string name) =>
        exec.Read(c, Permissions.ArRead, gl => Card(gl, Named(gl, name)));

    public PartyCardView SetCard(Caller c, string name, PartyCardReq r) =>
        exec.Write(c, r.Vendor != null && r.Customer == null ? Permissions.ApWrite : Permissions.ArWrite, ApprovalRequirement.Exempt(L.T("Master data maintenance")),
            AuditAction.FinancePartyCardSaved, gl => Card(gl, PartyCardOps.SetCard(gl, Named(gl, name), r)), v => $"{v.Code} {v.Name}");

    public PartyLookupsView Lookups(Caller c) =>
        exec.Read(c, Permissions.SettingsRead, gl =>
        {
            var m = gl.M;
            return new PartyLookupsView(Snapshot.CopyAll(m.Salespeople), Snapshot.CopyAll(m.PaymentMethods), Snapshot.CopyAll(m.ShipmentMethods),
                Snapshot.CopyAll(m.ShippingAgents), Snapshot.CopyAll(m.CustomerPriceGroups), Snapshot.CopyAll(m.CustomerDiscGroups),
                Snapshot.CopyAll(m.ResponsibilityCenters), Snapshot.CopyAll(m.Languages), Snapshot.CopyAll(m.Countries),
                Snapshot.CopyAll(m.ServiceZones), Snapshot.CopyAll(m.DocSendingProfiles), Snapshot.CopyAll(m.BaseCalendars));
        });

    /// Create or change one row of a lookup table; returns the row after saving (the row shape differs by table).
    public object PutLookup(Caller c, string table, string code, LookupReq r) =>
        exec.Write(c, Permissions.SettingsManage, ApprovalRequirement.Exempt(L.T("Setup change")), AuditAction.FinancePartyLookupSaved,
            gl => Snapshot.Copy(PartyCardOps.PutLookup(gl.M, table, code, r)), _ => $"{table} / {code}");

    static Contact Named(GlBook gl, string name) =>
        gl.M.Contacts.ByName(name) ?? throw new ArgumentException(L.T("Customer/vendor not found: {0}", name));

    static CustomerSideView Customer(PartySide s) => new(
        s.No, N(s.Blocked.Text()), N(s.PersonCode), N(s.ResponsibilityCenter), N(s.ServiceZone), N(s.DocSendingProfile),
        N(s.BillPayToNo), s.CopySellToAddr.Text(), N(s.PriceGroup), N(s.DiscGroup), s.AllowLineDisc, N(s.InvoiceDiscCode),
        s.PricesIncludingVat, s.PrepaymentPct, s.InvoiceCopies, N(s.PartnerType.Text()), N(s.PaymentMethod), N(s.CashFlowPaymentTerms),
        s.PrintStatements, s.LastStatementNo, s.BlockPaymentTolerance, N(s.PreferredBankAccount), N(s.ShipToCode), N(s.LocationCode),
        s.CombineShipments, s.Reserve.Text(), s.ShippingAdvice.Text(), N(s.ShipmentMethod), N(s.ShippingAgent), N(s.ShippingAgentService),
        N(s.ShippingTime), N(s.BaseCalendar), Snapshot.CopyAll(s.Addresses), Snapshot.CopyAll(s.BankAccounts));

    static VendorSideView Vendor(PartySide s) => new(
        s.No, N(s.Blocked.Text()), N(s.PersonCode), N(s.ResponsibilityCenter), N(s.BillPayToNo), N(s.InvoiceDiscCode), s.PricesIncludingVat,
        s.PrepaymentPct, N(s.PartnerType.Text()), N(s.PaymentMethod), s.Priority, s.BlockPaymentTolerance, N(s.PreferredBankAccount),
        N(s.CreditorNo), N(s.LocationCode), N(s.ShipmentMethod), N(s.LeadTime), N(s.BaseCalendar),
        Snapshot.CopyAll(s.Addresses), Snapshot.CopyAll(s.BankAccounts));

    static PartyCardView Card(GlBook gl, Contact c)
    {
        var dims = gl.ContactDims.Get(c.Id);
        return new PartyCardView(
            c.Name, N(c.Name2), c.SearchName == "" ? c.Name.ToUpperInvariant() : c.SearchName,
            N(c.Address), N(c.Address2), N(c.City), N(c.PostCode), N(c.County), N(c.Country),
            N(c.Phone), N(c.Mobile), N(c.Email), N(c.Fax), N(c.HomePage),
            N(c.Language), N(c.FormatRegion), N(c.PrimaryContactNo),
            c.People.FirstOrDefault(p => p.No == c.PrimaryContactNo)?.Name,
            N(c.VatRegNo), N(c.Eori), N(c.Gln), c.PrivacyBlocked,
            c.Id, c.Code, c.LastModified?.ToString("yyyy-MM-dd"), c.GenBus, gl.M.FiscalPositionById(c.FiscalPositionId)?.Code,
            c.CustomerGroup, c.VendorGroup, N(c.Currency),
            N(c.PaymentTerms), N(c.ReminderTerms), N(c.FinChargeTerms),
            c.CreditLimit, c.ApplyToOldest ? "apply-to-oldest" : "manual",
            c.IsCustomer ? Customer(c.Cust) : null, c.IsVendor ? Vendor(c.Vend) : null,
            Snapshot.CopyAll(c.People),
            new[] { (L.T("Department"), dims.Dept), (L.T("Project"), dims.Project) }
                .Select(d => new DefaultDimensionView(d.Item1, d.Item2, N(c.DimRules.FirstOrDefault(r => r.Dimension == d.Item1)?.ValuePosting.Text() ?? "")))
                .Where(d => d.Value != null || d.ValuePosting != null).ToList());
    }
}
