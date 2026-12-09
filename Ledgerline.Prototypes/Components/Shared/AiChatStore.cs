using System.Text.Json;

namespace Ledgerline.Prototypes.Components.Shared;

/// One AI conversation on the home page: who said what, in order.
public sealed class AiChat
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Book { get; set; } = "";
    public string Title { get; set; } = "";
    public DateTime Updated { get; set; } = DateTime.Now;
    public List<AiChatMsg> Messages { get; set; } = new();
}

/// Failed: an error or a stopped answer, shown but not sent back to the AI as history.
public sealed record AiChatMsg(string Role, string Text, DateTime At, bool Failed = false);

/// The home page's conversation history, kept in data/ai-chats.json next to the book.
public static class AiChatStore
{
    static readonly object Gate = new();
    static List<AiChat>? _all;
    static string File => Path.Combine(Directory.GetCurrentDirectory(), "data", "ai-chats.json");
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// Unsent text in the box, per conversation ("" = a new one): kept while the app runs, not saved to the file.
    public static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> Drafts = new();

    static List<AiChat> All()
    {
        if (_all != null) return _all;
        try { _all = System.IO.File.Exists(File) ? JsonSerializer.Deserialize<List<AiChat>>(System.IO.File.ReadAllText(File)) ?? new() : new(); }
        catch { _all = new(); }
        return _all;
    }

    /// This book's conversations, newest first.
    public static List<AiChat> List(string book)
    {
        lock (Gate) return All().Where(c => c.Book == book).OrderByDescending(c => c.Updated).ToList();
    }

    public static AiChat? Get(string id)
    {
        lock (Gate) return All().FirstOrDefault(c => c.Id == id);
    }

    public static void Save(AiChat chat)
    {
        lock (Gate)
        {
            var all = All();
            chat.Updated = DateTime.Now;
            if (!all.Contains(chat)) all.Add(chat);
            Write(all);
        }
    }

    /// A new title only; the conversation keeps its place in the history (Updated is not touched).
    public static void Rename(string id, string title)
    {
        lock (Gate)
        {
            var all = All();
            var chat = all.FirstOrDefault(c => c.Id == id);
            if (chat == null) return;
            chat.Title = title;
            Write(all);
        }
    }

    public static void Delete(string id)
    {
        lock (Gate)
        {
            var all = All();
            all.RemoveAll(c => c.Id == id);
            Write(all);
        }
    }

    static void Write(List<AiChat> all)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(File)!);
        System.IO.File.WriteAllText(File, JsonSerializer.Serialize(all, Json));
    }
}
