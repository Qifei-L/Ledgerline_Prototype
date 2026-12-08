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

/// Storage port for per-book Number Series and duplicate tracking.
public interface INoSeriesStore
{
    IReadOnlyList<NoSeries> ListByBook(int bookId);
    NoSeries? FindByCode(int bookId, string code);
    NoSeries? FindById(int id);
    NoSeries Add(NoSeries series);
    NoSeries Update(NoSeries series);
    bool Delete(int bookId, string code);
    bool IsNumberUsed(int bookId, string seriesCode, string number);
    void RecordUsedNumber(int bookId, string seriesCode, string number);
    IReadOnlyList<string> ListUsedNumbers(int bookId, string seriesCode);

    /// Atomically allocates the next number for a book's series under the store concurrency lock.
    NoSeriesAllocationResult AllocateAtomic(int bookId, string seriesCode, DateTime date);
}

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
            throw new ArgumentException("编号系列代码必须为 1–20 个有效字符且不能包含控制字符");
        return code.ToUpperInvariant();
    }

    /// Validates a manual document number (1-40 trimmed non-control characters).
    public static string ValidateManualNumberFormat(string? raw)
    {
        var number = raw?.Trim() ?? "";
        if (number.Length == 0 || number.Length > MaxManualNoLength || number.Any(char.IsControl))
            throw new ArgumentException("手工单据编号必须为 1–40 个字符且不能包含控制字符");
        return number;
    }

    /// Validates a Number Series definition and all of its lines.
    public static void ValidateSeries(NoSeries series)
    {
        if (series.BookId <= 0)
            throw new ArgumentException("账套 ID 无效");

        series.Code = NormalizeSeriesCode(series.Code);

        var name = series.Name?.Trim() ?? "";
        if (name.Length == 0)
            throw new ArgumentException("编号系列名称不能为空");
        series.Name = name;

        foreach (var line in series.Lines)
            ValidateLine(line);
    }

    /// Validates a single NoSeriesLine (prefix, starting/ending/warning bounds, increment).
    public static void ValidateLine(NoSeriesLine line)
    {
        line.Prefix ??= "";
        if (line.Prefix.Length > MaxPrefixLength || line.Prefix.Any(char.IsControl))
            throw new ArgumentException($"编号前缀长度不能超过 {MaxPrefixLength} 个字符且不能包含控制字符");

        if (line.IncrementBy < 1)
            throw new ArgumentException("递增步长（IncrementBy）必须大于或等于 1");

        var (_, startVal, digits) = ParseSequenceSpec(line.Prefix, line.StartingNo);
        if (digits < MinDigits || digits > MaxDigits)
            throw new ArgumentException($"序号位数必须在 {MinDigits} 到 {MaxDigits} 位之间");

        long? endVal = null;
        if (!string.IsNullOrWhiteSpace(line.EndingNo))
        {
            var (_, parsedEnd, _) = ParseSequenceSpec(line.Prefix, line.EndingNo);
            if (parsedEnd < startVal)
                throw new ArgumentException($"结束编号（{line.EndingNo}）不能小于起始编号（{line.StartingNo}）");
            endVal = parsedEnd;
        }

        if (!string.IsNullOrWhiteSpace(line.WarningNo))
        {
            var (_, parsedWarn, _) = ParseSequenceSpec(line.Prefix, line.WarningNo);
            if (parsedWarn < startVal)
                throw new ArgumentException($"预警编号（{line.WarningNo}）不能小于起始编号（{line.StartingNo}）");
            if (endVal.HasValue && parsedWarn > endVal.Value)
                throw new ArgumentException($"预警编号（{line.WarningNo}）不能大于结束编号（{line.EndingNo}）");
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
            throw new ConflictDomainException($"编号系列 {series.Code} 在日期 {targetDate:yyyy-MM-dd} 没有可用的开放编号行");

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
            throw new ArgumentException($"编号系列 {series.Code} 未启用手工编号");

        var normalized = ValidateManualNumberFormat(manualNo);
        if (isNumberUsed(normalized))
            throw new ConflictDomainException($"编号系列 {series.Code} 中号码 {normalized} 已被占用");

        return normalized;
    }

    static NoSeriesAllocationResult ComputeNext(
        NoSeries series,
        DateTime date,
        Func<string, bool> isNumberUsed,
        bool mutate)
    {
        if (!series.DefaultNos)
            throw new ArgumentException($"编号系列 {series.Code} 未启用自动编号");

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
                throw new ConflictDomainException($"编号系列 {series.Code} 已用尽（上限 {line.EndingNo}）");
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
            throw new ConflictDomainException($"编号系列 {series.Code} 在连续跳过 {MaxSkipTries} 个已占用号码后仍无可用编号");

        string? warning = null;
        if (endVal.HasValue && counter + line.IncrementBy > endVal.Value)
        {
            warning = $"编号系列 {series.Code} 已达到结束编号（{line.EndingNo}），后续需新增编号行";
            if (mutate)
                line.Open = false;
        }
        else if (warnVal.HasValue && counter >= warnVal.Value)
        {
            warning = $"编号系列 {series.Code} 已到达预警编号（当前 {candidate}，预警 {line.WarningNo}）";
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
            throw new ArgumentException("起始编号（StartingNo）不能为空");

        var remainder = trimmed;
        if (prefix.Length > 0 && remainder.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            remainder = remainder[prefix.Length..];

        var digitStart = remainder.Length;
        while (digitStart > 0 && char.IsAsciiDigit(remainder[digitStart - 1]))
            digitStart--;

        var digitPart = remainder[digitStart..];
        if (digitPart.Length == 0)
            throw new ArgumentException($"编号模板 {rawNo} 必须以数字结尾");

        if (!long.TryParse(digitPart, NumberStyles.None, CultureInfo.InvariantCulture, out var val) || val < 0)
            throw new ArgumentException($"编号模板 {rawNo} 的序号部分无效");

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
            throw new ArgumentException($"无法从已使用编号 {number} 解析序号");

        return val;
    }
}
