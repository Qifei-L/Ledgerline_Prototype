using Ledgerline.Domain.GeneralLedger;

namespace Ledgerline.Domain.Tables;

/// 明细分类账分录（Detailed Cust. / Vend. Ledger Entry）。No = 位置（客户、供应商共用一个号）。
public interface IDtlTable : IAppendTable<DtlEntry>
{
    DtlEntry Get(int no);
    IReadOnlyList<DtlEntry> OfSide(CvSide side);
    /// 某一方某次核销（ApplicationNo）的明细分录。
    IReadOnlyList<DtlEntry> OfApplication(CvSide side, int applicationNo);
    int CountOfParty(CvSide side, int contactId);
    /// 下一个核销号（最大核销号 + 1）。
    int NextApplicationNo();
    bool AnyOfApplication(int applicationNo);
}

public sealed class MemDtlTable : MemAppendTable<DtlEntry>, IDtlTable
{
    public IReadOnlyList<DtlEntry> OfSide(CvSide side) => Rows.Where(x => x.Side == side).ToList();
    public IReadOnlyList<DtlEntry> OfApplication(CvSide side, int applicationNo) => Rows.Where(x => x.Side == side && x.ApplicationNo == applicationNo).ToList();
    public int CountOfParty(CvSide side, int contactId) => Rows.Count(d => d.Side == side && d.ContactId == contactId);
    public int NextApplicationNo() => Rows.Select(x => x.ApplicationNo).DefaultIfEmpty(0).Max() + 1;
    public bool AnyOfApplication(int applicationNo) => Rows.Any(x => x.ApplicationNo == applicationNo);
}
