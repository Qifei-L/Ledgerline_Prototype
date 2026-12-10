using Ledgerline.Application.Platform;
using Ledgerline.Domain.Platform;

namespace Ledgerline.Application.Reporting;

/// 导出、打印记在平台审计里（不写账套，所以不进账套的变更日志）；只查看不记。
public sealed class OutputAuditApp(AccessControlService access)
{
    /// 导出了一份报表或清单（文件名一起记下）。
    public void Exported(Caller c, string what, string file) =>
        Record(c, AuditAction.ReportExported, what, L.T("Export {0} ({1})", what, file));

    /// 打印了一份报表或单据。
    public void Printed(Caller c, string what) =>
        Record(c, AuditAction.ReportPrinted, what, L.T("Print {0}", what));

    void Record(Caller c, AuditAction action, string target, string detail) =>
        access.Log(access.FindUser(c.UserId), c.BookId, action, target, detail, true, c.Ip);
}
