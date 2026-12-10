namespace Ledgerline.Domain.Tables;

// Big table objects: the ledger's big collections (entries, documents, items, parties ...) are no longer exposed to business code as a List.
// Business code can only use the query shapes each table provides (by number, by document, by account + date, by party ...), Add, and Touch before changing in place.
// Each table has two implementations: the in-memory implementation (in Domain, for json mode, DemoBook seeding and as a comparison baseline) and the database implementation (in Infrastructure, reads rows on demand and writes back in the same transaction).

/// For undo: when rolling back to the mark, cut off the appended rows. The in-memory implementation trims the tail; the database implementation does not use it (failure = transaction rollback / SAVEPOINT).
public interface IAppendable
{
    int Count { get; }
    void TrimTo(int count);
}

/// An append-only table: row number = position (the No of row n is n).
public interface IAppendTable<T> : IAppendable where T : class
{
    /// The No of the next row (= Count + 1; the database implementation takes max + 1 inside the transaction).
    int NextNo => Count + 1;
    void Add(T row);
    /// Get a row by No; null if none.
    T? Find(int no);
    /// The last row; null if none.
    T? Last();
    /// Full table scan. Only used where the list has decided a whole table is really needed; the caller must record it in the report as "remaining full table scan".
    IEnumerable<T> ScanAll();
    /// Replace the whole table (used for loading a snapshot and resetting the ledger).
    void ReplaceAll(IEnumerable<T> rows);
    /// Rows appended after the mark (No > count): used by trial posting and undo.
    IReadOnlyList<T> After(int count);
}

/// Treat a List as an undoable append table (collections not yet replaced by table objects, a transitional use).
public sealed class ListAppendable<T>(List<T> list) : IAppendable
{
    public int Count => list.Count;
    public void TrimTo(int count) { while (list.Count > count) list.RemoveAt(list.Count - 1); }
}

/// The common part of the in-memory implementation: one List, position = number. The in-memory implementation of each table inherits it and adds its own query shapes.
public abstract class MemAppendTable<T> : IAppendTable<T> where T : class
{
    protected readonly List<T> Rows = new();
    public int Count => Rows.Count;
    public void Add(T row) => Rows.Add(row);
    public T? Find(int no) => no >= 1 && no <= Rows.Count ? Rows[no - 1] : null;
    /// Get a row by number; a number out of range throws ArgumentOutOfRangeException (same as the earlier List index).
    public T Get(int no) => Rows[no - 1];
    public T? Last() => Rows.Count == 0 ? null : Rows[^1];
    public IEnumerable<T> ScanAll() => Rows;
    public virtual void ReplaceAll(IEnumerable<T> rows) { Rows.Clear(); Rows.AddRange(rows); }
    public virtual void TrimTo(int count) { while (Rows.Count > count) Rows.RemoveAt(Rows.Count - 1); }
    /// Rows appended after the mark (used by trial posting and undo).
    public IReadOnlyList<T> After(int count) => Rows.Skip(count).ToList();
}

/// A helper for global search to pre-filter candidates in the database: the database can only compare in lower case when the search term has no "non-ASCII letters whose case differs" (the database's lower case only handles ASCII), otherwise no pre-filtering.
public static class SearchPrefilter
{
    public static bool CanUse(string term) => !term.Any(ch => ch > 127 && char.IsLetter(ch) && char.ToLowerInvariant(ch) != char.ToUpperInvariant(ch));
}
