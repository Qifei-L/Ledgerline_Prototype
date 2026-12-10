using Ledgerline.Domain.GeneralLedger;

namespace Ledgerline.Domain.Tables;

/// Exchange rate adjustment register (Exch. Rate Adjmt. Register). No = position.
public interface IExchAdjTable : IAppendTable<ExchAdjRegister>
{
    /// The register of a cut-off date, ordered by No.
    IReadOnlyList<ExchAdjRegister> OfEndDate(DateTime endDate);
    bool AnyOnEndDate(DateTime endDate);
    /// How many runs a cut-off date has had (distinct RegisterNo).
    int RunCount(DateTime endDate);
    /// The amount of the last revaluation of a group balance at a cut-off date; none = 0.
    decimal LastAdjustedAmount(DateTime endDate, int slot, string accountType, string group, string currency, int accountId);
}

public sealed class MemExchAdjTable : MemAppendTable<ExchAdjRegister>, IExchAdjTable
{
    public IReadOnlyList<ExchAdjRegister> OfEndDate(DateTime endDate) => Rows.Where(x => x.EndDate == endDate).ToList();
    public bool AnyOnEndDate(DateTime endDate) => Rows.Any(x => x.EndDate == endDate);
    public int RunCount(DateTime endDate) => Rows.Where(x => x.EndDate == endDate).Select(x => x.RegisterNo).Distinct().Count();
    public decimal LastAdjustedAmount(DateTime endDate, int slot, string accountType, string group, string currency, int accountId) =>
        Rows.LastOrDefault(x => x.EndDate == endDate && x.Slot == slot && L.Same(x.AccountType, accountType) && x.Group == group && x.Currency == currency && x.AccountId == accountId)
            ?.AdjustedAmount ?? 0;
}
