using Ledgerline.Domain.Abstractions.BookStore;
using Ledgerline.Domain.GeneralLedger;
using Ledgerline.Infrastructure.ManagementStore;
using Ledgerline.Infrastructure.Postgres;
using Npgsql;

namespace Ledgerline.Infrastructure.BookStore;

/// PostgreSQL 账本存储：每个公司代码一个 schema（book_&lt;小写代码&gt;），快照拆在真正的表里（见 Sql/0001_book.sql）。
/// 过账代码照旧在内存里的 GlBook 上做；这里只管"载入"和"保存"：
///   TryLoad：读出这个 schema 所有表 → 拼成 GlSnapshot → book.FromSnapshot。
///   Save：book.ToSnapshot → 拆成各表的行 → 和上次载入/保存时的行比较 → 同一个事务里只写差异（新增、改动、删除）。
///   保存失败整个事务回滚，"上次保存的行"保持原样，下次保存还是和它比。
/// 一个存储实例对应一本账（MultiBookManager 的 StoreOf）；同一个实例里换公司（CurrentCompany）就是换 schema。
public sealed class PostgresBookStore : IBookStore
{
    readonly PgDatabase _db;
    readonly PgAppSettings? _settings;
    readonly string? _settingKey;
    readonly object _lock = new();
    /// schema → 上次载入或保存成功时库里的行。
    readonly Dictionary<string, RowSet> _saved = new(StringComparer.Ordinal);
    string? _current;

    /// 默认账本用：当前公司记在管理库的 app_setting 里（原来文件存储的 company.txt）。
    public PostgresBookStore(PgDatabase db, PgAppSettings settings, string settingKey)
    {
        _db = db;
        _settings = settings;
        _settingKey = settingKey;
        db.BookRenamed += OnBookRenamed;
    }

    /// 其余账本用：公司代码从账套代码起，只在内存里改（和 InMemoryBookStore 一样）。
    public PostgresBookStore(PgDatabase db, string companyCode)
    {
        _db = db;
        _current = companyCode;
        db.BookRenamed += OnBookRenamed;
    }

    /// 账套改了代码（库里的 schema 已经改名、设置里的当前公司也已经改了）：
    /// "上次保存的行"换到新 schema 名下（不然下次保存会当成没载入过、整个重写），当前公司指向旧代码的换成新代码。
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

            // 库里现在的内容：先从刚拼好的快照取一份行（FromSnapshot 会改快照里的对象）。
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

    /// 这个实例还没载入过这个 schema：整个替换（先清空所有表再全部写入）。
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

    /// 只写和上次不同的行：先按子到父的顺序删，再按父到子的顺序改和加。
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

    /// 同一张表里主键重复：数据本身有问题（要么是代码里 Id/No 重了），写库前就报清楚，不要悄悄丢行。
    static void CheckKeys(PgTableInfo info, List<object?[]> rows)
    {
        var seen = new HashSet<string>();
        foreach (var r in rows)
            if (!seen.Add(info.KeyOf(r)))
                throw new InvalidOperationException(L.T("Duplicate primary key in table {0}: {1}", info.Name, info.KeyOf(r).Replace('\u001f', '/')));
    }

    /// 删掉一个公司的整个 schema（目前没有页面或接口调它；删账套流程出现时用）。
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

/// 给 MultiBookManager 的每个账套各造一个存储（postgres 模式）：公司代码从账套代码起，schema 在第一次保存时建。
public sealed class PostgresBookStoreFactory(PgDatabase db) : IBookStoreFactory
{
    public IBookStore? Create(string companyCode) => new PostgresBookStore(db, companyCode);
}

/// json 模式：不另造存储，账套用纯内存存储（和以前一样）。
public sealed class NoBookStoreFactory : IBookStoreFactory
{
    public IBookStore? Create(string companyCode) => null;
}
