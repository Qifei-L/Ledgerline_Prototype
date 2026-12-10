using Ledgerline.Application.Governance;
using Ledgerline.Application.Platform;
using Ledgerline.Domain.Approval;
using Ledgerline.Domain.Platform;
using Ledgerline.Domain.GeneralLedger;
using Ledgerline.Domain.Reporting;

namespace Ledgerline.Application.Ledger;

public sealed record TaxView(int Id, string Code, string Name, TaxCategory Category, TaxScope Scope, TaxAmountType AmountType, decimal Rate, bool PriceIncluded,
    bool IncludeBaseAmount, int Sequence, TaxTrigger Trigger, string? UnrealizedSalesAccount, string? UnrealizedPurchaseAccount, string? TaxPaymentForm,
    string? ReturnForm, string? RevenueType, string? SalesAccount, string? PurchaseAccount, string? ReverseChargeAccount, decimal NonDeductiblePercent,
    IReadOnlyList<TaxRepView> Repartition, string Clause, bool Blocked);
public sealed record TaxRepView(TaxUse Use, TaxDoc Doc, decimal Percent, string Account, bool NonDeductible, bool Unrealized, IReadOnlyList<string> Tags);
public sealed record FiscalPositionView(int Id, string Code, string Name, string Description, IReadOnlyList<TaxMapView> TaxMaps);
public sealed record TaxMapView(int? SourceTaxId, string? SourceTax, TaxCategory? SourceCategory, int? DestTaxId, string? DestTax);

public sealed record WhtEntryView(int No, string Date, string Type, string Doc, string Invoice, string? Contact, string VatRegistrationNo, int TaxId,
    string TaxCode, string ReturnForm, string RevenueType, decimal Base, decimal Percent, decimal Amount, string Account, string? CertificateNo,
    int Transaction, IReadOnlyList<string> Tags);
public sealed record WhtReportView(string From, string To, string? Form, IReadOnlyList<WhtFormLine> Lines, IReadOnlyList<WhtTotalView> Totals);
public sealed record WhtTotalView(string ReturnForm, int Count, decimal Base, decimal Amount);

public sealed record VatSettingsView(string VatRounding, decimal MaxVatDifference, bool UseVatDate, string VatSettlementAccount);
public sealed record VatSetupView(VatSettingsView Settings, IReadOnlyList<TaxView> Taxes, IReadOnlyList<FiscalPositionView> FiscalPositions);
public sealed record TaxCalcView(decimal NetAmount, decimal Charged, decimal IntoLine, decimal Total, IReadOnlyList<TaxCalcLineView> Taxes);
public sealed record TaxCalcLineView(int TaxId, string Code, string Name, TaxAmountType AmountType, TaxUse Use, TaxDoc Doc, decimal Base, decimal Tax,
    decimal Charged, decimal IntoLine, TaxTrigger Trigger, IReadOnlyList<TaxCalcPartView> Parts);
public sealed record TaxCalcPartView(int Line, decimal Percent, string EntryType, decimal Base, decimal Amount, string Account, bool NonDeductible,
    string? WaitsOn, IReadOnlyList<string> Tags);

public sealed record StmtLineView(int LineNo, string RowNo, string Description, string Type, string AccountTotaling, string? PostingType, string TaxCodes,
    string AmountType, string RowTotaling, string Tags, string Formula, string CarryBox, bool CalcOppositeSign, bool Print, string BoxNo, decimal? Amount);
public sealed record VatStatementView(string Template, string Name, string Description, IReadOnlyList<StmtLineView> Lines);
public sealed record StatementPreviewView(string Template, string Name, string From, string To, string Selection, string Currency, decimal? Rate,
    IReadOnlyList<StmtLineView> Lines);
/// The VAT settlement page (read-only for the UI): return periods, default period, selected period, the calculation, settlement account names and system ids, settlement records, entries and starting entries by record number,
/// labels by tax code system id, the name table.
public sealed record VatSettlementPageData(List<VatReturnPeriod> Periods, string DefaultPeriod, VatReturnPeriod? Period, SettleResult? Preview,
    string SettlementAccount, int SettlementAccountId, List<GlRegister> Registers, IReadOnlyDictionary<int, List<GlEntry>> RegisterEntries,
    IReadOnlyDictionary<int, GlEntry?> FirstEntries, IReadOnlyDictionary<int, string> TaxLabels, NamesView Names);
/// The heading of the VAT return report page (read-only for the UI): report template, return periods, default period, work date, selectable currencies (local currency first, then each parallel currency).
public sealed record VatStatementPageHead(List<VatStatementName> Names, List<VatReturnPeriod> Periods, string DefaultPeriod, DateTime WorkDate,
    IReadOnlyList<string> Currencies);
/// The withholding tax page (read-only for the UI): summary rows by return, withholding tax entries, withholding tax codes, document system ids by document number, the name table.
public sealed record WhtPageData(List<WhtFormLine> Lines, List<WhtEntry> Rows, List<Tax> Taxes, IReadOnlyDictionary<string, int> Docs, NamesView Names);
/// The VAT return card (read-only for the UI): the return, its return period, report lines, VAT entries in the period (settlement excluded), local currency.
public sealed record VatReturnCardData(VatReturn Return, VatReturnPeriod? Period, List<VatStatementLine> Lines, List<VatEntry> PeriodEntries, string CompanyCurrency);
/// The filter of the VAT entry list page; template / name / line / sel are for drilling down from a VAT report line.
public sealed record VatEntryFilter(DateTime? From, DateTime? To, string? Type, string? TaxCode, string? Closed, string? Doc, int? No,
    string? Template, string? Name, int? Line, string? Sel);
/// The VAT entry list page (read-only for the UI): entries; when drilling down Drill is true, with the row number and description of the report line, and the error text on an error.
public sealed record VatEntryListData(List<VatEntry> Rows, bool Drill, string? RowNo, string? Description, string? Error);
/// The tax codes page (read-only for the UI): tax codes, the allocation line text and entry count by tax code system id, the account names by account system id.
public sealed record TaxListData(IReadOnlyList<Tax> Taxes, IReadOnlyDictionary<int, string> RepText, IReadOnlyDictionary<int, int> Entries,
    IReadOnlyDictionary<int, string> Accounts);
/// The VAT return period list (read-only for the UI): periods, the number of open entries by period number.
public sealed record VatPeriodListData(IReadOnlyList<VatReturnPeriod> Periods, IReadOnlyDictionary<string, int> OpenCounts);
public sealed record VatPeriodView(string No, string Start, string End, string Due, string Status, string? VatReturn);
public sealed record VatReturnView(string No, string Period, string Start, string End, string Statement, string Selection, string Status,
    string? SuggestedAt, string? ReleasedAt, string? SubmittedAt, string Currency, decimal Rate, string? RateDate, string? RateSource,
    IReadOnlyList<VatReturnLineView> Lines);
public sealed record VatReturnLineView(string BoxNo, string RowNo, string Description, decimal Amount, decimal AmountLcy);
public sealed record SettleView(string DocNo, bool Posted, decimal NetVatPayable, IReadOnlyList<SettleLineView> Lines, RegisterView? Register);
public sealed record SettleLineView(string Account, int TaxId, string TaxCode, string Type, string AmountType, decimal Base, decimal Amount, int Entries);

/// The tax application layer: purely configurable taxes, tax mapping rules, withholding tax, VAT (setup, trial calculation, details, returns, return periods, filing, closing).
public sealed class TaxApp(BookCommandExecutor exec)
{
    static string D(DateTime d) => d.ToString("yyyy-MM-dd");
    static string? D(DateTime? d) => d?.ToString("yyyy-MM-dd");
    static string? T(DateTime? d) => d?.ToString("yyyy-MM-dd HH:mm");

    // ---------- Tax codes, tax mapping rules ----------

    public IReadOnlyList<TaxView> Taxes(Caller c, TaxCategory? category) =>
        exec.Read(c, Permissions.TaxRead, gl =>
            gl.M.Taxes.Where(t => category == null || t.Category == category).Select(t => Tax(gl, t)).ToList());

    public TaxView PutTax(Caller c, TaxReq r) =>
        exec.Write(c, Permissions.TaxManage, ApprovalRequirement.Exempt(L.T("Tax setup")), AuditAction.TaxTaxSaved,
            gl => Tax(gl, GlOps.PutTax(gl.M, r)), v => v.Code);

    public TaxView RenameTaxCode(Caller c, int id, RenameCodeReq r) =>
        exec.Write(c, Permissions.TaxManage, ApprovalRequirement.Exempt(L.T("Master data maintenance")), AuditAction.TaxTaxCodeChanged,
            gl => Tax(gl, GlOps.RenameTaxCode(gl.M, id, r.Code)), v => $"#{v.Id} {v.Code}");

    public IReadOnlyList<FiscalPositionView> FiscalPositions(Caller c) =>
        exec.Read(c, Permissions.TaxRead, gl => gl.M.FiscalPositions.Select(fp => FiscalPosition(gl, fp)).ToList());

    public FiscalPositionView PutFiscalPosition(Caller c, FiscalPositionReq r) =>
        exec.Write(c, Permissions.TaxManage, ApprovalRequirement.Exempt(L.T("Tax setup")), AuditAction.TaxFiscalPositionSaved,
            gl => FiscalPosition(gl, GlOps.PutFiscalPosition(gl.M, r)), v => v.Code);

    public FiscalPositionView RenameFiscalPositionCode(Caller c, int id, RenameCodeReq r) =>
        exec.Write(c, Permissions.TaxManage, ApprovalRequirement.Exempt(L.T("Master data maintenance")), AuditAction.TaxFiscalPositionCodeChanged,
            gl => FiscalPosition(gl, GlOps.RenameFiscalPositionCode(gl.M, id, r.Code)), v => $"#{v.Id} {v.Code}");

    // ---------- Withholding tax ----------

    public IReadOnlyList<TaxView> WhtSetup(Caller c) =>
        exec.Read(c, Permissions.TaxRead, gl => gl.M.Taxes.Where(t => t.IsWithholding).Select(t => Tax(gl, t)).ToList());

    /// Receipts / payments (can carry withholding tax).
    public PostedView Payment(Caller c, WhtPaymentReq r) =>
        exec.Write(c, Permissions.GlPost, ApprovalRequirement.Check(gl => WhtPaymentApproval(gl, r)), AuditAction.TaxPaymentPosted,
            gl => LedgerViews.Timed(gl, () => gl.PostWhtPayment(r)), v => $"{r.Invoice} → {v.Document.No}");

    public IReadOnlyList<WhtEntryView> WhtEntries(Caller c, string? form, DateTime? from, DateTime? to) =>
        exec.Read(c, Permissions.TaxRead, gl => gl.WhtIn(form, from ?? DateTime.MinValue, to ?? DateTime.MaxValue).Select(w => Wht(gl, w)).ToList());

    public WhtReportView WhtReport(Caller c, string? form, DateTime from, DateTime to) =>
        exec.Read(c, Permissions.TaxRead, gl => new WhtReportView(D(from), D(to), form, gl.WhtReport(form, from, to),
            gl.WhtIn(form, from, to).GroupBy(w => w.ReturnForm)
                .Select(g => new WhtTotalView(g.Key, g.Count(), g.Sum(x => x.Base), g.Sum(x => x.Amount))).ToList()));

    // ---------- VAT setup, trial calculation, tax payment ----------

    public VatSetupView VatSetup(Caller c) =>
        exec.Read(c, Permissions.TaxRead, gl => new VatSetupView(VatSettings(gl), gl.M.Taxes.Select(t => Tax(gl, t)).ToList(),
            gl.M.FiscalPositions.Select(fp => FiscalPosition(gl, fp)).ToList()));

    public VatSettingsView SetVatSettings(Caller c, VatSettingsReq r) =>
        exec.Write(c, Permissions.TaxManage, ApprovalRequirement.Exempt(L.T("Setup change")), AuditAction.TaxVatSettingsChanged, gl =>
        {
            GlOps.SetVatSettings(gl.M, r);
            return VatSettings(gl);
        });

    public TaxCalcView Compute(Caller c, TaxCalcReq r) =>
        exec.Read(c, Permissions.TaxRead, gl =>
        {
            var taxes = r.Taxes.Select(gl.M.TaxByCode).ToList();
            var use = r.Use ?? throw new ArgumentException(L.T("Usage is required: sale / purchase"));
            return Calc(gl, TaxEngine.ComputeAll(taxes, use, r.Doc, r.Amount, r.Qty, r.AmountIncludesTax, r.FullTaxBase));
        });

    public DocView TaxPayment(Caller c, TaxPaymentReq r) =>
        exec.Write(c, Permissions.TaxReturn, ApprovalRequirement.Exempt(L.T("Tax return")), AuditAction.TaxTaxPaymentPosted,
            gl => LedgerViews.Doc(gl, gl.PostTaxPayment(r)), v => v.No);

    // ---------- VAT details, returns ----------

    public IReadOnlyList<VatEntryView> VatEntries(Caller c, DateTime? from, DateTime? to, string? type, string? taxCode, bool? closed, string? doc, string? tag) =>
        exec.Read(c, Permissions.TaxRead, gl =>
            gl.VatEntries.VatDateBetween(from, to)
                .Where(v => (type == null || L.Same(v.Type.Text(), type) || v.Type.ToString().Equals(type, StringComparison.OrdinalIgnoreCase))
                    && (taxCode == null || gl.TaxCodeOf(v).Equals(taxCode, StringComparison.OrdinalIgnoreCase))
                    && (closed == null || v.Closed == closed) && (doc == null || v.DocNo == doc) && (tag == null || v.Tags.Contains(tag)))
                .Select(v => LedgerViews.Vat(gl, v)).ToList());

    public IReadOnlyList<VatStatementView> Statements(Caller c) =>
        exec.Read(c, Permissions.TaxRead, gl => gl.M.VatStatementNames.Select(n => new VatStatementView(n.Template, n.Name, n.Description,
            gl.StatementLines(n.Template, n.Name).Select(l => StmtLine(l)).ToList())).ToList());

    public IReadOnlyList<StmtLineView> PutStatement(Caller c, string template, string name, VatStatementReq r) =>
        exec.Write(c, Permissions.TaxManage, ApprovalRequirement.Exempt(L.T("Tax setup")), AuditAction.TaxVatStatementSaved,
            gl => GlOps.PutVatStatement(gl.M, template, name, r).Select(l => StmtLine(l)).ToList(), _ => $"{template} / {name}");

    /// VAT report trial calculation: currency empty or local currency = local currency amounts; a parallel currency = the sum of that parallel currency's amounts on the entries (Rate no longer exists, it is null).
    public StatementPreviewView StatementPreview(Caller c, string template, string name, DateTime from, DateTime to, string? selection, string? currency) =>
        exec.Read(c, Permissions.TaxRead, gl =>
        {
            var slot = StatementSlot(gl, currency);
            return new StatementPreviewView(template, name, D(from), D(to), selection ?? "all", slot is { } s ? gl.ParallelOf(s).Currency : gl.Company.Currency, null,
                gl.CalcStatement(template, name, from, to, selection ?? "all", slot).Select(x => StmtLine(x.Line, x.Amount, true)).ToList());
        });

    /// The heading of the VAT return report page (read-only for the UI): report template, return periods, default period (the first open period that has VAT entries, otherwise the last period,
    /// otherwise the year of the work date), work date, selectable currencies (local currency and each parallel currency).
    public VatStatementPageHead StatementPageHead(Caller c) =>
        exec.Read(c, Permissions.TaxRead, gl => new VatStatementPageHead(gl.M.VatStatementNames.ToList(), gl.VatPeriods.ScanAll().ToList(),
            (gl.VatPeriods.ScanAll().FirstOrDefault(p => p.Status != VatPeriodStatus.Closed && gl.VatEntries.VatDateBetween(p.Start, p.End).Any())
                ?? gl.VatPeriods.Last())?.No ?? gl.WorkDate.Year.ToString(),
            gl.WorkDate, [gl.Company.Currency, .. gl.M.ParallelCurrencies.Select(p => p.Currency)]));

    /// The result of the VAT return report page (read-only for the UI): the currency and decimals of the amounts, the amount of each row. When currency is the local currency (or empty) it is by local currency;
    /// when it is a parallel currency the amounts of that parallel currency on each entry are summed (each was converted at posting by the rate on its own date).
    /// When the template configuration is wrong it reports ArgumentException (the page still shows "Report calculation error" as before).
    public (string Currency, int Decimals, List<VatStmtRow> Rows) StatementPageRun(Caller c, string template, string name, DateTime from, DateTime to,
        string selection, string? currency) =>
        exec.Read(c, Permissions.TaxRead, gl =>
        {
            var slot = StatementSlot(gl, currency);
            var p = slot is { } s ? gl.ParallelOf(s) : null;
            return (p?.Currency ?? gl.Company.Currency, p?.Decimals ?? gl.Company.AmountDecimals, gl.CalcStatement(template, name, from, to, selection, slot));
        });

    /// Which currency the VAT report uses: empty or local currency = null (local currency), otherwise the position of the parallel currency (an error when it is not a parallel currency).
    static int? StatementSlot(GlBook gl, string? currency)
    {
        var code = (currency ?? "").Trim().ToUpperInvariant();
        return code == "" || code == gl.Company.Currency ? null : gl.ParallelOf(code).Slot;
    }

    public IReadOnlyList<VatEntryView> StatementEntries(Caller c, string template, string name, int lineNo, DateTime from, DateTime to, string? selection) =>
        exec.Read(c, Permissions.TaxRead, gl =>
            gl.DrillStatement(template, name, lineNo, from, to, selection ?? "all").Select(v => LedgerViews.Vat(gl, v)).ToList());

    // ---------- Return periods, filing, closing ----------

    public IReadOnlyList<VatPeriodView> Periods(Caller c) =>
        exec.Read(c, Permissions.TaxRead, gl => gl.VatPeriods.ScanAll().Select(Period).ToList());

    public IReadOnlyList<VatPeriodView> CreatePeriods(Caller c, VatPeriodsReq r) =>
        exec.Write(c, Permissions.TaxReturn, ApprovalRequirement.Exempt(L.T("Period management")), AuditAction.TaxVatPeriodsCreated,
            gl => gl.CreateVatPeriods(r.Year).Select(Period).ToList(), _ => $"{r.Year}");

    public IReadOnlyList<VatReturnView> Returns(Caller c) =>
        exec.Read(c, Permissions.TaxRead, gl => gl.VatReturns.ScanAll().Select(Return).ToList());

    public VatReturnView Return(Caller c, string no) =>
        exec.Read(c, Permissions.TaxRead, gl => Return(gl.Return(no)));

    public VatReturnView CreateReturn(Caller c, VatReturnReq r) =>
        exec.Write(c, Permissions.TaxReturn, ApprovalRequirement.Exempt(L.T("Tax return")), AuditAction.TaxVatReturnCreated,
            gl => Return(gl.CreateVatReturn(r.Period, r.Template, r.Statement)), v => v.No);

    /// Return actions: suggest (suggest lines) / release / reopen / submit.
    public VatReturnView ReturnAction(Caller c, string no, string action)
    {
        var (audit, run) = action switch
        {
            "suggest" => (AuditAction.TaxVatReturnSuggest, (Func<GlBook, VatReturn>)(gl => gl.SuggestReturnLines(no))),
            "release" => (AuditAction.TaxVatReturnRelease, gl => gl.ReleaseReturn(no)),
            "reopen" => (AuditAction.TaxVatReturnReopen, gl => gl.ReopenReturn(no)),
            "submit" => (AuditAction.TaxVatReturnSubmit, gl => gl.SubmitReturn(no)),
            _ => throw new ArgumentException(L.T("Unknown action: {0} (suggest / release / reopen / submit)", action))
        };
        return exec.Write(c, Permissions.TaxReturn, ApprovalRequirement.Exempt(L.T("Tax return")), audit, gl => Return(run(gl)), v => v.No);
    }

    public IReadOnlyList<VatEntryView> BoxEntries(Caller c, string no, string box) =>
        exec.Read(c, Permissions.TaxRead, gl =>
        {
            var r = gl.Return(no);
            var line = gl.StatementLines(r.Template, r.Statement).FirstOrDefault(l => l.BoxNo == box) ?? throw new ArgumentException(L.T("No box no. {0}", box));
            return gl.DrillStatement(r.Template, r.Statement, line.LineNo, r.Start, r.End, r.Selection).Select(v => LedgerViews.Vat(gl, v)).ToList();
        });

    /// VAT closing: Post = false only works it out without posting (read permission), Post = true posts (return permission).
    public SettleView Settle(Caller c, VatSettleReq r) =>
        r.Post
            ? exec.Write(c, Permissions.TaxReturn, ApprovalRequirement.Exempt(L.T("Tax return")), AuditAction.TaxVatSettled,
                gl => Settle(gl, gl.SettleVat(r.From, r.To, r.PostingDate ?? r.To, r.DocNo, true)), v => v.DocNo)
            : exec.Read(c, Permissions.TaxRead, gl => Settle(gl, gl.SettleVat(r.From, r.To, r.PostingDate ?? r.To, r.DocNo, false)));

    public IReadOnlyList<RegisterView> Settlements(Caller c) =>
        exec.Read(c, Permissions.TaxRead, gl => gl.Registers.OfSource("VATSTMT").Select(x => LedgerViews.Register(gl, x)).ToList());

    // ---------- UI ----------

    /// The tax codes page: tax codes (read-only for the UI), the allocation line text and entry count by tax code system id (VAT + withholding tax), and the account names used by allocation lines (by account system id).
    public TaxListData TaxList(Caller c) =>
        exec.Read(c, Permissions.TaxRead, gl => new TaxListData(gl.M.Taxes.ToList(),
            gl.M.Taxes.ToDictionary(t => (int)t.Id, t => GlOps.RepText(gl.M, t.Repartition)),
            gl.M.Taxes.ToDictionary(t => (int)t.Id, t => gl.VatEntries.CountOfTax(t.Id) + gl.WhtEntries.CountOfTax(t.Id)),
            gl.M.Taxes.SelectMany(t => t.Repartition).Select(r => (int)r.AccountId).Where(a => a != 0).Distinct().ToDictionary(a => a, a => gl.M.AccLabel(a))));

    /// The VAT entry list page: VAT entries by the filter (read-only for the UI). When drilling down from a VAT report line (template / name / line / from / to all present)
    /// take that line's entries and bring that line (row number, description); on a drill-down error bring the error text and no entries.
    public VatEntryListData VatEntryList(Caller c, VatEntryFilter f) =>
        exec.Read(c, Permissions.TaxRead, gl =>
        {
            if (f.Template != null && f.Name != null && f.Line != null && f.From != null && f.To != null)
            {
                var l = gl.StatementLines(f.Template, f.Name).FirstOrDefault(x => x.LineNo == f.Line);
                try { return new VatEntryListData(gl.DrillStatement(f.Template, f.Name, f.Line.Value, f.From.Value, f.To.Value, f.Sel ?? "all").ToList(), true, l?.RowNo, l?.Description, null); }
                catch (ArgumentException e) { return new VatEntryListData([], true, l?.RowNo, l?.Description, e.Message); }
            }
            return new VatEntryListData(gl.VatEntries.VatDateBetween(f.From, f.To).Where(v => (f.No == null || v.No == f.No)
                    && (f.Type == null || L.Same(v.Type.Text(), f.Type))
                    && (f.TaxCode == null || gl.TaxCodeOf(v).Equals(f.TaxCode, StringComparison.OrdinalIgnoreCase))
                    && (f.Closed == null || v.Closed == (f.Closed == "true"))
                    && (string.IsNullOrWhiteSpace(f.Doc) || v.DocNo.Equals(f.Doc.Trim(), StringComparison.OrdinalIgnoreCase)))
                .ToList(), false, null, null, null);
        });

    /// The VAT settlement page (read-only for the UI): return periods (start date newest first), the default period (the first one not closed, the last when none),
    /// the settlement calculation of the selected period (not posted), settlement account names, posted settlement records (newest first) and each record's entries, the name table (account names, tax labels).
    public VatSettlementPageData SettlementPage(Caller c, string period) =>
        exec.Read(c, Permissions.TaxRead, gl =>
        {
            var def = (gl.VatPeriods.FirstNotClosed() ?? gl.VatPeriods.Last())?.No ?? "";
            var per = gl.VatPeriods.ByNo(period);
            var regs = gl.Registers.OfSource("VATSTMT").OrderByDescending(x => x.No).ToList();
            return new VatSettlementPageData(gl.VatPeriods.OrderedByStartDesc(), def, per,
                per == null ? null : gl.SettleVat(per.Start, per.End, per.End, null, false),
                gl.M.AccLabel(gl.M.Vat.SettlementAccountId), gl.M.Vat.SettlementAccountId,
                regs, regs.ToDictionary(r => (int)r.No, r => gl.Entries.RangeByNo(r.From, r.To).ToList()),
                regs.ToDictionary(r => (int)r.No, r => gl.Entries.Find(r.From)),
                gl.M.Taxes.ToDictionary(t => (int)t.Id, t => t.Label), NamesView.Of(gl));
        });

    /// The withholding tax page: summary rows by return, withholding tax entries in the period (only this document's when docNo has a value), withholding tax codes (read-only for the UI),
    /// the document system id of the payment document / invoice on the entry (by document number), the name table.
    public WhtPageData WhtPage(Caller c, string? form, DateTime from, DateTime to, string? docNo) =>
        exec.Read(c, Permissions.TaxRead, gl =>
        {
            var rows = gl.WhtIn(form, from, to).Where(w => docNo == null || w.DocNo == docNo).ToList();
            var docs = new Dictionary<string, int>();
            foreach (var no in rows.SelectMany(w => new[] { w.DocNo, w.InvoiceNo }).Distinct())
                if (gl.Doc(no) is { } d) docs[no] = d.Id;
            return new WhtPageData(gl.WhtReport(form, from, to), rows, gl.M.Taxes.Where(t => t.IsWithholding).ToList(), docs, NamesView.Of(gl));
        });

    /// The date the withholding tax page looks at by default: the date of the last withholding tax entry, or the first allowed posting day when there is none.
    public DateTime WhtLastDate(Caller c) =>
        exec.Read(c, Permissions.TaxRead, gl => gl.WhtEntries.MaxDate() ?? gl.AllowFrom);

    /// VAT return card: the return (read-only for the UI), its return period, report lines, VAT entries in the period (settlement excluded), local currency; null when there is none.
    public VatReturnCardData? ReturnCard(Caller c, string no) =>
        exec.Read(c, Permissions.TaxRead, gl =>
        {
            if (gl.VatReturns.ByNo(no) is not { } r) return null;
            return new VatReturnCardData(r, gl.VatPeriods.ByNo(r.PeriodNo), gl.StatementLines(r.Template, r.Statement),
                gl.VatEntries.VatDateBetween(r.Start, r.End).Where(v => v.Type != VatEntryType.Settlement).ToList(), gl.Company.Currency);
        });

    /// The VAT return list: newest first (read-only for the UI).
    public IReadOnlyList<VatReturn> ReturnList(Caller c) =>
        exec.Read(c, Permissions.TaxRead, gl => gl.VatReturns.ScanAll().OrderByDescending(r => r.Start).ToList());

    /// The VAT return period list: newest first (read-only for the UI), and the number of open VAT entries in each period (by period number).
    public VatPeriodListData PeriodList(Caller c) =>
        exec.Read(c, Permissions.TaxRead, gl =>
        {
            var periods = gl.VatPeriods.OrderedByStartDesc();
            return new VatPeriodListData(periods, periods.ToDictionary(p => p.No,
                p => gl.VatEntries.VatDateBetween(p.Start, p.End).Count(v => !v.Closed && v.Type != VatEntryType.Settlement)));
        });

    // ---------- Copying out read-only data ----------

    internal static TaxRepView Rep(GlBook gl, TaxRep r) => new(r.Use, r.Doc, r.Percent,
        r.AccountId == 0 ? L.T("(This line's account)") : gl.M.AccLabel(r.AccountId), r.IsNonDeductible, r.Unrealized, r.Tags.ToList());

    internal static TaxView Tax(GlBook gl, Tax t) => new(
        t.Id, t.Code, t.Name, t.Category, t.Scope, t.AmountType, t.AmountType == TaxAmountType.Fixed ? t.Rate : t.Rate * 100,
        t.PriceIncluded, t.IncludeBaseAmount, t.Sequence, t.Trigger, gl.M.Code(t.UnrealizedSalesAccountId), gl.M.Code(t.UnrealizedPurchAccountId),
        t.TaxPaymentForm == "" ? null : t.TaxPaymentForm, t.ReturnForm == "" ? null : t.ReturnForm, t.RevenueType == "" ? null : t.RevenueType,
        gl.M.Code(t.SalesAccountId), gl.M.Code(t.PurchaseAccountId), gl.M.Code(t.ReverseChargeAccountId), t.NonDeductiblePercent,
        t.Repartition.Select(r => Rep(gl, r)).ToList(), t.Clause, t.Blocked);

    static FiscalPositionView FiscalPosition(GlBook gl, FiscalPosition fp) => new(fp.Id, fp.Code, fp.Name, fp.Description,
        fp.TaxMaps.Select(m => new TaxMapView(
            m.SourceTaxId == 0 ? null : m.SourceTaxId,
            m.SourceTaxId == 0 ? "*" : gl.M.Tax(m.SourceTaxId)?.Code,
            m.SourceCategory,
            m.DestTaxId,
            m.DestTaxId is int d ? gl.M.Tax(d)?.Code : null)).ToList());

    static WhtEntryView Wht(GlBook gl, WhtEntry w) => new(
        w.No, D(w.Date), w.Type.Text(), w.DocNo, w.InvoiceNo, gl.M.ContactById(w.ContactId)?.Name, w.VatRegNo, w.TaxId, gl.TaxCodeOf(w),
        w.ReturnForm, w.RevenueType, w.Base, w.Percent, w.Amount, gl.M.AccLabel(w.AccountId), w.CertificateNo == "" ? null : w.CertificateNo,
        w.TransactionNo, w.Tags.ToList());

    static VatSettingsView VatSettings(GlBook gl) =>
        new(gl.M.Vat.Rounding, gl.M.Vat.MaxVatDifference, gl.M.Vat.UseVatDate, gl.M.AccLabel(gl.M.Vat.SettlementAccountId));

    static TaxCalcView Calc(GlBook gl, LineTaxResult res) => new(res.NetAmount, res.Charged, res.IntoLine, res.NetAmount + res.Charged,
        res.Calcs.Select(c => new TaxCalcLineView(c.Tax.Id, c.Tax.Code, c.Tax.Name, c.Tax.AmountType, c.Use, c.Doc,
            c.Base, c.TaxAmount, c.Charged, c.IntoLine, c.Tax.Trigger,
            c.Parts.Select(p => new TaxCalcPartView(p.Index + 1, p.Rep.Percent, p.EntryType.Text(), p.Base, p.Amount,
                p.Rep.AccountId == 0 ? L.T("(This line's account)") : gl.M.AccLabel(p.Rep.AccountId), p.Rep.IsNonDeductible,
                c.Tax.Trigger != TaxTrigger.Invoice && p.Rep.Unrealized
                    ? gl.M.AccLabel(c.Use == TaxUse.Sale ? c.Tax.UnrealizedSalesAccountId : c.Tax.UnrealizedPurchAccountId) : null,
                p.Rep.Tags.ToList())).ToList())).ToList());

    static StmtLineView StmtLine(VatStatementLine l, decimal? amount = null, bool withAmount = false) => new(
        l.LineNo, l.RowNo, l.Description, l.Type.Text(), l.AccountTotaling, l.PostingType?.Text(), l.TaxCodes, l.AmountType.Text(),
        l.RowTotaling, l.Tags, l.Formula, l.CarryBox, l.CalcOpposite, l.Print, l.BoxNo, withAmount ? amount : null);

    static VatPeriodView Period(VatReturnPeriod p) => new(p.No, D(p.Start), D(p.End), D(p.Due), p.Status.Text(), p.ReturnNo);

    static VatReturnView Return(VatReturn r) => new(
        r.No, r.PeriodNo, D(r.Start), D(r.End), $"{r.Template} / {r.Statement}", r.Selection, r.Status.Text(),
        T(r.SuggestedAt), T(r.ReleasedAt), T(r.SubmittedAt), r.Currency, r.Rate, D(r.RateDate), r.RateSource == "" ? null : r.RateSource,
        r.Lines.Select(l => new VatReturnLineView(l.BoxNo, l.RowNo, l.Description, l.Amount, l.AmountLcy)).ToList());

    static SettleView Settle(GlBook gl, SettleResult s) => new(s.DocNo, s.Register != null, s.NetPayable,
        s.Lines.Select(x => new SettleLineView(gl.M.AccLabel(x.AccountId), x.TaxId, x.TaxCode, x.Type.Text(), x.AmountType.Text(), x.Base, x.Amount, x.Count)).ToList(),
        s.Register == null ? null : LedgerViews.Register(gl, s.Register));

    static PostingApprovalCheck WhtPaymentApproval(GlBook gl, WhtPaymentReq r)
    {
        var inv = gl.Doc(r.Invoice);
        var amount = r.Amount ?? (inv != null
            ? Math.Abs(gl.CvEntries.OfDoc(inv.Id, inv.No).Sum(e => e.Remaining))
            : 0m);
        var currency = inv != null && !string.IsNullOrWhiteSpace(inv.Currency) ? inv.Currency : gl.M.Company.Currency;
        return new PostingApprovalCheck(ApprovalDocType.DirectPayment, r.DocNo ?? r.Invoice, amount, currency);
    }
}
