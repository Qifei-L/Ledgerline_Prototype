using Ledgerline.Modules.Foundation;
using Ledgerline.Core.Primitives;
using Ledgerline.Modules.Gl;
using Ledgerline.Core.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Ledgerline.Modules.Gl;

public sealed record UpdateGlSetupRequest(
    string LcyCode,
    decimal AmountRoundingPrecision,
    string? AdditionalReportingCurrency,
    decimal? AcyRoundingPrecision,
    int? AcyRoundingAccountId,
    DateOnly? AllowPostingFrom,
    DateOnly? AllowPostingTo,
    DateOnly? LockDate,
    string? DefaultVoucherNoSeries,
    int? RetainedEarningsAccountId,
    int ExpectedVersion);

public sealed class GlSetupService(IBookContextFactory factory)
{
    public Task<GlSetup> GetSetupAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, async db =>
            await db.GlSetups.FirstOrDefaultAsync(x => x.Id == 1, ct)
            ?? throw new NotFoundDomainException("General Ledger setup is not initialized."), ct);

    public Task<GlSetup> UpdateSetupAsync(CallerContext caller, UpdateGlSetupRequest req, CancellationToken ct = default)
    {
        FoundationService.EnsureWritable(caller);
        var lcy = CodeNormalizer.NormalizeCurrency(req.LcyCode, "lcy_code");
        _ = new RoundingPrecision(req.AmountRoundingPrecision);

        string? acy = null;
        if (!string.IsNullOrWhiteSpace(req.AdditionalReportingCurrency))
        {
            acy = CodeNormalizer.NormalizeCurrency(req.AdditionalReportingCurrency, "additional_reporting_currency");
            if (acy == lcy)
                throw new ValidationDomainException("Additional reporting currency must differ from base currency.");
            if (req.AcyRoundingPrecision.HasValue)
                _ = new RoundingPrecision(req.AcyRoundingPrecision.Value);
        }

        if (req.AllowPostingFrom.HasValue && req.AllowPostingTo.HasValue && req.AllowPostingFrom > req.AllowPostingTo)
            throw new ValidationDomainException("Allow posting from date cannot be after allow posting to date.");

        return factory.WriteBookAsync(caller.BookSchema, lockBook: true, async db =>
        {
            var setup = await db.GlSetups.FirstOrDefaultAsync(x => x.Id == 1, ct)
                ?? throw new NotFoundDomainException("General Ledger setup is not initialized.");
            if (setup.Version != req.ExpectedVersion)
                throw new ConflictDomainException("General Ledger setup was modified by another user. Refresh and retry.");

            if (setup.LcyCode != lcy && await db.GlEntries.AnyAsync(ct))
                throw new ValidationDomainException("Cannot change base currency after G/L entries have been posted.");

            if (acy != null && !await db.Currencies.AnyAsync(c => c.Code == acy, ct))
                throw new ValidationDomainException($"Additional reporting currency '{acy}' must exist in Currencies first.");

            if (req.RetainedEarningsAccountId.HasValue)
            {
                var re = await db.GlAccounts.FirstOrDefaultAsync(a => a.Id == req.RetainedEarningsAccountId.Value, ct)
                    ?? throw new ValidationDomainException("Retained earnings account was not found.");
                if (re.AccountType != AccountType.Posting || re.IncomeBalance != IncomeBalance.BalanceSheet)
                    throw new ValidationDomainException("Retained earnings account must be a Balance Sheet posting account.");
            }

            FoundationService.RecordDiff(db, "gl_setup", "1", "lock_date", setup.LockDate?.ToString("yyyy-MM-dd") ?? "", req.LockDate?.ToString("yyyy-MM-dd") ?? "", caller.Email);
            FoundationService.RecordDiff(db, "gl_setup", "1", "allow_posting_from", setup.AllowPostingFrom?.ToString("yyyy-MM-dd") ?? "", req.AllowPostingFrom?.ToString("yyyy-MM-dd") ?? "", caller.Email);
            FoundationService.RecordDiff(db, "gl_setup", "1", "allow_posting_to", setup.AllowPostingTo?.ToString("yyyy-MM-dd") ?? "", req.AllowPostingTo?.ToString("yyyy-MM-dd") ?? "", caller.Email);

            setup.LcyCode = lcy;
            setup.AmountRoundingPrecision = req.AmountRoundingPrecision;
            setup.AdditionalReportingCurrency = acy;
            setup.AcyRoundingPrecision = acy == null ? null : (req.AcyRoundingPrecision ?? 0.01m);
            setup.AcyRoundingAccountId = acy == null ? null : req.AcyRoundingAccountId;
            setup.AllowPostingFrom = req.AllowPostingFrom;
            setup.AllowPostingTo = req.AllowPostingTo;
            setup.LockDate = req.LockDate;
            setup.DefaultVoucherNoSeries = string.IsNullOrWhiteSpace(req.DefaultVoucherNoSeries)
                ? null
                : CodeNormalizer.NormalizeCode(req.DefaultVoucherNoSeries, "default_voucher_no_series");
            setup.RetainedEarningsAccountId = req.RetainedEarningsAccountId;
            setup.Version += 1;
            setup.UpdatedAt = DateTime.UtcNow;
            return setup;
        }, ct);
    }

    public Task<List<AccountingPeriod>> ListPeriodsAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
            db.AccountingPeriods.OrderBy(x => x.StartingDate).ToListAsync(ct), ct);

    public Task<List<AccountingPeriod>> CreateFiscalYearAsync(CallerContext caller, int year, int startMonth = 1, CancellationToken ct = default)
    {
        FoundationService.EnsureWritable(caller);
        if (year is < 1990 or > 2100)
            throw new ValidationDomainException("Fiscal year must be between 1990 and 2100.");
        if (startMonth is < 1 or > 12)
            throw new ValidationDomainException("Start month must be between 1 and 12.");

        return factory.WriteBookAsync(caller.BookSchema, lockBook: false, async db =>
        {
            var created = new List<AccountingPeriod>();
            var cursor = new DateOnly(year, startMonth, 1);
            for (var i = 0; i < 12; i++)
            {
                var start = cursor.AddMonths(i);
                var end = start.AddMonths(1).AddDays(-1);
                if (await db.AccountingPeriods.AnyAsync(p => p.StartingDate == start, ct))
                    continue;
                var period = new AccountingPeriod
                {
                    Name = $"{start:yyyy-MM}",
                    StartingDate = start,
                    EndDate = end,
                    NewFiscalYear = i == 0,
                    Closed = false
                };
                db.AccountingPeriods.Add(period);
                created.Add(period);
            }
            if (created.Count > 0)
                FoundationService.RecordChange(db, "accounting_period", $"{year}", "Insert", "fiscal_year", "", $"{created.Count} periods", caller.Email);
            return created;
        }, ct);
    }

    public Task<AccountingPeriod> SetPeriodClosedAsync(CallerContext caller, int periodId, bool closed, CancellationToken ct = default)
    {
        FoundationService.EnsureWritable(caller);
        return factory.WriteBookAsync(caller.BookSchema, lockBook: true, async db =>
        {
            var period = await db.AccountingPeriods.FirstOrDefaultAsync(p => p.Id == periodId, ct)
                ?? throw new NotFoundDomainException($"Accounting period #{periodId} was not found.");
            FoundationService.RecordDiff(db, "accounting_period", period.Name, "closed", period.Closed.ToString(), closed.ToString(), caller.Email);
            period.Closed = closed;
            period.Version += 1;
            return period;
        }, ct);
    }
}
