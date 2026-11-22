using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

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
    public List<BudgetEntry> Budget { get; set; } = new();
    public bool ShowReversed { get; set; }
    public bool CorrectionDefault { get; set; }
    public List<JournalBatch> Batches { get; set; } = new();
    public List<PostedJournalLine> PostedJournals { get; set; } = new();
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
    /// Unposted purchase documents (drafts).
    public List<PurchDraft> PurchDrafts { get; set; } = new();
    /// Books saved before number series: the last purchase document number per prefix, read once on load (NoSeriesStarter).
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public Dictionary<string, int>? PurchSeq { get; set; }
    /// 存货第二期: item journal batches (商品 / 实物库存 / 重分类), transfer orders and their number series.
    public List<ItemJnlBatch> ItemJnlBatches { get; set; } = new();
    public List<TransferOrder> TransferOrders { get; set; } = new();
    public Dictionary<string, int> InvSeq { get; set; } = new();
    /// 存货第三期 A: revaluation journal batches (Revaluation.cs).
    public List<RevalBatch> RevalBatches { get; set; } = new();
    /// 补货计划 (Planning.cs): stockkeeping units and requisition worksheets.
    public PlanningData Planning { get; set; } = new();
    /// 组装单 (Assembly.cs): open assembly orders.
    public List<AssemblyOrder> AssemblyOrders { get; set; } = new();
    /// 库位和预留 (Warehouse.cs, Reservations.cs): bins, bin contents, warehouse entries, reservation entries.
    public WhseData Warehouse { get; set; } = new();
    /// 总账 - 商品分类账关系 and 过账值分录到总账 (InventoryPosting.cs).
    public List<GlItemRelation> GlItemRelations { get; set; } = new();
    public List<PostValueEntryToGl> PostValueEntryToGl { get; set; } = new();
    /// Book format: a book saved in any other format is not read (the demo book is rebuilt instead).
    public int Format { get; set; }
    public const int CurrentFormat = 5;
}

/// Saves the open company's book after every write, and loads it at startup. Each company is its own file
/// (data/book-KH.json, ...); data/company.txt says which one is open (missing, or a company that no longer exists: the default company).
public static class GlStore
{
    static readonly string Dir = Path.Combine(Directory.GetCurrentDirectory(), "data");
    static string CurrentFile => Path.Combine(Dir, "company.txt");
    static string? _current;

    /// The open company's code.
    public static string Current
    {
        get => _current ??= File.Exists(CurrentFile) && File.ReadAllText(CurrentFile).Trim() is { Length: > 0 } c
            && Demo.Companies.All.Any(x => x.Code.Equals(c, StringComparison.OrdinalIgnoreCase)) ? c : Demo.Companies.Default;
        set { _current = value; Directory.CreateDirectory(Dir); File.WriteAllText(CurrentFile, value); }
    }

    public static string FileOf(string code) => Path.Combine(Dir, $"book-{code}.json");
    public static string FilePath => FileOf(Current);

    static readonly JsonSerializerOptions Options = new()
    {
        IncludeFields = true, // public fields and value tuples
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() } // enums by name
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
            if (s.Format != GlSnapshot.CurrentFormat) { Console.WriteLine($"{FilePath} 的格式不是 {GlSnapshot.CurrentFormat}，改用演示账簿。"); return false; }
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
        Budget = Budget, ShowReversed = ShowReversed, CorrectionDefault = CorrectionDefault,
        Batches = Batches, PostedJournals = PostedJournals,
        VatEntries = VatEntries, VatPeriods = VatPeriods, VatReturns = VatReturns, WhtEntries = WhtEntries,
        CvEntries = CvEntries, DtlEntries = DtlEntries, BankEntries = BankEntries, BankRecs = BankRecs, Reminders = Reminders,
        FinChargeMemos = FinChargeMemos, ExchAdjRegisters = ExchAdjRegisters, PurchDrafts = PurchDrafts,
        ItemJnlBatches = ItemJnlBatches, TransferOrders = TransferOrders, InvSeq = InvSeq, RevalBatches = RevalBatches, Planning = Plan,
        AssemblyOrders = AssemblyOrders, Warehouse = Whse, GlItemRelations = GlItemRelations, PostValueEntryToGl = CostQueue, Format = GlSnapshot.CurrentFormat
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
        Budget.Clear(); Budget.AddRange(s.Budget);
        ShowReversed = s.ShowReversed;
        CorrectionDefault = s.CorrectionDefault;
        Batches.Clear(); Batches.AddRange(s.Batches);
        PostedJournals.Clear(); PostedJournals.AddRange(s.PostedJournals);
        VatEntries.Clear(); VatEntries.AddRange(s.VatEntries);
        VatPeriods.Clear(); VatPeriods.AddRange(s.VatPeriods);
        VatReturns.Clear(); VatReturns.AddRange(s.VatReturns);
        WhtEntries.Clear(); WhtEntries.AddRange(s.WhtEntries);
        CvEntries.Clear(); CvEntries.AddRange(s.CvEntries);
        DtlEntries.Clear(); DtlEntries.AddRange(s.DtlEntries);
        BankEntries.Clear(); BankEntries.AddRange(s.BankEntries);
        BankRecs.Clear(); BankRecs.AddRange(s.BankRecs);
        Reminders.Clear(); Reminders.AddRange(s.Reminders);
        FinChargeMemos.Clear(); FinChargeMemos.AddRange(s.FinChargeMemos);
        ExchAdjRegisters.Clear(); ExchAdjRegisters.AddRange(s.ExchAdjRegisters);
        PurchDrafts.Clear(); PurchDrafts.AddRange(s.PurchDrafts);
        ItemJnlBatches.Clear(); ItemJnlBatches.AddRange(s.ItemJnlBatches);
        TransferOrders.Clear(); TransferOrders.AddRange(s.TransferOrders);
        InvSeq.Clear(); foreach (var (k, v) in s.InvSeq) InvSeq[k] = v;
        RevalBatches.Clear(); RevalBatches.AddRange(s.RevalBatches);
        Plan = s.Planning;
        AssemblyOrders.Clear(); AssemblyOrders.AddRange(s.AssemblyOrders);
        Whse = s.Warehouse;
        GlItemRelations.Clear(); GlItemRelations.AddRange(s.GlItemRelations);
        CostQueue.Clear(); CostQueue.AddRange(s.PostValueEntryToGl);
        _undo.Clear();
        Money.Decimals = M.Company.AmountDecimals;
        Demo.NoSeriesStarter.Ensure(this, UsedNos(s));
        M.SalesSeq = null;
        RestoreCounters();
    }

    /// The numbers a loaded book already uses, so number series added on load continue after them: documents, journal documents,
    /// drafts, customer / vendor numbers, and the old per-prefix draft counters (PO-007, SDI-015).
    List<string> UsedNos(GlSnapshot s) =>
    [
        .. Docs.Select(d => d.No), .. PostedJournals.Select(l => l.DocNo), .. PurchDrafts.Select(d => d.No), .. SalesDrafts.Select(d => d.No),
        .. M.Contacts.Select(c => c.Cust.No), .. M.Contacts.Select(c => c.Vend.No),
        .. (s.PurchSeq ?? []).Select(kv => $"{kv.Key}-{kv.Value:000}"), .. (M.SalesSeq ?? []).Select(kv => $"{kv.Key}-{kv.Value:000}")
    ];
}
