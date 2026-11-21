namespace Ledgerline.Prototypes.GeneralLedger;

// Requests use names and codes, not ids: item name, account code, group code, location name.
// Field names follow Business Central (genProdPostingGroup, inventoryPostingGroup, vatProdPostingGroup, ...).
public record ItemReq(string Name, string? Unit = null, string? Template = null, string? Category = null, string? CostingMethod = null,
    string? GenProdPostingGroup = null, string? InventoryPostingGroup = null, string? VatProdPostingGroup = null,
    string? Dept = null, string? Project = null,
    string? Type = null, decimal? UnitPrice = null, decimal? ProfitPercent = null, string? PriceProfitCalc = null,
    decimal? StandardCost = null, decimal? IndirectCostPercent = null,
    bool? Blocked = null, bool? SalesBlocked = null, bool? PurchaseBlocked = null, string? BaseUnit = null, string? TrackingCode = null, string? WhtProdPostingGroup = null,
    decimal? GrossWeight = null, decimal? NetWeight = null, decimal? UnitVolume = null,
    List<UomReq>? UnitsOfMeasure = null, string? PurchUnitOfMeasure = null, string? SalesUnitOfMeasure = null);
public record ContactReq(string Name, bool? Customer = null, bool? Vendor = null, string? GenBusPostingGroup = null, string? VatBusPostingGroup = null,
    string? CustomerPostingGroup = null, string? VendorPostingGroup = null, string? Dept = null, string? Project = null, string? VatRegistrationNo = null,
    string? Country = null, string? WhtBusPostingGroup = null, string? CurrencyCode = null, string? PaymentTermsCode = null,
    string? ReminderTermsCode = null, string? FinChargeTermsCode = null, decimal? CreditLimit = null, string? ApplicationMethod = null);
public record LocationReq(string Name);
public record AccountReq(string Code, string Name, string? Type = null, string? Totaling = null, string? Dept = null, string? Project = null);
public record CategoryReq(string Code, string? Parent, string? Description = null);
public record TemplateReq(string Code, string? Category = null, string? CostingMethod = null,
    string? GenProdPostingGroup = null, string? InventoryPostingGroup = null, string? VatProdPostingGroup = null);
public record GeneralSetupReq(string? GenBusPostingGroup, string? GenProdPostingGroup, string? Sales = null, string? Cogs = null, string? Purchase = null, string? InventoryAdjustment = null,
    string? DirectCostApplied = null, string? InvtAccrualInterim = null, string? PurchPrepayments = null, string? PurchInvDisc = null, string? PurchLineDisc = null);
public record InventorySetupReq(string? Location, string? InventoryPostingGroup, string Inventory, string? InventoryInterim = null, string? PurchVariance = null, string? MaterialVariance = null);
/// A VAT posting setup row. Either give the repartition lines, or BC's shorthand (salesVat, purchaseVat, reverseChargeVat,
/// nonDeductiblePercent, salesTags, purchaseTags, ...) and the lines are made from it.
public record VatSetupReq(string? VatBusPostingGroup, string? VatProdPostingGroup, decimal Percent, string? SalesVat = null, string? PurchaseVat = null,
    string? VatIdentifier = null, string? CalcType = null, string? ReverseChargeVat = null, decimal? NonDeductiblePercent = null,
    string? VatClause = null, bool? Blocked = null, List<TaxRepReq>? Repartition = null, List<string>? SalesTags = null, List<string>? PurchaseTags = null,
    List<string>? ReverseChargeTags = null, List<string>? NonDeductibleTags = null, bool? PriceIncluded = null, bool? Division = null,
    string? Unrealized = null, string? UnrealizedSalesAccount = null, string? UnrealizedPurchaseAccount = null, string? TaxPaymentForm = null);
/// One repartition line: use = sale / purchase, doc = invoice / credit-memo, % of the tax, account (blank = the line's own account),
/// nonDeductible, unrealized, tags.
public record TaxRepReq(string Use, decimal Percent = 100, string? Account = null, List<string>? Tags = null, string? Doc = null,
    bool NonDeductible = false, bool Unrealized = false);
public record ReturnCurrencyReq(string? Currency = null, int? Decimals = null, string? RateSource = null, List<ReturnRateReq>? Rates = null);
public record ReturnRateReq(DateTime Date, decimal Rate, string? Currency = null, string? Source = null);
public record TaxCalcReq(string? VatBusPostingGroup, string? VatProdPostingGroup, string Use, decimal Amount, string? Doc = null, bool AmountIncludesTax = false);
public record VatSettingsReq(bool? UseVatDate = null, decimal? MaxVatDifference = null, string? SettlementAccount = null);
public record GroupReq(string Kind, string Code, string? Description);
public record VatStmtLineReq(string? RowNo, string? Description, string Type, string? AccountTotaling = null, string? PostingType = null,
    string? VatBusPostingGroup = null, string? VatProdPostingGroup = null, string? AmountType = null, string? RowTotaling = null,
    bool CalcOppositeSign = false, bool Print = true, string? BoxNo = null, string? Tags = null, string? Formula = null, string? CarryBox = null);
public record VatStatementReq(string? Description, List<VatStmtLineReq> Lines);
public record VatPeriodsReq(int Year);
public record VatReturnReq(string Period, string? Template = null, string? Statement = null);
public record VatSettleReq(DateTime From, DateTime To, DateTime? PostingDate = null, string? DocNo = null, bool Post = false);
public record PartyGroupReq(string Code, string Account);
public record AllocReq(string Account, decimal Percent, string? Dept, string? Project);
public record DimDefaultReq(string Table, string Key, string? Dept, string? Project);
public record RecurringReq(string Name, string Account, string BalAccount, decimal Amount, string? Dept = null, string? Project = null, List<AllocReq>? Allocations = null);
public record RunRecurringReq(DateTime Date);
public record CloseYearReq(int Year, string? Account);
public record BudgetReq(string Account, string Month, decimal Amount, string? Dept = null);
public record LineReq(string? Item, decimal Qty, decimal Price, string? Tax, string? Account, decimal Debit, decimal Credit, string? Memo,
    string? Dept = null, string? Project = null, List<AllocReq>? Allocations = null,
    string? Lot = null, string? Serial = null, DateTime? Expiry = null, List<TrackReq>? Tracking = null,
    string? VatProdPostingGroup = null, string? WhtProdPostingGroup = null,
    string? Charge = null, string? AssignMethod = null, List<string>? AssignTo = null, List<AssignReq>? Assignments = null,
    string? ReceiptNo = null, int? ReceiptLine = null, decimal? VatBaseAmount = null, string? Unit = null, string? Uom = null,
    string? Bin = null, string? NewBin = null, string? Variant = null);
/// One item charge assignment line: item ledger entry no. and 分配数量 (Qty. to Assign).
public record AssignReq(int Entry, decimal Qty);
public record DocReq(string Type, DateTime Date, string? Contact, string? Location, string? ToLocation, List<LineReq> Lines,
    string? Dept = null, string? Project = null, string? ReasonCode = null, DateTime? VatDate = null,
    string? CurrencyCode = null, string? PaymentTermsCode = null, DateTime? DueDate = null, string? ExternalDocNo = null);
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

    public static T Named<T>(IEnumerable<T> list, Func<T, string> name, string key, string what) => Find(list, name, key, what);

    internal static int Acc(BcMaster m, string? code) => code == null ? 0
        : m.Accounts.FirstOrDefault(a => a.Code == code)?.Id ?? throw new ArgumentException($"找不到科目：{code}");

    /// Group codes are created on first use; null or "" is the blank group.
    internal static string Group(List<GroupCode> list, string? code)
    {
        if (string.IsNullOrEmpty(code)) return "";
        if (list.All(g => g.Code != code)) list.Add(new GroupCode { Code = code });
        return code;
    }

    static CostingMethod Costing(string? s) => s switch
    {
        "fifo" or "FIFO" or "先进先出" => CostingMethod.Fifo,
        "standard" or "标准" => CostingMethod.Standard,
        "specific" or "个别计价" => CostingMethod.Specific,
        _ => CostingMethod.Average
    };

    static TrackingCode ParseTracking(string s) => s switch
    {
        "none" or "无" => TrackingCode.None, "lot" or "批号" => TrackingCode.Lot, "serial" or "序列号" => TrackingCode.Serial,
        "lot-expiry" or "批号+到期日" => TrackingCode.LotExpiry,
        _ => throw new ArgumentException($"追踪代码看不懂：{s}（none / lot / serial / lot-expiry）")
    };

    static ItemType ParseType(string s) => s switch
    {
        "inventory" or "库存" => ItemType.Inventory, "service" or "服务" => ItemType.Service,
        "non-inventory" or "noninventory" or "非库存" => ItemType.NonInventory,
        _ => throw new ArgumentException($"商品类型看不懂：{s}（inventory / service / non-inventory）")
    };

    static PriceProfitCalc ParseCalc(string s) => s switch
    {
        "profit=price-cost" or "利润=价格−成本" or "利润=价格-成本" => PriceProfitCalc.ProfitFromPrice,
        "price=cost+profit" or "价格=成本+利润" => PriceProfitCalc.PriceFromProfit,
        "none" or "不计算" => PriceProfitCalc.None,
        _ => throw new ArgumentException($"价格/利润计算看不懂：{s}（profit=price-cost / price=cost+profit / none）")
    };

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

    public static Location AddLocation(BcMaster m, LocationReq r)
    {
        if (m.Locations.Any(l => l.Name == r.Name)) throw new ArgumentException($"仓库 {r.Name} 已有");
        var l = new Location { Id = m.NextId(), Name = r.Name };
        m.Locations.Add(l);
        m.Log("仓库", l.Name, "名称", null, l.Name, "新增");
        return l;
    }

    public static ItemCategory AddCategory(BcMaster m, CategoryReq r)
    {
        if (m.Categories.Any(c => c.Code == r.Code)) throw new ArgumentException($"商品类别 {r.Code} 已有");
        if (r.Parent != null && m.Categories.All(c => c.Code != r.Parent)) throw new ArgumentException($"找不到上级类别：{r.Parent}");
        var c = new ItemCategory { Code = r.Code, Parent = r.Parent, Description = r.Description ?? "" };
        m.Categories.Add(c);
        m.Log("商品类别", c.Code, "上级", null, c.Parent ?? "（无）", "新增");
        return c;
    }

    public static Contact AddContact(BcMaster m, ContactReq r)
    {
        if (m.Contacts.Any(c => c.Name == r.Name)) throw new ArgumentException($"往来方 {r.Name} 已有");
        var c = new Contact { Id = m.NextId(), Name = r.Name };
        SetContact(m, c, r, isNew: true);
        m.Contacts.Add(c);
        return c;
    }

    public static void SetContact(BcMaster m, Contact c, ContactReq r, bool isNew = false)
    {
        var before = (c.GenBus, c.VatBus, c.CustomerGroup, c.VendorGroup);
        if (r.CustomerPostingGroup != null && m.CustomerGroups.All(g => g.Code != r.CustomerPostingGroup)) throw new ArgumentException($"找不到客户过账组：{r.CustomerPostingGroup}");
        if (r.VendorPostingGroup != null && m.VendorGroups.All(g => g.Code != r.VendorPostingGroup)) throw new ArgumentException($"找不到供应商过账组：{r.VendorPostingGroup}");
        if (r.GenBusPostingGroup != null) c.GenBus = Group(m.GenBusGroups, r.GenBusPostingGroup);
        if (r.VatBusPostingGroup != null) c.VatBus = Group(m.VatBusGroups, r.VatBusPostingGroup);
        if (r.WhtBusPostingGroup != null)
        {
            m.Log("往来方", c.Name, "预扣税业务过账组", c.WhtBus == "" ? null : c.WhtBus, r.WhtBusPostingGroup == "" ? null : r.WhtBusPostingGroup, isNew ? "新增" : "修改");
            c.WhtBus = Group(m.WhtBusGroups, r.WhtBusPostingGroup);
        }
        if (r.CustomerPostingGroup != null) c.CustomerGroup = r.CustomerPostingGroup;
        if (r.VendorPostingGroup != null) c.VendorGroup = r.VendorPostingGroup;
        if (r.Country != null) { m.Log("往来方", c.Name, "国家", c.Country == "" ? null : c.Country, r.Country); c.Country = r.Country; }
        var oldReg = c.VatRegNo;
        if (r.VatRegistrationNo != null) c.VatRegNo = r.VatRegistrationNo;
        m.Log("往来方", c.Name, "增值税登记号", isNew || oldReg == "" ? null : oldReg, c.VatRegNo == "" ? null : c.VatRegNo, isNew ? "新增" : "修改");
        c.IsCustomer = r.Customer ?? c.CustomerGroup != null;
        c.IsVendor = r.Vendor ?? c.VendorGroup != null;
        // A customer / vendor gets the next number of its side the first time it becomes one.
        if (c.IsCustomer && c.Cust.No == "") c.Cust.No = PartyCardOps.NextNo(m, true);
        if (c.IsVendor && c.Vend.No == "") c.Vend.No = PartyCardOps.NextNo(m, false);
        c.LastModified = (m.Clock ?? DateTime.Now).Date;
        var t = isNew ? "新增" : "修改";
        m.Log("往来方", c.Name, "一般业务过账组", isNew ? null : before.GenBus, c.GenBus, t);
        m.Log("往来方", c.Name, "增值税业务过账组", isNew ? null : before.VatBus, c.VatBus, t);
        m.Log("往来方", c.Name, "客户过账组", isNew ? null : before.CustomerGroup, c.CustomerGroup, t);
        m.Log("往来方", c.Name, "供应商过账组", isNew ? null : before.VendorGroup, c.VendorGroup, t);
        FinanceOps.SetFinance(m, c, new(r.CurrencyCode, r.PaymentTermsCode, r.ReminderTermsCode, r.FinChargeTermsCode, r.CreditLimit, r.ApplicationMethod));
    }

    public static ItemTemplate PutTemplate(BcMaster m, TemplateReq r)
    {
        var t = m.Templates.FirstOrDefault(x => x.Code == r.Code);
        if (t == null) { m.Templates.Add(t = new ItemTemplate { Code = r.Code }); m.Log("商品模板", t.Code, "代码", null, t.Code, "新增"); }
        if (r.Category != null) t.Category = r.Category;
        if (r.CostingMethod != null) t.Costing = Costing(r.CostingMethod);
        if (r.GenProdPostingGroup != null) t.GenProd = Group(m.GenProdGroups, r.GenProdPostingGroup);
        if (r.InventoryPostingGroup != null) t.InvGroup = Group(m.InvGroups, r.InventoryPostingGroup);
        if (r.VatProdPostingGroup != null) t.VatProd = Group(m.VatProdGroups, r.VatProdPostingGroup);
        return t;
    }

    /// New item: the template (if given) fills the fields first; fields in the request override it.
    public static Item AddItem(BcMaster m, ItemReq r)
    {
        if (m.ItemByName(r.Name) != null) throw new ArgumentException($"商品 {r.Name} 已有");
        var item = new Item { Id = m.NextId(), No = m.NextItemNo(), Name = r.Name, Unit = r.Unit ?? "件" };
        if (r.Template != null)
        {
            var t = m.Templates.FirstOrDefault(x => x.Code == r.Template) ?? throw new ArgumentException($"找不到商品模板：{r.Template}");
            item.Category = t.Category; item.Costing = t.Costing; item.GenProd = t.GenProd; item.InvGroup = t.InvGroup; item.VatProd = t.VatProd;
        }
        SetItem(m, item, r, isNew: true);
        m.Items.Add(item);
        return item;
    }

    /// Change item card fields: affects new postings only; nothing posted moves.
    public static void SetItem(BcMaster m, Item item, ItemReq r, bool isNew = false)
    {
        var before = (item.Category, item.Costing, item.GenProd, item.InvGroup, item.VatProd);
        var before2 = (item.Type, item.UnitPrice, item.ProfitPercent, item.PriceCalc, item.StandardCost, item.IndirectCostPercent, item.Blocked, item.SalesBlocked, item.PurchaseBlocked, item.Unit);
        var beforeTracking = item.Tracking;
        if (r.TrackingCode != null) item.Tracking = ParseTracking(r.TrackingCode);
        if (r.Type != null) item.Type = ParseType(r.Type);
        if (r.UnitPrice is { } up) item.UnitPrice = up;
        if (r.ProfitPercent is { } pp) item.ProfitPercent = pp;
        if (r.PriceProfitCalc != null) item.PriceCalc = ParseCalc(r.PriceProfitCalc);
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
        if (r.Category != null && m.Categories.All(c => c.Code != r.Category)) throw new ArgumentException($"找不到商品类别：{r.Category}");
        if (r.Unit != null) item.Unit = r.Unit;
        if (r.Category != null) item.Category = r.Category;
        if (r.CostingMethod != null) item.Costing = Costing(r.CostingMethod);
        if (r.GenProdPostingGroup != null) item.GenProd = Group(m.GenProdGroups, r.GenProdPostingGroup);
        if (r.InventoryPostingGroup != null) item.InvGroup = Group(m.InvGroups, r.InventoryPostingGroup);
        if (r.VatProdPostingGroup != null) item.VatProd = Group(m.VatProdGroups, r.VatProdPostingGroup);
        if (r.WhtProdPostingGroup != null)
        {
            m.Log("商品", item.Name, "预扣税产品过账组", item.WhtProd == "" ? null : item.WhtProd, r.WhtProdPostingGroup == "" ? null : r.WhtProdPostingGroup, isNew ? "新增" : "修改");
            item.WhtProd = Group(m.WhtProdGroups, r.WhtProdPostingGroup);
        }
        var t = isNew ? "新增" : "修改";
        m.Log("商品", item.Name, "商品类别", isNew ? null : before.Category, item.Category, t);
        m.Log("商品", item.Name, "计价方法", isNew ? null : before.Costing.Text(), item.Costing.Text(), t);
        m.Log("商品", item.Name, "一般产品过账组", isNew ? null : before.GenProd, item.GenProd, t);
        m.Log("商品", item.Name, "存货过账组", isNew ? null : before.InvGroup, item.InvGroup, t);
        m.Log("商品", item.Name, "增值税产品过账组", isNew ? null : before.VatProd, item.VatProd, t);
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
        // 商品计量单位: the base unit is always one (ItemUoms.cs); the request may add others and set the purchase / sales unit.
        Uom.SetUoms(m, item, r.UnitsOfMeasure, r.PurchUnitOfMeasure, r.SalesUnitOfMeasure);
    }

    public static Item FindItem(BcMaster m, string name) =>
        m.ItemByName(name) ?? m.Items.FirstOrDefault(i => i.No == name) ?? Find(m.Items, i => i.Name, name, "商品");

    // ---------- posting setups (one row per exact combination) ----------
    public static GeneralSetup PutGeneralSetup(BcMaster m, GeneralSetupReq r)
    {
        string bus = Group(m.GenBusGroups, r.GenBusPostingGroup), prod = Group(m.GenProdGroups, r.GenProdPostingGroup);
        var g = m.GeneralSetups.FirstOrDefault(x => x.GenBus == bus && x.GenProd == prod);
        var isNew = g == null;
        if (g == null) m.GeneralSetups.Add(g = new GeneralSetup { GenBus = bus, GenProd = prod });
        var before = (g.SalesAccountId, g.CogsAccountId, g.PurchaseAccountId, g.InvAdjAccountId);
        if (r.Sales != null) g.SalesAccountId = Acc(m, r.Sales);
        if (r.Cogs != null) g.CogsAccountId = Acc(m, r.Cogs);
        if (r.Purchase != null) g.PurchaseAccountId = Acc(m, r.Purchase);
        if (r.InventoryAdjustment != null) g.InvAdjAccountId = Acc(m, r.InventoryAdjustment);
        var before2 = (g.DirectCostAppliedAccountId, g.InvtAccrualInterimAccountId);
        if (r.DirectCostApplied != null) g.DirectCostAppliedAccountId = Acc(m, r.DirectCostApplied);
        if (r.InvtAccrualInterim != null) g.InvtAccrualInterimAccountId = Acc(m, r.InvtAccrualInterim);
        var beforePrepmt = g.PurchPrepaymentsAccountId;
        if (r.PurchPrepayments != null) g.PurchPrepaymentsAccountId = r.PurchPrepayments == "" ? 0 : Acc(m, r.PurchPrepayments);
        // 采购发票折扣 / 采购行折扣科目 (PurchPricing.cs).
        var beforeDisc = (g.PurchInvDiscAccountId, g.PurchLineDiscAccountId);
        if (r.PurchInvDisc != null) g.PurchInvDiscAccountId = r.PurchInvDisc == "" ? 0 : Acc(m, r.PurchInvDisc);
        if (r.PurchLineDisc != null) g.PurchLineDiscAccountId = r.PurchLineDisc == "" ? 0 : Acc(m, r.PurchLineDisc);
        var rec = $"{(bus == "" ? "（空）" : bus)} × {(prod == "" ? "（空）" : prod)}";
        var t = isNew ? "新增" : "修改";
        m.Log("一般过账设置", rec, "采购发票折扣科目", m.Code(beforeDisc.PurchInvDiscAccountId), m.Code(g.PurchInvDiscAccountId), t);
        m.Log("一般过账设置", rec, "采购行折扣科目", m.Code(beforeDisc.PurchLineDiscAccountId), m.Code(g.PurchLineDiscAccountId), t);
        m.Log("一般过账设置", rec, "销售科目", m.Code(before.SalesAccountId), m.Code(g.SalesAccountId), t);
        m.Log("一般过账设置", rec, "销售成本科目", m.Code(before.CogsAccountId), m.Code(g.CogsAccountId), t);
        m.Log("一般过账设置", rec, "采购科目", m.Code(before.PurchaseAccountId), m.Code(g.PurchaseAccountId), t);
        m.Log("一般过账设置", rec, "存货调整科目", m.Code(before.InvAdjAccountId), m.Code(g.InvAdjAccountId), t);
        m.Log("一般过账设置", rec, "直接成本应用科目", m.Code(before2.DirectCostAppliedAccountId), m.Code(g.DirectCostAppliedAccountId), t);
        m.Log("一般过账设置", rec, "存货应计科目（暂估）", m.Code(before2.InvtAccrualInterimAccountId), m.Code(g.InvtAccrualInterimAccountId), t);
        m.Log("一般过账设置", rec, "采购预付款科目", m.Code(beforePrepmt), m.Code(g.PurchPrepaymentsAccountId), t);
        return g;
    }

    public static InventorySetup PutInventorySetup(BcMaster m, InventorySetupReq r)
    {
        var loc = r.Location ?? "";
        if (loc != "" && m.Locations.All(l => l.Name != loc)) throw new ArgumentException($"找不到仓库：{loc}");
        var grp = Group(m.InvGroups, r.InventoryPostingGroup);
        var s = m.InventorySetups.FirstOrDefault(x => x.Location == loc && x.InvGroup == grp);
        var isNew = s == null;
        if (s == null) m.InventorySetups.Add(s = new InventorySetup { Location = loc, InvGroup = grp });
        var old = s.InventoryAccountId;
        s.InventoryAccountId = Acc(m, r.Inventory);
        m.Log("存货过账设置", $"{(loc == "" ? "（空）" : loc)} × {grp}", "存货科目", m.Code(old), m.Code(s.InventoryAccountId), isNew ? "新增" : "修改");
        if (r.InventoryInterim != null)
        {
            var oldI = s.InterimAccountId;
            s.InterimAccountId = Acc(m, r.InventoryInterim);
            m.Log("存货过账设置", $"{(loc == "" ? "（空）" : loc)} × {grp}", "存货科目（暂估）", m.Code(oldI), m.Code(s.InterimAccountId), isNew ? "新增" : "修改");
        }
        if (r.PurchVariance != null)
        {
            var oldV = s.PurchVarianceAccountId;
            s.PurchVarianceAccountId = r.PurchVariance == "" ? 0 : Acc(m, r.PurchVariance);
            m.Log("存货过账设置", $"{(loc == "" ? "（空）" : loc)} × {grp}", "采购差异科目", m.Code(oldV), m.Code(s.PurchVarianceAccountId), isNew ? "新增" : "修改");
        }
        if (r.MaterialVariance != null)
        {
            var oldM = s.MaterialVarianceAccountId;
            s.MaterialVarianceAccountId = r.MaterialVariance == "" ? 0 : Acc(m, r.MaterialVariance);
            m.Log("存货过账设置", $"{(loc == "" ? "（空）" : loc)} × {grp}", "材料差异科目", m.Code(oldM), m.Code(s.MaterialVarianceAccountId), isNew ? "新增" : "修改");
        }
        return s;
    }

    public static List<TaxRep> Reps(BcMaster m, List<TaxRepReq> reps) => reps.Select(x => new TaxRep
    {
        Use = TaxText.ParseUse(x.Use), Doc = TaxText.ParseDoc(x.Doc), Percent = x.Percent, AccountId = Acc(m, x.Account),
        NonDeductible = x.NonDeductible, Unrealized = x.Unrealized, Tags = x.Tags ?? []
    }).ToList();

    public static string RepText(BcMaster m, List<TaxRep> reps) => string.Join("；", reps.Select(x =>
        $"{x.Use.Text()}{x.Doc.Text()} {x.Percent:0.##}% → {(x.AccountId == 0 ? "本行科目" : m.Code(x.AccountId))}{(x.IsNonDeductible ? " 不可抵扣" : "")}{(x.Unrealized ? " 未实现" : "")}{(x.Tags.Count > 0 ? " [" + string.Join(",", x.Tags) + "]" : "")}"));

    /// Create or change a VAT posting setup row. The repartition lines are the truth; BC's account fields are a shorthand that writes them.
    public static VatSetup PutVatSetup(BcMaster m, VatSetupReq r)
    {
        string bus = Group(m.VatBusGroups, r.VatBusPostingGroup), prod = Group(m.VatProdGroups, r.VatProdPostingGroup);
        var v = m.VatSetups.FirstOrDefault(x => x.VatBus == bus && x.VatProd == prod);
        var isNew = v == null;
        if (v == null) m.VatSetups.Add(v = new VatSetup { Id = m.NextId(), VatBus = bus, VatProd = prod });
        var before = (v.Rate, v.Identifier, v.CalcType, v.Clause, v.Blocked, Reps: RepText(m, v.Repartition), v.Unrealized, v.PriceIncluded);
        v.Rate = r.Percent / 100;
        if (r.VatIdentifier != null) v.Identifier = r.VatIdentifier;
        if (r.CalcType != null) v.CalcType = r.CalcType switch
        {
            "normal" or "普通" => VatCalcType.Normal, "reverse-charge" or "反向征收" => VatCalcType.ReverseCharge, "full" or "full-vat" or "全额税" => VatCalcType.FullVat,
            _ => throw new ArgumentException($"计算类型看不懂：{r.CalcType}（normal / reverse-charge / full）")
        };
        if (r.PriceIncluded is { } pi) v.PriceIncluded = pi;
        if (r.Division is { } dv) v.Division = dv;
        if (r.Unrealized != null) v.Unrealized = TaxText.ParseUnrealized(r.Unrealized);
        if (r.UnrealizedSalesAccount != null) v.UnrealizedSalesAccountId = Acc(m, r.UnrealizedSalesAccount);
        if (r.UnrealizedPurchaseAccount != null) v.UnrealizedPurchAccountId = Acc(m, r.UnrealizedPurchaseAccount);
        if (r.TaxPaymentForm != null) v.TaxPaymentForm = r.TaxPaymentForm;
        if (r.Repartition != null) v.Repartition = Reps(m, r.Repartition);
        else if (r.SalesVat != null || r.PurchaseVat != null || isNew)
        {
            // BC's shorthand: sales VAT 100% → 销项税科目; purchase VAT → 进项税科目 less 不可抵扣 % (into the line's cost);
            // reverse charge: +100% 进项税科目, −100% 反向征收科目.
            var nd = r.NonDeductiblePercent ?? v.NonDeductiblePercent;
            if (nd < 0 || nd > 100) throw new ArgumentException("不可抵扣 % 要在 0 ~ 100");
            int sales = r.SalesVat != null ? Acc(m, r.SalesVat) : v.SalesAccountId, purch = r.PurchaseVat != null ? Acc(m, r.PurchaseVat) : v.PurchaseAccountId;
            var rc = r.ReverseChargeVat != null ? Acc(m, r.ReverseChargeVat) : v.ReverseChargeAccountId;
            if (v.CalcType == VatCalcType.ReverseCharge && rc == 0) throw new ArgumentException("反向征收要填反向征收科目（reverseChargeVat）");
            var reps = new List<TaxRep> { new() { Use = TaxUse.Sale, AccountId = sales, Tags = r.SalesTags ?? [] } };
            if (nd < 100 || v.CalcType != VatCalcType.Normal)
                reps.Add(new() { Use = TaxUse.Purchase, Percent = v.CalcType == VatCalcType.Normal ? 100 - nd : 100, AccountId = purch, Tags = r.PurchaseTags ?? [] });
            if (nd > 0 && v.CalcType == VatCalcType.Normal)
                reps.Add(new() { Use = TaxUse.Purchase, Percent = nd, AccountId = 0, NonDeductible = true, Tags = r.NonDeductibleTags ?? [] });
            if (v.CalcType == VatCalcType.ReverseCharge) reps.Add(new() { Use = TaxUse.Purchase, Percent = -100, AccountId = rc, Tags = r.ReverseChargeTags ?? [] });
            v.Repartition = reps;
        }
        foreach (var x in v.Repartition)
        {
            if (x.Use == TaxUse.Sale && x.AccountId == 0 && v.Rate != 0) throw new ArgumentException($"增值税过账设置 {v.Code}：销售的分配行要有科目");
            if (x.Unrealized && v.Unrealized == UnrealizedType.None) throw new ArgumentException($"增值税过账设置 {v.Code}：分配行标了未实现，但未实现增值税类型是「无」");
        }
        if (v.Unrealized != UnrealizedType.None && v.Repartition.Any(x => x.Unrealized && x.Use == TaxUse.Purchase) && v.UnrealizedPurchAccountId == 0)
            throw new ArgumentException($"增值税过账设置 {v.Code}：要填采购未实现增值税科目（unrealizedPurchaseAccount）");
        if (v.Unrealized != UnrealizedType.None && v.Repartition.Any(x => x.Unrealized && x.Use == TaxUse.Sale) && v.UnrealizedSalesAccountId == 0)
            throw new ArgumentException($"增值税过账设置 {v.Code}：要填销售未实现增值税科目（unrealizedSalesAccount）");
        if (v.Unrealized == UnrealizedType.TaxPayment && v.TaxPaymentForm == "") throw new ArgumentException($"增值税过账设置 {v.Code}：缴税时实现要填缴税单据（taxPaymentForm）");
        if (r.VatClause != null) v.Clause = r.VatClause;
        if (r.Blocked is { } b) v.Blocked = b;
        var rec = $"{bus} × {prod}"; var t = isNew ? "新增" : "修改";
        m.Log("增值税过账设置", rec, "税率", isNew ? null : before.Rate.ToString("P0"), v.Rate.ToString("P0"), t);
        m.Log("增值税过账设置", rec, "增值税标识", before.Identifier == "" ? null : before.Identifier, v.Identifier == "" ? null : v.Identifier, t);
        m.Log("增值税过账设置", rec, "计算类型", isNew ? null : before.CalcType.Text(), v.CalcType.Text(), t);
        m.Log("增值税过账设置", rec, "价格含税", before.PriceIncluded ? "是" : null, v.PriceIncluded ? (v.Division ? "是（倒算）" : "是") : null, t);
        m.Log("增值税过账设置", rec, "分配行", before.Reps == "" ? null : before.Reps, RepText(m, v.Repartition), t);
        m.Log("增值税过账设置", rec, "未实现增值税类型", isNew || before.Unrealized == UnrealizedType.None ? null : before.Unrealized.Text(),
            v.Unrealized == UnrealizedType.None ? null : v.Unrealized.Text(), t);
        m.Log("增值税过账设置", rec, "增值税条款", before.Clause == "" ? null : before.Clause, v.Clause == "" ? null : v.Clause, t);
        m.Log("增值税过账设置", rec, "冻结", before.Blocked ? "是" : null, v.Blocked ? "是" : null, t);
        return v;
    }

    /// 申报币种 and its rates (e.g. KHR at the NBC month-end rate).
    public static CompanyInfo SetReturnCurrency(BcMaster m, ReturnCurrencyReq r)
    {
        var c = m.Company;
        if (r.Currency != null) { m.Log("公司信息", c.Code, "申报币种", c.ReturnCurrency == "" ? null : c.ReturnCurrency, r.Currency); c.ReturnCurrency = r.Currency; }
        if (r.Decimals is { } d) c.ReturnCurrencyDecimals = d is < 0 or > 4 ? throw new ArgumentException("申报币种小数位要在 0 ~ 4") : d;
        if (r.RateSource != null) { m.Log("公司信息", c.Code, "申报汇率来源", c.ReturnRateSource == "" ? null : c.ReturnRateSource, r.RateSource); c.ReturnRateSource = r.RateSource; }
        foreach (var x in r.Rates ?? [])
        {
            if (x.Rate <= 0) throw new ArgumentException("汇率要大于 0");
            var cur = x.Currency ?? c.ReturnCurrency;
            var src = x.Source ?? c.ReturnRateSource;
            m.ReturnRates.RemoveAll(y => y.Currency == cur && y.Date == x.Date && y.Source == src);
            m.ReturnRates.Add(new ReturnRate { Currency = cur, Date = x.Date, Rate = x.Rate, Source = src });
            m.Log("申报汇率", $"{cur} {x.Date:yyyy-MM-dd}", "汇率", null, $"1 {c.Currency} = {x.Rate} {cur}（{src}）", "新增");
        }
        m.ReturnRates.Sort((a, b) => a.Date.CompareTo(b.Date));
        return c;
    }

    /// 增值税业务 / 产品过账组 (and the other posting groups): code and description.
    public static GroupCode PutGroup(BcMaster m, GroupReq r)
    {
        var list = r.Kind switch
        {
            "vat-bus" or "增值税业务过账组" => m.VatBusGroups, "vat-prod" or "增值税产品过账组" => m.VatProdGroups,
            "gen-bus" or "一般业务过账组" => m.GenBusGroups, "gen-prod" or "一般产品过账组" => m.GenProdGroups, "inventory" or "存货过账组" => m.InvGroups,
            "wht-bus" or "预扣税业务过账组" => m.WhtBusGroups, "wht-prod" or "预扣税产品过账组" => m.WhtProdGroups,
            _ => throw new ArgumentException($"kind 看不懂：{r.Kind}（vat-bus / vat-prod / gen-bus / gen-prod / inventory / wht-bus / wht-prod）")
        };
        Group(list, r.Code);
        var g = list.First(x => x.Code == r.Code);
        if (r.Description != null) { m.Log("过账组", r.Code, "说明", g.Description == "" ? null : g.Description, r.Description); g.Description = r.Description; }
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
        if (m.VatStatementTemplates.All(t => t.Code != template)) m.VatStatementTemplates.Add(new GroupCode { Code = template, Description = template == "VAT" ? "增值税报表" : template });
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
            VatBus = l.VatBusPostingGroup ?? "", VatProd = l.VatProdPostingGroup ?? "",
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
        if (g == null) list.Add(g = new PartyGroup { Code = r.Code });
        var old = g.AccountId;
        g.AccountId = Acc(m, r.Account);
        m.Log(list == m.CustomerGroups ? "客户过账组" : "供应商过账组", g.Code, list == m.CustomerGroups ? "应收科目" : "应付科目", m.Code(old), m.Code(g.AccountId), isNew ? "新增" : "修改");
        return g;
    }

    /// 预扣税过账设置 row (WHT bus × WHT prod): create or replace.
    public static WhtSetup PutWhtSetup(BcMaster m, WhtSetupReq r)
    {
        string bus = Group(m.WhtBusGroups, r.WhtBusPostingGroup), prod = Group(m.WhtProdGroups, r.WhtProdPostingGroup);
        if (bus == "" || prod == "") throw new ArgumentException("预扣税过账设置要有业务组和产品组");
        if (r.Percent < 0 || r.Percent > 100) throw new ArgumentException("预扣税 % 要在 0 ~ 100");
        var w = m.WhtSetups.FirstOrDefault(x => x.WhtBus == bus && x.WhtProd == prod);
        var isNew = w == null;
        if (w == null) m.WhtSetups.Add(w = new WhtSetup { WhtBus = bus, WhtProd = prod });
        var before = w.Percent;
        w.Percent = r.Percent;
        if (r.Repartition != null) w.Repartition = Reps(m, r.Repartition);
        else if (r.PayableAccount != null || r.PrepaidAccount != null)
        {
            // Shorthand: what we withhold 100% -> 应付预扣税科目; what is withheld from us 100% -> 预付预扣税科目.
            w.Repartition = [];
            if (r.PayableAccount != null) w.Repartition.Add(new TaxRep { Use = TaxUse.Purchase, AccountId = Acc(m, r.PayableAccount), Tags = r.PayableTags ?? [] });
            if (r.PrepaidAccount != null) w.Repartition.Add(new TaxRep { Use = TaxUse.Sale, AccountId = Acc(m, r.PrepaidAccount), Tags = r.PrepaidTags ?? [] });
        }
        if (r.RevenueType != null) w.RevenueType = r.RevenueType;
        if (r.ReturnForm != null) w.ReturnForm = r.ReturnForm;
        m.Log("预扣税过账设置", $"{bus} × {prod}", "预扣税 %", isNew ? null : before.ToString("0.##"), w.Percent.ToString("0.##"), isNew ? "新增" : "修改");
        return w;
    }

    // ---------- documents ----------
    public static GlDoc Post(GlBook gl, DocReq r)
    {
        var m = gl.M;
        var kind = r.Type switch
        {
            "purchase" => GlKind.PurchaseInvoice, "sale" => GlKind.SalesInvoice, "adjustment" => GlKind.Adjustment,
            "transfer" => GlKind.Transfer, "manual" => GlKind.Journal, "receipt" => GlKind.PurchaseReceipt,
            _ => throw new ArgumentException($"单据类型看不懂：{r.Type}（purchase / receipt / sale / adjustment / transfer / manual）")
        };
        var d = gl.NewDoc(kind, r.Date);
        d.Dept = r.Dept; d.Project = r.Project; d.VatDate = r.VatDate;
        if (r.ReasonCode != null && m.ReasonCodes.All(x => x.Code != r.ReasonCode)) throw new ArgumentException($"找不到原因代码：{r.ReasonCode}");
        d.ReasonCode = r.ReasonCode;
        if (r.Location != null) d.LocationId = Find(m.Locations, l => l.Name, r.Location, "仓库").Id;
        if (r.ToLocation != null) d.ToLocationId = Find(m.Locations, l => l.Name, r.ToLocation, "仓库").Id;
        if (kind is GlKind.PurchaseInvoice or GlKind.SalesInvoice or GlKind.PurchaseReceipt)
            d.ContactId = Find(m.Contacts, c => c.Name, r.Contact ?? throw new ArgumentException("往来方必填"), "往来方").Id;
        if (kind == GlKind.Transfer && (d.ToLocationId == 0 || d.ToLocationId == d.LocationId)) throw new ArgumentException("调入仓库必填，且不能和调出相同");
        if (kind is GlKind.PurchaseInvoice or GlKind.SalesInvoice or GlKind.PurchaseReceipt)
        {
            // Currency and payment terms: the document's, else the customer's / vendor's card (BC copies them onto the document).
            var c = m.ContactById(d.ContactId)!;
            d.Currency = r.CurrencyCode ?? c.Currency;
            if (d.Currency != "") gl.Cur(d.Currency);
            d.PaymentTerms = r.PaymentTermsCode ?? c.PaymentTerms;
            d.ExtDocNo = r.ExternalDocNo ?? "";
            if (r.PaymentTermsCode != null && gl.Terms(r.PaymentTermsCode) is { } t)
            {
                d.DueDate = DateFormula.Calc(t.DueDateCalc, r.Date);
                if (t.DiscountPct != 0) { d.PmtDiscDate = DateFormula.Calc(t.DiscountDateCalc, r.Date); d.PmtDiscPct = t.DiscountPct; }
            }
            if (r.DueDate != null) d.DueDate = r.DueDate;
        }
        foreach (var l in r.Lines)
        {
            if (kind == GlKind.Journal)
            {
                var acc = Acc(m, l.Account ?? throw new ArgumentException("凭证行要有科目"));
                if (gl.InfoOf(acc).Type != AccType.Posting) throw new ArgumentException($"{l.Account} 不是过账科目");
                if (l.Allocations is { Count: > 0 } al)
                {
                    // Allocation: one line becomes a line per share (account and dimensions from the share).
                    var sign = l.Debit != 0 ? 1 : -1;
                    foreach (var (a, amt) in GlBook.Allocate(l.Debit != 0 ? l.Debit : l.Credit, al.Select(x => new Alloc(x.Account, x.Percent, x.Dept, x.Project)).ToList()))
                        d.Lines.Add(new GlLine
                        {
                            AccountId = Acc(m, a.Account), Debit = sign > 0 ? amt : 0, Credit = sign < 0 ? amt : 0,
                            Memo = $"{l.Memo}（分摊 {a.Percent}%）", Dept = a.Dept, Project = a.Project
                        });
                    d.Origin = "分摊";
                    continue;
                }
                d.Lines.Add(new GlLine { AccountId = acc, Debit = l.Debit, Credit = l.Credit, Memo = l.Memo ?? "", Dept = l.Dept, Project = l.Project });
                continue;
            }
            if (l.Charge != null) { d.Lines.Add(InventoryCostOps.ChargeLine(gl, d, l)); continue; }
            if (l.ReceiptNo != null) { d.Lines.Add(InventoryCostOps.ReceiptLine(gl, d, l)); continue; }
            var item = FindItem(m, l.Item ?? throw new ArgumentException("行要有商品"));
            if (kind != GlKind.Adjustment && l.Qty <= 0) throw new ArgumentException("数量要大于 0");
            // 单位代码 (unit / uom): qty and price are in that unit; blank = the base unit (a sale: the item's 销售计量单位).
            var uom = item.UomOf(l.Unit ?? l.Uom ?? (kind == GlKind.SalesInvoice ? item.SalesUom : null), "unit");
            var baseQty = Uom.Base(l.Qty, uom.QtyPer);
            // Item tracking: one document line per lot / serial (tracking quantities are in the base unit, as in BC).
            var inbound = kind is GlKind.PurchaseInvoice or GlKind.PurchaseReceipt || (kind == GlKind.Adjustment && l.Qty > 0);
            var given = l.Tracking ?? (l.Lot != null || l.Serial != null ? [new TrackReq(l.Lot, l.Serial, l.Expiry, Math.Abs(baseQty))] : null);
            var parts = item.Type == ItemType.Inventory ? gl.TrackingParts(item, baseQty, inbound, d.LocationId, given) : [new TrackPart(baseQty, null, null, null)];
            var uomQtys = Uom.Split(l.Qty, uom.QtyPer, parts.Select(p => p.Qty).ToList());
            foreach (var (part, uq) in parts.Zip(uomQtys))
                d.Lines.Add(Uom.Mark(new GlLine
                {
                    // A sales line without a price takes the item's unit price (per its price/profit calculation), per the line's unit.
                    ItemId = item.Id, Qty = part.Qty, Price = l.Price == 0 && kind == GlKind.SalesInvoice ? gl.EffectivePrice(item) * uom.QtyPer : l.Price,
                    Dept = l.Dept, Project = l.Project, LotNo = part.Lot, SerialNo = part.Serial, Expiry = part.Expiry,
                    // VAT comes from the VAT posting setup: the contact's VAT bus. group × the item's VAT prod. group
                    // (the line may change the VAT prod. group, as in BC).
                    TaxCodeId = kind is not (GlKind.PurchaseInvoice or GlKind.SalesInvoice) ? 0
                        : l.VatProdPostingGroup != null ? m.VatRow(m.ContactById(d.ContactId)?.VatBus ?? "", l.VatProdPostingGroup).Id
                        : m.VatRow(item, m.ContactById(d.ContactId)).Id,
                    // WHT prod. group: the line's, else the item's; WHT itself is calculated at payment.
                    WhtProd = l.WhtProdPostingGroup ?? (item.WhtProd == "" ? null : item.WhtProd),
                    VatBase = l.VatBaseAmount,
                    // 库位 (Warehouse.cs): bin / newBin at a bin-mandatory location; blank = the default bin.
                    BinCode = string.IsNullOrEmpty(l.Bin) ? null : l.Bin, NewBinCode = string.IsNullOrEmpty(l.NewBin) ? null : l.NewBin,
                    // 变体 (PurchPricing.cs): variant = one of the item's variant codes; blank = none.
                    VariantCode = GlBook.CheckVariant(item, l.Variant, "variant")
                }, item, uom, uq));
        }
        return Posted(gl, d);
    }

    /// Credit memo for an invoice, reversal for a manual journal, an adjustment or a transfer.
    public static GlDoc Reverse(GlBook gl, string no, ReverseReq? r)
    {
        var orig = gl.Doc(no) ?? throw new ArgumentException($"找不到单据：{no}");
        if (orig.AppliesToDocId != 0) throw new ArgumentException($"{no} 本身是冲销单");
        if (gl.CorrectedBy(orig) is { } by) throw new ArgumentException($"{no} 已经被 {by.No} 冲过");
        if (r?.ReasonCode != null && gl.M.ReasonCodes.All(x => x.Code != r.ReasonCode)) throw new ArgumentException($"找不到原因代码：{r.ReasonCode}");
        var d = gl.Correction(orig, r?.Date ?? orig.Date);
        d.Correction = r?.Correction ?? gl.CorrectionDefault;
        d.ReasonCode = r?.ReasonCode;
        return Posted(gl, d);
    }

    static GlDoc Posted(GlBook gl, GlDoc d)
    {
        if (gl.Post(d) is { } err) { gl.Docs.Remove(d); throw new ArgumentException(err); }
        return d;
    }

    // ---------- G/L features ----------
    public static Account AddGlAccount(GlBook gl, AccountReq r)
    {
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
        return a;
    }

    public static string SetDefaultDims(GlBook gl, DimDefaultReq r)
    {
        var m = gl.M;
        switch (r.Table)
        {
            case "account":
                var i = gl.InfoOf(Acc(m, r.Key));
                m.Log("默认维度", $"科目 {r.Key}", "部门", i.Dept, r.Dept); m.Log("默认维度", $"科目 {r.Key}", "项目", i.Project, r.Project);
                i.Dept = r.Dept; i.Project = r.Project; break;
            case "item":
                var it = FindItem(m, r.Key); var od = gl.ItemDims.GetValueOrDefault(it.Id);
                m.Log("默认维度", $"商品 {it.Name}", "部门", od.Dept, r.Dept); m.Log("默认维度", $"商品 {it.Name}", "项目", od.Project, r.Project);
                gl.ItemDims[it.Id] = (r.Dept, r.Project); break;
            case "contact":
                var c = Find(m.Contacts, x => x.Name, r.Key, "往来方"); var oc = gl.ContactDims.GetValueOrDefault(c.Id);
                m.Log("默认维度", $"往来方 {c.Name}", "部门", oc.Dept, r.Dept); m.Log("默认维度", $"往来方 {c.Name}", "项目", oc.Project, r.Project);
                gl.ContactDims[c.Id] = (r.Dept, r.Project); break;
            default: throw new ArgumentException("table 用 account / item / contact");
        }
        return $"{r.Key}：部门 {r.Dept ?? "-"}，项目 {r.Project ?? "-"}";
    }

    public static Recurring AddRecurring(GlBook gl, RecurringReq r)
    {
        var m = gl.M;
        var rec = new Recurring
        {
            Id = gl.RecurringLines.Count + 1, Name = r.Name, AccountId = Acc(m, r.Account), BalAccountId = Acc(m, r.BalAccount),
            Amount = r.Amount, Dept = r.Dept, Project = r.Project,
            Allocations = (r.Allocations ?? []).Select(a => { Acc(m, a.Account); return new Alloc(a.Account, a.Percent, a.Dept, a.Project); }).ToList()
        };
        if (rec.Allocations.Count > 0 && rec.Allocations.Sum(a => a.Percent) != 100) throw new ArgumentException("分摊比例合计要等于 100");
        gl.RecurringLines.Add(rec);
        return rec;
    }

    public static void SetBudget(GlBook gl, BudgetReq r)
    {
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
