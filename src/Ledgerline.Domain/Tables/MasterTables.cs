using Ledgerline.Domain.GeneralLedger;

namespace Ledgerline.Domain.Tables;

/// 商品列表筛选里数据库能先筛掉的条件（只会多给，不会少给：调用方再按原来的条件在内存里过一遍）。null / 空 = 不限。
public sealed record ItemPrefilter(string? Search, string[]? Categories, bool NoCategory, ItemType[]? Types, CostingMethod[]? Costings,
    string? Blocked, string? GenProd, string? InvGroup);

/// 商品。Id / 名称查找带缓存（追加时只补新增的，删除 / 改名后 Changed() 重建）。
public interface IItemTable : IRowTable<Item>
{
    Item? ById(int id);
    /// 这些 Id 的商品（一次取，没有的不给）。
    List<Item> ByIds(ICollection<int> ids);
    /// Id → 名称（ids 为 null = 全部）。只取这两列，不载入商品对象。
    Dictionary<int, string> NamesById(ICollection<int>? ids);
    /// 名称完全相同的第一件商品。
    Item? ByName(string name);
    Item? ByNameIgnoreCase(string name);
    Item? ByNo(string no);
    Item? ByNoIgnoreCase(string no);
    /// 条码相同的商品（条码不为空）。
    Item? ByBarcode(string barcode);
    /// 别的商品（Id 不同）有没有同一个条码。
    Item? OtherWithBarcode(int exceptId, string barcode);
    /// 按位置取（载入时给老账补商品号用）。
    Item At(int position);
    IEnumerable<Item> OfCategoryId(int categoryId);
    /// 库存商品（Type = Inventory），追加顺序。
    IEnumerable<Item> Inventory();
    /// 冻结、停售或停购的商品数。
    int CountBlocked();
    /// 下一个商品号：最大数字号 + 1（至少 10001）。
    string NextNo();
    /// 删除或改名之后调用：按 Id / 名称的缓存重建。
    void Changed();
    /// 编号或名称含 q（不分大小写；q 为空 = 全部）的商品，按追加顺序取前 take 个。
    IReadOnlyList<Item> Search(string q, int take);
    /// 列表页的候选商品：满足 p 里数据库能筛的条件（可能多给，不会少给）；内存实现给全部。
    IEnumerable<Item> Candidates(ItemPrefilter p);
    /// 全局搜索的候选：编号、名称、分类、单位、产品组、库存组里含搜索词（或多词搜索时每个词）的商品；允许多给（由打分再筛），不会少给。
    IEnumerable<Item> SearchCandidates(string term, string[] tokens);
}

public sealed class MemItemTable : MemRowTable<Item>, IItemTable
{
    Dictionary<int, Item>? _byId;
    Dictionary<string, Item>? _byName;
    int _idxCount = -1;
    void Index()
    {
        if (_idxCount == Rows.Count && _byId != null) return;
        // 商品只追加：只给新增的建索引（列表变短说明换了账：重来）。
        if (_byId == null || _idxCount > Rows.Count) { _byId = new(); _byName = new(); _idxCount = 0; }
        for (var k = _idxCount; k < Rows.Count; k++) { _byId[Rows[k].Id] = Rows[k]; _byName!.TryAdd(Rows[k].Name, Rows[k]); }
        _idxCount = Rows.Count;
    }
    public Item? ById(int id) { Index(); return _byId!.GetValueOrDefault(id); }
    public List<Item> ByIds(ICollection<int> ids) => Rows.Where(i => ids.Contains(i.Id)).ToList();
    public Dictionary<int, string> NamesById(ICollection<int>? ids) => Rows.Where(i => ids == null || ids.Contains(i.Id)).ToDictionary(i => (int)i.Id, i => i.Name);
    public Item? ByName(string name) { Index(); return _byName!.GetValueOrDefault(name); }
    public Item? ByNameIgnoreCase(string name) => Rows.FirstOrDefault(i => i.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
    public Item? ByNo(string no) => Rows.FirstOrDefault(i => i.No == no);
    public Item? ByNoIgnoreCase(string no) => Rows.FirstOrDefault(i => i.No.Equals(no, StringComparison.OrdinalIgnoreCase));
    public Item? ByBarcode(string barcode) => Rows.FirstOrDefault(i => i.Barcode != "" && i.Barcode == barcode);
    public Item? OtherWithBarcode(int exceptId, string barcode) => Rows.FirstOrDefault(x => x.Id != exceptId && x.Barcode == barcode);
    public int CountBlocked() => Rows.Count(i => i.Blocked || i.SalesBlocked || i.PurchaseBlocked);
    public Item At(int position) => Rows[position];
    public IEnumerable<Item> OfCategoryId(int categoryId) => Rows.Where(i => i.CategoryId == categoryId);
    public IEnumerable<Item> Inventory() => Rows.Where(i => i.Type == ItemType.Inventory);
    public string NextNo() =>
        (Math.Max(10000, Rows.Select(i => long.TryParse(i.No, out var n) ? n : 0).DefaultIfEmpty(0).Max()) + 1).ToString();
    public void Changed() { _byId = null; _byName = null; _idxCount = -1; }
    public IEnumerable<Item> SearchCandidates(string term, string[] tokens) => Rows;
    public IEnumerable<Item> Candidates(ItemPrefilter p) => Rows;
    public IReadOnlyList<Item> Search(string q, int take) =>
        Rows.Where(i => q == "" || i.No.Contains(q, StringComparison.OrdinalIgnoreCase) || i.Name.Contains(q, StringComparison.OrdinalIgnoreCase)).Take(take).ToList();
}

/// 往来方（客户 / 供应商共用一张表）。
public interface IContactTable : IRowTable<Contact>
{
    Contact? ById(int id);
    /// 这些 Id 的往来方（一次取，没有的不给）。
    List<Contact> ByIds(ICollection<int> ids);
    /// Id → 名称（ids 为 null = 全部）。只取这两列，不载入往来方对象。
    Dictionary<int, string> NamesById(ICollection<int>? ids);
    Contact? ByName(string name);
    /// 名称完全相同的全部往来方（名称可以重复）。
    List<Contact> AllByName(string name);
    Contact? ByNameIgnoreCase(string name);
    Contact? ByCode(string code);
    Contact? ByCodeIgnoreCase(string code);
    /// 名称或编码等于 key 的第一个往来方。
    Contact? ByNameOrCode(string key);
    /// 名称完全相同的第一个，否则名称包含 key 的第一个（GlOps.Named 的语义）。
    Contact? FindNamed(string key);
    /// 名称或编码（忽略大小写）等于 key 的第一个。
    Contact? ByNameOrCodeIgnoreCase(string key);
    bool AnyName(string name);
    bool AnyCodeIgnoreCase(string code);
    IEnumerable<Contact> Customers();
    IEnumerable<Contact> Vendors();
    /// 客户或供应商（至少是一边）。
    IEnumerable<Contact> Parties();
    /// 编码或名称含 q（不分大小写；q 为空 = 全部）的客户（customer = true）或供应商，按追加顺序取前 take 个。
    IReadOnlyList<Contact> Search(bool customer, string q, int take);
    /// 同 Search 的筛选，按追加顺序跳过 skip 个取 take 个，并给出符合条件的总数（列表页分页）。
    (List<Contact> Rows, int Total) Page(bool customer, string q, int skip, int take);
    /// 同样的筛选，只要 Id（追加顺序）。
    List<int> PartyIds(bool customer, string q);
    /// 全局搜索的候选：编码、名称、检索名、名称 2、税号、城市、国家、邮箱、电话里含搜索词（或多词搜索时每个词）的往来方；允许多给，不会少给。
    IEnumerable<Contact> SearchCandidates(string term, string[] tokens);
}

public sealed class MemContactTable : MemRowTable<Contact>, IContactTable
{
    public Contact? ById(int id) => Rows.FirstOrDefault(c => c.Id == id);
    public List<Contact> ByIds(ICollection<int> ids) => Rows.Where(c => ids.Contains(c.Id)).ToList();
    public Dictionary<int, string> NamesById(ICollection<int>? ids) => Rows.Where(c => ids == null || ids.Contains(c.Id)).ToDictionary(c => (int)c.Id, c => c.Name);
    public Contact? ByName(string name) => Rows.FirstOrDefault(c => c.Name == name);
    public List<Contact> AllByName(string name) => Rows.Where(c => c.Name == name).ToList();
    public Contact? ByNameIgnoreCase(string name) => Rows.FirstOrDefault(c => c.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
    public Contact? ByCode(string code) => Rows.FirstOrDefault(c => c.Code == code);
    public Contact? ByCodeIgnoreCase(string code) => Rows.FirstOrDefault(c => c.Code.Equals(code, StringComparison.OrdinalIgnoreCase));
    public Contact? ByNameOrCode(string key) => Rows.FirstOrDefault(c => c.Name == key || c.Code == key);
    public Contact? FindNamed(string key) => Rows.FirstOrDefault(c => c.Name == key) ?? Rows.FirstOrDefault(c => c.Name.Contains(key));
    public Contact? ByNameOrCodeIgnoreCase(string key) => Rows.FirstOrDefault(x => x.Name.Equals(key, StringComparison.OrdinalIgnoreCase) || x.Code.Equals(key, StringComparison.OrdinalIgnoreCase));
    public bool AnyName(string name) => Rows.Any(c => c.Name == name);
    public bool AnyCodeIgnoreCase(string code) => Rows.Any(x => x.Code.Equals(code, StringComparison.OrdinalIgnoreCase));
    public IEnumerable<Contact> Customers() => Rows.Where(x => x.IsCustomer);
    public IEnumerable<Contact> SearchCandidates(string term, string[] tokens) => Rows;
    public IReadOnlyList<Contact> Search(bool customer, string q, int take) =>
        Rows.Where(x => (customer ? x.IsCustomer : x.IsVendor) && (q == "" || x.Code.Contains(q, StringComparison.OrdinalIgnoreCase) || x.Name.Contains(q, StringComparison.OrdinalIgnoreCase))).Take(take).ToList();
    public List<int> PartyIds(bool customer, string q) =>
        Rows.Where(x => (customer ? x.IsCustomer : x.IsVendor) && (q == "" || x.Code.Contains(q, StringComparison.OrdinalIgnoreCase) || x.Name.Contains(q, StringComparison.OrdinalIgnoreCase))).Select(x => (int)x.Id).ToList();
    public (List<Contact> Rows, int Total) Page(bool customer, string q, int skip, int take)
    {
        var all = Rows.Where(x => (customer ? x.IsCustomer : x.IsVendor) && (q == "" || x.Code.Contains(q, StringComparison.OrdinalIgnoreCase) || x.Name.Contains(q, StringComparison.OrdinalIgnoreCase))).ToList();
        return (all.Skip(skip).Take(take).ToList(), all.Count);
    }
    public IEnumerable<Contact> Vendors() => Rows.Where(x => x.IsVendor);
    public IEnumerable<Contact> Parties() => Rows.Where(x => x.IsCustomer || x.IsVendor);
}

/// 汇率（按币种 + 生效日）。
public interface IExchRateTable : IRowTable<ExchRate>
{
    /// 某币种、某生效日的汇率行。
    ExchRate? OfDate(string currency, DateTime startingDate);
    /// 某币种生效日不晚于 date 的最新一行。
    ExchRate? LatestOnOrBefore(string currency, DateTime date);
    bool AnyOnOrBefore(string currency, DateTime date);
    IReadOnlyList<ExchRate> OfCurrency(string currency);
    void Sort(Comparison<ExchRate> comparison);
}

public sealed class MemExchRateTable : MemRowTable<ExchRate>, IExchRateTable
{
    public ExchRate? OfDate(string currency, DateTime d) => Rows.FirstOrDefault(r => r.Currency == currency && r.StartingDate == d);
    public ExchRate? LatestOnOrBefore(string currency, DateTime date) => Rows.Where(r => r.Currency == currency && r.StartingDate <= date).MaxBy(r => r.StartingDate);
    public bool AnyOnOrBefore(string currency, DateTime date) => Rows.Any(x => x.Currency == currency && x.StartingDate <= date);
    public IReadOnlyList<ExchRate> OfCurrency(string currency) => Rows.Where(x => x.Currency == currency).ToList();
    public void Sort(Comparison<ExchRate> comparison) => Rows.Sort(comparison);
}

public interface IBomTable : IRowTable<Bom>
{
    Bom? ById(int id);
    Bom? OfParent(int parentItemId);
}
public sealed class MemBomTable : MemRowTable<Bom>, IBomTable
{
    public Bom? ById(int id) => Rows.FirstOrDefault(b => b.Id == id);
    public Bom? OfParent(int parentItemId) => Rows.FirstOrDefault(b => b.ParentItemId == parentItemId);
}

public interface IPlanningTable : IRowTable<ItemPlanning>
{
    ItemPlanning? OfItem(int itemId);
}
public sealed class MemPlanningTable : MemRowTable<ItemPlanning>, IPlanningTable
{
    public ItemPlanning? OfItem(int itemId) => Rows.FirstOrDefault(p => p.ItemId == itemId);
}

public interface IPriceLineTable : IRowTable<PriceLine>
{
    PriceLine? ById(int id);
    IEnumerable<PriceLine> OfItem(int itemId);
    /// 同一键（方向、商品、往来方、币种、起订量、单价、起止日）的最后一行。
    PriceLine? LastMatching(OrderSide side, int itemId, int contactId, string currency, decimal minQty, decimal unitPrice, DateTime? start, DateTime? end);
    /// 适用的价格行里最低的单价（同方向、同商品、往来方自己的或所有往来方的、同币种、起订量到了、日期在有效期内）；没有返回 null。
    decimal? BestPrice(OrderSide side, int itemId, int contactId, string currency, decimal qty, DateTime date);
}
public sealed class MemPriceLineTable : MemRowTable<PriceLine>, IPriceLineTable
{
    public PriceLine? ById(int id) => Rows.FirstOrDefault(p => p.Id == id);
    public IEnumerable<PriceLine> OfItem(int itemId) => Rows.Where(p => p.ItemId == itemId);
    public decimal? BestPrice(OrderSide side, int itemId, int contactId, string currency, decimal qty, DateTime date) =>
        Rows.Where(p => p.Side == side && p.ItemId == itemId && (p.ContactId == 0 || p.ContactId == contactId)
                && p.Currency == currency && qty >= p.MinQty
                && (p.StartDate == null || date >= p.StartDate) && (p.EndDate == null || date <= p.EndDate))
            .Select(p => (decimal?)p.UnitPrice).Min();
    public PriceLine? LastMatching(OrderSide side, int itemId, int contactId, string currency, decimal minQty, decimal unitPrice, DateTime? start, DateTime? end) =>
        Rows.LastOrDefault(p => p.Side == side && p.ItemId == itemId && p.ContactId == contactId && p.Currency == currency
            && p.MinQty == minQty && p.UnitPrice == unitPrice && p.StartDate == start && p.EndDate == end);
}

/// 递延计划（每张已过账单据的每个递延行一份）：随过账增长，所以是表对象。
public interface IDeferralScheduleTable : IRowTable<DeferralSchedule>
{
    /// 某张单据（系统号 + 单号）还没冲销的递延计划。
    IReadOnlyList<DeferralSchedule> ActiveOfDoc(int docId, string docNo);
    /// 过账日期不晚于 day 的计划，新的在前（过账日期、编号倒序）。
    IReadOnlyList<DeferralSchedule> PostedUpTo(DateTime day);
    /// 计划用过的递延科目（去重）。
    IReadOnlyList<int> DeferralAccountIds();
    /// 某递延科目、过账日期不晚于 day、还没冲销的计划。
    IReadOnlyList<DeferralSchedule> ActiveOfAccount(int deferralAccountId, DateTime day);
}
public sealed class MemDeferralScheduleTable : MemRowTable<DeferralSchedule>, IDeferralScheduleTable
{
    public IReadOnlyList<DeferralSchedule> ActiveOfDoc(int docId, string docNo) => Rows.Where(s => s.DocId == docId && s.DocNo == docNo && !s.Reversed).ToList();
    public IReadOnlyList<DeferralSchedule> PostedUpTo(DateTime day) => Rows.Where(s => s.PostingDate <= day).OrderByDescending(s => s.PostingDate).ThenByDescending(s => s.Id).ToList();
    public IReadOnlyList<int> DeferralAccountIds() => Rows.Select(s => s.DeferralAccountId).Distinct().ToList();
    public IReadOnlyList<DeferralSchedule> ActiveOfAccount(int deferralAccountId, DateTime day) =>
        Rows.Where(s => s.DeferralAccountId == deferralAccountId && !s.Reversed && s.PostingDate <= day).ToList();
}
