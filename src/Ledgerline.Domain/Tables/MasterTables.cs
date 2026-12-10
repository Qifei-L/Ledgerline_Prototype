using Ledgerline.Domain.GeneralLedger;

namespace Ledgerline.Domain.Tables;

/// The conditions of the item list filter that the database can filter out first (it only ever gives more, never less: the caller still goes through the original conditions in memory). null / empty = no limit.
public sealed record ItemPrefilter(string? Search, string[]? Categories, bool NoCategory, ItemType[]? Types, CostingMethod[]? Costings,
    string? Blocked, string? GenProd, string? InvGroup);

/// Items. Id / name lookups are cached (on append only the new ones are added, and the cache is rebuilt by Changed() after a delete / rename).
public interface IItemTable : IRowTable<Item>
{
    Item? ById(int id);
    /// The items of these Ids (fetched at once, missing ones are not given).
    List<Item> ByIds(ICollection<int> ids);
    /// Id -> name (ids null = all). Fetches only these two columns, without loading item objects.
    Dictionary<int, string> NamesById(ICollection<int>? ids);
    /// The first item with exactly the same name.
    Item? ByName(string name);
    Item? ByNameIgnoreCase(string name);
    Item? ByNo(string no);
    Item? ByNoIgnoreCase(string no);
    /// The item with the same barcode (the barcode is not empty).
    Item? ByBarcode(string barcode);
    /// Whether another item (different Id) has the same barcode.
    Item? OtherWithBarcode(int exceptId, string barcode);
    /// Get by position (used to fill in item numbers for old books on load).
    Item At(int position);
    IEnumerable<Item> OfCategoryId(int categoryId);
    /// Inventory items (Type = Inventory), in append order.
    IEnumerable<Item> Inventory();
    /// The number of items that are blocked, or blocked for sales or for purchases.
    int CountBlocked();
    /// The next item number: the largest numeric number + 1 (at least 10001).
    string NextNo();
    /// Call after a delete or rename: the caches by Id / name are rebuilt.
    void Changed();
    /// Items whose number or name contains q (case-insensitive; q empty = all), the first take in append order.
    IReadOnlyList<Item> Search(string q, int take);
    /// Candidate items of the list page: those meeting the conditions in p that the database can filter (more may be given, never fewer); the in-memory implementation gives all.
    IEnumerable<Item> Candidates(ItemPrefilter p);
    /// Candidates for global search: items where the search term (or each term of a multi-term search) appears in the number, name, category, unit, product group or inventory group; more may be returned (they are filtered by scoring), never fewer.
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
        // Items are append-only: build the index only for the new ones (a shorter list means the book was changed: start over).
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

/// Parties (customers / vendors share one table).
public interface IContactTable : IRowTable<Contact>
{
    Contact? ById(int id);
    /// The parties of these Ids (fetched at once, missing ones are not given).
    List<Contact> ByIds(ICollection<int> ids);
    /// Id -> name (ids null = all). Fetches only these two columns, without loading party objects.
    Dictionary<int, string> NamesById(ICollection<int>? ids);
    Contact? ByName(string name);
    /// All parties with exactly the same name (names may repeat).
    List<Contact> AllByName(string name);
    Contact? ByNameIgnoreCase(string name);
    Contact? ByCode(string code);
    Contact? ByCodeIgnoreCase(string code);
    /// The first party whose name or code equals key.
    Contact? ByNameOrCode(string key);
    /// The first with exactly the same name, otherwise the first whose name contains key (the semantics of GlOps.Named).
    Contact? FindNamed(string key);
    /// The first party whose name or code (case-insensitive) equals key.
    Contact? ByNameOrCodeIgnoreCase(string key);
    bool AnyName(string name);
    bool AnyCodeIgnoreCase(string code);
    IEnumerable<Contact> Customers();
    IEnumerable<Contact> Vendors();
    /// Customer or vendor (at least one side).
    IEnumerable<Contact> Parties();
    /// Customers (customer = true) or vendors whose code or name contains q (case-insensitive; q empty = all), the first take in append order.
    IReadOnlyList<Contact> Search(bool customer, string q, int take);
    /// The same filter as Search, in append order skipping skip and taking take, and giving the total that meets the conditions (list page paging).
    (List<Contact> Rows, int Total) Page(bool customer, string q, int skip, int take);
    /// The same filter, only the Ids (append order).
    List<int> PartyIds(bool customer, string q);
    /// Candidates for global search: parties where the search term (or each term of a multi-term search) appears in the code, name, search name, name 2, tax no., city, country, email or phone; more may be returned, never fewer.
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

/// Exchange rates (by currency + effective date).
public interface IExchRateTable : IRowTable<ExchRate>
{
    /// The rate row of a currency and an effective date.
    ExchRate? OfDate(string currency, DateTime startingDate);
    /// The latest row of a currency whose effective date is no later than date.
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
    /// The last row of the same key (direction, item, party, currency, minimum quantity, unit price, start / end dates).
    PriceLine? LastMatching(OrderSide side, int itemId, int contactId, string currency, decimal minQty, decimal unitPrice, DateTime? start, DateTime? end);
    /// The lowest unit price among applicable price rows (same direction, same item, the party's own or all parties', same currency, minimum quantity reached, date within validity); null if none.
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

/// Deferral schedules (one for each deferral line of each posted document): they grow with posting, so they are a table object.
public interface IDeferralScheduleTable : IRowTable<DeferralSchedule>
{
    /// The deferral schedules of a document (system id + number) that have not been reversed.
    IReadOnlyList<DeferralSchedule> ActiveOfDoc(int docId, string docNo);
    /// Schedules whose posting date is no later than day, newest first (posting date, number descending).
    IReadOnlyList<DeferralSchedule> PostedUpTo(DateTime day);
    /// The deferral accounts the schedules used (distinct).
    IReadOnlyList<int> DeferralAccountIds();
    /// Schedules of a deferral account whose posting date is no later than day and that have not been reversed.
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
