namespace Ledgerline.Domain.Platform;

/// Unified base class for all Ledgerline business / domain exceptions.
/// Any posting or atomic operation that throws an exception rolls back completely.
public abstract class DomainException(string message, string errorCode) : Exception(message)
{
    public string ErrorCode { get; } = errorCode;
}

public sealed class ValidationDomainException(string message) : DomainException(message, "validation_error");

public sealed class UnauthorizedDomainException(string message) : DomainException(message, "unauthorized");

public sealed class ForbiddenDomainException(string message, string? requiredPermission = null)
    : DomainException(message, "forbidden")
{
    public string? RequiredPermission { get; } = requiredPermission;
}

public sealed class NotFoundDomainException(string message) : DomainException(message, "not_found");

public sealed class ConflictDomainException(string message) : DomainException(message, "conflict");

public sealed class PeriodClosedDomainException(string message, string closedPeriod)
    : DomainException(message, "period_closed")
{
    public string ClosedPeriod { get; } = closedPeriod;
}

public sealed class UnbalancedEntryDomainException(string message, decimal totalDebit, decimal totalCredit)
    : DomainException(message, "unbalanced_entry")
{
    public decimal TotalDebit { get; } = totalDebit;
    public decimal TotalCredit { get; } = totalCredit;
}

public sealed class ApprovalRequiredDomainException(
    string message,
    string? docNo = null,
    string? pendingApprover = null,
    int? step = null)
    : DomainException(message, "approval_required")
{
    public string? DocNo { get; } = docNo;
    public string? PendingApprover { get; } = pendingApprover;
    public int? Step { get; } = step;
}
