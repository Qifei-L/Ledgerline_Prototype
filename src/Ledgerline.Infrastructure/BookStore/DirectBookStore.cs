using System.Data;
using Ledgerline.Domain.Abstractions.BookStore;
using Ledgerline.Domain.GeneralLedger;
using Ledgerline.Domain.Tables;
using Ledgerline.Infrastructure.ManagementStore;
using Ledgerline.Infrastructure.Postgres;
using Npgsql;

namespace Ledgerline.Infrastructure.BookStore;

/// PostgreSQL 直连存储（Ledgerline:Store=direct）：账本不常驻内存，没有进程级的"上次保存的行"。
/// 一次操作 = 一个数据库事务：
///   写：开事务 → 按 schema 加 pg_advisory_xact_lock（同一本账同一时刻只有一个写）→ 从库里载入一本新账 →
///       命令 → 和"这次操作载入的行"比较，只写差异 → 提交。出错整个回滚。
///   读：可重复读的只读事务，载入一本新账，不加锁。
/// 载入和写差异用的还是 BookTables（快照 ↔ 行）和 PostgresBookStore 同一套办法。
/// 唯一的进程内缓存是"设置类表"的行：按 (schema, setup_epoch, setup_version) 取用；
/// 写操作只要改了设置类表（按差异判断）或整本重写，就在同一个事务里把 setup_version 加一。缓存里放的是行（不是对象），
/// 每次操作都从行重新造对象，所以一次操作的改动不会漏进缓存。
/// 同一个异步调用流里的 TryLoad / Save 属于当前这次操作（AsyncLocal）；没有操作时直接调用 = 整本操作（建账、复制、重置）：
/// TryLoad 单独读一次，Save 整本替换（truncate + 全部写入）。
public sealed class DirectBookStore : IDirectBookStore
{
    public const string VersionTable = "book_version";
    public const string CounterTable = "book_counter";

    /// 不是"设置类"的表：每次操作都从库里读（账本分录、单据、草稿、订单、主数据里的大表、每次操作都会变的设置行）。
    /// 其余的表都当设置类缓存；漏列一张只是多缓存了它——写它时差异检测照样让版本加一，所以不会错。
    static readonly HashSet<string> Live = new(StringComparer.Ordinal)
    {
        "book_setting",
        "gl_doc", "gl_line", "gl_line_charge_assign",
        "change_log", "time_register", "gl_entry", "gl_entry_parallel", "cv_entry", "dtl_entry", "dtl_entry_parallel", "gl_register", "ile", "value_entry",
        "vat_entry", "vat_return_period", "vat_return", "vat_return_line", "wht_entry",
        "cv_entry", "dtl_entry", "dtl_entry_parallel", "bank_entry",
        "bank_rec", "bank_rec_line", "reminder_doc", "reminder_line", "fin_charge_memo", "fin_charge_memo_line", "exch_adj_register",
        "application_doc", "application_doc_line", "payment_doc", "payment_line", "payment_line_apply", "bank_transfer_doc",
        "voucher_doc", "voucher_line", "voucher_alloc", "inv_doc", "inv_doc_line",
        "warehouse_transfer", "warehouse_transfer_line", "reval_draft", "reval_draft_line", "phys_count", "phys_count_line",
        "bom", "bom_line", "assembly_record", "item_planning",
        "invoice_draft", "invoice_draft_line", "invoice_draft_assign_req", "note_draft", "note_draft_line",
        "return_order", "return_order_line", "return_fulfillment_ref",
        "trade_order", "order_line", "order_receipt", "order_shipment", "price_line",
        "item", "contact", "contact_person", "contact_dim_rule", "contact_side", "contact_address", "contact_bank_account",
        "exch_rate", "change_log", "time_register", "item_dim", "contact_dim", "deferral_schedule", "deferral_schedule_period"
    };

    static bool IsSetup(string table) => !Live.Contains(table);

    /// 已经换成数据库表对象的表（见 PgLedgerTables.cs）：操作里的账本不整表读它们、也不把它们当快照的一部分保存；
    /// 它们自己在保存时（Flush）把新增和改动写进库。
    /// 单据 / 草稿 / 订单这些行表（带子表）的顶层表名；它们和子表一起算数据库表对象。
    static readonly string[] DbRowRoots = ["gl_doc", "vat_return_period", "vat_return", "bank_rec", "reminder_doc", "fin_charge_memo", "voucher_doc", "payment_doc", "bank_transfer_doc",
        "inv_doc", "warehouse_transfer", "reval_draft", "phys_count", "assembly_record", "invoice_draft", "note_draft", "application_doc", "return_order", "trade_order",
        "item", "contact", "exch_rate", "bom", "item_planning", "price_line", "item_dim", "contact_dim", "deferral_schedule"];

    HashSet<string>? _dbBackedAll;
    HashSet<string> DbBackedAll(BookTables tables) =>
        _dbBackedAll ??= new HashSet<string>(DbBacked.Concat(DbRowRoots.SelectMany(tables.TreeOf)), StringComparer.Ordinal);

    static readonly HashSet<string> DbBacked = new(StringComparer.Ordinal) { "change_log", "time_register", "gl_entry", "gl_entry_parallel", "cv_entry", "dtl_entry", "dtl_entry_parallel", "gl_register", "exch_adj_register", "wht_entry", "vat_entry", "bank_entry", "ile", "value_entry" };

    /// 一个 schema 的设置缓存：版本和设置类表的行（只读，不改里面的行）。
    sealed record SetupEntry(Guid Epoch, int Version, Dictionary<string, List<object?[]>> Rows);

    /// 设置缓存最多留多少个账套（最近最少用的先丢）。默认 32；环境变量 LEDGERLINE_SETUP_CACHE_BOOKS 或配置 Ledgerline:Direct:SetupCacheBooks 改。
    /// 缓存里是设置类表的行，不是账本；账套再多，进程内存也不随账套数增长。
    public static int SetupCacheBooks { get; set; } = int.TryParse(Environment.GetEnvironmentVariable("LEDGERLINE_SETUP_CACHE_BOOKS"), out var n) && n > 0 ? n : 32;

    readonly PgDatabase _db;
    readonly PgAppSettings? _settings;
    readonly string? _settingKey;
    string? _current;
    readonly AsyncLocal<Op?> _op = new();

    // 设置缓存是进程级的（所有账套的存储实例共用），按 schema 一条。
    static readonly object CacheLock = new();
    static readonly Dictionary<string, LinkedListNode<(string Schema, SetupEntry Entry)>> Cache = new(StringComparer.Ordinal);
    static readonly LinkedList<(string Schema, SetupEntry Entry)> CacheOrder = new();   // 最近用的在前
    /// 现在缓存了多少个账套的设置（调试 / 测试台用）。
    public static int SetupCacheCount { get { lock (CacheLock) return Cache.Count; } }
    static void CacheRemove(string schema)
    {
        lock (CacheLock)
            if (Cache.Remove(schema, out var node)) CacheOrder.Remove(node);
    }
    static SetupEntry? CacheGet(string schema, Guid epoch, int version)
    {
        lock (CacheLock)
        {
            if (!Cache.TryGetValue(schema, out var node)) return null;
            if (node.Value.Entry.Epoch != epoch || node.Value.Entry.Version != version) return null;
            CacheOrder.Remove(node); CacheOrder.AddFirst(node);
            return node.Value.Entry;
        }
    }

    /// 默认账本用：当前公司记在管理库的 app_setting 里。
    public DirectBookStore(PgDatabase db, PgAppSettings settings, string settingKey)
    {
        _db = db;
        _settings = settings;
        _settingKey = settingKey;
        db.BookRenamed += OnBookRenamed;
    }

    /// 其余账本用：公司代码从账套代码起，只在内存里改。
    public DirectBookStore(PgDatabase db, string companyCode)
    {
        _db = db;
        _current = companyCode;
        db.BookRenamed += OnBookRenamed;
    }

    void OnBookRenamed(string oldCode, string newCode, string oldSchema, string newSchema)
    {
        CacheRemove(oldSchema);
        if (_current != null && string.Equals(_current.Trim(), oldCode, StringComparison.OrdinalIgnoreCase)) _current = newCode;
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

    public BookCounts Counts()
    {
        var schema = Schema(CurrentCompany);
        _db.EnsureBookSchema(schema);
        string T(string t) => PgRows.Q(schema, t);
        using var conn = _db.Source.OpenConnection();
        using var cmd = new NpgsqlCommand(
            $"select (select count(*) from {T("gl_doc")} where posted), (select coalesce(max(no), 0) from {T("gl_entry")}), (select count(*) from {T("tax")}),"
            + $" (select count(*) from {T("contact")}), (select count(*) from {T("item")}), (select coalesce(sum(debit), 0) from {T("gl_entry")})", conn);
        using var r = cmd.ExecuteReader();
        r.Read();
        return new BookCounts(Convert.ToInt32(r.GetValue(0)), Convert.ToInt32(r.GetValue(1)), Convert.ToInt32(r.GetValue(2)), Convert.ToInt32(r.GetValue(3)), Convert.ToInt32(r.GetValue(4)), r.GetDecimal(5));
    }

    public IReadOnlyList<BookModule> ModulesOff()
    {
        var schema = Schema(CurrentCompany);
        _db.EnsureBookSchema(schema);
        using var conn = _db.Source.OpenConnection();
        using var cmd = new NpgsqlCommand($"select modules_off from {PgRows.Q(schema, "book_setting")} where id = 1", conn);
        return cmd.ExecuteScalar() is string[] names ? names.Select(n => Enum.Parse<BookModule>(n, true)).ToList() : [];
    }

    public bool Exists(string companyCode)
    {
        var schema = Schema(companyCode);
        if (!_db.SchemaExists(schema)) return false;
        _db.EnsureBookSchema(schema);
        using var conn = _db.Source.OpenConnection();
        using var cmd = new NpgsqlCommand($"select exists (select 1 from {PgRows.Q(schema, "book_setting")})", conn);
        return (bool)cmd.ExecuteScalar()!;
    }

    // ---------------------------------------------------------------------------------------------
    // 一次操作
    // ---------------------------------------------------------------------------------------------

    sealed class Op : IBookOperation
    {
        readonly DirectBookStore _owner;
        readonly Op? _prev;
        public NpgsqlConnection Conn { get; }
        public NpgsqlTransaction Tx { get; }
        public bool Write { get; }
        public HashSet<string> Locked { get; } = new(StringComparer.Ordinal);
        /// schema → 这次操作载入（或写过）时库里的行：下次保存和它比较。
        public Dictionary<string, RowSet> Baseline { get; } = new(StringComparer.Ordinal);
        /// 提交成功后放进设置缓存的内容（这次操作写过设置类表）。
        public Dictionary<string, SetupEntry> Primed { get; } = new(StringComparer.Ordinal);
        /// schema → 号码计数器表载入（或写过）时的内容：下次写计数器只写变了的。
        public Dictionary<string, Dictionary<string, int>> Counters { get; } = new(StringComparer.Ordinal);
        /// schema → 这次操作里绑到那个 schema 的数据库表对象。
        public Dictionary<string, PgOpContext> Contexts { get; } = new(StringComparer.Ordinal);

        public void FlushAll()
        {
            foreach (var c in Contexts.Values) c.FlushAll();
        }
        bool _done;

        public Op(DirectBookStore owner, bool write)
        {
            _owner = owner;
            _prev = owner._op.Value;
            Write = write;
            Conn = owner._db.Source.OpenConnection();
            try
            {
                if (write)
                {
                    Tx = Conn.BeginTransaction();
                    using var sp = new NpgsqlCommand("savepoint op_start", Conn, Tx);
                    sp.ExecuteNonQuery();
                }
                else
                {
                    // 只读操作不提交（Dispose 时回滚）。不设 read only：试过账（DryRun）会让数据库表对象把试写的行 Flush 进来，最后一起回滚。
                    Tx = Conn.BeginTransaction(IsolationLevel.RepeatableRead);
                }
            }
            catch
            {
                Conn.Dispose();
                throw;
            }
            owner._op.Value = this;
        }

        /// 写操作对这个 schema 加咨询锁（同一事务里只加一次）。
        public void Lock(string schema)
        {
            if (!Write || !Locked.Add(schema)) return;
            using var cmd = new NpgsqlCommand("select pg_advisory_xact_lock(hashtextextended(@s, 0))", Conn, Tx);
            cmd.Parameters.AddWithValue("s", schema);
            cmd.ExecuteNonQuery();
        }

        public void Commit()
        {
            if (_done) return;
            FlushAll();
            Tx.Commit();
            _done = true;
            foreach (var (schema, entry) in Primed) PutCache(schema, entry);
        }

        /// 回到操作开头的保存点（这次操作写的数据全部撤销），再把号码计数器写进去，提交。
        public void Abandon(GlBook book)
        {
            if (_done || !Write) return;
            using (var cmd = new NpgsqlCommand("rollback to savepoint op_start", Conn, Tx)) cmd.ExecuteNonQuery();
            var schema = Schema(_owner.CurrentCompany);
            if (Counters.TryGetValue(schema, out var loaded))
                WriteCounters(Conn, Tx, schema, CounterMap(book.Counters()), loaded);
            Tx.Commit();
            _done = true;
        }

        static string Schema(string code) => PgDatabase.SchemaOf(code);

        public void Dispose()
        {
            try { Tx.Dispose(); }   // 没提交就回滚；基线和待放进缓存的内容随操作一起丢弃
            finally
            {
                Conn.Dispose();
                _owner._op.Value = _prev;
            }
        }
    }

    public IBookOperation Begin(bool write) => new Op(this, write);

    /// 40001（可重复读下改了别人刚提交的行）、23505（主键冲突）、40P01（死锁）、25P02（事务已因前一个错误中止：失败后撤销时又碰数据库，原来的冲突错误被盖住）。
    public bool IsConflict(Exception e)
    {
        for (var x = e; x != null; x = x.InnerException!)
            if (x is PostgresException { SqlState: "40001" or "23505" or "40P01" or "25P02" }) return true;
        return false;
    }

    // ---------------------------------------------------------------------------------------------
    // 号码计数器
    // ---------------------------------------------------------------------------------------------

    const string DocSeqPrefix = "doc_seq:";

    static Dictionary<string, int> CounterMap(GlBook.NumberCounters c)
    {
        var d = new Dictionary<string, int>(StringComparer.Ordinal) { ["doc_id"] = c.DocId, ["last_txn"] = c.LastTxn };
        foreach (var (k, v) in c.DocSeq) d[DocSeqPrefix + k] = v;
        return d;
    }

    static Dictionary<string, int> ReadCounters(NpgsqlConnection conn, NpgsqlTransaction tx, string schema)
    {
        var d = new Dictionary<string, int>(StringComparer.Ordinal);
        using var cmd = new NpgsqlCommand($"select name, value from {PgRows.Q(schema, CounterTable)}", conn, tx);
        using var r = cmd.ExecuteReader();
        while (PgStats.Read(r)) d[r.GetString(0)] = r.GetInt32(1);
        return d;
    }

    static GlBook.NumberCounters CountersOf(Dictionary<string, int> d)
    {
        var seq = new Dictionary<GlKind, int>();
        foreach (var (name, v) in d)
            if (name.StartsWith(DocSeqPrefix, StringComparison.Ordinal) && Enum.TryParse<GlKind>(name[DocSeqPrefix.Length..], out var k)) seq[k] = v;
        return new GlBook.NumberCounters(d.GetValueOrDefault("doc_id"), seq, d.GetValueOrDefault("last_txn"));
    }

    /// 把计数器表改成 now：和 last（表里现在的内容，null = 不知道，整个重写）不同的才写。返回表里现在的内容。
    static Dictionary<string, int> WriteCounters(NpgsqlConnection conn, NpgsqlTransaction tx, string schema, Dictionary<string, int> now, Dictionary<string, int>? last)
    {
        var t = PgRows.Q(schema, CounterTable);
        if (last == null)
        {
            using var del = new NpgsqlCommand($"delete from {t}", conn, tx);
            del.ExecuteNonQuery();
            last = new Dictionary<string, int>(StringComparer.Ordinal);
        }
        foreach (var name in last.Keys.Where(n => !now.ContainsKey(n)).ToList())
        {
            using var del = new NpgsqlCommand($"delete from {t} where name = @n", conn, tx);
            del.Parameters.AddWithValue("n", name);
            del.ExecuteNonQuery();
            last.Remove(name);
        }
        foreach (var (name, v) in now)
        {
            if (last.TryGetValue(name, out var old) && old == v) continue;
            using var up = new NpgsqlCommand($"insert into {t} (name, value) values (@n, @v) on conflict (name) do update set value = @v", conn, tx);
            up.Parameters.AddWithValue("n", name);
            up.Parameters.AddWithValue("v", v);
            up.ExecuteNonQuery();
            last[name] = v;
        }
        return last;
    }

    // ---------------------------------------------------------------------------------------------
    // 载入
    // ---------------------------------------------------------------------------------------------

    public bool TryLoad(GlBook book)
    {
        var schema = Schema(CurrentCompany);
        if (!_db.SchemaExists(schema)) return false;
        _db.EnsureBookSchema(schema);
        var tables = _db.BookTables;

        var op = _op.Value;
        if (op != null)
        {
            op.Lock(schema);
            return LoadInto(op.Conn, op.Tx, schema, tables, book, op);
        }

        // 没有操作：单独读一次（默认账本启动时、没有写入）。
        using var conn = _db.Source.OpenConnection();
        using var tx = conn.BeginTransaction(IsolationLevel.RepeatableRead);
        return LoadInto(conn, tx, schema, tables, book, null);
    }

    bool LoadInto(NpgsqlConnection conn, NpgsqlTransaction tx, string schema, BookTables tables, GlBook book, Op? op)
    {
        var (epoch, version) = ReadVersion(conn, tx, schema);
        SetupEntry? hit;
        hit = CacheGet(schema, epoch, version);

        // 操作里的账本：数据库表对象不整表读；绑好表对象，FromSnapshot 就不会往里灌行。
        if (op != null)
        {
            var ctx = new PgOpContext(conn, tx, schema, _db.BookCatalog, tables);
            op.Contexts[schema] = ctx;
            book.BindMaster = m =>
            {
                var c = ctx;
                m.Vouchers = new PgVoucherTable(c);
                m.PaymentDocs = new PgPaymentDocTable(c);
                m.TransferDocs = new PgTransferDocTable(c);
                m.InvDocs = new PgInvDocTable(c);
                m.Transfers = new PgTransferOrderTable(c);
                m.RevalDrafts = new PgRevalDraftTable(c);
                m.PhysCounts = new PgPhysCountTable(c);
                m.Assemblies = new PgAssemblyTable(c);
                m.InvoiceDrafts = new PgInvoiceDraftTable(c);
                m.NoteDrafts = new PgNoteDraftTable(c);
                m.ApplicationDocs = new PgApplicationDocTable(c);
                m.ReturnOrders = new PgReturnOrderTable(c);
                m.Orders = new PgOrderTable(c);
                m.Items = new PgItemTable(c);
                m.Contacts = new PgContactTable(c);
                m.ExchRates = new PgExchRateTable(c);
                m.Boms = new PgBomTable(c);
                m.Plannings = new PgPlanningTable(c);
                m.PriceLines = new PgPriceLineTable(c);
                m.DeferralSchedules = new PgDeferralScheduleTable(c);
            };
            book.OnTouched = o => { foreach (var c in op.Contexts.Values) c.MarkDirty(o); };
            book.UseTables(new GlTableSet
            {
                Entries = new PgEntryTable(ctx),
                CvEntries = PgCvTable.Create(ctx),
                DtlEntries = new PgDtlTable(ctx),
                Registers = new PgRegisterTable(ctx),
                ExchAdjRegisters = new PgExchAdjTable(ctx),
                WhtEntries = new PgWhtTable(ctx),
                VatEntries = new PgVatTable(ctx),
                BankEntries = new PgBankEntryTable(ctx),
                Iles = new PgIleTable(ctx),
                Values = new PgValueTable(ctx),
                Docs = new PgDocsTable(ctx),
                VatPeriods = new PgVatPeriodTable(ctx),
                ItemDims = new PgDimTable(ctx, "item_dim", "item_id"),
                ContactDims = new PgDimTable(ctx, "contact_dim", "contact_id"),
                VatReturns = new PgVatReturnTable(ctx),
                BankRecs = new PgBankRecTable(ctx),
                Reminders = new PgReminderTable(ctx, "reminder_doc"),
                FinChargeMemos = new PgReminderTable(ctx, "fin_charge_memo")
            });
        }
        var dbNames = DbBackedAll(tables);
        var rows = tables.Read(conn, tx, schema, n => (op != null && dbNames.Contains(n)) || (hit != null && IsSetup(n)));
        if (hit != null)
            foreach (var (name, list) in hit.Rows) rows[name] = list;
        else if (epoch != Guid.Empty)
            PutCache(schema, new SetupEntry(epoch, version,
                rows.Where(kv => IsSetup(kv.Key)).ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal)));

        bool Fail()
        {
            // 载入不了（库里没有、旧格式）：数据库表对象不再用，调用方按起始数据重建，保存时整本替换。
            if (op != null) { book.UnbindTables(); op.Contexts.Remove(schema); }
            return false;
        }

        if (rows.Of("book_setting").Count == 0) return Fail();

        var snap = tables.Build(rows);
        if (snap.M.Accounts.Count == 0) return Fail();
        if (snap.Format < GlSnapshot.CurrentFormat)
        {
            Console.WriteLine(L.T("{0} uses an old snapshot format; rebuilt from the initial data.", schema));
            return Fail();
        }

        // 这次操作载入时库里的内容：先从刚拼好的快照取一份行（FromSnapshot 会改快照里的对象）。
        if (op != null) op.Baseline[schema] = tables.Collect(snap);
        book.FromSnapshot(snap, rowsInStore: op != null);
        // 更改日志、时间登记在 M 里（M 是整个读进来的设置 + 主数据）：载入后把这两张表换成数据库表对象，行不读。
        if (op != null)
        {
            book.M.ChangeLog = new PgChangeLogTable(op.Contexts[schema]);
            book.M.TimeRegister = PgTimeRegisterTable.Create(op.Contexts[schema]);

        }
        // 以前的操作（失败的也算）留下的号码计数器：不低于它们。
        var counters = ReadCounters(conn, tx, schema);
        book.RaiseCounters(CountersOf(counters));
        book.MaterializeAccountInfo();
        if (op != null) op.Counters[schema] = counters;
        return true;
    }

    static (Guid Epoch, int Version) ReadVersion(NpgsqlConnection conn, NpgsqlTransaction tx, string schema)
    {
        using var cmd = new NpgsqlCommand($"select setup_epoch, setup_version from {PgRows.Q(schema, VersionTable)} where id = 1", conn, tx);
        using var r = cmd.ExecuteReader();
        return r.Read() ? (r.GetGuid(0), r.GetInt32(1)) : (Guid.Empty, 0);
    }

    static void PutCache(string schema, SetupEntry entry)
    {
        lock (CacheLock)
        {
            if (Cache.Remove(schema, out var old)) CacheOrder.Remove(old);
            while (Cache.Count >= SetupCacheBooks && CacheOrder.Last is { } last)
            {
                CacheOrder.RemoveLast();
                Cache.Remove(last.Value.Schema);
            }
            Cache[schema] = CacheOrder.AddFirst((schema, entry));
        }
    }

    // ---------------------------------------------------------------------------------------------
    // 保存
    // ---------------------------------------------------------------------------------------------

    public void Save(GlBook book)
    {
        var schema = Schema(CurrentCompany);
        _db.EnsureBookSchema(schema);
        var tables = _db.BookTables;
        var op0 = _op.Value;
        // 操作里：先把数据库表对象的新增和改动写进库，快照里不带它们。
        if (op0 != null)
        {
            if (!op0.Write) throw new InvalidOperationException(L.T("A read-only operation cannot save the ledger"));
            if (op0.Contexts.TryGetValue(schema, out var ctx0)) ctx0.FlushAll();
        }
        var rows = tables.Collect(book.ToSnapshot(skipDbBacked: true));
        // M.Clock 是操作期间临时盖上的"现在"（BookCommandExecutor 用完恢复）；活账本上它永远不会留下，所以也不存进库。
        foreach (var r in rows.Of("book_setting")) r[tables.Info("book_setting").Index("clock")] = null;

        if (op0 is { } op)
        {
            op.Lock(schema);
            Write(op, schema, tables, rows);
            op.Counters[schema] = WriteCounters(op.Conn, op.Tx, schema, CounterMap(book.Counters()),
                op.Counters.TryGetValue(schema, out var known) ? known : null);
            return;
        }

        // 没有操作：整本替换，自己开事务、自己加锁。
        using var conn = _db.Source.OpenConnection();
        using var tx = conn.BeginTransaction();
        using (var cmd = new NpgsqlCommand("select pg_advisory_xact_lock(hashtextextended(@s, 0))", conn, tx))
        {
            cmd.Parameters.AddWithValue("s", schema);
            cmd.ExecuteNonQuery();
        }
        WriteAll(conn, tx, schema, tables, rows);
        WriteCounters(conn, tx, schema, CounterMap(book.Counters()), null);
        BumpSetupVersion(conn, tx, schema);
        var (epoch, version) = ReadVersion(conn, tx, schema);
        tx.Commit();
        PutCache(schema, SetupOf(epoch, version, rows));
    }

    void Write(Op op, string schema, BookTables tables, RowSet rows)
    {
        bool setupChanged;
        if (op.Baseline.TryGetValue(schema, out var last)) setupChanged = WriteDifference(op.Conn, op.Tx, schema, tables, last, rows);
        else
        {
            WriteAll(op.Conn, op.Tx, schema, tables, rows);
            setupChanged = true;
        }
        if (setupChanged)
        {
            BumpSetupVersion(op.Conn, op.Tx, schema);
            var (epoch, version) = ReadVersion(op.Conn, op.Tx, schema);
            op.Primed[schema] = SetupOf(epoch, version, rows);
        }
        op.Baseline[schema] = rows;
    }

    static SetupEntry SetupOf(Guid epoch, int version, RowSet rows) =>
        new(epoch, version, rows.Where(kv => IsSetup(kv.Key)).ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal));

    static void BumpSetupVersion(NpgsqlConnection conn, NpgsqlTransaction tx, string schema)
    {
        var t = PgRows.Q(schema, VersionTable);
        using var cmd = new NpgsqlCommand(
            $"insert into {t} (id, setup_version) values (1, 1) on conflict (id) do update set setup_version = {t}.setup_version + 1", conn, tx);
        cmd.ExecuteNonQuery();
    }

    /// 整个替换（先清空所有表再全部写入）。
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

    /// 只写和这次操作载入时不同的行：先按子到父的顺序删，再按父到子的顺序改和加。返回有没有改到设置类表。
    static bool WriteDifference(NpgsqlConnection conn, NpgsqlTransaction tx, string schema, BookTables tables, RowSet last, RowSet now)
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
        return plans.Any(p => IsSetup(p.Info.Name));
    }

    static void CheckKeys(PgTableInfo info, List<object?[]> rows)
    {
        var seen = new HashSet<string>();
        foreach (var r in rows)
            if (!seen.Add(info.KeyOf(r)))
                throw new InvalidOperationException(L.T("Duplicate primary key in table {0}: {1}", info.Name, info.KeyOf(r).Replace('\u001f', '/')));
    }

    /// 删掉一个公司的整个 schema。
    public void Drop(string companyCode)
    {
        var schema = Schema(companyCode);
        _db.DropBookSchema(schema);
        CacheRemove(schema);
    }
}

/// 给 MultiBookManager 的每个账套各造一个直连存储：公司代码从账套代码起，schema 在第一次保存时建。
public sealed class DirectBookStoreFactory(PgDatabase db) : IBookStoreFactory
{
    public IBookStore? Create(string companyCode) => new DirectBookStore(db, companyCode);
}
