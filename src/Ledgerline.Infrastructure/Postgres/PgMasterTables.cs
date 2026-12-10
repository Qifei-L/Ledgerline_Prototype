using Ledgerline.Domain.GeneralLedger;
using Ledgerline.Domain.Tables;
using Npgsql;

namespace Ledgerline.Infrastructure.Postgres;

// The database implementation (direct mode) of the big master data tables: items, parties (+ child tables), exchange rates, assembly BOMs, planning parameters, price lines, default dimensions.
// One indexed SQL statement each by number / by name / by code (see the item_*, contact_*, exch_rate_* indexes in 0001_book.sql); the same row has only one object in one operation (identity table).

/// Item (item, primary key id).
public sealed class PgItemTable(PgOpContext ctx) : PgRowTable<Item>(ctx, "item"), IItemTable
{
    public Item? ById(int id) => Loaded(id) ?? QueryOne("where id = @i", "pos", ("i", id));
    public List<Item> ByIds(ICollection<int> ids) => ids.Count == 0 ? [] : Query("where id = any(@i)", "pos", ("i", ids.ToArray()));
    public Dictionary<int, string> NamesById(ICollection<int>? ids) =>
        ids == null ? IdNames($"select id, name from {Table}") : ids.Count == 0 ? new() : IdNames($"select id, name from {Table} where id = any(@i)", ("i", ids.ToArray()));
    public Item? ByName(string name) => QueryOne("where name = @n", "pos", ("n", name));
    public Item? ByNameIgnoreCase(string name) => QueryOne("where lower(name) = lower(@n)", "pos", ("n", name));
    public Item? ByNo(string no) => QueryOne("where no = @n", "pos", ("n", no));
    public Item? ByNoIgnoreCase(string no) => QueryOne("where lower(no) = lower(@n)", "pos", ("n", no));
    public Item? ByBarcode(string barcode) => QueryOne("where barcode <> '' and barcode = @b", "pos", ("b", barcode));
    public Item? OtherWithBarcode(int exceptId, string barcode) => QueryOne("where id <> @i and barcode = @b", "pos", ("i", exceptId), ("b", barcode));
    public int CountBlocked() => ScalarInt($"select count(*) from {Table} where coalesce(blocked, false) or coalesce(sales_blocked, false) or coalesce(purchase_blocked, false)");
    public Item At(int position) => QueryPage("", "pos", position, 1).FirstOrDefault() ?? throw new ArgumentOutOfRangeException(nameof(position));
    public IEnumerable<Item> OfCategoryId(int categoryId) => Query("where category_id = @c", null, ("c", categoryId));
    public IEnumerable<Item> SearchCandidates(string term, string[] tokens)
    {
        if (!SearchPrefilter.CanUse(term)) return ScanAll();
        var (w, args) = PgSearch.Where("lower(concat_ws(chr(1), no, name, category, unit, gen_prod, inv_group))", term, tokens);
        return Query("where " + w, null, args);
    }
    public IEnumerable<Item> Candidates(ItemPrefilter p)
    {
        var c = new Conds();
        if (!string.IsNullOrEmpty(p.Search))
            c.Add("(strpos(lower(no), lower(@@)) > 0 or strpos(lower(name), lower(@@)) > 0 or (barcode <> '' and barcode = @@))", p.Search);
        if (p.NoCategory) c.Raw("category is null");
        else if (p.Categories != null) c.Add("category = any(@@)", p.Categories);
        if (p.Types != null) c.Add("type = any(@@)", p.Types.Select(t => (string)Db("type", t)!).ToArray());
        if (p.Costings != null) c.Add("costing = any(@@)", p.Costings.Select(t => (string)Db("costing", t)!).ToArray());
        switch (p.Blocked)
        {
            case "any": c.Raw("(coalesce(blocked, false) or coalesce(sales_blocked, false) or coalesce(purchase_blocked, false))"); break;
            case "none": c.Raw("not (coalesce(blocked, false) or coalesce(sales_blocked, false) or coalesce(purchase_blocked, false))"); break;
            case "blocked": c.Raw("coalesce(blocked, false)"); break;
            case "sales": c.Raw("coalesce(sales_blocked, false)"); break;
            case "purchase": c.Raw("coalesce(purchase_blocked, false)"); break;
        }
        if (p.GenProd != null) c.Add("gen_prod = @@", p.GenProd);
        if (p.InvGroup != null) c.Add("inv_group = @@", p.InvGroup);
        return Query(c.Where, null, c.Args);
    }
    public IReadOnlyList<Item> Search(string q, int take) =>
        QueryPage("where @q = '' or strpos(lower(no), lower(@q)) > 0 or strpos(lower(name), lower(@q)) > 0", "pos", 0, take, ("q", q));
    public IEnumerable<Item> Inventory() => Query("where type = @t", null, ("t", Db("type", ItemType.Inventory)));
    public string NextNo() =>
        (Math.Max(10000, Scalar($"select coalesce(max(case when no ~ '^[0-9]{{1,17}}$' then no::bigint else 0 end), 0) from {Table}") is { } v ? Convert.ToInt64(v) : 0) + 1).ToString();
    public void Changed() { }
}

/// Party (contact, primary key id) + child tables: contacts, dimension rules, customer side / vendor side (with addresses, bank accounts).
public sealed class PgContactTable(PgOpContext ctx) : PgRowTable<Contact>(ctx, "contact"), IContactTable
{
    public Contact? ById(int id) => Loaded(id) ?? QueryOne("where id = @i", "pos", ("i", id));
    public List<Contact> ByIds(ICollection<int> ids) => ids.Count == 0 ? [] : Query("where id = any(@i)", "pos", ("i", ids.ToArray()));
    public Dictionary<int, string> NamesById(ICollection<int>? ids) =>
        ids == null ? IdNames($"select id, name from {Table}") : ids.Count == 0 ? new() : IdNames($"select id, name from {Table} where id = any(@i)", ("i", ids.ToArray()));
    public Contact? ByName(string name) => QueryOne("where name = @n", "pos", ("n", name));
    public List<Contact> AllByName(string name) => Query("where name = @n", "pos", ("n", name));
    public Contact? ByNameIgnoreCase(string name) => QueryOne("where lower(name) = lower(@n)", "pos", ("n", name));
    public Contact? ByCode(string code) => QueryOne("where code = @c", "pos", ("c", code));
    public Contact? ByCodeIgnoreCase(string code) => QueryOne("where lower(code) = lower(@c)", "pos", ("c", code));
    public Contact? ByNameOrCode(string key) => QueryOne("where name = @k or code = @k", "pos", ("k", key));
    public Contact? FindNamed(string key) => QueryOne("where name = @k", "pos", ("k", key)) ?? QueryOne("where strpos(name, @k) > 0", "pos", ("k", key));
    public Contact? ByNameOrCodeIgnoreCase(string key) => QueryOne("where lower(name) = lower(@k) or lower(code) = lower(@k)", "pos", ("k", key));
    public bool AnyName(string name) => Exists("where name = @n", ("n", name));
    public bool AnyCodeIgnoreCase(string code) => Exists("where lower(code) = lower(@c)", ("c", code));
    public IEnumerable<Contact> Customers() => Query("where is_customer");
    public IEnumerable<Contact> SearchCandidates(string term, string[] tokens)
    {
        if (!SearchPrefilter.CanUse(term)) return ScanAll();
        var (w, args) = PgSearch.Where("lower(concat_ws(chr(1), code, name, search_name, name2, vat_reg_no, city, country, email, phone))", term, tokens);
        return Query("where " + w, null, args);
    }
    public IReadOnlyList<Contact> Search(bool customer, string q, int take) =>
        QueryPage($"where {(customer ? "is_customer" : "is_vendor")} and (@q = '' or strpos(lower(code), lower(@q)) > 0 or strpos(lower(name), lower(@q)) > 0)", "pos", 0, take, ("q", q));
    public List<int> PartyIds(bool customer, string q) =>
        Ints($"select id from {Table} where {(customer ? "is_customer" : "is_vendor")} and (@q = '' or strpos(lower(code), lower(@q)) > 0 or strpos(lower(name), lower(@q)) > 0) order by pos", ("q", q));
    public (List<Contact> Rows, int Total) Page(bool customer, string q, int skip, int take)
    {
        var where = $"where {(customer ? "is_customer" : "is_vendor")} and (@q = '' or strpos(lower(code), lower(@q)) > 0 or strpos(lower(name), lower(@q)) > 0)";
        return (QueryPage(where, "pos", skip, take, ("q", q)), ScalarInt($"select count(*) from {Table} {where}", ("q", q)));
    }
    public IEnumerable<Contact> Vendors() => Query("where is_vendor");
    public IEnumerable<Contact> Parties() => Query("where is_customer or is_vendor");
}

/// Exchange rate (exch_rate, primary key pos).
public sealed class PgExchRateTable(PgOpContext ctx) : PgRowTable<ExchRate>(ctx, "exch_rate"), IExchRateTable
{
    public ExchRate? OfDate(string currency, DateTime d) => QueryOne("where currency = @c and starting_date = @d", "pos", ("c", currency), ("d", d));
    public ExchRate? LatestOnOrBefore(string currency, DateTime date) =>
        QueryOne("where currency = @c and starting_date <= @d", "starting_date desc, pos", ("c", currency), ("d", date));
    public bool AnyOnOrBefore(string currency, DateTime date) => Exists("where currency = @c and starting_date <= @d", ("c", currency), ("d", date));
    public IReadOnlyList<ExchRate> OfCurrency(string currency) => Query("where currency = @c", null, ("c", currency));
    /// Same as the in-memory implementation: sort the whole table by this comparison (List.Sort, the same input order gives the same result), then rewrite it all (pos is the primary key).
    public void Sort(Comparison<ExchRate> comparison)
    {
        var all = Query("");
        all.Sort(comparison);
        ReplaceAll(all);
    }
}

public sealed class PgBomTable(PgOpContext ctx) : PgRowTable<Bom>(ctx, "bom"), IBomTable
{
    public Bom? ById(int id) => Loaded(id) ?? QueryOne("where id = @i", "pos", ("i", id));
    public Bom? OfParent(int parentItemId) => QueryOne("where parent_item_id = @p", "pos", ("p", parentItemId));
}

public sealed class PgPlanningTable(PgOpContext ctx) : PgRowTable<ItemPlanning>(ctx, "item_planning"), IPlanningTable
{
    public ItemPlanning? OfItem(int itemId) => Loaded(itemId) ?? QueryOne("where item_id = @i", "pos", ("i", itemId));
}

public sealed class PgPriceLineTable(PgOpContext ctx) : PgRowTable<PriceLine>(ctx, "price_line"), IPriceLineTable
{
    public PriceLine? ById(int id) => Loaded(id) ?? QueryOne("where id = @i", "pos", ("i", id));
    public IEnumerable<PriceLine> OfItem(int itemId) => Query("where item_id = @i", null, ("i", itemId));
    public PriceLine? LastMatching(OrderSide side, int itemId, int contactId, string currency, decimal minQty, decimal unitPrice, DateTime? start, DateTime? end) =>
        QueryOne("where side = @s and item_id = @i and contact_id = @c and currency = @cur and min_qty = @q and unit_price = @p"
                 + " and start_date is not distinct from @st::date and end_date is not distinct from @en::date",
            "pos desc", ("s", Db("side", side)), ("i", itemId), ("c", contactId), ("cur", currency), ("q", minQty), ("p", unitPrice),
            ("st", (object?)start ?? DBNull.Value), ("en", (object?)end ?? DBNull.Value));
    public decimal? BestPrice(OrderSide side, int itemId, int contactId, string currency, decimal qty, DateTime date) =>
        Scalar($"select min(unit_price) from {Table} where side = @s and item_id = @i and (contact_id = 0 or contact_id = @c) and currency = @cur and @q >= min_qty"
               + " and (start_date is null or @d >= start_date) and (end_date is null or @d <= end_date)",
            ("s", Db("side", side)), ("i", itemId), ("c", contactId), ("cur", currency), ("q", qty), ("d", date)) is { } v ? Convert.ToDecimal(v) : null;
}

/// Default dimensions of items / parties (item_dim / contact_dim, primary key = item / party id): there is no one-row-one-object, and every change is written on the spot (in the same transaction); the values read are remembered in the object.
public sealed class PgDimTable : IDimTable, IPgTable
{
    readonly PgOpContext _ctx;
    readonly PgTableInfo _info;
    readonly string _keyCol;
    readonly Dictionary<int, (string? Dept, string? Project)?> _cache = new();
    int? _count;

    public PgDimTable(PgOpContext ctx, string table, string keyCol)
    {
        _ctx = ctx;
        _info = ctx.Catalog[table];
        _keyCol = keyCol;
        ctx.Add(this);
    }

    string Table => PgRows.Q(_ctx.Schema, _info.Name);
    public string TableName => _info.Name;
    public void Flush() { }
    public void FlushFull() { }
    public void MarkDirty(object row) { }

    NpgsqlCommand Cmd(string sql, params (string, object?)[] args)
    {
        var cmd = new NpgsqlCommand(sql, _ctx.Conn, _ctx.Tx);
        foreach (var (n, v) in args) cmd.Parameters.AddWithValue(n, v ?? DBNull.Value);
        return cmd;
    }

    public int Count
    {
        get
        {
            if (_count is { } c) return c;
            using var cmd = Cmd($"select count(*) from {Table}");
            return (_count = Convert.ToInt32(cmd.ExecuteScalar())).Value;
        }
    }

    public (string? Dept, string? Project) Get(int id)
    {
        if (_cache.TryGetValue(id, out var hit)) return hit ?? default;
        using var cmd = Cmd($"select dept, project from {Table} where \"{_keyCol}\" = @i", ("i", id));
        using var r = cmd.ExecuteReader();
        (string?, string?)? v = r.Read() ? (r.IsDBNull(0) ? null : r.GetString(0), r.IsDBNull(1) ? null : r.GetString(1)) : null;
        _cache[id] = v;
        return v ?? default;
    }

    public void Set(int id, (string? Dept, string? Project) dim)
    {
        using (var cmd = Cmd($"insert into {Table} (\"{_keyCol}\", pos, dept, project) values (@i, coalesce((select max(pos) + 1 from {Table}), 0), @d, @p)"
                             + $" on conflict (\"{_keyCol}\") do update set dept = excluded.dept, project = excluded.project",
                   ("i", id), ("d", dim.Dept), ("p", dim.Project)))
            cmd.ExecuteNonQuery();
        _cache[id] = dim;
        _count = null;
    }

    public bool Remove(int id)
    {
        using var cmd = Cmd($"delete from {Table} where \"{_keyCol}\" = @i", ("i", id));
        var n = cmd.ExecuteNonQuery();
        _cache[id] = null;
        _count = null;
        return n > 0;
    }

    public IEnumerable<KeyValuePair<int, (string? Dept, string? Project)>> ScanAll()
    {
        PgScanLog.ScanAll(_info.Name);
        var res = new List<KeyValuePair<int, (string? Dept, string? Project)>>();
        using var cmd = Cmd($"select \"{_keyCol}\", dept, project from {Table} order by pos");
        using var r = cmd.ExecuteReader();
        while (PgStats.Read(r))
        {
            var v = (r.IsDBNull(1) ? null : r.GetString(1), r.IsDBNull(2) ? null : r.GetString(2));
            res.Add(KeyValuePair.Create(r.GetInt32(0), v));
        }
        foreach (var kv in res) _cache[kv.Key] = kv.Value;
        return res;
    }

    public void ReplaceAll(IEnumerable<KeyValuePair<int, (string? Dept, string? Project)>> rows)
    {
        var list = rows.ToList();
        using (var cmd = Cmd($"delete from {Table}")) cmd.ExecuteNonQuery();
        _cache.Clear();
        _count = 0;
        var inserts = new List<object?[]>();
        var pos = 0;
        foreach (var kv in list)
        {
            var row = _info.NewRow();
            row[_info.Index(_keyCol)] = kv.Key;
            row[_info.Index("pos")] = pos++;
            row[_info.Index("dept")] = kv.Value.Dept;
            row[_info.Index("project")] = kv.Value.Project;
            inserts.Add(row);
            _cache[kv.Key] = kv.Value;
        }
        PgRows.Insert(_ctx.Conn, _ctx.Schema, _info, inserts);
        _count = list.Count;
    }
}

/// Deferral schedule (deferral_schedule, primary key id) + child table: one row per period.
public sealed class PgDeferralScheduleTable(PgOpContext ctx) : PgRowTable<DeferralSchedule>(ctx, "deferral_schedule"), IDeferralScheduleTable
{
    public IReadOnlyList<DeferralSchedule> ActiveOfDoc(int docId, string docNo) =>
        Query("where doc_id = @d and doc_no = @n and not coalesce(reversed, false)", "pos", ("d", docId), ("n", docNo));
    public IReadOnlyList<DeferralSchedule> PostedUpTo(DateTime day) =>
        Query("where posting_date <= @d", "posting_date desc, id desc", ("d", day));
    public IReadOnlyList<int> DeferralAccountIds() => Ints($"select deferral_account_id from {Table} group by 1 order by min(pos)");
    public IReadOnlyList<DeferralSchedule> ActiveOfAccount(int deferralAccountId, DateTime day) =>
        Query("where deferral_account_id = @a and not coalesce(reversed, false) and posting_date <= @d", "pos", ("a", deferralAccountId), ("d", day));
}
