using Ledgerline.Application.Trade;
using Ledgerline.Domain.GeneralLedger;
using Ledgerline.Domain.Reporting;

namespace Ledgerline.Application.Ledger;

// 总账应用层交给界面和 API 的只读数据：在加锁时从账本抄出来，不带账本里的原对象。
// 字段名就是 API 的 JSON 字段名（驼峰），改名会改 API。

/// 总账分录。
public sealed record EntryView(int No, string Date, string Doc, string Account, decimal Debit, decimal Credit, string? Contact, string? Location,
    string Memo, string Source, int Register, string? Dept, string? Project, int Transaction, string SourceCode, string? ReasonCode, bool Correction,
    string? GenPostingType, string? TaxCode, decimal? VatAmount, int? ReversedBy, int? ReversalOf, bool Closing,
    string? Currency, decimal? AmountFcy, Dictionary<string, decimal>? Parallel, bool ParallelOnly);

/// 结转损益页一行：待结转的年度（还有没结转的损益余额，结转过的就是补结），或一次已过账的结转（RegisterNo 是它的过账记录）。
/// Accounts 是结转的损益科目个数；Amount = 转入未分配利润的利润（亏损为负）。
public sealed record CloseListRow(string Status, string Doc, int RegisterNo, int Year, DateTime Date, int Accounts, string OffsetAccount, decimal Amount);

/// 一次登记（过账批次）和它的分录。
public sealed record RegisterView(int Register, string What, string SourceCode, int From, int To, IReadOnlyList<EntryView> Entries);
public sealed record RegisterRowView(int No, string What, string SourceCode, int From, int To);

/// 增值税分录。
public sealed record VatEntryView(int No, string PostingDate, string VatDate, string DocType, string DocNo, string Type, decimal Base, decimal Amount,
    decimal NonDeductibleAmount, int TaxId, string TaxCode, string TaxName, string AmountType, string? BillToPayTo, string VatRegistrationNo, string Account,
    bool Closed, int? ClosedByEntryNo, bool Reversed, int? ReversalOf, int Transaction, int RepartitionLine, IReadOnlyList<string> Tags,
    decimal? UnrealizedBase, decimal? UnrealizedAmount, decimal? RemainingUnrealizedAmount, string? RealizesAccount, int? UnrealizedEntryNo, string? PaidWith);

/// 客户 / 供应商分录。
public sealed record CvEntryView(int EntryNo, string Side, string PostingDate, string DocumentType, string DocumentNo, string ExternalDocumentNo,
    string? Name, string Description, string? Currency, decimal OriginalAmount, decimal OriginalAmountLcy, decimal RemainingAmount, decimal RemainingAmountLcy,
    decimal OriginalRate, decimal AdjustedRate, string DueDate, string? PaymentTerms, string? PmtDiscountDate, decimal OriginalPmtDiscPossible,
    decimal RemainingPmtDiscPossible, decimal MaxPaymentTolerance, bool Open, int? ClosedByEntryNo, string? ClosedAtDate, decimal ClosedByAmount,
    string PostingGroup, string Account, int LastReminderLevel, bool Reversed, int Transaction, string? DocumentDate = null,
    string? Salesperson = null);

/// 明细分录（核销、汇兑、折扣……）。
public sealed record DtlEntryView(int No, int EntryNo, string EntryType, string PostingDate, string DocumentType, string DocumentNo, string? Currency,
    decimal Amount, decimal AmountLcy, int? AppliedEntryNo, int? Application, bool Unapplied, int? UnappliedByEntryNo, string? Account, int Transaction);

/// 银行分录。
public sealed record BankEntryView(int EntryNo, int BankAccountId, string Bank, string PostingDate, string DocumentType, string DocumentNo, string Description,
    string? Currency, decimal Amount, decimal AmountLcy, bool Open, string StatementStatus, string? StatementNo, int? StatementLineNo, bool Reversed);

/// 过账预览：会写哪些分录，不真的写。
public sealed record PreviewView(string What, string? Error, IReadOnlyList<PreviewGlEntryView> GlEntries, IReadOnlyList<DtlEntryView> DetailedEntries,
    IReadOnlyList<CvEntryView> LedgerEntries, IReadOnlyList<BankEntryView> BankEntries, IReadOnlyList<PreviewVatEntryView> VatEntries);
public sealed record PreviewGlEntryView(string Date, string Doc, string Account, decimal Debit, decimal Credit, string? Contact, string Memo);
public sealed record PreviewVatEntryView(string Type, decimal Base, decimal Amount, string Account, int UnrealizedEntryNo);

/// 一张已过账单据：抬头、行、它写下的各种分录。
public sealed record DocView(string No, string Type, string Date, string? Currency, decimal? CurrencyRate, string? DueDate, string? PmtDiscountDate,
    decimal PmtDiscountPercent, string? ExternalDocumentNo, string? Comment, IReadOnlyList<CvEntryView> LedgerEntries, string? Contact, string? Location,
    string? ToLocation, string? Corrects, string? CorrectedBy, int Register, string VatDate, IReadOnlyList<VatEntryView> VatEntries,
    IReadOnlyList<DocLineView> Lines, IReadOnlyList<EntryView> Entries, string? DocumentDate = null,
    bool PricesIncludeTax = false, string? Salesperson = null, DocAddress? ShipTo = null, DocAddress? BillTo = null);
public sealed record DocLineView(string? Item, string? ItemCharge, decimal Qty, decimal Price, string? Receipt, int? ReceiptItemLedgerEntryNo,
    string? AssignmentMethod, IReadOnlyList<ChargeAssignmentView>? Assignments, IReadOnlyList<string> Taxes, string? LotNo, string? SerialNo,
    string? Expiry, string? Account, decimal Debit, decimal Credit, decimal LineDiscountPct = 0);
public sealed record DocRowView(string No, string Type, string Date, string? CorrectedBy);

/// 过账结果：用了多久、追加了多少分录、单据本身。
public sealed record PostedView(long Ms, int GlEntriesAppended, int ValueEntriesAppended, DocView Document);

/// 往来方（总账卡片上的过账字段）。
public sealed record ContactView(int Id, string Code, string Name, bool Customer, bool Vendor, string GenBusPostingGroup, string? FiscalPosition,
    string? CustomerPostingGroup, string? VendorPostingGroup, string VatRegistrationNo, string Country, string? CurrencyCode, string? PaymentTermsCode,
    string? ReminderTermsCode, string? FinChargeTermsCode, decimal CreditLimit, string ApplicationMethod);

/// 公司。
public sealed record CompanyView(string Code, string Name, string Country, string Currency, int AmountDecimals, int VatDueDay);
public sealed record CompanyRowView(string Code, string Name, string Country, string Currency, int AmountDecimals, bool Open, bool Created);
/// 单据上的一个平行币种汇率框：币种、金额小数位、本位币、换算日期和汇率表那天的「1 本位币 = Rate 平行币种」（没有为 null）；
/// Slot = 分录上平行币种金额的位置（分录表的平行币种列用）。
public sealed record ParallelRatePick(string Currency, int Decimals, string BaseCurrency, DateTime Date, decimal? Rate, int Slot = 0);
/// 单据按平行币种算出的合计（试过账）：币种、金额小数位、含税合计、税额（平行币种，正数）。
public sealed record DocParallelTotalView(string Currency, int Decimals, decimal Gross, decimal Tax);

/// 界面表格上用的名称对照：科目、往来方、仓库、商品、税种按系统号查名称（读时抄下的整本账的对照）。
public sealed record NamesView(IReadOnlyDictionary<int, string> AccountLabels, IReadOnlyDictionary<int, string> AccountCodes,
    IReadOnlyDictionary<int, string> Contacts, IReadOnlyDictionary<int, string> Locations, IReadOnlyDictionary<int, string> Items,
    IReadOnlyDictionary<int, string> TaxCodes, IReadOnlyDictionary<int, string> TaxNames)
{
    /// 科目的「代码 名称」；没有这个科目时是「（未设）」。
    public string Acc(int id) => AccountLabels.GetValueOrDefault(id) ?? L.T("(Not set)");
    public string? Contact(int id) => Contacts.GetValueOrDefault(id);
    /// 仓库名称；没有时为空。
    public string Loc(int id) => Locations.GetValueOrDefault(id) ?? "";
    public string? Item(int id) => Items.GetValueOrDefault(id);
    public string? TaxCode(int id) => TaxCodes.GetValueOrDefault(id);
    public string? TaxName(int id) => TaxNames.GetValueOrDefault(id);

    public static NamesView Of(GlBook gl) => new(
        gl.M.Accounts.ToDictionary(a => (int)a.Id, a => a.Label), gl.M.Accounts.ToDictionary(a => (int)a.Id, a => a.Code),
        gl.M.Contacts.NamesById(null), gl.M.Locations.ToDictionary(x => (int)x.Id, x => x.Name),
        gl.M.Items.NamesById(null),
        gl.M.Taxes.ToDictionary(x => (int)x.Id, x => x.Code), gl.M.Taxes.ToDictionary(x => (int)x.Id, x => x.Name));

    /// 只带页面上出现的商品和往来方的名称（别的名称对照照旧是全部）：大账套里不把全部商品 / 往来方的名称读出来。
    public static NamesView Of(GlBook gl, IEnumerable<int> itemIds, IEnumerable<int> contactIds)
    {
        var items = itemIds.Where(i => i != 0).ToHashSet();
        var contacts = contactIds.Where(i => i != 0).ToHashSet();
        return new(
            gl.M.Accounts.ToDictionary(a => (int)a.Id, a => a.Label), gl.M.Accounts.ToDictionary(a => (int)a.Id, a => a.Code),
            gl.M.Contacts.NamesById(contacts), gl.M.Locations.ToDictionary(x => (int)x.Id, x => x.Name),
            gl.M.Items.NamesById(items),
            gl.M.Taxes.ToDictionary(x => (int)x.Id, x => x.Code), gl.M.Taxes.ToDictionary(x => (int)x.Id, x => x.Name));
    }

    /// 只用科目、仓库、税种名称的页面：不带商品和往来方。
    public static NamesView OfSetup(GlBook gl) => Of(gl, [], []);
}

/// 总账分录表上的链接：调整成本改的原单据（单号 → 系统号），冲销关系里另一条分录的单据号（分录号 → 单号）。
public sealed record EntryLinksView(IReadOnlyDictionary<string, int> AdjustedDocs, IReadOnlyDictionary<int, string> EntryDocs);

/// 已过账单据卡片（界面只读）：单据、往来方、冲的单据号、冲它的单据、录入的行（凭证）、收货行已开票数量（按商品分类账分录号）、
/// 收货行开票的发票号、用到的商品分类账分录、商品、附加费描述（按编号）、每行税种标签、单价是否含税、金额小数位、本单据的总账分录。
public sealed record DocCardData(GlDoc Doc, Contact? Contact, string? AppliesToNo, GlDoc? CorrectedBy, IReadOnlyList<EnteredLine> EnteredLines,
    Dictionary<int, decimal> InvoicedQtys, IReadOnlyDictionary<int, string> ReceiptInvoices, IReadOnlyDictionary<int, Ile> Iles,
    IReadOnlyDictionary<int, Item> Items, IReadOnlyDictionary<string, string> ChargeDescriptions, IReadOnlyDictionary<GlLine, string> TaxLabels,
    bool PriceIncluded, int Decimals, IReadOnlyList<GlEntry> Entries,
    string PostedBy = "—", string PostedAt = "—");

/// 账套概况（界面只读）：科目数、已过账单据数、总账分录数。
public sealed record BookCountsView(int Accounts, int PostedDocs, int Entries);
/// 首页 AI 助手「@」提示的一条：类别、编号、名称（单据为日期）、插入的文字。
public sealed record MentionView(string Kind, string Code, string Name, string Insert);
/// 已过账单据列表（界面只读）：单据、按单据系统号的往来方名、冲的单据号、冲它的单据号、仓库名、来源（从哪张单过来的，和它的链接）、金额。
public sealed record DocListData(IReadOnlyList<GlDoc> Docs, IReadOnlyDictionary<int, string> Contacts, IReadOnlyDictionary<int, string?> AppliesTo,
    IReadOnlyDictionary<int, string> CorrectedBy, IReadOnlyDictionary<int, string> Locations, IReadOnlyDictionary<int, DocSourceView> Sources,
    IReadOnlyDictionary<int, decimal> Amounts);
/// 一张已过账单据的来源：文字（如「盘点 PC-001」）和能点过去的地址（没有就是空）。
public sealed record DocSourceView(string Text, string? Href);
/// 过账记录列表（界面只读）：记录、按记录号的借方合计和冲销说明，以及过账时间（账套时区，旧记录没有的是「—」）。
public sealed record RegisterListData(IReadOnlyList<GlRegister> Registers, IReadOnlyDictionary<int, decimal> Debit, IReadOnlyDictionary<int, string> Reversal,
    IReadOnlyDictionary<int, string> PostedAt);

/// 来源代码 / 原因代码页（界面只读）：代码、按代码的总账分录条数。
public sealed record CodeUsageView(IReadOnlyList<GroupCode> Codes, IReadOnlyDictionary<string, int> Counts);

/// 总账分录列表页的筛选：科目（1122 / 6000..6999 / 1122|2202）、日期、单据号、部门 / 项目（「（空）」= 没有）、来源代码、原因代码、过账记录、结转。
public sealed record EntryFilter(string? Account, DateTime? From, DateTime? To, string? Doc, string? Dept, string? Project, string? SourceCode,
    string? ReasonCode, int? Register, bool? Closing);
/// 总账分录列表页：筛出的分录（界面只读）、分析模式字段、来源代码和原因代码的下拉选项。
public sealed record EntryListView(IReadOnlyList<GlEntry> Rows, AnaSet Analysis, IReadOnlyList<GroupCode> SourceCodes, IReadOnlyList<GroupCode> ReasonCodes);

/// 单据链接用：有哪些单据系统号，单号（大小写不论）→ 系统号。
public sealed record DocRefsView(IReadOnlySet<int> Ids, IReadOnlyDictionary<string, int> IdsByNo)
{
    /// 一条分录的单据：有系统号且单据还在就用它，否则按单号找；都没有为 null。
    public int? Find(string docNo, int docId = 0) =>
        docId != 0 && Ids.Contains(docId) ? docId : IdsByNo.TryGetValue(docNo, out var x) ? x : null;
}

/// 查找分录：输入框的候选单号（已过账单据，加上只有分录的单号：调整成本、结转），和最近过账的 10 张单据。
public sealed record DocCandView(string No, string Kind, DateTime Date, string Party);
public sealed record DocCandidatesView(IReadOnlyList<DocCandView> Recent, IReadOnlyList<DocCandView> All);

/// 查找分录：一个单号（可限过账日期）在每张表里的分录（界面只读）。
public sealed record DocEntriesView(string DocNo, int? DocId, string? DocKind, DateTime? DocDate, string DocParty, decimal DocAmount, string DocCurrency,
    int AdjustmentCount, int? OriginalDocId, string? OriginalDocNo, IReadOnlyList<DateTime> Dates,
    IReadOnlyList<GlEntry> GlEntries, IReadOnlyList<CvEntry> CustomerEntries, IReadOnlyList<CvEntry> VendorEntries,
    IReadOnlyList<DtlEntry> CustomerDetails, IReadOnlyList<DtlEntry> VendorDetails, IReadOnlyList<BankEntry> BankEntries,
    IReadOnlyList<VatEntry> VatEntries, IReadOnlyList<WhtEntry> WhtEntries, IReadOnlyList<Ile> Iles, IReadOnlyList<ValueEntry> Values,
    IReadOnlyDictionary<int, string> BankCodes, IReadOnlyDictionary<int, decimal> IleCost)
{
    /// 过账预览按查找分录的样子给：试过账（GlBook.DryRun）收集到的每张表的分录。单号、日期取试过账出的总账分录的；
    /// 银行账户代码、商品分类账分录的成本在加锁时算好（试过账已退回，分录只在这里）。
    public static DocEntriesView Of(GlBook gl, PostingPreview p)
    {
        var first = p.Entries.FirstOrDefault();
        var docNo = first?.DocNo ?? p.Cv.FirstOrDefault()?.DocNo ?? p.Iles.FirstOrDefault()?.DocNo ?? "";
        return new DocEntriesView(docNo, null, null, first?.Date, "", 0, "", 0, null, null,
            p.Entries.Select(e => e.Date).Distinct().OrderBy(x => x).ToList(),
            p.Entries, p.Cv.Where(e => e.Side == CvSide.Customer).ToList(), p.Cv.Where(e => e.Side == CvSide.Vendor).ToList(),
            p.Dtl.Where(e => e.Side == CvSide.Customer).ToList(), p.Dtl.Where(e => e.Side == CvSide.Vendor).ToList(),
            p.Bank, p.Vat, p.Wht, p.Iles, p.Values,
            p.Bank.ToDictionary(e => e.No, gl.BankCodeOf),
            p.Iles.ToDictionary(e => (int)e.No, e => p.Values.Where(v => v.IleNo == e.No).Sum(v => v.Amount)));
    }
}

/// 过账前的强制预览（界面只读）：试过账的说明、过不了账的原因，和查找分录式的每张表的分录。
public sealed record PostPreviewView(string What, string? Error, DocEntriesView Entries)
{
    public static PostPreviewView Of(GlBook gl, PostingPreview p) => new(p.What, p.Error, DocEntriesView.Of(gl, p));
}

/// 科目明细账的一个科目（界面只读）：代码、名称、期初余额（借 − 贷，截至开始日前一天）、本期借方、本期贷方、期末余额（借 − 贷）、
/// 期间内的每笔分录（按过账顺序）。期初、本期、期末和同期间同开关的试算平衡表一致。
public sealed record DetailLedgerAccount(string Code, string Name, decimal Opening, decimal PeriodDebit, decimal PeriodCredit, decimal Closing,
    IReadOnlyList<DetailLedgerLine> Lines);
/// 科目明细账的一行：分录序号、过账日期、是不是结转分录、单号、能打开的已过账单据系统号（没有为 null）、摘要、借方、贷方、
/// 这一行后的余额（借 − 贷）。
public sealed record DetailLedgerLine(int EntryNo, DateTime Date, bool Closing, string DocNo, int? DocId, string Memo, decimal Debit, decimal Credit,
    decimal Balance);

public static class LedgerViews
{
    static string D(DateTime d) => d.ToString("yyyy-MM-dd");
    static string? D(DateTime? d) => d?.ToString("yyyy-MM-dd");

    public static EntryView Entry(GlBook gl, GlEntry e) => new(
        e.No, D(e.Date), e.DocNo, gl.M.AccLabel(e.AccountId), e.Debit, e.Credit, gl.M.ContactById(e.ContactId)?.Name,
        e.LocationId == 0 ? null : gl.M.LocName(e.LocationId), e.Memo, e.Source, e.RegisterNo, e.Dept, e.Project, e.TransactionNo,
        e.SourceCode, e.ReasonCode, e.Correction, e.GenPostingType?.Text(), e.TaxCode, e.VatAmount == 0 ? null : e.VatAmount,
        e.ReversedByNo == 0 ? null : e.ReversedByNo, e.ReversalOfNo == 0 ? null : e.ReversalOfNo, e.Closing,
        // 交易币种 and the amount in it (blank on a LCY line); 平行币种金额 by currency.
        e.Currency == "" ? null : e.Currency, e.Currency == "" ? null : e.AmountFcy,
        e.Parallel?.ToDictionary(kv => gl.ParallelOf(kv.Key).Currency, kv => kv.Value), e.ParallelOnly);

    /// 一批分录的视图：先一条 SQL 把这批分录用到的往来方读进来（之后每行取名字命中已载入的对象），不再每行查一次。
    public static List<EntryView> Entries(GlBook gl, IEnumerable<GlEntry> entries)
    {
        var list = entries as IList<GlEntry> ?? entries.ToList();
        var ids = list.Select(e => (int)e.ContactId).Where(i => i != 0).Distinct().ToList();
        if (ids.Count > 1) gl.M.Contacts.ByIds(ids);
        return list.Select(e => Entry(gl, e)).ToList();
    }

    public static RegisterView Register(GlBook gl, GlRegister r) => new(r.No, r.What, r.SourceCode, r.From, r.To,
        Entries(gl, gl.Entries.RangeByNo(r.From, r.To)));

    public static VatEntryView Vat(GlBook gl, VatEntry v) => new(
        v.No, D(v.PostingDate), D(v.VatDate), v.DocType, v.DocNo, v.Type.Text(), v.Base, v.Amount, v.NonDeductible,
        v.TaxId, gl.TaxCodeOf(v), v.TaxName, v.AmountType.Text(), gl.M.ContactById(v.ContactId)?.Name, v.VatRegNo, gl.M.AccLabel(v.AccountId),
        v.Closed, v.ClosedByNo == 0 ? null : v.ClosedByNo, v.Reversed, v.ReversalOfNo == 0 ? null : v.ReversalOfNo, v.TransactionNo,
        v.RepIndex + 1, v.Tags.ToList(),
        v.IsUnrealized ? v.UnrealizedBase : null, v.IsUnrealized ? v.UnrealizedAmount : null,
        v.IsUnrealized ? v.RemainingUnrealizedAmount : null, v.IsUnrealized ? gl.M.AccLabel(v.RealAccountId) : null,
        v.UnrealizedEntryNo == 0 ? null : v.UnrealizedEntryNo, v.PaidWith == "" ? null : v.PaidWith);

    public static CvEntryView Cv(GlBook gl, CvEntry e) => new(
        e.No, e.Side.Text(), D(e.Date), e.DocType.Text(), e.DocNo, e.ExtDocNo, gl.M.ContactById(e.ContactId)?.Name, e.Description,
        e.Currency == "" ? null : e.Currency, e.Amount, e.AmountLcy, e.Remaining, e.RemainingLcy, e.Rate, e.AdjustedRate, D(e.DueDate),
        e.PaymentTerms == "" ? null : e.PaymentTerms, D(e.PmtDiscDate), e.OrigPmtDiscPossible, e.RemPmtDiscPossible, e.MaxPaymentTolerance,
        e.Open, e.ClosedByNo == 0 ? null : e.ClosedByNo, D(e.ClosedAt), e.ClosedByAmount, e.PostingGroup, gl.M.AccLabel(e.AccountId),
        e.LastReminderLevel, e.Reversed, e.TransactionNo, D(e.DocumentDate ?? e.Date), e.Salesperson);

    public static DtlEntryView Dtl(GlBook gl, DtlEntry x) => new(
        x.No, x.EntryNo, x.Type.Text(), D(x.Date), x.DocType.Text(), x.DocNo, x.Currency == "" ? null : x.Currency, x.Amount, x.AmountLcy,
        x.AppliedEntryNo == 0 ? null : x.AppliedEntryNo, x.ApplicationNo == 0 ? null : x.ApplicationNo, x.Unapplied,
        x.UnappliedByNo == 0 ? null : x.UnappliedByNo, x.OffsetAccountId == 0 ? null : gl.M.AccLabel(x.OffsetAccountId), x.TransactionNo);

    public static BankEntryView Bank(GlBook gl, BankEntry e) => new(
        e.No, e.BankAccountId, gl.BankCodeOf(e), D(e.Date), e.DocType, e.DocNo, e.Description, e.Currency == "" ? null : e.Currency,
        e.Amount, e.AmountLcy, e.Open, e.StatementStatus.ToString(), e.StatementNo == "" ? null : e.StatementNo,
        e.StatementLineNo == 0 ? null : e.StatementLineNo, e.Reversed);

    public static PreviewView Preview(GlBook gl, PostingPreview p) => new(
        p.What, p.Error,
        p.Entries.Select(e => new PreviewGlEntryView(D(e.Date), e.DocNo, gl.M.AccLabel(e.AccountId), e.Debit, e.Credit,
            gl.M.ContactById(e.ContactId)?.Name, e.Memo)).ToList(),
        p.Dtl.Select(x => Dtl(gl, x)).ToList(), p.Cv.Select(x => Cv(gl, x)).ToList(), p.Bank.Select(e => Bank(gl, e)).ToList(),
        p.Vat.Select(v => new PreviewVatEntryView(v.Type.Text(), v.Base, v.Amount, gl.M.AccLabel(v.AccountId), v.UnrealizedEntryNo)).ToList());

    public static DocView Doc(GlBook gl, GlDoc d) => new(
        d.No, d.Kind.Text(), D(d.Date), d.Currency == "" ? null : d.Currency, d.Currency == "" ? null : d.Rate, D(d.DueDate),
        D(d.PmtDiscDate), d.PmtDiscPct, d.ExtDocNo == "" ? null : d.ExtDocNo, d.Comment == "" ? null : d.Comment,
        gl.CvEntries.OfDoc(d.Id, d.No).Select(e => Cv(gl, e)).ToList(),
        gl.M.ContactById(d.ContactId)?.Name, d.LocationId == 0 ? null : gl.M.LocName(d.LocationId),
        d.ToLocationId == 0 ? null : gl.M.LocName(d.ToLocationId),
        d.AppliesToDocId == 0 ? null : gl.Doc(d.AppliesToDocId)?.No, gl.CorrectedBy(d)?.No,
        d.RegisterNo, D(d.VatDate ?? d.Date),
        gl.VatEntries.OfDoc(d.Id, d.No).Select(v => Vat(gl, v)).ToList(),
        d.Lines.Select(l => new DocLineView(
            gl.M.ItemById(l.ItemId)?.Name, l.ChargeNo, l.Qty, l.Price,
            l.ReceiptIleNo == 0 ? null : gl.Iles.Get(l.ReceiptIleNo).DocNo, l.ReceiptIleNo == 0 ? null : l.ReceiptIleNo,
            l.ChargeNo == null ? null : InventoryCostOps.MethodText(l.AssignMethod),
            l.ChargeNo == null ? null : l.Assign.Select(a => new ChargeAssignmentView(a.IleNo.Value, gl.Iles.Get(a.IleNo).DocNo,
                gl.M.ItemById(gl.Iles.Get(a.IleNo).ItemId)?.Name, a.Qty, a.Amount)).ToList(),
            l.TaxIds.Select(id => gl.M.Tax(id)?.Code).Where(x => x != null).Select(x => x!).ToList(),
            l.LotNo, l.SerialNo, D(l.Expiry), l.AccountId == 0 ? null : gl.M.AccLabel(l.AccountId), l.Debit, l.Credit, l.LineDiscountPct)).ToList(),
        gl.Entries.OfDoc(d.Id).Select(e => Entry(gl, e)).ToList(), D(d.DocumentDate ?? d.Date), d.PricesIncludeTax, d.Salesperson, d.ShipTo, d.BillTo);

    /// Post through the domain and report how long it took and how much was appended.
    public static PostedView Timed(GlBook gl, Func<GlDoc> post)
    {
        var e0 = gl.Entries.Count; var v0 = gl.Values.Count;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var d = post();
        return new PostedView(sw.ElapsedMilliseconds, gl.Entries.Count - e0, gl.Values.Count - v0, Doc(gl, d));
    }

    public static ContactView Contact(GlBook gl, Contact c) => new(
        c.Id, c.Code, c.Name, c.IsCustomer, c.IsVendor, c.GenBus, gl.M.FiscalPositionById(c.FiscalPositionId)?.Code,
        c.CustomerGroup, c.VendorGroup, c.VatRegNo, c.Country, c.Currency == "" ? null : c.Currency, c.PaymentTerms == "" ? null : c.PaymentTerms,
        c.ReminderTerms == "" ? null : c.ReminderTerms, c.FinChargeTerms == "" ? null : c.FinChargeTerms, c.CreditLimit,
        c.ApplyToOldest ? "apply-to-oldest" : "manual");

    public static CompanyView Company(CompanyInfo c) => new(
        c.Code, c.Name, c.Country, c.Currency, c.AmountDecimals, c.VatDueDay);
}
