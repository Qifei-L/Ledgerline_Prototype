namespace Ledgerline.Domain.Platform;

public sealed class UnauthorizedDomainException(string message) : Exception(message);

public sealed class ForbiddenDomainException(string message, string? requiredPermission = null) : Exception(message)
{
    public string? RequiredPermission { get; } = requiredPermission;
}

public sealed class NotFoundDomainException(string message) : Exception(message);

public sealed class ConflictDomainException(string message) : Exception(message);
