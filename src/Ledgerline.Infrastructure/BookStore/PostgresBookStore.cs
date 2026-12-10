using Ledgerline.Domain.Abstractions.BookStore;
using Ledgerline.Domain.GeneralLedger;
using Ledgerline.Infrastructure.ManagementStore;
using Ledgerline.Infrastructure.Postgres;
using Npgsql;

namespace Ledgerline.Infrastructure.BookStore;

/// PostgreSQL ledger store: one schema per company code (book_&lt;lowercase code&gt;), the snapshot is split into real tables (see Sql/0001_book.sql).
/// Posting code still works on the in-memory GlBook as before; this only handles "load" and "save":
///   TryLoad: read all tables of this schema -> assemble a GlSnapshot -> book.FromSnapshot.
///   Save: book.ToSnapshot -> split into the rows of each table -> compare with the rows of the last load / save -> write only the differences (additions, changes, deletions) in one transaction.
///   If a save fails the whole transaction is rolled back, the "rows of the last save" stay as they were, and the next save is compared with them again.
/// One store instance corresponds to one book (StoreOf of MultiBookManager); changing company (CurrentCompany) inside the same instance means changing schema.
public sealed class PostgresBookStore : IBookStore
{
    readonly PgDatabase _db;
    readonly PgAppSettings? _settings;
    readonly string? _settingKey;
    readonly object _lock = new();
    /// schema -> the rows in the database at the last successful load or save.
    readonly Dictionary<string, RowSet> _saved = new(StringComparer.Ordinal);
    string? _current;

    /// For the default ledger: the current company is recorded in app_setting of the management database (the company.txt of the earlier file store).
    public PostgresBookStore(PgDatabase db, PgAppSettings settings, string settingKey)
    {
        _db = db;
        _settings = settings;
        _settingKey = settingKey;
        db.BookRenamed += OnBookRenamed;
    }

    /// For other ledgers: the company code starts from the book code and is only changed in memory (like InMemoryBookStore).
    public PostgresBookStore(PgDatabase db, string companyCode)
    {
        _db = db;
        _current = companyCode;
        db.BookRenamed += OnBookRenamed;
    }

    /// The book's code was changed (the schema in the database has been renamed, and the current company in settings has been changed too):
    /// move the "rows of the last save" under the new schema name (otherwise the next save would take it as never loaded and rewrite everything), and a current company pointing to the old code is changed to the new one.
    void OnBookRenamed(string oldCode, string newCode, string oldSchema, string newSchema)
    {
        lock (_lock)
        {
            if (_saved.Remove(oldSchema, out var rows)) _saved[newSchema] = rows;
            if (_current != null && string.Equals(_current.Trim(), oldCode, StringComparison.OrdinalIgnoreCase)) _current = newCode;
        }
    }

    public string CurrentCompany
    {
        get => _current ??= _settings?.Get(_settingKey!) is { Length: > 0 } c ? c.Trim() : "DEMO";
        set
        {
            _current = value;
            _settings?.Set(_settingKey!, value);
        }
    }

    string Schema(string code) => PgDatabase.SchemaOf(code);

    public bool Exists(string companyCode)
    {
        var schema = Schema(companyCode);
        if (!_db.SchemaExists(schema)) return false;
        _db.EnsureBookSchema(schema);
        using var conn = _db.Source.OpenConnection();
        using var cmd = new NpgsqlCommand($"select exists (select 1 from {PgRows.Q(schema, "book_setting")})", conn);
        return (bool)cmd.ExecuteScalar()!;
    }

    public bool TryLoad(GlBook book)
    {
        lock (_lock)
        {
            var schema = Schema(CurrentCompany);
            if (!_db.SchemaExists(schema)) return false;
            _db.EnsureBookSchema(schema);
            var tables = _db.BookTables;

            RowSet rows;
            using (var conn = _db.Source.OpenConnection())
                rows = tables.Read(conn, schema);
            if (rows.Of("book_setting").Count == 0) return false;

            var snap = tables.Build(rows);
            if (snap.M.Accounts.Count == 0) return false;
            if (snap.Format < GlSnapshot.CurrentFormat)
            {
                Console.WriteLine(L.T("{0} uses an old snapshot format; rebuilt from the initial data.", schema));
                return false;
            }

            // What the database has now: take a copy of the rows from the snapshot just assembled (FromSnapshot changes the objects in the snapshot).
            _saved[schema] = tables.Collect(snap);
            book.FromSnapshot(snap);
            return true;
        }
    }

    public void Save(GlBook book)
    {
        lock (_lock)
        {
            var schema = Schema(CurrentCompany);
            _db.EnsureBookSchema(schema);
            var tables = _db.BookTables;
            var rows = tables.Collect(book.ToSnapshot());

            using var conn = _db.Source.OpenConnection();
            using var tx = conn.BeginTransaction();
            if (_saved.TryGetValue(schema, out var last)) WriteDifference(conn, tx, schema, tables, last, rows);
            else WriteAll(conn, tx, schema, tables, rows);
            tx.Commit();
            _saved[schema] = rows;
        }
    }

    /// This instance has not loaded this schema yet: replace everything (first empty all tables, then write everything).
    static void WriteAll(NpgsqlConnection conn, NpgsqlTransaction tx, string schema, BookTables tables, RowSet rows)
    {
        using (var cmd = new NpgsqlCommand("truncate table " + string.Join(", ", tables.Names.Select(n => PgRows.Q(schema, n))) + " cascade", conn, tx))
            cmd.ExecuteNonQuery();
        foreach (var n in tables.Names)
        {
            var info = tables.Info(n);
            CheckKeys(info, rows.Of(n));
            PgRows.Insert(conn, schema, info, rows.Of(n));
        }
    }

    /// Write only the rows that differ from last time: first delete in child-to-parent order, then change and add in parent-to-child order.
    static void WriteDifference(NpgsqlConnection conn, NpgsqlTransaction tx, string schema, BookTables tables, RowSet last, RowSet now)
    {
        var plans = new List<(PgTableInfo Info, List<object?[]> Insert, List<object?[]> Update, List<object?[]> Delete)>();
        foreach (var n in tables.Names)
        {
            var info = tables.Info(n);
            var cur = now.Of(n);
            CheckKeys(info, cur);
            var old = new Dictionary<string, object?[]>();
            foreach (var r in last.Of(n)) old[info.KeyOf(r)] = r;

            var ins = new List<object?[]>();
            var upd = new List<object?[]>();
            var seen = new HashSet<string>();
            foreach (var r in cur)
            {
                var key = info.KeyOf(r);
                seen.Add(key);
                if (!old.TryGetValue(key, out var prev)) ins.Add(r);
                else if (!PgRows.Same(prev, r)) upd.Add(r);
            }
            var del = old.Where(kv => !seen.Contains(kv.Key)).Select(kv => kv.Value).ToList();
            if (ins.Count + upd.Count + del.Count > 0) plans.Add((info, ins, upd, del));
        }

        for (var i = plans.Count - 1; i >= 0; i--)
            PgRows.Delete(conn, tx, schema, plans[i].Info, plans[i].Delete);
        foreach (var p in plans)
        {
            PgRows.Update(conn, tx, schema, p.Info, p.Update);
            PgRows.Insert(conn, schema, p.Info, p.Insert);
        }
    }

    /// Duplicate primary key in one table: the data itself has a problem (the Id/No is duplicated in code), so report it clearly before writing to the database, and do not silently drop rows.
    static void CheckKeys(PgTableInfo info, List<object?[]> rows)
    {
        var seen = new HashSet<string>();
        foreach (var r in rows)
            if (!seen.Add(info.KeyOf(r)))
                throw new InvalidOperationException(L.T("Duplicate primary key in table {0}: {1}", info.Name, info.KeyOf(r).Replace('\u001f', '/')));
    }

    /// Delete the whole schema of a company (no page or interface calls it at present; to be used when the delete-book flow appears).
    public void Drop(string companyCode)
    {
        lock (_lock)
        {
            var schema = Schema(companyCode);
            _db.DropBookSchema(schema);
            _saved.Remove(schema);
        }
    }
}

/// Build one store for each book of MultiBookManager (postgres mode): the company code starts from the book code, and the schema is created on the first save.
public sealed class PostgresBookStoreFactory(PgDatabase db) : IBookStoreFactory
{
    public IBookStore? Create(string companyCode) => new PostgresBookStore(db, companyCode);
}

/// json mode: no separate store, the book uses a pure in-memory store (as before).
public sealed class NoBookStoreFactory : IBookStoreFactory
{
    public IBookStore? Create(string companyCode) => null;
}
