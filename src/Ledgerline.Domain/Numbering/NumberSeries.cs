using System.Globalization;
using System.Text.Json.Serialization;
using Ledgerline.Domain.Platform;

namespace Ledgerline.Domain.Numbering;

/// Period reset behavior for a document number series line.
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum NoSeriesResetPolicy
{
    None = 0,
    Yearly = 1,
    Monthly = 2
}

/// Document Number Series master definition (per accounting book).
public sealed class NoSeries
{
    public int Id { get; set; }
    public int BookId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public bool DefaultNos { get; set; } = true;
    public bool ManualNos { get; set; } = true;
    public List<NoSeriesLine> Lines { get; set; } = [];

    public NoSeries Clone() => new()
    {
        Id = Id,
        BookId = BookId,
        Code = Code,
        Name = Name,
        DefaultNos = DefaultNos,
        ManualNos = ManualNos,
        Lines = Lines.Select(l => l.Clone()).ToList()
    };
}

/// Effective-dated rule line inside a Number Series (prefix, sequence range, reset policy, last state).
public sealed class NoSeriesLine
{
    public int Id { get; set; }
    public DateTime StartingDate { get; set; } = new(2020, 1, 1);
    public string Prefix { get; set; } = "";
    public string StartingNo { get; set; } = "000001";
    public string? EndingNo { get; set; }
    public string? WarningNo { get; set; }
    public int IncrementBy { get; set; } = 1;
    public DateTime? LastDateUsed { get; set; }
    public string? LastNoUsed { get; set; }
    public NoSeriesResetPolicy ResetPolicy { get; set; } = NoSeriesResetPolicy.None;
    public bool Open { get; set; } = true;

    public NoSeriesLine Clone() => new()
    {
        Id = Id,
        StartingDate = StartingDate,
        Prefix = Prefix,
        StartingNo = StartingNo,
        EndingNo = EndingNo,
        WarningNo = WarningNo,
        IncrementBy = IncrementBy,
        LastDateUsed = LastDateUsed,
        LastNoUsed = LastNoUsed,
        ResetPolicy = ResetPolicy,
        Open = Open
    };
}

/// Result of allocating or previewing the next document number from a Number Series.
public sealed record NoSeriesAllocationResult(
    string Number,
    string SeriesCode,
    string? Warning = null);

/// Pure domain engine for Number Series validation, formatting, period reset detection, and allocation.
public static class NoSeriesEngine
{
    public const int MaxPrefixLength = 20;
    public const int MaxManualNoLength = 40;
    public const int MinDigits = 1;
    public const int MaxDigits = 12;
    public const int MaxSkipTries = 1_000;

    /// Validates a series code (1-20 non-control characters, normalized uppercase).
    public static string NormalizeSeriesCode(string? raw)
    {
        var code = raw?.Trim() ?? "";
        if (code.Length == 0 || code.Length > MaxPrefixLength || code.Any(char.IsControl))
            throw new ArgumentException(L.T("A number series code must be 1–20 valid characters with no control characters"));
        return code.ToUpperInvariant();
    }

    /// Validates a manual document number (1-40 trimmed non-control characters).
    public static string ValidateManualNumberFormat(string? raw)
    {
        var number = raw?.Trim() ?? "";
        if (number.Length == 0 || number.Length > MaxManualNoLength || number.Any(char.IsControl))
            throw new ArgumentException(L.T("A manual document no. must be 1–40 characters with no control characters"));
        return number;
    }

    /// Validates a Number Series definition and all of its lines.
    public static void ValidateSeries(NoSeries series)
    {
        if (series.BookId <= 0)
            throw new ArgumentException(L.T("Invalid book ID"));

        series.Code = NormalizeSeriesCode(series.Code);

        var name = series.Name?.Trim() ?? "";
        if (name.Length == 0)
            throw new ArgumentException(L.T("Number series name cannot be empty"));
        series.Name = name;

        foreach (var line in series.Lines)
            ValidateLine(line);
    }

    /// Validates a single NoSeriesLine (prefix, starting/ending/warning bounds, increment).
    public static void ValidateLine(NoSeriesLine line)
    {
        line.Prefix ??= "";
        if (line.Prefix.Length > MaxPrefixLength || line.Prefix.Any(char.IsControl))
            throw new ArgumentException(L.T("The number prefix cannot be longer than {0} characters or contain control characters", MaxPrefixLength));

        if (line.IncrementBy < 1)
            throw new ArgumentException(L.T("The increment (IncrementBy) must be 1 or greater"));

        var (_, startVal, digits) = ParseSequenceSpec(line.Prefix, line.StartingNo);
        if (digits < MinDigits || digits > MaxDigits)
            throw new ArgumentException(L.T("The number of digits in the sequence must be between {0} and {1}", MinDigits, MaxDigits));

        long? endVal = null;
        if (!string.IsNullOrWhiteSpace(line.EndingNo))
        {
            var (_, parsedEnd, _) = ParseSequenceSpec(line.Prefix, line.EndingNo);
            if (parsedEnd < startVal)
                throw new ArgumentException(L.T("The ending no. ({0}) cannot be less than the starting no. ({1})", line.EndingNo, line.StartingNo));
            endVal = parsedEnd;
        }

        if (!string.IsNullOrWhiteSpace(line.WarningNo))
        {
            var (_, parsedWarn, _) = ParseSequenceSpec(line.Prefix, line.WarningNo);
            if (parsedWarn < startVal)
                throw new ArgumentException(L.T("The warning no. ({0}) cannot be less than the starting no. ({1})", line.WarningNo, line.StartingNo));
            if (endVal.HasValue && parsedWarn > endVal.Value)
                throw new ArgumentException(L.T("The warning no. ({0}) cannot be greater than the ending no. ({1})", line.WarningNo, line.EndingNo));
        }
    }

    /// Selects the active open line for the requested document date.
    public static NoSeriesLine SelectActiveLine(NoSeries series, DateTime date)
    {
        var targetDate = date.Date;
        var active = series.Lines
            .Where(l => l.Open && l.StartingDate.Date <= targetDate)
            .OrderByDescending(l => l.StartingDate.Date)
            .ThenByDescending(l => l.Id)
            .FirstOrDefault();

        if (active == null)
            throw new ConflictDomainException(L.T("Number series {0} has no open number line on {1:yyyy-MM-dd}", series.Code, targetDate));

        return active;
    }

    /// Determines whether the counter resets for the target date relative to the line's LastDateUsed.
    public static bool ShouldReset(NoSeriesLine line, DateTime date)
    {
        if (line.ResetPolicy == NoSeriesResetPolicy.None)
            return false;
        if (!line.LastDateUsed.HasValue)
            return true;

        var last = line.LastDateUsed.Value;
        return line.ResetPolicy switch
        {
            NoSeriesResetPolicy.Yearly => last.Year != date.Year,
            NoSeriesResetPolicy.Monthly => last.Year != date.Year || last.Month != date.Month,
            _ => false
        };
    }

    /// Formats a number using effective prefix, optional period segment (yearly/monthly), and zero-padded counter.
    public static string FormatNumber(string effectivePrefix, NoSeriesResetPolicy resetPolicy, DateTime date, long counter, int digits)
    {
        var period = resetPolicy switch
        {
            NoSeriesResetPolicy.Yearly => $"{date.Year:D4}-",
            NoSeriesResetPolicy.Monthly => $"{date.Year:D4}{date.Month:D2}-",
            _ => ""
        };
        var width = Math.Clamp(digits, MinDigits, MaxDigits);
        var formattedCounter = counter.ToString("D" + width, CultureInfo.InvariantCulture);
        return string.Concat(effectivePrefix, period, formattedCounter);
    }

    /// Previews the next number without mutating the series or line state.
    public static NoSeriesAllocationResult Preview(
        NoSeries series,
        DateTime date,
        Func<string, bool> isNumberUsed)
    {
        var clone = series.Clone();
        return ComputeNext(clone, date, isNumberUsed, mutate: false);
    }

    /// Allocates the next number and updates the active line's LastDateUsed / LastNoUsed / Open state.
    public static NoSeriesAllocationResult Allocate(
        NoSeries series,
        DateTime date,
        Func<string, bool> isNumberUsed)
    {
        return ComputeNext(series, date, isNumberUsed, mutate: true);
    }

    /// Validates a manual document number against series rules and duplicate tracking.
    public static string ValidateManual(
        NoSeries series,
        string manualNo,
        Func<string, bool> isNumberUsed)
    {
        if (!series.ManualNos)
            throw new ArgumentException(L.T("Number series {0} does not allow manual numbering", series.Code));

        var normalized = ValidateManualNumberFormat(manualNo);
        if (isNumberUsed(normalized))
            throw new ConflictDomainException(L.T("Number {1} in number series {0} is already taken", series.Code, normalized));

        return normalized;
    }

    static NoSeriesAllocationResult ComputeNext(
        NoSeries series,
        DateTime date,
        Func<string, bool> isNumberUsed,
        bool mutate)
    {
        if (!series.DefaultNos)
            throw new ArgumentException(L.T("Number series {0} does not have automatic numbering turned on", series.Code));

        var line = SelectActiveLine(series, date);
        ValidateLine(line);

        var (effectivePrefix, startVal, digits) = ParseSequenceSpec(line.Prefix, line.StartingNo);
        long? endVal = string.IsNullOrWhiteSpace(line.EndingNo)
            ? null
            : ParseSequenceSpec(line.Prefix, line.EndingNo).Value;
        long? warnVal = string.IsNullOrWhiteSpace(line.WarningNo)
            ? null
            : ParseSequenceSpec(line.Prefix, line.WarningNo).Value;

        var reset = ShouldReset(line, date);
        long counter;
        if (string.IsNullOrWhiteSpace(line.LastNoUsed) || reset)
        {
            counter = startVal;
        }
        else
        {
            var lastVal = ExtractTrailingCounter(line.LastNoUsed);
            counter = checked(lastVal + line.IncrementBy);
        }

        string? candidate = null;
        for (var attempt = 0; attempt < MaxSkipTries; attempt++)
        {
            if (endVal.HasValue && counter > endVal.Value)
            {
                if (mutate)
                    line.Open = false;
                throw new ConflictDomainException(L.T("Number series {0} is exhausted (limit {1})", series.Code, line.EndingNo));
            }

            var formatted = FormatNumber(effectivePrefix, line.ResetPolicy, date, counter, digits);
            if (!isNumberUsed(formatted))
            {
                candidate = formatted;
                break;
            }

            counter = checked(counter + line.IncrementBy);
        }

        if (candidate == null)
            throw new ConflictDomainException(L.T("Number series {0} still has no free number after skipping {1} taken numbers in a row", series.Code, MaxSkipTries));

        string? warning = null;
        if (endVal.HasValue && counter + line.IncrementBy > endVal.Value)
        {
            warning = L.T("Number series {0} has reached the ending no. ({1}); a new number line is needed", series.Code, line.EndingNo);
            if (mutate)
                line.Open = false;
        }
        else if (warnVal.HasValue && counter >= warnVal.Value)
        {
            warning = L.T("Number series {0} has reached the warning no. (current {1}, warning {2})", series.Code, candidate, line.WarningNo);
        }

        if (mutate)
        {
            // Keep LastDateUsed/LastNoUsed anchored to the latest period so backdated allocations do not rewind the active period.
            var isBackdatedPeriod = line.ResetPolicy != NoSeriesResetPolicy.None
                && line.LastDateUsed.HasValue
                && ComparePeriod(date, line.LastDateUsed.Value, line.ResetPolicy) < 0;

            if (!isBackdatedPeriod)
            {
                line.LastDateUsed = date.Date;
                line.LastNoUsed = candidate;
            }
        }

        return new NoSeriesAllocationResult(candidate, series.Code, warning);
    }

    static int ComparePeriod(DateTime a, DateTime b, NoSeriesResetPolicy policy) => policy switch
    {
        NoSeriesResetPolicy.Yearly => a.Year.CompareTo(b.Year),
        NoSeriesResetPolicy.Monthly => a.Year != b.Year ? a.Year.CompareTo(b.Year) : a.Month.CompareTo(b.Month),
        _ => 0
    };

    /// Parses (effectivePrefix, numericValue, digitWidth) from an explicit prefix and a number template such as "000001" or "SI-000001".
    static (string EffectivePrefix, long Value, int Digits) ParseSequenceSpec(string prefix, string rawNo)
    {
        var trimmed = rawNo?.Trim() ?? "";
        if (trimmed.Length == 0)
            throw new ArgumentException(L.T("The starting no. (StartingNo) cannot be empty"));

        var remainder = trimmed;
        if (prefix.Length > 0 && remainder.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            remainder = remainder[prefix.Length..];

        var digitStart = remainder.Length;
        while (digitStart > 0 && char.IsAsciiDigit(remainder[digitStart - 1]))
            digitStart--;

        var digitPart = remainder[digitStart..];
        if (digitPart.Length == 0)
            throw new ArgumentException(L.T("Number template {0} must end with a digit", rawNo));

        if (!long.TryParse(digitPart, NumberStyles.None, CultureInfo.InvariantCulture, out var val) || val < 0)
            throw new ArgumentException(L.T("The sequence part of number template {0} is invalid", rawNo));

        var inlinePrefix = remainder[..digitStart];
        var effectivePrefix = prefix.Length > 0 ? prefix : inlinePrefix;
        return (effectivePrefix, val, digitPart.Length);
    }

    static long ExtractTrailingCounter(string number)
    {
        var trimmed = number.Trim();
        var digitStart = trimmed.Length;
        while (digitStart > 0 && char.IsAsciiDigit(trimmed[digitStart - 1]))
            digitStart--;

        var digitPart = trimmed[digitStart..];
        if (digitPart.Length == 0 || !long.TryParse(digitPart, NumberStyles.None, CultureInfo.InvariantCulture, out var val))
            throw new ArgumentException(L.T("Cannot parse the sequence from used number {0}", number));

        return val;
    }
}
