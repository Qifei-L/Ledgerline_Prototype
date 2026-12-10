using Ledgerline.Application.Trade;
using Ledgerline.Domain.GeneralLedger;
using Ledgerline.Domain.Reporting;

namespace Ledgerline.Application.Ledger;

// The read-only data that the G/L application layer hands to the UI and the API: copied out of the ledger while the lock is held, without the original objects of the ledger.
// Field names are the JSON field names of the API (camelCase); renaming them changes the API.

/// G/L entry.
public sealed record EntryView(int No, string Date, string Doc, string Account, decimal Debit, decimal Credit, string? Contact, string? Location,
    string Memo, string Source, int Register, string? Dept, string? Project, int Transaction, string SourceCode, string? ReasonCode, bool Correction,
    string? GenPostingType, string? TaxCode, decimal? VatAmount, int? ReversedBy, int? ReversalOf, bool Closing,
    string? Currency, decimal? AmountFcy, Dictionary<string, decimal>? Parallel, bool ParallelOnly);

/// One row of the close profit and loss page: a year to be closed (it still has profit-and-loss balances not closed; a year closed already is closed for the rest), or one posted closing (RegisterNo is its posting record).
/// Accounts is the number of profit-and-loss accounts closed; Amount = profit transferred to retained earnings (negative for a loss).
public sealed record CloseListRow(string Status, string Doc, int RegisterNo, int Year, DateTime Date, int Accounts, string OffsetAccount, decimal Amount);

/// One registration (a posting batch) and its entries.
public sealed record RegisterView(int Register, string What, string SourceCode, int From, int To, IReadOnlyList<EntryView> Entries);
public sealed record RegisterRowView(int No, string What, string SourceCode, int From, int To);

/// VAT entry.
public sealed record VatEntryView(int No, string PostingDate, string VatDate, string DocType, string DocNo, string Type, decimal Base, decimal Amount,
    decimal NonDeductibleAmount, int TaxId, string TaxCode, string TaxName, string AmountType, string? BillToPayTo, string VatRegistrationNo, string Account,
    bool Closed, int? ClosedByEntryNo, bool Reversed, int? ReversalOf, int Transaction, int RepartitionLine, IReadOnlyList<string> Tags,
    decimal? UnrealizedBase, decimal? UnrealizedAmount, decimal? RemainingUnrealizedAmount, string? RealizesAccount, int? UnrealizedEntryNo, string? PaidWith);

/// Customer / vendor entry.
public sealed record CvEntryView(int EntryNo, string Side, string PostingDate, string DocumentType, string DocumentNo, string ExternalDocumentNo,
    string? Name, string Description, string? Currency, decimal OriginalAmount, decimal OriginalAmountLcy, decimal RemainingAmount, decimal RemainingAmountLcy,
    decimal OriginalRate, decimal AdjustedRate, string DueDate, string? PaymentTerms, string? PmtDiscountDate, decimal OriginalPmtDiscPossible,
    decimal RemainingPmtDiscPossible, decimal MaxPaymentTolerance, bool Open, int? ClosedByEntryNo, string? ClosedAtDate, decimal ClosedByAmount,
    string PostingGroup, string Account, int LastReminderLevel, bool Reversed, int Transaction, string? DocumentDate = null,
    string? Salesperson = null);

/// Detailed entry (application, exchange difference, discount ...).
public sealed record DtlEntryView(int No, int EntryNo, string EntryType, string PostingDate, string DocumentType, string DocumentNo, string? Currency,
    decimal Amount, decimal AmountLcy, int? AppliedEntryNo, int? Application, bool Unapplied, int? UnappliedByEntryNo, string? Account, int Transaction);

/// Bank entry.
public sealed record BankEntryView(int EntryNo, int BankAccountId, string Bank, string PostingDate, string DocumentType, string DocumentNo, string Description,
    string? Currency, decimal Amount, decimal AmountLcy, bool Open, string StatementStatus, string? StatementNo, int? StatementLineNo, bool Reversed);

/// Posting preview: which entries would be written, without really writing them.
public sealed record PreviewView(string What, string? Error, IReadOnlyList<PreviewGlEntryView> GlEntries, IReadOnlyList<DtlEntryView> DetailedEntries,
    IReadOnlyList<CvEntryView> LedgerEntries, IReadOnlyList<BankEntryView> BankEntries, IReadOnlyList<PreviewVatEntryView> VatEntries);
public sealed record PreviewGlEntryView(string Date, string Doc, string Account, decimal Debit, decimal Credit, string? Contact, string Memo);
public sealed record PreviewVatEntryView(string Type, decimal Base, decimal Amount, string Account, int UnrealizedEntryNo);

/// One posted document: heading, lines, and the various entries it wrote.
public sealed record DocView(string No, string Type, string Date, string? Currency, decimal? CurrencyRate, string? DueDate, string? PmtDiscountDate,
    decimal PmtDiscountPercent, string? ExternalDocumentNo, string? Comment, IReadOnlyList<CvEntryView> LedgerEntries, string? Contact, string? Location,
    string? ToLocation, string? Corrects, string? CorrectedBy, int Register, string VatDate, IReadOnlyList<VatEntryView> VatEntries,
    IReadOnlyList<DocLineView> Lines, IReadOnlyList<EntryView> Entries, string? DocumentDate = null,
    bool PricesIncludeTax = false, string? Salesperson = null, DocAddress? ShipTo = null, DocAddress? BillTo = null);
public sealed record DocLineView(string? Item, string? ItemCharge, decimal Qty, decimal Price, string? Receipt, int? ReceiptItemLedgerEntryNo,
    string? AssignmentMethod, IReadOnlyList<ChargeAssignmentView>? Assignments, IReadOnlyList<string> Taxes, string? LotNo, string? SerialNo,
    string? Expiry, string? Account, decimal Debit, decimal Credit, decimal LineDiscountPct = 0);
public sealed record DocRowView(string No, string Type, string Date, string? CorrectedBy);

/// Posting result: how long it took, how many entries were appended, the document itself.
public sealed record PostedView(long Ms, int GlEntriesAppended, int ValueEntriesAppended, DocView Document);

/// Party (the posting fields on the G/L card).
public sealed record ContactView(int Id, string Code, string Name, bool Customer, bool Vendor, string GenBusPostingGroup, string? FiscalPosition,
    string? CustomerPostingGroup, string? VendorPostingGroup, string VatRegistrationNo, string Country, string? CurrencyCode, string? PaymentTermsCode,
    string? ReminderTermsCode, string? FinChargeTermsCode, decimal CreditLimit, string ApplicationMethod);

/// Company.
public sealed record CompanyView(string Code, string Name, string Country, string Currency, int AmountDecimals, int VatDueDay);
public sealed record CompanyRowView(string Code, string Name, string Country, string Currency, int AmountDecimals, bool Open, bool Created);
/// One parallel currency rate box on a document: currency, amount decimals, local currency, translation date, and "1 local currency = Rate parallel currency" in the rate table on that day (null if none);
/// Slot = the position of the parallel-currency amount on the entry (used by the parallel-currency columns of the entry table).
public sealed record ParallelRatePick(string Currency, int Decimals, string BaseCurrency, DateTime Date, decimal? Rate, int Slot = 0);
/// The document's totals worked out in a parallel currency (trial posting): currency, amount decimals, total including tax, tax amount (parallel currency, positive).
public sealed record DocParallelTotalView(string Currency, int Decimals, decimal Gross, decimal Tax);

/// The name lookup used on UI tables: names of accounts, parties, warehouses, items and tax codes by system id (the lookup of the whole book copied at read time).
public sealed record NamesView(IReadOnlyDictionary<int, string> AccountLabels, IReadOnlyDictionary<int, string> AccountCodes,
    IReadOnlyDictionary<int, string> Contacts, IReadOnlyDictionary<int, string> Locations, IReadOnlyDictionary<int, string> Items,
    IReadOnlyDictionary<int, string> TaxCodes, IReadOnlyDictionary<int, string> TaxNames)
{
    /// The account's "code name"; "(Not set)" when there is no such account.
    public string Acc(int id) => AccountLabels.GetValueOrDefault(id) ?? L.T("(Not set)");
    public string? Contact(int id) => Contacts.GetValueOrDefault(id);
    /// Warehouse name; empty when there is none.
    public string Loc(int id) => Locations.GetValueOrDefault(id) ?? "";
    public string? Item(int id) => Items.GetValueOrDefault(id);
    public string? TaxCode(int id) => TaxCodes.GetValueOrDefault(id);
    public string? TaxName(int id) => TaxNames.GetValueOrDefault(id);

    public static NamesView Of(GlBook gl) => new(
        gl.M.Accounts.ToDictionary(a => (int)a.Id, a => a.Label), gl.M.Accounts.ToDictionary(a => (int)a.Id, a => a.Code),
        gl.M.Contacts.NamesById(null), gl.M.Locations.ToDictionary(x => (int)x.Id, x => x.Name),
        gl.M.Items.NamesById(null),
        gl.M.Taxes.ToDictionary(x => (int)x.Id, x => x.Code), gl.M.Taxes.ToDictionary(x => (int)x.Id, x => x.Name));

    /// Only brings the names of items and parties that appear on the page (other name lookups are still the whole set as before): in a large book the names of all items / parties are not read out.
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

    /// For pages that use only account, warehouse and tax code names: no items and parties.
    public static NamesView OfSetup(GlBook gl) => Of(gl, [], []);
}

/// The link on the G/L entry table: the original document changed by adjust cost (document number -> system id), and the document number of the other entry in a reversal relation (entry number -> document number).
public sealed record EntryLinksView(IReadOnlyDictionary<string, int> AdjustedDocs, IReadOnlyDictionary<int, string> EntryDocs);

/// Posted document card (read-only for the UI): the document, party, the document number it reversed, the document that reversed it, the entered lines (voucher), the invoiced quantity of receipt lines (by item ledger entry number),
/// the invoice numbers that invoiced the receipt lines, the item ledger entries used, items, additional fee descriptions (by number), the tax labels of each line, whether the unit price includes tax, amount decimals, this document's G/L entries.
public sealed record DocCardData(GlDoc Doc, Contact? Contact, string? AppliesToNo, GlDoc? CorrectedBy, IReadOnlyList<EnteredLine> EnteredLines,
    Dictionary<int, decimal> InvoicedQtys, IReadOnlyDictionary<int, string> ReceiptInvoices, IReadOnlyDictionary<int, Ile> Iles,
    IReadOnlyDictionary<int, Item> Items, IReadOnlyDictionary<string, string> ChargeDescriptions, IReadOnlyDictionary<GlLine, string> TaxLabels,
    bool PriceIncluded, int Decimals, IReadOnlyList<GlEntry> Entries,
    string PostedBy = "—", string PostedAt = "—");

/// Book overview (read-only for the UI): number of accounts, posted documents, G/L entries.
public sealed record BookCountsView(int Accounts, int PostedDocs, int Entries);
/// One "@" hint of the home page AI assistant: category, number, name (the date for documents), the text to insert.
public sealed record MentionView(string Kind, string Code, string Name, string Insert);
/// The posted document list (read-only for the UI): documents, party name by document system id, the number of the document it reversed, the number of the document that reversed it, warehouse name, source (which document it came from, and its link), amount.
public sealed record DocListData(IReadOnlyList<GlDoc> Docs, IReadOnlyDictionary<int, string> Contacts, IReadOnlyDictionary<int, string?> AppliesTo,
    IReadOnlyDictionary<int, string> CorrectedBy, IReadOnlyDictionary<int, string> Locations, IReadOnlyDictionary<int, DocSourceView> Sources,
    IReadOnlyDictionary<int, decimal> Amounts);
/// The source of a posted document: text (such as "Count PC-001") and the address you can click to (empty if none).
public sealed record DocSourceView(string Text, string? Href);
/// The posting record list (read-only for the UI): records, each one's debit total and reversal note by record number, and the posting time (in the book's time zone, "-" for old records that have none).
public sealed record RegisterListData(IReadOnlyList<GlRegister> Registers, IReadOnlyDictionary<int, decimal> Debit, IReadOnlyDictionary<int, string> Reversal,
    IReadOnlyDictionary<int, string> PostedAt);

/// The source code / reason code page (read-only for the UI): codes, the number of G/L entries by code.
public sealed record CodeUsageView(IReadOnlyList<GroupCode> Codes, IReadOnlyDictionary<string, int> Counts);

/// The filter of the G/L entry list page: account (1122 / 6000..6999 / 1122|2202), date, document number, department / project ("(empty)" = none), source code, reason code, posting record, closing.
public sealed record EntryFilter(string? Account, DateTime? From, DateTime? To, string? Doc, string? Dept, string? Project, string? SourceCode,
    string? ReasonCode, int? Register, bool? Closing);
/// The G/L entry list page: the filtered entries (read-only for the UI), analysis mode fields, the drop-down options of source codes and reason codes.
public sealed record EntryListView(IReadOnlyList<GlEntry> Rows, AnaSet Analysis, IReadOnlyList<GroupCode> SourceCodes, IReadOnlyList<GroupCode> ReasonCodes);

/// For document links: which document system ids exist, document number (case-insensitive) -> system id.
public sealed record DocRefsView(IReadOnlySet<int> Ids, IReadOnlyDictionary<string, int> IdsByNo)
{
    /// The document of an entry: use the system id if it has one and the document still exists, otherwise look it up by document number; null if neither.
    public int? Find(string docNo, int docId = 0) =>
        docId != 0 && Ids.Contains(docId) ? docId : IdsByNo.TryGetValue(docNo, out var x) ? x : null;
}

/// Find entries: the candidate document numbers for the input box (posted documents, plus the numbers that only have entries: adjust cost, closing), and the 10 most recently posted documents.
public sealed record DocCandView(string No, string Kind, DateTime Date, string Party);
public sealed record DocCandidatesView(IReadOnlyList<DocCandView> Recent, IReadOnlyList<DocCandView> All);

/// Find entries: the entries of one document number (the posting date can be limited) in each table (read-only for the UI).
public sealed record DocEntriesView(string DocNo, int? DocId, string? DocKind, DateTime? DocDate, string DocParty, decimal DocAmount, string DocCurrency,
    int AdjustmentCount, int? OriginalDocId, string? OriginalDocNo, IReadOnlyList<DateTime> Dates,
    IReadOnlyList<GlEntry> GlEntries, IReadOnlyList<CvEntry> CustomerEntries, IReadOnlyList<CvEntry> VendorEntries,
    IReadOnlyList<DtlEntry> CustomerDetails, IReadOnlyList<DtlEntry> VendorDetails, IReadOnlyList<BankEntry> BankEntries,
    IReadOnlyList<VatEntry> VatEntries, IReadOnlyList<WhtEntry> WhtEntries, IReadOnlyList<Ile> Iles, IReadOnlyList<ValueEntry> Values,
    IReadOnlyDictionary<int, string> BankCodes, IReadOnlyDictionary<int, decimal> IleCost)
{
    /// The posting preview is given in the shape of Find entries: the entries of each table collected by trial posting (GlBook.DryRun). The number and date are taken from the G/L entries the trial posting produced;
    /// the bank account code and the cost of item ledger entries are worked out under the lock (the trial posting has been rolled back, so the entries only exist here).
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

/// The forced preview before posting (read-only for the UI): the notes of the trial posting, the reasons it cannot be posted, and the entries of each table in the shape of Find entries.
public sealed record PostPreviewView(string What, string? Error, DocEntriesView Entries)
{
    public static PostPreviewView Of(GlBook gl, PostingPreview p) => new(p.What, p.Error, DocEntriesView.Of(gl, p));
}

/// One account of the account details (read-only for the UI): code, name, opening balance (debit - credit, as of the day before the start date), period debit, period credit, closing balance (debit - credit),
/// each entry in the period (in posting order). Opening, period and closing agree with the trial balance of the same period and same switches.
public sealed record DetailLedgerAccount(string Code, string Name, decimal Opening, decimal PeriodDebit, decimal PeriodCredit, decimal Closing,
    IReadOnlyList<DetailLedgerLine> Lines);
/// One row of the account details: entry serial number, posting date, whether it is a closing entry, document number, the system id of the posted document that can be opened (null if none), description, debit, credit,
/// the balance after this row (debit - credit).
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
        // Transaction currency and the amount in it (blank on a LCY line); parallel currency amount by currency.
        e.Currency == "" ? null : e.Currency, e.Currency == "" ? null : e.AmountFcy,
        e.Parallel?.ToDictionary(kv => gl.ParallelOf(kv.Key).Currency, kv => kv.Value), e.ParallelOnly);

    /// A view of a batch of entries: first read the parties this batch uses in one SQL (after that each row's name lookup hits the loaded objects), instead of querying once per row.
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
