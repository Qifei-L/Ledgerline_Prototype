namespace Ledgerline.Domain.Tables;

/// 标记：这张表对象是数据库实现（直连模式，按需查库、操作结束时写回），不是内存里一整个 List。
/// 载入快照时（FromSnapshot）不往它里面灌行，导出给存储保存的快照里（ToSnapshot(skipDbBacked: true)）也不带它的行。
public interface IDbBacked
{
}

/// 直连模式一次操作要换上的数据库表对象；null = 这张表还是内存实现。（GlBook.UseTables）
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
