using Ledgerline.Domain.Abstractions;
using Ledgerline.Domain.Numbering;
using Ledgerline.Domain.Platform;
using Ledgerline.Domain.Abstractions.BookStore;

namespace Ledgerline.Application.Governance;

// ---------- Numbering DTOs ----------

public sealed record NoSeriesLineReq(
    int? Id = null,
    DateTime? StartingDate = null,
    string Prefix = "",
    string StartingNo = "000001",
    string? EndingNo = null,
    string? WarningNo = null,
    int IncrementBy = 1,
    NoSeriesResetPolicy ResetPolicy = NoSeriesResetPolicy.None,
    bool Open = true);

public sealed record CreateNoSeriesReq(
    string Code,
    string Name,
    bool DefaultNos = true,
    bool ManualNos = true,
    List<NoSeriesLineReq>? Lines = null);

public sealed record UpdateNoSeriesReq(
    string? Name = null,
    bool? DefaultNos = null,
    bool? ManualNos = null,
    List<NoSeriesLineReq>? Lines = null);

public sealed record AllocateNextNoReq(DateTime? Date = null);

public sealed record ValidateManualNoReq(string Number, bool Reserve = false);

public sealed record ManualNoValidationResult(
    bool Valid,
    string SeriesCode,
    string Number,
    bool Reserved);

/// Application service managing per-book ERP document Number Series, lazy defaults, allocation, preview, and manual validation.
public sealed class NumberingService(INoSeriesStore store, IBookClock? clock = null)
{
    readonly object _seedLock = new();
    readonly HashSet<int> _seededBooks = [];

    static readonly (string Code, string Name, string Prefix, bool ManualNos)[] DefaultSeriesTemplates =
    [
        ("SI", "销售发票", "SI-", true),
        ("PI", "采购发票", "PI-", true),
        ("JV", "记账凭证", "JV-", false),
        ("RCP", "收款单", "RCP-", true),
        ("PMT", "付款单", "PMT-", true),
        ("PO", "采购订单", "PO-", true),
        ("SO", "销售订单", "SO-", true),
        ("FA", "固定资产", "FA-", true),
        ("TRF", "库存调拨单", "TRF-", true),
        ("MO", "生产工单", "MO-", true),
        ("SVC", "服务工单", "SVC-", true),
        ("PRJ", "项目编号", "PRJ-", true)
    ];

    /// Lazily seeds the 12 standard ERP number series the first time a book is accessed.
    public void EnsureDefaultSeries(int bookId)
    {
        if (bookId <= 0)
            throw new ArgumentException("账套 ID 无效");

        lock (_seedLock)
        {
            if (_seededBooks.Contains(bookId))
                return;

            var existingCodes = store.ListByBook(bookId)
                .Select(s => s.Code)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            foreach (var (code, name, prefix, manualNos) in DefaultSeriesTemplates)
            {
                if (existingCodes.Contains(code))
                    continue;

                store.Add(new NoSeries
                {
                    BookId = bookId,
                    Code = code,
                    Name = name,
                    DefaultNos = true,
                    ManualNos = manualNos,
                    Lines =
                    [
                        new NoSeriesLine
                        {
                            StartingDate = new DateTime(2020, 1, 1),
                            Prefix = prefix,
                            StartingNo = "000001",
                            EndingNo = null,
                            WarningNo = null,
                            IncrementBy = 1,
                            ResetPolicy = NoSeriesResetPolicy.None,
                            Open = true
                        }
                    ]
                });
            }

            _seededBooks.Add(bookId);
        }
    }

    public IReadOnlyList<NoSeries> List(int bookId)
    {
        EnsureDefaultSeries(bookId);
        return store.ListByBook(bookId);
    }

    public NoSeries Get(int bookId, string code)
    {
        EnsureDefaultSeries(bookId);
        var normalized = NoSeriesEngine.NormalizeSeriesCode(code);
        return store.FindByCode(bookId, normalized)
            ?? throw new NotFoundDomainException($"编号系列不存在：{normalized}");
    }

    public NoSeries Create(int bookId, CreateNoSeriesReq req)
    {
        EnsureDefaultSeries(bookId);
        var code = NoSeriesEngine.NormalizeSeriesCode(req.Code);
        if (store.FindByCode(bookId, code) != null)
            throw new ConflictDomainException($"编号系列代码已存在：{code}");

        var lines = req.Lines is { Count: > 0 }
            ? req.Lines.Select(ToNewLine).ToList()
            :
            [
                new NoSeriesLine
                {
                    StartingDate = new DateTime(2020, 1, 1),
                    Prefix = $"{code}-",
                    StartingNo = "000001",
                    IncrementBy = 1,
                    ResetPolicy = NoSeriesResetPolicy.None,
                    Open = true
                }
            ];

        var series = new NoSeries
        {
            BookId = bookId,
            Code = code,
            Name = req.Name?.Trim() ?? "",
            DefaultNos = req.DefaultNos,
            ManualNos = req.ManualNos,
            Lines = lines
        };
        NoSeriesEngine.ValidateSeries(series);
        return store.Add(series);
    }

    public NoSeries Update(int bookId, string code, UpdateNoSeriesReq req)
    {
        var series = Get(bookId, code);

        if (req.Name != null)
            series.Name = req.Name.Trim();
        if (req.DefaultNos is bool defNos)
            series.DefaultNos = defNos;
        if (req.ManualNos is bool manNos)
            series.ManualNos = manNos;

        if (req.Lines != null)
        {
            var existingById = series.Lines.ToDictionary(l => l.Id);
            var updatedLines = new List<NoSeriesLine>(req.Lines.Count);
            foreach (var lineReq in req.Lines)
            {
                if (lineReq.Id is int lid && lid > 0 && existingById.TryGetValue(lid, out var prev))
                {
                    var updated = prev.Clone();
                    ApplyLineRequest(updated, lineReq);
                    updatedLines.Add(updated);
                }
                else
                {
                    updatedLines.Add(ToNewLine(lineReq));
                }
            }
            series.Lines = updatedLines;
        }

        NoSeriesEngine.ValidateSeries(series);
        return store.Update(series);
    }

    public void Delete(int bookId, string code)
    {
        EnsureDefaultSeries(bookId);
        var normalized = NoSeriesEngine.NormalizeSeriesCode(code);
        if (!store.Delete(bookId, normalized))
            throw new NotFoundDomainException($"编号系列不存在：{normalized}");
    }

    public NoSeries AddLine(int bookId, string code, NoSeriesLineReq req)
    {
        var series = Get(bookId, code);
        var line = ToNewLine(req);
        NoSeriesEngine.ValidateLine(line);
        series.Lines.Add(line);
        return store.Update(series);
    }

    public NoSeries UpdateLine(int bookId, string code, int lineId, NoSeriesLineReq req)
    {
        var series = Get(bookId, code);
        var line = series.Lines.FirstOrDefault(l => l.Id == lineId)
            ?? throw new NotFoundDomainException($"编号行不存在：#{lineId}");
        ApplyLineRequest(line, req);
        NoSeriesEngine.ValidateLine(line);
        return store.Update(series);
    }

    public NoSeries DeleteLine(int bookId, string code, int lineId)
    {
        var series = Get(bookId, code);
        var removed = series.Lines.RemoveAll(l => l.Id == lineId);
        if (removed == 0)
            throw new NotFoundDomainException($"编号行不存在：#{lineId}");
        return store.Update(series);
    }

    /// Atomically allocates the next number for the given series and document date.
    public NoSeriesAllocationResult AllocateNext(int bookId, string code, DateTime? date = null)
    {
        EnsureDefaultSeries(bookId);
        var normalized = NoSeriesEngine.NormalizeSeriesCode(code);
        var effectiveDate = (date ?? clock?.TodayInBook(bookId) ?? DateTime.UtcNow).Date;
        return store.AllocateAtomic(bookId, normalized, effectiveDate);
    }

    /// Previews the next number for the given series and document date without mutating counters.
    public NoSeriesAllocationResult PreviewNext(int bookId, string code, DateTime? date = null)
    {
        var series = Get(bookId, code);
        var effectiveDate = (date ?? clock?.TodayInBook(bookId) ?? DateTime.UtcNow).Date;
        return NoSeriesEngine.Preview(
            series,
            effectiveDate,
            number => store.IsNumberUsed(bookId, series.Code, number));
    }

    /// Validates a manual document number (and optionally reserves it to prevent reuse).
    public ManualNoValidationResult ValidateManual(int bookId, string code, string manualNo, bool reserve = false)
    {
        var series = Get(bookId, code);
        var normalized = NoSeriesEngine.ValidateManual(
            series,
            manualNo,
            number => store.IsNumberUsed(bookId, series.Code, number));

        if (reserve)
            store.RecordUsedNumber(bookId, series.Code, normalized);

        return new ManualNoValidationResult(true, series.Code, normalized, reserve);
    }

    static NoSeriesLine ToNewLine(NoSeriesLineReq req)
    {
        var line = new NoSeriesLine
        {
            Id = req.Id ?? 0,
            StartingDate = (req.StartingDate ?? new DateTime(2020, 1, 1)).Date,
            Prefix = req.Prefix ?? "",
            StartingNo = string.IsNullOrWhiteSpace(req.StartingNo) ? "000001" : req.StartingNo.Trim(),
            EndingNo = string.IsNullOrWhiteSpace(req.EndingNo) ? null : req.EndingNo.Trim(),
            WarningNo = string.IsNullOrWhiteSpace(req.WarningNo) ? null : req.WarningNo.Trim(),
            IncrementBy = req.IncrementBy,
            ResetPolicy = req.ResetPolicy,
            Open = req.Open
        };
        return line;
    }

    static void ApplyLineRequest(NoSeriesLine target, NoSeriesLineReq req)
    {
        if (req.StartingDate.HasValue)
            target.StartingDate = req.StartingDate.Value.Date;
        target.Prefix = req.Prefix ?? "";
        target.StartingNo = string.IsNullOrWhiteSpace(req.StartingNo) ? target.StartingNo : req.StartingNo.Trim();
        target.EndingNo = string.IsNullOrWhiteSpace(req.EndingNo) ? null : req.EndingNo.Trim();
        target.WarningNo = string.IsNullOrWhiteSpace(req.WarningNo) ? null : req.WarningNo.Trim();
        target.IncrementBy = req.IncrementBy;
        target.ResetPolicy = req.ResetPolicy;
        target.Open = req.Open;
    }
}
