using System.Data;
using System.IO.Compression;
using System.Text;
using Ledgerline.Domain.Abstractions.BookStore;
using Ledgerline.Domain.Files;
using Ledgerline.Domain.Platform;
using Ledgerline.Infrastructure.Postgres;
using Npgsql;

namespace Ledgerline.Infrastructure.BookStore;

/// 账套整本的生命周期（postgres 模式）：账本快照以外的数据 = 账套 schema 里除 BookTables 登记的那些表以外的所有表（业务模块表）。
/// 表的清单、父子顺序都从数据库目录读出来，不在程序里再抄一份；程序里只记三样东西：
///   * 哪些表是"设置类"（复制账套不带交易时只带它们）；
///   * 哪些列引用别的模块表的 id（复制时跟着重新编号）；
///   * 存储键里带账套 id 的列（file_attachment / file_blob 的 storage_key）。
/// 模块表的 id 全库唯一（计数器在 mgmt.module_counter），所以复制到另一个账套时 id 不能原样带过去：
/// 每张表整体往上平移一个差值，新 id 都落在计数器后面，引用这张表 id 的列平移同一个差值，最后把计数器推到新的最大值。
public sealed class PostgresBookLifecycle(PgDatabase db, IBlobStorage blobs) : IBookLifecycleStore
{
    /// 默认账本当前打开的公司，存在 mgmt.app_setting（和 PostgresBookStore 用的键一样）。
    const string CurrentCompanyKey = "current_company";
    const string Magic = "LL-MODULES-1";

    readonly PgBooks _books = new(db);
    readonly object _lock = new();
    List<string>? _modules;

    /// 复制账套不带交易时只复制的表：纯设置，不依赖账本里的单据。
    static readonly HashSet<string> SetupTables = new(StringComparer.Ordinal)
    {
        "no_series", "no_series_line", "approval_rule", "approval_delegate", "payment_match_rule", "fa_book_definition",
        "production_bom", "production_bom_line", "work_center", "routing", "routing_operation", "tiered_price_rule", "warehouse_bin",
        "email_scenario", "tiered_price_rule_link",
        "bc_config_state", "bc_user_setup", "bc_dimension", "bc_dimension_value", "bc_default_dimension",
        "bc_dimension_combination", "bc_dimension_combination_pair", "bc_item_uom", "bc_item_variant"
    };

    /// 有 id 列但 id 是"每个账套自己从 1 数起"的表（计数器在 bc_config_state 里，不在 mgmt.module_counter）：复制时 id 原样带过去，不平移。
    static readonly HashSet<string> LocalIdTables = new(StringComparer.Ordinal)
    {
        "bc_default_dimension", "bc_dimension_combination", "bc_item_uom", "bc_item_variant"
    };

    /// 不带交易复制时要清成空的列（设置里记的"用到哪了"）。
    static readonly Dictionary<string, string[]> ClearedWhenSetupOnly = new(StringComparer.Ordinal)
    {
        ["no_series_line"] = ["last_date_used", "last_no_used"]
    };

    /// 引用别的模块表 id 的列：表 → (列, 被引用的表)。列是 integer 或 integer[]；0 / 空表示没引用，不动。
    static readonly Dictionary<string, (string Column, string Target)[]> Refs = new(StringComparer.Ordinal)
    {
        ["bank_import_line"] = [("batch_id", "bank_import_batch")],
        ["payment_match_proposal"] = [("session_id", "payment_match_session"), ("line_id", "bank_import_line"), ("rule_id", "payment_match_rule")],
        ["fa_asset_book"] = [("asset_id", "fa_asset")],
        ["fa_ledger_entry"] = [("asset_id", "fa_asset")],
        ["fa_insurance_policy"] = [("asset_ids", "fa_asset")],
        ["no_series_line"] = [("series_id", "no_series")],
        ["approval_entry"] = [("request_id", "approval_request"), ("rule_id", "approval_rule")],
        ["production_bom_line"] = [("bom_id", "production_bom")],
        ["routing_operation"] = [("routing_id", "routing")],
        ["subcontract_order"] = [("production_order_id", "production_order")],
        ["service_deferral"] = [("contract_id", "service_contract")],
        ["service_order"] = [("service_item_id", "service_item"), ("loaner_item_id", "loaner_item")],
        ["loaner_item"] = [("currently_lent_to_order_id", "service_order")],
        ["service_order_line"] = [("order_id", "service_order")],
        ["resource_ledger_entry"] = [("resource_id", "resource_master"), ("project_id", "project_master")],
        ["project_task"] = [("project_id", "project_master")],
        ["project_ledger_entry"] = [("project_id", "project_master")],
        ["project_wip_entry"] = [("project_id", "project_master")],
        ["blanket_order_line"] = [("order_id", "blanket_order")],
        ["requisition_line"] = [("requisition_id", "purchase_requisition")],
        ["warehouse_activity_line"] = [("activity_id", "warehouse_activity")],
        ["transfer_order_line"] = [("order_id", "transfer_order")],
        ["tiered_price_rule_link"] = [("rule_id", "tiered_price_rule")]
    };

    bool BlobsInDatabase => blobs is PostgresBlobStorage;

    public bool Persistent => true;

    // ---------------------------------------------------------------------------------------------
    // 代码检查
    // ---------------------------------------------------------------------------------------------

    public void CheckCodeFree(string code, int? excludeBookId = null)
    {
        var schema = PgDatabase.SchemaOf(code);
        var owners = new List<(int Id, string Code)>();
        using (var conn = db.Source.OpenConnection())
        using (var cmd = new NpgsqlCommand("select id, code from mgmt.book", conn))
        using (var r = cmd.ExecuteReader())
            while (r.Read()) owners.Add((r.GetInt32(0), r.GetString(1)));

        var same = owners.Where(o => PgDatabase.SchemaOf(o.Code) == schema).ToList();
        var other = same.FirstOrDefault(o => o.Id != excludeBookId);
        if (other.Code != null)
            throw new ConflictDomainException(
                L.T("Book code {0} and the existing book {1} are the same storage area in the database ({2}): codes that differ only in - and _ cannot be used together; use another code", code, other.Code, schema));
        if (same.Count == 0 && db.SchemaExists(schema))
            throw new ConflictDomainException(L.T("The database already has a storage area {0} that no book claims; a new book cannot be created directly with {1}; use another code", schema, code));
    }

    // ---------------------------------------------------------------------------------------------
    // 复制
    // ---------------------------------------------------------------------------------------------

    public void CopyModuleData(int sourceBookId, int targetBookId, bool includeTransactions)
    {
        var src = _books.SchemaOf(sourceBookId) ?? throw new NotFoundDomainException(L.T("Source book does not exist: #{0}", sourceBookId));
        var dst = _books.SchemaOf(targetBookId) ?? throw new NotFoundDomainException(L.T("Book does not exist: #{0}", targetBookId));
        db.EnsureBookSchema(src);
        db.EnsureBookSchema(dst);

        List<string> keys;
        using (var conn = db.Source.OpenConnection())
        using (var tx = conn.BeginTransaction())
        {
            var tables = Modules(conn, src);
            var copied = includeTransactions ? tables : tables.Where(SetupTables.Contains).ToList();
            Truncate(conn, tx, dst, tables);
            Transfer(conn, tx, copied, t => PgRows.Q(src, t), dst, sourceBookId, targetBookId, !includeTransactions);
            keys = includeTransactions ? StorageKeys(conn, tx, PgRows.Q(dst, "file_attachment")) : [];
            tx.Commit();
        }
        db.NotifyBookDataReplaced(targetBookId);
        CopyBlobFiles(keys, sourceBookId, targetBookId);
    }

    // ---------------------------------------------------------------------------------------------
    // 重置
    // ---------------------------------------------------------------------------------------------

    public void ClearModuleData(int bookId)
    {
        var schema = _books.SchemaOf(bookId) ?? throw new NotFoundDomainException(L.T("Book does not exist: #{0}", bookId));
        db.EnsureBookSchema(schema);
        List<string> keys;
        using (var conn = db.Source.OpenConnection())
        using (var tx = conn.BeginTransaction())
        {
            var tables = Modules(conn, schema);
            keys = StorageKeys(conn, tx, PgRows.Q(schema, "file_attachment"));
            Truncate(conn, tx, schema, tables);
            tx.Commit();
        }
        db.NotifyBookDataReplaced(bookId);
        DeleteBlobFiles(keys);
    }

    // ---------------------------------------------------------------------------------------------
    // 备份、恢复
    // ---------------------------------------------------------------------------------------------

    /// 备份内容（gzip）：魔数、源账套号、表数；每张表：表名、列数、COPY BINARY 的原始字节。一个可重复读的事务里读完，所以是一致的一刻。
    public byte[]? ExportModuleData(int bookId)
    {
        var schema = _books.SchemaOf(bookId) ?? throw new NotFoundDomainException(L.T("Book does not exist: #{0}", bookId));
        db.EnsureBookSchema(schema);
        using var conn = db.Source.OpenConnection();
        using var tx = conn.BeginTransaction(IsolationLevel.RepeatableRead);
        var tables = Modules(conn, schema);

        using var ms = new MemoryStream();
        using (var gz = new GZipStream(ms, CompressionLevel.Fastest, leaveOpen: true))
        using (var w = new BinaryWriter(gz, Encoding.UTF8, leaveOpen: true))
        {
            w.Write(Magic);
            w.Write(bookId);
            w.Write(tables.Count);
            foreach (var t in tables)
            {
                using var data = new MemoryStream();
                using (var raw = conn.BeginRawBinaryCopy($"copy {PgRows.Q(schema, t)} to stdout (format binary)"))
                    raw.CopyTo(data);
                w.Write(t);
                w.Write(db.BookCatalog[t].Columns.Length);
                w.Write(data.Length);
                w.Write(data.GetBuffer(), 0, (int)data.Length);
            }
        }
        tx.Commit();
        return ms.ToArray();
    }

    public void ImportModuleData(int bookId, byte[] data)
    {
        var dst = _books.SchemaOf(bookId) ?? throw new NotFoundDomainException(L.T("Book does not exist: #{0}", bookId));
        db.EnsureBookSchema(dst);

        int sourceBookId;
        var loaded = new List<(string Table, byte[] Bytes)>();
        using (var ms = new MemoryStream(data))
        using (var gz = new GZipStream(ms, CompressionMode.Decompress))
        using (var r = new BinaryReader(gz, Encoding.UTF8))
        {
            if (r.ReadString() != Magic) throw new ArgumentException(L.T("The module data format in the backup is not recognized"));
            sourceBookId = r.ReadInt32();
            var count = r.ReadInt32();
            for (var i = 0; i < count; i++)
            {
                var name = r.ReadString();
                var cols = r.ReadInt32();
                var len = r.ReadInt64();
                var bytes = r.ReadBytes((int)len);
                if (!db.BookCatalog.Tables.TryGetValue(name, out var info) || info.Columns.Length != cols)
                    throw new ArgumentException(L.T("Table {0} in the backup does not match the current table structure (the backup was made by an older version)", name));
                loaded.Add((name, bytes));
            }
        }

        List<string> keys;
        using (var conn = db.Source.OpenConnection())
        using (var tx = conn.BeginTransaction())
        {
            var tables = Modules(conn, dst);
            Truncate(conn, tx, dst, tables);
            // 备份的内容先原样装进临时表（临时表没有外键），再按复制账套同样的规则换 id、换账套号后写进账套 schema。
            foreach (var (name, bytes) in loaded)
            {
                Exec(conn, tx, $"create temp table \"tmp_{name}\" (like {PgRows.Q(dst, name)}) on commit drop");
                using var raw = conn.BeginRawBinaryCopy($"copy pg_temp.\"tmp_{name}\" from stdin (format binary)");
                raw.Write(bytes, 0, bytes.Length);
            }
            var present = loaded.Select(l => l.Table).ToHashSet(StringComparer.Ordinal);
            Transfer(conn, tx, tables.Where(present.Contains).ToList(), t => PgRows.Q("pg_temp", "tmp_" + t), dst, sourceBookId, bookId, false);
            keys = present.Contains("file_attachment") ? StorageKeys(conn, tx, PgRows.Q(dst, "file_attachment")) : [];
            tx.Commit();
        }
        db.NotifyBookDataReplaced(bookId);
        CopyBlobFiles(keys, sourceBookId, bookId);
    }

    // ---------------------------------------------------------------------------------------------
    // 改代码、删账套
    // ---------------------------------------------------------------------------------------------

    public void RenameBook(int bookId, string oldCode, string newCode)
    {
        var oldSchema = PgDatabase.SchemaOf(oldCode);
        var newSchema = PgDatabase.SchemaOf(newCode);
        using (var conn = db.Source.OpenConnection())
        using (var tx = conn.BeginTransaction())
        {
            if (oldSchema != newSchema && db.SchemaExists(oldSchema))
                Exec(conn, tx, $"alter schema \"{oldSchema}\" rename to \"{newSchema}\"");
            using (var cmd = new NpgsqlCommand("update mgmt.book set code = $1, updated_at_utc = $2 where id = $3", conn, tx))
            {
                cmd.Parameters.Add(new NpgsqlParameter { Value = newCode });
                cmd.Parameters.Add(new NpgsqlParameter { Value = DateTime.UtcNow });
                cmd.Parameters.Add(new NpgsqlParameter { Value = bookId });
                if (cmd.ExecuteNonQuery() == 0) throw new NotFoundDomainException(L.T("Book does not exist: #{0}", bookId));
            }
            using (var cmd = new NpgsqlCommand("update mgmt.app_setting set value = $1 where key = $2 and lower(value) = lower($3)", conn, tx))
            {
                cmd.Parameters.Add(new NpgsqlParameter { Value = newCode });
                cmd.Parameters.Add(new NpgsqlParameter { Value = CurrentCompanyKey });
                cmd.Parameters.Add(new NpgsqlParameter { Value = oldCode });
                cmd.ExecuteNonQuery();
            }
            tx.Commit();
        }
        db.NotifyBookRenamed(oldCode, newCode, oldSchema, newSchema);
    }

    public void DeleteBook(int bookId)
    {
        var schema = _books.SchemaOf(bookId) ?? throw new NotFoundDomainException(L.T("Book does not exist: #{0}", bookId));
        var keys = new List<string>();
        using (var conn = db.Source.OpenConnection())
        using (var tx = conn.BeginTransaction())
        {
            if (db.SchemaExists(schema))
            {
                if (!BlobsInDatabase) keys = StorageKeys(conn, tx, PgRows.Q(schema, "file_attachment"));
                Exec(conn, tx, $"drop schema \"{schema}\" cascade");
            }
            // 管理库里指向这个账套的行（账套登记行删掉时，成员关系靠外键连带删）。
            Exec(conn, tx, $"delete from mgmt.book_user_preference where book_id = {bookId}");
            Exec(conn, tx, $"delete from mgmt.auth_audit where book_id = {bookId}");
            Exec(conn, tx, $"delete from mgmt.background_job where book_id = {bookId}");
            Exec(conn, tx, $"delete from mgmt.book_backup where source_book_id = {bookId}");
            Exec(conn, tx, $"delete from mgmt.book_residency where book_id = {bookId}");
            Exec(conn, tx, $"delete from mgmt.user_notification where book_id = {bookId}");
            Exec(conn, tx, $"delete from mgmt.webhook_delivery where book_id = {bookId}");
            Exec(conn, tx, $"delete from mgmt.webhook_subscription where book_id = {bookId}");
            Exec(conn, tx, $"delete from mgmt.sent_email where book_id = {bookId}");
            Exec(conn, tx, $"delete from mgmt.mcp_confirmation_ticket where book_id = {bookId}");
            Exec(conn, tx, $"update mgmt.user_preference set default_book_id = null where default_book_id = {bookId}");
            Exec(conn, tx, $"update mgmt.organization set book_ids = array_remove(book_ids, {bookId}) where {bookId} = any (book_ids)");
            Exec(conn, tx, $"delete from mgmt.book where id = {bookId}");
            tx.Commit();
        }
        db.ForgetBookSchema(schema);
        db.NotifyBookDataReplaced(bookId);
        DeleteBlobFiles(keys);
    }

    // ---------------------------------------------------------------------------------------------
    // 内部
    // ---------------------------------------------------------------------------------------------

    /// 业务模块表（不在 BookTables 里的表），父表在前、子表在后。
    List<string> Modules(NpgsqlConnection conn, string schema)
    {
        lock (_lock)
        {
            if (_modules != null) return _modules;
            var gl = db.BookTables.Names.ToHashSet(StringComparer.OrdinalIgnoreCase);
            gl.Add(DirectBookStore.VersionTable); // 直连模式的设置缓存版本，不是业务模块表
            gl.Add(DirectBookStore.CounterTable); // 直连模式的号码计数器，同上
            var all = db.BookCatalog.Tables.Keys.Where(n => !gl.Contains(n)).OrderBy(n => n, StringComparer.Ordinal).ToList();

            var parents = all.ToDictionary(n => n, _ => new HashSet<string>(StringComparer.Ordinal), StringComparer.Ordinal);
            using (var cmd = new NpgsqlCommand(
                @"select c.relname, p.relname from pg_constraint k
                  join pg_class c on c.oid = k.conrelid join pg_class p on p.oid = k.confrelid
                  join pg_namespace n on n.oid = c.relnamespace
                  where k.contype = 'f' and n.nspname = $1", conn))
            {
                cmd.Parameters.Add(new NpgsqlParameter { Value = schema });
                using var r = cmd.ExecuteReader();
                while (r.Read())
                    if (parents.TryGetValue(r.GetString(0), out var set) && r.GetString(0) != r.GetString(1)) set.Add(r.GetString(1));
            }

            var ordered = new List<string>();
            var done = new HashSet<string>(StringComparer.Ordinal);
            while (ordered.Count < all.Count)
            {
                var next = all.Where(n => !done.Contains(n) && parents[n].All(p => done.Contains(p) || !parents.ContainsKey(p))).ToList();
                if (next.Count == 0) throw new InvalidOperationException(L.T("The foreign keys of the business module tables form a cycle"));
                foreach (var n in next) { ordered.Add(n); done.Add(n); }
            }
            return _modules = ordered;
        }
    }

    static void Exec(NpgsqlConnection conn, NpgsqlTransaction tx, string sql)
    {
        using var cmd = new NpgsqlCommand(sql, conn, tx);
        cmd.ExecuteNonQuery();
    }

    static void Truncate(NpgsqlConnection conn, NpgsqlTransaction tx, string schema, IReadOnlyList<string> tables)
    {
        if (tables.Count == 0) return;
        Exec(conn, tx, "truncate table " + string.Join(", ", tables.Select(t => PgRows.Q(schema, t))));
    }

    static List<string> StorageKeys(NpgsqlConnection conn, NpgsqlTransaction tx, string attachmentTable)
    {
        var keys = new List<string>();
        using var cmd = new NpgsqlCommand($"select distinct storage_key from {attachmentTable} where storage_key is not null", conn, tx);
        using var r = cmd.ExecuteReader();
        while (r.Read()) keys.Add(r.GetString(0));
        return keys;
    }

    /// 文件内容不在账套库里（本地磁盘等）时，复制账套 / 恢复要把源账套的文件内容也复制到新账套的键下。
    void CopyBlobFiles(IReadOnlyList<string> newKeys, int sourceBookId, int targetBookId)
    {
        if (BlobsInDatabase) return;
        var from = $"book-{targetBookId}/";
        foreach (var key in newKeys)
        {
            if (!key.StartsWith(from, StringComparison.Ordinal)) continue;
            var old = $"book-{sourceBookId}/" + key[from.Length..];
            if (blobs.Get(old) is { } bytes) blobs.Put(key, bytes);
        }
    }

    void DeleteBlobFiles(IReadOnlyList<string> keys)
    {
        if (BlobsInDatabase) return;
        foreach (var key in keys) blobs.Delete(key);
    }

    /// 把一批模块表的行从源（srcOf 给每张表的完整名字）写进账套 schema：账套号换新的、id 平移、引用跟着平移、存储键换前缀。
    void Transfer(NpgsqlConnection conn, NpgsqlTransaction tx, IReadOnlyList<string> tables, Func<string, string> srcOf,
        string dstSchema, int srcBookId, int dstBookId, bool setupOnly)
    {
        var catalog = db.BookCatalog;

        // 每张有 id 列的表：平移差值（新 id = 旧 id + 差值，落在计数器后面）和平移后的最大 id。
        var shift = new Dictionary<string, long>(StringComparer.Ordinal);
        var newMax = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var t in tables.OrderBy(n => n, StringComparer.Ordinal))
        {
            if (catalog[t].TryIndex("id") == null || LocalIdTables.Contains(t)) continue;
            long? min = null, max = null;
            using (var cmd = new NpgsqlCommand($"select min(id) filter (where id > 0), max(id) from {srcOf(t)}", conn, tx))
            using (var r = cmd.ExecuteReader())
                if (r.Read() && !r.IsDBNull(0)) { min = r.GetInt32(0); max = r.GetInt32(1); }
            if (min == null) continue;

            Exec(conn, tx, $"insert into mgmt.module_counter (name, last_id) values ('{t}', 0) on conflict (name) do nothing");
            long last;
            using (var cmd = new NpgsqlCommand($"select last_id from mgmt.module_counter where name = '{t}' for update", conn, tx))
                last = Convert.ToInt64(cmd.ExecuteScalar());
            var baseId = Math.Max(last, max!.Value);
            shift[t] = baseId - min.Value + 1;
            newMax[t] = baseId + (max.Value - min.Value) + 1;
        }

        foreach (var t in tables)
        {
            var info = catalog[t];
            var refs = Refs.TryGetValue(t, out var rl) ? rl : [];
            var cleared = setupOnly && ClearedWhenSetupOnly.TryGetValue(t, out var cl) ? cl : [];
            var select = new List<string>();
            foreach (var c in info.Columns)
            {
                var col = "s.\"" + c.Name + "\"";
                if (cleared.Contains(c.Name)) select.Add("null");
                else if (c.Name == "book_id") select.Add($"{dstBookId}");
                else if (c.Name == "storage_key") select.Add($"regexp_replace({col}, '^book-{srcBookId}/', 'book-{dstBookId}/')");
                else if (c.Name == "id" && shift.TryGetValue(t, out var own)) select.Add(Shift(col, own, false));
                else if (refs.FirstOrDefault(r => r.Column == c.Name) is { Column: not null } rf && shift.TryGetValue(rf.Target, out var by))
                    select.Add(Shift(col, by, c.IsArray));
                else select.Add(col);
            }
            Exec(conn, tx,
                $"insert into {PgRows.Q(dstSchema, t)} ({info.ColumnList}) select {string.Join(", ", select)} from {srcOf(t)} s");
        }

        foreach (var (t, max) in newMax)
            Exec(conn, tx, $"update mgmt.module_counter set last_id = greatest(last_id, {max}) where name = '{t}'");
    }

    /// 列平移：大于 0 的加差值，0 / 空不动；数组每个元素各自平移。
    static string Shift(string col, long by, bool array) => array
        ? $"case when {col} is null then null else array(select (case when x > 0 then x + {by} else x end)::integer from unnest({col}) with ordinality u(x, n) order by n) end"
        : $"(case when {col} > 0 then {col} + {by} else {col} end)::integer";
}
