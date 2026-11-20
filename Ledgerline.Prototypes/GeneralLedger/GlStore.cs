using System.Text.Encodings.Web;
using System.Text.Json;
using Ledgerline.Prototypes.InventoryBuckets;

namespace Ledgerline.Prototypes.GeneralLedger;

public record DimPair(string? Dept, string? Project);

/// Everything the G/L book holds, as plain data for one JSON file.
public class GlSnapshot
{
    // master data
    public bool InventoryEnabled { get; set; }
    public List<Account> Accounts { get; set; } = new();
    public List<TagGroup> Groups { get; set; } = new();
    public List<TagNode> Nodes { get; set; } = new();
    public Dictionary<BucketKind, int> BucketGroup { get; set; } = new();
    public List<NamedRow> BusinessPostingGroups { get; set; } = new();
    public List<NamedRow> BusinessTaxGroups { get; set; } = new();
    public List<NamedRow> Locations { get; set; } = new();
    public List<Contact> Contacts { get; set; } = new();
    public List<TaxCode> TaxCodes { get; set; } = new();
    public List<Bucket> Buckets { get; set; } = new();
    public List<AssignRule> Rules { get; set; } = new();
    public List<Item> Items { get; set; } = new();
    public int ReceivableAccountId { get; set; }
    public int PayableAccountId { get; set; }
    // ledger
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
    public List<string> Notes { get; set; } = new();
}

/// Saves the whole book to data/book.json after every write, and loads it at startup.
public static class GlStore
{
    public static string FilePath { get; } = Path.Combine(Directory.GetCurrentDirectory(), "data", "book.json");

    static readonly JsonSerializerOptions Options = new()
    {
        IncludeFields = true, // value tuples (recurring runs)
        WriteIndented = false,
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
            if (s == null) return false;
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
        InventoryEnabled = M.InventoryEnabled, Accounts = M.Accounts, Groups = M.Groups, Nodes = M.Nodes, BucketGroup = M.BucketGroup,
        BusinessPostingGroups = M.BusinessPostingGroups, BusinessTaxGroups = M.BusinessTaxGroups, Locations = M.Locations,
        Contacts = M.Contacts, TaxCodes = M.TaxCodes, Buckets = M.Buckets, Rules = M.Rules, Items = M.Items,
        ReceivableAccountId = M.ReceivableAccountId, PayableAccountId = M.PayableAccountId,
        Docs = Docs, Entries = Entries, Registers = Registers, Iles = Iles, Values = Values,
        AllowFrom = AllowFrom, AllowTo = AllowTo, Info = Info,
        ItemDims = ItemDims.ToDictionary(kv => kv.Key, kv => new DimPair(kv.Value.Dept, kv.Value.Project)),
        ContactDims = ContactDims.ToDictionary(kv => kv.Key, kv => new DimPair(kv.Value.Dept, kv.Value.Project)),
        Recurring = RecurringLines, Budget = Budget, ShowReversed = ShowReversed, Notes = Notes
    };

    public void FromSnapshot(GlSnapshot s)
    {
        // Master data into a fresh, empty Book.
        var m = new Book();
        m.ResetEmpty();
        m.InventoryEnabled = s.InventoryEnabled;
        void Fill<T>(List<T> to, List<T> from) { to.Clear(); to.AddRange(from); }
        Fill(m.Accounts, s.Accounts); Fill(m.Groups, s.Groups); Fill(m.Nodes, s.Nodes);
        m.BucketGroup.Clear(); foreach (var (k, v) in s.BucketGroup) m.BucketGroup[k] = v;
        Fill(m.BusinessPostingGroups, s.BusinessPostingGroups); Fill(m.BusinessTaxGroups, s.BusinessTaxGroups);
        Fill(m.Locations, s.Locations); Fill(m.Contacts, s.Contacts); Fill(m.TaxCodes, s.TaxCodes);
        Fill(m.Buckets, s.Buckets); Fill(m.Rules, s.Rules); Fill(m.Items, s.Items);
        m.ReceivableAccountId = s.ReceivableAccountId; m.PayableAccountId = s.PayableAccountId;
        var ids = s.Accounts.Select(x => x.Id).Concat(s.Groups.Select(x => x.Id)).Concat(s.Nodes.Select(x => x.Id))
            .Concat(s.BusinessPostingGroups.Select(x => x.Id)).Concat(s.BusinessTaxGroups.Select(x => x.Id))
            .Concat(s.Locations.Select(x => x.Id)).Concat(s.Contacts.Select(x => x.Id)).Concat(s.TaxCodes.Select(x => x.Id))
            .Concat(s.Buckets.Select(x => x.Id)).Concat(s.Rules.Select(x => x.Id)).Concat(s.Items.Select(x => x.Id));
        m.BumpIds(ids.DefaultIfEmpty(0).Max());
        M = m;

        // Ledger.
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
        Notes.Clear(); Notes.AddRange(s.Notes);
        RestoreCounters();
    }
}
