using Ledgerline.Application.Trade;
using Ledgerline.Prototypes.GeneralLedger;

namespace Ledgerline.Application.Ledger;

// 总账应用层交给界面和 API 的只读数据：在加锁时从账本抄出来，不带账本里的原对象。
// 字段名就是 API 的 JSON 字段名（驼峰），改名会改 API。

/// 总账分录。
public sealed record EntryView(int No, string Date, string Doc, string Account, decimal Debit, decimal Credit, string? Contact, string? Location,
    string Memo, string Source, int Register, string? Dept, string? Project, int Transaction, string SourceCode, string? ReasonCode, bool Correction,
    string? GenPostingType, string? TaxCode, decimal? VatAmount, int? ReversedBy, int? ReversalOf, bool Closing,
    string? Currency, decimal? AmountFcy, Dictionary<string, decimal>? Parallel, bool ParallelOnly);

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
    string PostingGroup, string Account, int LastReminderLevel, bool Reversed, int Transaction);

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
    IReadOnlyList<DocLineView> Lines, IReadOnlyList<EntryView> Entries);
public sealed record DocLineView(string? Item, string? ItemCharge, decimal Qty, decimal Price, string? Receipt, int? ReceiptItemLedgerEntryNo,
    string? AssignmentMethod, IReadOnlyList<ChargeAssignmentView>? Assignments, IReadOnlyList<string> Taxes, string? LotNo, string? SerialNo,
    string? Expiry, string? Account, decimal Debit, decimal Credit);
public sealed record DocRowView(string No, string Type, string Date, string? CorrectedBy);

/// 过账结果：用了多久、追加了多少分录、单据本身。
public sealed record PostedView(long Ms, int GlEntriesAppended, int ValueEntriesAppended, DocView Document);

/// 往来方（总账卡片上的过账字段）。
public sealed record ContactView(int Id, string Code, string Name, bool Customer, bool Vendor, string GenBusPostingGroup, string? FiscalPosition,
    string? CustomerPostingGroup, string? VendorPostingGroup, string VatRegistrationNo, string Country, string? CurrencyCode, string? PaymentTermsCode,
    string? ReminderTermsCode, string? FinChargeTermsCode, decimal CreditLimit, string ApplicationMethod);

/// 公司。
public sealed record CompanyView(string Code, string Name, string Country, string Currency, int AmountDecimals, int VatDueDay, string ReturnCurrency,
    int ReturnCurrencyDecimals, string? ReturnRateSource);
public sealed record CompanyRowView(string Code, string Name, string Country, string Currency, int AmountDecimals, bool Open, bool Created);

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

    public static RegisterView Register(GlBook gl, GlRegister r) => new(r.No, r.What, r.SourceCode, r.From, r.To,
        gl.Entries.Skip(r.From - 1).Take(r.To - r.From + 1).Select(e => Entry(gl, e)).ToList());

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
        e.LastReminderLevel, e.Reversed, e.TransactionNo);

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
        gl.CvEntries.Where(e => e.DocId == d.Id && e.DocNo == d.No).Select(e => Cv(gl, e)).ToList(),
        gl.M.ContactById(d.ContactId)?.Name, d.LocationId == 0 ? null : gl.M.LocName(d.LocationId),
        d.ToLocationId == 0 ? null : gl.M.LocName(d.ToLocationId),
        d.AppliesToDocId == 0 ? null : gl.Doc(d.AppliesToDocId)?.No, gl.CorrectedBy(d)?.No,
        d.RegisterNo, D(d.VatDate ?? d.Date),
        gl.VatEntries.Where(v => v.DocId == d.Id && v.DocNo == d.No).Select(v => Vat(gl, v)).ToList(),
        d.Lines.Select(l => new DocLineView(
            gl.M.ItemById(l.ItemId)?.Name, l.ChargeNo, l.Qty, l.Price,
            l.ReceiptIleNo == 0 ? null : gl.Iles[l.ReceiptIleNo - 1].DocNo, l.ReceiptIleNo == 0 ? null : l.ReceiptIleNo,
            l.ChargeNo == null ? null : InventoryCostOps.MethodText(l.AssignMethod),
            l.ChargeNo == null ? null : l.Assign.Select(a => new ChargeAssignmentView(a.IleNo.Value, gl.Iles[a.IleNo - 1].DocNo,
                gl.M.ItemById(gl.Iles[a.IleNo - 1].ItemId)?.Name, a.Qty, a.Amount)).ToList(),
            l.TaxIds.Select(id => gl.M.Tax(id)?.Code).Where(x => x != null).Select(x => x!).ToList(),
            l.LotNo, l.SerialNo, D(l.Expiry), l.AccountId == 0 ? null : gl.M.AccLabel(l.AccountId), l.Debit, l.Credit)).ToList(),
        gl.Entries.Where(e => e.DocId == d.Id).Select(e => Entry(gl, e)).ToList());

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
        c.Code, c.Name, c.Country, c.Currency, c.AmountDecimals, c.VatDueDay,
        c.ReturnCurrency == "" ? c.Currency : c.ReturnCurrency, c.ReturnCurrency == "" ? c.AmountDecimals : c.ReturnCurrencyDecimals,
        c.ReturnRateSource == "" ? null : c.ReturnRateSource);
}
