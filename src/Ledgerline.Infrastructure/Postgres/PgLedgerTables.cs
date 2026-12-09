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
