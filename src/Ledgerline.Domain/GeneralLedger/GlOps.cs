using Ledgerline.Domain.Tables;
using Ledgerline.Domain.Reporting;

namespace Ledgerline.Domain.GeneralLedger;

// Requests use names and codes, not ids: item name, account code, group code, location name.
// Field names follow Business Central (genProdPostingGroup, inventoryPostingGroup, vatProdPostingGroup, ...).
public record ItemReq(string Name, string? Unit = null, string? Template = null, string? Category = null, CostingMethod? CostingMethod = null,
    string? GenProdPostingGroup = null, string? InventoryPostingGroup = null,
    string? Dept = null, string? Project = null,
    ItemType? Type = null, decimal? UnitPrice = null, decimal? ProfitPercent = null, PriceProfitCalc? PriceProfitCalc = null,
    decimal? StandardCost = null, decimal? IndirectCostPercent = null,
    bool? Blocked = null, bool? SalesBlocked = null, bool? PurchaseBlocked = null, string? BaseUnit = null, TrackingCode? TrackingCode = null,
    decimal? GrossWeight = null, decimal? NetWeight = null, decimal? UnitVolume = null,
    List<string>? Taxes = null, List<string>? SalesTaxes = null, List<string>? PurchaseTaxes = null, string? Barcode = null);
public record ContactReq(string Name, bool? Customer = null, bool? Vendor = null, string? GenBusPostingGroup = null,
    string? CustomerPostingGroup = null, string? VendorPostingGroup = null, string? Dept = null, string? Project = null, string? VatRegistrationNo = null,
    string? Country = null, string? FiscalPosition = null, string? CurrencyCode = null, string? PaymentTermsCode = null,
    string? ReminderTermsCode = null, string? FinChargeTermsCode = null, decimal? CreditLimit = null, string? ApplicationMethod = null, string? Code = null);
/// Warehouse: name and code, then the BC card's General / Communication fields. A null field is left as it is (on add: blank).
public record LocationReq(string Name, string? Code = null,
    string? Name2 = null, string? Address = null, string? Address2 = null, string? City = null, string? PostCode = null,
    string? County = null, string? Country = null, string? Contact = null,
    string? Phone = null, string? Fax = null, string? Email = null, string? HomePage = null);
/// Kind: account type of a posting account (AccKind name or its Chinese text); left out, the code suggests it.
public record AccountReq(string Code, string Name, string? Type = null, string? Totaling = null, string? Dept = null, string? Project = null,
    string? Kind = null);
public record AccountSettingsReq(bool? Blocked = null, bool? DirectPosting = null, string? FxValuationAccount = null);
public record CategoryReq(string Code, string? Parent, string? Description = null);
public record TemplateReq(string Code, string? Category = null, CostingMethod? CostingMethod = null,
    string? GenProdPostingGroup = null, string? InventoryPostingGroup = null,
    List<string>? Taxes = null, List<string>? SalesTaxes = null, List<string>? PurchaseTaxes = null);
public record GeneralSetupReq(string? GenBusPostingGroup, string? GenProdPostingGroup, string? Sales = null, string? Cogs = null, string? Purchase = null, string? InventoryAdjustment = null,
    string? DirectCostApplied = null, string? InvtAccrualInterim = null, string? OverheadApplied = null,
    string? CogsInterim = null, string? PurchaseVariance = null, string? InventoryVariance = null, string? MfgVariance = null);
public record InventorySetupReq(string? Location, string? InventoryPostingGroup, string Inventory, string? InventoryInterim = null);
/// Purely configurable Tax definition (handles VAT, WHT, Reverse Charge, Full Tax, Fixed Tax, Compound Tax).
public record TaxReq(string Code, string? Name = null, decimal Percent = 0, TaxCategory? Category = null, TaxScope? Scope = null, TaxAmountType? AmountType = null,
    bool? PriceIncluded = null, bool? IncludeBaseAmount = null, int? Sequence = null,
    TaxTrigger? Trigger = null, string? UnrealizedSalesAccount = null, string? UnrealizedPurchaseAccount = null, string? TaxPaymentForm = null,
    string? ReturnForm = null, string? RevenueType = null,
    List<TaxRepReq>? Repartition = null,
    string? SalesAccount = null, string? PurchaseAccount = null, string? ReverseChargeAccount = null, decimal? NonDeductiblePercent = null,
    List<string>? SalesTags = null, List<string>? PurchaseTags = null, List<string>? ReverseChargeTags = null, List<string>? NonDeductibleTags = null,
    string? Clause = null, bool? Blocked = null);
/// One repartition line: use = sale / purchase, doc = invoice / credit-memo, % of the tax, account (blank = the line's own account),
/// nonDeductible, unrealized, tags.
public record TaxRepReq(TaxUse? Use, decimal Percent = 100, string? Account = null, List<string>? Tags = null, TaxDoc Doc = TaxDoc.Invoice,
    bool NonDeductible = false, bool Unrealized = false);
/// One mapping rule inside a FiscalPosition (SourceTax == null or "*" matches any tax of SourceCategory; DestTax == null drops the tax).
public record FiscalPositionMapReq(string? SourceTax = null, TaxCategory? SourceCategory = null, string? DestTax = null);
public record FiscalPositionReq(string Code, string? Name = null, string? Description = null, List<FiscalPositionMapReq>? TaxMaps = null);
public record TaxCalcReq(List<string> Taxes, TaxUse? Use, decimal Amount, decimal Qty = 1, TaxDoc Doc = TaxDoc.Invoice, bool AmountIncludesTax = false, decimal? FullTaxBase = null);
public record VatSettingsReq(bool? UseVatDate = null, decimal? MaxVatDifference = null, string? SettlementAccount = null);
public record GroupReq(string Kind, string Code, string? Description);

/// The three posting groups that only have a code and a description.
public enum PostingGroupKind { GenBus, GenProd, Inventory }

/// Where a posting group is used: which kind of data (customers, items, ...) and how many.
public record GroupUse(string What, int Count);
public record VatStmtLineReq(string? RowNo, string? Description, string Type, string? AccountTotaling = null, string? PostingType = null,
    string? TaxCodes = null, string? AmountType = null, string? RowTotaling = null,
    bool CalcOppositeSign = false, bool Print = true, string? BoxNo = null, string? Tags = null, string? Formula = null, string? CarryBox = null);
public record VatStatementReq(string? Description, List<VatStmtLineReq> Lines);
public record VatPeriodsReq(int Year);
public record VatReturnReq(string Period, string? Template = null, string? Statement = null);
public record VatSettleReq(DateTime From, DateTime To, DateTime? PostingDate = null, string? DocNo = null, bool Post = false);
public record PartyGroupReq(string Code, string Account);
/// The description of customer / vendor posting groups (null = unchanged) and the alternative groups (the whole table).
public record PartyGroupAltReq(string Code, string? Description, IReadOnlyList<string> Alternatives);
public record AllocReq(string Account, decimal Percent, string? Dept, string? Project);
public record DimDefaultReq(string Table, string Key, string? Dept, string? Project);
public record CloseYearReq(int Year, string? Account);
public record BudgetReq(string Account, string Month, decimal Amount, string? Dept = null);
public record LineReq(string? Item, decimal Qty, decimal Price, string? Tax, string? Account, decimal Debit, decimal Credit, string? Memo,
    string? Dept = null, string? Project = null, List<AllocReq>? Allocations = null,
    string? Lot = null, string? Serial = null, DateTime? Expiry = null, List<TrackReq>? Tracking = null,
    List<string>? Taxes = null,
    string? Charge = null, ChargeAssignMethod AssignMethod = ChargeAssignMethod.None, List<string>? AssignTo = null, List<AssignReq>? Assignments = null,
    string? ReceiptNo = null, int? ReceiptLine = null, decimal? VatBaseAmount = null,
    string? Bank = null, string? GenPostingType = null, decimal? CostAmount = null,
    string? ShipmentNo = null, int? ShipmentLine = null, List<int>? SourceIleNos = null, string? OffsetAccount = null,
    decimal? LineDiscountPct = null);
public record PartialReturnReq(DateTime Date, List<GlBook.ReturnLineReq> Lines, bool? Correction = null, string? ReasonCode = null);
public record RenameCodeReq(string Code);
/// One item charge assignment line: item ledger entry no. and Qty. to Assign.
public record AssignReq(int Entry, decimal Qty);
public record DocReq(string Type, DateTime Date, string? Contact, string? Location, string? ToLocation, List<LineReq> Lines,
    string? Dept = null, string? Project = null, string? ReasonCode = null, DateTime? VatDate = null,
    string? CurrencyCode = null, string? PaymentTermsCode = null, DateTime? DueDate = null, string? ExternalDocNo = null,
    string? Comment = null, DateTime? DocumentDate = null, decimal? CurrencyRate = null, bool? PricesIncludeTax = null,
    string? Salesperson = null, DocAddress? ShipTo = null, DocAddress? BillTo = null, Dictionary<string, decimal>? ParallelRates = null,
    string? GenBus = null, string? PartyGroup = null);
public record ReverseReq(DateTime? Date, bool? Correction = null, string? ReasonCode = null);
public record RenameReq(string Name);
public record PeriodReq(DateTime? From, DateTime? To);
public record ResetReq(bool Empty);
public record SettingsReq(bool? ShowReversed, bool? CorrectionDefault = null);

/// Name-based operations on the G/L book, shared by the API and the demo seed. Errors throw ArgumentException.
public static class GlOps
{
    static T Find<T>(IEnumerable<T> list, Func<T, string> name, string key, string what) =>
        list.FirstOrDefault(x => name(x) == key) ?? list.FirstOrDefault(x => name(x).Contains(key))
        ?? throw new ArgumentException(L.T("{0} not found: {1}", what, key));

    /// Find a party by name: the first one whose name is exactly the same, otherwise the first whose name contains key (same meaning as Find, goes through the table's query, no full table scan).
    public static Contact NamedContact(IContactTable contacts, string key, string what) =>
        contacts.FindNamed(key) ?? throw new ArgumentException(L.T("{0} not found: {1}", what, key));

    public static T Named<T>(IEnumerable<T> list, Func<T, string> name, string key, string what) => Find(list, name, key, what);

    internal static int Acc(BcMaster m, string? code) => code == null ? 0
        : m.Accounts.FirstOrDefault(a => a.Code == code)?.Id ?? throw new ArgumentException(L.T("Account not found: {0}", code));

    /// A posting group can only be one that has already been created (created on the posting groups page, never created automatically when used); null or "" is the empty group.
    internal static string Group(BcMaster m, List<GroupCode> list, string? code)
    {
        if (string.IsNullOrEmpty(code)) return "";
        if (list.All(g => g.Code != code))
            throw new ArgumentException(L.T("{0} not found: {1}; create it in the posting group first", (list == m.GenBusGroups ? L.T("Gen. business posting group") : list == m.GenProdGroups ? L.T("Gen. product posting group") : L.T("Inventory posting group")), code));
        return code;
    }

    /// Posting groups changed on the document: the general business posting group must be in "General business posting groups", and the customer / vendor posting group in its own table; the same as on the card or not given = null (follow the card).
    /// Alternative groups are only checked when a group is picked on the document (<see cref="RequireAlternative"/>), not at posting: cancellation and correction carry the group of the original, and must still post even if the alternative groups were changed later.
    internal static (string? Bus, string? Party) DocGroups(BcMaster m, Contact c, bool sales, string? bus, string? party)
    {
        bus = string.IsNullOrWhiteSpace(bus) ? null : bus.Trim();
        party = string.IsNullOrWhiteSpace(party) ? null : party.Trim();
        if (bus != null && m.GenBusGroups.All(g => g.Code != bus)) throw new ArgumentException(L.T("Gen. business posting group not found: {0}", bus));
        var (groups, kind, card) = sales ? (m.CustomerGroups, L.T("Customer"), c.CustomerGroup) : (m.VendorGroups, L.T("Vendor"), c.VendorGroup);
        if (party != null && groups.All(g => g.Code != party)) throw new ArgumentException(L.T("{0} posting group not found: {1}", kind, party));
        return (bus == c.GenBus ? null : bus, party == card ? null : party);
    }

    /// The customer / vendor posting group on a document can only be the card's group or one of its alternative groups (as BC); party = null follows the card.
    internal static void RequireAlternative(BcMaster m, Contact c, bool sales, string? party)
    {
        var (groups, kind, card) = sales ? (m.CustomerGroups, L.T("Customer"), c.CustomerGroup) : (m.VendorGroups, L.T("Vendor"), c.VendorGroup);
        if (party != null && party != card && groups.FirstOrDefault(g => g.Code == card)?.Alternatives.Contains(party) != true)
            throw new ArgumentException(L.T("{0} is not an alternative group of {1} posting group {2}", party, kind, card ?? L.T("(empty)")));
    }


    // ---------- master data ----------
    public static Account AddAccount(BcMaster m, AccountReq r)
    {
        if (m.Accounts.Any(a => a.Code == r.Code)) throw new ArgumentException(L.T("Account {0} already exists", r.Code));
        var a = new Account { Id = m.NextId(), Code = r.Code, Name = r.Name };
        m.Accounts.Add(a);
        m.Log(L.T("Account"), a.Code, L.T("Name"), null, a.Name, L.T("Created"));
        return a;
    }

    public static Account RenameAccount(BcMaster m, string code, string name)
    {
        var a = m.Accounts.FirstOrDefault(x => x.Code == code) ?? throw new ArgumentException(L.T("Account not found: {0}", code));
        m.Log(L.T("Account"), a.Code, L.T("Name"), a.Name, name);
        a.Name = name;
        return a;
    }

    /// Delete account: never an account with entries. With G/L setup - check account usage on, also not one a setup row points to
    /// (posting groups, general / inventory setup, taxes, VAT settings, ...), which are listed in the error.
    public static Account DeleteAccount(GlBook gl, string code)
    {
        var m = gl.M;
        var a = m.Accounts.FirstOrDefault(x => x.Code == code) ?? throw new ArgumentException(L.T("Account not found: {0}", code));
        if (gl.Entries.AnyOnAccount(a.Id)) throw new ArgumentException(L.T("Account {0} already has entries and cannot be deleted", a.Label));
        if (m.GlSetup.CheckGlAccountUsage && AccountUsage(m, a.Id) is { Count: > 0 } used)
            throw new ArgumentException(L.T("General ledger setup has \"Check account usage\" on: account {0} is still used by these settings and cannot be deleted: {1}{2}", a.Label, string.Join(L.T("; "), used.Take(10)), (used.Count > 10 ? L.T(" and {0} more places", used.Count) : "")));
        m.Accounts.Remove(a);
        gl.Info.Remove(a.Id);
        m.Log(L.T("Account"), a.Code, L.T("Account"), a.Label, null, L.T("Deleted"));
        return a;
    }

    static Dictionary<string, string> UsageTables => L.Cached<Dictionary<string, string>>(() => new()
    {
        [nameof(BcMaster.GeneralSetups)] = L.T("General posting setup"), [nameof(BcMaster.InventorySetups)] = L.T("Inventory posting setup"),
        [nameof(BcMaster.CustomerGroups)] = L.T("Customer posting group"), [nameof(BcMaster.VendorGroups)] = L.T("Vendor posting group"),
        [nameof(BcMaster.BankGroups)] = L.T("Bank account posting group"), [nameof(BcMaster.BankAccounts)] = L.T("Bank account"),
        [nameof(BcMaster.Taxes)] = L.T("Tax type"), [nameof(BcMaster.ItemCharges)] = L.T("Item charges"), [nameof(BcMaster.Vat)] = L.T("VAT setup"),
        [nameof(BcMaster.Items)] = L.T("Item"), [nameof(BcMaster.Contacts)] = L.T("Customer/vendor"), [nameof(BcMaster.Currencies)] = L.T("Currency"),
        ["Prepayment"] = L.T("Prepayment setup"),
    });

    /// Where an account is used in the setup tables: every setup row's account fields (names ending in AccId / AccountId),
    /// tax repartition lines included. Each hit reads "table code" in the accountant's words.
    public static List<string> AccountUsage(BcMaster m, int accountId)
    {
        var hits = new List<string>();
        bool Uses(object row) => row.GetType().GetProperties().Any(p =>
            p.CanRead && p.GetIndexParameters().Length == 0 && (p.Name.EndsWith("AccId") || p.Name.EndsWith("AccountId"))
            && (p.GetValue(row) switch { int i => i, AccountId id => id.Value, _ => 0 }) == accountId);
        string Key(object row) => row.GetType().GetProperty("Code")?.GetValue(row) as string
            ?? row.GetType().GetProperty("Name")?.GetValue(row) as string ?? "";
        foreach (var p in typeof(BcMaster).GetProperties())
        {
            if (p.Name is nameof(BcMaster.Accounts) or nameof(BcMaster.ChangeLog) || p.GetIndexParameters().Length > 0) continue;
            var table = UsageTables.GetValueOrDefault(p.Name, L.T("Settings"));
            var value = p.GetValue(m);
            if ((value is Tables.IRowScan scan ? scan.ScanRows() : value as System.Collections.IEnumerable) is { } list and not string)
            {
                foreach (var row in list)
                {
                    if (row == null || row.GetType().IsPrimitive || row is string) continue;
                    if (Uses(row) || row is Tax t && t.Repartition.Any(Uses)) hits.Add($"{table} {Key(row)}".Trim());
                }
            }
            else if (value != null && !value.GetType().IsPrimitive && value is not string && value.GetType().Namespace?.StartsWith("Ledgerline") == true
                     && Uses(value))
                hits.Add(table);
        }
        return hits.Distinct().ToList();
    }

    /// Safely rename the user-facing business Code of any master entity without mutating its immutable system Id.
    public static T RenameCode<T>(BcMaster m, IEnumerable<T> list, int id, string newCode, string table) where T : class, IMasterEntity
    {
        if (string.IsNullOrWhiteSpace(newCode)) throw new ArgumentException(L.T("{0} code cannot be empty", table));
        var code = newCode.Trim();
        var item = list.FirstOrDefault(x => x.Id == id) ?? throw new ArgumentException(L.T("{0} #{1} not found", table, id));
        if (item.Code == code) return item;
        if (list.Any(x => x.Id != id && x.Code.Equals(code, StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException(L.T("{0} code {1} is already in use", table, code));
        var old = item.Code;
        item.Code = code;
        m.Log(table, $"#{id}", L.T("Code"), old, code);
        return item;
    }

    public static Account RenameAccountCode(BcMaster m, int id, string newCode) => RenameCode(m, m.Accounts, id, newCode, L.T("Account"));
    public static Location RenameLocationCode(BcMaster m, int id, string newCode) => RenameCode(m, m.Locations, id, newCode, L.T("Warehouse"));
    public static Contact RenameContactCode(BcMaster m, int id, string newCode) => RenameCode(m, m.Contacts.ScanAll(), id, newCode, L.T("Customer/vendor"));
    public static Item RenameItemCode(BcMaster m, int id, string newCode) => RenameCode(m, m.Items.ScanAll(), id, newCode, L.T("Item"));
    public static Tax RenameTaxCode(BcMaster m, int id, string newCode) => RenameCode(m, m.Taxes, id, newCode, L.T("Tax type"));
    public static FiscalPosition RenameFiscalPositionCode(BcMaster m, int id, string newCode) => RenameCode(m, m.FiscalPositions, id, newCode, L.T("Tax mapping rules"));

    public static Location AddLocation(BcMaster m, LocationReq r)
    {
        var code = string.IsNullOrWhiteSpace(r.Code) ? r.Name : r.Code.Trim();
        if (m.Locations.Any(l => l.Name == r.Name || l.Code == code)) throw new ArgumentException(L.T("Warehouse {0} already exists", r.Name));
        if (m.Locations.Count > 0 && !m.InvFeatureOn(InvFeature.MultiLocation))
            throw new Ledgerline.Domain.Platform.ValidationDomainException(L.T("Inventory setup does not have \"{0}\" on: only one warehouse is allowed", InvFeature.MultiLocation.Text()));
        var l = new Location { Id = m.NextId(), Code = code, Name = r.Name };
        SetLocationDetails(m, l, r, log: false);
        m.Locations.Add(l);
        m.Log(L.T("Warehouse"), l.Code, L.T("Name"), null, l.Name, L.T("Created"));
        return l;
    }

    /// Edit a warehouse: name and code. The system Id stays, so stock and ledger entries keep pointing at it.
    public static Location SetLocation(BcMaster m, int id, LocationReq r)
    {
        var l = m.Locations.FirstOrDefault(x => x.Id == id) ?? throw new ArgumentException(L.T("Warehouse #{0} not found", id));
        var name = r.Name?.Trim() ?? "";
        if (name.Length == 0) throw new ArgumentException(L.T("Warehouse name cannot be empty"));
        if (m.Locations.Any(x => x.Id != id && x.Name == name)) throw new ArgumentException(L.T("Warehouse {0} already exists", name));
        if (!string.IsNullOrWhiteSpace(r.Code)) RenameCode(m, m.Locations, id, r.Code, L.T("Warehouse"));
        if (l.Name != name)
        {
            m.Log(L.T("Warehouse"), l.Code, L.T("Name"), l.Name, name);
            l.Name = name;
        }
        SetLocationDetails(m, l, r, log: true);
        return l;
    }

    /// The General / Communication fields: trimmed; the country must be one of the book's countries / regions.
    static void SetLocationDetails(BcMaster m, Location l, LocationReq r, bool log)
    {
        if (!string.IsNullOrWhiteSpace(r.Country) && m.Countries.Count > 0 && !m.Countries.Any(c => c.Code == r.Country.Trim()))
            throw new ArgumentException(L.T("Country/region not found: {0}", r.Country));
        void F(string label, string? v, Func<string> get, Action<string> set)
        {
            if (v == null) return;
            var nv = v.Trim();
            var old = get();
            if (old == nv) return;
            set(nv);
            if (log) m.Log(L.T("Warehouse"), l.Code, label, old, nv);
        }
        F(L.T("Name 2"), r.Name2, () => l.Name2, v => l.Name2 = v);
        F(L.T("Address"), r.Address, () => l.Address, v => l.Address = v);
        F(L.T("Address 2"), r.Address2, () => l.Address2, v => l.Address2 = v);
        F(L.T("City"), r.City, () => l.City, v => l.City = v);
        F(L.T("Postal code"), r.PostCode, () => l.PostCode, v => l.PostCode = v);
        F(L.T("State/province"), r.County, () => l.County, v => l.County = v);
        F(L.T("Country/region"), r.Country, () => l.Country, v => l.Country = v);
        F(L.T("Contact"), r.Contact, () => l.Contact, v => l.Contact = v);
        F(L.T("Phone"), r.Phone, () => l.Phone, v => l.Phone = v);
        F(L.T("Fax"), r.Fax, () => l.Fax, v => l.Fax = v);
        F(L.T("Email"), r.Email, () => l.Email, v => l.Email = v);
        F(L.T("Home page"), r.HomePage, () => l.HomePage, v => l.HomePage = v);
    }

    public static ItemCategory AddCategory(BcMaster m, CategoryReq r)
    {
        if (m.Categories.Any(c => c.Code == r.Code)) throw new ArgumentException(L.T("Item category {0} already exists", r.Code));
        ItemCategory? parent = null;
        if (r.Parent != null)
            parent = m.Categories.FirstOrDefault(c => c.Code == r.Parent) ?? throw new ArgumentException(L.T("Parent category not found: {0}", r.Parent));
        var c = new ItemCategory { Id = m.NextId(), Code = r.Code, ParentId = parent?.Id, Parent = parent?.Code, Description = r.Description ?? "" };
        m.Categories.Add(c);
        m.Log(L.T("Item category"), c.Code, L.T("Parent"), null, c.Parent ?? L.T("(none)"), L.T("Created"));
        return c;
    }

    public static ItemCategory CategoryById(BcMaster m, int id) =>
        m.Categories.FirstOrDefault(c => c.Id == id) ?? throw new ArgumentException(L.T("Item category #{0} not found", id));

    /// Change an item category: code, description and parent. The parent may not be the category itself or one below it.
    /// Items, templates and child categories keep their copy of the code in step with the new one.
    public static ItemCategory SetCategory(BcMaster m, int id, CategoryReq r)
    {
        var c = CategoryById(m, id);
        var code = r.Code?.Trim() ?? "";
        if (code == "") throw new ArgumentException(L.T("Item category code cannot be empty"));
        if (code != c.Code)
        {
            if (m.Categories.Any(x => x.Id != id && x.Code.Equals(code, StringComparison.OrdinalIgnoreCase)))
                throw new ArgumentException(L.T("Item category {0} already exists", code));
            var old = c.Code;
            c.Code = code;
            foreach (var i in m.Items.OfCategoryId(id)) i.Category = code;
            foreach (var t in m.Templates.Where(t => t.CategoryId == id)) t.Category = code;
            foreach (var k in m.Categories.Where(k => k.ParentId == id)) k.Parent = code;
            m.Log(L.T("Item category"), code, L.T("Code"), old, code);
        }
        ItemCategory? parent = null;
        if (!string.IsNullOrWhiteSpace(r.Parent))
        {
            parent = m.Categories.FirstOrDefault(x => x.Code == r.Parent) ?? throw new ArgumentException(L.T("Parent category not found: {0}", r.Parent));
            for (var p = parent; p != null; p = p.ParentId is { } pid ? m.Categories.FirstOrDefault(x => x.Id == pid) : null)
                if (p.Id == id) throw new ArgumentException(L.T("The parent category cannot be {0} itself or one of its subcategories", c.Code));
        }
        if (parent?.Id != c.ParentId)
        {
            m.Log(L.T("Item category"), c.Code, L.T("Parent"), c.Parent ?? L.T("(none)"), parent?.Code ?? L.T("(none)"));
            c.ParentId = parent?.Id;
            c.Parent = parent?.Code;
        }
        var desc = r.Description ?? c.Description;
        if (desc != c.Description) { m.Log(L.T("Item category"), c.Code, L.T("Description"), c.Description, desc); c.Description = desc; }
        return c;
    }

    /// Delete an item category: not while items, templates or child categories still use it (each one named in the error).
    public static ItemCategory DeleteCategory(BcMaster m, int id)
    {
        var c = CategoryById(m, id);
        var used = new List<string>();
        used.AddRange(m.Categories.Where(k => k.ParentId == id).Select(k => L.T("Subcategory {0}", k.Code)));
        used.AddRange(m.Items.OfCategoryId(id).Select(i => L.T("Item {0} {1}", i.No, i.Name)));
        used.AddRange(m.Templates.Where(t => t.CategoryId == id).Select(t => L.T("Item template {0}", t.Code)));
        if (used.Count > 0)
            throw new ArgumentException(L.T("Item category {0} is still in use and cannot be deleted: {1}{2}", c.Code, string.Join(L.T("; "), used.Take(10)), (used.Count > 10 ? L.T(" and {0} more places", used.Count) : "")));
        m.Categories.Remove(c);
        m.Log(L.T("Item category"), c.Code, L.T("Category"), c.Code, null, L.T("Deleted"));
        return c;
    }

    /// Where an item is used: posted documents, item ledger entries, and every setup or document table of the book
    /// whose rows (or their lines) carry the item id. Each hit reads "table no." in the accountant's words.
    public static List<string> ItemUsage(GlBook gl, int itemId)
    {
        var hits = new List<string>();
        if (gl.Iles.AnyOfItem(itemId)) hits.Add(L.T("Item ledger entry"));
        hits.AddRange(gl.Docs.ScanAll().Where(d => d.Lines.Any(l => l.ItemId.Value == itemId)).Select(d => L.T("Document {0}", d.No)));
        static bool Has(object row, int id) => row.GetType().GetProperty("ItemId") is { } p && p.GetIndexParameters().Length == 0
            && (p.GetValue(row) switch { int i => i, ItemId x => x.Value, _ => 0 }) == id;
        static string Key(object row) => (row.GetType().GetProperty("No") ?? row.GetType().GetProperty("Code"))?.GetValue(row)?.ToString() ?? "";
        foreach (var p in typeof(BcMaster).GetProperties())
        {
            if (p.Name is nameof(BcMaster.Items) or nameof(BcMaster.ChangeLog) || p.GetIndexParameters().Length > 0) continue;
            var pv = p.GetValue(gl.M);
            if ((pv is Tables.IRowScan scan ? scan.ScanRows() : pv as System.Collections.IEnumerable) is not { } list || list is string) continue;
            foreach (var row in list)
            {
                if (row == null || row.GetType().IsPrimitive || row is string) continue;
                var lines = row.GetType().GetProperty("Lines")?.GetValue(row) as System.Collections.IEnumerable;
                if (Has(row, itemId) || lines != null && lines.Cast<object?>().Any(l => l != null && Has(l, itemId)))
                    hits.Add($"{ItemUsageTables.GetValueOrDefault(p.Name, p.Name)} {Key(row)}".Trim());
            }
        }
        return hits.Distinct().ToList();
    }

    static Dictionary<string, string> ItemUsageTables => L.Cached<Dictionary<string, string>>(() => new()
    {
        ["PriceLines"] = L.T("Price lists"), ["Boms"] = L.T("Bills of materials"), ["Assemblies"] = L.T("Assembly records"), ["PhysCounts"] = L.T("Inventory counts"),
        ["Plannings"] = L.T("Replenishment plans"), ["Orders"] = L.T("Orders"), ["ReturnOrders"] = L.T("Return orders"), ["NoteDrafts"] = L.T("Memo drafts"),
        [nameof(BcMaster.ItemCharges)] = L.T("Item charges"), [nameof(BcMaster.RevalDrafts)] = L.T("Inventory revaluation"),
        [nameof(BcMaster.InvoiceDrafts)] = L.T("Invoice drafts"),
    });

    /// Delete an item: only one nothing uses yet - no posted document, ledger entry, order, price, BOM, count or plan line.
    public static Item DeleteItem(GlBook gl, int id)
    {
        var m = gl.M;
        var item = m.ItemById(id) ?? throw new ArgumentException(L.T("Item #{0} not found", id));
        if (ItemUsage(gl, id) is { Count: > 0 } used)
            throw new ArgumentException(L.T("Item {0} {1} has been used and cannot be deleted (you can block it instead): {2}{3}", item.No, item.Name, string.Join(L.T("; "), used.Take(10)), (used.Count > 10 ? L.T(" and {0} more places", used.Count) : "")));
        m.Items.Remove(item);
        m.ItemsChanged();
        gl.ItemDims.Remove(id);
        m.Log(L.T("Item"), item.Name, L.T("Item"), $"{item.No} {item.Name}", null, L.T("Deleted"));
        return item;
    }

    public static Contact AddContact(BcMaster m, ContactReq r)
    {
        if (m.Contacts.AnyName(r.Name)) throw new ArgumentException(L.T("Customer/vendor {0} already exists", r.Name));
        var id = m.NextId();
        var c = new Contact { Id = id, Code = r.Code?.Trim() ?? "", Name = r.Name };
        SetContact(m, c, r, isNew: true);
        if (c.Code == "") c.Code = c.Cust.No != "" ? c.Cust.No : c.Vend.No != "" ? c.Vend.No : $"P{c.Id:00000}";
        if (m.Contacts.AnyCodeIgnoreCase(c.Code))
            throw new ArgumentException(L.T("Customer/vendor code {0} is already in use", c.Code));
        m.Contacts.Add(c);
        return c;
    }

    public static void SetContact(BcMaster m, Contact c, ContactReq r, bool isNew = false)
    {
        var before = (c.GenBus, Fp: m.FiscalPositionById(c.FiscalPositionId)?.Code, c.CustomerGroup, c.VendorGroup);
        if (r.CurrencyCode != null) m.CheckCurrency(r.CurrencyCode, L.T("Customer/vendor {0} ", c.Name));
        if (r.CustomerPostingGroup != null && m.CustomerGroups.All(g => g.Code != r.CustomerPostingGroup)) throw new ArgumentException(L.T("Customer posting group not found: {0}", r.CustomerPostingGroup));
        if (r.VendorPostingGroup != null && m.VendorGroups.All(g => g.Code != r.VendorPostingGroup)) throw new ArgumentException(L.T("Vendor posting group not found: {0}", r.VendorPostingGroup));
        if (r.GenBusPostingGroup != null) c.GenBus = Group(m, m.GenBusGroups, r.GenBusPostingGroup);
        if (r.FiscalPosition != null)
            c.FiscalPositionId = r.FiscalPosition == "" ? null : m.FiscalPositionByCode(r.FiscalPosition).Id;
        if (r.CustomerPostingGroup != null) c.CustomerGroup = r.CustomerPostingGroup;
        if (r.VendorPostingGroup != null) c.VendorGroup = r.VendorPostingGroup;
        if (r.Country != null) { m.Log(L.T("Customer/vendor"), c.Name, L.T("Country"), c.Country == "" ? null : c.Country, r.Country); c.Country = r.Country; }
        var oldReg = c.VatRegNo;
        if (r.VatRegistrationNo != null) c.VatRegNo = r.VatRegistrationNo;
        m.Log(L.T("Customer/vendor"), c.Name, L.T("VAT registration no."), isNew || oldReg == "" ? null : oldReg, c.VatRegNo == "" ? null : c.VatRegNo, isNew ? L.T("Created") : L.T("Changed"));
        c.IsCustomer = r.Customer ?? c.CustomerGroup != null;
        c.IsVendor = r.Vendor ?? c.VendorGroup != null;
        if (c.IsCustomer && c.Cust.No == "") c.Cust.No = PartyCardOps.NextNo(m, true);
        if (c.IsVendor && c.Vend.No == "") c.Vend.No = PartyCardOps.NextNo(m, false);
        c.LastModified = (m.Clock ?? DateTime.UtcNow).Date;
        var t = isNew ? L.T("Created") : L.T("Changed");
        m.Log(L.T("Customer/vendor"), c.Name, L.T("Gen. business posting group"), isNew ? null : before.GenBus, c.GenBus, t);
        m.Log(L.T("Customer/vendor"), c.Name, L.T("Tax mapping rules"), isNew ? null : before.Fp, m.FiscalPositionById(c.FiscalPositionId)?.Code, t);
        m.Log(L.T("Customer/vendor"), c.Name, L.T("Customer posting group"), isNew ? null : before.CustomerGroup, c.CustomerGroup, t);
        m.Log(L.T("Customer/vendor"), c.Name, L.T("Vendor posting group"), isNew ? null : before.VendorGroup, c.VendorGroup, t);
        FinanceOps.SetFinance(m, c, new(r.CurrencyCode, r.PaymentTermsCode, r.ReminderTermsCode, r.FinChargeTermsCode, r.CreditLimit, r.ApplicationMethod));
    }

    static List<int> ResolveTaxCodes(BcMaster m, IEnumerable<string> codes) =>
        codes.Where(c => !string.IsNullOrWhiteSpace(c)).Select(c => m.TaxByCode(c.Trim()).Id).Distinct().ToList();

    public static ItemTemplate PutTemplate(BcMaster m, TemplateReq r)
    {
        // Inventory feature switches first, before anything changes.
        if (r.CostingMethod is { } cm) m.CheckCosting(cm, L.T("Item template {0} ", r.Code));
        var t = m.Templates.FirstOrDefault(x => x.Code == r.Code);
        if (t == null) { m.Templates.Add(t = new ItemTemplate { Id = m.NextId(), Code = r.Code }); m.Log(L.T("Item template"), t.Code, L.T("Code"), null, t.Code, L.T("Created")); }
        // Category: "" clears it; an unknown code is an error, like on the item.
        if (r.Category == "") { t.Category = null; t.CategoryId = null; }
        else if (r.Category != null)
        {
            var cat = m.Categories.FirstOrDefault(c => c.Code == r.Category) ?? throw new ArgumentException(L.T("Item category not found: {0}", r.Category));
            t.Category = cat.Code; t.CategoryId = cat.Id;
        }
        if (r.CostingMethod is { } c) t.Costing = c;
        if (r.GenProdPostingGroup != null) t.GenProd = Group(m, m.GenProdGroups, r.GenProdPostingGroup);
        if (r.InventoryPostingGroup != null) t.InvGroup = Group(m, m.InvGroups, r.InventoryPostingGroup);
        if ((r.SalesTaxes ?? r.Taxes) is { } st) t.SalesTaxIds = ResolveTaxCodes(m, st);
        if ((r.PurchaseTaxes ?? r.Taxes) is { } pt) t.PurchaseTaxIds = ResolveTaxCodes(m, pt);
        return t;
    }

    /// Delete an item template: items keep the values they copied from it, so nothing else changes.
    public static ItemTemplate DeleteTemplate(BcMaster m, int id)
    {
        var t = m.Templates.FirstOrDefault(x => x.Id == id) ?? throw new ArgumentException(L.T("Item template #{0} not found", id));
        m.Templates.Remove(t);
        m.Log(L.T("Item template"), t.Code, L.T("Template"), t.Code, null, L.T("Deleted"));
        return t;
    }

    public static Item AddItem(BcMaster m, ItemReq r)
    {
        if (m.ItemByName(r.Name) != null) throw new ArgumentException(L.T("Item {0} already exists", r.Name));
        // Inventory setup - default costing method for an item that neither its template nor the request says.
        var item = new Item { Id = m.NextId(), No = m.NextItemNo(), Name = r.Name, Unit = r.Unit ?? L.T("Piece"), Costing = m.InvSetup.DefaultCostingMethod };
        if (r.Template != null)
        {
            var t = m.Templates.FirstOrDefault(x => x.Code == r.Template) ?? throw new ArgumentException(L.T("Item template not found: {0}", r.Template));
            item.CategoryId = t.CategoryId; item.Category = t.Category; item.Costing = t.Costing; item.GenProd = t.GenProd; item.InvGroup = t.InvGroup;
            item.SalesTaxIds = t.SalesTaxIds.ToList(); item.PurchaseTaxIds = t.PurchaseTaxIds.ToList();
        }
        SetItem(m, item, r, isNew: true);
        m.Items.Add(item);
        return item;
    }

    public static void SetItem(BcMaster m, Item item, ItemReq r, bool isNew = false)
    {
        var before = (item.Category, item.Costing, item.GenProd, item.InvGroup, SalesTaxes: m.TaxLabels(item.SalesTaxIds), PurchaseTaxes: m.TaxLabels(item.PurchaseTaxIds));
        var before2 = (item.Type, item.UnitPrice, item.ProfitPercent, item.PriceCalc, item.StandardCost, item.IndirectCostPercent, item.Blocked, item.SalesBlocked, item.PurchaseBlocked, item.Unit);
        var beforeTracking = item.Tracking;
        // Inventory feature switches first, before anything changes.
        if (r.TrackingCode is { } tc) m.CheckTracking(tc, L.T("Item {0} ", item.Name));
        if (r.CostingMethod != null || isNew) m.CheckCosting(r.CostingMethod ?? item.Costing, L.T("Item {0} ", item.Name));
        // Name: a different name renames the item (names are unique, documents keep the item id).
        if (!isNew && !string.IsNullOrWhiteSpace(r.Name) && r.Name.Trim() != item.Name)
        {
            var name = r.Name.Trim();
            if (m.ItemByName(name) is { } other && other.Id != item.Id) throw new ArgumentException(L.T("Item {0} already exists", name));
            m.Log(L.T("Item"), name, L.T("Name"), item.Name, name);
            item.Name = name;
            m.ItemsChanged();
        }
        if (r.TrackingCode is { } tracking) item.Tracking = tracking;
        if (r.Type is { } type) item.Type = type;
        if (r.UnitPrice is { } up) item.UnitPrice = up;
        if (r.ProfitPercent is { } pp) item.ProfitPercent = pp;
        if (r.PriceProfitCalc is { } calc) item.PriceCalc = calc;
        if (r.StandardCost is { } sc) item.StandardCost = sc;
        if (r.IndirectCostPercent is { } ic) item.IndirectCostPercent = ic;
        if (r.Blocked is { } b1) item.Blocked = b1;
        if (r.SalesBlocked is { } b2) item.SalesBlocked = b2;
        if (r.PurchaseBlocked is { } b3) item.PurchaseBlocked = b3;
        if (r.BaseUnit != null) item.Unit = r.BaseUnit;
        var beforeW = (item.GrossWeight, item.NetWeight, item.UnitVolume);
        if (r.GrossWeight is { } gw) item.GrossWeight = gw;
        if (r.NetWeight is { } nw) item.NetWeight = nw;
        if (r.UnitVolume is { } uv) item.UnitVolume = uv;
        // Barcode: "" clears it; a code another item already has is refused (a scan must find one item).
        var beforeBarcode = item.Barcode;
        if (r.Barcode != null)
        {
            var code = r.Barcode.Trim();
            if (code != "" && m.Items.OtherWithBarcode(item.Id, code) is { } dup)
                throw new ArgumentException(L.T("Barcode {0} is already used on item {1} {2}", code, dup.No, dup.Name));
            item.Barcode = code;
        }
        // Category: "" clears it (null leaves it as is).
        if (r.Category == "") { item.CategoryId = null; item.Category = null; }
        else if (r.Category != null)
        {
            var cat = m.Categories.FirstOrDefault(c => c.Code == r.Category) ?? throw new ArgumentException(L.T("Item category not found: {0}", r.Category));
            item.CategoryId = cat.Id;
            item.Category = cat.Code;
        }
        if (r.Unit != null) item.Unit = r.Unit;
        if (r.CostingMethod is { } costing) item.Costing = costing;
        if (r.GenProdPostingGroup != null) item.GenProd = Group(m, m.GenProdGroups, r.GenProdPostingGroup);
        if (r.InventoryPostingGroup != null) item.InvGroup = Group(m, m.InvGroups, r.InventoryPostingGroup);
        if ((r.SalesTaxes ?? r.Taxes) is { } st) item.SalesTaxIds = ResolveTaxCodes(m, st);
        if ((r.PurchaseTaxes ?? r.Taxes) is { } pt) item.PurchaseTaxIds = ResolveTaxCodes(m, pt);
        var t = isNew ? L.T("Created") : L.T("Changed");
        m.Log(L.T("Item"), item.Name, L.T("Item category"), isNew ? null : before.Category, item.Category, t);
        m.Log(L.T("Item"), item.Name, L.T("Costing method"), isNew ? null : before.Costing.Text(), item.Costing.Text(), t);
        m.Log(L.T("Item"), item.Name, L.T("Gen. product posting group"), isNew ? null : before.GenProd, item.GenProd, t);
        m.Log(L.T("Item"), item.Name, L.T("Inventory posting group"), isNew ? null : before.InvGroup, item.InvGroup, t);
        m.Log(L.T("Item"), item.Name, L.T("Sales tax"), isNew ? null : before.SalesTaxes, m.TaxLabels(item.SalesTaxIds), t);
        m.Log(L.T("Item"), item.Name, L.T("Purchase tax"), isNew ? null : before.PurchaseTaxes, m.TaxLabels(item.PurchaseTaxIds), t);
        string? N(decimal v) => v == 0 ? null : v.ToString("0.####");
        string? Yes(bool v) => v ? L.T("Yes") : null;
        m.Log(L.T("Item"), item.Name, L.T("Type"), isNew ? null : before2.Type.Text(), item.Type.Text(), t);
        m.Log(L.T("Item"), item.Name, L.T("Unit price"), N(before2.UnitPrice), N(item.UnitPrice), t);
        m.Log(L.T("Item"), item.Name, L.T("Profit %"), N(before2.ProfitPercent), N(item.ProfitPercent), t);
        m.Log(L.T("Item"), item.Name, L.T("Price/profit calculation"), isNew ? null : before2.PriceCalc.Text(), item.PriceCalc.Text(), t);
        m.Log(L.T("Item"), item.Name, L.T("Standard unit cost"), N(before2.StandardCost), N(item.StandardCost), t);
        m.Log(L.T("Item"), item.Name, L.T("Indirect cost %"), N(before2.IndirectCostPercent), N(item.IndirectCostPercent), t);
        m.Log(L.T("Item"), item.Name, L.T("Blocked"), Yes(before2.Blocked), Yes(item.Blocked), t);
        m.Log(L.T("Item"), item.Name, L.T("Sales blocked"), Yes(before2.SalesBlocked), Yes(item.SalesBlocked), t);
        m.Log(L.T("Item"), item.Name, L.T("Purchases blocked"), Yes(before2.PurchaseBlocked), Yes(item.PurchaseBlocked), t);
        m.Log(L.T("Item"), item.Name, L.T("Base unit of measure"), isNew ? null : before2.Unit, item.Unit, t);
        m.Log(L.T("Item"), item.Name, L.T("Tracking code"), isNew ? null : beforeTracking.Text(), item.Tracking.Text(), t);
        m.Log(L.T("Item"), item.Name, L.T("Gross weight"), N(beforeW.GrossWeight), N(item.GrossWeight), t);
        m.Log(L.T("Item"), item.Name, L.T("Net weight"), N(beforeW.NetWeight), N(item.NetWeight), t);
        m.Log(L.T("Item"), item.Name, L.T("Unit volume"), N(beforeW.UnitVolume), N(item.UnitVolume), t);
        m.Log(L.T("Item"), item.Name, L.T("Barcode"), beforeBarcode == "" ? null : beforeBarcode, item.Barcode == "" ? null : item.Barcode, t);
    }

    public static Item FindItem(BcMaster m, string name) =>
        m.ItemByName(name) ?? m.Items.ByNo(name) ?? m.Items.ByBarcode(name) ?? Find(m.Items.ScanAll(), i => i.Name, name, L.T("Item"));

    // ---------- posting setups (one row per exact combination) ----------
    public static GeneralSetup PutGeneralSetup(BcMaster m, GeneralSetupReq r)
    {
        string bus = Group(m, m.GenBusGroups, r.GenBusPostingGroup), prod = Group(m, m.GenProdGroups, r.GenProdPostingGroup);
        var g = m.GeneralSetups.FirstOrDefault(x => x.GenBus == bus && x.GenProd == prod);
        var isNew = g == null;
        if (g == null) m.GeneralSetups.Add(g = new GeneralSetup { Id = m.NextId(), GenBus = bus, GenProd = prod });
        var before = (g.SalesAccountId, g.CogsAccountId, g.PurchaseAccountId, g.InvAdjAccountId);
        // null = leave as it is; "" = clear the account.
        static int AccOrNone(BcMaster m, string code) => code == "" ? 0 : Acc(m, code);
        if (r.Sales != null) g.SalesAccountId = AccOrNone(m, r.Sales);
        if (r.Cogs != null) g.CogsAccountId = AccOrNone(m, r.Cogs);
        if (r.Purchase != null) g.PurchaseAccountId = AccOrNone(m, r.Purchase);
        if (r.InventoryAdjustment != null) g.InvAdjAccountId = AccOrNone(m, r.InventoryAdjustment);
        var before2 = (g.DirectCostAppliedAccountId, g.InvtAccrualInterimAccountId, g.OverheadAppliedAccountId);
        if (r.DirectCostApplied != null) g.DirectCostAppliedAccountId = AccOrNone(m, r.DirectCostApplied);
        if (r.InvtAccrualInterim != null) g.InvtAccrualInterimAccountId = AccOrNone(m, r.InvtAccrualInterim);
        if (r.OverheadApplied != null) g.OverheadAppliedAccountId = AccOrNone(m, r.OverheadApplied);
        var before3 = (g.CogsInterimAccountId, g.PurchaseVarianceAccountId, g.InventoryVarianceAccountId, g.MfgVarianceAccountId);
        if (r.CogsInterim != null) g.CogsInterimAccountId = AccOrNone(m, r.CogsInterim);
        if (r.PurchaseVariance != null) g.PurchaseVarianceAccountId = AccOrNone(m, r.PurchaseVariance);
        if (r.InventoryVariance != null) g.InventoryVarianceAccountId = AccOrNone(m, r.InventoryVariance);
        if (r.MfgVariance != null) g.MfgVarianceAccountId = AccOrNone(m, r.MfgVariance);
        var rec =$"{(bus == "" ? L.T("(empty)") : bus)} × {(prod == "" ? L.T("(empty)") : prod)}";
        var t = isNew ? L.T("Created") : L.T("Changed");
        m.Log(L.T("General posting setup"), rec, L.T("Sales account"), m.Code(before.SalesAccountId), m.Code(g.SalesAccountId), t);
        m.Log(L.T("General posting setup"), rec, L.T("Cost of sales account"), m.Code(before.CogsAccountId), m.Code(g.CogsAccountId), t);
        m.Log(L.T("General posting setup"), rec, L.T("Purchase account"), m.Code(before.PurchaseAccountId), m.Code(g.PurchaseAccountId), t);
        m.Log(L.T("General posting setup"), rec, L.T("Inventory adjustment account"), m.Code(before.InvAdjAccountId), m.Code(g.InvAdjAccountId), t);
        m.Log(L.T("General posting setup"), rec, L.T("Direct cost applied account"), m.Code(before2.DirectCostAppliedAccountId), m.Code(g.DirectCostAppliedAccountId), t);
        m.Log(L.T("General posting setup"), rec, L.T("Inventory accrual account (provisional)"), m.Code(before2.InvtAccrualInterimAccountId), m.Code(g.InvtAccrualInterimAccountId), t);
        m.Log(L.T("General posting setup"), rec, L.T("Overhead applied account"), m.Code(before2.OverheadAppliedAccountId), m.Code(g.OverheadAppliedAccountId), t);
        m.Log(L.T("General posting setup"), rec, L.T("Cost of sales account (provisional)"), m.Code(before3.CogsInterimAccountId), m.Code(g.CogsInterimAccountId), t);
        m.Log(L.T("General posting setup"), rec, L.T("Purchase price variance account"), m.Code(before3.PurchaseVarianceAccountId), m.Code(g.PurchaseVarianceAccountId), t);
        m.Log(L.T("General posting setup"), rec, L.T("Inventory variance account"), m.Code(before3.InventoryVarianceAccountId), m.Code(g.InventoryVarianceAccountId), t);
        m.Log(L.T("General posting setup"), rec, L.T("Production cost variance account"), m.Code(before3.MfgVarianceAccountId), m.Code(g.MfgVarianceAccountId), t);
        return g;
    }

    public static InventorySetup PutInventorySetup(BcMaster m, InventorySetupReq r)
    {
        var loc = r.Location ?? "";
        Location? locObj = null;
        if (loc != "")
            locObj = m.Locations.FirstOrDefault(l => l.Name == loc || l.Code == loc) ?? throw new ArgumentException(L.T("Warehouse not found: {0}", loc));
        var grp = Group(m, m.InvGroups, r.InventoryPostingGroup);
        var s = m.InventorySetups.FirstOrDefault(x => (locObj != null ? x.LocationId == locObj.Id : x.Location == "") && x.InvGroup == grp);
        var isNew = s == null;
        if (s == null) m.InventorySetups.Add(s = new InventorySetup { Id = m.NextId(), LocationId = locObj?.Id ?? 0, Location = locObj?.Name ?? "", InvGroup = grp });
        var old = s.InventoryAccountId;
        s.InventoryAccountId = Acc(m, r.Inventory);
        m.Log(L.T("Inventory posting setup"), $"{(loc == "" ? L.T("(empty)") : loc)} × {grp}", L.T("Inventory account"), m.Code(old), m.Code(s.InventoryAccountId), isNew ? L.T("Created") : L.T("Changed"));
        if (r.InventoryInterim != null)
        {
            var oldI = s.InterimAccountId;
            s.InterimAccountId = Acc(m, r.InventoryInterim);
            m.Log(L.T("Inventory posting setup"), $"{(loc == "" ? L.T("(empty)") : loc)} × {grp}", L.T("Inventory account (provisional)"), m.Code(oldI), m.Code(s.InterimAccountId), isNew ? L.T("Created") : L.T("Changed"));
        }
        return s;
    }

    public static List<TaxRep> Reps(BcMaster m, List<TaxRepReq> reps) => reps.Select(x => new TaxRep
    {
        Use = x.Use ?? throw new ArgumentException(L.T("An allocation line needs a purpose: sale / purchase")), Doc = x.Doc, Percent = x.Percent, AccountId = Acc(m, x.Account),
        NonDeductible = x.NonDeductible, Unrealized = x.Unrealized, Tags = x.Tags ?? []
    }).ToList();

    public static string RepText(BcMaster m, List<TaxRep> reps) => string.Join(L.T("; "), reps.Select(x =>
        $"{x.Use.Text()}{x.Doc.Text()} {x.Percent:0.##}% → {(x.AccountId == 0 ? L.T("This line's account") : m.Code(x.AccountId))}{(x.IsNonDeductible ? L.T(" non-deductible") : "")}{(x.Unrealized ? L.T(" unrealized") : "")}{(x.Tags.Count > 0 ? " [" + string.Join(",", x.Tags) + "]" : "")}"));

    /// Create or update a purely configurable Tax master record (handles VAT, WHT, Reverse Charge, Full Tax, Fixed Tax, Compound Tax).
    public static Tax PutTax(BcMaster m, TaxReq r)
    {
        if (string.IsNullOrWhiteSpace(r.Code)) throw new ArgumentException(L.T("Tax type code is required"));
        var code = r.Code.Trim();
        var tx = m.Taxes.FirstOrDefault(x => x.Code.Equals(code, StringComparison.OrdinalIgnoreCase));
        var isNew = tx == null;
        // Allow unrealized VAT off (G/L setup): a VAT code can only be recognised on the invoice.
        var category = r.Category ?? tx?.Category ?? TaxCategory.Vat;
        var trigger = r.Trigger ?? tx?.Trigger ?? TaxTrigger.Invoice;
        if (category == TaxCategory.Vat && trigger != TaxTrigger.Invoice && !m.GlSetup.UnrealizedVatEnabled)
            throw new ArgumentException(L.T("General ledger setup does not have \"Allow unrealized VAT\" on: VAT tax code {0} cannot be set to \"{1}\"", code, trigger.Text()));
        // Module feature switches (withholding tax, reverse charge): an unblocked code of that kind can't be made while it is off.
        if (!(r.Blocked ?? tx?.Blocked ?? false))
        {
            if (category == TaxCategory.Wht) m.RequireModuleFeature(ModuleFeature.Withholding, L.T("Tax code {0} cannot be used", code));
            var reverse = r.Repartition != null ? r.Repartition.Any(x => x.Percent < 0) : r.ReverseChargeAccount != null || (tx?.IsReverseCharge ?? false);
            if (reverse) m.RequireModuleFeature(ModuleFeature.ReverseCharge, L.T("Tax code {0} cannot be used", code));
        }
        if (tx == null) m.Taxes.Add(tx = new Tax { Id = m.NextId(), Code = code, Name = r.Name ?? code });
        var before = (tx.Name, tx.Rate, tx.AmountType, tx.Trigger, Reps: RepText(m, tx.Repartition), tx.Blocked);
        if (r.Name != null) tx.Name = r.Name;
        if (r.Category is { } cat) tx.Category = cat;
        if (r.Scope is { } scope) tx.Scope = scope;
        if (r.AmountType is { } amountType) tx.AmountType = amountType;
        tx.Rate = tx.AmountType == TaxAmountType.Fixed ? r.Percent : r.Percent / 100m;
        if (r.PriceIncluded is { } pi) tx.PriceIncluded = pi;
        if (r.IncludeBaseAmount is { } iba) tx.IncludeBaseAmount = iba;
        if (r.Sequence is { } seq) tx.Sequence = seq;
        if (r.Trigger is { } trig) tx.Trigger = trig;
        else if (isNew && tx.IsWithholding) tx.Trigger = TaxTrigger.Payment;
        if (r.UnrealizedSalesAccount != null) tx.UnrealizedSalesAccountId = Acc(m, r.UnrealizedSalesAccount);
        if (r.UnrealizedPurchaseAccount != null) tx.UnrealizedPurchAccountId = Acc(m, r.UnrealizedPurchaseAccount);
        if (r.TaxPaymentForm != null) tx.TaxPaymentForm = r.TaxPaymentForm;
        if (r.ReturnForm != null) tx.ReturnForm = r.ReturnForm;
        if (r.RevenueType != null) tx.RevenueType = r.RevenueType;
        if (r.Repartition != null) tx.Repartition = Reps(m, r.Repartition);
        else if (r.SalesAccount != null || r.PurchaseAccount != null || r.ReverseChargeAccount != null || isNew)
        {
            var nd = r.NonDeductiblePercent ?? tx.NonDeductiblePercent;
            if (nd < 0 || nd > 100) throw new ArgumentException(L.T("Non-deductible % must be between 0 and 100"));
            var reps = new List<TaxRep>();
            if (r.SalesAccount != null)
                reps.Add(new TaxRep { Use = TaxUse.Sale, AccountId = Acc(m, r.SalesAccount), Tags = r.SalesTags ?? [] });
            if (r.PurchaseAccount != null)
            {
                if (nd < 100 || r.ReverseChargeAccount != null)
                    reps.Add(new TaxRep { Use = TaxUse.Purchase, Percent = r.ReverseChargeAccount != null ? 100 : 100 - nd, AccountId = Acc(m, r.PurchaseAccount), Tags = r.PurchaseTags ?? [] });
                if (nd > 0 && r.ReverseChargeAccount == null)
                    reps.Add(new TaxRep { Use = TaxUse.Purchase, Percent = nd, AccountId = 0, NonDeductible = true, Tags = r.NonDeductibleTags ?? [] });
            }
            else if (nd > 0 && r.ReverseChargeAccount == null)
                reps.Add(new TaxRep { Use = TaxUse.Purchase, Percent = nd, AccountId = 0, NonDeductible = true, Tags = r.NonDeductibleTags ?? [] });
            if (r.ReverseChargeAccount != null)
                reps.Add(new TaxRep { Use = TaxUse.Purchase, Percent = -100, AccountId = Acc(m, r.ReverseChargeAccount), Tags = r.ReverseChargeTags ?? [] });
            if (reps.Count > 0) tx.Repartition = reps;
        }
        foreach (var x in tx.Repartition)
        {
            if (x.Use == TaxUse.Sale && x.AccountId == 0 && tx.Rate != 0) throw new ArgumentException(L.T("Tax type {0}: sales allocation lines need an account", tx.Code));
            if (x.Unrealized && tx.Trigger == TaxTrigger.Invoice) throw new ArgumentException(L.T("Tax type {0}: an allocation line is marked unrealized, but realization is \"when invoiced\"", tx.Code));
        }
        if (tx.Trigger != TaxTrigger.Invoice && tx.Repartition.Any(x => x.Unrealized && x.Use == TaxUse.Purchase) && tx.UnrealizedPurchAccountId == 0)
            throw new ArgumentException(L.T("Tax type {0}: fill in the purchase unrealized tax account (unrealizedPurchaseAccount)", tx.Code));
        if (tx.Trigger != TaxTrigger.Invoice && tx.Repartition.Any(x => x.Unrealized && x.Use == TaxUse.Sale) && tx.UnrealizedSalesAccountId == 0)
            throw new ArgumentException(L.T("Tax type {0}: fill in the sales unrealized tax account (unrealizedSalesAccount)", tx.Code));
        if (tx.Trigger == TaxTrigger.TaxPayment && tx.TaxPaymentForm == "")
            throw new ArgumentException(L.T("Tax type {0}: realization on tax payment requires a tax payment form (taxPaymentForm)", tx.Code));
        if (r.Clause != null) tx.Clause = r.Clause;
        if (r.Blocked is { } blk) tx.Blocked = blk;
        var act = isNew ? L.T("Created") : L.T("Changed");
        m.Log(L.T("Tax type"), tx.Code, L.T("Tax rate"), isNew ? null : before.Rate.ToString("0.####"), tx.Rate.ToString("0.####"), act);
        m.Log(L.T("Tax type"), tx.Code, L.T("Allocation lines"), isNew ? null : before.Reps, RepText(m, tx.Repartition), act);
        return tx;
    }

    /// Create or update a FiscalPosition (tax mapping rules for export, foreign vendor, individual, customs, etc.).
    public static FiscalPosition PutFiscalPosition(BcMaster m, FiscalPositionReq r)
    {
        if (string.IsNullOrWhiteSpace(r.Code)) throw new ArgumentException(L.T("Tax mapping rule code is required"));
        var code = r.Code.Trim();
        m.RequireModuleFeature(ModuleFeature.TaxMapping);
        var fp = m.FiscalPositions.FirstOrDefault(x => x.Code.Equals(code, StringComparison.OrdinalIgnoreCase));
        var isNew = fp == null;
        if (fp == null) m.FiscalPositions.Add(fp = new FiscalPosition { Id = m.NextId(), Code = code, Name = r.Name ?? code });
        if (r.Name != null) fp.Name = r.Name;
        if (r.Description != null) fp.Description = r.Description;
        if (r.TaxMaps != null)
        {
            fp.TaxMaps = r.TaxMaps.Select(x => new FiscalPositionTaxMap
            {
                SourceTaxId = string.IsNullOrWhiteSpace(x.SourceTax) || x.SourceTax == "*" ? 0 : m.TaxByCode(x.SourceTax).Id,
                SourceCategory = x.SourceCategory,
                DestTaxId = string.IsNullOrWhiteSpace(x.DestTax) ? null : m.TaxByCode(x.DestTax).Id
            }).ToList();
        }
        m.Log(L.T("Tax mapping rules"), fp.Code, L.T("Mapping count"), isNew ? null : fp.TaxMaps.Count.ToString(), fp.TaxMaps.Count.ToString(), isNew ? L.T("Created") : L.T("Changed"));
        return fp;
    }

    /// Resolve the list of Tax Ids for a document line: explicit line override > item/charge defaults mapped through Contact's FiscalPosition.
    internal static List<int> ResolveLineTaxes(BcMaster m, LineReq l, IEnumerable<int> defaultTaxIds, Contact? contact, TaxUse use)
    {
        if (l.Taxes != null)
        {
            var list = ResolveTaxCodes(m, l.Taxes);
            foreach (var id in list) if (m.Tax(id)!.Blocked) throw new ArgumentException(L.T("Tax {0} is frozen", m.Tax(id)!.Code));
            return list;
        }
        if (l.Tax != null)
        {
            if (l.Tax == "") return [];
            var t = m.TaxByCode(l.Tax);
            if (t.Blocked) throw new ArgumentException(L.T("Tax {0} is frozen", t.Code));
            return [t.Id];
        }
        return m.ResolveTaxes(defaultTaxIds, contact, use).Select(t => t.Id).ToList();
    }

    public static PostingGroupKind GroupKind(string kind) => L.Norm(kind) switch
    {
        "gen-bus" or "Gen. business posting group" => PostingGroupKind.GenBus, "gen-prod" or ("Gen. product posting group" or "Gen. product posting group (alias)") => PostingGroupKind.GenProd,
        "inventory" or ("Inventory posting group" or "Inventory posting group (alias)") => PostingGroupKind.Inventory,
        _ => throw new ArgumentException(L.T("Unknown kind: {0} (gen-bus / gen-prod / inventory)", kind))
    };

    public static string GroupKindName(PostingGroupKind k) => k switch
    {
        PostingGroupKind.GenBus => L.T("Gen. business posting group"), PostingGroupKind.GenProd => L.T("Gen. product posting group"), _ => L.T("Inventory posting group")
    };

    public static List<GroupCode> Groups(BcMaster m, PostingGroupKind k) => k switch
    {
        PostingGroupKind.GenBus => m.GenBusGroups, PostingGroupKind.GenProd => m.GenProdGroups, _ => m.InvGroups
    };

    /// Create a posting group (the API's PUT creates it if missing and changes the description if it exists). The code is trimmed, can't be empty, and can't be changed once created.
    public static GroupCode PutGroup(BcMaster m, GroupReq r)
    {
        var k = GroupKind(r.Kind);
        var code = r.Code?.Trim() ?? "";
        return Groups(m, k).Any(x => x.Code == code) ? SetGroupDescription(m, k, code, r.Description) : AddGroup(m, k, code, r.Description);
    }

    public static GroupCode AddGroup(BcMaster m, PostingGroupKind k, string code, string? description)
    {
        code = code?.Trim() ?? "";
        var list = Groups(m, k);
        var name = GroupKindName(k);
        if (code == "") throw new ArgumentException(L.T("{0}: a code is required", name));
        if (list.Any(x => x.Code == code)) throw new ArgumentException(L.T("{0} {1} already exists", name, code));
        var g = new GroupCode { Id = m.NextId(), Code = code, Description = description?.Trim() ?? "" };
        list.Add(g);
        m.Log(name, code, name, null, g.Description == "" ? code : $"{code} {g.Description}", L.T("Created"));
        return g;
    }

    public static GroupCode SetGroupDescription(BcMaster m, PostingGroupKind k, string code, string? description)
    {
        var name = GroupKindName(k);
        var g = Groups(m, k).FirstOrDefault(x => x.Code == code) ?? throw new ArgumentException(L.T("{0} not found: {1}", name, code));
        if (description == null) return g;
        description = description.Trim();
        m.Log(name, code, L.T("Description"), g.Description == "" ? null : g.Description, description == "" ? null : description);
        g.Description = description;
        return g;
    }

    /// Where a posting group is used: master data (parties, items, templates, charges), posting setup rows, unposted and posted documents. Checked before deleting, and also listed on the posting groups page.
    public static List<GroupUse> GroupUses(GlBook gl, PostingGroupKind k, string code)
    {
        var m = gl.M;
        var uses = k switch
        {
            PostingGroupKind.GenBus => new List<GroupUse>
            {
                new(L.T("Customer/vendor"), m.Contacts.ScanAll().Count(c => c.GenBus == code)),
                new(L.T("General posting setup"), m.GeneralSetups.Count(s => s.GenBus == code)),
                new(L.T("Invoice drafts"), m.InvoiceDrafts.ScanAll().Count(d => d.GenBus == code)),
                new(L.T("Inventory documents"), m.InvDocs.ScanAll().Count(d => d.GenBus == code)),
                new(L.T("Posted documents"), gl.Docs.ScanAll().Count(d => d.GenBus == code)),
            },
            PostingGroupKind.GenProd => new List<GroupUse>
            {
                new(L.T("Item"), m.Items.ScanAll().Count(i => i.GenProd == code)),
                new(L.T("Item template"), m.Templates.Count(t => t.GenProd == code)),
                new(L.T("Item charges"), m.ItemCharges.Count(c => c.GenProd == code)),
                new(L.T("General posting setup"), m.GeneralSetups.Count(s => s.GenProd == code)),
            },
            _ => new List<GroupUse>
            {
                new(L.T("Item"), m.Items.ScanAll().Count(i => i.InvGroup == code)),
                new(L.T("Item template"), m.Templates.Count(t => t.InvGroup == code)),
                new(L.T("Inventory posting setup"), m.InventorySetups.Count(s => s.InvGroup == code)),
            },
        };
        return uses.Where(u => u.Count > 0).ToList();
    }

    /// Delete a posting group: only one used nowhere can be deleted (where it is used is listed in the error).
    public static GroupCode DeleteGroup(GlBook gl, PostingGroupKind k, string code)
    {
        var m = gl.M;
        var name = GroupKindName(k);
        var list = Groups(m, k);
        var g = list.FirstOrDefault(x => x.Code == code) ?? throw new ArgumentException(L.T("{0} not found: {1}", name, code));
        if (GroupUses(gl, k, code) is { Count: > 0 } used)
            throw new ArgumentException(L.T("{0} {1} is still in use and cannot be deleted: {2}", name, code, string.Join(L.T(" / "), used.Select(u => L.T("{0} {1} items", u.What, u.Count)))));
        list.Remove(g);
        m.Log(name, code, name, g.Description == "" ? code : $"{code} {g.Description}", null, L.T("Deleted"));
        return g;
    }

    public static VatSettings SetVatSettings(BcMaster m, VatSettingsReq r)
    {
        var v = m.Vat;
        if (r.UseVatDate is { } u) { m.Log(L.T("General ledger setup"), L.T("General ledger setup"), L.T("Use VAT date"), v.UseVatDate ? L.T("Yes") : L.T("No"), u ? L.T("Yes") : L.T("No")); v.UseVatDate = u; }
        if (r.MaxVatDifference is { } d) { m.Log(L.T("General ledger setup"), L.T("General ledger setup"), L.T("Maximum VAT difference"), v.MaxVatDifference.ToString("N2"), d.ToString("N2")); v.MaxVatDifference = d; }
        if (r.SettlementAccount != null) { var a = Acc(m, r.SettlementAccount); m.Log(L.T("General ledger setup"), L.T("General ledger setup"), L.T("VAT settlement account"), m.Code(v.SettlementAccountId), m.Code(a)); v.SettlementAccountId = a; }
        return v;
    }

    /// Create or replace a VAT statement (template / name) and all its lines.
    public static List<VatStatementLine> PutVatStatement(BcMaster m, string template, string name, VatStatementReq r)
    {
        if (m.VatStatementTemplates.All(t => t.Code != template)) m.VatStatementTemplates.Add(new GroupCode { Id = m.NextId(), Code = template, Description = template == "VAT" ? L.T("VAT statement") : template });
        var n = m.VatStatementNames.FirstOrDefault(x => x.Template == template && x.Name == name);
        if (n == null) m.VatStatementNames.Add(n = new VatStatementName { Template = template, Name = name });
        if (r.Description != null) n.Description = r.Description;
        var lines = r.Lines.Select((l, i) => new VatStatementLine
        {
            Template = template, Statement = name, LineNo = (i + 1) * 10000, RowNo = l.RowNo ?? "", Description = l.Description ?? "",
            Type = L.Norm(l.Type) switch
            {
                "account" or "Account totaling" => VatStmtLineType.AccountTotaling, "vat-entry" or "VAT entry totaling" => VatStmtLineType.VatEntryTotaling,
                "row" or "Row totaling" => VatStmtLineType.RowTotaling, "description" or "Description" => VatStmtLineType.Description,
                "tag" or "Tag totaling" => VatStmtLineType.TagTotaling, "formula" or "Formula" => VatStmtLineType.Formula,
                "carry-forward" or "Carry forward" => VatStmtLineType.CarryForward,
                _ => throw new ArgumentException(L.T("Unknown line type: {0} (account / vat-entry / tag / row / formula / carry-forward / description)", l.Type))
            },
            AccountTotaling = l.AccountTotaling ?? "", PostingType = VatText.ParsePostingType(l.PostingType),
            TaxCodes = l.TaxCodes ?? "",
            AmountType = L.Norm(l.AmountType) switch
            {
                null or "amount" or "Tax amount" => VatAmountType.Amount, "base" or "Tax base" => VatAmountType.Base,
                "non-deductible" or "Non-deductible tax amount" => VatAmountType.NonDeductible,
                _ => throw new ArgumentException(L.T("Unknown amount type: {0} (base / amount / non-deductible)", l.AmountType))
            },
            RowTotaling = l.RowTotaling ?? "", CalcOpposite = l.CalcOppositeSign, Print = l.Print, BoxNo = l.BoxNo ?? "",
            Tags = l.Tags ?? "", Formula = l.Formula ?? "", CarryBox = l.CarryBox ?? ""
        }).ToList();
        m.VatStatementLines.RemoveAll(x => x.Template == template && x.Statement == name);
        m.VatStatementLines.AddRange(lines);
        m.Log(L.T("VAT statement"), $"{template} / {name}", L.T("Row"), null, L.T("{0} rows", lines.Count), L.T("Changed"));
        return lines;
    }

    public static PartyGroup PutPartyGroup(BcMaster m, List<PartyGroup> list, PartyGroupReq r)
    {
        var g = list.FirstOrDefault(x => x.Code == r.Code);
        var isNew = g == null;
        if (g == null) list.Add(g = new PartyGroup { Id = m.NextId(), Code = r.Code });
        var old = g.AccountId;
        g.AccountId = Acc(m, r.Account);
        m.Log(list == m.CustomerGroups ? L.T("Customer posting group") : L.T("Vendor posting group"), g.Code, list == m.CustomerGroups ? L.T("Receivable account") : L.T("Payable account"), m.Code(old), m.Code(g.AccountId), isNew ? L.T("Created") : L.T("Changed"));
        return g;
    }

    /// The description and alternative groups of a customer / vendor posting group. The alternative groups must be other groups of the same kind, any number; what is given is the whole table (it replaces the old one).
    public static PartyGroup PutPartyGroupAlternatives(BcMaster m, bool customer, PartyGroupAltReq r)
    {
        var (list, table) = customer ? (m.CustomerGroups, L.T("Customer posting group")) : (m.VendorGroups, L.T("Vendor posting group"));
        var g = list.FirstOrDefault(x => x.Code == r.Code) ?? throw new ArgumentException(L.T("{0} not found: {1}", table, r.Code));
        var alts = r.Alternatives.Select(a => a.Trim()).Where(a => a != "").Distinct().ToList();
        foreach (var a in alts)
        {
            if (a == g.Code) throw new ArgumentException(L.T("{0} {1} cannot be its own alternative group", table, g.Code));
            if (list.All(x => x.Code != a)) throw new ArgumentException(L.T("{0} not found: {1}", table, a));
        }
        if (r.Description != null && r.Description.Trim() != g.Description)
        {
            m.Log(table, g.Code, L.T("Description"), g.Description, r.Description.Trim());
            g.Description = r.Description.Trim();
        }
        if (!alts.SequenceEqual(g.Alternatives))
        {
            m.Log(table, g.Code, L.T("Alternative group"), string.Join(L.T(" / "), g.Alternatives), string.Join(L.T(" / "), alts));
            g.Alternatives = alts;
        }
        return g;
    }

    // ---------- documents ----------
    public static GlDoc Post(GlBook gl, DocReq r)
    {
        var m = gl.M;
        var kind = r.Type switch
        {
            "purchase" => GlKind.PurchaseInvoice, "sale" => GlKind.SalesInvoice, "adjustment" => GlKind.Adjustment,
            "transfer" => GlKind.Transfer, "manual" => GlKind.Journal, "receipt" => GlKind.PurchaseReceipt,
            "shipment" => GlKind.SalesShipment, "prod-consume" => GlKind.ProductionConsumption, "prod-output" => GlKind.ProductionOutput,
            _ => throw new ArgumentException(L.T("Unknown document type: {0} (purchase / receipt / sale / shipment / adjustment / transfer / prod-consume / prod-output / manual)", r.Type))
        };
        var d = gl.NewDoc(kind, r.Date);
        d.Dept = r.Dept; d.Project = r.Project; d.VatDate = r.VatDate;
        // Document date: blank (or the posting date) = the posting date; the due date below counts from it.
        d.DocumentDate = GlBook.DocDate(r.DocumentDate, r.Date);
        d.Salesperson = GlBook.PersonCode(m, r.Salesperson);
        d.ShipTo = GlBook.AddressText(r.ShipTo); d.BillTo = GlBook.AddressText(r.BillTo);
        if (r.ReasonCode != null && m.ReasonCodes.All(x => x.Code != r.ReasonCode)) throw new ArgumentException(L.T("Reason code not found: {0}", r.ReasonCode));
        d.ReasonCode = r.ReasonCode;
        if (r.Location != null) d.LocationId = m.RequireLocationId(r.Location, L.T("Document {0}", r.Type));
        if (r.ToLocation != null) d.ToLocationId = m.RequireLocationId(r.ToLocation, L.T("To warehouse"));
        if (kind is GlKind.PurchaseInvoice or GlKind.SalesInvoice or GlKind.PurchaseReceipt or GlKind.SalesShipment)
            d.ContactId = ContactId.From(NamedContact(m.Contacts, r.Contact ?? throw new ArgumentException(L.T("Customer/vendor is required")), L.T("Customer/vendor")).Id);
        if (kind == GlKind.Transfer && (d.ToLocationId == 0 || d.ToLocationId == d.LocationId)) throw new ArgumentException(L.T("To warehouse is required and cannot be the same as from warehouse"));
        if (kind is GlKind.PurchaseInvoice or GlKind.SalesInvoice or GlKind.PurchaseReceipt or GlKind.SalesShipment)
        {
            // Currency and payment terms: the document's, else the customer's / vendor's card (BC copies them onto the document).
            var c = m.ContactById(d.ContactId)!;
            (d.GenBus, d.PartyGroup) = DocGroups(m, c, kind is GlKind.SalesInvoice or GlKind.SalesShipment, r.GenBus, r.PartyGroup);
            d.Currency = r.CurrencyCode ?? c.Currency;
            if (d.Currency != "") gl.Cur(d.Currency);
            // Exchange rate typed on the document (foreign currency only); blank = the rate table's on the posting date.
            d.EnteredRate = GlBook.EnteredRate(r.CurrencyRate, d.Currency);
            // Parallel currency rate typed on the document (1 local currency = ? parallel currency); a currency left out = the rate table's.
            d.ParallelRates = GlBook.ParallelRatesOf(m, r.ParallelRates);
            // Prices including tax (invoices only; receipts / shipments carry no tax). Not given = excluding tax, as before.
            d.PricesIncludeTax = r.PricesIncludeTax == true && kind is GlKind.PurchaseInvoice or GlKind.SalesInvoice;
            d.PaymentTerms = r.PaymentTermsCode ?? c.PaymentTerms;
            d.ExtDocNo = r.ExternalDocNo ?? "";
            d.Comment = r.Comment ?? "";
            if (r.PaymentTermsCode != null && gl.Terms(r.PaymentTermsCode) is { } t)
            {
                var from = d.DocumentDate ?? r.Date;
                d.DueDate = DateFormula.Calc(t.DueDateCalc, from);
                if (t.DiscountPct != 0) { d.PmtDiscDate = DateFormula.Calc(t.DiscountDateCalc, from); d.PmtDiscPct = t.DiscountPct; }
            }
            if (r.DueDate != null) d.DueDate = r.DueDate;
        }
        // Remarks on the other kinds too (transfers, adjustments, vouchers, ...): the document keeps what was entered.
        if (r.Comment != null && d.Comment == "") d.Comment = r.Comment;
        foreach (var l in r.Lines)
        {
            if (kind == GlKind.Journal)
            {
                if (l.Bank != null)
                {
                    var bank = gl.Bank(l.Bank);
                    var dmc = l.Debit - l.Credit;
                    d.Lines.Add(new GlLine
                    {
                        AccountId = AccountId.From(bank.AccountId), Debit = l.Debit, Credit = l.Credit, Memo = l.Memo ?? "",
                        Dept = l.Dept, Project = l.Project, BankAccountId = BankAccountId.From(bank.Id), BankCode = bank.Code, BankAmount = dmc,
                        AccType = LineAccountType.Bank, AccNo = bank.Code
                    });
                    continue;
                }
                var acc = Acc(m, l.Account ?? throw new ArgumentException(L.T("A voucher line needs an account")));
                if (gl.InfoOf(acc).Type != AccType.Posting) throw new ArgumentException(L.T("{0} is not a posting account", l.Account));
                if (l.Allocations is { Count: > 0 } al)
                {
                    m.RequireModuleFeature(ModuleFeature.Allocation, L.T("A voucher line cannot be allocated"));
                    // Allocation: one line becomes a line per share (account and dimensions from the share).
                    var sign = l.Debit != 0 ? 1 : -1;
                    foreach (var (a, amt) in GlBook.Allocate(l.Debit != 0 ? l.Debit : l.Credit, al.Select(x => new Alloc(x.Account, x.Percent, x.Dept, x.Project)).ToList()))
                    {
                        var share = Acc(m, a.Account);
                        if (gl.InfoOf(share).Type != AccType.Posting) throw new ArgumentException(L.T("Allocation account {0} is not a posting account", a.Account));
                        d.Lines.Add(new GlLine
                        {
                            AccountId = AccountId.From(share), Debit = sign > 0 ? amt : 0, Credit = sign < 0 ? amt : 0,
                            Memo = L.T("{0} (allocation {1}%)", l.Memo, a.Percent), Dept = a.Dept, Project = a.Project,
                            AccType = LineAccountType.GL, AccNo = m.Code(share)
                        });
                    }
                    d.Origin = L.T("Allocation");
                    continue;
                }
                var glLine = new GlLine
                {
                    AccountId = AccountId.From(acc), Debit = l.Debit, Credit = l.Credit, Memo = l.Memo ?? "", Dept = l.Dept, Project = l.Project,
                    AccType = LineAccountType.GL, AccNo = m.Code(acc)
                };
                if (l.GenPostingType != null)
                {
                    glLine.VatPostingType = VatText.ParsePostingType(l.GenPostingType);
                    glLine.TaxIds = l.Taxes != null ? ResolveTaxCodes(m, l.Taxes)
                        : l.Tax != null ? [m.TaxByCode(l.Tax).Id]
                        : throw new ArgumentException(L.T("A voucher line with tax needs a tax type (tax or taxes)"));
                    glLine.VatBaseOnLine = l.VatBaseAmount;
                }
                d.Lines.Add(glLine);
                continue;
            }
            if (kind == GlKind.PurchaseInvoice && l.Item == null && l.Account != null && l.Charge == null && l.ReceiptNo == null && l.ShipmentNo == null)
            {
                d.Lines.Add(PurchaseAccountLine(m, l));
                continue;
            }
            if (l.Charge != null) { d.Lines.Add(InventoryCostOps.ChargeLine(gl, d, l)); continue; }
            if (l.ReceiptNo != null) { d.Lines.Add(InventoryCostOps.ReceiptLine(gl, d, l)); continue; }
            if (l.ShipmentNo != null) { d.Lines.Add(InventoryCostOps.ShipmentLine(gl, d, l)); continue; }
            var item = FindItem(m, l.Item ?? throw new ArgumentException(L.T("A line needs an item")));
            if (kind != GlKind.Adjustment && l.Qty <= 0) throw new ArgumentException(L.T("Quantity must be greater than 0"));
            // Item tracking: one document line per lot / serial.
            var inbound = kind is GlKind.PurchaseInvoice or GlKind.PurchaseReceipt or GlKind.ProductionOutput || (kind == GlKind.Adjustment && l.Qty > 0);
            var given = l.Tracking ?? (l.Lot != null || l.Serial != null ? [new TrackReq(l.Lot, l.Serial, l.Expiry, Math.Abs(l.Qty))] : null);
            var parts = item.Type == ItemType.Inventory ? gl.TrackingParts(item, l.Qty, inbound, d.LocationId, given) : [new TrackPart(l.Qty, null, null, null)];
            var contact = m.ContactById(d.ContactId);
            var use = kind is GlKind.SalesInvoice or GlKind.SalesCreditMemo or GlKind.SalesShipment ? TaxUse.Sale : TaxUse.Purchase;
            var lineTaxIds = kind is not (GlKind.PurchaseInvoice or GlKind.SalesInvoice) ? []
                : ResolveLineTaxes(m, l, use == TaxUse.Sale ? item.SalesTaxIds : item.PurchaseTaxIds, contact, use);
            int? offsetOverrideId = !string.IsNullOrWhiteSpace(l.OffsetAccount) ? Acc(m, l.OffsetAccount) : null;
            foreach (var part in parts)
                d.Lines.Add(new GlLine
                {
                    ItemId = ItemId.From(item.Id), Qty = part.Qty,
                    Price = l.Price != 0 ? l.Price
                        : kind is GlKind.SalesInvoice or GlKind.SalesShipment ? gl.PriceFor(OrderSide.Sales, item, d.ContactId, d.Currency, l.Qty, r.Date) ?? gl.EffectivePriceIn(item, d.Currency, r.Date, d.EnteredRate)
                        : kind is GlKind.PurchaseInvoice or GlKind.PurchaseReceipt ? gl.ResolvePurchasePrice(item, d.ContactId, d.Currency, l.Qty, r.Date)
                        : 0,
                    LineDiscountPct = GlBook.DiscPct(l.LineDiscountPct),
                    Dept = l.Dept, Project = l.Project, LotNo = part.Lot, SerialNo = part.Serial, Expiry = part.Expiry, Memo = l.Memo ?? "",
                    TaxIds = lineTaxIds.ToList(),
                    VatBase = l.VatBaseAmount,
                    SourceIleNos = l.SourceIleNos,
                    SourceShare = l.SourceIleNos is { Count: > 0 } && l.Qty != 0 ? Math.Abs(part.Qty) / Math.Abs(l.Qty) : 1m,
                    OffsetAccountOverrideId = offsetOverrideId,
                    CostAmount = (kind is GlKind.Adjustment or GlKind.ProductionOutput) && l.Qty > 0 && l.CostAmount is decimal ca ? gl.RoundLcy(ca * part.Qty / l.Qty) : null
                });
        }
        return Posted(gl, d);
    }

    /// A G/L account line on a purchase invoice (BC: purchase invoice line Type = G/L Account): the account, amount (qty x price; the price may be
    /// negative, crediting the account), tax, dept / project and description, built as a purchase debit note's account line is
    /// (GlBook.PostCore posts it the same way). Taxes only as given on the line (none given = no tax); nothing is defaulted.
    static GlLine PurchaseAccountLine(BcMaster m, LineReq l)
    {
        var acc = Acc(m, l.Account!);
        if (l.Qty < 0) throw new ArgumentException(L.T("Quantity of account line {0} cannot be less than 0", l.Account));
        if (l.Price == 0) throw new ArgumentException(L.T("Amount of account line {0} cannot be 0", l.Account));
        var taxIds = l.Taxes == null && l.Tax == null ? new List<int>() : ResolveLineTaxes(m, l, [], null, TaxUse.Purchase);
        if (l.Price < 0 && taxIds.Select(id => m.Tax(id)!).FirstOrDefault(t => t.AmountType is TaxAmountType.Fixed or TaxAmountType.FullTax) is { } bad)
            throw new ArgumentException(L.T("Account line {0} has a negative amount: tax type {1} is {2} and cannot be used on negative lines", l.Account, bad.Code, bad.AmountType.Text()));
        return new GlLine
        {
            AccountId = AccountId.From(acc), Qty = l.Qty == 0 ? 1 : l.Qty, Price = l.Price, LineDiscountPct = GlBook.DiscPct(l.LineDiscountPct),
            TaxIds = taxIds, VatBase = l.VatBaseAmount,
            Memo = l.Memo ?? "", Dept = l.Dept, Project = l.Project
        };
    }

    /// Credit memo for an invoice, reversal for a manual journal, an adjustment, a receipt/shipment or a transfer.
    public static GlDoc Reverse(GlBook gl, string no, ReverseReq? r, List<GlBook.ReturnLineReq>? partialLines = null)
    {
        var orig = gl.Doc(no) ?? throw new ArgumentException(L.T("Document not found: {0}", no));
        if (orig.AppliesToDocId != 0) throw new ArgumentException(L.T("{0} is itself a reversal document", no));
        if (GlBook.IsBill(orig)) throw new ArgumentException(L.T("{0} is an expense document: click \"Reverse\" on the document, which also reverses the customer/vendor entries", no));
        if (orig.Kind == GlKind.PurchaseReceipt && partialLines == null && gl.M.Orders.AnyReceiptDoc(no))
            throw new ArgumentException(L.T("{0} was received from a purchase order: click \"Reverse\" on the document, which also returns the received quantity on the order", no));
        if (orig.Kind == GlKind.SalesShipment && partialLines == null && gl.M.Orders.AnyShipmentDoc(no))
            throw new ArgumentException(L.T("{0} was shipped from a sales order: click \"Reverse\" on the document, which also returns the shipped quantity on the order", no));
        if (partialLines == null && orig.Kind is not (GlKind.PurchaseReceipt or GlKind.SalesShipment) && gl.CorrectedBy(orig) is { } by)
            throw new ArgumentException(L.T("{0} was already reversed by {1}", no, by.No));
        if (r?.ReasonCode != null && gl.M.ReasonCodes.All(x => x.Code != r.ReasonCode)) throw new ArgumentException(L.T("Reason code not found: {0}", r.ReasonCode));
        var d = gl.Correction(orig, r?.Date ?? orig.Date, partialLines);
        d.Correction = r?.Correction ?? gl.CorrectionDefault;
        d.ReasonCode = r?.ReasonCode;
        return Posted(gl, d);
    }

    /// Partial sales or purchase return (creates and posts a partial Credit Memo applied to the original invoice).
    public static GlDoc PartialCreditMemo(GlBook gl, string origNo, PartialReturnReq r)
    {
        var orig = gl.Doc(origNo) ?? throw new Ledgerline.Domain.Platform.NotFoundDomainException(L.T("Document not found: {0}", origNo));
        if (r.ReasonCode != null && gl.M.ReasonCodes.All(x => x.Code != r.ReasonCode))
            throw new Ledgerline.Domain.Platform.ValidationDomainException(L.T("Reason code not found: {0}", r.ReasonCode));
        var cm = gl.PartialCreditMemo(orig, r.Date, r.Lines);
        cm.Correction = r.Correction ?? gl.CorrectionDefault;
        cm.ReasonCode = r.ReasonCode;
        return Posted(gl, cm);
    }

    static GlDoc Posted(GlBook gl, GlDoc d)
    {
        if (gl.Post(d) is { } err) { gl.Docs.Remove(d); throw new ArgumentException(err); }
        return d;
    }

    // ---------- G/L features ----------
    public static Account AddGlAccount(GlBook gl, AccountReq r)
    {
        if (L.Norm(r.Type) is "end-total" or "End-total" or "total" or "Total" && string.IsNullOrWhiteSpace(r.Totaling))
            throw new ArgumentException(L.T("End-total and total rows need a totaling range, e.g. 1000..1999"));
        var kind = string.IsNullOrWhiteSpace(r.Kind) ? (AccKind?)null : AccKindText.Parse(r.Kind.Trim());
        var a = AddAccount(gl.M, r);
        var i = gl.InfoOf(a.Id);
        i.Type = L.Norm(r.Type) switch
        {
            null or "posting" or "Posting" or "Post" => AccType.Posting, "heading" or "Heading" => AccType.Heading,
            "begin-total" or "Begin-total" => AccType.BeginTotal, "end-total" or "End-total" => AccType.EndTotal, "total" or "Total" => AccType.Total,
            _ => throw new ArgumentException(L.T("Unknown account type: {0}", r.Type))
        };
        i.Totaling = r.Totaling ?? "";
        i.Dept = r.Dept; i.Project = r.Project;
        gl.M.Log(L.T("Account"), a.Code, L.T("Type"), null, i.Type.Text(), L.T("Created"));
        if (i.Type == AccType.Posting && kind is { } k) gl.SetKind(a.Id, k);
        else if (i.Type != AccType.Posting) { i.Kind = AccKind.None; i.IncomeStatement = false; }
        return a;
    }

    /// Blocked / Direct Posting on one account (BC G/L Account card). Only what the request names changes; each change is logged.
    public static AccInfo SetAccountSettings(GlBook gl, string code, AccountSettingsReq r)
    {
        var id = Acc(gl.M, code);
        var i = gl.InfoOf(id);
        if (i.Type != AccType.Posting && (r.Blocked == true || r.DirectPosting == false))
            throw new ArgumentException(L.T("{0} is a {1} account that is not posted: blocking and direct posting only apply to posting accounts", code, i.Type.Text()));
        static string Yes(bool v) => v ? L.T("Yes") : L.T("No");
        if (r.Blocked is { } b && b != i.Blocked)
        {
            gl.M.Log(L.T("Account"), code, L.T("Blocked"), Yes(i.Blocked), Yes(b));
            i.Blocked = b;
        }
        if (r.DirectPosting == true && gl.KindOf(id).IsControl())
            throw new ArgumentException(L.T("{0} is a control account of type \"{1}\" posted by a sub-ledger; direct posting cannot be turned on", code, gl.KindOf(id).Text()));
        if (r.DirectPosting is { } dp && dp != i.DirectPosting && !gl.KindOf(id).IsControl())
        {
            gl.M.Log(L.T("Account"), code, L.T("Direct posting"), Yes(i.DirectPosting), Yes(dp));
            i.DirectPosting = dp;
        }
        if (r.FxValuationAccount != null)
        {
            // "" clears it.
            var fx = r.FxValuationAccount == "" ? 0 : Acc(gl.M, r.FxValuationAccount);
            if (fx == id) throw new ArgumentException(L.T("The exchange rate adjustment account of {0} cannot be itself: the revaluation difference goes to a separate adjustment account; the control account only receives sub-ledger entries", code));
            if (fx != 0 && gl.InfoOf(fx).Type != AccType.Posting) throw new ArgumentException(L.T("{0} is not a posting account", r.FxValuationAccount));
            if (fx != i.FxValuationAccountId)
            {
                gl.M.Log(L.T("Account"), code, L.T("Exchange rate adjustment account"), i.FxValuationAccountId == 0 ? null : gl.M.Code(i.FxValuationAccountId), fx == 0 ? null : gl.M.Code(fx));
                i.FxValuationAccountId = fx;
            }
        }
        return i;
    }

    public static string SetDefaultDims(GlBook gl, DimDefaultReq r)
    {
        var m = gl.M;
        if (r.Dept != null || r.Project != null) m.RequireModuleFeature(ModuleFeature.DimensionRules, L.T("Cannot have default dimensions"));
        switch (r.Table)
        {
            case "account":
                var i = gl.InfoOf(Acc(m, r.Key));
                m.Log(L.T("Default dimensions"), L.T("Account {0}", r.Key), L.T("Department"), i.Dept, r.Dept); m.Log(L.T("Default dimensions"), L.T("Account {0}", r.Key), L.T("Project"), i.Project, r.Project);
                i.Dept = r.Dept; i.Project = r.Project; break;
            case "item":
                var it = FindItem(m, r.Key); var od = gl.ItemDims.Get(it.Id);
                m.Log(L.T("Default dimensions"), L.T("Item {0}", it.Name), L.T("Department"), od.Dept, r.Dept); m.Log(L.T("Default dimensions"), L.T("Item {0}", it.Name), L.T("Project"), od.Project, r.Project);
                gl.ItemDims.Set(it.Id, (r.Dept, r.Project)); break;
            case "contact":
                var c = NamedContact(m.Contacts, r.Key, L.T("Customer/vendor")); var oc = gl.ContactDims.Get(c.Id);
                m.Log(L.T("Default dimensions"), L.T("Customer/vendor {0}", c.Name), L.T("Department"), oc.Dept, r.Dept); m.Log(L.T("Default dimensions"), L.T("Customer/vendor {0}", c.Name), L.T("Project"), oc.Project, r.Project);
                gl.ContactDims.Set(c.Id, (r.Dept, r.Project)); break;
            default: throw new ArgumentException(L.T("table must be account / item / contact"));
        }
        return L.T("{0}: department {1}, project {2}", r.Key, r.Dept ?? "-", r.Project ?? "-");
    }

    public static void SetBudget(GlBook gl, BudgetReq r)
    {
        gl.M.RequireModuleFeature(ModuleFeature.Budget);
        var acc = Acc(gl.M, r.Account);
        var month = DateTime.Parse(r.Month + "-01");
        var old = gl.Budget.FirstOrDefault(b => b.AccountId == acc && b.Month == month && b.Dept == r.Dept);
        gl.M.Log(L.T("Budgets"), $"{r.Account} {r.Month}{(r.Dept == null ? "" : " " + r.Dept)}", L.T("Amount"), old?.Amount.ToString("N2"), r.Amount.ToString("N2"), old == null ? L.T("Created") : L.T("Changed"));
        gl.SetBudget(acc, month, r.Amount, r.Dept);
    }

    public static void SetPeriod(GlBook gl, PeriodReq r)
    {
        if (r.From is { } f) { gl.M.Log(L.T("General ledger setup"), L.T("General ledger setup"), L.T("Allow posting from"), gl.AllowFrom.ToString("yyyy-MM-dd"), f.ToString("yyyy-MM-dd")); gl.AllowFrom = f; }
        if (r.To is { } t) { gl.M.Log(L.T("General ledger setup"), L.T("General ledger setup"), L.T("Allow posting to"), gl.AllowTo.ToString("yyyy-MM-dd"), t.ToString("yyyy-MM-dd")); gl.AllowTo = t; }
    }

    public static void SetSettings(GlBook gl, SettingsReq r)
    {
        if (r.ShowReversed is { } v) { gl.M.Log(L.T("General ledger setup"), L.T("General ledger setup"), L.T("Show reversed"), gl.ShowReversed ? L.T("On") : L.T("Off"), v ? L.T("On") : L.T("Off")); gl.ShowReversed = v; }
        if (r.CorrectionDefault is { } c) { gl.M.Log(L.T("General ledger setup"), L.T("General ledger setup"), L.T("Reversal default"), gl.CorrectionDefault ? L.T("Negative") : L.T("Opposite direction"), c ? L.T("Negative") : L.T("Opposite direction")); gl.CorrectionDefault = c; }
    }
}
