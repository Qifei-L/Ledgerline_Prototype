using Ledgerline.Domain.GeneralLedger;
using Ledgerline.Domain.Tables;
using Npgsql;

namespace Ledgerline.Infrastructure.Postgres;

// The database implementation (direct mode) of the big ledger entry tables. One indexed SQL statement per query shape; see the comments of each table and the indexes in 0001_book.sql.

/// Posting register (gl_register, primary key no).
public sealed class PgRegisterTable(PgOpContext ctx) : PgAppendTable<GlRegister>(ctx, "gl_register", r => r.No), IRegisterTable
{
    public GlRegister Get(int no) => GetOrThrow(no);

    /// where source_code = $1 order by no (index gl_register_source_ix).
    public IReadOnlyList<GlRegister> OfSource(string sourceCode) =>
        Query("where source_code = @c", null, ("c", sourceCode));
}

/// Exchange rate adjustment register (exch_adj_register, primary key no).
public sealed class PgExchAdjTable(PgOpContext ctx) : PgAppendTable<ExchAdjRegister>(ctx, "exch_adj_register", r => r.No), IExchAdjTable
{
    public IReadOnlyList<ExchAdjRegister> OfEndDate(DateTime endDate) => Query("where end_date = @d", null, ("d", endDate));
    public bool AnyOnEndDate(DateTime endDate) => Exists("where end_date = @d", ("d", endDate));
    public int RunCount(DateTime endDate) => ScalarInt($"select count(distinct register_no) from {Table} where end_date = @d", ("d", endDate));

    public decimal LastAdjustedAmount(DateTime endDate, int slot, string accountType, string group, string currency, int accountId) =>
        QueryOne("where end_date = @d and slot = @s and account_type = any(@t) and \"group\" = @g and currency = @c and account_id = @a", "no desc",
            ("d", endDate), ("s", slot), ("t", L.Forms(accountType)), ("g", group), ("c", currency), ("a", accountId))?.AdjustedAmount ?? 0;
}

/// Withholding entry (wht_entry, primary key no).
public sealed class PgWhtTable(PgOpContext ctx) : PgAppendTable<WhtEntry>(ctx, "wht_entry", r => r.No), IWhtTable
{
    public IReadOnlyList<WhtEntry> OfDocNo(string docNo) => Query("where doc_no = @n", null, ("n", docNo));
    public IReadOnlyList<WhtEntry> OfInvoice(string invoiceNo, int taxId, int repIndex) =>
        Query("where invoice_no = @i and tax_id = @t and rep_index = @r", null, ("i", invoiceNo), ("t", taxId), ("r", repIndex));
    public IReadOnlyList<WhtEntry> OfTransactions(HashSet<int> transactionNos) =>
        Query("where transaction_no = any(@t)", null, ("t", transactionNos.ToArray()));
    public WhtEntry? LastOfTransaction(int transactionNo, int taxId) =>
        QueryOne("where transaction_no = @n and tax_id = @t", "no desc", ("n", transactionNo), ("t", taxId));
    public IReadOnlyList<WhtEntry> Between(DateTime from, DateTime to, string? form = null) =>
        string.IsNullOrEmpty(form)
            ? Query("where date >= @f and date <= @t", null, ("f", from), ("t", to))
            : Query("where date >= @f and date <= @t and return_form = @r", null, ("f", from), ("t", to), ("r", form));
    public int PurchaseCertificateCount(string returnForm, int year, int month) =>
        ScalarInt($"select count(distinct coalesce(certificate_no, '')) from {Table} where type = @ty and return_form = @r and extract(year from date) = @y and extract(month from date) = @m",
            ("ty", Db("type", WhtEntryType.Purchase)), ("r", returnForm), ("y", year), ("m", month));
    public int CountOfTax(int taxId) => ScalarInt($"select count(*) from {Table} where tax_id = @t", ("t", taxId));
    public DateTime? MaxDate() => Scalar($"select max(date) from {Table}") is { } d ? Convert.ToDateTime(d) : null;
}

/// VAT entry (vat_entry, primary key no).
public sealed class PgVatTable(PgOpContext ctx) : PgAppendTable<VatEntry>(ctx, "vat_entry", r => r.No), IVatTable
{
    public VatEntry Get(int no) => GetOrThrow(no);
    public IReadOnlyList<VatEntry> OfDoc(int docId, string docNo) => Query("where doc_id = @i and doc_no = @n", null, ("i", docId), ("n", docNo));
    public IReadOnlyList<VatEntry> OfDocNo(string docNo) => Query("where doc_no = @n", null, ("n", docNo));
    public int CountOfDocNo(string docNo, DateTime? postingDate = null) =>
        postingDate == null
            ? ScalarInt($"select count(*) from {Table} where doc_no = @n", ("n", docNo))
            : ScalarInt($"select count(*) from {Table} where doc_no = @n and posting_date = @d", ("n", docNo), ("d", postingDate.Value));
    public IReadOnlyList<VatEntry> OfTransaction(int transactionNo) => Query("where transaction_no = @t", null, ("t", transactionNo));
    public IReadOnlyList<VatEntry> OfTransactions(HashSet<int> transactionNos) =>
        Query("where transaction_no = any(@t)", null, ("t", transactionNos.ToArray()));
    public IReadOnlyList<VatEntry> OfCvApplication(int applicationNo) => Query("where cv_application_no = @a", null, ("a", applicationNo));
    public IReadOnlyList<VatEntry> ClosedBy(int no) => Query("where closed_by_no = @n and no <> @n", null, ("n", no));
    public IReadOnlyList<VatEntry> VatDateBetween(DateTime? from, DateTime? to)
    {
        var where = new List<string>();
        var args = new List<(string, object?)>();
        if (from != null) { where.Add("vat_date >= @f"); args.Add(("f", from.Value)); }
        if (to != null) { where.Add("vat_date <= @t"); args.Add(("t", to.Value)); }
        return Query(where.Count == 0 ? "" : "where " + string.Join(" and ", where), null, args.ToArray());
    }
    public int CountOfTax(int taxId) => ScalarInt($"select count(*) from {Table} where tax_id = @t", ("t", taxId));
}

/// Bank ledger entry (bank_entry, primary key no).
public sealed class PgBankEntryTable(PgOpContext ctx) : PgAppendTable<BankEntry>(ctx, "bank_entry", r => r.No), IBankEntryTable
{
    public BankEntry Get(int no) => GetOrThrow(no);
    public IReadOnlyList<BankEntry> OfAccount(int bankAccountId) => Query("where bank_account_id = @a", null, ("a", bankAccountId));
    public bool AnyOnAccount(int bankAccountId) => Exists("where bank_account_id = @a", ("a", bankAccountId));
    public IReadOnlyList<BankEntry> OfDocNo(string docNo) => Query("where doc_no = @n", null, ("n", docNo));
    public IReadOnlyList<BankEntry> OfTransactions(HashSet<int> transactionNos) =>
        Query("where transaction_no = any(@t)", null, ("t", transactionNos.ToArray()));
    public IReadOnlyList<BankEntry> Filter(int? bankAccountId, bool? open, DateTime? from, DateTime? to, string? docNo, DateTime? docDate)
    {
        var c = new Conds();
        if (bankAccountId != null) c.Add("bank_account_id = @@", bankAccountId.Value);
        if (open != null) c.Add("open = @@", open.Value);
        if (from != null) c.Add("date >= @@", from.Value);
        if (to != null) c.Add("date <= @@", to.Value);
        if (docNo != null) c.Add("doc_no = @@", docNo);
        if (docDate != null) c.Add("date = @@", docDate.Value);
        return Query(c.Where, null, c.Args);
    }
    public decimal Balance(int bankAccountId, DateTime? asOf = null) => Sum("amount", bankAccountId, asOf);
    public decimal BalanceLcy(int bankAccountId, DateTime? asOf = null) => Sum("amount_lcy", bankAccountId, asOf);
    decimal Sum(string column, int bankAccountId, DateTime? asOf) =>
        asOf == null
            ? ScalarDecimal($"select coalesce(sum({column}), 0) from {Table} where bank_account_id = @a", ("a", bankAccountId))
            : ScalarDecimal($"select coalesce(sum({column}), 0) from {Table} where bank_account_id = @a and date <= @d", ("a", bankAccountId), ("d", asOf.Value));
    public decimal CashBalanceLcy() => ScalarDecimal($"select coalesce(sum(amount_lcy), 0) from {Table} where not coalesce(reversed, false)");
}

/// How the where condition is built: only the conditions that were given a value are added.
sealed class Conds
{
    readonly List<string> _where = new();
    readonly List<(string, object?)> _args = new();
    int _n;

    public Conds Add(string sql, object? value)
    {
        var p = "p" + _n++;
        _where.Add(sql.Replace("@@", "@" + p));
        _args.Add((p, value));
        return this;
    }

    public Conds Raw(string sql)
    {
        _where.Add(sql);
        return this;
    }

    public string Where => _where.Count == 0 ? "" : "where " + string.Join(" and ", _where);
    public (string, object?)[] Args => _args.ToArray();
}

/// Item ledger (ile, primary key no). Indexes: ile_item_ix (item_id, date), ile_doc_ix (doc_id), ile_docno_ix, ile_apply_ix, ile_loc_ix.
public sealed class PgIleTable(PgOpContext ctx) : PgAppendTable<Ile>(ctx, "ile", r => r.No), IIleTable
{
    public Ile Get(int no) => GetOrThrow(no);
    public IReadOnlyList<Ile> OfDoc(int docId) => Query("where doc_id = @d", null, ("d", docId));
    public IReadOnlyList<Ile> OfDocNo(string docNo) => Query("where doc_no = @n", null, ("n", docNo));
    public bool AnyOfDoc(int docId) => Exists("where doc_id = @d", ("d", docId));
    public bool AnyInboundOfDoc(int docId) => Exists("where doc_id = @d and qty > 0", ("d", docId));
    public int CountOfDocNo(string docNo, DateTime? date = null)
    {
        var c = new Conds().Add("doc_no = @@", docNo);
        if (date != null) c.Add("date = @@", date.Value);
        return ScalarInt($"select count(*) from {Table} {c.Where}", c.Args);
    }
    public bool AnyOfItem(int itemId) => Exists("where item_id = @i", ("i", itemId));
    public IReadOnlyList<Ile> WithSources() => Query("where source_ile_nos is not null and cardinality(source_ile_nos) > 0");
    public IReadOnlyList<int> ItemIds() => Ints($"select distinct item_id from {Table} order by item_id");
    public IReadOnlyList<Ile> AppliedFrom(int srcIleNo) => Query("where apply_from_ile = @s", null, ("s", srcIleNo));
    public IReadOnlyList<Ile> OfItem(int itemId, DateTime? from = null, DateTime? to = null)
    {
        var c = new Conds().Add("item_id = @@", itemId);
        if (from != null) c.Add("date >= @@", from.Value);
        if (to != null) c.Add("date <= @@", to.Value);
        return Query(c.Where, null, c.Args);
    }
    public decimal QtyOfItemBefore(int itemId, DateTime from) =>
        ScalarDecimal($"select coalesce(sum(qty), 0) from {Table} where item_id = @i and date < @d", ("i", itemId), ("d", from));
    public IReadOnlyList<Ile> UpTo(DateTime asOf) => Query("where date <= @d", null, ("d", asOf));
    public IReadOnlyList<Ile> AtLocation(int locationId, DateTime asOf) => Query("where location_id = @l and date <= @d", null, ("l", locationId), ("d", asOf));
    public IReadOnlyList<Ile> Filter(IleQuery f)
    {
        var c = new Conds();
        if (f.DocNo != null) c.Add("doc_no = @@", f.DocNo);
        if (f.ItemId != null) c.Add("item_id = @@", f.ItemId.Value);
        if (f.LocationId != null) c.Add("location_id = @@", f.LocationId.Value);
        if (f.From != null) c.Add("date >= @@", f.From.Value);
        if (f.To != null) c.Add("date <= @@", f.To.Value);
        return Query(c.Where, null, c.Args);
    }
    public IReadOnlyList<Ile> Inbound() => Query("where qty > 0");
    public IReadOnlyList<Ile> FromOrigin(IleOrigin origin, DateTime asOf) => origin switch
    {
        IleOrigin.Receipt => Query("where coalesce(from_receipt, false) and qty > 0 and date <= @d", null, ("d", asOf)),
        IleOrigin.Shipment => Query("where coalesce(from_shipment, false) and qty < 0 and date <= @d", null, ("d", asOf)),
        IleOrigin.ReturnReceipt => Query("where coalesce(from_return_receipt, false) and qty > 0 and date <= @d", null, ("d", asOf)),
        _ => Query("where coalesce(from_return_shipment, false) and qty < 0 and date <= @d", null, ("d", asOf)),
    };
    public IReadOnlyList<Ile> WithFixedAmount(string? docNo = null) =>
        docNo == null ? Query("where fixed_amount is not null and qty > 0")
                      : Query("where fixed_amount is not null and qty > 0 and doc_no = @n", null, ("n", docNo));
    public decimal Qty(int itemId, int? locationId = null, string? lotNo = null, string? serialNo = null)
    {
        var c = new Conds().Add("item_id = @@", itemId);
        if (locationId != null) c.Add("location_id = @@", locationId.Value);
        if (lotNo != null) c.Add("lot_no = @@", lotNo);
        if (serialNo != null) c.Add("serial_no = @@", serialNo);
        return ScalarDecimal($"select coalesce(sum(qty), 0) from {Table} {c.Where}", c.Args);
    }
    public Dictionary<int, decimal> QtyByItem(int? locationId = null)
    {
        var c = new Conds();
        if (locationId != null) c.Add("location_id = @@", locationId.Value);
        return Pairs<int, decimal>($"select item_id, sum(qty) from {Table} {c.Where} group by item_id order by min(no)", c.Args)
            .ToDictionary(x => x.Item1, x => x.Item2);
    }
    public Dictionary<(int Item, int Location), decimal> QtyByItemLocation() =>
        Triples($"select item_id, location_id, sum(qty) from {Table} group by item_id, location_id order by min(no)")
            .ToDictionary(x => (x.Item1, x.Item2), x => x.Item3);
    public List<(int Location, int Item, decimal Qty)> NonZeroStock() =>
        Triples($"select location_id, item_id, sum(qty) from {Table} group by location_id, item_id having sum(qty) <> 0 order by min(no)");
    public List<int> AccrualAccounts(bool receiptOnly) =>
        Ints($"select accrual_account_id from {Table} where accrual_account_id <> 0 {(receiptOnly ? "and coalesce(from_receipt, false)" : "")} group by accrual_account_id order by min(no)");
    public List<int> InterimAccounts() => Ints($"select interim_account_id from {Table} group by interim_account_id order by min(no)");
}

/// Value entry (value_entry, primary key no). Indexes: value_entry_ile_ix, value_entry_item_ix, value_entry_docno_ix, value_entry_charge_ix.
public sealed class PgValueTable(PgOpContext ctx) : PgAppendTable<ValueEntry>(ctx, "value_entry", r => r.No), IValueTable
{
    public ValueEntry Get(int no) => GetOrThrow(no);
    public IReadOnlyList<ValueEntry> OfIle(int ileNo) => Query("where ile_no = @i", null, ("i", ileNo));
    public IReadOnlyList<ValueEntry> OfIlesOrDoc(HashSet<int> ileNos, string docNo) =>
        Query("where ile_no = any(@i) or doc_no = @d", null, ("i", ileNos.ToArray()), ("d", docNo));
    public IReadOnlyList<ValueEntry> OfDocNo(string docNo) => Query("where doc_no = @d", null, ("d", docNo));
    public IReadOnlyList<ValueEntry> OfDocNos(ICollection<string> docNos) => Query("where doc_no = any(@d)", null, ("d", docNos.ToArray()));
    public IReadOnlyList<ValueEntry> Revaluations(ICollection<int>? itemIds, DateTime? upTo)
    {
        var c = new Conds().Add("entry_type = @@", Db("entry_type", ValueEntryType.Revaluation));
        if (upTo != null) c.Add("date <= @@", upTo.Value);
        if (itemIds != null) c.Add("item_id = any(@@)", itemIds.ToArray());
        return Query(c.Where, null, c.Args);
    }
    public IReadOnlyList<ValueEntry> OfItem(int itemId, DateTime? from = null, DateTime? to = null)
    {
        var c = new Conds().Add("item_id = @@", itemId);
        if (from != null) c.Add("date >= @@", from.Value);
        if (to != null) c.Add("date <= @@", to.Value);
        return Query(c.Where, null, c.Args);
    }
    public IReadOnlyList<ValueEntry> UpTo(DateTime asOf) => Query("where date <= @d", null, ("d", asOf));
    public IReadOnlyList<ValueEntry> UpToValuation(DateTime asOf) => Query("where valuation_date <= @d", null, ("d", asOf));
    public IReadOnlyList<ValueEntry> Between(DateTime from, DateTime to) => Query("where date >= @f and date <= @t", null, ("f", from), ("t", to));
    public IReadOnlyList<ValueEntry> Charged(DateTime? from, DateTime? to)
    {
        var c = new Conds().Raw("charge_no is not null").Raw("not coalesce(is_adjustment, false)");
        if (from != null) c.Add("date >= @@", from.Value);
        if (to != null) c.Add("date <= @@", to.Value);
        return Query(c.Where, null, c.Args);
    }
    public bool AnyOfCharge(string chargeNo) => Exists("where charge_no = @c", ("c", chargeNo));
    public IReadOnlyList<ValueEntry> Adjustments(int? itemId)
    {
        var c = new Conds().Raw("coalesce(is_adjustment, false)");
        if (itemId != null) c.Add("item_id = @@", itemId.Value);
        return Query(c.Where, null, c.Args);
    }
    public IReadOnlyList<ValueEntry> Filter(HashSet<int>? ileNos, string? orDocNo, int? itemId, string? chargeNo, DateTime? from, DateTime? to)
    {
        var c = new Conds();
        if (ileNos != null)
        {
            if (orDocNo != null) { c.Add("(ile_no = any(@@) or doc_no = @@)", ileNos.ToArray()); }
            else c.Add("ile_no = any(@@)", ileNos.ToArray());
        }
        if (itemId != null) c.Add("item_id = @@", itemId.Value);
        if (chargeNo != null) c.Add("charge_no = @@", chargeNo);
        if (from != null) c.Add("date >= @@", from.Value);
        if (to != null) c.Add("date <= @@", to.Value);
        var args = c.Args.ToList();
        var where = c.Where;
        if (ileNos != null && orDocNo != null)
        {
            // The second placeholder in (ile_no = any(p0) or doc_no = @@) is given its value separately
            where = where.Replace("doc_no = @p0)", "doc_no = @pdoc)");
            args.Add(("pdoc", orDocNo));
        }
        return Query(where, null, args.ToArray());
    }
    public ValueEntry? FirstDirectWithQty(int itemId) =>
        QueryOne("where item_id = @i and entry_type = @t and ile_qty > 0", "no", ("i", itemId), ("t", Db("entry_type", ValueEntryType.DirectCost)));
    public (Dictionary<int, decimal> Cost, Dictionary<int, decimal> Expected, Dictionary<int, decimal> Invoiced) SumsByIle(ICollection<int> ileNos)
    {
        var l = ileNos.ToArray();
        // The order in which keys appear, and "a key exists if one is not 0 (the total may be 0)", are both the same as the in-memory implementation.
        var a = IntDecDec($"select ile_no, coalesce(sum(amount), 0), 0 from {Table} where ile_no = any(@l) group by ile_no order by min(no)", ("l", l));
        var b = IntDecDec($"select ile_no, coalesce(sum(expected_amount), 0), 0 from {Table} where ile_no = any(@l) and coalesce(expected_amount, 0) <> 0 group by ile_no order by min(no)", ("l", l));
        var d = IntDecDec($"select ile_no, coalesce(sum(invoiced_qty), 0), 0 from {Table} where ile_no = any(@l) and coalesce(invoiced_qty, 0) <> 0 group by ile_no order by min(no)", ("l", l));
        return (a.ToDictionary(x => x.Item1, x => x.Item2), b.ToDictionary(x => x.Item1, x => x.Item2), d.ToDictionary(x => x.Item1, x => x.Item2));
    }
    public (Dictionary<int, decimal> Direct, Dictionary<int, decimal> Indirect) DirectCostsOf(ICollection<int> itemIds)
    {
        var it = itemIds.ToArray();
        var d = IntDecDec($"select ile_no, sum(amount), 0 from {Table} where coalesce(is_adjustment, false) = false and entry_type = any(@t) and item_id = any(@it) group by ile_no",
            ("t", new[] { (string)Db("entry_type", ValueEntryType.DirectCost)!, (string)Db("entry_type", ValueEntryType.IndirectCost)! }), ("it", it));
        var i = IntDecDec($"select ile_no, sum(amount), 0 from {Table} where coalesce(is_adjustment, false) = false and entry_type = @t and item_id = any(@it) group by ile_no",
            ("t", Db("entry_type", ValueEntryType.IndirectCost)), ("it", it));
        return (d.ToDictionary(x => x.Item1, x => x.Item2), i.ToDictionary(x => x.Item1, x => x.Item2));
    }
    public Dictionary<int, decimal> AmountByItem() =>
        Pairs<int, decimal>($"select item_id, sum(amount) from {Table} where entry_type <> @t group by item_id order by min(no)", [("t", Db("entry_type", ValueEntryType.Variance))])
            .ToDictionary(x => x.Item1, x => x.Item2);
    public Dictionary<int, decimal> InvoicedQtyByIle(DateTime? asOf) =>
        (asOf == null
            ? Pairs<int, decimal>($"select ile_no, sum(invoiced_qty) from {Table} where invoiced_qty <> 0 group by ile_no order by min(no)", [])
            : Pairs<int, decimal>($"select ile_no, sum(invoiced_qty) from {Table} where invoiced_qty <> 0 and date <= @d group by ile_no order by min(no)", [("d", asOf.Value)]))
        .ToDictionary(x => x.Item1, x => x.Item2);
    public List<int> InvAccounts() => Ints($"select inv_account_id from {Table} group by inv_account_id order by min(no)");
    public Dictionary<(int Ile, int Acc), decimal> ActualByIleAccount(ICollection<int>? itemIds) =>
        Triples($"select ile_no, inv_account_id, sum(amount) from {Table} where entry_type <> @t and (@it::int[] is null or item_id = any(@it)) group by ile_no, inv_account_id",
                ("t", Db("entry_type", ValueEntryType.Variance)), ("it", itemIds?.ToArray()))
            .ToDictionary(x => (x.Item1, x.Item2), x => x.Item3);
}

/// G/L entry (gl_entry, primary key no) + parallel currency amount child table (gl_entry_parallel).
/// Indexes: gl_entry_account_ix (account_id, date), gl_entry_doc_ix (doc_id), gl_entry_docno_ix (doc_no), gl_entry_docno_lower_ix (lower(doc_no)),
/// gl_entry_txn_ix (transaction_no), gl_entry_register_ix (register_no), gl_entry_date_ix (date), gl_entry_source_ix (source_code),
/// gl_entry_reason_ix (reason_code), gl_entry_dept_ix (dept), gl_entry_project_ix (project), gl_entry_closing_ix (date) where closing.
public sealed class PgEntryTable : PgAppendTable<GlEntry>, IEntryTable
{
    public PgEntryTable(PgOpContext ctx) : base(ctx, "gl_entry", r => r.No, skip: [nameof(GlEntry.Parallel)])
    {
        AddChild(new PgSlotChild<GlEntry>(ctx.Catalog["gl_entry_parallel"], "entry_no",
            (row, _, no) => row[ctx.Catalog["gl_entry_parallel"].Index("entry_no")] = no,
            e => e.Parallel, (e, d) => e.Parallel = d));
    }

    public IReadOnlyList<GlEntry> OfDoc(int docId) => Query("where doc_id = @d", null, ("d", docId));
    public IReadOnlyList<GlEntry> OfDocNo(string docNo) => Query("where doc_no = @n", null, ("n", docNo));
    public IReadOnlyList<GlEntry> OfTransaction(int transactionNo) => Query("where transaction_no = @t", null, ("t", transactionNo));
    public IReadOnlyList<GlEntry> OfRegisterNo(int registerNo) => Query("where register_no = @r", null, ("r", registerNo));
    /// Same as the in-memory implementation: skip max(0, from-1) rows and take max(0, to-from+1) rows (a few more rows are taken when from is below 1).
    public IReadOnlyList<GlEntry> RangeByNo(int fromNo, int toNo)
    {
        var skip = Math.Max(0, fromNo - 1);
        var take = Math.Max(0, toNo - fromNo + 1);
        return take == 0 ? [] : Query("where no > @s and no <= @e", null, ("s", skip), ("e", skip + take));
    }

    public IReadOnlyList<GlEntry> OfAccount(int accountId, DateTime? from = null, DateTime? to = null)
    {
        var c = new Conds().Add("account_id = @@", accountId);
        if (from != null) c.Add("date >= @@", from.Value);
        if (to != null) c.Add("date <= @@", to.Value);
        return Query(c.Where, null, c.Args);
    }

    public IReadOnlyList<GlEntry> Between(DateTime? from, DateTime? to, bool withClosing = true)
    {
        var c = new Conds();
        if (from != null) c.Add("date >= @@", from.Value);
        if (to != null) c.Add("date <= @@", to.Value);
        if (!withClosing) c.Raw("not coalesce(closing, false)");
        return Query(c.Where, null, c.Args);
    }

    static Conds FilterConds(EntryQuery f)
    {
        var c = new Conds();
        if (f.AccountId != null) c.Add("account_id = @@", f.AccountId.Value);
        if (f.AccountIds != null) c.Add("account_id = any(@@)", f.AccountIds.ToArray());
        if (f.DocNo != null) c.Add("doc_no = @@", f.DocNo);
        if (f.From != null) c.Add("date >= @@", f.From.Value);
        if (f.To != null) c.Add("date <= @@", f.To.Value);
        if (f.Dept != null) c.Add("dept = @@", f.Dept);
        if (f.Project != null) c.Add("project = @@", f.Project);
        if (f.SourceCode != null) c.Add("source_code = @@", f.SourceCode);
        if (f.ReasonCode != null) c.Add("reason_code = @@", f.ReasonCode);
        return c;
    }

    public IReadOnlyList<GlEntry>? PageOf(string field, bool desc, int skip, int take)
    {
        var col = field switch { "no" => "no", "date" => "date", "docId" => "doc_id", "accountId" => "account_id", "transactionNo" => "transaction_no", "registerNo" => "register_no", _ => null };
        return col == null ? null : QueryPage("", $"{col}{(desc ? " desc" : "")}, no", skip, take);
    }

    public IReadOnlyList<GlEntry> Filter(EntryQuery f, int skip = 0, int? take = null)
    {
        var c = FilterConds(f);
        return QueryPage(c.Where, "no", skip, take, c.Args);
    }

    public int CountOf(EntryQuery f)
    {
        var c = FilterConds(f);
        return ScalarInt($"select count(*) from {Table} {c.Where}", c.Args);
    }

    public IReadOnlyList<GlEntry> WithoutDoc() => Query("where doc_id = 0", "no desc");

    public HashSet<int> FullyReversedDocs() =>
        Ints($"select doc_id from {Table} where doc_id <> 0 group by doc_id having bool_and(coalesce(reversed, false)) order by min(no)").ToHashSet();

    public string? FindDocNo(string docNo) =>
        QueryOne("where lower(doc_no) = lower(@n)", "no", ("n", docNo))?.DocNo;

    public bool AnyOnAccount(int accountId) => Exists("where account_id = @a", ("a", accountId));
    public bool AnyClosing(int year) => Exists("where coalesce(closing, false) and extract(year from date) = @y", ("y", (decimal)year));
    public bool AnyClosingOn(DateTime date) => Exists("where coalesce(closing, false) and date = @d", ("d", date));
    public bool AnyOtherDocInTransaction(int transactionNo, int docId) =>
        Exists("where transaction_no = @t and doc_id <> @d", ("t", transactionNo), ("d", docId));

    public decimal Balance(int accountId, DateTime? asOf = null) =>
        asOf == null
            ? ScalarDecimal($"select coalesce(sum(debit - credit), 0) from {Table} where account_id = @a", ("a", accountId))
            : ScalarDecimal($"select coalesce(sum(debit - credit), 0) from {Table} where account_id = @a and date <= @d", ("a", accountId), ("d", asOf.Value));

    public Dictionary<int, decimal> BalancesAsOf(DateTime asOf) =>
        Pairs<int, decimal>($"select account_id, sum(debit - credit) from {Table} where date <= @d group by account_id order by min(no)", [("d", asOf)])
            .ToDictionary(x => x.Item1, x => x.Item2);

    public (Dictionary<int, decimal> Debit, Dictionary<int, decimal> Credit) TurnoverByAccount(DateTime from, DateTime to, bool withClosing)
    {
        var rows = IntDecDec($"select account_id, sum(debit), sum(credit) from {Table} where date >= @f and date <= @t {(withClosing ? "" : "and not coalesce(closing, false)")} group by account_id order by min(no)",
            ("f", from), ("t", to));
        return (rows.ToDictionary(x => x.Item1, x => x.Item2), rows.ToDictionary(x => x.Item1, x => x.Item3));
    }

    public Dictionary<int, decimal> NetByAccount(DateTime from, DateTime to, bool withClosing) =>
        Pairs<int, decimal>($"select account_id, sum(debit - credit) from {Table} where date >= @f and date <= @t {(withClosing ? "" : "and not coalesce(closing, false)")} group by account_id order by min(no)",
            [("f", from), ("t", to)]).ToDictionary(x => x.Item1, x => x.Item2);

    public (decimal Debit, decimal Credit) Totals()
    {
        var r = IntDecDec($"select 0, coalesce(sum(debit), 0), coalesce(sum(credit), 0) from {Table}");
        return (r[0].Item2, r[0].Item3);
    }

    public DateTime? MaxDate() => Scalar($"select max(date) from {Table}") is { } d ? Convert.ToDateTime(d) : null;
    public DateTime? MinDate() => Scalar($"select min(date) from {Table}") is { } d ? Convert.ToDateTime(d) : null;
    public IReadOnlyList<string> DistinctDepts() => Strings($"select dept from {Table} where dept is not null group by dept order by min(no)");
    public IReadOnlyList<string> DistinctProjects() => Strings($"select project from {Table} where project is not null group by project order by min(no)");
    public IReadOnlyList<int> DistinctYears() => Ints($"select extract(year from date)::int from {Table} group by 1 order by min(no)");
    public int MaxTransactionNo() => ScalarInt($"select coalesce(max(transaction_no), 0) from {Table}");
    public int CountOfSourceOrReason(string code, bool reason) =>
        ScalarInt($"select count(*) from {Table} where {(reason ? "reason_code" : "source_code")} = @c", ("c", code));
}

/// Customer / vendor ledger entry (cv_entry). The number is numbered on each side separately (primary key side + no), so the "position" uses the pos column (number = pos + 1):
/// Count / After / TrimTo work by position; Find(side, no) looks in the identity table (side + number) first and then in the database. Indexes: cv_entry_pos_ix (pos), cv_entry_side_ix (side, pos),
/// cv_entry_contact_ix (contact_id, side), cv_entry_doc_ix (doc_no), cv_entry_txn_ix (transaction_no), cv_entry_open_ix (contact_id) where open.
public sealed class PgCvTable : PgAppendTable<CvEntry>, ICvTable, ICvPartyStats, ICvOpenAt
{
    readonly Dictionary<CvEntry, int> _pos;
    readonly Dictionary<(CvSide, int), CvEntry> _bySideNo = new();

    public static PgCvTable Create(PgOpContext ctx) => new(ctx, new(ReferenceEqualityComparer.Instance));

    PgCvTable(PgOpContext ctx, Dictionary<CvEntry, int> pos) : base(ctx, "cv_entry", r => pos[r], keyColumn: "pos", keyOffset: 1) => _pos = pos;

    public override void Add(CvEntry row)
    {
        _pos[row] = Count + 1;
        base.Add(row);
    }

    protected override void Registered(CvEntry row, int key)
    {
        _pos[row] = key;
        _bySideNo[(row.Side, row.No)] = row;
    }

    public CvEntry? Find(CvSide side, int no)
    {
        if (_bySideNo.TryGetValue((side, no), out var hit) && _pos.TryGetValue(hit, out var p) && ReferenceEquals(LoadedAt(p), hit)) return hit;
        return QueryOne("where side = @s and no = @n", "pos", ("s", Db("side", side)), ("n", no));
    }

    public int NextNo(CvSide side) => ScalarInt($"select coalesce(max(no), 0) from {Table} where side = @s", ("s", Db("side", side))) + 1;
    public IReadOnlyList<CvEntry> OfSide(CvSide side) => Query("where side = @s", null, ("s", Db("side", side)));

    public IReadOnlyList<CvEntry> OfDoc(int docId, string docNo, CvSide? side = null) =>
        side == null
            ? Query("where doc_id = @i and doc_no = @n", null, ("i", docId), ("n", docNo))
            : Query("where doc_id = @i and doc_no = @n and side = @s", null, ("i", docId), ("n", docNo), ("s", Db("side", side.Value)));

    public IReadOnlyList<CvEntry> OfParty(CvSide side, int contactId) =>
        Query("where side = @s and contact_id = @c", null, ("s", Db("side", side)), ("c", contactId));

    public IReadOnlyList<CvEntry> OfTransactions(HashSet<int> transactionNos) =>
        Query("where transaction_no = any(@t)", null, ("t", transactionNos.ToArray()));

    public int CountOpen(string currency, CvSide side) =>
        ScalarInt($"select count(*) from {Table} where currency = @c and coalesce(open, false) and side = @s", ("c", currency), ("s", Db("side", side)));

    public CvOpenStats OpenStats(CvSide side, DateTime today)
    {
        var late = side == CvSide.Customer ? "remaining_lcy > 0" : "remaining_lcy < 0";
        var r = IntDecDec($"select count(*) filter (where {late} and due_date < @t), coalesce(sum(remaining_lcy), 0), coalesce(sum(remaining_lcy) filter (where {late} and due_date < @t), 0)"
                          + $" from {Table} where side = @s and coalesce(open, false) and not coalesce(reversed, false)", ("s", Db("side", side)), ("t", today))[0];
        return new CvOpenStats(r.Item2, r.Item1, r.Item3);
    }
    public IReadOnlyList<CvEntry> OpenWithBalance(params CvDocType[] docTypes) =>
        docTypes.Length == 0
            ? Query("where coalesce(open, false) and not coalesce(reversed, false) and remaining <> 0")
            : Query("where coalesce(open, false) and not coalesce(reversed, false) and remaining <> 0 and doc_type = any(@d)", null,
                ("d", docTypes.Select(t => (string)Db("doc_type", t)!).ToArray()));
    public IReadOnlyList<CvEntry> OfDocId(int docId, CvSide side) => Query("where doc_id = @i and side = @s", null, ("i", docId), ("s", Db("side", side)));
    public decimal OpenRemainingOfDocs(ICollection<int> docIds) =>
        ScalarDecimal($"select coalesce(sum(remaining), 0) from {Table} where doc_id = any(@d) and coalesce(open, false)", ("d", docIds.ToArray()));
    public IReadOnlyList<string> OpenCurrencies() => Strings($"select distinct coalesce(currency, '') from {Table} where coalesce(open, false)");
    public IReadOnlyList<CvEntry> UpTo(DateTime key, bool customers, bool vendors, ICollection<string>? currencies) =>
        Query("where date <= @d and ((side = @sc and @cu) or (side = @sv and @ve)) and (@cur::text[] is null or currency = any(@cur))",
            "side, no", ("d", key), ("sc", Db("side", CvSide.Customer)), ("sv", Db("side", CvSide.Vendor)), ("cu", customers), ("ve", vendors),
            ("cur", currencies?.ToArray()));

    /// For aging: entries that still have a balance as of asOf, and the balances. The detailed entries are summed by entry (index dtl_entry_entry_ix), then those entries are fetched by number; settled entries are not read.
    public List<(CvEntry Entry, decimal Rem, decimal RemLcy)> OpenAt(CvSide side, DateTime asOf)
    {
        Ctx.FlushAll();
        var sums = new Dictionary<int, (decimal Rem, decimal RemLcy)>();
        using (var cmd = new NpgsqlCommand($"select entry_no, sum(amount), sum(amount_lcy) from {PgRows.Q(Ctx.Schema, "dtl_entry")} where side = @s and date <= @a group by entry_no having sum(amount) <> 0", Ctx.Conn, Ctx.Tx))
        {
            cmd.Parameters.AddWithValue("s", Db("side", side)!);
            cmd.Parameters.AddWithValue("a", asOf);
            using var r = cmd.ExecuteReader();
            while (PgStats.Read(r)) sums[r.GetInt32(0)] = (r.GetDecimal(1), r.GetDecimal(2));
        }
        if (sums.Count == 0) return [];
        var entries = Query("where side = @s and date <= @a and no = any(@n)", "pos", ("s", Db("side", side)), ("a", asOf), ("n", sums.Keys.ToArray()));
        return entries.Select(e => (e, sums[e.No].Rem, sums[e.No].RemLcy)).ToList();
    }

    /// Statistics of all parties in one SQL: the detailed entries of each entry are first summed by entry (amount as of asOf, LCY amount, this year's payment discount), then summed by party;
    /// the last payment is fetched separately. The basis is the same as CvLedger.Stats (not reversed = not marked as reversed and not a reversal entry; the balance includes reversed entries).
    public Dictionary<int, CvPartyStats> PartyStats(CvSide side, DateTime asOf, ICollection<int>? contactIds)
    {
        Ctx.FlushAll();
        var cv = Table;
        var dtl = PgRows.Q(Ctx.Schema, "dtl_entry");
        var es = "not coalesce(e.reversed, false) and coalesce(e.reversal_of_no, 0) = 0";
        var partyFilter = contactIds == null ? "" : " and e.contact_id = any(@ids)";
        var entryFilter = contactIds == null ? "" : $" and d.entry_no in (select no from {cv} where side = @s and contact_id = any(@ids))";
        var year = new DateTime(asOf.Year, 1, 1);
        var sql = $@"with d as (
    select d.entry_no, sum(d.amount) amt, sum(d.amount_lcy) lcy,
           coalesce(sum(d.amount_lcy) filter (where d.type = @disc and d.date >= @y), 0) disc
    from {dtl} d where d.side = @s and d.date <= @a{entryFilter} group by d.entry_no)
select e.contact_id,
  coalesce(sum(coalesce(d.lcy, 0)), 0),
  coalesce(sum(coalesce(d.lcy, 0)) filter (where {es} and coalesce(e.due_date, date '0001-01-01') < @a), 0),
  coalesce(sum(e.amount_lcy) filter (where {es} and e.doc_type = @inv and e.date >= @y and e.date <= @a), 0),
  coalesce(sum(e.amount_lcy) filter (where {es} and e.doc_type = @pay and e.date >= @y and e.date <= @a), 0),
  coalesce(sum(coalesce(d.disc, 0)) filter (where {es}), 0),
  count(*) filter (where {es} and e.doc_type = @inv and coalesce(d.amt, 0) <> 0),
  count(*) filter (where {es} and e.doc_type = @inv and coalesce(d.amt, 0) <> 0 and coalesce(e.due_date, date '0001-01-01') < @a)
from {cv} e left join d on d.entry_no = e.no
where e.side = @s{partyFilter} group by e.contact_id";
        var res = new Dictionary<int, (decimal, decimal, decimal, decimal, decimal, int, int)>();
        void Args(NpgsqlCommand cmd)
        {
            cmd.Parameters.AddWithValue("s", Db("side", side)!);
            cmd.Parameters.AddWithValue("a", asOf);
            cmd.Parameters.AddWithValue("y", year);
            cmd.Parameters.AddWithValue("disc", nameof(DtlType.PaymentDiscount));   // dtl_entry.type stores the enum name
            cmd.Parameters.AddWithValue("inv", Db("doc_type", CvDocType.Invoice)!);
            cmd.Parameters.AddWithValue("pay", Db("doc_type", CvDocType.Payment)!);
            if (contactIds != null) cmd.Parameters.AddWithValue("ids", contactIds.ToArray());
        }
        using (var cmd = new NpgsqlCommand(sql, Ctx.Conn, Ctx.Tx))
        {
            Args(cmd);
            using var r = cmd.ExecuteReader();
            while (PgStats.Read(r))
                res[r.GetInt32(0)] = (r.GetDecimal(1), r.GetDecimal(2), r.GetDecimal(3), r.GetDecimal(4), r.GetDecimal(5), (int)r.GetInt64(6), (int)r.GetInt64(7));
        }
        var last = new Dictionary<int, (DateTime, decimal)>();
        using (var cmd = new NpgsqlCommand($@"select distinct on (e.contact_id) e.contact_id, e.date, e.amount_lcy from {cv} e
where e.side = @s and {es} and e.doc_type = @pay and e.date <= @a{partyFilter} order by e.contact_id, e.date desc, e.pos", Ctx.Conn, Ctx.Tx))
        {
            Args(cmd);
            using var r = cmd.ExecuteReader();
            while (PgStats.Read(r)) last[r.GetInt32(0)] = (PgRows.Norm(r.GetValue(1)) is DateTime dt ? dt : Convert.ToDateTime(r.GetValue(1)), r.GetDecimal(2));
        }
        var all = new Dictionary<int, CvPartyStats>();
        foreach (var (id, v) in res)
        {
            last.TryGetValue(id, out var l);
            all[id] = new CvPartyStats(v.Item1, v.Item2, v.Item3, v.Item4, last.ContainsKey(id) ? l.Item1 : null, last.ContainsKey(id) ? l.Item2 : 0m, v.Item6, v.Item7, v.Item5);
        }
        return all;
    }
}

/// Detailed Cust. / Vend. Ledger Entry (dtl_entry, No = position, shared by customers and vendors) + parallel currency child table (dtl_entry_parallel).
/// Indexes: dtl_entry_no_ix (no), dtl_entry_entry_ix (side, entry_no), dtl_entry_application_ix (application_no), dtl_entry_party_ix (side, contact_id).
public sealed class PgDtlTable : PgAppendTable<DtlEntry>, IDtlTable
{
    public PgDtlTable(PgOpContext ctx) : base(ctx, "dtl_entry", r => r.No, skip: [nameof(DtlEntry.Parallel)])
    {
        var info = ctx.Catalog["dtl_entry_parallel"];
        var side = info.Index("side");
        var entry = info.Index("entry_no");
        AddChild(new PgSlotChild<DtlEntry>(info, "entry_no",
            (row, p, no) => { row[side] = Db("side", p.Side); row[entry] = no; },
            e => e.Parallel, (e, d) => e.Parallel = d));
    }

    public DtlEntry Get(int no) => GetOrThrow(no);
    public List<DtlEntry> OfEntry(CvSide side, int entryNo) =>
        Query("where side = @s and entry_no = @e", null, ("s", Db("side", side)), ("e", entryNo)).ToList();
    public List<DtlEntry> OfEntries(CvSide side, ICollection<int> entryNos) =>
        entryNos.Count == 0 ? [] : Query("where side = @s and entry_no = any(@e)", null, ("s", Db("side", side)), ("e", entryNos.ToArray()));
    public IReadOnlyList<DtlEntry> OfSide(CvSide side) => Query("where side = @s", null, ("s", Db("side", side)));
    public IReadOnlyList<DtlEntry> OfApplication(CvSide side, int applicationNo) =>
        Query("where side = @s and application_no = @a", null, ("s", Db("side", side)), ("a", applicationNo));
    public int CountOfParty(CvSide side, int contactId) =>
        ScalarInt($"select count(*) from {Table} where side = @s and contact_id = @c", ("s", Db("side", side)), ("c", contactId));
    public int NextApplicationNo() => ScalarInt($"select coalesce(max(application_no), 0) from {Table}") + 1;
    public bool AnyOfApplication(int applicationNo) => Exists("where application_no = @a", ("a", applicationNo));
    public Dictionary<int, decimal> LiveApplications(CvSide side, int entryNo) =>
        Pairs<int, decimal>($"select applied_entry_no, sum(amount) from {Table} where side = @s and entry_no = @e and type = @t and not coalesce(unapplied, false) and applied_entry_no <> 0 group by applied_entry_no",
            [("s", Db("side", side)), ("e", entryNo), ("t", Db("type", DtlType.Application))]).ToDictionary(x => x.Item1, x => x.Item2);
}

/// Change log (change_log, primary key no, append-only). M.ChangeLog is replaced by it in a direct-mode operation (replaced after loading, see DirectBookStore).
public sealed class PgChangeLogTable(PgOpContext ctx) : PgAppendTable<ChangeLogEntry>(ctx, "change_log", r => r.No), IChangeLogTable, IRowScan
{
    public int NextNo() => Count + 1;
    public bool Remove(ChangeLogEntry row) => throw new NotSupportedException(L.T("The change log is append-only; rows are not deleted"));
    public IEnumerable<object> ScanRows() => ScanAll();

    public IEnumerable<ChangeLogEntry> Search(string? table, string? record)
    {
        var c = new Conds();
        if (table != null) c.Add("\"table\" = @@", table);
        if (record != null) c.Add("position(@@ in record) > 0", record);
        return Query(c.Where, null, c.Args);
    }
}

/// User posting time register (time_register, primary key pos; a row has no number of its own, position = number, pos + 1). LastAt and Postings are updated in place at posting.
public sealed class PgTimeRegisterTable : PgAppendTable<TimeRegisterEntry>, ITimeRegisterTable, IRowScan
{
    readonly Dictionary<TimeRegisterEntry, int> _pos;

    public static PgTimeRegisterTable Create(PgOpContext ctx) => new(ctx, new(ReferenceEqualityComparer.Instance));

    PgTimeRegisterTable(PgOpContext ctx, Dictionary<TimeRegisterEntry, int> pos)
        : base(ctx, "time_register", r => pos[r], keyColumn: "pos", keyOffset: 1) => _pos = pos;

    public override void Add(TimeRegisterEntry row)
    {
        _pos[row] = Count + 1;
        base.Add(row);
    }

    protected override void Registered(TimeRegisterEntry row, int key) => _pos[row] = key;

    public bool Remove(TimeRegisterEntry row) => throw new NotSupportedException(L.T("Time registrations are not deleted"));
    public IEnumerable<object> ScanRows() => ScanAll();

    public TimeRegisterEntry? OfUserDate(string user, DateTime date) =>
        QueryOne("where \"user\" = @u and date = @d", "pos", ("u", user), ("d", date));

    public IEnumerable<TimeRegisterEntry> OfUser(string? user) =>
        user == null ? Query("") : Query("where \"user\" = @u", null, ("u", user));
}
