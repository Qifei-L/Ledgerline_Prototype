using Ledgerline.Domain.GeneralLedger;

namespace Ledgerline.Domain.Tables;

/// 账簿级、可撤销的行表：试过账失败 / 预览时把追加的行砍回去。行靠 No / Id 找，不是位置。
public interface IUndoRowTable<T> : IRowTable<T>, IAppendable where T : class
{
    new int Count { get; }
}

public abstract class MemUndoRowTable<T> : MemRowTable<T>, IUndoRowTable<T> where T : class
{
    public void TrimTo(int count) { while (Rows.Count > count) Rows.RemoveAt(Rows.Count - 1); }
}

/// 过账凭证（GlDoc）。Id 是计数器，不是位置。
public interface IDocsTable : IUndoRowTable<GlDoc>
{
    bool Contains(GlDoc d);
    GlDoc? ById(int id);
    /// 按一列排序（"id" / "date" / "registerNo"；同值按追加顺序）取一页（数据集查询的第一页用）；不支持这一列、或内存实现：返回 null，调用方走整表。总数 = Count。
    IReadOnlyList<GlDoc>? PageOf(string field, bool desc, int skip, int take);
    /// 按单号（不分大小写）。
    GlDoc? ByNo(string no);
    /// 最大的 Id（载入时恢复计数器）；没有返回 0。
    int MaxId();
    /// 已过账的凭证（按追加顺序）。
    IEnumerable<GlDoc> Posted();
    IEnumerable<GlDoc> Unposted();
    int CountPosted();
    int CountUnposted();
    /// 未过账、种类在 kinds 里的凭证数。
    int CountUnpostedOfKinds(params GlKind[] kinds);
    IEnumerable<GlDoc> PostedOfKind(GlKind kind);
    /// 已过账、日期在 [from, to] 的凭证。
    IEnumerable<GlDoc> PostedBetween(DateTime from, DateTime to);
    /// 已过账、更正 / 冲销了凭证 id 的凭证。
    IEnumerable<GlDoc> PostedAppliedTo(int id);
    /// 已过账、更正了别的凭证的（AppliesToDocId 不为 0）。
    IEnumerable<GlDoc> PostedCorrections();
    /// 已过账、不是更正单的（AppliesToDocId 为 0）。
    IEnumerable<GlDoc> PostedOriginals();
    /// 已过账、有行引用了这些商品分类账分录（收货 / 发货 / 退货行，或附加费分配到它们）的凭证。
    IEnumerable<GlDoc> PostedReferencingIles(ICollection<int> ileNos);
    /// 每种凭证最大的序号（单号最后一段能解析成正整数的）；载入时恢复凭证号计数器。
    Dictionary<GlKind, int> MaxSeqByKind();
    /// 单号不为空且含 q（不分大小写；q 为空 = 全部）的凭证，日期新的在前（同日 Id 大的在前），取前 take 个。
    IReadOnlyList<GlDoc> SearchNo(string q, int take);
    /// 全局搜索的候选：已过账、单号 / 标题（「种类名称 单号」）/ 外部单号 / 来源 / 种类 / 往来方名称和编码 / 原因代码里含搜索词（或多词搜索时每个词）的凭证；
    /// 允许多给，不会少给。kindTexts = 每种凭证的中文名称（标题用）。
    IEnumerable<GlDoc> PostedSearchCandidates(string term, string[] tokens, IReadOnlyList<(GlKind Kind, string Text)> kindTexts);
}

public sealed class MemDocsTable : MemUndoRowTable<GlDoc>, IDocsTable
{
    public IReadOnlyList<GlDoc>? PageOf(string field, bool desc, int skip, int take) => null;
    public bool Contains(GlDoc d) => Rows.Contains(d);
    public GlDoc? ById(int id) => Rows.FirstOrDefault(d => d.Id == id);
    public GlDoc? ByNo(string no) => Rows.FirstOrDefault(d => d.No.Equals(no, StringComparison.OrdinalIgnoreCase));
    public int MaxId() => Rows.Select(d => d.Id).DefaultIfEmpty(0).Max();
    public IEnumerable<GlDoc> PostedSearchCandidates(string term, string[] tokens, IReadOnlyList<(GlKind Kind, string Text)> kindTexts) => Rows.Where(d => d.Posted);
    public IReadOnlyList<GlDoc> SearchNo(string q, int take) =>
        Rows.Where(d => d.No != "" && (q == "" || d.No.Contains(q, StringComparison.OrdinalIgnoreCase))).OrderByDescending(d => d.Date).ThenByDescending(d => d.Id).Take(take).ToList();
    public IEnumerable<GlDoc> Posted() => Rows.Where(d => d.Posted);
    public IEnumerable<GlDoc> Unposted() => Rows.Where(d => !d.Posted);
    public int CountPosted() => Rows.Count(d => d.Posted);
    public int CountUnposted() => Rows.Count(d => !d.Posted);
    public int CountUnpostedOfKinds(params GlKind[] kinds) => Rows.Count(d => !d.Posted && kinds.Contains(d.Kind));
    public IEnumerable<GlDoc> PostedOfKind(GlKind kind) => Rows.Where(x => x.Posted && x.Kind == kind);
    public IEnumerable<GlDoc> PostedBetween(DateTime from, DateTime to) => Rows.Where(d => d.Posted && d.Date >= from && d.Date <= to);
    public IEnumerable<GlDoc> PostedAppliedTo(int id) => Rows.Where(x => x.Posted && x.AppliesToDocId.Value == id);
    public IEnumerable<GlDoc> PostedCorrections() => Rows.Where(x => x.Posted && x.AppliesToDocId != 0);
    public IEnumerable<GlDoc> PostedOriginals() => Rows.Where(d => d.Posted && d.AppliesToDocId == 0);
    public IEnumerable<GlDoc> PostedReferencingIles(ICollection<int> ileNos) => Rows.Where(x => x.Posted
        && x.Lines.Any(l => ileNos.Contains(l.ReceiptIleNo) || ileNos.Contains(l.ShipmentIleNo) || ileNos.Contains(l.ReturnReceiptIleNo)
                            || ileNos.Contains(l.ReturnShipmentIleNo) || l.Assign.Any(a => ileNos.Contains(a.IleNo))));
    public Dictionary<GlKind, int> MaxSeqByKind()
    {
        var res = new Dictionary<GlKind, int>();
        foreach (var d in Rows)
            if (int.TryParse(d.No.Split('-').Last(), out var n) && n > res.GetValueOrDefault(d.Kind)) res[d.Kind] = n;
        return res;
    }
}

public interface IVatReturnTable : IRowTable<VatReturn>
{
    VatReturn? ByNo(string no);
    IEnumerable<VatReturn> NotSubmitted();
    /// 同一模板、同一报表、早于 from 结束的最近一份已提交申报表；没有返回 null。
    VatReturn? LastSubmittedBefore(string template, string statement, DateTime from);
}
public sealed class MemVatReturnTable : MemRowTable<VatReturn>, IVatReturnTable
{
    public VatReturn? ByNo(string no) => Rows.FirstOrDefault(r => r.No == no);
    public IEnumerable<VatReturn> NotSubmitted() => Rows.Where(r => r.Status != VatReturnStatus.Submitted);
    public VatReturn? LastSubmittedBefore(string template, string statement, DateTime from) =>
        Rows.Where(r => r.Template == template && r.Statement == statement && r.Status == VatReturnStatus.Submitted && r.End < from)
            .OrderByDescending(r => r.End).FirstOrDefault();
}

/// 增值税申报期间（按开始日期排序；每月一个，数量有限）。No 是主键。
public interface IVatPeriodTable : IRowTable<VatReturnPeriod>
{
    VatReturnPeriod? ByNo(string no);
    /// 包含这一天的期间（第一个）。
    VatReturnPeriod? ForDate(DateTime date);
    /// 第一个没关的期间。
    VatReturnPeriod? FirstNotClosed();
    /// 最后一个期间（开始日期最晚）。
    VatReturnPeriod? Last();
    /// 开始日 ≥ from 且结束日 ≤ to 的期间。
    List<VatReturnPeriod> Within(DateTime from, DateTime to);
    List<VatReturnPeriod> OrderedByStartDesc();
    /// 内存实现按开始日期排好；数据库实现的查询本来就按开始日期排。
    void SortByStart();
}
public sealed class MemVatPeriodTable : MemRowTable<VatReturnPeriod>, IVatPeriodTable
{
    public VatReturnPeriod? ByNo(string no) => Rows.FirstOrDefault(p => p.No == no);
    public VatReturnPeriod? ForDate(DateTime d) => Rows.FirstOrDefault(x => x.Start <= d && d <= x.End);
    public VatReturnPeriod? FirstNotClosed() => Rows.FirstOrDefault(p => p.Status != VatPeriodStatus.Closed);
    public VatReturnPeriod? Last() => Rows.LastOrDefault();
    public List<VatReturnPeriod> Within(DateTime from, DateTime to) => Rows.Where(p => p.Start >= from && p.End <= to).ToList();
    public List<VatReturnPeriod> OrderedByStartDesc() => Rows.OrderByDescending(p => p.Start).ToList();
    public void SortByStart() => Rows.Sort((a, b) => a.Start.CompareTo(b.Start));
}

public interface IBankRecTable : IUndoRowTable<BankRec>
{
    /// 某银行账户、某对账单号（可限类型）的对账单。
    BankRec? ByStatement(int bankAccountId, string no, BankRecType? type);
    /// 某对账单号的对账单（任何银行）。
    IReadOnlyList<BankRec> OfStatementNo(string no);
    IEnumerable<BankRec> OfBankAccount(int bankAccountId);
    int CountOfBankAccount(int bankAccountId);
    int CountUnposted();
}
public sealed class MemBankRecTable : MemUndoRowTable<BankRec>, IBankRecTable
{
    public BankRec? ByStatement(int id, string no, BankRecType? type) => Rows.FirstOrDefault(r => r.BankAccountId == id && r.StatementNo == no && (type == null || r.Type == type));
    public IReadOnlyList<BankRec> OfStatementNo(string no) => Rows.Where(r => r.StatementNo == no).ToList();
    public IEnumerable<BankRec> OfBankAccount(int id) => Rows.Where(x => x.BankAccountId == id);
    public int CountOfBankAccount(int id) => Rows.Count(x => x.BankAccountId == id);
    public int CountUnposted() => Rows.Count(r => !r.Posted);
}

/// 催款单 / 财务费用通知单（两张表各一个对象）。
public interface IReminderTable : IUndoRowTable<ReminderDoc>
{
    /// 这个客户有没有还没发出的单。
    bool AnyUnissuedOf(int contactId);
    /// 单号或发出后的凭证号等于 no 的单。
    ReminderDoc? ByNoOrIssuedNo(string no);
    ReminderDoc? ByIssuedNo(string issuedNo);
    int CountIssued();
    int CountIssuedOfContact(int contactId);
    IEnumerable<ReminderDoc> Unissued();
    /// 排在 doc 后面、已发出的单（追加顺序）。
    IEnumerable<ReminderDoc> IssuedAfter(ReminderDoc doc);
    /// 排在 doc 前面、已发出的单（追加顺序）。
    IEnumerable<ReminderDoc> IssuedBefore(ReminderDoc doc);
}
public sealed class MemReminderTable : MemUndoRowTable<ReminderDoc>, IReminderTable
{
    public bool AnyUnissuedOf(int contactId) => Rows.Any(x => !x.Issued && x.ContactId == contactId);
    public ReminderDoc? ByNoOrIssuedNo(string no) => Rows.FirstOrDefault(x => x.No == no || x.IssuedNo == no);
    public ReminderDoc? ByIssuedNo(string issuedNo) => Rows.FirstOrDefault(x => x.Issued && x.IssuedNo == issuedNo);
    public int CountIssued() => Rows.Count(x => x.Issued);
    public int CountIssuedOfContact(int contactId) => Rows.Count(r => r.Issued && r.ContactId == contactId);
    public IEnumerable<ReminderDoc> Unissued() => Rows.Where(r => !r.Issued);
    public IEnumerable<ReminderDoc> IssuedAfter(ReminderDoc doc) { var i = Rows.IndexOf(doc); return Rows.Where(x => x != doc && x.Issued && Rows.IndexOf(x) > i); }
    public IEnumerable<ReminderDoc> IssuedBefore(ReminderDoc doc) { var i = Rows.IndexOf(doc); return Rows.Where(x => x != doc && x.Issued && Rows.IndexOf(x) < i); }
}

/// 更改日志（只追加）。No = 位置。
public interface IChangeLogTable : IRowTable<ChangeLogEntry>
{
    /// 下一条的 No（Count + 1；数据库实现：max + 1）。
    int NextNo();
    /// 按表名（精确）和记录号（包含）筛选。
    IEnumerable<ChangeLogEntry> Search(string? table, string? record);
}
public sealed class MemChangeLogTable : MemRowTable<ChangeLogEntry>, IChangeLogTable
{
    public int NextNo() => Rows.Count + 1;
    public IEnumerable<ChangeLogEntry> Search(string? table, string? record) =>
        Rows.Where(x => (table == null || x.Table == table) && (record == null || x.Record.Contains(record)));
}

/// 用户过账时间登记（用户 + 日期一行，过账时原地更新 LastAt、Postings）。
public interface ITimeRegisterTable : IRowTable<TimeRegisterEntry>
{
    TimeRegisterEntry? OfUserDate(string user, DateTime date);
    /// 某用户（null = 全部）的登记行。
    IEnumerable<TimeRegisterEntry> OfUser(string? user);
}
public sealed class MemTimeRegisterTable : MemRowTable<TimeRegisterEntry>, ITimeRegisterTable
{
    public TimeRegisterEntry? OfUserDate(string user, DateTime date) => Rows.FirstOrDefault(x => x.User == user && x.Date == date);
    public IEnumerable<TimeRegisterEntry> OfUser(string? user) => Rows.Where(e => user == null || e.User == user);
}
