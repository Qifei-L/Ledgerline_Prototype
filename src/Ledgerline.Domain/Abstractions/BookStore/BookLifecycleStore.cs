namespace Ledgerline.Domain.Abstractions.BookStore;

/// "Data other than the ledger snapshot" in the whole-book lifecycle (postgres mode: all business module tables in the book schema other than the ledger snapshot tables):
/// copying a book, resetting a book, backup and restore, changing the book code and deleting a book all have to carry them.
/// The ledger snapshot itself still goes through IBookStore; this only handles the module tables, the rows in the management database that point to this book, and the mapping between the book code and the storage area (schema) name.
/// json / pure in-memory mode uses NoBookLifecycleStore: it does nothing, as before.
public interface IBookLifecycleStore
{
    /// Whether the book's data is stored in a database (true in postgres mode; false in json / pure in-memory mode).
    bool Persistent { get; }

    /// Whether this code can be used for a book: if it is the same area name in the database as another book (such as A-B and A_B), or the database has a leftover area that nobody claimed, a conflict is thrown.
    /// excludeBookId = the book whose code is being changed (its own area does not count as a conflict).
    void CheckCodeFree(string code, int? excludeBookId = null);

    /// Copy a book: copy the module table data of the source book into the new book (the id columns and references of the new book are renumbered, and the book number is replaced with the new book's).
    /// When includeTransactions = false only the setup tables are copied (numbering rules, approval rules, BOM, bins etc.), and the numbering rules carried over do not carry "which number has been used up to".
    void CopyModuleData(int sourceBookId, int targetBookId, bool includeTransactions);

    /// Reset a book: empty all the module tables of this book.
    void ClearModuleData(int bookId);

    /// Backup: the contents of all the module tables of this book (at a consistent instant). An implementation that does not need to carry them returns null.
    byte[]? ExportModuleData(int bookId);

    /// Restore: replace all the module tables of this book with the module table contents in the backup (one transaction, rolled back entirely on failure).
    void ImportModuleData(int bookId, byte[] data);

    /// Change the book code: rename the book's storage area, and change the registry row and the old code in the current company setting together, in one transaction.
    void RenameBook(int bookId, string oldCode, string newCode);

    /// Delete a book: drop the whole storage area of the book and delete all the rows in the management database that point to this book, in one transaction.
    void DeleteBook(int bookId);
}

/// The lifecycle that does nothing (json / pure in-memory mode).
public sealed class NoBookLifecycleStore : IBookLifecycleStore
{
    public bool Persistent => false;
    public void CheckCodeFree(string code, int? excludeBookId = null) { }
    public void CopyModuleData(int sourceBookId, int targetBookId, bool includeTransactions) { }
    public void ClearModuleData(int bookId) { }
    public byte[]? ExportModuleData(int bookId) => null;
    public void ImportModuleData(int bookId, byte[] data) { }
    public void RenameBook(int bookId, string oldCode, string newCode) { }
    public void DeleteBook(int bookId) { }
}
