using Ledgerline.Domain.Reporting;

namespace Ledgerline.Domain.GeneralLedger;

public record DimPair(string? Dept, string? Project);

/// Everything the G/L book holds, as plain data for snapshotting or persistence.
public class GlSnapshot
{
    public BcMaster M { get; set; } = new();
    public List<GlDoc> Docs { get; set; } = new();
    public List<GlEntry> Entries { get; set; } = new();
    public List<GlRegister> Registers { get; set; } = new();
    public List<Ile> Iles { get; set; } = new();
    public List<ValueEntry> Values { get; set; } = new();
    public DateTime AllowFrom { get; set; }
    public DateTime AllowTo { get; set; }
    public List<string> ClosedMonths { get; set; } = new();
    public Dictionary<int, AccInfo> Info { get; set; } = new();
    public Dictionary<int, DimPair> ItemDims { get; set; } = new();
    public Dictionary<int, DimPair> ContactDims { get; set; } = new();
    public List<BudgetEntry> Budget { get; set; } = new();
    public bool ShowReversed { get; set; }
    public bool CorrectionDefault { get; set; }
    public List<string> Notes { get; set; } = new();
    public List<SavedView> Views { get; set; } = new();
    public List<SavedAnalysis> Analyses { get; set; } = new();
    public Dictionary<string, List<string>> ColumnPrefs { get; set; } = new();
    public List<VatEntry> VatEntries { get; set; } = new();
    public List<VatReturnPeriod> VatPeriods { get; set; } = new();
    public List<VatReturn> VatReturns { get; set; } = new();
    public List<WhtEntry> WhtEntries { get; set; } = new();
    public List<CvEntry> CvEntries { get; set; } = new();
    public List<DtlEntry> DtlEntries { get; set; } = new();
    public List<BankEntry> BankEntries { get; set; } = new();
    public List<BankRec> BankRecs { get; set; } = new();
    public List<ReminderDoc> Reminders { get; set; } = new();
    public List<ReminderDoc> FinChargeMemos { get; set; } = new();
    public List<ExchAdjRegister> ExchAdjRegisters { get; set; } = new();
    public int Format { get; set; }
    public const int CurrentFormat = 6;
}

public partial class GlBook
{
    public GlSnapshot ToSnapshot(bool skipDbBacked = false) => new()
    {
        M = M, Docs = Rows(Docs, skipDbBacked), Entries = Rows(Entries, skipDbBacked), Registers = Rows(Registers, skipDbBacked), Iles = Rows(Iles, skipDbBacked), Values = Rows(Values, skipDbBacked),
        AllowFrom = AllowFrom, AllowTo = AllowTo, ClosedMonths = ClosedMonths.OrderBy(x => x).ToList(), Info = Info,
        ItemDims = skipDbBacked && ItemDims is Tables.IDbBacked ? new() : ItemDims.ScanAll().ToDictionary(kv => kv.Key, kv => new DimPair(kv.Value.Dept, kv.Value.Project)),
        ContactDims = skipDbBacked && ContactDims is Tables.IDbBacked ? new() : ContactDims.ScanAll().ToDictionary(kv => kv.Key, kv => new DimPair(kv.Value.Dept, kv.Value.Project)),
        Budget = Budget, ShowReversed = ShowReversed, CorrectionDefault = CorrectionDefault, Notes = Notes,
        Views = Views, Analyses = Analyses, ColumnPrefs = ColumnPrefs,
        VatEntries = Rows(VatEntries, skipDbBacked), VatPeriods = Rows(VatPeriods, skipDbBacked), VatReturns = Rows(VatReturns, skipDbBacked), WhtEntries = Rows(WhtEntries, skipDbBacked),
        CvEntries = skipDbBacked && CvEntries is Tables.IDbBacked ? new() : CvEntries.ScanAll().ToList(), DtlEntries = Rows(DtlEntries, skipDbBacked), BankEntries = Rows(BankEntries, skipDbBacked), BankRecs = Rows(BankRecs, skipDbBacked), Reminders = Rows(Reminders, skipDbBacked),
        FinChargeMemos = Rows(FinChargeMemos, skipDbBacked), ExchAdjRegisters = Rows(ExchAdjRegisters, skipDbBacked), Format = GlSnapshot.CurrentFormat
    };

    /// rowsInStore: used when the direct store loads - the rows of the database table objects are already in the database, so they are not filled in (nor cleared). Other calls (restoring a backup, copying a book) must write the rows in the snapshot into the tables.
    public void FromSnapshot(GlSnapshot s, bool rowsInStore = false)
    {
        M = s.M;
        M.NoteDrafts ??= new Tables.MemNoteDraftTable();
        M.ReturnOrders ??= new Tables.MemReturnOrderTable();
        M.WriteSetupDefaults();
        Load(Docs, s.Docs, rowsInStore);
        Load(Entries, s.Entries, rowsInStore);
        Load(Registers, s.Registers, rowsInStore);
        Load(Iles, s.Iles, rowsInStore);
        Load(Values, s.Values, rowsInStore);
        AllowFrom = s.AllowFrom; AllowTo = s.AllowTo;
        ClosedMonths.Clear(); foreach (var m in s.ClosedMonths ?? []) ClosedMonths.Add(m);
        Info.Clear(); foreach (var (k, v) in s.Info) Info[k] = v;
        if (!(rowsInStore && ItemDims is Tables.IDbBacked)) ItemDims.ReplaceAll(s.ItemDims.Select(kv => KeyValuePair.Create(kv.Key, (kv.Value.Dept, kv.Value.Project))));
        if (!(rowsInStore && ContactDims is Tables.IDbBacked)) ContactDims.ReplaceAll(s.ContactDims.Select(kv => KeyValuePair.Create(kv.Key, (kv.Value.Dept, kv.Value.Project))));
        Budget.Clear(); Budget.AddRange(s.Budget);
        ShowReversed = s.ShowReversed;
        CorrectionDefault = s.CorrectionDefault;
        Notes.Clear(); Notes.AddRange(s.Notes);
        Views.Clear(); Views.AddRange(s.Views ?? []);
        Analyses.Clear(); Analyses.AddRange(s.Analyses ?? []);
        ColumnPrefs.Clear(); foreach (var (k, v) in s.ColumnPrefs ?? new()) ColumnPrefs[k] = v;
        Load(VatEntries, s.VatEntries ?? [], rowsInStore);
        Load(VatPeriods, s.VatPeriods ?? [], rowsInStore);
        Load(VatReturns, s.VatReturns ?? [], rowsInStore);
        Load(WhtEntries, s.WhtEntries ?? [], rowsInStore);
        if (!(rowsInStore && CvEntries is Tables.IDbBacked)) CvEntries.ReplaceAll(s.CvEntries ?? []);
        Load(DtlEntries, s.DtlEntries ?? [], rowsInStore);
        Load(BankEntries, s.BankEntries ?? [], rowsInStore);
        Load(BankRecs, s.BankRecs ?? [], rowsInStore);
        Load(Reminders, s.Reminders ?? [], rowsInStore);
        Load(FinChargeMemos, s.FinChargeMemos ?? [], rowsInStore);
        Load(ExchAdjRegisters, s.ExchAdjRegisters ?? [], rowsInStore);
        _undo.Clear();
        if (rowsInStore) BindMaster?.Invoke(M);
        using var _ = Money.Scope(M.Company.AmountDecimals);
        RestoreCounters(rowsInStore);
        FinReports.Seed(this);
    }
}
