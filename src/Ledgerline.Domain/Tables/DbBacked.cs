namespace Ledgerline.Domain.Tables;

/// Marker: this table object is a database implementation (direct mode, queries the database on demand and writes back at the end of the operation), not a whole List in memory.
/// When loading a snapshot (FromSnapshot) no rows are filled into it, and the snapshot exported for storage (ToSnapshot(skipDbBacked: true)) does not carry its rows either.
public interface IDbBacked
{
}

/// The database table objects one operation swaps in in direct mode; null = this table is still the in-memory implementation. (GlBook.UseTables)
public sealed class GlTableSet
{
    public IEntryTable? Entries { get; init; }
    public ICvTable? CvEntries { get; init; }
    public IDtlTable? DtlEntries { get; init; }
    public IRegisterTable? Registers { get; init; }
    public IExchAdjTable? ExchAdjRegisters { get; init; }
    public IWhtTable? WhtEntries { get; init; }
    public IVatTable? VatEntries { get; init; }
    public IBankEntryTable? BankEntries { get; init; }
    public IIleTable? Iles { get; init; }
    public IValueTable? Values { get; init; }
    public IDocsTable? Docs { get; init; }
    public IDimTable? ItemDims { get; init; }
    public IDimTable? ContactDims { get; init; }
    public IVatPeriodTable? VatPeriods { get; init; }
    public IVatReturnTable? VatReturns { get; init; }
    public IBankRecTable? BankRecs { get; init; }
    public IReminderTable? Reminders { get; init; }
    public IReminderTable? FinChargeMemos { get; init; }
}
