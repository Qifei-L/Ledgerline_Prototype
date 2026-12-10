using Ledgerline.Application.Platform;
using Ledgerline.Domain.Platform;

namespace Ledgerline.Application.Reporting;

/// Exports and prints are recorded in the platform audit (not written to the book, so they do not enter the book's change log); viewing alone is not recorded.
public sealed class OutputAuditApp(AccessControlService access)
{
    /// A report or list was exported (the file name is recorded too).
    public void Exported(Caller c, string what, string file) =>
        Record(c, AuditAction.ReportExported, what, L.T("Export {0} ({1})", what, file));

    /// A report or document was printed.
    public void Printed(Caller c, string what) =>
        Record(c, AuditAction.ReportPrinted, what, L.T("Print {0}", what));

    void Record(Caller c, AuditAction action, string target, string detail) =>
        access.Log(access.FindUser(c.UserId), c.BookId, action, target, detail, true, c.Ip);
}
