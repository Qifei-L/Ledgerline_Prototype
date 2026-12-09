using System.Text.Encodings.Web;
using System.Text.Json;
using Ledgerline.Domain.Abstractions.BookStore;
using Ledgerline.Domain.GeneralLedger;

namespace Ledgerline.Infrastructure.BookStore;

/// File-backed JSON snapshot persistence for company books (`data/book.json`, `data/book-{CODE}.json`).
public sealed class JsonBookStore : IBookStore
{
    static readonly JsonSerializerOptions Options = new()
    {
        IncludeFields = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    readonly string _dir;
    string CurrentFile => Path.Combine(_dir, "company.txt");
    string? _current;

    public JsonBookStore(string? dataDirectory = null)
    {
        _dir = dataDirectory ?? Path.Combine(Directory.GetCurrentDirectory(), "data");
    }

    public string CurrentCompany
    {
        get => _current ??= File.Exists(CurrentFile)
            ? File.ReadAllText(CurrentFile).Trim() is { Length: > 0 } c ? c : "DEMO"
            : "DEMO";
        set
        {
            _current = value;
            Directory.CreateDirectory(_dir);
            File.WriteAllText(CurrentFile, value);
        }
    }

    public string FileOf(string code) =>
        Path.Combine(_dir, code == "DEMO" ? "book.json" : $"book-{code}.json");

    string CurrentBookPath => FileOf(CurrentCompany);

    public bool Exists(string companyCode) => File.Exists(FileOf(companyCode));

    public void Save(GlBook book)
    {
        var path = CurrentBookPath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(book.ToSnapshot(), Options));
        File.Move(tmp, path, overwrite: true);
    }

    public bool TryLoad(GlBook book)
    {
        var path = CurrentBookPath;
        if (!File.Exists(path)) return false;
        try
        {
            var snap = JsonSerializer.Deserialize<GlSnapshot>(File.ReadAllText(path), Options);
            if (snap == null || snap.M.Accounts.Count == 0) return false;
            if (snap.Format < GlSnapshot.CurrentFormat)
            {
                Console.WriteLine($"{path} uses an older snapshot format; rebuilding from starter data.");
                return false;
            }
            book.FromSnapshot(snap);
            return true;
        }
        catch (Exception e) when (e is JsonException or NotSupportedException or InvalidOperationException)
        {
            Console.WriteLine($"Failed to read {path} ({e.Message}); falling back to starter book.");
            return false;
        }
    }
}
