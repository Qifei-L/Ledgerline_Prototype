using Ledgerline.Domain.Abstractions;
using Ledgerline.Domain.Ai;
using Ledgerline.Infrastructure.Postgres;
using Npgsql;
using NpgsqlTypes;

namespace Ledgerline.Infrastructure.ManagementStore;

// The PostgreSQL implementation of state that service objects used to keep only in memory (cleanup marks, webhooks, secret vault, mail, MCP confirmation tickets), see Sql/0001_management.sql for the tables
// (the scenario templates of mail are stored per book, in Sql/0001_book.sql). The behavior of the methods corresponds one to one to the in-memory implementation in InfraStatePorts.cs; each method queries the table directly.

/// The "cleaned" marks of the retention policy are in mgmt.retention_purged.
public sealed class PostgresRetentionPurgeStore(PgDatabase db) : IRetentionPurgeStore
{
    public IReadOnlySet<long> Marked(string kind)
    {
        using var c = db.Source.OpenConnection();
        using var cmd = PgSql.Cmd(c, "select item_id from mgmt.retention_purged where kind = $1", kind);
        using var r = cmd.ExecuteReader();
        var set = new HashSet<long>();
        while (r.Read()) set.Add(r.GetInt64(0));
        return set;
    }

    public void Mark(string kind, IEnumerable<long> ids)
    {
        var all = ids.Distinct().ToArray();
        if (all.Length == 0) return;
        using var c = db.Source.OpenConnection();
        using var cmd = new NpgsqlCommand(
            "insert into mgmt.retention_purged (kind, item_id) select $1, x from unnest($2) as x on conflict do nothing", c);
        cmd.Parameters.Add(new NpgsqlParameter { Value = kind });
        cmd.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint, Value = all });
        cmd.ExecuteNonQuery();
    }
}

/// Webhook subscriptions are in mgmt.webhook_subscription (the plain text of the signing secret is in this row too, as in memory it is plain text), delivery records in mgmt.webhook_delivery.
public sealed class PostgresWebhookStore(PgDatabase db) : IWebhookStore
{
    /// One row of the subscription table = the subscription object + the plain text of the signing secret.
    sealed class Row
    {
        public int Id { get; set; }
        public int BookId { get; set; }
        public string Name { get; set; } = "";
        public string TargetUrl { get; set; } = "";
        public List<string> EventPatterns { get; set; } = [];
        public string SecretMasked { get; set; } = "";
        public string Secret { get; set; } = "";
        public bool Active { get; set; } = true;
        public DateTime CreatedAtUtc { get; set; }
        public int? CreatedByUserId { get; set; }
    }

    readonly PgEntity<Row> _s = new(db, "webhook_subscription", x => x.Id, (x, id) => x.Id = (int)id);
    readonly PgEntity<WebhookDeliveryLog> _d = new(db, "webhook_delivery", x => x.Id, (x, id) => x.Id = id);

    static Row ToRow(WebhookSubscription m, string secret) => new()
    {
        Id = m.Id, BookId = m.BookId, Name = m.Name, TargetUrl = m.TargetUrl, EventPatterns = [.. m.EventPatterns],
        SecretMasked = m.SecretMasked, Secret = secret, Active = m.Active, CreatedAtUtc = m.CreatedAtUtc, CreatedByUserId = m.CreatedByUserId
    };

    static WebhookSubscription ToModel(Row r) => new()
    {
        Id = r.Id, BookId = r.BookId, Name = r.Name, TargetUrl = r.TargetUrl, EventPatterns = [.. r.EventPatterns],
        SecretMasked = r.SecretMasked, Active = r.Active, CreatedAtUtc = r.CreatedAtUtc, CreatedByUserId = r.CreatedByUserId
    };

    static StoredWebhook ToStored(Row r) => new(ToModel(r), r.Secret);

    public IReadOnlyList<WebhookSubscription> ListSubscriptions(int bookId) =>
        _s.Many("book_id = $1", "id", null, bookId).Select(ToModel).ToList();

    public StoredWebhook? FindSubscription(int subscriptionId) =>
        _s.One("id = $1", subscriptionId) is { } r ? ToStored(r) : null;

    public IReadOnlyList<StoredWebhook> ActiveSubscriptions(int? bookId) =>
        _s.Many("active and ($1::integer is null or book_id = $1)", "id", null, bookId).Select(ToStored).ToList();

    public WebhookSubscription AddSubscription(WebhookSubscription model, string rawSecret)
    {
        var row = ToRow(model, rawSecret);
        row.Id = 0; // The auto-increment id is given by the database
        _s.Insert(row);
        return ToModel(row);
    }

    public void SaveSubscription(WebhookSubscription model, string rawSecret) => _s.Update(ToRow(model, rawSecret));

    public bool DeleteSubscription(int subscriptionId) => _s.Delete("id = $1", subscriptionId) > 0;

    public long NextDeliveryId()
    {
        using var c = db.Source.OpenConnection();
        using var cmd = new NpgsqlCommand("select nextval('mgmt.webhook_delivery_seq')", c);
        return Convert.ToInt64(cmd.ExecuteScalar());
    }

    public void AddDelivery(WebhookDeliveryLog log, int keep)
    {
        _d.Insert(log.Clone());
        // Keep only the latest keep (the numbers are issued in time order).
        _d.Execute("delete from mgmt.webhook_delivery where id <= (select id from mgmt.webhook_delivery order by id desc offset $1 limit 1)", keep);
    }

    public IReadOnlyList<WebhookDeliveryLog> ListDeliveries(int bookId, int? subscriptionId, int take) =>
        subscriptionId is int sid
            ? _d.Many("book_id = $1 and subscription_id = $2", "attempted_at_utc desc, id desc", take, bookId, sid)
            : _d.Many("book_id = $1", "attempted_at_utc desc, id desc", take, bookId);
}

/// The secret vault is in mgmt.secret_vault: only ciphertext (nonce, ciphertext, tag); the master key is not in the database.
public sealed class PostgresSecretVaultStore(PgDatabase db) : ISecretVaultStore
{
    const string Cols = "key, nonce, ciphertext, tag, updated_at_utc";

    static StoredSecret Read(NpgsqlDataReader r) =>
        new(r.GetString(0), (byte[])r.GetValue(1), (byte[])r.GetValue(2), (byte[])r.GetValue(3), r.GetDateTime(4));

    public StoredSecret? Find(string canonicalKey)
    {
        using var c = db.Source.OpenConnection();
        using var cmd = PgSql.Cmd(c, "select " + Cols + " from mgmt.secret_vault where upper(key) = upper($1)", canonicalKey);
        using var r = cmd.ExecuteReader();
        return r.Read() ? Read(r) : null;
    }

    public IReadOnlyList<StoredSecret> List()
    {
        using var c = db.Source.OpenConnection();
        using var cmd = new NpgsqlCommand("select " + Cols + " from mgmt.secret_vault order by updated_at_utc, key", c);
        using var r = cmd.ExecuteReader();
        var list = new List<StoredSecret>();
        while (r.Read()) list.Add(Read(r));
        return list;
    }

    public void Put(StoredSecret s)
    {
        using var c = db.Source.OpenConnection();
        using var cmd = new NpgsqlCommand(
            "insert into mgmt.secret_vault (" + Cols + ") values ($1, $2, $3, $4, $5) " +
            "on conflict (key) do update set nonce = excluded.nonce, ciphertext = excluded.ciphertext, tag = excluded.tag, updated_at_utc = excluded.updated_at_utc", c);
        cmd.Parameters.Add(new NpgsqlParameter { Value = s.CanonicalKey });
        cmd.Parameters.Add(PgSql.Bytes(s.Nonce));
        cmd.Parameters.Add(PgSql.Bytes(s.Ciphertext));
        cmd.Parameters.Add(PgSql.Bytes(s.Tag));
        cmd.Parameters.Add(new NpgsqlParameter { Value = DateTime.SpecifyKind(s.UpdatedAtUtc, DateTimeKind.Utc) });
        cmd.ExecuteNonQuery();
    }

    public bool Delete(string canonicalKey)
    {
        using var c = db.Source.OpenConnection();
        using var cmd = PgSql.Cmd(c, "delete from mgmt.secret_vault where upper(key) = upper($1)", canonicalKey);
        return cmd.ExecuteNonQuery() > 0;
    }
}

/// Mail: sender accounts are in mgmt.email_account, sent records in mgmt.sent_email, and the scenario templates each book has set itself in email_scenario of the book database.
public sealed class PostgresEmailStore(PgDatabase db) : IEmailStore
{
    readonly PgEntity<EmailAccount> _a = new(db, "email_account", x => x.Id, (x, id) => x.Id = (int)id);
    readonly PgBooks _books = new(db);
    readonly object _gate = new();
    PgMap<EmailScenarioMapping>? _scenarioMap;

    const string SentCols = "id, book_id, scenario, account_code, \"from\", \"to\", subject, status, error, sent_at_utc, attachment_names";

    public List<EmailAccount> Accounts() => _a.Many(null, "id");

    public void ApplyAccounts(IReadOnlyList<EmailAccount> save, int? deleteId = null)
    {
        var table = _a.Table;
        var map = new PgMap<EmailAccount>(table);
        using var c = db.Source.OpenConnection();
        using var tx = c.BeginTransaction();
        if (deleteId is int del)
        {
            using var cmd = new NpgsqlCommand("delete from mgmt.email_account where id = $1", c, tx);
            cmd.Parameters.Add(new NpgsqlParameter { Value = del });
            cmd.ExecuteNonQuery();
        }
        // Change the existing ones first, then add the new ones (the Id of a new one is given by the database and filled back).
        var existing = save.Where(a => a.Id > 0).Select(map.ToRow).ToList();
        PgRows.Update(c, tx, PgDatabase.Mgmt, table, existing);
        var idIdx = table.Index("id");
        var cols = Enumerable.Range(0, table.Columns.Length).Where(i => i != idIdx).ToArray();
        var insert = $"insert into mgmt.email_account ({string.Join(", ", cols.Select(i => "\"" + table.Columns[i].Name + "\""))}) " +
                     $"values ({string.Join(", ", cols.Select((_, n) => "$" + (n + 1)))}) returning id";
        foreach (var a in save.Where(a => a.Id <= 0))
        {
            var row = map.ToRow(a);
            using var cmd = new NpgsqlCommand(insert, c, tx);
            foreach (var i in cols) cmd.Parameters.Add(PgRows.Param(table.Columns[i], row[i]));
            a.Id = Convert.ToInt32(cmd.ExecuteScalar());
        }
        tx.Commit();
    }

    // ---------- Scenario templates (book database) ----------

    PgMap<EmailScenarioMapping> ScenarioMap
    {
        get
        {
            lock (_gate) return _scenarioMap ??= new PgMap<EmailScenarioMapping>(db.BookCatalog["email_scenario"]);
        }
    }

    public IReadOnlyList<EmailScenarioMapping> Scenarios(int bookId)
    {
        using var s = _books.TryRead(bookId);
        if (s == null) return [];
        var map = ScenarioMap;
        return PgRows.ReadAll(s.Conn, s.Schema, map.Table, "\"scenario\"").Select(map.FromRow).Where(m => m.BookId == bookId).ToList();
    }

    public void PutScenario(EmailScenarioMapping mapping)
    {
        using var s = _books.Write(mapping.BookId);
        var map = ScenarioMap;
        using (var cmd = s.Cmd($"delete from {PgRows.Q(s.Schema, "email_scenario")} where book_id = $1 and scenario = $2", mapping.BookId, mapping.Scenario.ToString()))
            cmd.ExecuteNonQuery();
        PgRows.Insert(s.Conn, s.Schema, map.Table, [map.ToRow(mapping)]);
        s.Commit();
    }

    // ---------- Sent records ----------

    public SentEmailRecord AddSent(SentEmailRecord record, int keep)
    {
        using var c = db.Source.OpenConnection();
        using var tx = c.BeginTransaction();
        int id;
        using (var cmd = new NpgsqlCommand(
            "insert into mgmt.sent_email (book_id, scenario, account_code, \"from\", \"to\", subject, status, error, sent_at_utc, attachment_names) " +
            "values ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10) returning id", c, tx))
        {
            cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)record.BookId ?? DBNull.Value });
            cmd.Parameters.Add(new NpgsqlParameter { Value = record.Scenario });
            cmd.Parameters.Add(new NpgsqlParameter { Value = record.AccountCode });
            cmd.Parameters.Add(new NpgsqlParameter { Value = record.From });
            cmd.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Text, Value = record.To.ToArray() });
            cmd.Parameters.Add(new NpgsqlParameter { Value = record.Subject });
            cmd.Parameters.Add(new NpgsqlParameter { Value = record.Status });
            cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)record.Error ?? DBNull.Value });
            cmd.Parameters.Add(new NpgsqlParameter { Value = DateTime.SpecifyKind(record.SentAtUtc, DateTimeKind.Utc) });
            cmd.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Text, Value = record.AttachmentNames.ToArray() });
            id = Convert.ToInt32(cmd.ExecuteScalar());
        }
        // Keep only the latest keep.
        using (var cmd = new NpgsqlCommand("delete from mgmt.sent_email where id <= (select id from mgmt.sent_email order by id desc offset $1 limit 1)", c, tx))
        {
            cmd.Parameters.Add(new NpgsqlParameter { Value = keep });
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
        return record with { Id = id };
    }

    public IReadOnlyList<SentEmailRecord> ListSent(int? bookId, int take)
    {
        using var c = db.Source.OpenConnection();
        using var cmd = PgSql.Cmd(c,
            "select " + SentCols + " from mgmt.sent_email where ($1::integer is null or book_id = $1) order by sent_at_utc desc, id desc limit $2", bookId, take);
        using var r = cmd.ExecuteReader();
        var list = new List<SentEmailRecord>();
        while (r.Read())
            list.Add(new SentEmailRecord(
                Id: r.GetInt32(0),
                BookId: r.IsDBNull(1) ? null : r.GetInt32(1),
                Scenario: r.IsDBNull(2) ? "" : r.GetString(2),
                AccountCode: r.IsDBNull(3) ? "" : r.GetString(3),
                From: r.IsDBNull(4) ? "" : r.GetString(4),
                To: r.IsDBNull(5) ? [] : [.. r.GetFieldValue<string[]>(5)],
                Subject: r.IsDBNull(6) ? "" : r.GetString(6),
                Status: r.IsDBNull(7) ? "" : r.GetString(7),
                Error: r.IsDBNull(8) ? null : r.GetString(8),
                SentAtUtc: r.GetDateTime(9),
                AttachmentNames: r.IsDBNull(10) ? [] : [.. r.GetFieldValue<string[]>(10)]));
        return list;
    }
}

/// MCP two-step confirmation tickets are in mgmt.mcp_confirmation_ticket.
public sealed class PostgresMcpTicketStore(PgDatabase db) : IMcpTicketStore
{
    const string Cols = "token, user_id, book_id, tool_name, args_json, preview_summary, created_at_utc, expires_at_utc, consumed";

    public McpConfirmationTicket? Find(string token)
    {
        using var c = db.Source.OpenConnection();
        using var cmd = PgSql.Cmd(c, "select " + Cols + " from mgmt.mcp_confirmation_ticket where token = $1", token);
        using var r = cmd.ExecuteReader();
        if (!r.Read()) return null;
        return new McpConfirmationTicket(
            Token: r.GetString(0),
            UserId: r.GetInt32(1),
            BookId: r.GetInt32(2),
            ToolName: r.IsDBNull(3) ? "" : r.GetString(3),
            ArgsJson: r.IsDBNull(4) ? "" : r.GetString(4),
            PreviewSummary: r.IsDBNull(5) ? "" : r.GetString(5),
            CreatedAtUtc: r.GetDateTime(6),
            ExpiresAtUtc: r.GetDateTime(7),
            Consumed: r.GetBoolean(8));
    }

    public void Put(McpConfirmationTicket t)
    {
        using var c = db.Source.OpenConnection();
        using var cmd = PgSql.Cmd(c,
            "insert into mgmt.mcp_confirmation_ticket (" + Cols + ") values ($1, $2, $3, $4, $5, $6, $7, $8, $9) " +
            "on conflict (token) do update set user_id = excluded.user_id, book_id = excluded.book_id, tool_name = excluded.tool_name, " +
            "args_json = excluded.args_json, preview_summary = excluded.preview_summary, created_at_utc = excluded.created_at_utc, " +
            "expires_at_utc = excluded.expires_at_utc, consumed = excluded.consumed",
            t.Token, t.UserId, t.BookId, t.ToolName, t.ArgsJson, t.PreviewSummary,
            DateTime.SpecifyKind(t.CreatedAtUtc, DateTimeKind.Utc), DateTime.SpecifyKind(t.ExpiresAtUtc, DateTimeKind.Utc), t.Consumed);
        cmd.ExecuteNonQuery();
    }

    public int RemoveExpired(DateTime nowUtc)
    {
        using var c = db.Source.OpenConnection();
        using var cmd = PgSql.Cmd(c, "delete from mgmt.mcp_confirmation_ticket where expires_at_utc < $1", DateTime.SpecifyKind(nowUtc, DateTimeKind.Utc));
        return cmd.ExecuteNonQuery();
    }
}
