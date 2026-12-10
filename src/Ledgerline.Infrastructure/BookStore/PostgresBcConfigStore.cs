using Ledgerline.Domain.Abstractions.BookStore;
using Ledgerline.Domain.BcConfig;
using Ledgerline.Domain.GeneralLedger;
using Ledgerline.Infrastructure.Postgres;

namespace Ledgerline.Infrastructure.BookStore;

/// BC setup (postgres mode): user posting window, dimensions and dimension values, default dimensions, dimension combinations and blocked value pairs, item units of measure, item variants, each one a typed table (book database Sql/0001_book.sql).
/// A row of bc_config_state for this book = already initialized (the four next_* in it are the next id of each table).
/// The ids of these tables count from 1 in each book itself, and are not shifted when a book is copied (see PostgresBookLifecycle.LocalIdTables).
public sealed class PostgresBcConfigStore : IBcConfigStore
{
    readonly PgDatabase _db;
    readonly PgBooks _books;
    readonly object _gate = new();

    // The mapping between objects and rows has to read the table structure, so it is built the first time it is used (the book schema has certainly been created by then).
    Maps? _maps;

    sealed class Maps(PgCatalog c)
    {
        public readonly PgMap<UserPostingSetup> User = new(c["bc_user_setup"]);
        public readonly PgMap<DimensionDef> Dim = new(c["bc_dimension"], skip: ["Values"]);
        public readonly PgMap<DimensionValueDef> DimValue = new(c["bc_dimension_value"]);
        public readonly PgMap<DefaultDimensionRule> Default = new(c["bc_default_dimension"]);
        public readonly PgMap<DimensionCombinationRule> Combo = new(c["bc_dimension_combination"], skip: ["BlockedPairs"]);
        public readonly PgMap<DimValuePair> Pair = new(c["bc_dimension_combination_pair"]);
        public readonly PgMap<ItemUom> Uom = new(c["bc_item_uom"]);
        public readonly PgMap<ItemVariant> Variant = new(c["bc_item_variant"]);
    }

    public event Action<int>? BookDataReplaced;

    public PostgresBcConfigStore(PgDatabase db)
    {
        _db = db;
        _books = new PgBooks(db);
        // A book's module data was replaced as a whole (copy, reset, restore, delete): tell the services that use this setup to drop their caches.
        db.BookDataReplaced += id => BookDataReplaced?.Invoke(id);
    }

    Maps M
    {
        get
        {
            lock (_gate) return _maps ??= new Maps(_db.BookCatalog);
        }
    }

    PgTableInfo T(string table) => _db.BookCatalog[table];

    static object?[] WithBook(PgTableInfo t, object?[] row, int bookId)
    {
        row[t.Index("book_id")] = bookId;
        return row;
    }

    // ---------- Read ----------

    public BcConfigData? Load(int bookId)
    {
        using var s = _books.TryRead(bookId);
        if (s == null) return null;
        var m = M;

        var state = PgRows.ReadAll(s.Conn, s.Schema, T("bc_config_state"), null)
            .FirstOrDefault(r => Convert.ToInt32(r[0]) == bookId);
        if (state == null) return null;

        var data = new BcConfigData
        {
            NextDefaultDimId = Convert.ToInt32(state[1]),
            NextCombinationId = Convert.ToInt32(state[2]),
            NextUomId = Convert.ToInt32(state[3]),
            NextVariantId = Convert.ToInt32(state[4])
        };

        data.UserSetups = PgRows.ReadAll(s.Conn, s.Schema, T("bc_user_setup"), "\"user_id\"").Select(m.User.FromRow).ToList();

        var dimT = T("bc_dimension");
        var valT = T("bc_dimension_value");
        var values = PgRows.ReadAll(s.Conn, s.Schema, valT, "\"dimension_code\", \"pos\"")
            .GroupBy(r => (string)r[valT.Index("dimension_code")]!, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Select(m.DimValue.FromRow).ToList(), StringComparer.Ordinal);
        foreach (var row in PgRows.ReadAll(s.Conn, s.Schema, dimT, "\"pos\""))
        {
            var dim = m.Dim.FromRow(row);
            if (values.TryGetValue(dim.Code, out var vs)) dim.Values = vs;
            data.Dimensions.Add(dim);
        }

        data.DefaultDimensions = PgRows.ReadAll(s.Conn, s.Schema, T("bc_default_dimension"), "\"id\"").Select(m.Default.FromRow).ToList();

        var pairT = T("bc_dimension_combination_pair");
        var pairs = PgRows.ReadAll(s.Conn, s.Schema, pairT, "\"combination_id\", \"pos\"")
            .GroupBy(r => Convert.ToInt32(r[pairT.Index("combination_id")]))
            .ToDictionary(g => g.Key, g => g.Select(m.Pair.FromRow).ToList());
        foreach (var row in PgRows.ReadAll(s.Conn, s.Schema, T("bc_dimension_combination"), "\"id\""))
        {
            var rule = m.Combo.FromRow(row);
            if (pairs.TryGetValue(rule.Id, out var ps)) rule.BlockedPairs = ps;
            data.DimensionCombinations.Add(rule);
        }

        data.ItemUoms = PgRows.ReadAll(s.Conn, s.Schema, T("bc_item_uom"), "\"id\"").Select(m.Uom.FromRow).ToList();
        data.ItemVariants = PgRows.ReadAll(s.Conn, s.Schema, T("bc_item_variant"), "\"id\"").Select(m.Variant.FromRow).ToList();
        return data;
    }

    // ---------- Write ----------

    public void Initialize(int bookId, BcConfigData data)
    {
        using var s = _books.TryWrite(bookId);
        if (s == null) return;
        var m = M;

        // If already initialized do nothing (when two threads seed at the same time only the first one writes).
        using (var cmd = s.Cmd($"insert into {PgRows.Q(s.Schema, "bc_config_state")} (book_id, next_default_dim_id, next_combination_id, next_uom_id, next_variant_id) " +
                               "values ($1, $2, $3, $4, $5) on conflict (book_id) do nothing",
                   bookId, data.NextDefaultDimId, data.NextCombinationId, data.NextUomId, data.NextVariantId))
            if (cmd.ExecuteNonQuery() == 0) return;

        InsertUserSetups(s, bookId, m, data.UserSetups);
        InsertDimensions(s, bookId, m, data.Dimensions);
        InsertDefaults(s, bookId, m, data.DefaultDimensions);
        foreach (var rule in data.DimensionCombinations) InsertCombination(s, bookId, m, rule);
        InsertUoms(s, bookId, m, data.ItemUoms);
        InsertVariants(s, bookId, m, data.ItemVariants);
        s.Commit();
    }

    void InsertUserSetups(PgBookSession s, int bookId, Maps m, IEnumerable<UserPostingSetup> list)
    {
        var t = T("bc_user_setup");
        PgRows.Insert(s.Conn, s.Schema, t, list.Select(x => WithBook(t, m.User.ToRow(x), bookId)).ToList());
    }

    void InsertDimensions(PgBookSession s, int bookId, Maps m, IReadOnlyList<DimensionDef> dims)
    {
        var dt = T("bc_dimension");
        var vt = T("bc_dimension_value");
        var dimRows = new List<object?[]>();
        var valRows = new List<object?[]>();
        for (var i = 0; i < dims.Count; i++)
        {
            var d = dims[i];
            var row = WithBook(dt, m.Dim.ToRow(d), bookId);
            row[dt.Index("pos")] = i;
            dimRows.Add(row);
            for (var j = 0; j < d.Values.Count; j++)
            {
                var vr = WithBook(vt, m.DimValue.ToRow(d.Values[j]), bookId);
                vr[vt.Index("dimension_code")] = d.Code;
                vr[vt.Index("pos")] = j;
                valRows.Add(vr);
            }
        }
        PgRows.Insert(s.Conn, s.Schema, dt, dimRows);
        PgRows.Insert(s.Conn, s.Schema, vt, valRows);
    }

    void InsertDefaults(PgBookSession s, int bookId, Maps m, IEnumerable<DefaultDimensionRule> list)
    {
        var t = T("bc_default_dimension");
        PgRows.Insert(s.Conn, s.Schema, t, list.Select(x => WithBook(t, m.Default.ToRow(x), bookId)).ToList());
    }

    void InsertCombination(PgBookSession s, int bookId, Maps m, DimensionCombinationRule rule)
    {
        var ct = T("bc_dimension_combination");
        var pt = T("bc_dimension_combination_pair");
        PgRows.Insert(s.Conn, s.Schema, ct, [WithBook(ct, m.Combo.ToRow(rule), bookId)]);
        var rows = new List<object?[]>();
        for (var i = 0; i < rule.BlockedPairs.Count; i++)
        {
            var pr = m.Pair.ToRow(rule.BlockedPairs[i]);
            pr[pt.Index("combination_id")] = rule.Id;
            pr[pt.Index("pos")] = i;
            rows.Add(pr);
        }
        PgRows.Insert(s.Conn, s.Schema, pt, rows);
    }

    void InsertUoms(PgBookSession s, int bookId, Maps m, IEnumerable<ItemUom> list)
    {
        var t = T("bc_item_uom");
        PgRows.Insert(s.Conn, s.Schema, t, list.Select(x => WithBook(t, m.Uom.ToRow(x), bookId)).ToList());
    }

    void InsertVariants(PgBookSession s, int bookId, Maps m, IEnumerable<ItemVariant> list)
    {
        var t = T("bc_item_variant");
        PgRows.Insert(s.Conn, s.Schema, t, list.Select(x => WithBook(t, m.Variant.ToRow(x), bookId)).ToList());
    }

    void Exec(PgBookSession s, string sql, params object?[] ps)
    {
        using var cmd = s.Cmd(sql, ps);
        cmd.ExecuteNonQuery();
    }

    string Q(PgBookSession s, string table) => PgRows.Q(s.Schema, table);

    public void PutUserSetup(int bookId, UserPostingSetup setup)
    {
        using var s = _books.TryWrite(bookId);
        if (s == null) return;
        Exec(s, $"delete from {Q(s, "bc_user_setup")} where book_id = $1 and user_id = $2", bookId, setup.UserId.Value);
        InsertUserSetups(s, bookId, M, [setup]);
        s.Commit();
    }

    public void RemoveUserSetup(int bookId, UserId userId)
    {
        using var s = _books.TryWrite(bookId);
        if (s == null) return;
        Exec(s, $"delete from {Q(s, "bc_user_setup")} where book_id = $1 and user_id = $2", bookId, userId.Value);
        s.Commit();
    }

    public void ReplaceDimensions(int bookId, IReadOnlyList<DimensionDef> dimensions)
    {
        using var s = _books.TryWrite(bookId);
        if (s == null) return;
        // Dimension values hang under a dimension, and are deleted with it when the dimension is deleted (foreign key on delete cascade).
        Exec(s, $"delete from {Q(s, "bc_dimension")} where book_id = $1", bookId);
        InsertDimensions(s, bookId, M, dimensions);
        s.Commit();
    }

    public void PutDefaultDimension(int bookId, DefaultDimensionRule rule, int nextId)
    {
        using var s = _books.TryWrite(bookId);
        if (s == null) return;
        Exec(s, $"delete from {Q(s, "bc_default_dimension")} where id = $1", rule.Id);
        InsertDefaults(s, bookId, M, [rule]);
        Exec(s, $"update {Q(s, "bc_config_state")} set next_default_dim_id = $2 where book_id = $1", bookId, nextId);
        s.Commit();
    }

    public void RemoveDefaultDimension(int bookId, int id)
    {
        using var s = _books.TryWrite(bookId);
        if (s == null) return;
        Exec(s, $"delete from {Q(s, "bc_default_dimension")} where id = $1", id);
        s.Commit();
    }

    public void PutCombination(int bookId, DimensionCombinationRule rule, int nextId)
    {
        using var s = _books.TryWrite(bookId);
        if (s == null) return;
        // Blocked value pairs hang under a rule, and are deleted with it when the rule is deleted.
        Exec(s, $"delete from {Q(s, "bc_dimension_combination")} where id = $1", rule.Id);
        InsertCombination(s, bookId, M, rule);
        Exec(s, $"update {Q(s, "bc_config_state")} set next_combination_id = $2 where book_id = $1", bookId, nextId);
        s.Commit();
    }

    public void RemoveCombination(int bookId, int id)
    {
        using var s = _books.TryWrite(bookId);
        if (s == null) return;
        Exec(s, $"delete from {Q(s, "bc_dimension_combination")} where id = $1", id);
        s.Commit();
    }

    public void PutItemUoms(int bookId, IReadOnlyList<ItemUom> uoms, int nextId)
    {
        using var s = _books.TryWrite(bookId);
        if (s == null) return;
        foreach (var u in uoms)
            Exec(s, $"delete from {Q(s, "bc_item_uom")} where id = $1", u.Id);
        InsertUoms(s, bookId, M, uoms);
        Exec(s, $"update {Q(s, "bc_config_state")} set next_uom_id = $2 where book_id = $1", bookId, nextId);
        s.Commit();
    }

    public void RemoveItemUom(int bookId, int id)
    {
        using var s = _books.TryWrite(bookId);
        if (s == null) return;
        Exec(s, $"delete from {Q(s, "bc_item_uom")} where id = $1", id);
        s.Commit();
    }

    public void PutItemVariant(int bookId, ItemVariant variant, int nextId)
    {
        using var s = _books.TryWrite(bookId);
        if (s == null) return;
        Exec(s, $"delete from {Q(s, "bc_item_variant")} where id = $1", variant.Id);
        InsertVariants(s, bookId, M, [variant]);
        Exec(s, $"update {Q(s, "bc_config_state")} set next_variant_id = $2 where book_id = $1", bookId, nextId);
        s.Commit();
    }

    public void RemoveItemVariant(int bookId, int id)
    {
        using var s = _books.TryWrite(bookId);
        if (s == null) return;
        Exec(s, $"delete from {Q(s, "bc_item_variant")} where id = $1", id);
        s.Commit();
    }
}
