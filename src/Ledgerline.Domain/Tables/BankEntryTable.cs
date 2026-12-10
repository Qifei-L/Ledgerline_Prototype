using Ledgerline.Domain.GeneralLedger;

namespace Ledgerline.Domain.Tables;

/// 银行分类账分录（Bank Account Ledger Entry）。No = 位置。
public interface IBankEntryTable : IAppendTable<BankEntry>
{
    BankEntry Get(int no);
    /// 某银行账户的分录，按 No 排。
    IReadOnlyList<BankEntry> OfAccount(int bankAccountId);
    bool AnyOnAccount(int bankAccountId);
    IReadOnlyList<BankEntry> OfDocNo(string docNo);
    IReadOnlyList<BankEntry> OfTransactions(HashSet<int> transactionNos);
    /// 某银行账户到某日的余额（原币 / 本位币）；asOf = null 不限日期。
    decimal Balance(int bankAccountId, DateTime? asOf = null);
    decimal BalanceLcy(int bankAccountId, DateTime? asOf = null);
    /// 所有银行账户未冲销分录的本位币合计。
    decimal CashBalanceLcy();
    /// 列表页：按银行账户（null = 不限）、未结（open = null 不限）、日期、单号、日期等于 docDate 筛选，按 No 排。
    IReadOnlyList<BankEntry> Filter(int? bankAccountId, bool? open, DateTime? from, DateTime? to, string? docNo, DateTime? docDate);
}

public sealed class MemBankEntryTable : MemAppendTable<BankEntry>, IBankEntryTable
{
    public IReadOnlyList<BankEntry> OfAccount(int bankAccountId) => Rows.Where(e => e.BankAccountId == bankAccountId).ToList();
    public bool AnyOnAccount(int bankAccountId) => Rows.Any(e => e.BankAccountId == bankAccountId);
    public IReadOnlyList<BankEntry> OfDocNo(string docNo) => Rows.Where(e => e.DocNo == docNo).ToList();
    public IReadOnlyList<BankEntry> OfTransactions(HashSet<int> transactionNos) => Rows.Where(b => transactionNos.Contains(b.TransactionNo)).ToList();
    public decimal Balance(int bankAccountId, DateTime? asOf = null) => Rows.Where(e => e.BankAccountId == bankAccountId && (asOf == null || e.Date <= asOf)).Sum(e => e.Amount);
    public decimal BalanceLcy(int bankAccountId, DateTime? asOf = null) => Rows.Where(e => e.BankAccountId == bankAccountId && (asOf == null || e.Date <= asOf)).Sum(e => e.AmountLcy);
    public IReadOnlyList<BankEntry> Filter(int? bankAccountId, bool? open, DateTime? from, DateTime? to, string? docNo, DateTime? docDate) =>
        Rows.Where(e => (bankAccountId == null || e.BankAccountId == bankAccountId) && (open == null || e.Open == open) && (from == null || e.Date >= from) && (to == null || e.Date <= to)
            && (docNo == null || e.DocNo == docNo) && (docDate == null || e.Date == docDate)).ToList();
    public decimal CashBalanceLcy() => Rows.Where(e => !e.Reversed).Sum(e => e.AmountLcy);
}
