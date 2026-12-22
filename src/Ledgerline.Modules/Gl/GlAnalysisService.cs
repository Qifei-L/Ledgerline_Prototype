using Ledgerline.Core.Persistence;
using Ledgerline.Core.Primitives;
using Ledgerline.Core.Security;
using Ledgerline.Modules.Foundation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using System.Text.Json.Serialization;

namespace Ledgerline.Modules.Gl;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum FinReportRowType
{
    Posting = 0,
    Totaling = 1,
    Formula = 2,
    Heading = 3,
    Blank = 4
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum FinReportColType
{
    NetChange = 0,
    BalanceAtDate = 1,
    Budget = 2
}

/// <summary>Dimensional Analysis View slicing G/L Entries by up to 4 dimensions and an optional account range.</summary>
public sealed class AnalysisView : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string AccountFilter { get; set; } = "";
    public string Dim1Code { get; set; } = "";
    public string Dim2Code { get; set; } = "";
    public string Dim3Code { get; set; } = "";
    public string Dim4Code { get; set; } = "";
    public bool IncludeBudgets { get; set; }
    public bool Blocked { get; set; }
    public string CreatedBy { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public int Version { get; set; } = 1;
}

/// <summary>BC-style Financial Report (Account Schedule) definition with configurable row and column layouts.</summary>
public sealed class FinReportDefinition : IHasSystemId
{
    public Guid SystemId { get; set; }
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public string CreatedBy { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public int Version { get; set; } = 1;
    public List<FinReportRow> Rows { get; set; } = [];
    public List<FinReportCol> Columns { get; set; } = [];
}

public sealed class FinReportRow
{
    public int Id { get; set; }
    public int FinReportDefinitionId { get; set; }
    public int LineNo { get; set; }
    public string RowNo { get; set; } = "";
    public string Description { get; set; } = "";
    public FinReportRowType RowType { get; set; } = FinReportRowType.Posting;
    /// <summary>Account filter expression (e.g. "4000..4999" or "1010|1020") or row formula (e.g. "R10-R20").</summary>
    public string Totaling { get; set; } = "";
    public bool Bold { get; set; }
    public bool InvertSign { get; set; }
    public FinReportDefinition? Report { get; set; }
}

public sealed class FinReportCol
{
    public int Id { get; set; }
    public int FinReportDefinitionId { get; set; }
    public int ColNo { get; set; }
    public string Header { get; set; } = "";
    public FinReportColType ColType { get; set; } = FinReportColType.NetChange;
    public int PeriodOffsetMonths { get; set; }
    public FinReportDefinition? Report { get; set; }
}

public static class GlAnalysisDbExtensions
{
    extension(BookDbContext db)
    {
        public DbSet<AnalysisView> AnalysisViews => db.Set<AnalysisView>();
        public DbSet<FinReportDefinition> FinReportDefinitions => db.Set<FinReportDefinition>();
        public DbSet<FinReportRow> FinReportRows => db.Set<FinReportRow>();
        public DbSet<FinReportCol> FinReportCols => db.Set<FinReportCol>();
    }
}

public sealed class GlAnalysisDbConfig : IBookModelConfigurer
{
    public void Configure(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<AnalysisView>(b =>
        {
            b.ToTable("gl_analysis_view");
            b.HasKey(x => x.Id);
            b.Property(x => x.Code).HasMaxLength(32).IsRequired();
            b.Property(x => x.Name).HasMaxLength(160).IsRequired();
            b.Property(x => x.AccountFilter).HasMaxLength(120);
            b.Property(x => x.Dim1Code).HasMaxLength(32);
            b.Property(x => x.Dim2Code).HasMaxLength(32);
            b.Property(x => x.Dim3Code).HasMaxLength(32);
            b.Property(x => x.Dim4Code).HasMaxLength(32);
            b.Property(x => x.CreatedBy).HasMaxLength(160);
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasIndex(x => x.Code).IsUnique();
        });

        modelBuilder.Entity<FinReportDefinition>(b =>
        {
            b.ToTable("gl_fin_report_def");
            b.HasKey(x => x.Id);
            b.Property(x => x.Code).HasMaxLength(32).IsRequired();
            b.Property(x => x.Name).HasMaxLength(160).IsRequired();
            b.Property(x => x.Description).HasMaxLength(300);
            b.Property(x => x.CreatedBy).HasMaxLength(160);
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasIndex(x => x.Code).IsUnique();
            b.HasMany(x => x.Rows).WithOne(r => r.Report).HasForeignKey(r => r.FinReportDefinitionId).OnDelete(DeleteBehavior.Cascade);
            b.HasMany(x => x.Columns).WithOne(c => c.Report).HasForeignKey(c => c.FinReportDefinitionId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<FinReportRow>(b =>
        {
            b.ToTable("gl_fin_report_row");
            b.HasKey(x => x.Id);
            b.Property(x => x.RowNo).HasMaxLength(24).IsRequired();
            b.Property(x => x.Description).HasMaxLength(200);
            b.Property(x => x.RowType).HasConversion<string>().HasMaxLength(24);
            b.Property(x => x.Totaling).HasMaxLength(200);
            b.HasIndex(x => new { x.FinReportDefinitionId, x.LineNo }).IsUnique();
        });

        modelBuilder.Entity<FinReportCol>(b =>
        {
            b.ToTable("gl_fin_report_col");
            b.HasKey(x => x.Id);
            b.Property(x => x.Header).HasMaxLength(80).IsRequired();
            b.Property(x => x.ColType).HasConversion<string>().HasMaxLength(24);
            b.HasIndex(x => new { x.FinReportDefinitionId, x.ColNo }).IsUnique();
        });
    }
}

public sealed record UpsertAnalysisViewRequest(
    string Code,
    string Name,
    string AccountFilter = "",
    string Dim1Code = "",
    string Dim2Code = "",
    string Dim3Code = "",
    string Dim4Code = "",
    bool IncludeBudgets = false,
    bool Blocked = false);

public sealed record AnalysisCubeCell(
    string AccountNo,
    string AccountName,
    string Dim1Value,
    string Dim2Value,
    decimal DebitAmount,
    decimal CreditAmount,
    decimal NetAmount);

public sealed record FinReportRowInput(
    string RowNo,
    string Description,
    FinReportRowType RowType,
    string Totaling = "",
    bool Bold = false,
    bool InvertSign = false);

public sealed record FinReportColInput(
    string Header,
    FinReportColType ColType,
    int PeriodOffsetMonths = 0);

public sealed record UpsertFinReportRequest(
    string Code,
    string Name,
    string Description,
    IReadOnlyList<FinReportRowInput> Rows,
    IReadOnlyList<FinReportColInput> Columns);

public sealed record EvaluatedFinReportRow(
    string RowNo,
    string Description,
    FinReportRowType RowType,
    bool Bold,
    IReadOnlyList<decimal> Values);

public sealed record EvaluatedFinReport(
    string Code,
    string Name,
    DateOnly FromDate,
    DateOnly ToDate,
    IReadOnlyList<string> ColumnHeaders,
    IReadOnlyList<EvaluatedFinReportRow> Rows);

public sealed class GlAnalysisService(IBookContextFactory factory)
{
    private static string Norm(string raw, string field)
    {
        var s = (raw ?? "").Trim().ToUpperInvariant();
        if (string.IsNullOrEmpty(s)) throw new ValidationDomainException($"{field} is required.");
        return s.Length > 32 ? s[..32] : s;
    }

    public Task<List<AnalysisView>> ListAnalysisViewsAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
            db.AnalysisViews.AsNoTracking().OrderBy(x => x.Code).ToListAsync(ct), ct);

    public Task<AnalysisView> UpsertAnalysisViewAsync(CallerContext caller, UpsertAnalysisViewRequest req, CancellationToken ct = default)
    {
        var code = Norm(req.Code, "Analysis view code");
        if (string.IsNullOrWhiteSpace(req.Name)) throw new ValidationDomainException("Analysis view name is required.");

        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var row = await db.AnalysisViews.FirstOrDefaultAsync(x => x.Code == code, ct);
            if (row == null)
            {
                row = new AnalysisView { Code = code, CreatedBy = caller.Email };
                db.AnalysisViews.Add(row);
            }
            row.Name = req.Name.Trim();
            row.AccountFilter = req.AccountFilter.Trim();
            row.Dim1Code = req.Dim1Code.Trim().ToUpperInvariant();
            row.Dim2Code = req.Dim2Code.Trim().ToUpperInvariant();
            row.Dim3Code = req.Dim3Code.Trim().ToUpperInvariant();
            row.Dim4Code = req.Dim4Code.Trim().ToUpperInvariant();
            row.IncludeBudgets = req.IncludeBudgets;
            row.Blocked = req.Blocked;
            row.Version++;
            await db.SaveChangesAsync(ct);
            return row;
        }, ct);
    }

    public Task<List<AnalysisCubeCell>> EvaluateAnalysisViewAsync(
        CallerContext caller,
        string code,
        DateOnly fromDate,
        DateOnly toDate,
        CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, async db =>
        {
            var c = Norm(code, "Analysis view code");
            var view = await db.AnalysisViews.AsNoTracking().FirstOrDefaultAsync(x => x.Code == c, ct)
                ?? throw new NotFoundDomainException($"Analysis view '{c}' not found.");

            var accounts = await db.GlAccounts.AsNoTracking().ToDictionaryAsync(x => x.Id, ct);
            var entries = await db.GlEntries.AsNoTracking()
                .Where(e => e.PostingDate >= fromDate && e.PostingDate <= toDate)
                .ToListAsync(ct);

            var dimSetIds = entries.Where(e => e.DimensionSetId.HasValue).Select(e => e.DimensionSetId!.Value).Distinct().ToList();
            var dimLookup = dimSetIds.Count == 0
                ? new Dictionary<int, Dictionary<string, string>>()
                : (await db.DimensionSetEntries.AsNoTracking()
                    .Where(x => dimSetIds.Contains(x.DimensionSetId))
                    .ToListAsync(ct))
                    .GroupBy(x => x.DimensionSetId)
                    .ToDictionary(g => g.Key, g => g.ToDictionary(x => x.DimensionCode, x => x.DimensionValueCode, StringComparer.OrdinalIgnoreCase));

            var filtered = entries.Where(e =>
                accounts.TryGetValue(e.AccountId, out var acc) && MatchesFilter(acc.Code, view.AccountFilter));

            return filtered
                .GroupBy(e =>
                {
                    var acc = accounts[e.AccountId];
                    var dims = e.DimensionSetId.HasValue && dimLookup.TryGetValue(e.DimensionSetId.Value, out var d) ? d : null;
                    var d1 = string.IsNullOrEmpty(view.Dim1Code) || dims == null ? "" : dims.GetValueOrDefault(view.Dim1Code, "");
                    var d2 = string.IsNullOrEmpty(view.Dim2Code) || dims == null ? "" : dims.GetValueOrDefault(view.Dim2Code, "");
                    return (acc.Code, acc.Name, d1, d2);
                })
                .Select(g => new AnalysisCubeCell(
                    AccountNo: g.Key.Code,
                    AccountName: g.Key.Name,
                    Dim1Value: g.Key.d1,
                    Dim2Value: g.Key.d2,
                    DebitAmount: Math.Round(g.Sum(x => x.DebitAmount), 2, MidpointRounding.ToEven),
                    CreditAmount: Math.Round(g.Sum(x => x.CreditAmount), 2, MidpointRounding.ToEven),
                    NetAmount: Math.Round(g.Sum(x => x.Amount), 2, MidpointRounding.ToEven)))
                .OrderBy(r => r.AccountNo).ThenBy(r => r.Dim1Value).ThenBy(r => r.Dim2Value)
                .ToList();
        }, ct);

    public Task<List<FinReportDefinition>> ListFinReportsAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
            db.FinReportDefinitions.AsNoTracking()
                .Include(x => x.Rows.OrderBy(r => r.LineNo))
                .Include(x => x.Columns.OrderBy(c => c.ColNo))
                .OrderBy(x => x.Code).ToListAsync(ct), ct);

    public Task<FinReportDefinition> UpsertFinReportAsync(CallerContext caller, UpsertFinReportRequest req, CancellationToken ct = default)
    {
        var code = Norm(req.Code, "Report code");
        if (string.IsNullOrWhiteSpace(req.Name)) throw new ValidationDomainException("Report name is required.");
        if (req.Rows.Count == 0 || req.Columns.Count == 0)
            throw new ValidationDomainException("Financial report requires at least one row and one column.");

        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var def = await db.FinReportDefinitions
                .Include(x => x.Rows)
                .Include(x => x.Columns)
                .FirstOrDefaultAsync(x => x.Code == code, ct);
            if (def == null)
            {
                def = new FinReportDefinition { Code = code, CreatedBy = caller.Email };
                db.FinReportDefinitions.Add(def);
            }
            def.Name = req.Name.Trim();
            def.Description = req.Description.Trim();
            def.Version++;
            def.Rows.Clear();
            def.Columns.Clear();

            int lineNo = 10;
            foreach (var r in req.Rows)
            {
                def.Rows.Add(new FinReportRow
                {
                    LineNo = lineNo,
                    RowNo = r.RowNo.Trim().ToUpperInvariant(),
                    Description = r.Description.Trim(),
                    RowType = r.RowType,
                    Totaling = r.Totaling.Trim(),
                    Bold = r.Bold,
                    InvertSign = r.InvertSign
                });
                lineNo += 10;
            }

            int colNo = 10;
            foreach (var c in req.Columns)
            {
                def.Columns.Add(new FinReportCol
                {
                    ColNo = colNo,
                    Header = c.Header.Trim(),
                    ColType = c.ColType,
                    PeriodOffsetMonths = c.PeriodOffsetMonths
                });
                colNo += 10;
            }

            await db.SaveChangesAsync(ct);
            return def;
        }, ct);
    }

    public Task DeleteFinReportAsync(CallerContext caller, string code, CancellationToken ct = default)
    {
        var norm = code.Trim().ToUpperInvariant();
        return factory.WriteBookAsync(caller, false, async db =>
        {
            var def = await db.FinReportDefinitions.FirstOrDefaultAsync(d => d.Code == norm, ct)
                ?? throw new NotFoundDomainException($"Report definition '{code}' not found.");
            var rows = await db.FinReportRows.Where(r => r.FinReportDefinitionId == def.Id).ToListAsync(ct);
            db.FinReportRows.RemoveRange(rows);
            db.FinReportDefinitions.Remove(def);
            await db.SaveChangesAsync(ct);
            return true;
        }, ct);
    }

    public Task<EvaluatedFinReport> EvaluateFinReportAsync(
        CallerContext caller,
        string code,
        DateOnly fromDate,
        DateOnly toDate,
        CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, async db =>
        {
            var c = Norm(code, "Report code");
            var def = await db.FinReportDefinitions.AsNoTracking()
                .Include(x => x.Rows.OrderBy(r => r.LineNo))
                .Include(x => x.Columns.OrderBy(col => col.ColNo))
                .FirstOrDefaultAsync(x => x.Code == c, ct)
                ?? throw new NotFoundDomainException($"Financial report '{c}' not found.");

            var accounts = await db.GlAccounts.AsNoTracking().ToDictionaryAsync(x => x.Id, ct);
            var minOffset = def.Columns.Min(col => col.PeriodOffsetMonths);
            var maxOffset = def.Columns.Max(col => col.PeriodOffsetMonths);
            var earliest = fromDate.AddMonths(Math.Min(0, minOffset));
            var latest = toDate.AddMonths(Math.Max(0, maxOffset));
            var hasBalanceCol = def.Columns.Any(col => col.ColType == FinReportColType.BalanceAtDate);

            var entries = await db.GlEntries.AsNoTracking()
                .Where(e => (hasBalanceCol || e.PostingDate >= earliest) && e.PostingDate <= latest)
                .Select(e => new { e.AccountId, e.PostingDate, e.Amount })
                .ToListAsync(ct);

            var rowValues = new Dictionary<string, decimal[]>(StringComparer.OrdinalIgnoreCase);
            var outRows = new List<EvaluatedFinReportRow>();

            foreach (var r in def.Rows)
            {
                var vals = new decimal[def.Columns.Count];
                for (int i = 0; i < def.Columns.Count; i++)
                {
                    var col = def.Columns[i];
                    var cFrom = fromDate.AddMonths(col.PeriodOffsetMonths);
                    var cTo = toDate.AddMonths(col.PeriodOffsetMonths);

                    decimal v = 0m;
                    if (r.RowType is FinReportRowType.Posting or FinReportRowType.Totaling)
                    {
                        var sum = entries
                            .Where(e => (col.ColType == FinReportColType.BalanceAtDate
                                    ? e.PostingDate <= cTo
                                    : (e.PostingDate >= cFrom && e.PostingDate <= cTo))
                                && accounts.TryGetValue(e.AccountId, out var acc)
                                && MatchesFilter(acc.Code, r.Totaling))
                            .Sum(e => e.Amount);
                        v = Math.Round(r.InvertSign ? -sum : sum, 2, MidpointRounding.ToEven);
                    }
                    else if (r.RowType == FinReportRowType.Formula)
                    {
                        v = Math.Round(EvalRowFormula(r.Totaling, rowValues, i), 2, MidpointRounding.ToEven);
                    }
                    vals[i] = v;
                }

                if (!string.IsNullOrEmpty(r.RowNo)) rowValues[r.RowNo] = vals;
                outRows.Add(new EvaluatedFinReportRow(r.RowNo, r.Description, r.RowType, r.Bold, vals));
            }

            return new EvaluatedFinReport(
                Code: def.Code,
                Name: def.Name,
                FromDate: fromDate,
                ToDate: toDate,
                ColumnHeaders: def.Columns.Select(col => col.Header).ToList(),
                Rows: outRows);
        }, ct);

    private static bool MatchesFilter(string accountNo, string filter)
    {
        if (string.IsNullOrWhiteSpace(filter)) return true;
        foreach (var part in filter.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var range = part.Split("..", StringSplitOptions.TrimEntries);
            if (range.Length == 2)
            {
                if (string.Compare(accountNo, range[0], StringComparison.OrdinalIgnoreCase) >= 0
                    && string.Compare(accountNo, range[1], StringComparison.OrdinalIgnoreCase) <= 0)
                    return true;
            }
            else if (string.Equals(accountNo, part, StringComparison.OrdinalIgnoreCase)
                     || (part.EndsWith('*') && accountNo.StartsWith(part[..^1], StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }
        }
        return false;
    }

    private static decimal EvalRowFormula(string expr, Dictionary<string, decimal[]> rowValues, int colIdx)
    {
        if (string.IsNullOrWhiteSpace(expr)) return 0m;
        decimal acc = 0m;
        int sign = 1;
        int i = 0;
        var s = expr.Replace(" ", "");
        while (i < s.Length)
        {
            if (s[i] == '+') { sign = 1; i++; continue; }
            if (s[i] == '-') { sign = -1; i++; continue; }
            int start = i;
            while (i < s.Length && s[i] != '+' && s[i] != '-') i++;
            var token = s[start..i];
            if (rowValues.TryGetValue(token, out var vals) && colIdx < vals.Length)
                acc += sign * vals[colIdx];
        }
        return acc;
    }
}

public static class GlAnalysisEndpoints
{
    public static RouteGroupBuilder MapGlAnalysisEndpoints(this RouteGroupBuilder book, BookCallerResolver resolve)
    {
        var g = book.MapGroup("/gl/analysis").WithTags("General Ledger Analysis");

        g.MapGet("/views", async (HttpContext ctx, string bookSlug, GlAnalysisService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListAnalysisViewsAsync(await resolve(ctx, bookSlug, ct), ct)));

        g.MapPost("/views", async (HttpContext ctx, string bookSlug, UpsertAnalysisViewRequest req, GlAnalysisService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertAnalysisViewAsync(await resolve(ctx, bookSlug, ct), req, ct)));

        g.MapGet("/views/{code}/evaluate", async (HttpContext ctx, string bookSlug, string code, DateOnly fromDate, DateOnly toDate, GlAnalysisService svc, CancellationToken ct) =>
            Results.Ok(await svc.EvaluateAnalysisViewAsync(await resolve(ctx, bookSlug, ct), code, fromDate, toDate, ct)));

        g.MapGet("/fin-reports", async (HttpContext ctx, string bookSlug, GlAnalysisService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListFinReportsAsync(await resolve(ctx, bookSlug, ct), ct)));

        g.MapPost("/fin-reports", async (HttpContext ctx, string bookSlug, UpsertFinReportRequest req, GlAnalysisService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertFinReportAsync(await resolve(ctx, bookSlug, ct), req, ct)));

        g.MapGet("/fin-reports/{code}/evaluate", async (HttpContext ctx, string bookSlug, string code, DateOnly fromDate, DateOnly toDate, GlAnalysisService svc, CancellationToken ct) =>
            Results.Ok(await svc.EvaluateFinReportAsync(await resolve(ctx, bookSlug, ct), code, fromDate, toDate, ct)));

        return book;
    }
}
