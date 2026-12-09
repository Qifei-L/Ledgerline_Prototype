using Ledgerline.Domain.GeneralLedger;
using Ledgerline.Domain.Tables;

namespace Ledgerline.Infrastructure.Postgres;

// 账本分录类大表的数据库实现（直连模式）。每个查询形状一条带索引的 SQL，见各表的注释和 0001_book.sql 里的索引。

/// 过账登记簿（gl_register，主键 no）。
public sealed class PgRegisterTable(PgOpContext ctx) : PgAppendTable<GlRegister>(ctx, "gl_register", r => r.No), IRegisterTable
{
    public GlRegister Get(int no) => GetOrThrow(no);

    /// where source_code = $1 order by no（索引 gl_register_source_ix）。
    public IReadOnlyList<GlRegister> OfSource(string sourceCode) =>
        Query("where source_code = @c", null, ("c", sourceCode));
}

/// 汇率重估登记（exch_adj_register，主键 no）。
public sealed class PgExchAdjTable(PgOpContext ctx) : PgAppendTable<ExchAdjRegister>(ctx, "exch_adj_register", r => r.No), IExchAdjTable
{
    public IReadOnlyList<ExchAdjRegister> OfEndDate(DateTime endDate) => Query("where end_date = @d", null, ("d", endDate));
    public bool AnyOnEndDate(DateTime endDate) => Exists("where end_date = @d", ("d", endDate));
    public int RunCount(DateTime endDate) => ScalarInt($"select count(distinct register_no) from {Table} where end_date = @d", ("d", endDate));

    public decimal LastAdjustedAmount(DateTime endDate, int slot, string accountType, string group, string currency, int accountId) =>
        QueryOne("where end_date = @d and slot = @s and account_type = @t and \"group\" = @g and currency = @c and account_id = @a", "no desc",
            ("d", endDate), ("s", slot), ("t", accountType), ("g", group), ("c", currency), ("a", accountId))?.AdjustedAmount ?? 0;
}

/// 预提所得税分录（wht_entry，主键 no）。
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

/// 增值税分录（vat_entry，主键 no）。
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

/// 银行分类账分录（bank_entry，主键 no）。
public sealed class PgBankEntryTable(PgOpContext ctx) : PgAppendTable<BankEntry>(ctx, "bank_entry", r => r.No), IBankEntryTable
{
    public BankEntry Get(int no) => GetOrThrow(no);
    public IReadOnlyList<BankEntry> OfAccount(int bankAccountId) => Query("where bank_account_id = @a", null, ("a", bankAccountId));
    public bool AnyOnAccount(int bankAccountId) => Exists("where bank_account_id = @a", ("a", bankAccountId));
    public IReadOnlyList<BankEntry> OfDocNo(string docNo) => Query("where doc_no = @n", null, ("n", docNo));
    public IReadOnlyList<BankEntry> OfTransactions(HashSet<int> transactionNos) =>
        Query("where transaction_no = any(@t)", null, ("t", transactionNos.ToArray()));
    public decimal Balance(int bankAccountId, DateTime? asOf = null) => Sum("amount", bankAccountId, asOf);
    public decimal BalanceLcy(int bankAccountId, DateTime? asOf = null) => Sum("amount_lcy", bankAccountId, asOf);
    decimal Sum(string column, int bankAccountId, DateTime? asOf) =>
        asOf == null
            ? ScalarDecimal($"select coalesce(sum({column}), 0) from {Table} where bank_account_id = @a", ("a", bankAccountId))
            : ScalarDecimal($"select coalesce(sum({column}), 0) from {Table} where bank_account_id = @a and date <= @d", ("a", bankAccountId), ("d", asOf.Value));
    public decimal CashBalanceLcy() => ScalarDecimal($"select coalesce(sum(amount_lcy), 0) from {Table} where not coalesce(reversed, false)");
}

/// where 条件的拼法：只加给了值的条件。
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

/// 商品分类账（ile，主键 no）。索引：ile_item_ix (item_id, date)、ile_doc_ix (doc_id)、ile_docno_ix、ile_apply_ix、ile_loc_ix。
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

/// 价值分录（value_entry，主键 no）。索引：value_entry_ile_ix、value_entry_item_ix、value_entry_docno_ix、value_entry_charge_ix。
public sealed class PgValueTable(PgOpContext ctx) : PgAppendTable<ValueEntry>(ctx, "value_entry", r => r.No), IValueTable
{
    public ValueEntry Get(int no) => GetOrThrow(no);
    public IReadOnlyList<ValueEntry> OfIle(int ileNo) => Query("where ile_no = @i", null, ("i", ileNo));
    public IReadOnlyList<ValueEntry> OfIlesOrDoc(HashSet<int> ileNos, string docNo) =>
        Query("where ile_no = any(@i) or doc_no = @d", null, ("i", ileNos.ToArray()), ("d", docNo));
    public IReadOnlyList<ValueEntry> OfDocNo(string docNo) => Query("where doc_no = @d", null, ("d", docNo));
    public IReadOnlyList<ValueEntry> OfDocNos(ICollection<string> docNos) => Query("where doc_no = any(@d)", null, ("d", docNos.ToArray()));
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
            // (ile_no = any(p0) or doc_no = @@) 里的第二个占位符单独给值
            where = where.Replace("doc_no = @p0)", "doc_no = @pdoc)");
            args.Add(("pdoc", orDocNo));
        }
        return Query(where, null, args.ToArray());
    }
    public ValueEntry? FirstDirectWithQty(int itemId) =>
        QueryOne("where item_id = @i and entry_type = @t and ile_qty > 0", "no", ("i", itemId), ("t", Db("entry_type", ValueEntryType.DirectCost)));
    public Dictionary<int, decimal> AmountByItem() =>
        Pairs<int, decimal>($"select item_id, sum(amount) from {Table} where entry_type <> @t group by item_id order by min(no)", [("t", Db("entry_type", ValueEntryType.Variance))])
            .ToDictionary(x => x.Item1, x => x.Item2);
    public Dictionary<int, decimal> InvoicedQtyByIle(DateTime? asOf) =>
        (asOf == null
            ? Pairs<int, decimal>($"select ile_no, sum(invoiced_qty) from {Table} where invoiced_qty <> 0 group by ile_no order by min(no)", [])
            : Pairs<int, decimal>($"select ile_no, sum(invoiced_qty) from {Table} where invoiced_qty <> 0 and date <= @d group by ile_no order by min(no)", [("d", asOf.Value)]))
        .ToDictionary(x => x.Item1, x => x.Item2);
    public List<int> InvAccounts() => Ints($"select inv_account_id from {Table} group by inv_account_id order by min(no)");
}
