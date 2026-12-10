using System.Data;
using Ledgerline.Domain.Abstractions.BookStore;
using Ledgerline.Domain.GeneralLedger;
using Ledgerline.Domain.Tables;
using Ledgerline.Infrastructure.ManagementStore;
using Ledgerline.Infrastructure.Postgres;
using Npgsql;

namespace Ledgerline.Infrastructure.BookStore;

/// PostgreSQL direct store (Ledgerline:Store=direct): the ledger is not kept resident in memory, and there is no process-level "last saved rows".
/// One operation = one database transaction:
///   Write: open a transaction -> take pg_advisory_xact_lock by schema (only one writer per book at a time) -> load a fresh book from the database ->
///       command -> compare with "the rows loaded by this operation", write only the differences -> commit. On error the whole thing is rolled back.
///   Read: a repeatable-read read-only transaction, load a fresh book, no lock.
/// Loading and writing differences still use BookTables (snapshot <-> rows), the same way as PostgresBookStore.
/// The only in-process cache is the rows of the "setup tables": used by (schema, setup_epoch, setup_version);
/// a write operation that changed a setup table (judged by the differences) or rewrote the whole book adds one to setup_version in the same transaction. The cache holds rows (not objects),
/// and objects are rebuilt from the rows on every operation, so the changes of one operation cannot leak into the cache.
/// TryLoad / Save in the same async call flow belong to the current operation (AsyncLocal); a direct call with no operation = a whole-book operation (creating, copying, resetting a book):
/// TryLoad reads once by itself, and Save replaces the whole book (truncate + write everything).
public sealed class DirectBookStore : IDirectBookStore
{
    public const string VersionTable = "book_version";
    public const string CounterTable = "book_counter";

    /// Tables that are not "setup tables": read from the database on every operation (ledger entries, documents, drafts, orders, big tables in master data, setup rows that change on every operation).
    /// All other tables are cached as setup tables; missing one in the list just caches it more - writing it makes difference detection add one to the version anyway, so nothing goes wrong.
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

    /// Tables that were replaced by database table objects (see PgLedgerTables.cs): the ledger in an operation does not read them whole, and does not save them as part of the snapshot;
    /// they write their additions and changes to the database themselves at save time (Flush).
    /// The top-level table names of the row tables (with child tables) of documents / drafts / orders; together with their child tables they count as database table objects.
    static readonly string[] DbRowRoots = ["gl_doc", "vat_return_period", "vat_return", "bank_rec", "reminder_doc", "fin_charge_memo", "voucher_doc", "payment_doc", "bank_transfer_doc",
        "inv_doc", "warehouse_transfer", "reval_draft", "phys_count", "assembly_record", "invoice_draft", "note_draft", "application_doc", "return_order", "trade_order",
        "item", "contact", "exch_rate", "bom", "item_planning", "price_line", "item_dim", "contact_dim", "deferral_schedule"];

    HashSet<string>? _dbBackedAll;
    HashSet<string> DbBackedAll(BookTables tables) =>
        _dbBackedAll ??= new HashSet<string>(DbBacked.Concat(DbRowRoots.SelectMany(tables.TreeOf)), StringComparer.Ordinal);

    static readonly HashSet<string> DbBacked = new(StringComparer.Ordinal) { "change_log", "time_register", "gl_entry", "gl_entry_parallel", "cv_entry", "dtl_entry", "dtl_entry_parallel", "gl_register", "exch_adj_register", "wht_entry", "vat_entry", "bank_entry", "ile", "value_entry" };

    /// The setup cache of one schema: the version and the rows of the setup tables (read-only, the rows inside are not changed).
    sealed record SetupEntry(Guid Epoch, int Version, Dictionary<string, List<object?[]>> Rows);

    /// How many books the setup cache keeps at most (the least recently used are dropped first). Default 32; changed by the environment variable LEDGERLINE_SETUP_CACHE_BOOKS or the configuration Ledgerline:Direct:SetupCacheBooks.
    /// The cache holds the rows of setup tables, not the ledger; however many books there are, process memory does not grow with the number of books.
    public static int SetupCacheBooks { get; set; } = int.TryParse(Environment.GetEnvironmentVariable("LEDGERLINE_SETUP_CACHE_BOOKS"), out var n) && n > 0 ? n : 32;

    readonly PgDatabase _db;
    readonly PgAppSettings? _settings;
    readonly string? _settingKey;
    string? _current;
    readonly AsyncLocal<Op?> _op = new();

    // The setup cache is process-level (shared by the store instances of all books), one entry per schema.
    static readonly object CacheLock = new();
    static readonly Dictionary<string, LinkedListNode<(string Schema, SetupEntry Entry)>> Cache = new(StringComparer.Ordinal);
    static readonly LinkedList<(string Schema, SetupEntry Entry)> CacheOrder = new();   // Most recently used first
    /// How many books' setup are cached now (for debugging / the test bench).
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

    /// For the default ledger: the current company is recorded in app_setting of the management database.
    public DirectBookStore(PgDatabase db, PgAppSettings settings, string settingKey)
    {
        _db = db;
        _settings = settings;
        _settingKey = settingKey;
        db.BookRenamed += OnBookRenamed;
    }

    /// For other ledgers: the company code starts from the book code and is only changed in memory.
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
    // One operation
    // ---------------------------------------------------------------------------------------------

    sealed class Op : IBookOperation
    {
        readonly DirectBookStore _owner;
        readonly Op? _prev;
        public NpgsqlConnection Conn { get; }
        public NpgsqlTransaction Tx { get; }
        public bool Write { get; }
        public HashSet<string> Locked { get; } = new(StringComparer.Ordinal);
        /// schema -> the rows in the database when this operation loaded (or wrote): compared against by the next save.
        public Dictionary<string, RowSet> Baseline { get; } = new(StringComparer.Ordinal);
        /// What is put into the setup cache after a successful commit (this operation wrote setup tables).
        public Dictionary<string, SetupEntry> Primed { get; } = new(StringComparer.Ordinal);
        /// schema -> the content of the number counter table when loaded (or written): next time only what changed is written to the counters.
        public Dictionary<string, Dictionary<string, int>> Counters { get; } = new(StringComparer.Ordinal);
        /// schema -> the database table objects bound to that schema in this operation.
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
                    // A read-only operation does not commit (rolled back on Dispose). Not set read only: a trial posting (DryRun) makes the database table objects Flush the trial-written rows in, and in the end all is rolled back together.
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

        /// A write operation takes the advisory lock on this schema (only once in the same transaction).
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

        /// Go back to the savepoint at the start of the operation (all data written by this operation is undone), then write the number counters in, and commit.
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
            try { Tx.Dispose(); }   // If not committed, roll back; the baseline and the content to be put into the cache are discarded with the operation
            finally
            {
                Conn.Dispose();
                _owner._op.Value = _prev;
            }
        }
    }

    public IBookOperation Begin(bool write) => new Op(this, write);

    /// 40001 (changed a row just committed by someone else under repeatable read), 23505 (primary key conflict), 40P01 (deadlock), 25P02 (the transaction was already aborted by a previous error: touching the database again when undoing after a failure covers the original conflict error).
    public bool IsConflict(Exception e)
    {
        for (var x = e; x != null; x = x.InnerException!)
            if (x is PostgresException { SqlState: "40001" or "23505" or "40P01" or "25P02" }) return true;
        return false;
    }

    // ---------------------------------------------------------------------------------------------
    // Number counters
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

    /// Change the counter table to now: only write what differs from last (the content now in the table, null = unknown, rewrite everything). Returns the content now in the table.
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
    // Load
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

        // No operation: read once by itself (when the default ledger starts, with no write).
        using var conn = _db.Source.OpenConnection();
        using var tx = conn.BeginTransaction(IsolationLevel.RepeatableRead);
        return LoadInto(conn, tx, schema, tables, book, null);
    }

    bool LoadInto(NpgsqlConnection conn, NpgsqlTransaction tx, string schema, BookTables tables, GlBook book, Op? op)
    {
        var (epoch, version) = ReadVersion(conn, tx, schema);
        SetupEntry? hit;
        hit = CacheGet(schema, epoch, version);

        // The ledger in an operation: database table objects are not read whole; with the table objects bound, FromSnapshot will not fill rows into them.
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
            // Cannot be loaded (nothing in the database, old format): the database table objects are no longer used, the caller rebuilds from the starting data, and the whole book is replaced on save.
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

        // What the database had when this operation loaded: take a copy of the rows from the snapshot just assembled (FromSnapshot changes the objects in the snapshot).
        if (op != null) op.Baseline[schema] = tables.Collect(snap);
        book.FromSnapshot(snap, rowsInStore: op != null);
        // The change log and time register are in M (M is the setup + master data read in whole): after loading, these two tables are replaced by database table objects, and their rows are not read.
        if (op != null)
        {
            book.M.ChangeLog = new PgChangeLogTable(op.Contexts[schema]);
            book.M.TimeRegister = PgTimeRegisterTable.Create(op.Contexts[schema]);

        }
        // The number counters left by earlier operations (failed ones count too): not lower than them.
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
    // Save
    // ---------------------------------------------------------------------------------------------

    public void Save(GlBook book)
    {
        var schema = Schema(CurrentCompany);
        _db.EnsureBookSchema(schema);
        var tables = _db.BookTables;
        var op0 = _op.Value;
        // In an operation: first write the additions and changes of the database table objects to the database; the snapshot does not carry them.
        if (op0 != null)
        {
            if (!op0.Write) throw new InvalidOperationException(L.T("A read-only operation cannot save the ledger"));
            if (op0.Contexts.TryGetValue(schema, out var ctx0)) ctx0.FlushAll();
        }
        var rows = tables.Collect(book.ToSnapshot(skipDbBacked: true));
        // M.Clock is the "now" temporarily stamped during the operation (BookCommandExecutor restores it after use); on the live ledger it never stays, so it is not stored in the database either.
        foreach (var r in rows.Of("book_setting")) r[tables.Info("book_setting").Index("clock")] = null;

        if (op0 is { } op)
        {
            op.Lock(schema);
            Write(op, schema, tables, rows);
            op.Counters[schema] = WriteCounters(op.Conn, op.Tx, schema, CounterMap(book.Counters()),
                op.Counters.TryGetValue(schema, out var known) ? known : null);
            return;
        }

        // No operation: replace the whole book, opening its own transaction and taking its own lock.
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

    /// Replace everything (first empty all tables, then write everything).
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

    /// Write only the rows that differ from when this operation loaded: first delete in child-to-parent order, then change and add in parent-to-child order. Returns whether a setup table was changed.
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

    /// Delete the whole schema of a company.
    public void Drop(string companyCode)
    {
        var schema = Schema(companyCode);
        _db.DropBookSchema(schema);
        CacheRemove(schema);
    }
}

/// Build one direct store for each book of MultiBookManager: the company code starts from the book code, and the schema is created on the first save.
public sealed class DirectBookStoreFactory(PgDatabase db) : IBookStoreFactory
{
    public IBookStore? Create(string companyCode) => new DirectBookStore(db, companyCode);
}
