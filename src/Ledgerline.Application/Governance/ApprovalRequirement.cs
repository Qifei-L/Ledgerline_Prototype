using Ledgerline.Application.Platform;
using Ledgerline.Domain.Approval;
using Ledgerline.Domain.GeneralLedger;

namespace Ledgerline.Application.Governance;

/// Describes a pre-posting approval check enforced before the command runs.
public sealed record PostingApprovalCheck(
    ApprovalDocType DocType,
    string DocNo,
    decimal Amount,
    string? Currency = null);

/// Compile-time mandatory approval declaration for every BookCommandExecutor.Write call.
/// Callers MUST explicitly either supply a pre-posting approval check or declare why the write is exempt.
public sealed record ApprovalRequirement : PreWriteContext
{
    public Func<GlBook, PostingApprovalCheck?>? Resolver { get; }
    public string? ExemptReason { get; }

    ApprovalRequirement(Func<GlBook, PostingApprovalCheck?>? resolver, string? exemptReason)
    {
        Resolver = resolver;
        ExemptReason = exemptReason;
    }

    public static ApprovalRequirement Check(Func<GlBook, PostingApprovalCheck?> resolver) =>
        new(resolver ?? throw new ArgumentNullException(nameof(resolver)), null);

    public static ApprovalRequirement Exempt(string reason)
    {
        if (string.IsNullOrWhiteSpace(reason))
            throw new ArgumentException(L.T("The business reason for the approval exemption must be stated"), nameof(reason));
        return new(null, reason.Trim());
    }
}

/// Pre-write hook of approval on the unified entry: when the caller declared an approval check, confirm that the document is approved inside the lock and before the command runs.
public sealed class ApprovalPreWriteHook(ApprovalService approvals) : IBookPreWriteHook
{
    public void BeforeWrite(int bookId, GlBook gl, PreWriteContext context)
    {
        if (context is not ApprovalRequirement approval) return;
        var check = approval.Resolver?.Invoke(gl);
        if (check != null)
            approvals.EnsureApprovedForPosting(bookId, check.DocType, check.DocNo, check.Amount, check.Currency);
    }
}
