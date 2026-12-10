using Ledgerline.Domain.GeneralLedger;

namespace Ledgerline.Domain.Tables;

/// 汇率重估登记（Exch. Rate Adjmt. Register）。No = 位置。
public interface IExchAdjTable : IAppendTable<ExchAdjRegister>
{
    /// 某截止日的登记，按 No 排。
    IReadOnlyList<ExchAdjRegister> OfEndDate(DateTime endDate);
    bool AnyOnEndDate(DateTime endDate);
    /// 某截止日已经运行了几次（不同的 RegisterNo）。
    int RunCount(DateTime endDate);
    /// 某截止日、某一组余额最后一次重估的金额；没有 = 0。
    decimal LastAdjustedAmount(DateTime endDate, int slot, string accountType, string group, string currency, int accountId);
}

public sealed class MemExchAdjTable : MemAppendTable<ExchAdjRegister>, IExchAdjTable
{
    public IReadOnlyList<ExchAdjRegister> OfEndDate(DateTime endDate) => Rows.Where(x => x.EndDate == endDate).ToList();
    public bool AnyOnEndDate(DateTime endDate) => Rows.Any(x => x.EndDate == endDate);
    public int RunCount(DateTime endDate) => Rows.Where(x => x.EndDate == endDate).Select(x => x.RegisterNo).Distinct().Count();
    public decimal LastAdjustedAmount(DateTime endDate, int slot, string accountType, string group, string currency, int accountId) =>
        Rows.LastOrDefault(x => x.EndDate == endDate && x.Slot == slot && x.AccountType == accountType && x.Group == group && x.Currency == currency && x.AccountId == accountId)
            ?.AdjustedAmount ?? 0;
}
