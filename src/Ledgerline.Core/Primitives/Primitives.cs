using System.Text.RegularExpressions;

namespace Ledgerline.Core.Primitives;

public abstract class DomainException(string message, int statusCode) : Exception(message)
{
    public int StatusCode { get; } = statusCode;
}

public sealed class ValidationDomainException(string message) : DomainException(message, 422);
public sealed class NotFoundDomainException(string message) : DomainException(message, 404);
public sealed class ConflictDomainException(string message) : DomainException(message, 409);
public sealed class AuthenticationDomainException(string message) : DomainException(message, 401);
public sealed class PermissionDeniedDomainException(string message) : DomainException(message, 403);

public enum RoundingMode
{
    HalfAwayFromZero,
    HalfEven,
    Up,
    Down
}

public enum DocumentStatus
{
    Draft,
    Posted,
    Reversed,
    Voided
}

public sealed partial class CodeNormalizer
{
    [GeneratedRegex(@"^[A-Z0-9._-]{1,20}$")]
    private static partial Regex CodeRegex();

    [GeneratedRegex(@"^[A-Z0-9]{1,10}$")]
    private static partial Regex CurrencyRegex();

    [GeneratedRegex(@"^[a-z0-9_]{2,32}$")]
    private static partial Regex SlugRegex();

    public static string NormalizeCode(string raw, string fieldName = "code")
    {
        var value = (raw ?? string.Empty).Trim().ToUpperInvariant();
        if (!CodeRegex().IsMatch(value))
            throw new ValidationDomainException($"{fieldName} must be 1..20 ASCII letters, digits, '.', '_' or '-', got '{raw}'");
        return value;
    }

    public static string NormalizeCurrency(string raw, string fieldName = "currency_code")
    {
        var value = (raw ?? string.Empty).Trim().ToUpperInvariant();
        if (!CurrencyRegex().IsMatch(value))
            throw new ValidationDomainException($"{fieldName} must be 1..10 ASCII letters or digits, got '{raw}'");
        return value;
    }

    public static string NormalizeBookSlug(string raw)
    {
        var value = (raw ?? string.Empty).Trim().ToLowerInvariant().Replace('-', '_');
        if (!SlugRegex().IsMatch(value))
            throw new ValidationDomainException($"Book slug must be 2..32 lowercase letters, digits or '_', got '{raw}'");
        return value;
    }
}

public readonly struct RoundingPrecision
{
    public decimal Step { get; }

    public RoundingPrecision(decimal step)
    {
        if (step <= 0m)
            throw new ValidationDomainException($"Rounding precision must be > 0, got {step}");
        Step = NormalizeDecimal(step);
    }

    public decimal Round(decimal amount, RoundingMode mode = RoundingMode.HalfEven)
    {
        var units = amount / Step;
        var roundedUnits = mode switch
        {
            RoundingMode.HalfAwayFromZero => Math.Round(units, 0, MidpointRounding.AwayFromZero),
            RoundingMode.HalfEven => Math.Round(units, 0, MidpointRounding.ToEven),
            RoundingMode.Up => units >= 0m ? Math.Ceiling(units) : Math.Floor(units),
            RoundingMode.Down => Math.Truncate(units),
            _ => Math.Round(units, 0, MidpointRounding.ToEven)
        };
        return NormalizeDecimal(roundedUnits * Step);
    }

    public bool IsAligned(decimal amount) => amount % Step == 0m;

    public static decimal NormalizeDecimal(decimal value)
    {
        if (value == 0m) return 0m;
        return value / 1.000000000000000000000000000000m;
    }
}

public static class LedgerMath
{
    public static (decimal Debit, decimal Credit) SplitDebitCredit(decimal amount, bool correction)
    {
        if (amount == 0m) return (0m, 0m);
        if (!correction)
            return amount > 0m ? (amount, 0m) : (0m, -amount);
        return amount < 0m ? (amount, 0m) : (0m, -amount);
    }
}

/// <summary>
/// Immutable, opaque, globally unique system record identifier (UUID v7),
/// strictly distinct from human-readable business numbers (NoSeries / DocumentNo / UserNo).
/// </summary>
public interface IHasSystemId
{
    Guid SystemId { get; set; }
}
