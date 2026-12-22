using System.Text;
using System.Text.Json;
using Dapper;
using Ledgerline.Core.Persistence;
using Ledgerline.Core.Primitives;
using Ledgerline.Core.Security;
using Ledgerline.Modules.Foundation;
using Ledgerline.Modules.Gl;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Ledgerline.Modules.Reporting;

public sealed record CogsSplitRow(
    int ItemId,
    string ItemNo,
    string ItemName,
    decimal QuantitySold,
    decimal DirectCostAmount,
    decimal IndirectOrVarianceAmount,
    decimal TotalCogsAmount);

public sealed record ReportDefinitionDto(
    string Code,
    string Name,
    string ReportKind,
    string RowsJson,
    DateTime UpdatedAt);

public sealed record UpsertReportDefinitionRequest(
    string Code,
    string Name,
    string ReportKind,
    List<ReportRowSpec> Rows);

public sealed record ReportRowSpec(
    string RowNo,
    string Label,
    string AccountCodePrefix,
    int Sign = 1);

public sealed record CloneReportDefinitionRequest(string NewCode, string? NewName = null);
public sealed record ReportRunRow(string RowNo, string Label, string AccountCodePrefix, decimal Amount);
public sealed record ReportRunResult(string Code, string Name, string ReportKind, DateOnly FromDate, DateOnly ToDate, List<ReportRunRow> Rows, decimal Total);

public sealed class ReportingParityService(IBookContextFactory factory, ReportingService reportingSvc, PersistenceOptions pgOptions)
{
    private readonly PersistenceOptions _unusedPgOptions = pgOptions;

    private static ReportDefinitionDto ToDto(FinReportDefinition def, IEnumerable<FinReportRow> rows)
    {
        var specs = rows.OrderBy(r => r.LineNo).Select(r => new ReportRowSpec(
            r.RowNo,
            r.Description,
            r.Totaling,
            r.InvertSign ? -1 : 1)).ToList();
        var kind = string.IsNullOrWhiteSpace(def.Description) ? "IncomeStatement" : def.Description.Trim();
        return new ReportDefinitionDto(def.Code, def.Name, kind, JsonSerializer.Serialize(specs), def.CreatedAt.UtcDateTime);
    }

    public Task<List<CogsSplitRow>> GetCogsSplitAsync(CallerContext caller, DateOnly from, DateOnly to, CancellationToken ct = default) =>
        factory.ReadSqlAsync(caller.BookSchema, async (conn, _) =>
        {
            const string sql = """
                SELECT
                    i."Id" AS ItemId,
                    i."ItemNo" AS ItemNo,
                    i."Name" AS ItemName,
                    COALESCE(SUM(ABS(ile."Quantity")), 0) AS QuantitySold,
                    COALESCE(SUM(CASE WHEN ve."ValueEntryType" = 'DirectCost' THEN ABS(ve."CostAmountActual") ELSE 0 END), 0) AS DirectCostAmount,
                    COALESCE(SUM(CASE WHEN ve."ValueEntryType" <> 'DirectCost' THEN ABS(ve."CostAmountActual") ELSE 0 END), 0) AS IndirectOrVarianceAmount,
                    COALESCE(SUM(ABS(ve."CostAmountActual")), 0) AS TotalCogsAmount
                FROM inv_item i
                JOIN inv_item_ledger_entry ile ON ile."ItemId" = i."Id"
                LEFT JOIN inv_value_entry ve ON ve."ItemLedgerEntryId" = ile."Id"
                WHERE ile."EntryType" = 'Sale'
                  AND ile."PostingDate" BETWEEN @from AND @to
                GROUP BY i."Id", i."ItemNo", i."Name"
                ORDER BY TotalCogsAmount DESC, i."ItemNo";
                """;
            var rows = await conn.QueryAsync<CogsSplitRow>(sql, new { from = from.ToDateTime(TimeOnly.MinValue), to = to.ToDateTime(TimeOnly.MinValue) });
            return rows.ToList();
        }, ct);

    public async Task<string> ExportCogsSplitCsvAsync(CallerContext caller, DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        var rows = await GetCogsSplitAsync(caller, from, to, ct);
        var sb = new StringBuilder();
        sb.AppendLine("ItemId,ItemNo,ItemName,QuantitySold,DirectCostAmount,IndirectOrVarianceAmount,TotalCogsAmount");
        foreach (var r in rows)
            sb.AppendLine($"{r.ItemId},\"{Esc(r.ItemNo)}\",\"{Esc(r.ItemName)}\",{r.QuantitySold:F4},{r.DirectCostAmount:F2},{r.IndirectOrVarianceAmount:F2},{r.TotalCogsAmount:F2}");
        return sb.ToString();
    }

    public Task<string> ExportTrialBalanceCsvAsync(CallerContext caller, DateOnly from, DateOnly to, CancellationToken ct = default) =>
        factory.ReadSqlAsync(caller.BookSchema, async (conn, _) =>
        {
            const string sql = """
                SELECT
                    a."Code" AS code,
                    a."Name" AS name,
                    COALESCE(SUM(CASE WHEN e."PostingDate" < @from THEN e."Amount" ELSE 0 END), 0) AS opening,
                    COALESCE(SUM(CASE WHEN e."PostingDate" BETWEEN @from AND @to AND e."Amount" > 0 THEN e."Amount" ELSE 0 END), 0) AS perioddebit,
                    COALESCE(SUM(CASE WHEN e."PostingDate" BETWEEN @from AND @to AND e."Amount" < 0 THEN ABS(e."Amount") ELSE 0 END), 0) AS periodcredit,
                    COALESCE(SUM(CASE WHEN e."PostingDate" <= @to THEN e."Amount" ELSE 0 END), 0) AS closing
                FROM gl_account a
                LEFT JOIN gl_entry e ON e."AccountId" = a."Id"
                GROUP BY a."Code", a."Name"
                ORDER BY a."Code";
                """;
            var rows = await conn.QueryAsync(sql, new { from = from.ToDateTime(TimeOnly.MinValue), to = to.ToDateTime(TimeOnly.MinValue) });
            var sb = new StringBuilder();
            sb.AppendLine("Code,Name,Opening,PeriodDebit,PeriodCredit,Closing");
            foreach (var r in rows)
                sb.AppendLine($"\"{Esc((string)r.code)}\",\"{Esc((string)r.name)}\",{(decimal)r.opening:F2},{(decimal)r.perioddebit:F2},{(decimal)r.periodcredit:F2},{(decimal)r.closing:F2}");
            return sb.ToString();
        }, ct);

    public Task<string> ExportGlDetailCsvAsync(CallerContext caller, int accountId, DateOnly from, DateOnly to, CancellationToken ct = default) =>
        factory.ReadSqlAsync(caller.BookSchema, async (conn, _) =>
        {
            const string sql = """
                SELECT "EntryNo" AS entry_no, "PostingDate" AS posting_date, "DocumentNo" AS document_no, "SourceCode" AS source_code, "Description" AS description, "Amount" AS amount
                FROM gl_entry
                WHERE "AccountId" = @accountId AND "PostingDate" BETWEEN @from AND @to
                ORDER BY "PostingDate", "EntryNo";
                """;
            var rows = await conn.QueryAsync(sql, new { accountId, from = from.ToDateTime(TimeOnly.MinValue), to = to.ToDateTime(TimeOnly.MinValue) });
            var sb = new StringBuilder();
            sb.AppendLine("EntryNo,PostingDate,DocumentNo,SourceCode,Description,Debit,Credit");
            foreach (var r in rows)
            {
                decimal amt = r.amount;
                var dr = amt > 0m ? amt : 0m;
                var cr = amt < 0m ? Math.Abs(amt) : 0m;
                sb.AppendLine($"{r.entry_no},{r.posting_date:yyyy-MM-dd},\"{Esc((string)r.document_no)}\",\"{Esc((string)r.source_code)}\",\"{Esc((string)r.description)}\",{dr:F2},{cr:F2}");
            }
            return sb.ToString();
        }, ct);

    public async Task<string> ExportDatasetCsvAsync(CallerContext caller, string code, CancellationToken ct = default)
    {
        var page = await reportingSvc.QueryDatasetAsync(caller, code, new DatasetQuery(PageSize: 5000), ct);
        var sb = new StringBuilder();
        if (page.Items.Count == 0) return "";
        var cols = page.Items[0].Keys.ToList();
        sb.AppendLine(string.Join(",", cols.Select(c => $"\"{Esc(c)}\"")));
        foreach (var row in page.Items)
            sb.AppendLine(string.Join(",", cols.Select(c => $"\"{Esc(row.TryGetValue(c, out var v) && v != null ? v.ToString()! : "")}\"")));
        return sb.ToString();
    }

    private sealed record FinDefSqlRow(int Id, string Code, string Name, string? Description, DateTime CreatedAt);
    private sealed record FinRowSqlRow(int FinReportDefinitionId, int LineNo, string RowNo, string Description, string Totaling, bool InvertSign);

    private static ReportDefinitionDto ToDtoFromSql(FinDefSqlRow def, IEnumerable<FinRowSqlRow> rows)
    {
        var specs = rows.OrderBy(r => r.LineNo).Select(r => new ReportRowSpec(
            r.RowNo,
            r.Description,
            r.Totaling,
            r.InvertSign ? -1 : 1)).ToList();
        var kind = string.IsNullOrWhiteSpace(def.Description) ? "IncomeStatement" : def.Description.Trim();
        return new ReportDefinitionDto(def.Code, def.Name, kind, JsonSerializer.Serialize(specs), DateTime.SpecifyKind(def.CreatedAt, DateTimeKind.Utc));
    }

    public Task<List<ReportDefinitionDto>> ListDefinitionsAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadSqlAsync(caller.BookSchema, async (conn, _) =>
        {
            var defs = (await conn.QueryAsync<FinDefSqlRow>(
                "SELECT \"Id\", \"Code\", \"Name\", \"Description\", \"CreatedAt\" FROM gl_fin_report_def ORDER BY \"Code\"")).ToList();
            if (defs.Count == 0) return [];
            var rows = (await conn.QueryAsync<FinRowSqlRow>(
                "SELECT \"FinReportDefinitionId\", \"LineNo\", \"RowNo\", \"Description\", \"Totaling\", \"InvertSign\" FROM gl_fin_report_row ORDER BY \"LineNo\"")).ToList();
            var byDef = rows.ToLookup(r => r.FinReportDefinitionId);
            return defs.Select(d => ToDtoFromSql(d, byDef[d.Id])).ToList();
        }, ct);

    public Task<ReportDefinitionDto> GetDefinitionAsync(CallerContext caller, string code, CancellationToken ct = default) =>
        factory.ReadSqlAsync(caller.BookSchema, async (conn, _) =>
        {
            var norm = code.Trim().ToUpperInvariant();
            var def = await conn.QueryFirstOrDefaultAsync<FinDefSqlRow>(
                "SELECT \"Id\", \"Code\", \"Name\", \"Description\", \"CreatedAt\" FROM gl_fin_report_def WHERE \"Code\" = @norm",
                new { norm })
                ?? throw new NotFoundDomainException($"Report definition '{code}' not found.");
            var rows = (await conn.QueryAsync<FinRowSqlRow>(
                "SELECT \"FinReportDefinitionId\", \"LineNo\", \"RowNo\", \"Description\", \"Totaling\", \"InvertSign\" FROM gl_fin_report_row WHERE \"FinReportDefinitionId\" = @id ORDER BY \"LineNo\"",
                new { id = def.Id })).ToList();
            return ToDtoFromSql(def, rows);
        }, ct);

    public async Task<ReportDefinitionDto> UpsertDefinitionAsync(CallerContext caller, UpsertReportDefinitionRequest req, CancellationToken ct = default)
    {
        var code = req.Code.Trim().ToUpperInvariant();
        if (string.IsNullOrEmpty(code)) throw new ValidationDomainException("Report definition code is required.");
        var kind = string.IsNullOrWhiteSpace(req.ReportKind) ? "IncomeStatement" : req.ReportKind.Trim();
        var specs = req.Rows ?? [];
        var glAnalysis = new GlAnalysisService(factory);
        var def = await glAnalysis.UpsertFinReportAsync(caller, new UpsertFinReportRequest(
            code,
            req.Name.Trim(),
            kind,
            specs.Select(s => new FinReportRowInput(
                s.RowNo,
                s.Label,
                FinReportRowType.Posting,
                s.AccountCodePrefix,
                false,
                s.Sign < 0)).ToList(),
            [new FinReportColInput("Amount", FinReportColType.NetChange)]), ct);
        return ToDto(def, def.Rows);
    }

    public async Task<ReportDefinitionDto> CloneDefinitionAsync(CallerContext caller, string code, CloneReportDefinitionRequest req, CancellationToken ct = default)
    {
        var src = await GetDefinitionAsync(caller, code, ct);
        var rows = JsonSerializer.Deserialize<List<ReportRowSpec>>(src.RowsJson) ?? [];
        return await UpsertDefinitionAsync(caller, new UpsertReportDefinitionRequest(
            req.NewCode,
            string.IsNullOrWhiteSpace(req.NewName) ? $"{src.Name} (Copy)" : req.NewName.Trim(),
            src.ReportKind,
            rows), ct);
    }

    public Task DeleteDefinitionAsync(CallerContext caller, string code, CancellationToken ct = default) =>
        new GlAnalysisService(factory).DeleteFinReportAsync(caller, code, ct);

    public async Task<ReportRunResult> RunDefinitionAsync(CallerContext caller, string code, DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        var def = await GetDefinitionAsync(caller, code, ct);
        var specs = JsonSerializer.Deserialize<List<ReportRowSpec>>(def.RowsJson) ?? [];
        var isBs = string.Equals(def.ReportKind, "BalanceSheet", StringComparison.OrdinalIgnoreCase);

        return await factory.ReadSqlAsync(caller.BookSchema, async (conn, _) =>
        {
            var results = new List<ReportRunRow>();
            foreach (var s in specs)
            {
                var sql = isBs
                    ? "SELECT COALESCE(SUM(e.\"Amount\"), 0) FROM gl_entry e JOIN gl_account a ON a.\"Id\" = e.\"AccountId\" WHERE a.\"Code\" LIKE @pfx AND e.\"PostingDate\" <= @to"
                    : "SELECT COALESCE(SUM(e.\"Amount\"), 0) FROM gl_entry e JOIN gl_account a ON a.\"Id\" = e.\"AccountId\" WHERE a.\"Code\" LIKE @pfx AND e.\"PostingDate\" BETWEEN @from AND @to";
                var raw = await conn.ExecuteScalarAsync<decimal>(sql, new { pfx = s.AccountCodePrefix + "%", from = from.ToDateTime(TimeOnly.MinValue), to = to.ToDateTime(TimeOnly.MinValue) });
                results.Add(new ReportRunRow(s.RowNo, s.Label, s.AccountCodePrefix, raw * (s.Sign == 0 ? 1 : s.Sign)));
            }
            return new ReportRunResult(def.Code, def.Name, def.ReportKind, from, to, results, results.Sum(r => r.Amount));
        }, ct);
    }

    public async Task<string> ExportRunCsvAsync(CallerContext caller, string code, DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        var run = await RunDefinitionAsync(caller, code, from, to, ct);
        var sb = new StringBuilder();
        sb.AppendLine("RowNo,Label,AccountCodePrefix,Amount");
        foreach (var r in run.Rows)
            sb.AppendLine($"\"{Esc(r.RowNo)}\",\"{Esc(r.Label)}\",\"{Esc(r.AccountCodePrefix)}\",{r.Amount:F2}");
        sb.AppendLine($"\"TOTAL\",\"Total\",\"\",{run.Total:F2}");
        return sb.ToString();
    }

    private static string Esc(string s) => (s ?? string.Empty).Replace("\"", "\"\"");
}

public static class ReportingParityEndpoints
{
    public static RouteGroupBuilder MapReportingParityEndpoints(this RouteGroupBuilder bookGroup, BookCallerResolver resolveCaller)
    {
        var r = bookGroup.MapGroup("/reporting").WithTags("Reporting Parity");

        r.MapGet("/cogs-split", async (HttpContext ctx, string bookSlug, DateOnly from, DateOnly to, ReportingParityService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetCogsSplitAsync(await resolveCaller(ctx, bookSlug, ct), from, to, ct)));
        r.MapGet("/cogs-split/export", async (HttpContext ctx, string bookSlug, DateOnly from, DateOnly to, ReportingParityService svc, CancellationToken ct) =>
            Results.File(Encoding.UTF8.GetBytes(await svc.ExportCogsSplitCsvAsync(await resolveCaller(ctx, bookSlug, ct), from, to, ct)), "text/csv; charset=utf-8", "cogs-split.csv"));
        r.MapGet("/trial-balance-by-period/export", async (HttpContext ctx, string bookSlug, DateOnly from, DateOnly to, ReportingParityService svc, CancellationToken ct) =>
            Results.File(Encoding.UTF8.GetBytes(await svc.ExportTrialBalanceCsvAsync(await resolveCaller(ctx, bookSlug, ct), from, to, ct)), "text/csv; charset=utf-8", "trial-balance.csv"));
        r.MapGet("/gl-detail/{accountId:int}/export", async (HttpContext ctx, string bookSlug, int accountId, DateOnly from, DateOnly to, ReportingParityService svc, CancellationToken ct) =>
            Results.File(Encoding.UTF8.GetBytes(await svc.ExportGlDetailCsvAsync(await resolveCaller(ctx, bookSlug, ct), accountId, from, to, ct)), "text/csv; charset=utf-8", $"gl-detail-{accountId}.csv"));
        r.MapGet("/datasets/{code}/export", async (HttpContext ctx, string bookSlug, string code, ReportingParityService svc, CancellationToken ct) =>
            Results.File(Encoding.UTF8.GetBytes(await svc.ExportDatasetCsvAsync(await resolveCaller(ctx, bookSlug, ct), code, ct)), "text/csv; charset=utf-8", $"{code}.csv"));

        r.MapGet("/definitions", async (HttpContext ctx, string bookSlug, ReportingParityService svc, CancellationToken ct) =>
            Results.Ok(await svc.ListDefinitionsAsync(await resolveCaller(ctx, bookSlug, ct), ct)));
        r.MapGet("/definitions/{code}", async (HttpContext ctx, string bookSlug, string code, ReportingParityService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetDefinitionAsync(await resolveCaller(ctx, bookSlug, ct), code, ct)));
        r.MapPost("/definitions", async (HttpContext ctx, string bookSlug, UpsertReportDefinitionRequest req, ReportingParityService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertDefinitionAsync(await resolveCaller(ctx, bookSlug, ct), req, ct)));
        r.MapPut("/definitions/{code}", async (HttpContext ctx, string bookSlug, string code, UpsertReportDefinitionRequest req, ReportingParityService svc, CancellationToken ct) =>
            Results.Ok(await svc.UpsertDefinitionAsync(await resolveCaller(ctx, bookSlug, ct), req with { Code = code }, ct)));
        r.MapPost("/definitions/{code}/clone", async (HttpContext ctx, string bookSlug, string code, CloneReportDefinitionRequest req, ReportingParityService svc, CancellationToken ct) =>
            Results.Ok(await svc.CloneDefinitionAsync(await resolveCaller(ctx, bookSlug, ct), code, req, ct)));
        r.MapDelete("/definitions/{code}", async (HttpContext ctx, string bookSlug, string code, ReportingParityService svc, CancellationToken ct) =>
        {
            await svc.DeleteDefinitionAsync(await resolveCaller(ctx, bookSlug, ct), code, ct);
            return Results.NoContent();
        });
        r.MapGet("/run/{code}", async (HttpContext ctx, string bookSlug, string code, DateOnly from, DateOnly to, ReportingParityService svc, CancellationToken ct) =>
            Results.Ok(await svc.RunDefinitionAsync(await resolveCaller(ctx, bookSlug, ct), code, from, to, ct)));
        r.MapGet("/run/{code}/export", async (HttpContext ctx, string bookSlug, string code, DateOnly from, DateOnly to, ReportingParityService svc, CancellationToken ct) =>
            Results.File(Encoding.UTF8.GetBytes(await svc.ExportRunCsvAsync(await resolveCaller(ctx, bookSlug, ct), code, from, to, ct)), "text/csv; charset=utf-8", $"report-{code}.csv"));

        return bookGroup;
    }
}
