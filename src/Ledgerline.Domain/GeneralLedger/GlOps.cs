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
/// 仓库: name and code, then the BC card's 常规 / 通信 fields. A null field is left as it is (on add: blank).
public record LocationReq(string Name, string? Code = null,
    string? Name2 = null, string? Address = null, string? Address2 = null, string? City = null, string? PostCode = null,
    string? County = null, string? Country = null, string? Contact = null,
    string? Phone = null, string? Fax = null, string? Email = null, string? HomePage = null);
/// Kind: 科目类型 of a posting account (AccKind name or its Chinese text); left out, the code suggests it.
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

/// 只有代码和说明的三种过账组。
public enum PostingGroupKind { GenBus, GenProd, Inventory }

/// 一个过账组被用到的地方：哪类数据（客户、商品……）、几条。
public record GroupUse(string What, int Count);
public record VatStmtLineReq(string? RowNo, string? Description, string Type, string? AccountTotaling = null, string? PostingType = null,
    string? TaxCodes = null, string? AmountType = null, string? RowTotaling = null,
    bool CalcOppositeSign = false, bool Print = true, string? BoxNo = null, string? Tags = null, string? Formula = null, string? CarryBox = null);
public record VatStatementReq(string? Description, List<VatStmtLineReq> Lines);
public record VatPeriodsReq(int Year);
public record VatReturnReq(string Period, string? Template = null, string? Statement = null);
public record VatSettleReq(DateTime From, DateTime To, DateTime? PostingDate = null, string? DocNo = null, bool Post = false);
public record PartyGroupReq(string Code, string Account);
/// 客户 / 供应商过账组的说明（null = 不改）和备选组（整张表）。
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
/// One item charge assignment line: item ledger entry no. and 分配数量 (Qty. to Assign).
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
        ?? throw new ArgumentException($"找不到{what}：{key}");

    /// 往来方按名找：名称完全相同的第一个，否则名称包含 key 的第一个（和 Find 同义，走表的查询，不整表扫描）。
    public static Contact NamedContact(IContactTable contacts, string key, string what) =>
        contacts.FindNamed(key) ?? throw new ArgumentException($"找不到{what}：{key}");

    public static T Named<T>(IEnumerable<T> list, Func<T, string> name, string key, string what) => Find(list, name, key, what);

    internal static int Acc(BcMaster m, string? code) => code == null ? 0
        : m.Accounts.FirstOrDefault(a => a.Code == code)?.Id ?? throw new ArgumentException($"找不到科目：{code}");

    /// 过账组只能用已经建好的（在过账组页新建，不会用到时自动建）；null 或 "" 是空组。
    internal static string Group(BcMaster m, List<GroupCode> list, string? code)
    {
        if (string.IsNullOrEmpty(code)) return "";
        if (list.All(g => g.Code != code))
            throw new ArgumentException($"找不到{(list == m.GenBusGroups ? "一般业务过账组" : list == m.GenProdGroups ? "一般产品过账组" : "存货过账组")}：{code}，先在过账组里新建");
        return code;
    }

    /// 单据上改的过账组：一般业务过账组要在「一般业务过账组」里，客户 / 供应商过账组要在对应的表里；和卡片上一样或没给 = null（照卡片）。
    /// 备选组只在单据上选组时查（<see cref="RequireAlternative"/>），过账不查：取消、更正带原单的组，备选组后来改了也要能过。
    internal static (string? Bus, string? Party) DocGroups(BcMaster m, Contact c, bool sales, string? bus, string? party)
    {
        bus = string.IsNullOrWhiteSpace(bus) ? null : bus.Trim();
        party = string.IsNullOrWhiteSpace(party) ? null : party.Trim();
        if (bus != null && m.GenBusGroups.All(g => g.Code != bus)) throw new ArgumentException($"找不到一般业务过账组：{bus}");
        var (groups, kind, card) = sales ? (m.CustomerGroups, "客户", c.CustomerGroup) : (m.VendorGroups, "供应商", c.VendorGroup);
        if (party != null && groups.All(g => g.Code != party)) throw new ArgumentException($"找不到{kind}过账组：{party}");
        return (bus == c.GenBus ? null : bus, party == card ? null : party);
    }

    /// 单据上的客户 / 供应商过账组只能是卡片上的组或它的备选组（照 BC）；party = null 是照卡片。
    internal static void RequireAlternative(BcMaster m, Contact c, bool sales, string? party)
    {
        var (groups, kind, card) = sales ? (m.CustomerGroups, "客户", c.CustomerGroup) : (m.VendorGroups, "供应商", c.VendorGroup);
        if (party != null && party != card && groups.FirstOrDefault(g => g.Code == card)?.Alternatives.Contains(party) != true)
            throw new ArgumentException($"{party} 不是{kind}过账组 {card ?? "（空）"} 的备选组");
    }


    // ---------- master data ----------
    public static Account AddAccount(BcMaster m, AccountReq r)
    {
        if (m.Accounts.Any(a => a.Code == r.Code)) throw new ArgumentException($"科目 {r.Code} 已有");
        var a = new Account { Id = m.NextId(), Code = r.Code, Name = r.Name };
        m.Accounts.Add(a);
        m.Log("科目", a.Code, "名称", null, a.Name, "新增");
        return a;
    }

    public static Account RenameAccount(BcMaster m, string code, string name)
    {
        var a = m.Accounts.FirstOrDefault(x => x.Code == code) ?? throw new ArgumentException($"找不到科目：{code}");
        m.Log("科目", a.Code, "名称", a.Name, name);
        a.Name = name;
        return a;
    }

    /// 删除科目: never an account with entries. With 总账设置 · 检查科目使用情况 on, also not one a setup row points to
    /// (posting groups, general / inventory setup, taxes, VAT settings, ...), which are listed in the error.
    public static Account DeleteAccount(GlBook gl, string code)
    {
        var m = gl.M;
        var a = m.Accounts.FirstOrDefault(x => x.Code == code) ?? throw new ArgumentException($"找不到科目：{code}");
        if (gl.Entries.AnyOnAccount(a.Id)) throw new ArgumentException($"科目 {a.Label} 已有分录，不能删除");
        if (m.GlSetup.CheckGlAccountUsage && AccountUsage(m, a.Id) is { Count: > 0 } used)
            throw new ArgumentException($"总账设置开了「检查科目使用情况」：科目 {a.Label} 还被这些设置用到，不能删除：{string.Join("；", used.Take(10))}{(used.Count > 10 ? $" 等 {used.Count} 处" : "")}");
        m.Accounts.Remove(a);
        gl.Info.Remove(a.Id);
        m.Log("科目", a.Code, "科目", a.Label, null, "删除");
        return a;
    }

    static readonly Dictionary<string, string> UsageTables = new()
    {
        [nameof(BcMaster.GeneralSetups)] = "一般过账设置", [nameof(BcMaster.InventorySetups)] = "存货过账设置",
        [nameof(BcMaster.CustomerGroups)] = "客户过账组", [nameof(BcMaster.VendorGroups)] = "供应商过账组",
        [nameof(BcMaster.BankGroups)] = "银行账户过账组", [nameof(BcMaster.BankAccounts)] = "银行账户",
        [nameof(BcMaster.Taxes)] = "税种", [nameof(BcMaster.ItemCharges)] = "商品附加费", [nameof(BcMaster.Vat)] = "增值税设置",
        [nameof(BcMaster.Items)] = "商品", [nameof(BcMaster.Contacts)] = "往来方", [nameof(BcMaster.Currencies)] = "币种",
        ["Prepayment"] = "预付款设置",
    };

    /// Where an account is used in the setup tables: every setup row's account fields (names ending in AccId / AccountId),
    /// tax repartition lines included. Each hit reads "表 代码" in the accountant's words.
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
            var table = UsageTables.GetValueOrDefault(p.Name, "设置");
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
        if (string.IsNullOrWhiteSpace(newCode)) throw new ArgumentException($"{table}代码不能为空");
        var code = newCode.Trim();
        var item = list.FirstOrDefault(x => x.Id == id) ?? throw new ArgumentException($"找不到{table} #{id}");
        if (item.Code == code) return item;
        if (list.Any(x => x.Id != id && x.Code.Equals(code, StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException($"{table}代码 {code} 已被使用");
        var old = item.Code;
        item.Code = code;
        m.Log(table, $"#{id}", "代码", old, code);
        return item;
    }

    public static Account RenameAccountCode(BcMaster m, int id, string newCode) => RenameCode(m, m.Accounts, id, newCode, "科目");
    public static Location RenameLocationCode(BcMaster m, int id, string newCode) => RenameCode(m, m.Locations, id, newCode, "仓库");
    public static Contact RenameContactCode(BcMaster m, int id, string newCode) => RenameCode(m, m.Contacts.ScanAll(), id, newCode, "往来方");
    public static Item RenameItemCode(BcMaster m, int id, string newCode) => RenameCode(m, m.Items.ScanAll(), id, newCode, "商品");
    public static Tax RenameTaxCode(BcMaster m, int id, string newCode) => RenameCode(m, m.Taxes, id, newCode, "税种");
    public static FiscalPosition RenameFiscalPositionCode(BcMaster m, int id, string newCode) => RenameCode(m, m.FiscalPositions, id, newCode, "税务映射规则");

    public static Location AddLocation(BcMaster m, LocationReq r)
    {
        var code = string.IsNullOrWhiteSpace(r.Code) ? r.Name : r.Code.Trim();
        if (m.Locations.Any(l => l.Name == r.Name || l.Code == code)) throw new ArgumentException($"仓库 {r.Name} 已有");
        if (m.Locations.Count > 0 && !m.InvFeatureOn(InvFeature.MultiLocation))
            throw new Ledgerline.Domain.Platform.ValidationDomainException($"存货设置没有开「{InvFeature.MultiLocation.Text()}」：只能有一个仓库");
        var l = new Location { Id = m.NextId(), Code = code, Name = r.Name };
        SetLocationDetails(m, l, r, log: false);
        m.Locations.Add(l);
        m.Log("仓库", l.Code, "名称", null, l.Name, "新增");
        return l;
    }

    /// Edit a warehouse: name and code. The system Id stays, so stock and ledger entries keep pointing at it.
    public static Location SetLocation(BcMaster m, int id, LocationReq r)
    {
        var l = m.Locations.FirstOrDefault(x => x.Id == id) ?? throw new ArgumentException($"找不到仓库 #{id}");
        var name = r.Name?.Trim() ?? "";
        if (name.Length == 0) throw new ArgumentException("仓库名称不能为空");
        if (m.Locations.Any(x => x.Id != id && x.Name == name)) throw new ArgumentException($"仓库 {name} 已有");
        if (!string.IsNullOrWhiteSpace(r.Code)) RenameCode(m, m.Locations, id, r.Code, "仓库");
        if (l.Name != name)
        {
            m.Log("仓库", l.Code, "名称", l.Name, name);
            l.Name = name;
        }
        SetLocationDetails(m, l, r, log: true);
        return l;
    }

    /// The 常规 / 通信 fields: trimmed; the country must be one of the book's countries / regions.
    static void SetLocationDetails(BcMaster m, Location l, LocationReq r, bool log)
    {
        if (!string.IsNullOrWhiteSpace(r.Country) && m.Countries.Count > 0 && !m.Countries.Any(c => c.Code == r.Country.Trim()))
            throw new ArgumentException($"找不到国家/地区：{r.Country}");
        void F(string label, string? v, Func<string> get, Action<string> set)
        {
            if (v == null) return;
            var nv = v.Trim();
            var old = get();
            if (old == nv) return;
            set(nv);
            if (log) m.Log("仓库", l.Code, label, old, nv);
        }
        F("名称 2", r.Name2, () => l.Name2, v => l.Name2 = v);
        F("地址", r.Address, () => l.Address, v => l.Address = v);
        F("地址 2", r.Address2, () => l.Address2, v => l.Address2 = v);
        F("城市", r.City, () => l.City, v => l.City = v);
        F("邮政编码", r.PostCode, () => l.PostCode, v => l.PostCode = v);
        F("省/州", r.County, () => l.County, v => l.County = v);
        F("国家/地区", r.Country, () => l.Country, v => l.Country = v);
        F("联系人", r.Contact, () => l.Contact, v => l.Contact = v);
        F("电话", r.Phone, () => l.Phone, v => l.Phone = v);
        F("传真", r.Fax, () => l.Fax, v => l.Fax = v);
        F("电子邮件", r.Email, () => l.Email, v => l.Email = v);
        F("主页", r.HomePage, () => l.HomePage, v => l.HomePage = v);
    }

    public static ItemCategory AddCategory(BcMaster m, CategoryReq r)
    {
        if (m.Categories.Any(c => c.Code == r.Code)) throw new ArgumentException($"商品类别 {r.Code} 已有");
        ItemCategory? parent = null;
        if (r.Parent != null)
            parent = m.Categories.FirstOrDefault(c => c.Code == r.Parent) ?? throw new ArgumentException($"找不到上级类别：{r.Parent}");
        var c = new ItemCategory { Id = m.NextId(), Code = r.Code, ParentId = parent?.Id, Parent = parent?.Code, Description = r.Description ?? "" };
        m.Categories.Add(c);
        m.Log("商品类别", c.Code, "上级", null, c.Parent ?? "（无）", "新增");
        return c;
    }

    public static ItemCategory CategoryById(BcMaster m, int id) =>
        m.Categories.FirstOrDefault(c => c.Id == id) ?? throw new ArgumentException($"找不到商品类别 #{id}");

    /// 修改商品类别: code, description and parent. The parent may not be the category itself or one below it.
    /// Items, templates and child categories keep their copy of the code in step with the new one.
    public static ItemCategory SetCategory(BcMaster m, int id, CategoryReq r)
    {
        var c = CategoryById(m, id);
        var code = r.Code?.Trim() ?? "";
        if (code == "") throw new ArgumentException("商品类别代码不能为空");
        if (code != c.Code)
        {
            if (m.Categories.Any(x => x.Id != id && x.Code.Equals(code, StringComparison.OrdinalIgnoreCase)))
                throw new ArgumentException($"商品类别 {code} 已有");
            var old = c.Code;
            c.Code = code;
            foreach (var i in m.Items.OfCategoryId(id)) i.Category = code;
            foreach (var t in m.Templates.Where(t => t.CategoryId == id)) t.Category = code;
            foreach (var k in m.Categories.Where(k => k.ParentId == id)) k.Parent = code;
            m.Log("商品类别", code, "代码", old, code);
        }
        ItemCategory? parent = null;
        if (!string.IsNullOrWhiteSpace(r.Parent))
        {
            parent = m.Categories.FirstOrDefault(x => x.Code == r.Parent) ?? throw new ArgumentException($"找不到上级类别：{r.Parent}");
            for (var p = parent; p != null; p = p.ParentId is { } pid ? m.Categories.FirstOrDefault(x => x.Id == pid) : null)
                if (p.Id == id) throw new ArgumentException($"上级类别不能是 {c.Code} 自己或它下面的类别");
        }
        if (parent?.Id != c.ParentId)
        {
            m.Log("商品类别", c.Code, "上级", c.Parent ?? "（无）", parent?.Code ?? "（无）");
            c.ParentId = parent?.Id;
            c.Parent = parent?.Code;
        }
        var desc = r.Description ?? c.Description;
        if (desc != c.Description) { m.Log("商品类别", c.Code, "说明", c.Description, desc); c.Description = desc; }
        return c;
    }

    /// 删除商品类别: not while items, templates or child categories still use it (each one named in the error).
    public static ItemCategory DeleteCategory(BcMaster m, int id)
    {
        var c = CategoryById(m, id);
        var used = new List<string>();
        used.AddRange(m.Categories.Where(k => k.ParentId == id).Select(k => $"下级类别 {k.Code}"));
        used.AddRange(m.Items.OfCategoryId(id).Select(i => $"商品 {i.No} {i.Name}"));
        used.AddRange(m.Templates.Where(t => t.CategoryId == id).Select(t => $"商品模板 {t.Code}"));
        if (used.Count > 0)
            throw new ArgumentException($"商品类别 {c.Code} 还被用到，不能删除：{string.Join("；", used.Take(10))}{(used.Count > 10 ? $" 等 {used.Count} 处" : "")}");
        m.Categories.Remove(c);
        m.Log("商品类别", c.Code, "类别", c.Code, null, "删除");
        return c;
    }

    /// Where an item is used: posted documents, item ledger entries, and every setup or document table of the book
    /// whose rows (or their lines) carry the item id. Each hit reads "表 编号" in the accountant's words.
    public static List<string> ItemUsage(GlBook gl, int itemId)
    {
        var hits = new List<string>();
        if (gl.Iles.AnyOfItem(itemId)) hits.Add("商品分类账分录");
        hits.AddRange(gl.Docs.ScanAll().Where(d => d.Lines.Any(l => l.ItemId.Value == itemId)).Select(d => $"单据 {d.No}"));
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

    static readonly Dictionary<string, string> ItemUsageTables = new()
    {
        ["PriceLines"] = "价格表", ["Boms"] = "物料清单", ["Assemblies"] = "组装记录", ["PhysCounts"] = "盘点单",
        ["Plannings"] = "补货计划", ["Orders"] = "订单", ["ReturnOrders"] = "退货单", ["NoteDrafts"] = "通知单草稿",
        [nameof(BcMaster.ItemCharges)] = "商品附加费", [nameof(BcMaster.RevalDrafts)] = "存货重估",
        [nameof(BcMaster.InvoiceDrafts)] = "发票草稿",
    };

    /// 删除商品: only one nothing uses yet — no posted document, ledger entry, order, price, BOM, count or plan line.
    public static Item DeleteItem(GlBook gl, int id)
    {
        var m = gl.M;
        var item = m.ItemById(id) ?? throw new ArgumentException($"找不到商品 #{id}");
        if (ItemUsage(gl, id) is { Count: > 0 } used)
            throw new ArgumentException($"商品 {item.No} {item.Name} 已经用过，不能删除（可以改成冻结）：{string.Join("；", used.Take(10))}{(used.Count > 10 ? $" 等 {used.Count} 处" : "")}");
        m.Items.Remove(item);
        m.ItemsChanged();
        gl.ItemDims.Remove(id);
        m.Log("商品", item.Name, "商品", $"{item.No} {item.Name}", null, "删除");
        return item;
    }

    public static Contact AddContact(BcMaster m, ContactReq r)
    {
        if (m.Contacts.AnyName(r.Name)) throw new ArgumentException($"往来方 {r.Name} 已有");
        var id = m.NextId();
        var c = new Contact { Id = id, Code = r.Code?.Trim() ?? "", Name = r.Name };
        SetContact(m, c, r, isNew: true);
        if (c.Code == "") c.Code = c.Cust.No != "" ? c.Cust.No : c.Vend.No != "" ? c.Vend.No : $"P{c.Id:00000}";
        if (m.Contacts.AnyCodeIgnoreCase(c.Code))
            throw new ArgumentException($"往来方代码 {c.Code} 已被使用");
        m.Contacts.Add(c);
        return c;
    }

    public static void SetContact(BcMaster m, Contact c, ContactReq r, bool isNew = false)
    {
        var before = (c.GenBus, Fp: m.FiscalPositionById(c.FiscalPositionId)?.Code, c.CustomerGroup, c.VendorGroup);
        if (r.CurrencyCode != null) m.CheckCurrency(r.CurrencyCode, $"往来方 {c.Name} ");
        if (r.CustomerPostingGroup != null && m.CustomerGroups.All(g => g.Code != r.CustomerPostingGroup)) throw new ArgumentException($"找不到客户过账组：{r.CustomerPostingGroup}");
        if (r.VendorPostingGroup != null && m.VendorGroups.All(g => g.Code != r.VendorPostingGroup)) throw new ArgumentException($"找不到供应商过账组：{r.VendorPostingGroup}");
        if (r.GenBusPostingGroup != null) c.GenBus = Group(m, m.GenBusGroups, r.GenBusPostingGroup);
        if (r.FiscalPosition != null)
            c.FiscalPositionId = r.FiscalPosition == "" ? null : m.FiscalPositionByCode(r.FiscalPosition).Id;
        if (r.CustomerPostingGroup != null) c.CustomerGroup = r.CustomerPostingGroup;
        if (r.VendorPostingGroup != null) c.VendorGroup = r.VendorPostingGroup;
        if (r.Country != null) { m.Log("往来方", c.Name, "国家", c.Country == "" ? null : c.Country, r.Country); c.Country = r.Country; }
        var oldReg = c.VatRegNo;
        if (r.VatRegistrationNo != null) c.VatRegNo = r.VatRegistrationNo;
        m.Log("往来方", c.Name, "增值税登记号", isNew || oldReg == "" ? null : oldReg, c.VatRegNo == "" ? null : c.VatRegNo, isNew ? "新增" : "修改");
        c.IsCustomer = r.Customer ?? c.CustomerGroup != null;
        c.IsVendor = r.Vendor ?? c.VendorGroup != null;
        if (c.IsCustomer && c.Cust.No == "") c.Cust.No = PartyCardOps.NextNo(m, true);
        if (c.IsVendor && c.Vend.No == "") c.Vend.No = PartyCardOps.NextNo(m, false);
        c.LastModified = (m.Clock ?? DateTime.UtcNow).Date;
        var t = isNew ? "新增" : "修改";
        m.Log("往来方", c.Name, "一般业务过账组", isNew ? null : before.GenBus, c.GenBus, t);
        m.Log("往来方", c.Name, "税务映射规则", isNew ? null : before.Fp, m.FiscalPositionById(c.FiscalPositionId)?.Code, t);
        m.Log("往来方", c.Name, "客户过账组", isNew ? null : before.CustomerGroup, c.CustomerGroup, t);
        m.Log("往来方", c.Name, "供应商过账组", isNew ? null : before.VendorGroup, c.VendorGroup, t);
        FinanceOps.SetFinance(m, c, new(r.CurrencyCode, r.PaymentTermsCode, r.ReminderTermsCode, r.FinChargeTermsCode, r.CreditLimit, r.ApplicationMethod));
    }

    static List<int> ResolveTaxCodes(BcMaster m, IEnumerable<string> codes) =>
        codes.Where(c => !string.IsNullOrWhiteSpace(c)).Select(c => m.TaxByCode(c.Trim()).Id).Distinct().ToList();

    public static ItemTemplate PutTemplate(BcMaster m, TemplateReq r)
    {
        // 存货功能开关 first, before anything changes.
        if (r.CostingMethod is { } cm) m.CheckCosting(cm, $"商品模板 {r.Code} ");
        var t = m.Templates.FirstOrDefault(x => x.Code == r.Code);
        if (t == null) { m.Templates.Add(t = new ItemTemplate { Id = m.NextId(), Code = r.Code }); m.Log("商品模板", t.Code, "代码", null, t.Code, "新增"); }
        // 类别: "" clears it; an unknown code is an error, like on the item.
        if (r.Category == "") { t.Category = null; t.CategoryId = null; }
        else if (r.Category != null)
        {
            var cat = m.Categories.FirstOrDefault(c => c.Code == r.Category) ?? throw new ArgumentException($"找不到商品类别：{r.Category}");
            t.Category = cat.Code; t.CategoryId = cat.Id;
        }
        if (r.CostingMethod is { } c) t.Costing = c;
        if (r.GenProdPostingGroup != null) t.GenProd = Group(m, m.GenProdGroups, r.GenProdPostingGroup);
        if (r.InventoryPostingGroup != null) t.InvGroup = Group(m, m.InvGroups, r.InventoryPostingGroup);
        if ((r.SalesTaxes ?? r.Taxes) is { } st) t.SalesTaxIds = ResolveTaxCodes(m, st);
        if ((r.PurchaseTaxes ?? r.Taxes) is { } pt) t.PurchaseTaxIds = ResolveTaxCodes(m, pt);
        return t;
    }

    /// 删除商品模板: items keep the values they copied from it, so nothing else changes.
    public static ItemTemplate DeleteTemplate(BcMaster m, int id)
    {
        var t = m.Templates.FirstOrDefault(x => x.Id == id) ?? throw new ArgumentException($"找不到商品模板 #{id}");
        m.Templates.Remove(t);
        m.Log("商品模板", t.Code, "模板", t.Code, null, "删除");
        return t;
    }

    public static Item AddItem(BcMaster m, ItemReq r)
    {
        if (m.ItemByName(r.Name) != null) throw new ArgumentException($"商品 {r.Name} 已有");
        // 存货设置 · 默认成本核算方法 for an item that neither its template nor the request says.
        var item = new Item { Id = m.NextId(), No = m.NextItemNo(), Name = r.Name, Unit = r.Unit ?? "件", Costing = m.InvSetup.DefaultCostingMethod };
        if (r.Template != null)
        {
            var t = m.Templates.FirstOrDefault(x => x.Code == r.Template) ?? throw new ArgumentException($"找不到商品模板：{r.Template}");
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
        // 存货功能开关 first, before anything changes.
        if (r.TrackingCode is { } tc) m.CheckTracking(tc, $"商品 {item.Name} ");
        if (r.CostingMethod != null || isNew) m.CheckCosting(r.CostingMethod ?? item.Costing, $"商品 {item.Name} ");
        // 名称: a different name renames the item (names are unique, documents keep the item id).
        if (!isNew && !string.IsNullOrWhiteSpace(r.Name) && r.Name.Trim() != item.Name)
        {
            var name = r.Name.Trim();
            if (m.ItemByName(name) is { } other && other.Id != item.Id) throw new ArgumentException($"商品 {name} 已有");
            m.Log("商品", name, "名称", item.Name, name);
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
        // 条码: "" clears it; a code another item already has is refused (a scan must find one item).
        var beforeBarcode = item.Barcode;
        if (r.Barcode != null)
        {
            var code = r.Barcode.Trim();
            if (code != "" && m.Items.OtherWithBarcode(item.Id, code) is { } dup)
                throw new ArgumentException($"条码 {code} 已经用在商品 {dup.No} {dup.Name}");
            item.Barcode = code;
        }
        // 类别: "" clears it (null leaves it as is).
        if (r.Category == "") { item.CategoryId = null; item.Category = null; }
        else if (r.Category != null)
        {
            var cat = m.Categories.FirstOrDefault(c => c.Code == r.Category) ?? throw new ArgumentException($"找不到商品类别：{r.Category}");
            item.CategoryId = cat.Id;
            item.Category = cat.Code;
        }
        if (r.Unit != null) item.Unit = r.Unit;
        if (r.CostingMethod is { } costing) item.Costing = costing;
        if (r.GenProdPostingGroup != null) item.GenProd = Group(m, m.GenProdGroups, r.GenProdPostingGroup);
        if (r.InventoryPostingGroup != null) item.InvGroup = Group(m, m.InvGroups, r.InventoryPostingGroup);
        if ((r.SalesTaxes ?? r.Taxes) is { } st) item.SalesTaxIds = ResolveTaxCodes(m, st);
        if ((r.PurchaseTaxes ?? r.Taxes) is { } pt) item.PurchaseTaxIds = ResolveTaxCodes(m, pt);
        var t = isNew ? "新增" : "修改";
        m.Log("商品", item.Name, "商品类别", isNew ? null : before.Category, item.Category, t);
        m.Log("商品", item.Name, "计价方法", isNew ? null : before.Costing.Text(), item.Costing.Text(), t);
        m.Log("商品", item.Name, "一般产品过账组", isNew ? null : before.GenProd, item.GenProd, t);
        m.Log("商品", item.Name, "存货过账组", isNew ? null : before.InvGroup, item.InvGroup, t);
        m.Log("商品", item.Name, "销售税种", isNew ? null : before.SalesTaxes, m.TaxLabels(item.SalesTaxIds), t);
        m.Log("商品", item.Name, "采购税种", isNew ? null : before.PurchaseTaxes, m.TaxLabels(item.PurchaseTaxIds), t);
        string? N(decimal v) => v == 0 ? null : v.ToString("0.####");
        string? Yes(bool v) => v ? "是" : null;
        m.Log("商品", item.Name, "类型", isNew ? null : before2.Type.Text(), item.Type.Text(), t);
        m.Log("商品", item.Name, "单价", N(before2.UnitPrice), N(item.UnitPrice), t);
        m.Log("商品", item.Name, "利润率 %", N(before2.ProfitPercent), N(item.ProfitPercent), t);
        m.Log("商品", item.Name, "价格/利润计算", isNew ? null : before2.PriceCalc.Text(), item.PriceCalc.Text(), t);
        m.Log("商品", item.Name, "标准成本", N(before2.StandardCost), N(item.StandardCost), t);
        m.Log("商品", item.Name, "间接成本 %", N(before2.IndirectCostPercent), N(item.IndirectCostPercent), t);
        m.Log("商品", item.Name, "冻结", Yes(before2.Blocked), Yes(item.Blocked), t);
        m.Log("商品", item.Name, "销售冻结", Yes(before2.SalesBlocked), Yes(item.SalesBlocked), t);
        m.Log("商品", item.Name, "采购冻结", Yes(before2.PurchaseBlocked), Yes(item.PurchaseBlocked), t);
        m.Log("商品", item.Name, "基本计量单位", isNew ? null : before2.Unit, item.Unit, t);
        m.Log("商品", item.Name, "追踪代码", isNew ? null : beforeTracking.Text(), item.Tracking.Text(), t);
        m.Log("商品", item.Name, "毛重", N(beforeW.GrossWeight), N(item.GrossWeight), t);
        m.Log("商品", item.Name, "净重", N(beforeW.NetWeight), N(item.NetWeight), t);
        m.Log("商品", item.Name, "单位体积", N(beforeW.UnitVolume), N(item.UnitVolume), t);
        m.Log("商品", item.Name, "条码", beforeBarcode == "" ? null : beforeBarcode, item.Barcode == "" ? null : item.Barcode, t);
    }

    public static Item FindItem(BcMaster m, string name) =>
        m.ItemByName(name) ?? m.Items.ByNo(name) ?? m.Items.ByBarcode(name) ?? Find(m.Items.ScanAll(), i => i.Name, name, "商品");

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
        var rec =$"{(bus == "" ? "（空）" : bus)} × {(prod == "" ? "（空）" : prod)}";
        var t = isNew ? "新增" : "修改";
        m.Log("一般过账设置", rec, "销售科目", m.Code(before.SalesAccountId), m.Code(g.SalesAccountId), t);
        m.Log("一般过账设置", rec, "销售成本科目", m.Code(before.CogsAccountId), m.Code(g.CogsAccountId), t);
        m.Log("一般过账设置", rec, "采购科目", m.Code(before.PurchaseAccountId), m.Code(g.PurchaseAccountId), t);
        m.Log("一般过账设置", rec, "存货调整科目", m.Code(before.InvAdjAccountId), m.Code(g.InvAdjAccountId), t);
        m.Log("一般过账设置", rec, "直接成本应用科目", m.Code(before2.DirectCostAppliedAccountId), m.Code(g.DirectCostAppliedAccountId), t);
        m.Log("一般过账设置", rec, "存货应计科目（暂估）", m.Code(before2.InvtAccrualInterimAccountId), m.Code(g.InvtAccrualInterimAccountId), t);
        m.Log("一般过账设置", rec, "已分摊间接费用科目", m.Code(before2.OverheadAppliedAccountId), m.Code(g.OverheadAppliedAccountId), t);
        m.Log("一般过账设置", rec, "销售成本科目（暂估）", m.Code(before3.CogsInterimAccountId), m.Code(g.CogsInterimAccountId), t);
        m.Log("一般过账设置", rec, "采购价格差异科目", m.Code(before3.PurchaseVarianceAccountId), m.Code(g.PurchaseVarianceAccountId), t);
        m.Log("一般过账设置", rec, "存货差异科目", m.Code(before3.InventoryVarianceAccountId), m.Code(g.InventoryVarianceAccountId), t);
        m.Log("一般过账设置", rec, "生产成本差异科目", m.Code(before3.MfgVarianceAccountId), m.Code(g.MfgVarianceAccountId), t);
        return g;
    }

    public static InventorySetup PutInventorySetup(BcMaster m, InventorySetupReq r)
    {
        var loc = r.Location ?? "";
        Location? locObj = null;
        if (loc != "")
            locObj = m.Locations.FirstOrDefault(l => l.Name == loc || l.Code == loc) ?? throw new ArgumentException($"找不到仓库：{loc}");
        var grp = Group(m, m.InvGroups, r.InventoryPostingGroup);
        var s = m.InventorySetups.FirstOrDefault(x => (locObj != null ? x.LocationId == locObj.Id : x.Location == "") && x.InvGroup == grp);
        var isNew = s == null;
        if (s == null) m.InventorySetups.Add(s = new InventorySetup { Id = m.NextId(), LocationId = locObj?.Id ?? 0, Location = locObj?.Name ?? "", InvGroup = grp });
        var old = s.InventoryAccountId;
        s.InventoryAccountId = Acc(m, r.Inventory);
        m.Log("存货过账设置", $"{(loc == "" ? "（空）" : loc)} × {grp}", "存货科目", m.Code(old), m.Code(s.InventoryAccountId), isNew ? "新增" : "修改");
        if (r.InventoryInterim != null)
        {
            var oldI = s.InterimAccountId;
            s.InterimAccountId = Acc(m, r.InventoryInterim);
            m.Log("存货过账设置", $"{(loc == "" ? "（空）" : loc)} × {grp}", "存货科目（暂估）", m.Code(oldI), m.Code(s.InterimAccountId), isNew ? "新增" : "修改");
        }
        return s;
    }

    public static List<TaxRep> Reps(BcMaster m, List<TaxRepReq> reps) => reps.Select(x => new TaxRep
    {
        Use = x.Use ?? throw new ArgumentException("分配行要给用途：sale / purchase"), Doc = x.Doc, Percent = x.Percent, AccountId = Acc(m, x.Account),
        NonDeductible = x.NonDeductible, Unrealized = x.Unrealized, Tags = x.Tags ?? []
    }).ToList();

    public static string RepText(BcMaster m, List<TaxRep> reps) => string.Join("；", reps.Select(x =>
        $"{x.Use.Text()}{x.Doc.Text()} {x.Percent:0.##}% → {(x.AccountId == 0 ? "本行科目" : m.Code(x.AccountId))}{(x.IsNonDeductible ? " 不可抵扣" : "")}{(x.Unrealized ? " 未实现" : "")}{(x.Tags.Count > 0 ? " [" + string.Join(",", x.Tags) + "]" : "")}"));

    /// Create or update a purely configurable Tax master record (handles VAT, WHT, Reverse Charge, Full Tax, Fixed Tax, Compound Tax).
    public static Tax PutTax(BcMaster m, TaxReq r)
    {
        if (string.IsNullOrWhiteSpace(r.Code)) throw new ArgumentException("税种代码必填");
        var code = r.Code.Trim();
        var tx = m.Taxes.FirstOrDefault(x => x.Code.Equals(code, StringComparison.OrdinalIgnoreCase));
        var isNew = tx == null;
        // 允许未实现增值税 off (总账设置): a VAT code can only be recognised on the invoice.
        var category = r.Category ?? tx?.Category ?? TaxCategory.Vat;
        var trigger = r.Trigger ?? tx?.Trigger ?? TaxTrigger.Invoice;
        if (category == TaxCategory.Vat && trigger != TaxTrigger.Invoice && !m.GlSetup.UnrealizedVatEnabled)
            throw new ArgumentException($"总账设置没有开「允许未实现增值税」：增值税税码 {code} 不能设为「{trigger.Text()}」");
        // 模块功能开关 (预扣税, 反向征税): an unblocked code of that kind can't be made while it is off.
        if (!(r.Blocked ?? tx?.Blocked ?? false))
        {
            if (category == TaxCategory.Wht) m.RequireModuleFeature(ModuleFeature.Withholding, $"税码 {code} 不能用");
            var reverse = r.Repartition != null ? r.Repartition.Any(x => x.Percent < 0) : r.ReverseChargeAccount != null || (tx?.IsReverseCharge ?? false);
            if (reverse) m.RequireModuleFeature(ModuleFeature.ReverseCharge, $"税码 {code} 不能用");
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
            if (nd < 0 || nd > 100) throw new ArgumentException("不可抵扣 % 要在 0 ~ 100");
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
            if (x.Use == TaxUse.Sale && x.AccountId == 0 && tx.Rate != 0) throw new ArgumentException($"税种 {tx.Code}：销售分配行要有科目");
            if (x.Unrealized && tx.Trigger == TaxTrigger.Invoice) throw new ArgumentException($"税种 {tx.Code}：分配行标了未实现，但实现时机是「开票时实现」");
        }
        if (tx.Trigger != TaxTrigger.Invoice && tx.Repartition.Any(x => x.Unrealized && x.Use == TaxUse.Purchase) && tx.UnrealizedPurchAccountId == 0)
            throw new ArgumentException($"税种 {tx.Code}：要填采购未实现税额科目（unrealizedPurchaseAccount）");
        if (tx.Trigger != TaxTrigger.Invoice && tx.Repartition.Any(x => x.Unrealized && x.Use == TaxUse.Sale) && tx.UnrealizedSalesAccountId == 0)
            throw new ArgumentException($"税种 {tx.Code}：要填销售未实现税额科目（unrealizedSalesAccount）");
        if (tx.Trigger == TaxTrigger.TaxPayment && tx.TaxPaymentForm == "")
            throw new ArgumentException($"税种 {tx.Code}：缴税时实现要填缴税单据（taxPaymentForm）");
        if (r.Clause != null) tx.Clause = r.Clause;
        if (r.Blocked is { } blk) tx.Blocked = blk;
        var act = isNew ? "新增" : "修改";
        m.Log("税种", tx.Code, "税率", isNew ? null : before.Rate.ToString("0.####"), tx.Rate.ToString("0.####"), act);
        m.Log("税种", tx.Code, "分配行", isNew ? null : before.Reps, RepText(m, tx.Repartition), act);
        return tx;
    }

    /// Create or update a FiscalPosition (tax mapping rules for export, foreign vendor, individual, customs, etc.).
    public static FiscalPosition PutFiscalPosition(BcMaster m, FiscalPositionReq r)
    {
        if (string.IsNullOrWhiteSpace(r.Code)) throw new ArgumentException("税务映射规则代码必填");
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
        m.Log("税务映射规则", fp.Code, "映射条数", isNew ? null : fp.TaxMaps.Count.ToString(), fp.TaxMaps.Count.ToString(), isNew ? "新增" : "修改");
        return fp;
    }

    /// Resolve the list of Tax Ids for a document line: explicit line override > item/charge defaults mapped through Contact's FiscalPosition.
    internal static List<int> ResolveLineTaxes(BcMaster m, LineReq l, IEnumerable<int> defaultTaxIds, Contact? contact, TaxUse use)
    {
        if (l.Taxes != null)
        {
            var list = ResolveTaxCodes(m, l.Taxes);
            foreach (var id in list) if (m.Tax(id)!.Blocked) throw new ArgumentException($"税种 {m.Tax(id)!.Code} 已冻结");
            return list;
        }
        if (l.Tax != null)
        {
            if (l.Tax == "") return [];
            var t = m.TaxByCode(l.Tax);
            if (t.Blocked) throw new ArgumentException($"税种 {t.Code} 已冻结");
            return [t.Id];
        }
        return m.ResolveTaxes(defaultTaxIds, contact, use).Select(t => t.Id).ToList();
    }

    public static PostingGroupKind GroupKind(string kind) => kind switch
    {
        "gen-bus" or "一般业务过账组" => PostingGroupKind.GenBus, "gen-prod" or "一般产品过账组" => PostingGroupKind.GenProd,
        "inventory" or "存货过账组" => PostingGroupKind.Inventory,
        _ => throw new ArgumentException($"kind 看不懂：{kind}（gen-bus / gen-prod / inventory）")
    };

    public static string GroupKindName(PostingGroupKind k) => k switch
    {
        PostingGroupKind.GenBus => "一般业务过账组", PostingGroupKind.GenProd => "一般产品过账组", _ => "存货过账组"
    };

    public static List<GroupCode> Groups(BcMaster m, PostingGroupKind k) => k switch
    {
        PostingGroupKind.GenBus => m.GenBusGroups, PostingGroupKind.GenProd => m.GenProdGroups, _ => m.InvGroups
    };

    /// 新建过账组（API 的 PUT 是没有就建、有就改说明）。代码去掉首尾空格，不能为空，建好以后不能改。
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
        if (code == "") throw new ArgumentException($"{name}要填代码");
        if (list.Any(x => x.Code == code)) throw new ArgumentException($"{name} {code} 已经有了");
        var g = new GroupCode { Id = m.NextId(), Code = code, Description = description?.Trim() ?? "" };
        list.Add(g);
        m.Log(name, code, name, null, g.Description == "" ? code : $"{code} {g.Description}", "新增");
        return g;
    }

    public static GroupCode SetGroupDescription(BcMaster m, PostingGroupKind k, string code, string? description)
    {
        var name = GroupKindName(k);
        var g = Groups(m, k).FirstOrDefault(x => x.Code == code) ?? throw new ArgumentException($"找不到{name}：{code}");
        if (description == null) return g;
        description = description.Trim();
        m.Log(name, code, "说明", g.Description == "" ? null : g.Description, description == "" ? null : description);
        g.Description = description;
        return g;
    }

    /// 过账组用在哪：主数据（往来方、商品、模板、附加费）、过账设置行、没过账和已过账的单据。删除前查，过账组页上也列出来。
    public static List<GroupUse> GroupUses(GlBook gl, PostingGroupKind k, string code)
    {
        var m = gl.M;
        var uses = k switch
        {
            PostingGroupKind.GenBus => new List<GroupUse>
            {
                new("往来方", m.Contacts.ScanAll().Count(c => c.GenBus == code)),
                new("一般过账设置", m.GeneralSetups.Count(s => s.GenBus == code)),
                new("发票草稿", m.InvoiceDrafts.ScanAll().Count(d => d.GenBus == code)),
                new("存货单据", m.InvDocs.ScanAll().Count(d => d.GenBus == code)),
                new("已过账单据", gl.Docs.ScanAll().Count(d => d.GenBus == code)),
            },
            PostingGroupKind.GenProd => new List<GroupUse>
            {
                new("商品", m.Items.ScanAll().Count(i => i.GenProd == code)),
                new("商品模板", m.Templates.Count(t => t.GenProd == code)),
                new("商品附加费", m.ItemCharges.Count(c => c.GenProd == code)),
                new("一般过账设置", m.GeneralSetups.Count(s => s.GenProd == code)),
            },
            _ => new List<GroupUse>
            {
                new("商品", m.Items.ScanAll().Count(i => i.InvGroup == code)),
                new("商品模板", m.Templates.Count(t => t.InvGroup == code)),
                new("存货过账设置", m.InventorySetups.Count(s => s.InvGroup == code)),
            },
        };
        return uses.Where(u => u.Count > 0).ToList();
    }

    /// 删除过账组：只有哪里都没用到的才能删（用到的地方列在错误里）。
    public static GroupCode DeleteGroup(GlBook gl, PostingGroupKind k, string code)
    {
        var m = gl.M;
        var name = GroupKindName(k);
        var list = Groups(m, k);
        var g = list.FirstOrDefault(x => x.Code == code) ?? throw new ArgumentException($"找不到{name}：{code}");
        if (GroupUses(gl, k, code) is { Count: > 0 } used)
            throw new ArgumentException($"{name} {code} 还在用，不能删除：{string.Join("、", used.Select(u => $"{u.What} {u.Count} 条"))}");
        list.Remove(g);
        m.Log(name, code, name, g.Description == "" ? code : $"{code} {g.Description}", null, "删除");
        return g;
    }

    public static VatSettings SetVatSettings(BcMaster m, VatSettingsReq r)
    {
        var v = m.Vat;
        if (r.UseVatDate is { } u) { m.Log("总账设置", "总账设置", "使用增值税日期", v.UseVatDate ? "是" : "否", u ? "是" : "否"); v.UseVatDate = u; }
        if (r.MaxVatDifference is { } d) { m.Log("总账设置", "总账设置", "最大增值税差额", v.MaxVatDifference.ToString("N2"), d.ToString("N2")); v.MaxVatDifference = d; }
        if (r.SettlementAccount != null) { var a = Acc(m, r.SettlementAccount); m.Log("总账设置", "总账设置", "增值税结算科目", m.Code(v.SettlementAccountId), m.Code(a)); v.SettlementAccountId = a; }
        return v;
    }

    /// Create or replace a VAT statement (template / name) and all its lines.
    public static List<VatStatementLine> PutVatStatement(BcMaster m, string template, string name, VatStatementReq r)
    {
        if (m.VatStatementTemplates.All(t => t.Code != template)) m.VatStatementTemplates.Add(new GroupCode { Id = m.NextId(), Code = template, Description = template == "VAT" ? "增值税报表" : template });
        var n = m.VatStatementNames.FirstOrDefault(x => x.Template == template && x.Name == name);
        if (n == null) m.VatStatementNames.Add(n = new VatStatementName { Template = template, Name = name });
        if (r.Description != null) n.Description = r.Description;
        var lines = r.Lines.Select((l, i) => new VatStatementLine
        {
            Template = template, Statement = name, LineNo = (i + 1) * 10000, RowNo = l.RowNo ?? "", Description = l.Description ?? "",
            Type = l.Type switch
            {
                "account" or "科目汇总" => VatStmtLineType.AccountTotaling, "vat-entry" or "增值税分录汇总" => VatStmtLineType.VatEntryTotaling,
                "row" or "行合计" => VatStmtLineType.RowTotaling, "description" or "说明" => VatStmtLineType.Description,
                "tag" or "标签汇总" => VatStmtLineType.TagTotaling, "formula" or "公式" => VatStmtLineType.Formula,
                "carry-forward" or "上期结转" => VatStmtLineType.CarryForward,
                _ => throw new ArgumentException($"行类型看不懂：{l.Type}（account / vat-entry / tag / row / formula / carry-forward / description）")
            },
            AccountTotaling = l.AccountTotaling ?? "", PostingType = VatText.ParsePostingType(l.PostingType),
            TaxCodes = l.TaxCodes ?? "",
            AmountType = l.AmountType switch
            {
                null or "amount" or "税额" => VatAmountType.Amount, "base" or "税基" => VatAmountType.Base,
                "non-deductible" or "不可抵扣税额" => VatAmountType.NonDeductible,
                _ => throw new ArgumentException($"金额类型看不懂：{l.AmountType}（base / amount / non-deductible）")
            },
            RowTotaling = l.RowTotaling ?? "", CalcOpposite = l.CalcOppositeSign, Print = l.Print, BoxNo = l.BoxNo ?? "",
            Tags = l.Tags ?? "", Formula = l.Formula ?? "", CarryBox = l.CarryBox ?? ""
        }).ToList();
        m.VatStatementLines.RemoveAll(x => x.Template == template && x.Statement == name);
        m.VatStatementLines.AddRange(lines);
        m.Log("增值税报表", $"{template} / {name}", "行", null, $"{lines.Count} 行", "修改");
        return lines;
    }

    public static PartyGroup PutPartyGroup(BcMaster m, List<PartyGroup> list, PartyGroupReq r)
    {
        var g = list.FirstOrDefault(x => x.Code == r.Code);
        var isNew = g == null;
        if (g == null) list.Add(g = new PartyGroup { Id = m.NextId(), Code = r.Code });
        var old = g.AccountId;
        g.AccountId = Acc(m, r.Account);
        m.Log(list == m.CustomerGroups ? "客户过账组" : "供应商过账组", g.Code, list == m.CustomerGroups ? "应收科目" : "应付科目", m.Code(old), m.Code(g.AccountId), isNew ? "新增" : "修改");
        return g;
    }

    /// 客户 / 供应商过账组的说明和备选组。备选组要是同一类里的其他组，个数不限；给的是整张表（换掉原来的）。
    public static PartyGroup PutPartyGroupAlternatives(BcMaster m, bool customer, PartyGroupAltReq r)
    {
        var (list, table) = customer ? (m.CustomerGroups, "客户过账组") : (m.VendorGroups, "供应商过账组");
        var g = list.FirstOrDefault(x => x.Code == r.Code) ?? throw new ArgumentException($"找不到{table}：{r.Code}");
        var alts = r.Alternatives.Select(a => a.Trim()).Where(a => a != "").Distinct().ToList();
        foreach (var a in alts)
        {
            if (a == g.Code) throw new ArgumentException($"{table} {g.Code} 不能把自己设成备选组");
            if (list.All(x => x.Code != a)) throw new ArgumentException($"找不到{table}：{a}");
        }
        if (r.Description != null && r.Description.Trim() != g.Description)
        {
            m.Log(table, g.Code, "说明", g.Description, r.Description.Trim());
            g.Description = r.Description.Trim();
        }
        if (!alts.SequenceEqual(g.Alternatives))
        {
            m.Log(table, g.Code, "备选组", string.Join("、", g.Alternatives), string.Join("、", alts));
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
            _ => throw new ArgumentException($"单据类型看不懂：{r.Type}（purchase / receipt / sale / shipment / adjustment / transfer / prod-consume / prod-output / manual）")
        };
        var d = gl.NewDoc(kind, r.Date);
        d.Dept = r.Dept; d.Project = r.Project; d.VatDate = r.VatDate;
        // 单据日期: blank (or the posting date) = the posting date; the due date below counts from it.
        d.DocumentDate = GlBook.DocDate(r.DocumentDate, r.Date);
        d.Salesperson = GlBook.PersonCode(m, r.Salesperson);
        d.ShipTo = GlBook.AddressText(r.ShipTo); d.BillTo = GlBook.AddressText(r.BillTo);
        if (r.ReasonCode != null && m.ReasonCodes.All(x => x.Code != r.ReasonCode)) throw new ArgumentException($"找不到原因代码：{r.ReasonCode}");
        d.ReasonCode = r.ReasonCode;
        if (r.Location != null) d.LocationId = m.RequireLocationId(r.Location, $"单据 {r.Type}");
        if (r.ToLocation != null) d.ToLocationId = m.RequireLocationId(r.ToLocation, "调入仓库");
        if (kind is GlKind.PurchaseInvoice or GlKind.SalesInvoice or GlKind.PurchaseReceipt or GlKind.SalesShipment)
            d.ContactId = ContactId.From(NamedContact(m.Contacts, r.Contact ?? throw new ArgumentException("往来方必填"), "往来方").Id);
        if (kind == GlKind.Transfer && (d.ToLocationId == 0 || d.ToLocationId == d.LocationId)) throw new ArgumentException("调入仓库必填，且不能和调出相同");
        if (kind is GlKind.PurchaseInvoice or GlKind.SalesInvoice or GlKind.PurchaseReceipt or GlKind.SalesShipment)
        {
            // Currency and payment terms: the document's, else the customer's / vendor's card (BC copies them onto the document).
            var c = m.ContactById(d.ContactId)!;
            (d.GenBus, d.PartyGroup) = DocGroups(m, c, kind is GlKind.SalesInvoice or GlKind.SalesShipment, r.GenBus, r.PartyGroup);
            d.Currency = r.CurrencyCode ?? c.Currency;
            if (d.Currency != "") gl.Cur(d.Currency);
            // 汇率 typed on the document (foreign currency only); blank = the rate table's on the posting date.
            d.EnteredRate = GlBook.EnteredRate(r.CurrencyRate, d.Currency);
            // 平行币种汇率 typed on the document (1 本位币 = ? 平行币种); a currency left out = the rate table's.
            d.ParallelRates = GlBook.ParallelRatesOf(m, r.ParallelRates);
            // 价格含税 (invoices only; receipts / shipments carry no tax). Not given = 不含税, as before.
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
        // 备注 on the other kinds too (调拨, 调整, 凭证, ...): the document keeps what was entered.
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
                var acc = Acc(m, l.Account ?? throw new ArgumentException("凭证行要有科目"));
                if (gl.InfoOf(acc).Type != AccType.Posting) throw new ArgumentException($"{l.Account} 不是过账科目");
                if (l.Allocations is { Count: > 0 } al)
                {
                    m.RequireModuleFeature(ModuleFeature.Allocation, "凭证行不能分摊");
                    // Allocation: one line becomes a line per share (account and dimensions from the share).
                    var sign = l.Debit != 0 ? 1 : -1;
                    foreach (var (a, amt) in GlBook.Allocate(l.Debit != 0 ? l.Debit : l.Credit, al.Select(x => new Alloc(x.Account, x.Percent, x.Dept, x.Project)).ToList()))
                    {
                        var share = Acc(m, a.Account);
                        if (gl.InfoOf(share).Type != AccType.Posting) throw new ArgumentException($"分摊科目 {a.Account} 不是过账科目");
                        d.Lines.Add(new GlLine
                        {
                            AccountId = AccountId.From(share), Debit = sign > 0 ? amt : 0, Credit = sign < 0 ? amt : 0,
                            Memo = $"{l.Memo}（分摊 {a.Percent}%）", Dept = a.Dept, Project = a.Project,
                            AccType = LineAccountType.GL, AccNo = m.Code(share)
                        });
                    }
                    d.Origin = "分摊";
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
                        : throw new ArgumentException("带税凭证行要指定税种（tax 或 taxes）");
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
            var item = FindItem(m, l.Item ?? throw new ArgumentException("行要有商品"));
            if (kind != GlKind.Adjustment && l.Qty <= 0) throw new ArgumentException("数量要大于 0");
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

    /// A G/L account line on a purchase invoice (BC: 采购发票行 类型 = 总账科目): the account, amount (qty × price; the price may be
    /// negative, crediting the account), tax, dept / project and description, built as a purchase debit note's account line is
    /// (GlBook.PostCore posts it the same way). Taxes only as given on the line (none given = no tax); nothing is defaulted.
    static GlLine PurchaseAccountLine(BcMaster m, LineReq l)
    {
        var acc = Acc(m, l.Account!);
        if (l.Qty < 0) throw new ArgumentException($"科目行 {l.Account} 的数量不能小于 0");
        if (l.Price == 0) throw new ArgumentException($"科目行 {l.Account} 的金额不能为 0");
        var taxIds = l.Taxes == null && l.Tax == null ? new List<int>() : ResolveLineTaxes(m, l, [], null, TaxUse.Purchase);
        if (l.Price < 0 && taxIds.Select(id => m.Tax(id)!).FirstOrDefault(t => t.AmountType is TaxAmountType.Fixed or TaxAmountType.FullTax) is { } bad)
            throw new ArgumentException($"科目行 {l.Account} 是负数金额：税种 {bad.Code} 是{bad.AmountType.Text()}，不能用在负数行上");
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
        var orig = gl.Doc(no) ?? throw new ArgumentException($"找不到单据：{no}");
        if (orig.AppliesToDocId != 0) throw new ArgumentException($"{no} 本身是冲销单");
        if (GlBook.IsBill(orig)) throw new ArgumentException($"{no} 是费用单：在单据上点「冲销」，它会同时冲掉往来分录");
        if (orig.Kind == GlKind.PurchaseReceipt && partialLines == null && gl.M.Orders.AnyReceiptDoc(no))
            throw new ArgumentException($"{no} 是从采购订单收的货：在单据上点「冲销」，它会同时退回订单上的已收货数量");
        if (orig.Kind == GlKind.SalesShipment && partialLines == null && gl.M.Orders.AnyShipmentDoc(no))
            throw new ArgumentException($"{no} 是从销售订单发的货：在单据上点「冲销」，它会同时退回订单上的已发货数量");
        if (partialLines == null && orig.Kind is not (GlKind.PurchaseReceipt or GlKind.SalesShipment) && gl.CorrectedBy(orig) is { } by)
            throw new ArgumentException($"{no} 已经被 {by.No} 冲过");
        if (r?.ReasonCode != null && gl.M.ReasonCodes.All(x => x.Code != r.ReasonCode)) throw new ArgumentException($"找不到原因代码：{r.ReasonCode}");
        var d = gl.Correction(orig, r?.Date ?? orig.Date, partialLines);
        d.Correction = r?.Correction ?? gl.CorrectionDefault;
        d.ReasonCode = r?.ReasonCode;
        return Posted(gl, d);
    }

    /// Partial sales or purchase return (creates and posts a partial Credit Memo applied to the original invoice).
    public static GlDoc PartialCreditMemo(GlBook gl, string origNo, PartialReturnReq r)
    {
        var orig = gl.Doc(origNo) ?? throw new Ledgerline.Domain.Platform.NotFoundDomainException($"找不到单据：{origNo}");
        if (r.ReasonCode != null && gl.M.ReasonCodes.All(x => x.Code != r.ReasonCode))
            throw new Ledgerline.Domain.Platform.ValidationDomainException($"找不到原因代码：{r.ReasonCode}");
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
        if (r.Type is "end-total" or "合计止" or "total" or "合计" && string.IsNullOrWhiteSpace(r.Totaling))
            throw new ArgumentException("合计止、合计行要填合计范围，如 1000..1999");
        var kind = string.IsNullOrWhiteSpace(r.Kind) ? (AccKind?)null : AccKindText.Parse(r.Kind.Trim());
        var a = AddAccount(gl.M, r);
        var i = gl.InfoOf(a.Id);
        i.Type = r.Type switch
        {
            null or "posting" or "过账" => AccType.Posting, "heading" or "标题" => AccType.Heading,
            "begin-total" or "合计起" => AccType.BeginTotal, "end-total" or "合计止" => AccType.EndTotal, "total" or "合计" => AccType.Total,
            _ => throw new ArgumentException($"科目类型看不懂：{r.Type}")
        };
        i.Totaling = r.Totaling ?? "";
        i.Dept = r.Dept; i.Project = r.Project;
        gl.M.Log("科目", a.Code, "类型", null, i.Type.Text(), "新增");
        if (i.Type == AccType.Posting && kind is { } k) gl.SetKind(a.Id, k);
        else if (i.Type != AccType.Posting) { i.Kind = AccKind.None; i.IncomeStatement = false; }
        return a;
    }

    /// 冻结 / 直接过账 on one account (BC G/L Account card). Only what the request names changes; each change is logged.
    public static AccInfo SetAccountSettings(GlBook gl, string code, AccountSettingsReq r)
    {
        var id = Acc(gl.M, code);
        var i = gl.InfoOf(id);
        if (i.Type != AccType.Posting && (r.Blocked == true || r.DirectPosting == false))
            throw new ArgumentException($"{code} 是{i.Type.Text()}科目，不过账：冻结和直接过账只对过账科目有意义");
        static string Yes(bool v) => v ? "是" : "否";
        if (r.Blocked is { } b && b != i.Blocked)
        {
            gl.M.Log("科目", code, "冻结", Yes(i.Blocked), Yes(b));
            i.Blocked = b;
        }
        if (r.DirectPosting == true && gl.KindOf(id).IsControl())
            throw new ArgumentException($"{code} 是「{gl.KindOf(id).Text()}」类型的控制科目，由子账过账，不能打开直接过账");
        if (r.DirectPosting is { } dp && dp != i.DirectPosting && !gl.KindOf(id).IsControl())
        {
            gl.M.Log("科目", code, "直接过账", Yes(i.DirectPosting), Yes(dp));
            i.DirectPosting = dp;
        }
        if (r.FxValuationAccount != null)
        {
            // "" clears it.
            var fx = r.FxValuationAccount == "" ? 0 : Acc(gl.M, r.FxValuationAccount);
            if (fx == id) throw new ArgumentException($"{code} 的汇率重估调整科目不能是它自己：重估差额要记在旁边的调整科目上，控制科目只收子账的分录");
            if (fx != 0 && gl.InfoOf(fx).Type != AccType.Posting) throw new ArgumentException($"{r.FxValuationAccount} 不是过账科目");
            if (fx != i.FxValuationAccountId)
            {
                gl.M.Log("科目", code, "汇率重估调整科目", i.FxValuationAccountId == 0 ? null : gl.M.Code(i.FxValuationAccountId), fx == 0 ? null : gl.M.Code(fx));
                i.FxValuationAccountId = fx;
            }
        }
        return i;
    }

    public static string SetDefaultDims(GlBook gl, DimDefaultReq r)
    {
        var m = gl.M;
        if (r.Dept != null || r.Project != null) m.RequireModuleFeature(ModuleFeature.DimensionRules, "不能设默认维度");
        switch (r.Table)
        {
            case "account":
                var i = gl.InfoOf(Acc(m, r.Key));
                m.Log("默认维度", $"科目 {r.Key}", "部门", i.Dept, r.Dept); m.Log("默认维度", $"科目 {r.Key}", "项目", i.Project, r.Project);
                i.Dept = r.Dept; i.Project = r.Project; break;
            case "item":
                var it = FindItem(m, r.Key); var od = gl.ItemDims.Get(it.Id);
                m.Log("默认维度", $"商品 {it.Name}", "部门", od.Dept, r.Dept); m.Log("默认维度", $"商品 {it.Name}", "项目", od.Project, r.Project);
                gl.ItemDims.Set(it.Id, (r.Dept, r.Project)); break;
            case "contact":
                var c = NamedContact(m.Contacts, r.Key, "往来方"); var oc = gl.ContactDims.Get(c.Id);
                m.Log("默认维度", $"往来方 {c.Name}", "部门", oc.Dept, r.Dept); m.Log("默认维度", $"往来方 {c.Name}", "项目", oc.Project, r.Project);
                gl.ContactDims.Set(c.Id, (r.Dept, r.Project)); break;
            default: throw new ArgumentException("table 用 account / item / contact");
        }
        return $"{r.Key}：部门 {r.Dept ?? "-"}，项目 {r.Project ?? "-"}";
    }

    public static void SetBudget(GlBook gl, BudgetReq r)
    {
        gl.M.RequireModuleFeature(ModuleFeature.Budget);
        var acc = Acc(gl.M, r.Account);
        var month = DateTime.Parse(r.Month + "-01");
        var old = gl.Budget.FirstOrDefault(b => b.AccountId == acc && b.Month == month && b.Dept == r.Dept);
        gl.M.Log("预算", $"{r.Account} {r.Month}{(r.Dept == null ? "" : " " + r.Dept)}", "金额", old?.Amount.ToString("N2"), r.Amount.ToString("N2"), old == null ? "新增" : "修改");
        gl.SetBudget(acc, month, r.Amount, r.Dept);
    }

    public static void SetPeriod(GlBook gl, PeriodReq r)
    {
        if (r.From is { } f) { gl.M.Log("总账设置", "总账设置", "允许过账从", gl.AllowFrom.ToString("yyyy-MM-dd"), f.ToString("yyyy-MM-dd")); gl.AllowFrom = f; }
        if (r.To is { } t) { gl.M.Log("总账设置", "总账设置", "允许过账到", gl.AllowTo.ToString("yyyy-MM-dd"), t.ToString("yyyy-MM-dd")); gl.AllowTo = t; }
    }

    public static void SetSettings(GlBook gl, SettingsReq r)
    {
        if (r.ShowReversed is { } v) { gl.M.Log("总账设置", "总账设置", "显示已冲销", gl.ShowReversed ? "开" : "关", v ? "开" : "关"); gl.ShowReversed = v; }
        if (r.CorrectionDefault is { } c) { gl.M.Log("总账设置", "总账设置", "冲销默认", gl.CorrectionDefault ? "红字" : "反方向", c ? "红字" : "反方向"); gl.CorrectionDefault = c; }
    }
}
