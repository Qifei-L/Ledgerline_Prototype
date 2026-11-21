using System.Text.Encodings.Web;
using System.Text.Json;

namespace Ledgerline.Prototypes.GeneralLedger;

public record DimPair(string? Dept, string? Project);

/// Everything the G/L book holds, as plain data for one JSON file.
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
    public Dictionary<int, AccInfo> Info { get; set; } = new();
    public Dictionary<int, DimPair> ItemDims { get; set; } = new();
    public Dictionary<int, DimPair> ContactDims { get; set; } = new();
    public List<Recurring> Recurring { get; set; } = new();
    public List<BudgetEntry> Budget { get; set; } = new();
    public bool ShowReversed { get; set; }
    public bool CorrectionDefault { get; set; }
    public List<string> Notes { get; set; } = new();
    public List<JournalBatch> Batches { get; set; } = new();
    public List<PostedJournalLine> PostedJournals { get; set; } = new();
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
    /// Unposted purchase documents (drafts) and their number series; absent in older books (= none).
    public List<PurchDraft> PurchDrafts { get; set; } = new();
    public Dictionary<string, int> PurchSeq { get; set; } = new();
    /// 存货第二期: item journal batches (商品 / 实物库存 / 重分类), transfer orders and their number series; absent in older books (= none).
    public List<ItemJnlBatch> ItemJnlBatches { get; set; } = new();
    public List<TransferOrder> TransferOrders { get; set; } = new();
    public Dictionary<string, int> InvSeq { get; set; } = new();
    /// 存货第三期 A: revaluation journal batches (Revaluation.cs); absent in older books (= none).
    public List<RevalBatch>? RevalBatches { get; set; }
    /// 补货计划 (Planning.cs): stockkeeping units and requisition worksheets; absent in older books (= none) and not written while empty.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public PlanningData? Planning { get; set; }
    /// 组装单 (Assembly.cs): open assembly orders; absent in older books (= none) and not written while empty.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<AssemblyOrder>? AssemblyOrders { get; set; }
    /// 库位和预留 (Warehouse.cs, Reservations.cs): bins, bin contents, warehouse entries, reservation entries; absent in older books (= none)
    /// and not written while empty.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public WhseData? Warehouse { get; set; }
    /// 总账 - 商品分类账关系 and 过账值分录到总账 (InventoryPosting.cs): absent in older books (= none; their relations are worked out
    /// when asked) and not written while empty.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<GlItemRelation>? GlItemRelations { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<PostValueEntryToGl>? PostValueEntryToGl { get; set; }
    /// Book format: a book saved by an older format (before customer / vendor / bank ledgers, before the full customer / vendor cards) is rebuilt from the starter data.
    public int Format { get; set; }
    public const int CurrentFormat = 4;
}

/// Saves the open company's book after every write, and loads it at startup. Each company is its own file
/// (the default company keeps data/book.json; the others data/book-TH.json, ...); data/company.txt says which one is open.
public static class GlStore
{
    static readonly string Dir = Path.Combine(Directory.GetCurrentDirectory(), "data");
    static string CurrentFile => Path.Combine(Dir, "company.txt");
    static string? _current;

    /// The open company's code.
    public static string Current
    {
        get => _current ??= File.Exists(CurrentFile) ? File.ReadAllText(CurrentFile).Trim() is { Length: > 0 } c ? c : "DEMO" : "DEMO";
        set { _current = value; Directory.CreateDirectory(Dir); File.WriteAllText(CurrentFile, value); }
    }

    public static string FileOf(string code) => Path.Combine(Dir, code == "DEMO" ? "book.json" : $"book-{code}.json");
    public static string FilePath => FileOf(Current);

    static readonly JsonSerializerOptions Options = new()
    {
        IncludeFields = true, // value tuples (recurring runs)
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static void Save(GlBook gl)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        var tmp = FilePath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(gl.ToSnapshot(), Options));
        File.Move(tmp, FilePath, overwrite: true);
    }

    public static bool TryLoad(GlBook gl)
    {
        if (!File.Exists(FilePath)) return false;
        try
        {
            var s = JsonSerializer.Deserialize<GlSnapshot>(File.ReadAllText(FilePath), Options);
            if (s == null || s.M.Accounts.Count == 0) return false;
            if (s.Format < GlSnapshot.CurrentFormat) { Console.WriteLine($"{FilePath} 是旧格式，按初始数据重建。"); return false; }
            gl.FromSnapshot(s);
            return true;
        }
        catch (Exception e) when (e is JsonException or NotSupportedException or InvalidOperationException)
        {
            Console.WriteLine($"读不了 {FilePath}（{e.Message}），改用演示账簿。");
            return false;
        }
    }
}

public partial class GlBook
{
    public GlSnapshot ToSnapshot() => new()
    {
        M = M, Docs = Docs, Entries = Entries, Registers = Registers, Iles = Iles, Values = Values,
        AllowFrom = AllowFrom, AllowTo = AllowTo, Info = Info,
        ItemDims = ItemDims.ToDictionary(kv => kv.Key, kv => new DimPair(kv.Value.Dept, kv.Value.Project)),
        ContactDims = ContactDims.ToDictionary(kv => kv.Key, kv => new DimPair(kv.Value.Dept, kv.Value.Project)),
        Recurring = RecurringLines, Budget = Budget, ShowReversed = ShowReversed, CorrectionDefault = CorrectionDefault, Notes = Notes,
        Batches = Batches, PostedJournals = PostedJournals, Views = Views, Analyses = Analyses, ColumnPrefs = ColumnPrefs,
        VatEntries = VatEntries, VatPeriods = VatPeriods, VatReturns = VatReturns, WhtEntries = WhtEntries,
        CvEntries = CvEntries, DtlEntries = DtlEntries, BankEntries = BankEntries, BankRecs = BankRecs, Reminders = Reminders,
        FinChargeMemos = FinChargeMemos, ExchAdjRegisters = ExchAdjRegisters, PurchDrafts = PurchDrafts, PurchSeq = PurchSeq,
        ItemJnlBatches = ItemJnlBatches, TransferOrders = TransferOrders, InvSeq = InvSeq, RevalBatches = RevalBatches.Count == 0 ? null : RevalBatches, Planning = Plan.IsEmpty ? null : Plan,
        AssemblyOrders = AssemblyOrders.Count == 0 ? null : AssemblyOrders, Warehouse = Whse.IsEmpty ? null : Whse,
        GlItemRelations = GlItemRelations.Count == 0 ? null : GlItemRelations, PostValueEntryToGl = CostQueue.Count == 0 ? null : CostQueue, Format = GlSnapshot.CurrentFormat
    };

    public void FromSnapshot(GlSnapshot s)
    {
        M = s.M;
        Docs.Clear(); Docs.AddRange(s.Docs);
        Entries.Clear(); Entries.AddRange(s.Entries);
        Registers.Clear(); Registers.AddRange(s.Registers);
        Iles.Clear(); Iles.AddRange(s.Iles);
        Values.Clear(); Values.AddRange(s.Values);
        AllowFrom = s.AllowFrom; AllowTo = s.AllowTo;
        Info.Clear(); foreach (var (k, v) in s.Info) Info[k] = v;
        ItemDims.Clear(); foreach (var (k, v) in s.ItemDims) ItemDims[k] = (v.Dept, v.Project);
        ContactDims.Clear(); foreach (var (k, v) in s.ContactDims) ContactDims[k] = (v.Dept, v.Project);
        RecurringLines.Clear(); RecurringLines.AddRange(s.Recurring);
        Budget.Clear(); Budget.AddRange(s.Budget);
        ShowReversed = s.ShowReversed;
        CorrectionDefault = s.CorrectionDefault;
        Notes.Clear(); Notes.AddRange(s.Notes);
        Batches.Clear(); Batches.AddRange(s.Batches);
        PostedJournals.Clear(); PostedJournals.AddRange(s.PostedJournals);
        Views.Clear(); Views.AddRange(s.Views ?? []);
        Analyses.Clear(); Analyses.AddRange(s.Analyses ?? []);
        ColumnPrefs.Clear(); foreach (var (k, v) in s.ColumnPrefs ?? new()) ColumnPrefs[k] = v;
        VatEntries.Clear(); VatEntries.AddRange(s.VatEntries ?? []);
        VatPeriods.Clear(); VatPeriods.AddRange(s.VatPeriods ?? []);
        VatReturns.Clear(); VatReturns.AddRange(s.VatReturns ?? []);
        WhtEntries.Clear(); WhtEntries.AddRange(s.WhtEntries ?? []);
        CvEntries.Clear(); CvEntries.AddRange(s.CvEntries ?? []);
        DtlEntries.Clear(); DtlEntries.AddRange(s.DtlEntries ?? []);
        BankEntries.Clear(); BankEntries.AddRange(s.BankEntries ?? []);
        BankRecs.Clear(); BankRecs.AddRange(s.BankRecs ?? []);
        Reminders.Clear(); Reminders.AddRange(s.Reminders ?? []);
        FinChargeMemos.Clear(); FinChargeMemos.AddRange(s.FinChargeMemos ?? []);
        ExchAdjRegisters.Clear(); ExchAdjRegisters.AddRange(s.ExchAdjRegisters ?? []);
        PurchDrafts.Clear(); PurchDrafts.AddRange(s.PurchDrafts ?? []);
        PurchSeq.Clear(); foreach (var (k, v) in s.PurchSeq ?? new()) PurchSeq[k] = v;
        ItemJnlBatches.Clear(); ItemJnlBatches.AddRange(s.ItemJnlBatches ?? []);
        TransferOrders.Clear(); TransferOrders.AddRange(s.TransferOrders ?? []);
        InvSeq.Clear(); foreach (var (k, v) in s.InvSeq ?? new()) InvSeq[k] = v;
        RevalBatches.Clear(); RevalBatches.AddRange(s.RevalBatches ?? []);
        Plan = s.Planning ?? new();
        AssemblyOrders.Clear(); AssemblyOrders.AddRange(s.AssemblyOrders ?? []);
        Whse = s.Warehouse ?? new();
        GlItemRelations.Clear(); GlItemRelations.AddRange(s.GlItemRelations ?? []);
        CostQueue.Clear(); CostQueue.AddRange(s.PostValueEntryToGl ?? []);
        _undo.Clear();
        Money.Decimals = M.Company.AmountDecimals;
        RestoreCounters();
        // Books saved before financial reports existed get the starter report (setup data only; no entries change).
        FinReports.Seed(this);
        // 标准成本: CN books get the purchase variance account on their inventory posting setup (setup only; no entries change).
        StandardCostSetup.Ensure(this);
    }
}
