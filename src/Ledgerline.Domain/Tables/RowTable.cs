using System.Text.Json;
using System.Text.Json.Serialization;

namespace Ledgerline.Domain.Tables;

/// Tables with random numbers that can be deleted (draft documents, orders, master data ...): no "row number = position", rows are found by Id / No.
/// Business code only uses the query shapes each table provides; enumerating the whole table only goes through ScanAll().
public interface IRowTable<T> where T : class
{
    int Count { get; }
    void Add(T row);
    bool Remove(T row);
    /// Full table scan. The caller must record it in the progress file as "remaining full table scan".
    IEnumerable<T> ScanAll();
    /// Replace the whole table (used for loading a snapshot and resetting the ledger).
    void ReplaceAll(IEnumerable<T> rows);
}

/// The reflection-based whole-book check (where accounts / items are used) has to read every table as a sequence of rows: the non-generic full-scan entry.
public interface IRowScan
{
    IEnumerable<object> ScanRows();
}

/// Row table of the database implementation: replace its own content with the rows of another (in-memory) table (when the ledger is reset M is renewed, and the database table object is kept and cleared to the rows of the starting data).
public interface IRowReplace
{
    void ReplaceRows(IEnumerable<object> rows);
}

/// The common part of the in-memory implementation.
public abstract class MemRowTable<T> : IRowTable<T>, IRowScan where T : class
{
    protected readonly List<T> Rows = new();
    public int Count => Rows.Count;
    public void Add(T row) => Rows.Add(row);
    public bool Remove(T row) => Rows.Remove(row);
    public IEnumerable<T> ScanAll() => Rows;
    public IEnumerable<object> ScanRows() => Rows;
    public void ReplaceAll(IEnumerable<T> rows) { Rows.Clear(); Rows.AddRange(rows); }

    /// Draft numbering: the largest sequence in prefix-sequence + 1 (the in-memory implementation scans the whole table; the database implementation takes max + 1, inside the book lock).
    protected int NextSeqCore(Func<T, string> no, string prefix, bool ignoreCase)
    {
        var p = prefix + "-";
        return Rows.Select(no).Where(x => ignoreCase ? x.StartsWith(p, StringComparison.OrdinalIgnoreCase) : x.StartsWith(p))
            .Select(x => int.TryParse(x[p.Length..], out var n) ? n : 0).DefaultIfEmpty(0).Max() + 1;
    }
}

/// Table objects are serialized with JSON inside M (BcMaster): written as exactly the same array as the original List, and read back into the in-memory implementation.
/// The table attribute used on BcMaster: [JsonConverter(typeof(RowTableJson))].
public sealed class RowTableJson : JsonConverterFactory
{
    public override bool CanConvert(Type t) => ElementOf(t) != null;

    static Type? ElementOf(Type t) =>
        t.GetInterfaces().Concat([t]).Where(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IRowTable<>))
            .Select(i => i.GetGenericArguments()[0]).FirstOrDefault();

    public override JsonConverter CreateConverter(Type t, JsonSerializerOptions options)
    {
        var elem = ElementOf(t)!;
        var impl = t.IsInterface || t.IsAbstract
            ? typeof(RowTableJson).Assembly.GetTypes().Single(x => x is { IsClass: true, IsAbstract: false } && t.IsAssignableFrom(x))
            : t;
        return (JsonConverter)Activator.CreateInstance(typeof(Conv<,>).MakeGenericType(t, elem), impl)!;
    }

    sealed class Conv<TTable, T>(Type impl) : JsonConverter<TTable> where TTable : class, IRowTable<T> where T : class
    {
        public override TTable? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            var list = JsonSerializer.Deserialize<List<T>>(ref reader, options) ?? new List<T>();
            var table = (TTable)Activator.CreateInstance(impl)!;
            table.ReplaceAll(list);
            return table;
        }
        public override void Write(Utf8JsonWriter writer, TTable value, JsonSerializerOptions options) =>
            JsonSerializer.Serialize(writer, value.ScanAll().ToList(), options);
    }
}
