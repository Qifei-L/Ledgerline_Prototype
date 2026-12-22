using Dapper;
using Ledgerline.Core.Persistence;
using Ledgerline.Core.Primitives;
using Ledgerline.Modules.Foundation;
using Microsoft.EntityFrameworkCore;

namespace Ledgerline.Modules.Gl;

public sealed record FxRevaluationRequest(
    DateOnly AsOfDate,
    DateOnly? PostingDate = null,
    DateOnly? AutoReverseOnDate = null,
    string? CurrencyCode = null,
    string? DocumentNo = null,
    string Description = "Foreign Currency Revaluation");

public sealed record FxRevaluationLinePreview(
    int AccountId,
    string AccountCode,
    string AccountName,
    string CurrencyCode,
    decimal SourceBalance,
    decimal CurrentLcyBalance,
    decimal ExchangeRate,
    decimal RevaluedLcyBalance,
    decimal AdjustmentLcy,
    int OffsetAccountId);

public sealed record FxRevaluationResult(
    DateOnly AsOfDate,
    DateOnly PostingDate,
    string LcyCode,
    List<FxRevaluationLinePreview> Lines,
    decimal TotalNetAdjustment,
    int? PostedTransactionNo = null,
    int? AutoReversalTransactionNo = null);

public sealed record SaveRecurringTemplateLineRequest(
    int AccountId,
    string Description,
    decimal Amount,
    int? DimensionSetId = null);

public sealed record SaveRecurringTemplateRequest(
    string Code,
    string Name,
    RecurringMethod Method,
    RecurringFrequency Frequency,
    DateOnly NextPostingDate,
    DateOnly? ExpirationDate,
    string SourceCode,
    bool Active,
    List<SaveRecurringTemplateLineRequest> Lines);

public sealed record ExecuteRecurringRequest(
    DateOnly? PostingDate = null,
    DateOnly? ReversalDate = null,
    string? DocumentNo = null);

public sealed record RecurringExecutionResult(
    int TemplateId,
    string TemplateCode,
    DateOnly PostingDate,
    DateOnly NextPostingDate,
    int PostedTransactionNo,
    int? ReversalTransactionNo);

public sealed record SaveGlBudgetRequest(
    string Code,
    string Name,
    string Description = "",
    bool Blocked = false);

public sealed record SaveGlBudgetEntryInput(
    int AccountId,
    DateOnly Date,
    decimal Amount,
    int? DimensionSetId = null,
    string Description = "");

public sealed record BudgetVsActualRow(
    int AccountId,
    string AccountCode,
    string AccountName,
    AccountCategory Category,
    decimal BudgetAmount,
    decimal ActualAmount,
    decimal Variance,
    decimal? VariancePct);

public sealed record BudgetVsActualReport(
    string BudgetCode,
    string BudgetName,
    DateOnly FromDate,
    DateOnly ToDate,
    string Currency,
    List<BudgetVsActualRow> Rows,
    decimal TotalBudget,
    decimal TotalActual,
    decimal TotalVariance);

public sealed class GlOperationsService(IBookContextFactory factory)
{
    // ── Foreign Currency Revaluation (Unrealized FX Gain/Loss) ───────────

    public Task<FxRevaluationResult> PreviewFxRevaluationAsync(
        CallerContext caller,
        FxRevaluationRequest req,
        CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
            ComputeFxRevaluationAsync(db, req, ct), ct);

    public Task<FxRevaluationResult> PostFxRevaluationAsync(
        CallerContext caller,
        FxRevaluationRequest req,
        CancellationToken ct = default)
    {
        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var preview = await ComputeFxRevaluationAsync(db, req, ct);
            if (preview.Lines.Count == 0)
                return preview;

            var postDate = req.PostingDate ?? req.AsOfDate;
            var docNo = string.IsNullOrWhiteSpace(req.DocumentNo)
                ? await FoundationService.AllocateNextNoAsync(db, "JV", postDate, ct)
                : req.DocumentNo.Trim();

            var lines = new List<PostingLineInput>(preview.Lines.Count * 2);
            var lineNo = 10;
            foreach (var l in preview.Lines)
            {
                // Adjust LCY balance on the foreign-currency GL account while keeping SourceAmount = 0
                lines.Add(new PostingLineInput(
                    LineNo: lineNo,
                    AccountId: l.AccountId,
                    PostingDate: postDate,
                    DocumentDate: req.AsOfDate,
                    DocumentNo: docNo,
                    Amount: l.AdjustmentLcy,
                    Description: $"{req.Description} ({l.CurrencyCode} @ {l.ExchangeRate:0.######})",
                    SourceCurrencyCode: l.CurrencyCode,
                    SourceAmount: 0m,
                    SourceCode: "EXCHADJ",
                    SystemCreated: true));
                lineNo += 10;

                lines.Add(new PostingLineInput(
                    LineNo: lineNo,
                    AccountId: l.OffsetAccountId,
                    PostingDate: postDate,
                    DocumentDate: req.AsOfDate,
                    DocumentNo: docNo,
                    Amount: -l.AdjustmentLcy,
                    Description: $"{req.Description} — {l.AccountCode} ({l.CurrencyCode})",
                    SourceCode: "EXCHADJ",
                    SystemCreated: true));
                lineNo += 10;
            }

            var batch = await GlPostingEngine.PostEntriesAsync(db, caller, lines, ct);
            int? revTxNo = null;

            if (req.AutoReverseOnDate.HasValue)
            {
                var revDate = req.AutoReverseOnDate.Value;
                if (revDate <= postDate)
                    throw new ValidationDomainException("AutoReverseOnDate must be after PostingDate.");

                var revDocNo = await FoundationService.AllocateNextNoAsync(db, "JV", revDate, ct);
                var revLines = new List<PostingLineInput>(lines.Count);
                var rLineNo = 10;
                foreach (var orig in lines)
                {
                    revLines.Add(orig with
                    {
                        LineNo = rLineNo,
                        PostingDate = revDate,
                        DocumentDate = revDate,
                        DocumentNo = revDocNo,
                        Amount = -orig.Amount,
                        Description = $"Auto-Reverse: {orig.Description}"
                    });
                    rLineNo += 10;
                }
                var revBatch = await GlPostingEngine.PostEntriesAsync(db, caller, revLines, ct);
                revTxNo = revBatch.TransactionNo;
            }

            FoundationService.RecordChange(db, "gl_fx_revaluation", docNo, "Post", "tx_no", "", batch.TransactionNo.ToString(), caller.Email);
            return preview with
            {
                PostingDate = postDate,
                PostedTransactionNo = batch.TransactionNo,
                AutoReversalTransactionNo = revTxNo
            };
        }, ct);
    }

    private static async Task<FxRevaluationResult> ComputeFxRevaluationAsync(
        BookDbContext db,
        FxRevaluationRequest req,
        CancellationToken ct)
    {
        var setup = await db.GlSetups.AsNoTracking().FirstAsync(x => x.Id == 1, ct);
        var filterCcy = string.IsNullOrWhiteSpace(req.CurrencyCode)
            ? null
            : CodeNormalizer.NormalizeCurrency(req.CurrencyCode, "currency_code");

        var bsAccounts = await db.GlAccounts.AsNoTracking()
            .Where(a => a.AccountType == AccountType.Posting && a.IncomeBalance == IncomeBalance.BalanceSheet)
            .ToDictionaryAsync(a => a.Id, ct);

        var q = db.GlEntries.AsNoTracking()
            .Where(e => e.PostingDate <= req.AsOfDate
                        && e.SourceCurrencyCode != null
                        && e.SourceCurrencyCode != setup.LcyCode);
        if (filterCcy != null)
            q = q.Where(e => e.SourceCurrencyCode == filterCcy);

        var grouped = await q
            .GroupBy(e => new { e.AccountId, e.SourceCurrencyCode })
            .Select(g => new
            {
                g.Key.AccountId,
                CurrencyCode = g.Key.SourceCurrencyCode!,
                SourceBal = g.Sum(x => x.SourceAmount ?? 0m),
                LcyBal = g.Sum(x => x.Amount)
            })
            .ToListAsync(ct);

        var currencies = await db.Currencies.AsNoTracking().ToDictionaryAsync(c => c.Code, ct);
        var rateCache = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);

        var results = new List<FxRevaluationLinePreview>();
        foreach (var g in grouped.OrderBy(x => x.CurrencyCode).ThenBy(x => x.AccountId))
        {
            if (!bsAccounts.TryGetValue(g.AccountId, out var acct))
                continue;
            if (g.SourceBal == 0m && g.LcyBal == 0m)
                continue;

            if (!currencies.TryGetValue(g.CurrencyCode, out var ccy))
                throw new ValidationDomainException($"Currency '{g.CurrencyCode}' is not configured.");

            if (!rateCache.TryGetValue(g.CurrencyCode, out var spotRate))
            {
                var rate = await db.ExchangeRates.AsNoTracking()
                    .Where(r => r.CurrencyCode == g.CurrencyCode && r.StartingDate <= req.AsOfDate)
                    .OrderByDescending(r => r.StartingDate)
                    .FirstOrDefaultAsync(ct)
                    ?? throw new ValidationDomainException($"No exchange rate found for '{g.CurrencyCode}' on or before {req.AsOfDate:yyyy-MM-dd}.");
                if (rate.CurrencyAmount <= 0m)
                    throw new ValidationDomainException($"Invalid exchange rate CurrencyAmount for '{g.CurrencyCode}'.");
                // Keep full 28-digit decimal precision for intermediate rate
                spotRate = rate.RelationalAmount / rate.CurrencyAmount;
                rateCache[g.CurrencyCode] = spotRate;
            }

            // Round only at final output using Banker's Rounding
            var revaluedLcy = Math.Round(g.SourceBal * spotRate, 2, MidpointRounding.ToEven);
            var delta = revaluedLcy - g.LcyBal;
            if (delta == 0m)
                continue;

            var offsetAcctId = delta > 0m
                ? ccy.UnrealizedGainsAccountId
                : ccy.UnrealizedLossesAccountId;
            if (!offsetAcctId.HasValue)
                throw new ValidationDomainException(
                    $"Currency '{g.CurrencyCode}' is missing {(delta > 0m ? "UnrealizedGainsAccountId" : "UnrealizedLossesAccountId")}.");

            results.Add(new FxRevaluationLinePreview(
                acct.Id,
                acct.Code,
                acct.Name,
                g.CurrencyCode,
                g.SourceBal,
                g.LcyBal,
                Math.Round(spotRate, 6, MidpointRounding.ToEven),
                revaluedLcy,
                delta,
                offsetAcctId.Value));
        }

        return new FxRevaluationResult(
            req.AsOfDate,
            req.PostingDate ?? req.AsOfDate,
            setup.LcyCode,
            results,
            results.Sum(r => r.AdjustmentLcy));
    }

    // ── Recurring Journal Templates ──────────────────────────────────────

    public Task<List<RecurringTemplate>> ListRecurringTemplatesAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
            db.RecurringTemplates.Include(t => t.Lines.OrderBy(l => l.LineNo)).OrderBy(t => t.Code).ToListAsync(ct), ct);

    public Task<RecurringTemplate> UpsertRecurringTemplateAsync(
        CallerContext caller,
        SaveRecurringTemplateRequest req,
        CancellationToken ct = default)
    {
        var code = CodeNormalizer.NormalizeCode(req.Code, "template_code");
        if (string.IsNullOrWhiteSpace(req.Name))
            throw new ValidationDomainException("Template name is required.");
        if (req.Lines == null || req.Lines.Count < 2)
            throw new ValidationDomainException("Recurring template requires at least 2 lines.");
        if (req.Method != RecurringMethod.Variable && req.Lines.Sum(l => l.Amount) != 0m)
            throw new ValidationDomainException("Fixed/Reversing recurring template lines must balance to 0.");

        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var existing = await db.RecurringTemplates.Include(t => t.Lines)
                .FirstOrDefaultAsync(t => t.Code == code, ct);
            if (existing == null)
            {
                existing = new RecurringTemplate { Code = code };
                db.RecurringTemplates.Add(existing);
            }
            else
            {
                db.RecurringTemplateLines.RemoveRange(existing.Lines);
                existing.Lines.Clear();
                existing.Version += 1;
            }

            existing.Name = req.Name.Trim();
            existing.Method = req.Method;
            existing.Frequency = req.Frequency;
            existing.NextPostingDate = req.NextPostingDate;
            existing.ExpirationDate = req.ExpirationDate;
            existing.SourceCode = string.IsNullOrWhiteSpace(req.SourceCode) ? "RECURRING" : CodeNormalizer.NormalizeCode(req.SourceCode, "source_code");
            existing.Active = req.Active;

            var lineNo = 10;
            foreach (var l in req.Lines)
            {
                existing.Lines.Add(new RecurringTemplateLine
                {
                    LineNo = lineNo,
                    AccountId = l.AccountId,
                    Description = l.Description.Trim(),
                    Amount = Math.Round(l.Amount, 2, MidpointRounding.ToEven),
                    DimensionSetId = l.DimensionSetId
                });
                lineNo += 10;
            }

            FoundationService.RecordChange(db, "recurring_template", code, "Upsert", "name", "", existing.Name, caller.Email);
            return existing;
        }, ct);
    }

    public Task<RecurringExecutionResult> ExecuteRecurringTemplateAsync(
        CallerContext caller,
        int templateId,
        ExecuteRecurringRequest req,
        CancellationToken ct = default)
    {
        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var tpl = await db.RecurringTemplates.Include(t => t.Lines.OrderBy(l => l.LineNo))
                .FirstOrDefaultAsync(t => t.Id == templateId, ct)
                ?? throw new NotFoundDomainException($"Recurring template #{templateId} not found.");
            if (!tpl.Active)
                throw new ValidationDomainException($"Recurring template '{tpl.Code}' is inactive.");

            var postDate = req.PostingDate ?? tpl.NextPostingDate;
            if (tpl.ExpirationDate.HasValue && postDate > tpl.ExpirationDate.Value)
                throw new ValidationDomainException($"Recurring template '{tpl.Code}' expired on {tpl.ExpirationDate.Value:yyyy-MM-dd}.");
            if (tpl.Lines.Sum(l => l.Amount) != 0m)
                throw new ValidationDomainException($"Recurring template '{tpl.Code}' lines do not balance to 0.");

            var docNo = string.IsNullOrWhiteSpace(req.DocumentNo)
                ? await FoundationService.AllocateNextNoAsync(db, "JV", postDate, ct)
                : req.DocumentNo.Trim();

            var lines = tpl.Lines.Select(l => new PostingLineInput(
                LineNo: l.LineNo,
                AccountId: l.AccountId,
                PostingDate: postDate,
                DocumentDate: postDate,
                DocumentNo: docNo,
                Amount: l.Amount,
                Description: string.IsNullOrWhiteSpace(l.Description) ? tpl.Name : l.Description,
                DimensionSetId: l.DimensionSetId,
                SourceCode: tpl.SourceCode)).ToList();

            var batch = await GlPostingEngine.PostEntriesAsync(db, caller, lines, ct);
            int? revTxNo = null;

            if (tpl.Method == RecurringMethod.Reversing)
            {
                var revDate = req.ReversalDate ?? postDate.AddDays(1);
                var revDocNo = await FoundationService.AllocateNextNoAsync(db, "JV", revDate, ct);
                var revLines = lines.Select(l => l with
                {
                    PostingDate = revDate,
                    DocumentDate = revDate,
                    DocumentNo = revDocNo,
                    Amount = -l.Amount,
                    Description = $"Auto-Reverse: {l.Description}"
                }).ToList();
                var revBatch = await GlPostingEngine.PostEntriesAsync(db, caller, revLines, ct);
                revTxNo = revBatch.TransactionNo;
            }

            tpl.NextPostingDate = tpl.Frequency switch
            {
                RecurringFrequency.Monthly => postDate.AddMonths(1),
                RecurringFrequency.Quarterly => postDate.AddMonths(3),
                RecurringFrequency.Annual => postDate.AddYears(1),
                _ => postDate.AddMonths(1)
            };
            tpl.Version += 1;

            return new RecurringExecutionResult(tpl.Id, tpl.Code, postDate, tpl.NextPostingDate, batch.TransactionNo, revTxNo);
        }, ct);
    }

    // ── GL Budgets & Budget vs. Actual (Pure SQL + Dapper) ───────────────

    public Task<List<GlBudget>> ListBudgetsAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
            db.GlBudgets.OrderBy(b => b.Code).ToListAsync(ct), ct);

    public Task<GlBudget> UpsertBudgetAsync(CallerContext caller, SaveGlBudgetRequest req, CancellationToken ct = default)
    {
        var code = CodeNormalizer.NormalizeCode(req.Code, "budget_code");
        if (string.IsNullOrWhiteSpace(req.Name))
            throw new ValidationDomainException("Budget name is required.");

        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var existing = await db.GlBudgets.FirstOrDefaultAsync(b => b.Code == code, ct);
            if (existing == null)
            {
                existing = new GlBudget
                {
                    Code = code,
                    Name = req.Name.Trim(),
                    Description = req.Description.Trim(),
                    Blocked = req.Blocked
                };
                db.GlBudgets.Add(existing);
            }
            else
            {
                existing.Name = req.Name.Trim();
                existing.Description = req.Description.Trim();
                existing.Blocked = req.Blocked;
                existing.Version += 1;
            }
            return existing;
        }, ct);
    }

    public Task<List<GlBudgetEntry>> ListBudgetEntriesAsync(CallerContext caller, string budgetCode, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, async db =>
        {
            var code = CodeNormalizer.NormalizeCode(budgetCode, "budget_code");
            var budget = await db.GlBudgets.AsNoTracking().FirstOrDefaultAsync(b => b.Code == code, ct)
                ?? throw new NotFoundDomainException($"Budget '{code}' not found.");
            return await db.GlBudgetEntries.AsNoTracking()
                .Where(e => e.BudgetId == budget.Id)
                .OrderBy(e => e.Date).ThenBy(e => e.AccountId)
                .ToListAsync(ct);
        }, ct);

    public Task<int> UpsertBudgetEntriesAsync(
        CallerContext caller,
        string budgetCodeRaw,
        List<SaveGlBudgetEntryInput> entries,
        CancellationToken ct = default)
    {
        var code = CodeNormalizer.NormalizeCode(budgetCodeRaw, "budget_code");
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var budget = await db.GlBudgets.FirstOrDefaultAsync(b => b.Code == code, ct)
                ?? throw new NotFoundDomainException($"G/L Budget '{code}' not found.");
            if (budget.Blocked)
                throw new ValidationDomainException($"G/L Budget '{code}' is blocked.");

            var count = 0;
            foreach (var e in entries)
            {
                var existing = await db.GlBudgetEntries.FirstOrDefaultAsync(
                    x => x.BudgetId == budget.Id && x.AccountId == e.AccountId && x.Date == e.Date && x.DimensionSetId == e.DimensionSetId, ct);
                if (existing == null)
                {
                    db.GlBudgetEntries.Add(new GlBudgetEntry
                    {
                        BudgetId = budget.Id,
                        AccountId = e.AccountId,
                        Date = e.Date,
                        Amount = Math.Round(e.Amount, 2, MidpointRounding.ToEven),
                        DimensionSetId = e.DimensionSetId,
                        Description = e.Description.Trim()
                    });
                }
                else
                {
                    existing.Amount = Math.Round(e.Amount, 2, MidpointRounding.ToEven);
                    existing.Description = e.Description.Trim();
                }
                count++;
            }
            return count;
        }, ct);
    }

    public Task<BudgetVsActualReport> GetBudgetVsActualAsync(
        CallerContext caller,
        string budgetCodeRaw,
        DateOnly fromDate,
        DateOnly toDate,
        CancellationToken ct = default)
    {
        var code = CodeNormalizer.NormalizeCode(budgetCodeRaw, "budget_code");
        return factory.ReadSqlAsync(caller.BookSchema, async (conn, _) =>
        {
            var budget = await conn.QueryFirstOrDefaultAsync<(int Id, string Code, string Name)>(
                @"SELECT ""Id"", ""Code"", ""Name"" FROM gl_budget WHERE ""Code"" = @code", new { code });
            if (budget.Id == 0)
                throw new NotFoundDomainException($"G/L Budget '{code}' not found.");

            var lcy = await conn.ExecuteScalarAsync<string>(@"SELECT ""LcyCode"" FROM gl_setup WHERE ""Id"" = 1") ?? "USD";

            var sql = @"
                WITH b_agg AS (
                    SELECT ""AccountId"", SUM(""Amount"") AS budget_amt
                    FROM gl_budget_entry
                    WHERE ""BudgetId"" = @budgetId AND ""Date"" >= @fromDate AND ""Date"" <= @toDate
                    GROUP BY ""AccountId""
                ),
                a_agg AS (
                    SELECT ""AccountId"", SUM(""Amount"") AS actual_amt
                    FROM gl_entry
                    WHERE ""PostingDate"" >= @fromDate AND ""PostingDate"" <= @toDate AND ""IsClosingEntry"" = FALSE
                    GROUP BY ""AccountId""
                )
                SELECT a.""Id"" AS AccountId, a.""Code"" AS AccountCode, a.""Name"" AS AccountName,
                       a.""Category"" AS CategoryStr,
                       COALESCE(b.budget_amt, 0) AS BudgetAmount,
                       COALESCE(act.actual_amt, 0) AS ActualAmount
                FROM gl_account a
                LEFT JOIN b_agg b ON b.""AccountId"" = a.""Id""
                LEFT JOIN a_agg act ON act.""AccountId"" = a.""Id""
                WHERE a.""AccountType"" = 'Posting'
                  AND (COALESCE(b.budget_amt, 0) <> 0 OR COALESCE(act.actual_amt, 0) <> 0)
                ORDER BY a.""Code""";

            var rawRows = (await conn.QueryAsync<(int AccountId, string AccountCode, string AccountName, string CategoryStr, decimal BudgetAmount, decimal ActualAmount)>(
                sql, new { budgetId = budget.Id, fromDate = fromDate.ToDateTime(TimeOnly.MinValue), toDate = toDate.ToDateTime(TimeOnly.MinValue) })).ToList();

            var rows = new List<BudgetVsActualRow>(rawRows.Count);
            foreach (var r in rawRows)
            {
                Enum.TryParse<AccountCategory>(r.CategoryStr, out var cat);
                var variance = r.ActualAmount - r.BudgetAmount;
                decimal? pct = r.BudgetAmount != 0m
                    ? Math.Round((variance / Math.Abs(r.BudgetAmount)) * 100m, 2, MidpointRounding.ToEven)
                    : null;
                rows.Add(new BudgetVsActualRow(r.AccountId, r.AccountCode, r.AccountName, cat, r.BudgetAmount, r.ActualAmount, variance, pct));
            }

            var totBudget = rows.Sum(x => x.BudgetAmount);
            var totActual = rows.Sum(x => x.ActualAmount);
            return new BudgetVsActualReport(budget.Code, budget.Name, fromDate, toDate, lcy, rows, totBudget, totActual, totActual - totBudget);
        }, ct);
    }
}
