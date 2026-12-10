using System.Linq.Expressions;
using Ledgerline.Domain.BcConfig;
using Ledgerline.Domain.GeneralLedger;
using Ledgerline.Domain.Reporting;
using Npgsql;

namespace Ledgerline.Infrastructure.Postgres;

/// Ledger snapshot (GlSnapshot) <-> the tables in the book schema.
/// One table per collection (see Sql/0001_book.sql); here each table is registered with which collection in the snapshot it corresponds to and which list property its child tables hang under.
/// Collect: snapshot -> rows; Build: rows -> snapshot. Neither direction touches business logic.
public sealed class BookTables
{
    readonly List<IBookTable> _roots = new();
    readonly List<string> _names = new();
    readonly PgCatalog _catalog;

    /// One row in the database of the parallel currency amount dictionary (slot -> amount).
    public sealed class SlotAmount
    {
        public int Slot { get; set; }
        public decimal Amount { get; set; }
    }

    /// All table names, parents first and children after.
    public IReadOnlyList<string> Names => _names;

    public PgTableInfo Info(string table) => _catalog[table];

    /// The mapping node of a list table (including its child table tree): the row tables of direct mode use it to read and write child rows.
    public BookList<T> Node<T>(string table) where T : class =>
        _roots.OfType<BookList<T>>().First(n => n.Name == table);

    /// The table names of a top-level table and all its descendant tables.
    public IEnumerable<string> TreeOf(string root) => _roots.First(r => r.Name == root).Names;

    public BookTables(PgCatalog catalog)
    {
        _catalog = catalog;
        Register();
        foreach (var r in _roots)
        {
            r.Seal(catalog);
            _names.AddRange(r.Names);
        }
    }

    // ---------------------------------------------------------------------------------------------
    // Read and write the whole snapshot
    // ---------------------------------------------------------------------------------------------

    public RowSet Collect(GlSnapshot snap)
    {
        var rows = new RowSet();
        foreach (var n in _names) rows.Of(n);
        foreach (var r in _roots) r.Collect(snap, rows);
        return rows;
    }

    public GlSnapshot Build(RowSet rows)
    {
        var snap = new GlSnapshot();
        foreach (var r in _roots) r.Apply(snap, rows);
        return snap;
    }

    /// Read all rows of all tables in a schema.
    public RowSet Read(NpgsqlConnection conn, string schema)
    {
        var rows = new RowSet();
        foreach (var n in _names)
        {
            var t = _catalog[n];
            rows[n] = PgRows.ReadAll(conn, schema, t, OrderBy(t));
        }
        return rows;
    }

    /// Read the tables in a transaction: tables for which skip returns true are not read (the caller already has their rows, such as the setup cache of direct mode).
    public RowSet Read(NpgsqlConnection conn, NpgsqlTransaction? tx, string schema, Func<string, bool>? skip)
    {
        var rows = new RowSet();
        foreach (var n in _names)
        {
            if (skip != null && skip(n)) continue;
            var t = _catalog[n];
            rows[n] = PgRows.ReadAll(conn, schema, t, OrderBy(t), tx);
        }
        return rows;
    }

    /// Lists are read back by pos (child tables by "parent key + pos"), so that the order is the same as when written.
    public static string? OrderBy(PgTableInfo t)
    {
        if (t.TryIndex("pos") == null) return null;
        var k = t.KeyColumns;
        return k.Length > 1 && k[^1] == "pos" ? string.Join(", ", k.Select(c => "\"" + c + "\"")) : "pos";
    }

    // ---------------------------------------------------------------------------------------------
    // Registration
    // ---------------------------------------------------------------------------------------------

    BookList<T> Top<T>(string table, Expression<Func<GlSnapshot, List<T>>> list) where T : class
    {
        var (get, set) = BookList<T>.Accessors(list);
        var node = new BookList<T>(table, s => get(s), (s, l) => set(s, l));
        _roots.Add(node);
        return node;
    }

    /// Table objects (documents, drafts, master data in M): copied into a List when read, and the whole table is replaced when written back.
    BookList<T> Top<T>(string table, Func<GlSnapshot, Ledgerline.Domain.Tables.IRowTable<T>> sel) where T : class
    {
        // Table objects of the database implementation (direct mode): the rows are in the database and the whole table is not read or written (they write themselves at Flush).
        var node = new BookList<T>(table, s => sel(s) is Ledgerline.Domain.Tables.IDbBacked ? new List<T>() : sel(s).ScanAll().ToList(),
            (s, l) => { if (sel(s) is not Ledgerline.Domain.Tables.IDbBacked) sel(s).ReplaceAll(l); });
        _roots.Add(node);
        return node;
    }

    void One<T>(string table, Expression<Func<GlSnapshot, T>> obj) where T : class
    {
        var (get, set) = BookList<T>.Accessors(obj);
        _roots.Add(new BookSingle<T>(table, s => get(s), (s, v) => set(s, v)));
    }

    void Register()
    {
        // 1. Setup (single row)
        _roots.Add(new SettingTable());
        One<CompanyInfo>("company_info", s => s.M.Company);
        One<InventorySettings>("inventory_settings", s => s.M.InvSetup);
        One<GlSetup>("gl_setup", s => s.M.GlSetup);
        One<SalesReceivablesSetup>("sales_setup", s => s.M.SalesSetup);
        One<PurchasesPayablesSetup>("purchase_setup", s => s.M.PurchaseSetup);
        One<VatSettings>("vat_settings", s => s.M.Vat);
        One<PrepaymentSetup>("prepayment_setup", s => s.M.Prepayment);

        // 2. Master data
        Top<Account>("account", s => s.M.Accounts);
        Top<GroupCode>("gen_bus_group", s => s.M.GenBusGroups);
        Top<GroupCode>("gen_prod_group", s => s.M.GenProdGroups);
        Top<GroupCode>("inv_group", s => s.M.InvGroups);
        Top<GroupCode>("source_code", s => s.M.SourceCodes);
        Top<GroupCode>("reason_code", s => s.M.ReasonCodes);
        Top<GroupCode>("vat_statement_template", s => s.M.VatStatementTemplates);
        Top<GroupCode>("shipment_method", s => s.M.ShipmentMethods);
        Top<GroupCode>("customer_price_group", s => s.M.CustomerPriceGroups);
        Top<GroupCode>("customer_disc_group", s => s.M.CustomerDiscGroups);
        Top<GroupCode>("responsibility_center", s => s.M.ResponsibilityCenters);
        Top<GroupCode>("language_code", s => s.M.Languages);
        Top<GroupCode>("country_code", s => s.M.Countries);
        Top<GroupCode>("service_zone", s => s.M.ServiceZones);
        Top<GroupCode>("doc_sending_profile", s => s.M.DocSendingProfiles);
        Top<GroupCode>("base_calendar", s => s.M.BaseCalendars);
        Top<ItemCategory>("item_category", s => s.M.Categories);
        Top<Location>("location", s => s.M.Locations);
        Top<Item>("item", s => s.M.Items);
        Top<ItemCharge>("item_charge", s => s.M.ItemCharges);
        Top<ItemTemplate>("item_template", s => s.M.Templates);

        var contact = Top<Contact>("contact", s => s.M.Contacts);
        contact.Kid<PartyPerson>("contact_person", c => c.People, "contact_id");
        contact.Kid<PartyDimRule>("contact_dim_rule", c => c.DimRules, "contact_id");
        // Customer side, vendor side: pos 0 = customer, 1 = vendor
        var side = contact.KidOf<PartySide>("contact_side", "Cust",
            c => new List<PartySide> { c.Cust, c.Vend },
            (c, l) => { c.Cust = l[0]; if (l.Count > 1) c.Vend = l[1]; }, "contact_id");
        contact.AlsoSkip("Vend");
        side.Kid<PartyAddress>("contact_address", p => p.Addresses, "contact_id", "side_pos");
        side.Kid<PartyBankAccount>("contact_bank_account", p => p.BankAccounts, "contact_id", "side_pos");

        Top<GeneralSetup>("general_setup", s => s.M.GeneralSetups);
        Top<InventorySetup>("inventory_setup", s => s.M.InventorySetups);
        Top<Tax>("tax", s => s.M.Taxes).Kid<TaxRep>("tax_rep", t => t.Repartition, "tax_id");
        Top<FiscalPosition>("fiscal_position", s => s.M.FiscalPositions)
            .Kid<FiscalPositionTaxMap>("fiscal_position_tax_map", f => f.TaxMaps, "fiscal_position_id");
        Top<PartyGroup>("customer_group", s => s.M.CustomerGroups);
        Top<PartyGroup>("vendor_group", s => s.M.VendorGroups);
        Top<PartyGroup>("bank_group", s => s.M.BankGroups);
        Top<BankAccount>("bank_account", s => s.M.BankAccounts);
        Top<Currency>("currency", s => s.M.Currencies);
        Top<ExchRate>("exch_rate", s => s.M.ExchRates);
        Top<PaymentTerms>("payment_terms", s => s.M.PaymentTermsList);
        Top<ReminderTerms>("reminder_terms", s => s.M.ReminderTermsList)
            .Kid<ReminderLevel>("reminder_level", r => r.Levels, "reminder_terms_id");
        Top<FinChargeTerms>("fin_charge_terms", s => s.M.FinChargeTermsList);
        Top<ChangeLogEntry>("change_log", s => s.M.ChangeLog);
        Top<TimeRegisterEntry>("time_register", s => s.M.TimeRegister);
        Top<VatStatementName>("vat_statement_name", s => s.M.VatStatementNames);
        Top<VatStatementLine>("vat_statement_line", s => s.M.VatStatementLines);
        Top<Salesperson>("salesperson", s => s.M.Salespeople);
        Top<PaymentMethod>("payment_method", s => s.M.PaymentMethods);
        Top<ShippingAgent>("shipping_agent", s => s.M.ShippingAgents)
            .Kid<AgentService>("agent_service", a => a.Services, "shipping_agent_id");
        Top<ParallelCurrency>("parallel_currency", s => s.M.ParallelCurrencies);
        Top<DeferralTemplate>("deferral_template", s => s.M.DeferralTemplates);
        _roots.Add(new AccountDeferralTable());
        Top<DeferralSchedule>("deferral_schedule", s => s.M.DeferralSchedules)
            .Kid<DeferralPeriod>("deferral_schedule_period", d => d.Periods, "schedule_id");

        // 3. Financial report definitions, saved views
        Top<FrRowDef>("fin_row_def", s => s.M.FinRowDefs).Kid<FrRowLine>("fin_row_line", d => d.Lines, "row_def_name");
        Top<FrColDef>("fin_col_def", s => s.M.FinColDefs).Kid<FrColLine>("fin_col_line", d => d.Lines, "col_def_name");
        Top<FinancialReport>("fin_report", s => s.M.FinReports);
        Top<SavedView>("saved_view", s => s.Views);
        Top<SavedAnalysis>("saved_analysis", s => s.Analyses);
        _roots.Add(new ColumnPrefTable());
        _roots.Add(new IntDictTable<AccInfo>("acc_info", "account_id", s => s.Info, (s, d) => s.Info = d));
        _roots.Add(new DimTable("item_dim", "item_id", s => s.ItemDims, (s, d) => s.ItemDims = d));
        _roots.Add(new DimTable("contact_dim", "contact_id", s => s.ContactDims, (s, d) => s.ContactDims = d));
        Top<BudgetEntry>("budget_entry", s => s.Budget);

        // 4. Documents and their lines
        var doc = Top<GlDoc>("gl_doc", s => s.Docs);
        doc.Kid<GlLine>("gl_line", d => d.Lines, "doc_id")
           .Kid<ChargeAssign>("gl_line_charge_assign", l => l.Assign, "doc_id", "line_pos");

        // 5. Entries and registers
        var entry = Top<GlEntry>("gl_entry", s => s.Entries);
        entry.KidOf<SlotAmount>("gl_entry_parallel", "Parallel", ParallelOut, (e, l) => e.Parallel = ParallelIn(l), "entry_no");
        Top<GlRegister>("gl_register", s => s.Registers);
        Top<Ile>("ile", s => s.Iles);
        Top<ValueEntry>("value_entry", s => s.Values);
        Top<VatEntry>("vat_entry", s => s.VatEntries);
        Top<VatReturnPeriod>("vat_return_period", s => s.VatPeriods);
        Top<VatReturn>("vat_return", s => s.VatReturns).Kid<VatReturnLine>("vat_return_line", r => r.Lines, "return_no");
        Top<WhtEntry>("wht_entry", s => s.WhtEntries);
        Top<CvEntry>("cv_entry", s => s.CvEntries);
        var dtl = Top<DtlEntry>("dtl_entry", s => s.DtlEntries);
        dtl.KidOf<SlotAmount>("dtl_entry_parallel", "Parallel", ParallelOut, (e, l) => e.Parallel = ParallelIn(l), "side", "entry_no");
        Top<BankEntry>("bank_entry", s => s.BankEntries);
        Top<BankRec>("bank_rec", s => s.BankRecs).Kid<BankRecLine>("bank_rec_line", r => r.Lines, "rec_pos");
        Top<ReminderDoc>("reminder_doc", s => s.Reminders).Kid<ReminderLine>("reminder_line", r => r.Lines, "reminder_no");
        Top<ReminderDoc>("fin_charge_memo", s => s.FinChargeMemos).Kid<ReminderLine>("fin_charge_memo_line", r => r.Lines, "memo_no");
        Top<ExchAdjRegister>("exch_adj_register", s => s.ExchAdjRegisters);

        // 6. Business documents and drafts
        Top<ApplicationDoc>("application_doc", s => s.M.ApplicationDocs)
            .Kid<ApplicationDocLine>("application_doc_line", d => d.Lines, "doc_id");
        Top<PaymentDoc>("payment_doc", s => s.M.PaymentDocs)
            .Kid<PaymentLine>("payment_line", d => d.Lines, "doc_id")
            .Kid<PaymentApply>("payment_line_apply", l => l.Applies, "doc_id", "line_pos");
        Top<BankTransferDoc>("bank_transfer_doc", s => s.M.TransferDocs);
        Top<VoucherDoc>("voucher_doc", s => s.M.Vouchers)
            .Kid<VoucherLine>("voucher_line", d => d.Lines, "doc_id")
            .Kid<VoucherAlloc>("voucher_alloc", l => l.Allocations, "doc_id", "line_pos");
        Top<InvDoc>("inv_doc", s => s.M.InvDocs).Kid<InvDocLine>("inv_doc_line", d => d.Lines, "doc_id");
        Top<TransferDoc>("warehouse_transfer", s => s.M.Transfers)
            .Kid<TransferLine>("warehouse_transfer_line", d => d.Lines, "transfer_id");
        Top<RevalDraft>("reval_draft", s => s.M.RevalDrafts).Kid<RevalDraftLine>("reval_draft_line", d => d.Lines, "draft_id");
        Top<PhysCount>("phys_count", s => s.M.PhysCounts).Kid<PhysCountLine>("phys_count_line", d => d.Lines, "count_id");
        Top<Bom>("bom", s => s.M.Boms).Kid<BomLine>("bom_line", d => d.Lines, "bom_id");
        Top<AssemblyRecord>("assembly_record", s => s.M.Assemblies);
        Top<ItemPlanning>("item_planning", s => s.M.Plannings);
        Top<InvoiceDraft>("invoice_draft", s => s.M.InvoiceDrafts)
            .Kid<InvoiceDraftLine>("invoice_draft_line", d => d.Lines, "draft_id")
            .Kid<AssignReq>("invoice_draft_assign_req", l => l.Assignments, "draft_id", "line_pos");
        Top<NoteDraft>("note_draft", s => s.M.NoteDrafts).Kid<NoteDraftLine>("note_draft_line", d => d.Lines, "draft_id");
        Top<ReturnOrder>("return_order", s => s.M.ReturnOrders)
            .Kid<ReturnOrderLine>("return_order_line", d => d.Lines, "order_id")
            .Kid<ReturnFulfillmentRef>("return_fulfillment_ref", l => l.ReceiptsOrShipments, "order_id", "line_pos");
        var order = Top<TradeOrder>("trade_order", s => s.M.Orders);
        var orderLine = order.Kid<OrderLine>("order_line", d => d.Lines, "order_id");
        orderLine.Kid<OrderReceipt>("order_receipt", l => l.Receipts, "order_id", "line_pos");
        orderLine.Kid<OrderShipment>("order_shipment", l => l.Shipments, "order_id", "line_pos");
        Top<PriceLine>("price_line", s => s.M.PriceLines);
    }

    // The two directions of Dictionary<int,decimal>. The Parallel property types of GlEntry and DtlEntry are the same but there is no common interface, so each has its own accessor.
    static IList<SlotAmount>? ParallelOut(GlEntry e) => ToSlots(e.Parallel);
    static IList<SlotAmount>? ParallelOut(DtlEntry e) => ToSlots(e.Parallel);

    static IList<SlotAmount>? ToSlots(Dictionary<int, decimal>? d) =>
        d?.Select(kv => new SlotAmount { Slot = kv.Key, Amount = kv.Value }).ToList();

    static Dictionary<int, decimal> ParallelIn(List<SlotAmount> l) => l.ToDictionary(x => x.Slot, x => x.Amount);

    // ---------------------------------------------------------------------------------------------
    // A few tables that are not "one list, one table"
    // ---------------------------------------------------------------------------------------------

    /// book_setting: the scalars on the snapshot and the scalars on BcMaster put together into one row.
    sealed class SettingTable : IBookTable
    {
        PgTableInfo _info = null!;
        PgMap<GlSnapshot> _snap = null!;
        PgMap<BcMaster> _master = null!;

        public string Name => "book_setting";
        public IEnumerable<string> Names => [Name];

        public void Seal(PgCatalog catalog)
        {
            _info = catalog[Name];
            _snap = new PgMap<GlSnapshot>(_info, only: [nameof(GlSnapshot.Format), nameof(GlSnapshot.AllowFrom), nameof(GlSnapshot.AllowTo),
                nameof(GlSnapshot.ClosedMonths), nameof(GlSnapshot.ShowReversed), nameof(GlSnapshot.CorrectionDefault), nameof(GlSnapshot.Notes)]);
            _master = new PgMap<BcMaster>(_info, only: [nameof(BcMaster.NextIdValue), nameof(BcMaster.PaymentTolerancePct),
                nameof(BcMaster.MaxPaymentTolerance), nameof(BcMaster.SetupsWritten), nameof(BcMaster.Clock), nameof(BcMaster.ModulesOff),
                nameof(BcMaster.ModuleFeaturesOff), nameof(BcMaster.InvFeaturesOff), nameof(BcMaster.TradeFeaturesOff),
                nameof(BcMaster.DeferralAllowFrom), nameof(BcMaster.DeferralAllowTo)]);
        }

        public void Collect(GlSnapshot s, RowSet rows)
        {
            var row = _info.NewRow();
            row[_info.Index("id")] = (short)1;
            _snap.FillRow(s, row);
            _master.FillRow(s.M, row);
            rows.Of(Name).Add(row);
        }

        public void Apply(GlSnapshot s, RowSet rows)
        {
            var list = rows.Of(Name);
            if (list.Count == 0) return;
            _snap.Apply(list[0], s);
            _master.Apply(list[0], s.M);
        }
    }

    /// One table for a Dictionary&lt;int, class&gt;: one column for the key and one column for each property of the class.
    sealed class IntDictTable<TV> : IBookTable where TV : class
    {
        readonly string _keyCol;
        readonly Func<GlSnapshot, Dictionary<int, TV>> _get;
        readonly Action<GlSnapshot, Dictionary<int, TV>> _set;
        PgTableInfo _info = null!;
        PgMap<TV> _map = null!;
        int _key, _pos;

        public IntDictTable(string name, string keyCol, Func<GlSnapshot, Dictionary<int, TV>> get, Action<GlSnapshot, Dictionary<int, TV>> set)
        {
            Name = name;
            _keyCol = keyCol;
            _get = get;
            _set = set;
        }

        public string Name { get; }
        public IEnumerable<string> Names => [Name];

        public void Seal(PgCatalog catalog)
        {
            _info = catalog[Name];
            _map = new PgMap<TV>(_info);
            _key = _info.Index(_keyCol);
            _pos = _info.Index("pos");
        }

        public void Collect(GlSnapshot s, RowSet rows)
        {
            var list = rows.Of(Name);
            var i = 0;
            foreach (var (k, v) in _get(s))
            {
                var row = _map.ToRow(v);
                row[_key] = k;
                row[_pos] = i++;
                list.Add(row);
            }
        }

        public void Apply(GlSnapshot s, RowSet rows)
        {
            var d = new Dictionary<int, TV>();
            foreach (var row in rows.Of(Name)) d[(int)row[_key]!] = _map.FromRow(row);
            _set(s, d);
        }
    }

    /// Default dimensions of items / parties: key -> (department, project).
    sealed class DimTable : IBookTable
    {
        readonly string _keyCol;
        readonly Func<GlSnapshot, Dictionary<int, DimPair>> _get;
        readonly Action<GlSnapshot, Dictionary<int, DimPair>> _set;
        PgTableInfo _info = null!;
        int _key, _pos, _dept, _project;

        public DimTable(string name, string keyCol, Func<GlSnapshot, Dictionary<int, DimPair>> get, Action<GlSnapshot, Dictionary<int, DimPair>> set)
        {
            Name = name;
            _keyCol = keyCol;
            _get = get;
            _set = set;
        }

        public string Name { get; }
        public IEnumerable<string> Names => [Name];

        public void Seal(PgCatalog catalog)
        {
            _info = catalog[Name];
            _key = _info.Index(_keyCol);
            _pos = _info.Index("pos");
            _dept = _info.Index("dept");
            _project = _info.Index("project");
        }

        public void Collect(GlSnapshot s, RowSet rows)
        {
            var list = rows.Of(Name);
            var i = 0;
            foreach (var (k, v) in _get(s))
            {
                var row = _info.NewRow();
                row[_key] = k;
                row[_pos] = i++;
                row[_dept] = v.Dept;
                row[_project] = v.Project;
                list.Add(row);
            }
        }

        public void Apply(GlSnapshot s, RowSet rows)
        {
            var d = new Dictionary<int, DimPair>();
            foreach (var row in rows.Of(Name)) d[(int)row[_key]!] = new DimPair((string?)row[_dept], (string?)row[_project]);
            _set(s, d);
        }
    }

    /// The default deferral template of accounts: account system id -> template code.
    sealed class AccountDeferralTable : IBookTable
    {
        PgTableInfo _info = null!;
        int _account, _pos, _code;

        public string Name => "account_deferral";
        public IEnumerable<string> Names => [Name];

        public void Seal(PgCatalog catalog)
        {
            _info = catalog[Name];
            _account = _info.Index("account_id");
            _pos = _info.Index("pos");
            _code = _info.Index("template_code");
        }

        public void Collect(GlSnapshot s, RowSet rows)
        {
            var list = rows.Of(Name);
            var i = 0;
            foreach (var (account, code) in s.M.AccountDeferrals)
            {
                var row = _info.NewRow();
                row[_account] = account;
                row[_pos] = i++;
                row[_code] = code;
                list.Add(row);
            }
        }

        public void Apply(GlSnapshot s, RowSet rows)
        {
            var d = new Dictionary<int, string>();
            foreach (var row in rows.Of(Name)) d[(int)row[_account]!] = (string)row[_code]!;
            s.M.AccountDeferrals = d;
        }
    }

    /// Which columns each page shows: page -> list of column names.
    sealed class ColumnPrefTable : IBookTable
    {
        PgTableInfo _info = null!;
        int _page, _pos, _cols;

        public string Name => "column_pref";
        public IEnumerable<string> Names => [Name];

        public void Seal(PgCatalog catalog)
        {
            _info = catalog[Name];
            _page = _info.Index("page");
            _pos = _info.Index("pos");
            _cols = _info.Index("columns");
        }

        public void Collect(GlSnapshot s, RowSet rows)
        {
            var list = rows.Of(Name);
            var i = 0;
            foreach (var (page, cols) in s.ColumnPrefs)
            {
                var row = _info.NewRow();
                row[_page] = page;
                row[_pos] = i++;
                row[_cols] = cols?.ToArray();
                list.Add(row);
            }
        }

        public void Apply(GlSnapshot s, RowSet rows)
        {
            var d = new Dictionary<string, List<string>>();
            foreach (var row in rows.Of(Name)) d[(string)row[_page]!] = ((string[]?)row[_cols])?.ToList() ?? new();
            s.ColumnPrefs = d;
        }
    }
}
