using Ledgerline.Prototypes.GeneralLedger;

namespace Ledgerline.Application.Books;

/// Coordinates serialized read/write access and persistence for the active accounting book.
/// Provides the single seam where multi-book routing and PostgreSQL Unit-of-Work will plug in.
public interface IBookSession
{
    GlBook Book { get; }
    T Read<T>(Func<GlBook, T> query);
    T Write<T>(Func<GlBook, T> command);
}

public sealed class BookSession(GlBook book) : IBookSession
{
    public GlBook Book { get; } = book;

    public T Read<T>(Func<GlBook, T> query)
    {
        lock (Book)
        {
            return query(Book);
        }
    }

    public T Write<T>(Func<GlBook, T> command)
    {
        lock (Book)
        {
            var result = command(Book);
            Book.Save();
            return result;
        }
    }
}
