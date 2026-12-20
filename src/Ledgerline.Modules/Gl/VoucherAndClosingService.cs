using Ledgerline.Modules.Foundation;
using Ledgerline.Core.Primitives;
using Ledgerline.Modules.Gl;
using Ledgerline.Core.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Ledgerline.Modules.Gl;

public sealed record VoucherLineInput(
    int AccountId,
    string Description,
    decimal Amount,
    bool Correction = false,
    string? SourceCurrencyCode = null,
    decimal? SourceAmount = null,
    Dictionary<string, string>? Dimensions = null);

public sealed record SaveVoucherRequest(
    string? VoucherNo,
    DateOnly PostingDate,
    DateOnly DocumentDate,
    string Description,
    string? ExternalDocumentNo,
    string? SourceCode,
    string? ReasonCode,
    List<VoucherLineInput> Lines,
    int? ExpectedVersion = null);

public sealed record VoucherLineView(
    int Id,
    int LineNo,
    int AccountId,
    string AccountCode,
    string AccountName,
    string Description,
    decimal Amount,
    decimal Debit,
    decimal Credit,
    bool Correction,
    string? SourceCurrencyCode,
    decimal? SourceAmount,
    Dictionary<string, string> Dimensions);

public sealed record VoucherDetailView(
    int Id,
    string VoucherNo,
    DateOnly PostingDate,
    DateOnly DocumentDate,
    string Description,
    string? ExternalDocumentNo,
    string SourceCode,
    string? ReasonCode,
    DocumentStatus Status,
    int? PostedTransactionNo,
    int? ReversalTransactionNo,
    string CreatedBy,
    string? PostedBy,
    DateTime CreatedAt,
    DateTime? PostedAt,
    int Version,
    decimal TotalDebit,
    decimal TotalCredit,
    List<VoucherLineView> Lines);

public sealed record CloseIncomeStatementRequest(
    DateOnly FiscalYearEnd,
    DateOnly PostingDate,
    string DocumentNo,
    int RetainedEarningsAccountId,
    string Description = "Close Income Statement");

public sealed class VoucherService(IBookContextFactory factory)
{
    public Task<List<JournalVoucher>> ListVouchersAsync(CallerContext caller, DocumentStatus? status = null, string? search = null, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
        {
            var q = db.JournalVouchers.Include(v => v.Lines).AsQueryable();
            if (status.HasValue) q = q.Where(v => v.Status == status.Value);
            if (!string.IsNullOrWhiteSpace(search))
            {
                var term = search.Trim().ToLowerInvariant();
                q = q.Where(v => v.VoucherNo.ToLower().Contains(term) || v.Description.ToLower().Contains(term));
            }
            return q.OrderByDescending(v => v.Id).Take(300).ToListAsync(ct);
        }, ct);

    public Task<VoucherDetailView> GetVoucherAsync(CallerContext caller, int id, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db => LoadVoucherDetailAsync(db, id, ct), ct);

    public Task<VoucherDetailView> CreateDraftAsync(CallerContext caller, SaveVoucherRequest req, CancellationToken ct = default)
    {
        FoundationService.EnsureWritable(caller);
        return factory.WriteBookAsync(caller.BookSchema, lockBook: false, async db =>
        {
            var setup = await db.GlSetups.AsNoTracking().FirstAsync(x => x.Id == 1, ct);
            var voucherNo = string.IsNullOrWhiteSpace(req.VoucherNo)
                ? await FoundationService.AllocateNextNoAsync(db, setup.DefaultVoucherNoSeries ?? "JV", req.PostingDate, ct)
                : CodeNormalizer.NormalizeCode(req.VoucherNo, "voucher_no");

            if (await db.JournalVouchers.AnyAsync(v => v.VoucherNo == voucherNo, ct))
                throw new ConflictDomainException($"Voucher number '{voucherNo}' already exists.");

            var sourceCode = string.IsNullOrWhiteSpace(req.SourceCode)
                ? "GENJNL"
                : CodeNormalizer.NormalizeCode(req.SourceCode, "source_code");
            string? reasonCode = string.IsNullOrWhiteSpace(req.ReasonCode)
                ? null
                : CodeNormalizer.NormalizeCode(req.ReasonCode, "reason_code");

            var voucher = new JournalVoucher
            {
                VoucherNo = voucherNo,
                PostingDate = req.PostingDate,
                DocumentDate = req.DocumentDate,
                Description = req.Description.Trim(),
                ExternalDocumentNo = string.IsNullOrWhiteSpace(req.ExternalDocumentNo) ? null : req.ExternalDocumentNo.Trim(),
                SourceCode = sourceCode,
                ReasonCode = reasonCode,
                Status = DocumentStatus.Draft,
                CreatedBy = caller.Email
            };

            var lcyPrecision = new RoundingPrecision(setup.AmountRoundingPrecision);
            var lineNo = 1;
            foreach (var line in req.Lines)
            {
                var (lcyAmount, srcCcy, srcAmt) = await ResolveLineAmountAsync(db, setup, line, req.PostingDate, lcyPrecision, ct);
                var dimSetId = await DimensionService.ResolveOrCreateDimensionSetAsync(db, line.Dimensions, ct);
                voucher.Lines.Add(new JournalVoucherLine
                {
                    LineNo = lineNo++,
                    AccountId = line.AccountId,
                    Description = line.Description.Trim(),
                    Amount = lcyAmount,
                    Correction = line.Correction,
                    SourceCurrencyCode = srcCcy,
                    SourceAmount = srcAmt,
                    DimensionSetId = dimSetId
                });
            }

            db.JournalVouchers.Add(voucher);
            await db.SaveChangesAsync(ct);
            FoundationService.RecordChange(db, "journal_voucher", voucher.VoucherNo, "Insert", "status", "", "Draft", caller.Email);
            return await LoadVoucherDetailAsync(db, voucher.Id, ct);
        }, ct);
    }

    public Task<VoucherDetailView> UpdateDraftAsync(CallerContext caller, int id, SaveVoucherRequest req, CancellationToken ct = default)
    {
        FoundationService.EnsureWritable(caller);
        return factory.WriteBookAsync(caller.BookSchema, lockBook: false, async db =>
        {
            var voucher = await db.JournalVouchers.Include(v => v.Lines).FirstOrDefaultAsync(v => v.Id == id, ct)
                ?? throw new NotFoundDomainException($"Journal voucher #{id} was not found.");
            if (voucher.Status != DocumentStatus.Draft)
                throw new ConflictDomainException($"Voucher '{voucher.VoucherNo}' is {voucher.Status} and cannot be edited.");
            if (req.ExpectedVersion.HasValue && voucher.Version != req.ExpectedVersion.Value)
                throw new ConflictDomainException($"Voucher '{voucher.VoucherNo}' was modified by another user. Refresh and retry.");

            var setup = await db.GlSetups.AsNoTracking().FirstAsync(x => x.Id == 1, ct);
            var lcyPrecision = new RoundingPrecision(setup.AmountRoundingPrecision);

            if (!string.IsNullOrWhiteSpace(req.VoucherNo))
            {
                var newNo = CodeNormalizer.NormalizeCode(req.VoucherNo, "voucher_no");
                if (newNo != voucher.VoucherNo)
                {
                    if (await db.JournalVouchers.AnyAsync(v => v.VoucherNo == newNo && v.Id != id, ct))
                        throw new ConflictDomainException($"Voucher number '{newNo}' already exists.");
                    voucher.VoucherNo = newNo;
                }
            }

            voucher.PostingDate = req.PostingDate;
            voucher.DocumentDate = req.DocumentDate;
            voucher.Description = req.Description.Trim();
            voucher.ExternalDocumentNo = string.IsNullOrWhiteSpace(req.ExternalDocumentNo) ? null : req.ExternalDocumentNo.Trim();
            voucher.SourceCode = string.IsNullOrWhiteSpace(req.SourceCode)
                ? "GENJNL"
                : CodeNormalizer.NormalizeCode(req.SourceCode, "source_code");
            voucher.ReasonCode = string.IsNullOrWhiteSpace(req.ReasonCode)
                ? null
                : CodeNormalizer.NormalizeCode(req.ReasonCode, "reason_code");

            db.JournalVoucherLines.RemoveRange(voucher.Lines);
            await db.SaveChangesAsync(ct);

            var lineNo = 1;
            foreach (var line in req.Lines)
            {
                var (lcyAmount, srcCcy, srcAmt) = await ResolveLineAmountAsync(db, setup, line, req.PostingDate, lcyPrecision, ct);
                var dimSetId = await DimensionService.ResolveOrCreateDimensionSetAsync(db, line.Dimensions, ct);
                voucher.Lines.Add(new JournalVoucherLine
                {
                    LineNo = lineNo++,
                    AccountId = line.AccountId,
                    Description = line.Description.Trim(),
                    Amount = lcyAmount,
                    Correction = line.Correction,
                    SourceCurrencyCode = srcCcy,
                    SourceAmount = srcAmt,
                    DimensionSetId = dimSetId
                });
            }

            voucher.Version += 1;
            await db.SaveChangesAsync(ct);
            return await LoadVoucherDetailAsync(db, voucher.Id, ct);
        }, ct);
    }

    public Task DeleteDraftAsync(CallerContext caller, int id, CancellationToken ct = default)
    {
        FoundationService.EnsureWritable(caller);
        return factory.WriteBookAsync(caller.BookSchema, lockBook: false, async db =>
        {
            var voucher = await db.JournalVouchers.FirstOrDefaultAsync(v => v.Id == id, ct)
                ?? throw new NotFoundDomainException($"Journal voucher #{id} was not found.");
            if (voucher.Status != DocumentStatus.Draft)
                throw new ConflictDomainException($"Voucher '{voucher.VoucherNo}' is {voucher.Status} and cannot be deleted.");
            db.JournalVouchers.Remove(voucher);
            FoundationService.RecordChange(db, "journal_voucher", voucher.VoucherNo, "Delete", "status", "Draft", "", caller.Email);
            return true;
        }, ct);
    }

    public Task<PostedBatchResult> PreviewPostVoucherAsync(CallerContext caller, int id, CancellationToken ct = default)
    {
        FoundationService.EnsureWritable(caller);
        return factory.PreviewBookAsync(caller.BookSchema, db => PostVoucherCoreAsync(db, caller, id, ct), ct);
    }

    public Task<PostedBatchResult> PostVoucherAsync(CallerContext caller, int id, CancellationToken ct = default)
    {
        FoundationService.EnsureWritable(caller);
        return factory.WriteBookAsync(caller.BookSchema, lockBook: true, db => PostVoucherCoreAsync(db, caller, id, ct), ct);
    }

    public Task<PostedBatchResult> PreviewReverseVoucherAsync(CallerContext caller, int id, DateOnly? reversalDate = null, string? reasonCode = null, CancellationToken ct = default)
    {
        FoundationService.EnsureWritable(caller);
        return factory.PreviewBookAsync(caller.BookSchema, async db =>
        {
            var v = await db.JournalVouchers.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct)
                ?? throw new NotFoundDomainException($"Journal voucher #{id} was not found.");
            if (v.Status != DocumentStatus.Posted || !v.PostedTransactionNo.HasValue)
                throw new ConflictDomainException($"Voucher '{v.VoucherNo}' is {v.Status}; only Posted vouchers can be reversed.");
            return await GlReversalService.ReverseCoreAsync(db, caller, v.PostedTransactionNo.Value, reversalDate, reasonCode, ct);
        }, ct);
    }

    public Task<PostedBatchResult> ReverseVoucherAsync(CallerContext caller, int id, DateOnly? reversalDate = null, string? reasonCode = null, CancellationToken ct = default)
    {
        FoundationService.EnsureWritable(caller);
        return factory.WriteBookAsync(caller.BookSchema, lockBook: true, async db =>
        {
            var v = await db.JournalVouchers.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct)
                ?? throw new NotFoundDomainException($"Journal voucher #{id} was not found.");
            if (v.Status != DocumentStatus.Posted || !v.PostedTransactionNo.HasValue)
                throw new ConflictDomainException($"Voucher '{v.VoucherNo}' is {v.Status}; only Posted vouchers can be reversed.");
            return await GlReversalService.ReverseCoreAsync(db, caller, v.PostedTransactionNo.Value, reversalDate, reasonCode, ct);
        }, ct);
    }

    private static async Task<PostedBatchResult> PostVoucherCoreAsync(BookDbContext db, CallerContext caller, int id, CancellationToken ct)
    {
        var voucher = await db.JournalVouchers.Include(v => v.Lines.OrderBy(l => l.LineNo)).FirstOrDefaultAsync(v => v.Id == id, ct)
            ?? throw new NotFoundDomainException($"Journal voucher #{id} was not found.");
        if (voucher.Status != DocumentStatus.Draft)
            throw new ConflictDomainException($"Voucher '{voucher.VoucherNo}' is {voucher.Status}; only Draft vouchers can be posted.");
        if (voucher.Lines.Count < 2)
            throw new ValidationDomainException($"Voucher '{voucher.VoucherNo}' must have at least 2 lines.");

        var inputs = voucher.Lines.Select(l => new PostingLineInput(
            l.LineNo,
            l.AccountId,
            voucher.PostingDate,
            voucher.DocumentDate,
            voucher.VoucherNo,
            l.Amount,
            string.IsNullOrWhiteSpace(l.Description) ? voucher.Description : l.Description,
            l.Correction,
            "general_journal",
            voucher.ExternalDocumentNo,
            l.SourceCurrencyCode,
            l.SourceAmount,
            l.AcyAmount,
            l.DimensionSetId,
            voucher.SourceCode,
            voucher.ReasonCode,
            SystemCreated: false,
            IsClosingEntry: false)).ToList();

        var result = await GlPostingEngine.PostEntriesAsync(db, caller, inputs, ct);

        voucher.Status = DocumentStatus.Posted;
        voucher.PostedTransactionNo = result.TransactionNo;
        voucher.PostedBy = caller.Email;
        voucher.PostedAt = DateTime.UtcNow;
        voucher.Version += 1;
        FoundationService.RecordChange(db, "journal_voucher", voucher.VoucherNo, "Post", "tx_no", "", result.TransactionNo.ToString(), caller.Email);
        await db.SaveChangesAsync(ct);
        return result;
    }

    private static async Task<(decimal LcyAmount, string? SrcCcy, decimal? SrcAmt)> ResolveLineAmountAsync(
        BookDbContext db,
        GlSetup setup,
        VoucherLineInput line,
        DateOnly postingDate,
        RoundingPrecision lcyPrecision,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(line.SourceCurrencyCode) ||
            string.Equals(line.SourceCurrencyCode.Trim(), setup.LcyCode, StringComparison.OrdinalIgnoreCase))
        {
            return (lcyPrecision.Round(line.Amount), null, null);
        }

        var ccy = CodeNormalizer.NormalizeCurrency(line.SourceCurrencyCode);
        if (line.SourceAmount.HasValue && line.Amount == 0m)
        {
            var converted = await CurrencyService.ConvertToLcyAsync(db, ccy, line.SourceAmount.Value, postingDate, lcyPrecision, ct);
            return (converted, ccy, line.SourceAmount.Value);
        }
        return (lcyPrecision.Round(line.Amount), ccy, line.SourceAmount);
    }

    private static async Task<VoucherDetailView> LoadVoucherDetailAsync(BookDbContext db, int id, CancellationToken ct)
    {
        var v = await db.JournalVouchers.AsNoTracking()
            .Include(x => x.Lines.OrderBy(l => l.LineNo))
            .FirstOrDefaultAsync(x => x.Id == id, ct)
            ?? throw new NotFoundDomainException($"Journal voucher #{id} was not found.");

        var acctIds = v.Lines.Select(l => l.AccountId).Distinct().ToList();
        var accts = await db.GlAccounts.AsNoTracking()
            .Where(a => acctIds.Contains(a.Id))
            .ToDictionaryAsync(a => a.Id, ct);

        var dimIds = v.Lines.Where(l => l.DimensionSetId.HasValue).Select(l => l.DimensionSetId!.Value).Distinct().ToList();
        var dimMap = dimIds.Count == 0
            ? new Dictionary<int, Dictionary<string, string>>()
            : (await db.DimensionSetEntries.AsNoTracking().Where(e => dimIds.Contains(e.DimensionSetId)).ToListAsync(ct))
                .GroupBy(e => e.DimensionSetId)
                .ToDictionary(g => g.Key, g => g.ToDictionary(x => x.DimensionCode, x => x.DimensionValueCode));

        var lines = v.Lines.Select(l =>
        {
            accts.TryGetValue(l.AccountId, out var a);
            var (d, c) = LedgerMath.SplitDebitCredit(l.Amount, l.Correction);
            var dims = l.DimensionSetId.HasValue && dimMap.TryGetValue(l.DimensionSetId.Value, out var dm)
                ? dm
                : new Dictionary<string, string>();
            return new VoucherLineView(
                l.Id,
                l.LineNo,
                l.AccountId,
                a?.Code ?? $"#{l.AccountId}",
                a?.Name ?? "",
                l.Description,
                l.Amount,
                d,
                c,
                l.Correction,
                l.SourceCurrencyCode,
                l.SourceAmount,
                dims);
        }).ToList();

        return new VoucherDetailView(
            v.Id,
            v.VoucherNo,
            v.PostingDate,
            v.DocumentDate,
            v.Description,
            v.ExternalDocumentNo,
            v.SourceCode,
            v.ReasonCode,
            v.Status,
            v.PostedTransactionNo,
            v.ReversalTransactionNo,
            v.CreatedBy,
            v.PostedBy,
            v.CreatedAt,
            v.PostedAt,
            v.Version,
            lines.Sum(x => x.Debit),
            lines.Sum(x => x.Credit),
            lines);
    }
}

public sealed class GlClosingService(IBookContextFactory factory)
{
    public Task<PostedBatchResult> PreviewCloseIncomeStatementAsync(CallerContext caller, CloseIncomeStatementRequest req, CancellationToken ct = default)
    {
        FoundationService.EnsureWritable(caller);
        return factory.PreviewBookAsync(caller.BookSchema, db => CloseCoreAsync(db, caller, req, ct), ct);
    }

    public Task<PostedBatchResult> CloseIncomeStatementAsync(CallerContext caller, CloseIncomeStatementRequest req, CancellationToken ct = default)
    {
        FoundationService.EnsureWritable(caller);
        return factory.WriteBookAsync(caller.BookSchema, lockBook: true, db => CloseCoreAsync(db, caller, req, ct), ct);
    }

    private static async Task<PostedBatchResult> CloseCoreAsync(BookDbContext db, CallerContext caller, CloseIncomeStatementRequest req, CancellationToken ct)
    {
        var docNo = CodeNormalizer.NormalizeCode(req.DocumentNo, "document_no");
        var reAcct = await db.GlAccounts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == req.RetainedEarningsAccountId, ct)
            ?? throw new NotFoundDomainException($"Retained earnings account #{req.RetainedEarningsAccountId} was not found.");
        if (reAcct.AccountType != AccountType.Posting || reAcct.IncomeBalance != IncomeBalance.BalanceSheet)
            throw new ValidationDomainException("Retained earnings account must be a Balance Sheet posting account.");

        var isAccountIds = await db.GlAccounts.AsNoTracking()
            .Where(a => a.AccountType == AccountType.Posting && a.IncomeBalance == IncomeBalance.IncomeStatement)
            .Select(a => a.Id)
            .ToListAsync(ct);

        var balances = await db.GlEntries.AsNoTracking()
            .Where(e => isAccountIds.Contains(e.AccountId) && e.PostingDate <= req.FiscalYearEnd)
            .GroupBy(e => e.AccountId)
            .Select(g => new { AccountId = g.Key, Net = g.Sum(x => x.Amount) })
            .Where(x => x.Net != 0m)
            .ToListAsync(ct);

        if (balances.Count == 0)
            throw new ValidationDomainException($"No open Income Statement balances found through {req.FiscalYearEnd:yyyy-MM-dd}.");

        var desc = string.IsNullOrWhiteSpace(req.Description) ? $"Close Income Statement {req.FiscalYearEnd:yyyy-MM-dd}" : req.Description.Trim();
        var lines = new List<PostingLineInput>(balances.Count + 1);
        var lineNo = 1;
        decimal netProfitToRetained = 0m;

        foreach (var b in balances.OrderBy(x => x.AccountId))
        {
            var closeAmt = -b.Net;
            netProfitToRetained += b.Net;
            lines.Add(new PostingLineInput(
                lineNo++,
                b.AccountId,
                req.PostingDate,
                req.FiscalYearEnd,
                docNo,
                closeAmt,
                desc,
                Correction: false,
                DocumentType: "closing",
                SourceCode: "CLSINCOME",
                ReasonCode: "CLOSING",
                SystemCreated: true,
                IsClosingEntry: true));
        }

        lines.Add(new PostingLineInput(
            lineNo,
            reAcct.Id,
            req.PostingDate,
            req.FiscalYearEnd,
            docNo,
            netProfitToRetained,
            desc,
            Correction: false,
            DocumentType: "closing",
            SourceCode: "CLSINCOME",
            ReasonCode: "CLOSING",
            SystemCreated: true,
            IsClosingEntry: true));

        return await GlPostingEngine.PostEntriesAsync(db, caller, lines, ct);
    }
}
