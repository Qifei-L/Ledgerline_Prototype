using Ledgerline.Domain.Platform;

namespace Ledgerline.Domain.GeneralLedger;

/// The version of a draft / order: new = 1, add 1 on every save. A save request carries the version loaded by the UI; if it does not match, someone else has already changed it, and the save is refused.
/// No version in the request (null) = not checked (old callers as before).
public static class DraftVersion
{
    public static string ConflictMessage => L.T("This document was changed by someone else just now; refresh and try again");

    public static void Check(int current, int? expected)
    {
        if (expected is int v && v != current) throw new ConflictDomainException(ConflictMessage);
    }
}
