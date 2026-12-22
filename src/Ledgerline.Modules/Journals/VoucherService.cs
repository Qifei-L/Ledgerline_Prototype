using Ledgerline.Core.Persistence;
using Ledgerline.Core.Primitives;
using Ledgerline.Modules.Assets;
using Ledgerline.Modules.Bank;
using Ledgerline.Modules.Foundation;
using Ledgerline.Modules.Gl;
using Ledgerline.Modules.Purchases;
using Ledgerline.Modules.Sales;
using Ledgerline.Modules.Tax;
using Microsoft.EntityFrameworkCore;

namespace Ledgerline.Modules.Journals;

public sealed record VoucherLineInput(
    int AccountId,
    string Description,
    decimal Amount,
    bool Correction = false,
    string? SourceCurrencyCode = null,
    decimal? SourceAmount = null,
    Dictionary<string, string>? Dimensions = null,
    JournalAccountType AccountType = JournalAccountType.GlAccount,
    int? SubledgerAccountId = null,
    string? FaBookCode = null,
    FaPostingType? FaPostingType = null);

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
    Dictionary<string, string> Dimensions,
    JournalAccountType AccountType = JournalAccountType.GlAccount,
    int? SubledgerAccountId = null,
    string? SubledgerCode = null,
    string? SubledgerName = null,
    string? FaBookCode = null,
    FaPostingType? FaPostingType = null);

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
    List<VoucherLineView> Lines,
    Guid SystemId = default);

public sealed record PostVatBankSettlementRequest(
    DateOnly FromDate,
    DateOnly ToDate,
    DateOnly PostingDate,
    int BankAccountId,
    string? DocumentNo = null);

public sealed record PostWhtBankSettlementRequest(
    DateOnly FromDate,
    DateOnly ToDate,
    DateOnly PostingDate,
    TaxEntryType EntryType,
    int BankAccountId,
    string? DocumentNo = null);

public sealed record TaxBankSettlementResult(
    TaxSettlement Settlement,
    BankLedgerEntry? BankEntry);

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
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var setup = await db.Set<GlSetup>().AsNoTracking().FirstAsync(x => x.Id == 1, ct);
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
                var resolved = await ResolveLineAccountAsync(db, line, ct);
                var (lcyAmount, srcCcy, srcAmt) = await ResolveLineAmountAsync(db, setup, line, req.PostingDate, lcyPrecision, ct);
                var dimSetId = await DimensionService.ResolveOrCreateDimensionSetAsync(db, line.Dimensions, ct);
                voucher.Lines.Add(new JournalVoucherLine
                {
                    LineNo = lineNo++,
                    AccountType = line.AccountType,
                    SubledgerAccountId = resolved.SubledgerAccountId,
                    FaBookCode = resolved.FaBookCode,
                    FaPostingType = resolved.FaPostingType,
                    AccountId = resolved.GlAccountId,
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
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var voucher = await db.JournalVouchers.Include(v => v.Lines).FirstOrDefaultAsync(v => v.Id == id, ct)
                ?? throw new NotFoundDomainException($"Journal voucher #{id} was not found.");
            if (voucher.Status != DocumentStatus.Draft)
                throw new ConflictDomainException($"Voucher '{voucher.VoucherNo}' is {voucher.Status} and cannot be edited.");
            if (req.ExpectedVersion.HasValue && voucher.Version != req.ExpectedVersion.Value)
                throw new ConflictDomainException($"Voucher '{voucher.VoucherNo}' was modified by another user. Refresh and retry.");

            var setup = await db.Set<GlSetup>().AsNoTracking().FirstAsync(x => x.Id == 1, ct);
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
                var resolved = await ResolveLineAccountAsync(db, line, ct);
                var (lcyAmount, srcCcy, srcAmt) = await ResolveLineAmountAsync(db, setup, line, req.PostingDate, lcyPrecision, ct);
                var dimSetId = await DimensionService.ResolveOrCreateDimensionSetAsync(db, line.Dimensions, ct);
                voucher.Lines.Add(new JournalVoucherLine
                {
                    LineNo = lineNo++,
                    AccountType = line.AccountType,
                    SubledgerAccountId = resolved.SubledgerAccountId,
                    FaBookCode = resolved.FaBookCode,
                    FaPostingType = resolved.FaPostingType,
                    AccountId = resolved.GlAccountId,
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
        return factory.WriteBookAsync(caller, lockBook: true, async db =>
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
        return factory.WriteBookAsync(caller, lockBook: true, db => PostVoucherCoreAsync(db, caller, id, ct), ct);
    }

    public Task<PostedBatchResult> PreviewReverseVoucherAsync(CallerContext caller, int id, DateOnly? reversalDate = null, string? reasonCode = null, bool negativeReversal = true, CancellationToken ct = default)
    {
        FoundationService.EnsureWritable(caller);
        return factory.PreviewBookAsync(caller.BookSchema, db => ReverseVoucherCoreAsync(db, caller, id, reversalDate, reasonCode, negativeReversal, ct), ct);
    }

    /// <summary>
    /// Reversal (红冲) is always initiated from the originating document module (Journals here):
    /// posts mirror G/L entries via GlReversalService, atomically reverses any subledger entries
    /// (Bank, Customer, Vendor, Fixed Asset) written by this voucher, and updates voucher status.
    /// </summary>
    public Task<PostedBatchResult> ReverseVoucherAsync(CallerContext caller, int id, DateOnly? reversalDate = null, string? reasonCode = null, bool negativeReversal = true, CancellationToken ct = default)
    {
        return factory.WriteBookAsync(caller, lockBook: true, db => ReverseVoucherCoreAsync(db, caller, id, reversalDate, reasonCode, negativeReversal, ct), ct);
    }

    // =========================================================================
    // L5 Tax + Bank Settlement Orchestration (atomic TaxSettlement + BankLedgerEntry + GlEntry)
    // =========================================================================

    public Task<TaxBankSettlementResult> PostVatBankSettlementAsync(CallerContext caller, PostVatBankSettlementRequest req, CancellationToken ct = default)
    {
        if (req.FromDate > req.ToDate)
            throw new ValidationDomainException("FromDate cannot be after ToDate.");

        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var (bank, bankPg) = await LoadActiveBankAsync(db, req.BankAccountId, ct);

            var openEntries = await db.Set<VatEntry>()
                .Where(x => !x.Reversed && x.SettlementId == null && x.Type != TaxEntryType.Settlement
                    && !x.Unrealized
                    && x.VatDate >= req.FromDate && x.VatDate <= req.ToDate)
                .ToListAsync(ct);

            if (openEntries.Count == 0)
                throw new ValidationDomainException("No unsettled VAT entries found in the selected period.");

            var taxCodes = openEntries.Select(x => x.TaxTypeCode).Distinct().ToList();
            var taxTypes = await db.Set<TaxType>().AsNoTracking()
                .Include(x => x.Allocations)
                .Where(x => taxCodes.Contains(x.Code))
                .ToDictionaryAsync(x => x.Code, StringComparer.Ordinal, ct);

            var docNo = string.IsNullOrWhiteSpace(req.DocumentNo)
                ? await FoundationService.AllocateNextNoAsync(db, "VATSTL", req.PostingDate, ct)
                : req.DocumentNo.Trim();

            var clearingByAccount = new Dictionary<int, decimal>();
            var netPayable = 0m;
            void AddClearing(int accountId, decimal delta)
            {
                if (delta == 0m) return;
                clearingByAccount[accountId] = clearingByAccount.GetValueOrDefault(accountId) + delta;
            }

            foreach (var entry in openEntries)
            {
                var tt = taxTypes.GetValueOrDefault(entry.TaxTypeCode)
                    ?? throw new NotFoundDomainException($"Tax type '{entry.TaxTypeCode}' not found.");

                if (entry.Type == TaxEntryType.Sale)
                {
                    var saleAlloc = tt.Allocations
                        .FirstOrDefault(a => a.Direction == TaxDirection.Sales && a.AccountSource == TaxAccountSource.Fixed && a.Pct > 0m && a.AccountId.HasValue)
                        ?? throw new ValidationDomainException($"Tax type '{tt.Code}' has no fixed Sales G/L account configured.");
                    AddClearing(saleAlloc.AccountId!.Value, entry.VatAmount);
                    netPayable += entry.VatAmount;
                }
                else
                {
                    var purchAlloc = tt.Allocations
                        .FirstOrDefault(a => a.Direction == TaxDirection.Purchase && a.AccountSource == TaxAccountSource.Fixed && a.Pct > 0m && a.AccountId.HasValue)
                        ?? throw new ValidationDomainException($"Tax type '{tt.Code}' has no fixed Purchase G/L account configured.");
                    AddClearing(purchAlloc.AccountId!.Value, -entry.VatAmount);
                    netPayable -= entry.VatAmount;

                    if (tt.CalcType == TaxCalcType.ReverseCharge)
                    {
                        var rcOutput = entry.VatAmount + entry.NonDeductibleAmount;
                        var rcAlloc = tt.Allocations
                            .FirstOrDefault(a => a.Direction == TaxDirection.Purchase && a.AccountSource == TaxAccountSource.Fixed && a.Pct < 0m && a.AccountId.HasValue)
                            ?? tt.Allocations.FirstOrDefault(a => a.Direction == TaxDirection.Sales && a.AccountSource == TaxAccountSource.Fixed && a.Pct > 0m && a.AccountId.HasValue)
                            ?? throw new ValidationDomainException($"Reverse-charge tax type '{tt.Code}' has no output liability account configured.");
                        AddClearing(rcAlloc.AccountId!.Value, rcOutput);
                        netPayable += rcOutput;
                    }
                }
            }

            var postingLines = new List<PostingLineInput>();
            var lineNo = 10;
            foreach (var (accountId, amount) in clearingByAccount.OrderBy(kv => kv.Key))
            {
                if (amount == 0m) continue;
                postingLines.Add(new PostingLineInput(
                    lineNo,
                    accountId,
                    req.PostingDate,
                    req.PostingDate,
                    docNo,
                    amount,
                    $"VAT settlement ({req.FromDate:yyyy-MM-dd}..{req.ToDate:yyyy-MM-dd})",
                    SourceCode: "VATSTL",
                    SystemCreated: true));
                lineNo += 10;
            }

            var bankAmount = -netPayable;
            if (bankAmount != 0m)
            {
                postingLines.Add(new PostingLineInput(
                    lineNo,
                    bankPg.GlAccountId,
                    req.PostingDate,
                    req.PostingDate,
                    docNo,
                    bankAmount,
                    $"VAT settlement via {bank.Code} ({req.FromDate:yyyy-MM-dd}..{req.ToDate:yyyy-MM-dd})",
                    SourceCode: "VATSTL",
                    SystemCreated: true));
            }

            var posted = await GlPostingEngine.PostEntriesAsync(db, caller, postingLines, ct);

            var settlement = new TaxSettlement
            {
                Kind = TaxSettlementKind.Vat,
                DocumentNo = docNo,
                FromDate = req.FromDate,
                ToDate = req.ToDate,
                PostingDate = req.PostingDate,
                NetPayable = netPayable,
                TransactionNo = posted.TransactionNo,
                SettlementAccountId = bankPg.GlAccountId,
                CreatedBy = caller.Email
            };
            db.Set<TaxSettlement>().Add(settlement);
            await db.SaveChangesAsync(ct);

            foreach (var e in openEntries)
                e.SettlementId = settlement.Id;

            BankLedgerEntry? bankEntry = null;
            if (bankAmount != 0m)
            {
                var bankEntryNo = await GlPostingEngine.NextSequenceAsync(db, "bank_entry_no", 1, ct);
                bankEntry = new BankLedgerEntry
                {
                    EntryNo = bankEntryNo,
                    TransactionNo = posted.TransactionNo,
                    BankAccountId = bank.Id,
                    PostingDate = req.PostingDate,
                    DocumentDate = req.PostingDate,
                    DocumentType = bankAmount < 0m ? BankDocumentType.Payment : BankDocumentType.Receipt,
                    DocumentNo = docNo,
                    ExternalDocumentNo = "",
                    Description = $"VAT settlement ({req.FromDate:yyyy-MM-dd}..{req.ToDate:yyyy-MM-dd})",
                    CurrencyCode = bank.CurrencyCode,
                    Amount = bankAmount,
                    AmountLcy = bankAmount,
                    RemainingAmount = bankAmount,
                    Open = true,
                    CreatedBy = caller.Email
                };
                db.Set<BankLedgerEntry>().Add(bankEntry);
            }

            await db.SaveChangesAsync(ct);
            return new TaxBankSettlementResult(settlement, bankEntry);
        }, ct);
    }

    /// <summary>
    /// L5 orchestration: settles single-period WHT directly against a Bank Account in one atomic
    /// transaction (TaxSettlement + WhtEntry linkage + BankLedgerEntry + GlEntry).
    /// WHT never carries forward or nets across periods.
    /// </summary>
    public Task<TaxBankSettlementResult> PostWhtBankSettlementAsync(CallerContext caller, PostWhtBankSettlementRequest req, CancellationToken ct = default)
    {
        if (req.FromDate > req.ToDate)
            throw new ValidationDomainException("FromDate cannot be after ToDate.");
        if (req.EntryType == TaxEntryType.Settlement)
            throw new ValidationDomainException("EntryType must be Purchase or Sale.");

        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var (bank, bankPg) = await LoadActiveBankAsync(db, req.BankAccountId, ct);

            var openEntries = await db.Set<WhtEntry>()
                .Where(x => !x.Reversed && x.SettlementId == null && x.Type == req.EntryType
                    && x.PostingDate >= req.FromDate && x.PostingDate <= req.ToDate)
                .ToListAsync(ct);

            if (openEntries.Count == 0)
                throw new ValidationDomainException($"No unsettled {req.EntryType} WHT entries found in the selected period.");

            var taxCodes = openEntries.Select(x => x.TaxTypeCode).Distinct().ToList();
            var taxTypes = await db.Set<TaxType>().AsNoTracking()
                .Include(x => x.Allocations)
                .Where(x => taxCodes.Contains(x.Code))
                .ToDictionaryAsync(x => x.Code, StringComparer.Ordinal, ct);

            var docNo = string.IsNullOrWhiteSpace(req.DocumentNo)
                ? await FoundationService.AllocateNextNoAsync(db, "VATSTL", req.PostingDate, ct)
                : req.DocumentNo.Trim();

            var clearingByAccount = new Dictionary<int, decimal>();
            var netPayable = 0m;
            foreach (var entry in openEntries)
            {
                var tt = taxTypes.GetValueOrDefault(entry.TaxTypeCode)
                    ?? throw new NotFoundDomainException($"Tax type '{entry.TaxTypeCode}' not found.");
                var dir = req.EntryType == TaxEntryType.Purchase ? TaxDirection.Purchase : TaxDirection.Sales;
                var alloc = tt.Allocations
                    .FirstOrDefault(a => a.Direction == dir && a.AccountSource == TaxAccountSource.Fixed && a.AccountId.HasValue)
                    ?? tt.Allocations.FirstOrDefault(a => a.AccountSource == TaxAccountSource.Fixed && a.AccountId.HasValue)
                    ?? throw new ValidationDomainException($"WHT tax type '{tt.Code}' has no fixed G/L account configured.");

                var delta = req.EntryType == TaxEntryType.Purchase ? entry.WhtAmount : -entry.WhtAmount;
                clearingByAccount[alloc.AccountId!.Value] = clearingByAccount.GetValueOrDefault(alloc.AccountId!.Value) + delta;
                netPayable += delta;
            }

            var postingLines = new List<PostingLineInput>();
            var lineNo = 10;
            foreach (var (accountId, amount) in clearingByAccount.OrderBy(kv => kv.Key))
            {
                if (amount == 0m) continue;
                postingLines.Add(new PostingLineInput(
                    lineNo,
                    accountId,
                    req.PostingDate,
                    req.PostingDate,
                    docNo,
                    amount,
                    $"WHT settlement ({req.FromDate:yyyy-MM-dd}..{req.ToDate:yyyy-MM-dd})",
                    SourceCode: "VATSTL",
                    SystemCreated: true));
                lineNo += 10;
            }

            var bankAmount = -netPayable;
            if (bankAmount != 0m)
            {
                postingLines.Add(new PostingLineInput(
                    lineNo,
                    bankPg.GlAccountId,
                    req.PostingDate,
                    req.PostingDate,
                    docNo,
                    bankAmount,
                    $"WHT remittance via {bank.Code} ({req.FromDate:yyyy-MM-dd}..{req.ToDate:yyyy-MM-dd})",
                    SourceCode: "VATSTL",
                    SystemCreated: true));
            }

            var posted = await GlPostingEngine.PostEntriesAsync(db, caller, postingLines, ct);

            var settlement = new TaxSettlement
            {
                Kind = TaxSettlementKind.Wht,
                DocumentNo = docNo,
                FromDate = req.FromDate,
                ToDate = req.ToDate,
                PostingDate = req.PostingDate,
                NetPayable = netPayable,
                TransactionNo = posted.TransactionNo,
                SettlementAccountId = bankPg.GlAccountId,
                CreatedBy = caller.Email
            };
            db.Set<TaxSettlement>().Add(settlement);
            await db.SaveChangesAsync(ct);

            foreach (var e in openEntries)
                e.SettlementId = settlement.Id;

            BankLedgerEntry? bankEntry = null;
            if (bankAmount != 0m)
            {
                var bankEntryNo = await GlPostingEngine.NextSequenceAsync(db, "bank_entry_no", 1, ct);
                bankEntry = new BankLedgerEntry
                {
                    EntryNo = bankEntryNo,
                    TransactionNo = posted.TransactionNo,
                    BankAccountId = bank.Id,
                    PostingDate = req.PostingDate,
                    DocumentDate = req.PostingDate,
                    DocumentType = bankAmount < 0m ? BankDocumentType.Payment : BankDocumentType.Receipt,
                    DocumentNo = docNo,
                    ExternalDocumentNo = "",
                    Description = $"WHT remittance ({req.FromDate:yyyy-MM-dd}..{req.ToDate:yyyy-MM-dd})",
                    CurrencyCode = bank.CurrencyCode,
                    Amount = bankAmount,
                    AmountLcy = bankAmount,
                    RemainingAmount = bankAmount,
                    Open = true,
                    CreatedBy = caller.Email
                };
                db.Set<BankLedgerEntry>().Add(bankEntry);
            }

            await db.SaveChangesAsync(ct);
            return new TaxBankSettlementResult(settlement, bankEntry);
        }, ct);
    }

    public Task<TaxSettlement> ReverseTaxBankSettlementAsync(CallerContext caller, int settlementId, ReverseTaxSettlementRequest req, CancellationToken ct = default)
    {
        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var settlement = await db.Set<TaxSettlement>().FirstOrDefaultAsync(x => x.Id == settlementId, ct)
                ?? throw new NotFoundDomainException($"Tax settlement #{settlementId} not found.");
            if (settlement.Reversed)
                throw new ConflictDomainException($"Tax settlement '{settlement.DocumentNo}' is already reversed.");

            var bankEntries = await db.Set<BankLedgerEntry>()
                .Where(x => x.TransactionNo == settlement.TransactionNo && !x.Reversed)
                .ToListAsync(ct);
            if (bankEntries.Any(x => x.StatementStatus == StatementStatus.Closed || x.ReconciliationId.HasValue))
                throw new ConflictDomainException($"Tax settlement '{settlement.DocumentNo}' has a reconciled bank entry and cannot be reversed.");

            var rev = await GlReversalService.ReverseCoreAsync(db, caller, settlement.TransactionNo, req.ReversalDate, req.ReasonCode, ct);

            settlement.Reversed = true;
            settlement.ReversalTransactionNo = rev.TransactionNo;

            foreach (var be in bankEntries)
            {
                be.Reversed = true;
                be.ReversedByTransactionNo = rev.TransactionNo;
                be.Open = false;
                be.RemainingAmount = 0m;
            }

            if (settlement.Kind == TaxSettlementKind.Vat)
            {
                var linked = await db.Set<VatEntry>().Where(x => x.SettlementId == settlement.Id).ToListAsync(ct);
                foreach (var e in linked) e.SettlementId = null;
            }
            else
            {
                var linked = await db.Set<WhtEntry>().Where(x => x.SettlementId == settlement.Id).ToListAsync(ct);
                foreach (var e in linked) e.SettlementId = null;
            }

            await db.SaveChangesAsync(ct);
            return settlement;
        }, ct);
    }

    // =========================================================================
    // Core Voucher Post & Reverse (Multi-Account-Type Atomic Orchestration)
    // =========================================================================

    private static async Task<PostedBatchResult> ReverseVoucherCoreAsync(
        BookDbContext db,
        CallerContext caller,
        int id,
        DateOnly? reversalDate,
        string? reasonCode,
        bool negativeReversal,
        CancellationToken ct)
    {
        var voucher = await db.JournalVouchers.Include(v => v.Lines).FirstOrDefaultAsync(x => x.Id == id, ct)
            ?? throw new NotFoundDomainException($"Journal voucher #{id} was not found.");
        if (voucher.Status != DocumentStatus.Posted || !voucher.PostedTransactionNo.HasValue)
            throw new ConflictDomainException($"Voucher '{voucher.VoucherNo}' is {voucher.Status}; only Posted vouchers can be reversed.");

        var txNo = voucher.PostedTransactionNo.Value;

        var bankEntries = await db.Set<BankLedgerEntry>().Where(x => x.TransactionNo == txNo && !x.Reversed).ToListAsync(ct);
        if (bankEntries.Any(x => x.StatementStatus == StatementStatus.Closed || x.ReconciliationId.HasValue))
            throw new ConflictDomainException($"Voucher '{voucher.VoucherNo}' has reconciled bank entries and cannot be reversed.");

        var custEntries = await db.Set<CustLedgerEntry>().Where(x => x.TransactionNo == txNo && !x.Reversed).ToListAsync(ct);
        var vendEntries = await db.Set<VendLedgerEntry>().Where(x => x.TransactionNo == txNo && !x.Reversed).ToListAsync(ct);
        var faEntries = await db.Set<FaLedgerEntry>().Where(x => x.TransactionNo == txNo && !x.Reversed).ToListAsync(ct);

        var result = await GlReversalService.ReverseCoreAsync(db, caller, txNo, reversalDate, reasonCode, ct, negativeReversal);

        foreach (var be in bankEntries)
        {
            be.Reversed = true;
            be.ReversedByTransactionNo = result.TransactionNo;
            be.Open = false;
            be.RemainingAmount = 0m;
        }
        foreach (var ce in custEntries)
        {
            ce.Reversed = true;
            ce.ReversedByTransactionNo = result.TransactionNo;
            ce.Open = false;
            ce.RemainingAmount = 0m;
        }
        foreach (var ve in vendEntries)
        {
            ve.Reversed = true;
            ve.ReversedByTransactionNo = result.TransactionNo;
            ve.Open = false;
            ve.RemainingAmount = 0m;
        }
        foreach (var fe in faEntries)
        {
            fe.Reversed = true;
            fe.ReversedByTransactionNo = result.TransactionNo;
        }

        voucher.Status = DocumentStatus.Reversed;
        voucher.ReversalTransactionNo = result.TransactionNo;
        voucher.Version += 1;
        FoundationService.RecordChange(db, "journal_voucher", voucher.VoucherNo, negativeReversal ? "Void" : "Reverse", "reversal_tx", "", result.TransactionNo.ToString(), caller.Email);
        await db.SaveChangesAsync(ct);
        return result;
    }

    private static async Task<PostedBatchResult> PostVoucherCoreAsync(BookDbContext db, CallerContext caller, int id, CancellationToken ct)
    {
        var voucher = await db.JournalVouchers.Include(v => v.Lines.OrderBy(l => l.LineNo)).FirstOrDefaultAsync(v => v.Id == id, ct)
            ?? throw new NotFoundDomainException($"Journal voucher #{id} was not found.");
        if (voucher.Status != DocumentStatus.Draft)
            throw new ConflictDomainException($"Voucher '{voucher.VoucherNo}' is {voucher.Status}; only Draft vouchers can be posted.");
        if (voucher.Lines.Count < 2)
            throw new ValidationDomainException($"Voucher '{voucher.VoucherNo}' must have at least 2 lines.");

        var inputs = new List<PostingLineInput>(voucher.Lines.Count);
        var subledgerTargets = new List<(JournalVoucherLine Line, BankAccount? Bank, Customer? Cust, Vendor? Vend, FixedAsset? Asset, FaDepreciationBookSetup? FaSetup)>();

        foreach (var l in voucher.Lines)
        {
            int glAccountId = l.AccountId;
            BankAccount? bank = null;
            Customer? cust = null;
            Vendor? vend = null;
            FixedAsset? asset = null;
            FaDepreciationBookSetup? faSetup = null;

            switch (l.AccountType)
            {
                case JournalAccountType.GlAccount:
                    break;

                case JournalAccountType.BankAccount:
                    var bankId = l.SubledgerAccountId
                        ?? throw new ValidationDomainException($"Line {l.LineNo}: BankAccount line requires SubledgerAccountId.");
                    var (b, bpg) = await LoadActiveBankAsync(db, bankId, ct);
                    bank = b;
                    glAccountId = bpg.GlAccountId;
                    break;

                case JournalAccountType.Customer:
                    var custId = l.SubledgerAccountId
                        ?? throw new ValidationDomainException($"Line {l.LineNo}: Customer line requires SubledgerAccountId.");
                    cust = await db.Set<Customer>().AsNoTracking().FirstOrDefaultAsync(x => x.Id == custId, ct)
                        ?? throw new NotFoundDomainException($"Customer #{custId} not found.");
                    if (cust.Blocked)
                        throw new ValidationDomainException($"Customer '{cust.CustomerNo}' is blocked.");
                    var cpg = await db.Set<CustomerPostingGroup>().AsNoTracking().FirstOrDefaultAsync(x => x.Code == cust.PostingGroupCode, ct)
                        ?? throw new NotFoundDomainException($"Customer posting group '{cust.PostingGroupCode}' not found.");
                    glAccountId = cpg.ReceivablesAccountId;
                    break;

                case JournalAccountType.Vendor:
                    var vendId = l.SubledgerAccountId
                        ?? throw new ValidationDomainException($"Line {l.LineNo}: Vendor line requires SubledgerAccountId.");
                    vend = await db.Set<Vendor>().AsNoTracking().FirstOrDefaultAsync(x => x.Id == vendId, ct)
                        ?? throw new NotFoundDomainException($"Vendor #{vendId} not found.");
                    if (vend.Blocked)
                        throw new ValidationDomainException($"Vendor '{vend.VendorNo}' is blocked.");
                    var vpg = await db.Set<VendorPostingGroup>().AsNoTracking().FirstOrDefaultAsync(x => x.Code == vend.PostingGroupCode, ct)
                        ?? throw new NotFoundDomainException($"Vendor posting group '{vend.PostingGroupCode}' not found.");
                    glAccountId = vpg.PayablesAccountId;
                    break;

                case JournalAccountType.FixedAsset:
                    var assetId = l.SubledgerAccountId
                        ?? throw new ValidationDomainException($"Line {l.LineNo}: FixedAsset line requires SubledgerAccountId.");
                    asset = await db.Set<FixedAsset>().Include(x => x.Books).FirstOrDefaultAsync(x => x.Id == assetId, ct)
                        ?? throw new NotFoundDomainException($"Fixed asset #{assetId} not found.");
                    if (asset.Blocked)
                        throw new ValidationDomainException($"Fixed asset '{asset.AssetNo}' is blocked.");
                    var bookCode = string.IsNullOrWhiteSpace(l.FaBookCode)
                        ? asset.Books.FirstOrDefault()?.BookCode ?? "COMPANY"
                        : l.FaBookCode.Trim().ToUpperInvariant();
                    faSetup = asset.Books.FirstOrDefault(x => x.BookCode == bookCode)
                        ?? throw new NotFoundDomainException($"Depreciation book '{bookCode}' not configured for asset '{asset.AssetNo}'.");
                    if (faSetup.Disposed)
                        throw new ConflictDomainException($"Fixed asset '{asset.AssetNo}' is already disposed.");
                    var fapg = await db.Set<FaPostingGroup>().AsNoTracking().FirstOrDefaultAsync(x => x.Code == faSetup.PostingGroupCode, ct)
                        ?? throw new NotFoundDomainException($"FA posting group '{faSetup.PostingGroupCode}' not found.");
                    glAccountId = ResolveFaControlAccount(fapg, l.FaPostingType ?? FaPostingType.AcquisitionCost);
                    break;
            }

            l.AccountId = glAccountId;
            subledgerTargets.Add((l, bank, cust, vend, asset, faSetup));

            inputs.Add(new PostingLineInput(
                l.LineNo,
                glAccountId,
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
                // Raw G/L lines are user-initiated (SystemCreated = false) so DirectPosting = false
                // blocks manual penetration of control accounts. Subledger-backed lines post through
                // their own subledger entity and write matching subledger entries atomically below.
                SystemCreated: l.AccountType != JournalAccountType.GlAccount,
                IsClosingEntry: false));
        }

        var result = await GlPostingEngine.PostEntriesAsync(db, caller, inputs, ct);

        foreach (var (l, bank, cust, vend, asset, faSetup) in subledgerTargets)
        {
            var lineDesc = string.IsNullOrWhiteSpace(l.Description) ? voucher.Description : l.Description;
            switch (l.AccountType)
            {
                case JournalAccountType.BankAccount when bank != null:
                {
                    var entryNo = await GlPostingEngine.NextSequenceAsync(db, "bank_entry_no", 1, ct);
                    db.Set<BankLedgerEntry>().Add(new BankLedgerEntry
                    {
                        EntryNo = entryNo,
                        TransactionNo = result.TransactionNo,
                        BankAccountId = bank.Id,
                        PostingDate = voucher.PostingDate,
                        DocumentDate = voucher.DocumentDate,
                        DocumentType = l.Amount >= 0m ? BankDocumentType.Receipt : BankDocumentType.Payment,
                        DocumentNo = voucher.VoucherNo,
                        ExternalDocumentNo = voucher.ExternalDocumentNo ?? "",
                        Description = lineDesc,
                        CurrencyCode = string.IsNullOrWhiteSpace(bank.CurrencyCode) ? caller.BaseCurrency : bank.CurrencyCode,
                        Amount = l.Amount,
                        AmountLcy = l.Amount,
                        RemainingAmount = l.Amount,
                        Open = true,
                        CreatedBy = caller.Email
                    });
                    break;
                }
                case JournalAccountType.Customer when cust != null:
                {
                    var entryNo = await GlPostingEngine.NextSequenceAsync(db, "cust_entry_no", 1, ct);
                    db.Set<CustLedgerEntry>().Add(new CustLedgerEntry
                    {
                        EntryNo = entryNo,
                        TransactionNo = result.TransactionNo,
                        CustomerId = cust.Id,
                        PostingDate = voucher.PostingDate,
                        DocumentDate = voucher.DocumentDate,
                        DueDate = voucher.DocumentDate.AddDays(cust.PaymentTermsDays),
                        DocumentType = l.Amount >= 0m ? CustLedgerDocType.Invoice : CustLedgerDocType.Payment,
                        DocumentNo = voucher.VoucherNo,
                        ExternalDocumentNo = voucher.ExternalDocumentNo ?? "",
                        Description = lineDesc,
                        CurrencyCode = string.IsNullOrWhiteSpace(cust.CurrencyCode) ? caller.BaseCurrency : cust.CurrencyCode,
                        Amount = l.Amount,
                        RemainingAmount = l.Amount,
                        Open = true,
                        CreatedBy = caller.Email
                    });
                    break;
                }
                case JournalAccountType.Vendor when vend != null:
                {
                    var entryNo = await GlPostingEngine.NextSequenceAsync(db, "vend_entry_no", 1, ct);
                    db.Set<VendLedgerEntry>().Add(new VendLedgerEntry
                    {
                        EntryNo = entryNo,
                        TransactionNo = result.TransactionNo,
                        VendorId = vend.Id,
                        PostingDate = voucher.PostingDate,
                        DocumentDate = voucher.DocumentDate,
                        DueDate = voucher.DocumentDate.AddDays(vend.PaymentTermsDays),
                        DocumentType = l.Amount < 0m ? VendLedgerDocType.Invoice : VendLedgerDocType.Payment,
                        DocumentNo = voucher.VoucherNo,
                        VendorInvoiceNo = voucher.ExternalDocumentNo ?? "",
                        Description = lineDesc,
                        CurrencyCode = string.IsNullOrWhiteSpace(vend.CurrencyCode) ? caller.BaseCurrency : vend.CurrencyCode,
                        Amount = l.Amount,
                        RemainingAmount = l.Amount,
                        Open = true,
                        CreatedBy = caller.Email
                    });
                    break;
                }
                case JournalAccountType.FixedAsset when asset != null && faSetup != null:
                {
                    var postingType = l.FaPostingType ?? FaPostingType.AcquisitionCost;
                    var entryNo = await GlPostingEngine.NextSequenceAsync(db, "fa_entry_no", 1, ct);
                    db.Set<FaLedgerEntry>().Add(new FaLedgerEntry
                    {
                        EntryNo = entryNo,
                        TransactionNo = result.TransactionNo,
                        FixedAssetId = asset.Id,
                        BookCode = faSetup.BookCode,
                        PostingDate = voucher.PostingDate,
                        DocumentDate = voucher.DocumentDate,
                        DocumentNo = voucher.VoucherNo,
                        PostingType = postingType,
                        Amount = l.Amount,
                        Description = lineDesc,
                        CreatedBy = caller.Email
                    });
                    if (postingType == FaPostingType.AcquisitionCost)
                    {
                        faSetup.DeprStartingDate ??= voucher.PostingDate;
                        asset.Status = FaStatus.Active;
                        asset.Version++;
                    }
                    break;
                }
            }
        }

        voucher.Status = DocumentStatus.Posted;
        voucher.PostedTransactionNo = result.TransactionNo;
        voucher.PostedBy = caller.Email;
        voucher.PostedAt = DateTime.UtcNow;
        voucher.Version += 1;
        FoundationService.RecordChange(db, "journal_voucher", voucher.VoucherNo, "Post", "tx_no", "", result.TransactionNo.ToString(), caller.Email);
        await db.SaveChangesAsync(ct);
        return result;
    }

    private sealed record ResolvedLineAccount(int GlAccountId, int? SubledgerAccountId, string? FaBookCode, FaPostingType? FaPostingType);

    private static async Task<ResolvedLineAccount> ResolveLineAccountAsync(BookDbContext db, VoucherLineInput line, CancellationToken ct)
    {
        switch (line.AccountType)
        {
            case JournalAccountType.GlAccount:
                if (line.AccountId <= 0)
                    throw new ValidationDomainException("G/L Account line requires a valid AccountId.");
                return new ResolvedLineAccount(line.AccountId, null, null, null);

            case JournalAccountType.BankAccount:
            {
                var bankId = line.SubledgerAccountId ?? line.AccountId;
                var (_, pg) = await LoadActiveBankAsync(db, bankId, ct);
                return new ResolvedLineAccount(pg.GlAccountId, bankId, null, null);
            }
            case JournalAccountType.Customer:
            {
                var custId = line.SubledgerAccountId ?? line.AccountId;
                var cust = await db.Set<Customer>().AsNoTracking().FirstOrDefaultAsync(x => x.Id == custId, ct)
                    ?? throw new NotFoundDomainException($"Customer #{custId} not found.");
                if (cust.Blocked)
                    throw new ValidationDomainException($"Customer '{cust.CustomerNo}' is blocked.");
                var pg = await db.Set<CustomerPostingGroup>().AsNoTracking().FirstOrDefaultAsync(x => x.Code == cust.PostingGroupCode, ct)
                    ?? throw new NotFoundDomainException($"Customer posting group '{cust.PostingGroupCode}' not found.");
                return new ResolvedLineAccount(pg.ReceivablesAccountId, custId, null, null);
            }
            case JournalAccountType.Vendor:
            {
                var vendId = line.SubledgerAccountId ?? line.AccountId;
                var vend = await db.Set<Vendor>().AsNoTracking().FirstOrDefaultAsync(x => x.Id == vendId, ct)
                    ?? throw new NotFoundDomainException($"Vendor #{vendId} not found.");
                if (vend.Blocked)
                    throw new ValidationDomainException($"Vendor '{vend.VendorNo}' is blocked.");
                var pg = await db.Set<VendorPostingGroup>().AsNoTracking().FirstOrDefaultAsync(x => x.Code == vend.PostingGroupCode, ct)
                    ?? throw new NotFoundDomainException($"Vendor posting group '{vend.PostingGroupCode}' not found.");
                return new ResolvedLineAccount(pg.PayablesAccountId, vendId, null, null);
            }
            case JournalAccountType.FixedAsset:
            {
                var assetId = line.SubledgerAccountId ?? line.AccountId;
                var asset = await db.Set<FixedAsset>().AsNoTracking().Include(x => x.Books).FirstOrDefaultAsync(x => x.Id == assetId, ct)
                    ?? throw new NotFoundDomainException($"Fixed asset #{assetId} not found.");
                if (asset.Blocked)
                    throw new ValidationDomainException($"Fixed asset '{asset.AssetNo}' is blocked.");
                var bookCode = string.IsNullOrWhiteSpace(line.FaBookCode)
                    ? asset.Books.FirstOrDefault()?.BookCode ?? "COMPANY"
                    : line.FaBookCode.Trim().ToUpperInvariant();
                var setup = asset.Books.FirstOrDefault(x => x.BookCode == bookCode)
                    ?? throw new NotFoundDomainException($"Depreciation book '{bookCode}' not configured for asset '{asset.AssetNo}'.");
                if (setup.Disposed)
                    throw new ConflictDomainException($"Fixed asset '{asset.AssetNo}' is already disposed.");
                var pg = await db.Set<FaPostingGroup>().AsNoTracking().FirstOrDefaultAsync(x => x.Code == setup.PostingGroupCode, ct)
                    ?? throw new NotFoundDomainException($"FA posting group '{setup.PostingGroupCode}' not found.");
                var postingType = line.FaPostingType ?? FaPostingType.AcquisitionCost;
                var glAcctId = ResolveFaControlAccount(pg, postingType);
                return new ResolvedLineAccount(glAcctId, assetId, bookCode, postingType);
            }
            default:
                throw new ValidationDomainException($"Unsupported journal account type '{line.AccountType}'.");
        }
    }

    private static int ResolveFaControlAccount(FaPostingGroup pg, FaPostingType postingType) => postingType switch
    {
        FaPostingType.AcquisitionCost => pg.AcquisitionAccountId,
        FaPostingType.Appreciation => pg.AcquisitionAccountId,
        FaPostingType.Depreciation => pg.AccumDeprAccountId,
        FaPostingType.WriteDown => pg.AccumDeprAccountId,
        FaPostingType.Maintenance => pg.MaintenanceExpenseAccountId
            ?? throw new ValidationDomainException($"FA posting group '{pg.Code}' has no maintenance expense account configured."),
        _ => pg.AcquisitionAccountId
    };

    private static async Task<(BankAccount Bank, BankPostingGroup PostingGroup)> LoadActiveBankAsync(BookDbContext db, int bankAccountId, CancellationToken ct)
    {
        var bank = await db.Set<BankAccount>().AsNoTracking().FirstOrDefaultAsync(x => x.Id == bankAccountId, ct)
            ?? throw new NotFoundDomainException($"Bank account #{bankAccountId} not found.");
        if (bank.Blocked)
            throw new ValidationDomainException($"Bank account '{bank.Code}' is blocked.");
        var pg = await db.Set<BankPostingGroup>().AsNoTracking().FirstOrDefaultAsync(x => x.Code == bank.PostingGroupCode, ct)
            ?? throw new NotFoundDomainException($"Bank posting group '{bank.PostingGroupCode}' not found.");
        return (bank, pg);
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
        var accts = await db.Set<GlAccount>().AsNoTracking()
            .Where(a => acctIds.Contains(a.Id))
            .ToDictionaryAsync(a => a.Id, ct);

        var bankIds = v.Lines.Where(l => l.AccountType == JournalAccountType.BankAccount && l.SubledgerAccountId.HasValue).Select(l => l.SubledgerAccountId!.Value).Distinct().ToList();
        var custIds = v.Lines.Where(l => l.AccountType == JournalAccountType.Customer && l.SubledgerAccountId.HasValue).Select(l => l.SubledgerAccountId!.Value).Distinct().ToList();
        var vendIds = v.Lines.Where(l => l.AccountType == JournalAccountType.Vendor && l.SubledgerAccountId.HasValue).Select(l => l.SubledgerAccountId!.Value).Distinct().ToList();
        var faIds = v.Lines.Where(l => l.AccountType == JournalAccountType.FixedAsset && l.SubledgerAccountId.HasValue).Select(l => l.SubledgerAccountId!.Value).Distinct().ToList();

        var banks = bankIds.Count == 0 ? [] : await db.Set<BankAccount>().AsNoTracking().Where(x => bankIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, ct);
        var custs = custIds.Count == 0 ? [] : await db.Set<Customer>().AsNoTracking().Where(x => custIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, ct);
        var vends = vendIds.Count == 0 ? [] : await db.Set<Vendor>().AsNoTracking().Where(x => vendIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, ct);
        var assets = faIds.Count == 0 ? [] : await db.Set<FixedAsset>().AsNoTracking().Where(x => faIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, ct);

        var dimIds = v.Lines.Where(l => l.DimensionSetId.HasValue).Select(l => l.DimensionSetId!.Value).Distinct().ToList();
        var dimMap = dimIds.Count == 0
            ? new Dictionary<int, Dictionary<string, string>>()
            : (await db.Set<DimensionSetEntry>().AsNoTracking().Where(e => dimIds.Contains(e.DimensionSetId)).ToListAsync(ct))
                .GroupBy(e => e.DimensionSetId)
                .ToDictionary(g => g.Key, g => g.ToDictionary(x => x.DimensionCode, x => x.DimensionValueCode));

        var lines = v.Lines.Select(l =>
        {
            accts.TryGetValue(l.AccountId, out var a);
            var (d, c) = LedgerMath.SplitDebitCredit(l.Amount, l.Correction);
            var dims = l.DimensionSetId.HasValue && dimMap.TryGetValue(l.DimensionSetId.Value, out var dm)
                ? dm
                : new Dictionary<string, string>();
            string? subCode = null;
            string? subName = null;
            if (l.SubledgerAccountId.HasValue)
            {
                var sid = l.SubledgerAccountId.Value;
                switch (l.AccountType)
                {
                    case JournalAccountType.BankAccount when banks.TryGetValue(sid, out var bk):
                        subCode = bk.Code; subName = bk.Name; break;
                    case JournalAccountType.Customer when custs.TryGetValue(sid, out var cu):
                        subCode = cu.CustomerNo; subName = cu.Name; break;
                    case JournalAccountType.Vendor when vends.TryGetValue(sid, out var ve):
                        subCode = ve.VendorNo; subName = ve.Name; break;
                    case JournalAccountType.FixedAsset when assets.TryGetValue(sid, out var fa):
                        subCode = fa.AssetNo; subName = fa.Description; break;
                }
            }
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
                dims,
                l.AccountType,
                l.SubledgerAccountId,
                subCode,
                subName,
                l.FaBookCode,
                l.FaPostingType);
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
            lines,
            v.SystemId);
    }
}
