using Ledgerline.Domain.GeneralLedger;

namespace Ledgerline.Domain.Tables;

/// Bank Account Ledger Entry. No = position.
public interface IBankEntryTable : IAppendTable<BankEntry>
{
    BankEntry Get(int no);
    /// The entries of a bank account, ordered by No.
    IReadOnlyList<BankEntry> OfAccount(int bankAccountId);
    bool AnyOnAccount(int bankAccountId);
    IReadOnlyList<BankEntry> OfDocNo(string docNo);
    IReadOnlyList<BankEntry> OfTransactions(HashSet<int> transactionNos);
    /// The balance of a bank account up to a day (original currency / local currency); asOf = null no date limit.
    decimal Balance(int bankAccountId, DateTime? asOf = null);
    decimal BalanceLcy(int bankAccountId, DateTime? asOf = null);
    /// The total in local currency of all bank accounts' unreversed entries.
    decimal CashBalanceLcy();
    /// List page: filtered by bank account (null = any), open (open = null any), date, document no., and date equal to docDate, ordered by No.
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
