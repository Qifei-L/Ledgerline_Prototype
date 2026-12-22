using Ledgerline.Core.Persistence;
using Ledgerline.Core.Primitives;
using Ledgerline.Core.Security;
using Ledgerline.Modules.Foundation;
using Ledgerline.Modules.Gl;
using Microsoft.EntityFrameworkCore;

namespace Ledgerline.Modules.Bank;

public sealed record UpsertBankPostingGroupRequest(string Code, string Description, int GlAccountId);

public sealed record UpsertBankAccountRequest(
    string Code,
    string Name,
    string PostingGroupCode,
    string CurrencyCode = "",
    string BankAccountNo = "",
    string Iban = "",
    string SwiftCode = "",
    string BranchName = "",
    string NoSeriesCode = "BANK",
    bool Blocked = false);

[System.Text.Json.Serialization.JsonConverter(typeof(System.Text.Json.Serialization.JsonStringEnumConverter))]
public enum BankGlAccountingMode
{
    /// <summary>Multiple bank accounts share a single G/L control account & BankPostingGroup (e.g. 1010 Cash at Bank).</summary>
    Pooled,
    /// <summary>Each bank account has its own dedicated 1:1 G/L sub-account & dedicated BankPostingGroup (e.g. 1010-01).</summary>
    OneToOne
}

public sealed record QuickCreateBankAccountRequest(
    string Code,
    string Name,
    BankGlAccountingMode AccountingMode = BankGlAccountingMode.OneToOne,
    string? PostingGroupCode = null,
    int? GlAccountId = null,
    string? ParentGlAccountCode = "1010",
    string CurrencyCode = "",
    string BankAccountNo = "",
    string Iban = "",
    string SwiftCode = "",
    string BranchName = "",
    string NoSeriesCode = "BANK",
    bool Blocked = false);

public sealed record QuickCreateBankAccountResult(
    BankAccount BankAccount,
    BankPostingGroup PostingGroup,
    GlAccount GlAccount,
    BankGlAccountingMode AccountingMode,
    bool CreatedNewGlAccount,
    bool CreatedNewPostingGroup);

public sealed record UpsertPaymentMethodRequest(
    string Code,
    string Description,
    int? BalAccountId = null,
    bool UseForReceipts = true,
    bool UseForPayments = true,
    bool Blocked = false);

public sealed record PostBankTransactionRequest(
    int BankAccountId,
    DateOnly PostingDate,
    BankDocumentType DocumentType,
    int BalAccountId,
    decimal Amount,
    string Description = "",
    string? DocumentNo = null,
    string ExternalDocumentNo = "",
    DateOnly? DocumentDate = null);

public sealed record PostBankTransferRequest(
    int FromBankAccountId,
    int ToBankAccountId,
    DateOnly PostingDate,
    decimal Amount,
    string Description = "",
    string? DocumentNo = null);

public sealed record ReverseBankTransactionRequest(
    DateOnly? ReversalDate = null,
    string? ReasonCode = null,
    bool NegativeReversal = true);

public sealed record CreateReconciliationRequest(
    int BankAccountId,
    string StatementNo,
    DateOnly StatementDate,
    decimal StatementEndingBalance,
    string? RawStatementContent = null,
    BankStatementFormat? Format = null,
    string? FileName = null);

public sealed record BankDocumentLineInput(int GlAccountId, decimal Amount, string Description = "");

public sealed record CreateBankDocumentRequest(
    int BankAccountId,
    BankDocumentType DocumentType,
    DateOnly PostingDate,
    IReadOnlyList<BankDocumentLineInput> Lines,
    string Description = "",
    string ExternalDocumentNo = "",
    DateOnly? DocumentDate = null,
    string? DocumentNo = null);

public sealed record MatchReconciliationLineRequest(
    int LineId,
    int BankLedgerEntryId);

public sealed record BankGlReconciliationRow(
    string PostingGroupCode,
    string PostingGroupDescription,
    int GlAccountId,
    string GlAccountCode,
    string GlAccountName,
    int BankAccountCount,
    decimal SubledgerBalance,
    decimal GlBalance,
    decimal Variance);

public sealed record BankGlReconciliationReport(
    DateOnly AsOfDate,
    decimal TotalSubledgerBalance,
    decimal TotalGlBalance,
    decimal TotalVariance,
    bool InBalance,
    List<BankGlReconciliationRow> Groups);

public sealed class BankService(IBookContextFactory factory)
{
    private static string Norm(string raw, string field)
    {
        var s = (raw ?? "").Trim().ToUpperInvariant();
        if (string.IsNullOrEmpty(s))
            throw new ValidationDomainException($"{field} is required.");
        return s.Length > 32 ? s[..32] : s;
    }

    // ---- Posting Groups, Bank Accounts & Payment Methods ----

    public Task<List<BankPostingGroup>> ListPostingGroupsAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
            db.BankPostingGroups.AsNoTracking().OrderBy(x => x.Code).ToListAsync(ct), ct);

    public Task<BankPostingGroup> UpsertPostingGroupAsync(CallerContext caller, UpsertBankPostingGroupRequest req, CancellationToken ct = default)
    {
        var code = Norm(req.Code, "Posting group code");
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var row = await db.BankPostingGroups.FirstOrDefaultAsync(x => x.Code == code, ct);
            if (row == null)
            {
                row = new BankPostingGroup { Code = code };
                db.BankPostingGroups.Add(row);
            }
            row.Description = req.Description.Trim();
            row.GlAccountId = req.GlAccountId;
            row.Version++;
            await db.SaveChangesAsync(ct);
            return row;
        }, ct);
    }

    public Task<BankAccount> GetBankAccountAsync(CallerContext caller, int id, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, async db =>
            await db.BankAccounts.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct)
            ?? throw new NotFoundDomainException($"Bank account #{id} not found."), ct);

    public Task<List<BankAccount>> ListBankAccountsAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
            db.BankAccounts.AsNoTracking().OrderBy(x => x.Code).ToListAsync(ct), ct);

    public Task<BankAccount> UpsertBankAccountAsync(CallerContext caller, UpsertBankAccountRequest req, CancellationToken ct = default)
    {
        var code = Norm(req.Code, "Bank account code");
        var pgCode = Norm(req.PostingGroupCode, "Posting group code");
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var row = await db.BankAccounts.FirstOrDefaultAsync(x => x.Code == code, ct);
            if (row == null)
            {
                row = new BankAccount { Code = code };
                db.BankAccounts.Add(row);
            }
            row.Name = req.Name.Trim();
            row.PostingGroupCode = pgCode;
            row.CurrencyCode = string.IsNullOrWhiteSpace(req.CurrencyCode) ? caller.BaseCurrency : req.CurrencyCode.Trim().ToUpperInvariant();
            row.BankAccountNo = req.BankAccountNo.Trim();
            row.Iban = req.Iban.Trim();
            row.SwiftCode = req.SwiftCode.Trim().ToUpperInvariant();
            row.BranchName = req.BranchName.Trim();
            row.NoSeriesCode = string.IsNullOrWhiteSpace(req.NoSeriesCode) ? "BANK" : req.NoSeriesCode.Trim().ToUpperInvariant();
            row.Blocked = req.Blocked;
            row.Version++;
            await db.SaveChangesAsync(ct);
            return row;
        }, ct);
    }

    /// <summary>
    /// One-step Bank Account creation supporting both accounting patterns:
    /// 1) Pooled (Many-to-One): links multiple bank accounts to a single shared G/L control account & BankPostingGroup.
    /// 2) OneToOne (Dedicated): allocates or validates an exclusive 1:1 G/L sub-account (e.g., 1010-01) and dedicated BankPostingGroup atomically.
    /// </summary>
    public Task<QuickCreateBankAccountResult> QuickCreateBankAccountAsync(CallerContext caller, QuickCreateBankAccountRequest req, CancellationToken ct = default)
    {
        var code = Norm(req.Code, "Bank account code");
        var name = (req.Name ?? "").Trim();
        if (string.IsNullOrEmpty(name))
            throw new ValidationDomainException("Bank account name is required.");
        var currency = string.IsNullOrWhiteSpace(req.CurrencyCode) ? caller.BaseCurrency : req.CurrencyCode.Trim().ToUpperInvariant();

        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            if (await db.BankAccounts.AnyAsync(x => x.Code == code, ct))
                throw new ConflictDomainException($"Bank account '{code}' already exists.");

            GlAccount glAcct;
            BankPostingGroup pg;
            bool createdGl = false;
            bool createdPg = false;

            if (req.AccountingMode == BankGlAccountingMode.Pooled)
            {
                if (!string.IsNullOrWhiteSpace(req.PostingGroupCode))
                {
                    var pgCode = Norm(req.PostingGroupCode, "Posting group code");
                    var existingPg = await db.BankPostingGroups.FirstOrDefaultAsync(x => x.Code == pgCode, ct);
                    if (existingPg != null)
                    {
                        pg = existingPg;
                        glAcct = await db.GlAccounts.FirstOrDefaultAsync(x => x.Id == pg.GlAccountId, ct)
                            ?? throw new NotFoundDomainException($"G/L account #{pg.GlAccountId} referenced by bank posting group '{pg.Code}' not found.");
                    }
                    else
                    {
                        glAcct = await ResolvePooledBankGlAccountAsync(db, req.GlAccountId, req.ParentGlAccountCode, ct);
                        pg = new BankPostingGroup { Code = pgCode, Description = $"Pooled Bank ({glAcct.Code})", GlAccountId = glAcct.Id, Version = 1 };
                        db.BankPostingGroups.Add(pg);
                        createdPg = true;
                    }
                }
                else
                {
                    glAcct = await ResolvePooledBankGlAccountAsync(db, req.GlAccountId, req.ParentGlAccountCode, ct);
                    var existingForGl = await db.BankPostingGroups.FirstOrDefaultAsync(x => x.Code == "BANK-POOL" && x.GlAccountId == glAcct.Id, ct)
                        ?? await db.BankPostingGroups.OrderBy(x => x.Code).FirstOrDefaultAsync(x => x.GlAccountId == glAcct.Id, ct);
                    if (existingForGl != null)
                    {
                        pg = existingForGl;
                    }
                    else
                    {
                        var pgCode = await db.BankPostingGroups.AnyAsync(x => x.Code == "BANK-POOL", ct)
                            ? Norm($"BANK-{glAcct.Code}", "Posting group code")
                            : "BANK-POOL";
                        pg = new BankPostingGroup { Code = pgCode, Description = $"Pooled Bank ({glAcct.Code} {glAcct.Name})", GlAccountId = glAcct.Id, Version = 1 };
                        db.BankPostingGroups.Add(pg);
                        createdPg = true;
                    }
                }
            }
            else
            {
                // OneToOne mode: strictly exclusive G/L account + dedicated BankPostingGroup
                if (req.GlAccountId.HasValue)
                {
                    glAcct = await db.GlAccounts.FirstOrDefaultAsync(x => x.Id == req.GlAccountId.Value, ct)
                        ?? throw new NotFoundDomainException($"G/L account #{req.GlAccountId.Value} not found.");
                    if (glAcct.AccountType != AccountType.Posting)
                        throw new ValidationDomainException($"G/L account '{glAcct.Code}' is not a Posting account.");
                    var usedBy = await db.BankPostingGroups.AsNoTracking().FirstOrDefaultAsync(x => x.GlAccountId == glAcct.Id, ct);
                    if (usedBy != null)
                        throw new ConflictDomainException($"G/L account '{glAcct.Code}' is already linked to bank posting group '{usedBy.Code}'. Choose Pooled mode or another exclusive G/L account.");
                }
                else
                {
                    var parentCode = string.IsNullOrWhiteSpace(req.ParentGlAccountCode) ? "1010" : req.ParentGlAccountCode.Trim().ToUpperInvariant();
                    var parent = await db.GlAccounts.AsNoTracking().FirstOrDefaultAsync(x => x.Code == parentCode, ct)
                        ?? await db.GlAccounts.AsNoTracking().Where(x => x.Category == AccountCategory.Assets && x.Code.StartsWith("10")).OrderBy(x => x.Code).FirstOrDefaultAsync(ct);

                    var prefix = parent != null ? $"{parent.Code}-" : "1010-";
                    var existingCodes = await db.GlAccounts.AsNoTracking()
                        .Where(x => x.Code.StartsWith(prefix))
                        .Select(x => x.Code)
                        .ToListAsync(ct);
                    var existingSet = existingCodes.ToHashSet(StringComparer.OrdinalIgnoreCase);

                    string nextCode = "";
                    for (var seq = 1; seq <= 999; seq++)
                    {
                        var candidate = $"{prefix}{seq:00}";
                        if (!existingSet.Contains(candidate))
                        {
                            nextCode = candidate;
                            break;
                        }
                    }
                    if (string.IsNullOrEmpty(nextCode))
                        throw new ConflictDomainException($"Unable to allocate next sub-account code under '{prefix}'.");

                    glAcct = new GlAccount
                    {
                        Code = nextCode,
                        Name = $"{name} ({currency})",
                        AccountType = AccountType.Posting,
                        IncomeBalance = IncomeBalance.BalanceSheet,
                        Category = AccountCategory.Assets,
                        DirectPosting = false,
                        Blocked = false,
                        Indentation = (parent?.Indentation ?? 0) + 1,
                        Version = 1
                    };
                    db.GlAccounts.Add(glAcct);
                    await db.SaveChangesAsync(ct);
                    createdGl = true;
                }

                var desiredPgCode = string.IsNullOrWhiteSpace(req.PostingGroupCode)
                    ? Norm($"BANK-{code}", "Posting group code")
                    : Norm(req.PostingGroupCode, "Posting group code");
                if (await db.BankPostingGroups.AnyAsync(x => x.Code == desiredPgCode, ct))
                    throw new ConflictDomainException($"Dedicated bank posting group '{desiredPgCode}' already exists.");

                pg = new BankPostingGroup
                {
                    Code = desiredPgCode,
                    Description = $"{name} (1:1 -> {glAcct.Code})",
                    GlAccountId = glAcct.Id,
                    Version = 1
                };
                db.BankPostingGroups.Add(pg);
                createdPg = true;
            }

            await db.SaveChangesAsync(ct);

            var bank = new BankAccount
            {
                Code = code,
                Name = name,
                PostingGroupCode = pg.Code,
                CurrencyCode = currency,
                BankAccountNo = req.BankAccountNo.Trim(),
                Iban = req.Iban.Trim(),
                SwiftCode = req.SwiftCode.Trim().ToUpperInvariant(),
                BranchName = req.BranchName.Trim(),
                NoSeriesCode = string.IsNullOrWhiteSpace(req.NoSeriesCode) ? "BANK" : req.NoSeriesCode.Trim().ToUpperInvariant(),
                Blocked = req.Blocked,
                Version = 1
            };
            db.BankAccounts.Add(bank);
            await db.SaveChangesAsync(ct);

            return new QuickCreateBankAccountResult(bank, pg, glAcct, req.AccountingMode, createdGl, createdPg);
        }, ct);
    }

    private static async Task<GlAccount> ResolvePooledBankGlAccountAsync(BookDbContext db, int? glAccountId, string? parentCode, CancellationToken ct)
    {
        if (glAccountId.HasValue)
        {
            var acct = await db.GlAccounts.FirstOrDefaultAsync(x => x.Id == glAccountId.Value, ct)
                ?? throw new NotFoundDomainException($"G/L account #{glAccountId.Value} not found.");
            if (acct.AccountType != AccountType.Posting)
                throw new ValidationDomainException($"G/L account '{acct.Code}' is not a Posting account.");
            return acct;
        }

        var preferred = string.IsNullOrWhiteSpace(parentCode) ? "1010" : parentCode.Trim().ToUpperInvariant();
        return await db.GlAccounts.FirstOrDefaultAsync(x => x.Code == preferred && x.AccountType == AccountType.Posting, ct)
            ?? await db.GlAccounts.Where(x => x.Category == AccountCategory.Assets && x.AccountType == AccountType.Posting && x.Code.StartsWith("10")).OrderBy(x => x.Code).FirstOrDefaultAsync(ct)
            ?? throw new NotFoundDomainException($"Default bank control G/L account '{preferred}' not found. Seed Chart of Accounts or specify GlAccountId.");
    }

    private static async Task EnsureBankModuleEnabledAsync(BookDbContext db, CancellationToken ct)
    {
        var sw = await db.ModuleSwitches.AsNoTracking()
            .FirstOrDefaultAsync(x => x.ModuleKey == "Bank", ct)
            ?? throw new ConflictDomainException("Module switch 'Bank' is missing from module_switches; seed Rust setup rows before posting bank transactions.");
        if (!sw.Enabled)
            throw new ConflictDomainException("Bank module is disabled in Module Switches.");
    }

    public Task<List<PaymentMethod>> ListPaymentMethodsAsync(CallerContext caller, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
            db.PaymentMethods.AsNoTracking().OrderBy(x => x.Code).ToListAsync(ct), ct);

    public Task<PaymentMethod> UpsertPaymentMethodAsync(CallerContext caller, UpsertPaymentMethodRequest req, CancellationToken ct = default)
    {
        var code = Norm(req.Code, "Payment method code");
        return factory.WriteBookAsync(caller, lockBook: false, async db =>
        {
            var row = await db.PaymentMethods.FirstOrDefaultAsync(x => x.Code == code, ct);
            if (row == null)
            {
                row = new PaymentMethod { Code = code };
                db.PaymentMethods.Add(row);
            }
            row.Description = req.Description.Trim();
            row.BalAccountId = req.BalAccountId;
            row.UseForReceipts = req.UseForReceipts;
            row.UseForPayments = req.UseForPayments;
            row.Blocked = req.Blocked;
            row.Version++;
            await db.SaveChangesAsync(ct);
            return row;
        }, ct);
    }

    // ---- Bank Ledger Posting & Reversal (strictly via GlPostingEngine / GlReversalService) ----

    public Task<List<BankLedgerEntry>> ListEntriesAsync(CallerContext caller, int? bankAccountId = null, DateOnly? from = null, DateOnly? to = null, bool includeReversed = false, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
        {
            var q = db.BankLedgerEntries.AsNoTracking().AsQueryable();
            if (bankAccountId.HasValue) q = q.Where(x => x.BankAccountId == bankAccountId.Value);
            if (from.HasValue) q = q.Where(x => x.PostingDate >= from.Value);
            if (to.HasValue) q = q.Where(x => x.PostingDate <= to.Value);
            if (!includeReversed) q = q.Where(x => !x.Reversed);
            return q.OrderByDescending(x => x.PostingDate).ThenByDescending(x => x.EntryNo).Take(500).ToListAsync(ct);
        }, ct);

    public Task<BankLedgerEntry> PostTransactionAsync(CallerContext caller, PostBankTransactionRequest req, CancellationToken ct = default)
    {
        if (req.Amount == 0m)
            throw new ValidationDomainException("Bank transaction amount cannot be zero.");

        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            await EnsureBankModuleEnabledAsync(db, ct);
            var bank = await db.BankAccounts.AsNoTracking().FirstOrDefaultAsync(x => x.Id == req.BankAccountId, ct)
                ?? throw new NotFoundDomainException($"Bank account #{req.BankAccountId} not found.");
            if (bank.Blocked)
                throw new ValidationDomainException($"Bank account '{bank.Code}' is blocked.");

            var pg = await db.BankPostingGroups.AsNoTracking().FirstOrDefaultAsync(x => x.Code == bank.PostingGroupCode, ct)
                ?? throw new NotFoundDomainException($"Bank posting group '{bank.PostingGroupCode}' not found.");

            var docDate = req.DocumentDate ?? req.PostingDate;
            var docNo = string.IsNullOrWhiteSpace(req.DocumentNo)
                ? await FoundationService.AllocateNextNoAsync(db, bank.NoSeriesCode, req.PostingDate, ct)
                : req.DocumentNo.Trim();
            var desc = string.IsNullOrWhiteSpace(req.Description) ? $"{req.DocumentType} {bank.Code}" : req.Description.Trim();

            var posted = await GlPostingEngine.PostEntriesAsync(db, caller,
            [
                new PostingLineInput(10, pg.GlAccountId, req.PostingDate, docDate, docNo, req.Amount, desc,
                    ExternalDocumentNo: req.ExternalDocumentNo, SourceCode: "BANK", SystemCreated: true),
                new PostingLineInput(20, req.BalAccountId, req.PostingDate, docDate, docNo, -req.Amount, desc,
                    ExternalDocumentNo: req.ExternalDocumentNo, SourceCode: "BANK", SystemCreated: false)
            ], ct);

            var entryNo = await GlPostingEngine.NextSequenceAsync(db, "bank_entry_no", 1, ct);
            var entry = new BankLedgerEntry
            {
                EntryNo = entryNo,
                TransactionNo = posted.TransactionNo,
                BankAccountId = bank.Id,
                PostingDate = req.PostingDate,
                DocumentDate = docDate,
                DocumentType = req.DocumentType,
                DocumentNo = docNo,
                ExternalDocumentNo = req.ExternalDocumentNo.Trim(),
                Description = desc,
                CurrencyCode = bank.CurrencyCode,
                Amount = req.Amount,
                AmountLcy = req.Amount,
                RemainingAmount = req.Amount,
                Open = true,
                CreatedBy = caller.Email
            };
            db.BankLedgerEntries.Add(entry);
            await db.SaveChangesAsync(ct);
            return entry;
        }, ct);
    }

    public Task<PostedBatchResult> PostTransferAsync(CallerContext caller, PostBankTransferRequest req, CancellationToken ct = default)
    {
        if (req.FromBankAccountId == req.ToBankAccountId)
            throw new ValidationDomainException("Source and destination bank accounts must be different.");
        if (req.Amount <= 0m)
            throw new ValidationDomainException("Transfer amount must be positive.");

        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            await EnsureBankModuleEnabledAsync(db, ct);
            var fromBank = await db.BankAccounts.AsNoTracking().FirstOrDefaultAsync(x => x.Id == req.FromBankAccountId, ct)
                ?? throw new NotFoundDomainException($"Source bank account #{req.FromBankAccountId} not found.");
            var toBank = await db.BankAccounts.AsNoTracking().FirstOrDefaultAsync(x => x.Id == req.ToBankAccountId, ct)
                ?? throw new NotFoundDomainException($"Destination bank account #{req.ToBankAccountId} not found.");

            var fromPg = await db.BankPostingGroups.AsNoTracking().FirstOrDefaultAsync(x => x.Code == fromBank.PostingGroupCode, ct)
                ?? throw new NotFoundDomainException($"Posting group '{fromBank.PostingGroupCode}' not found.");
            var toPg = await db.BankPostingGroups.AsNoTracking().FirstOrDefaultAsync(x => x.Code == toBank.PostingGroupCode, ct)
                ?? throw new NotFoundDomainException($"Posting group '{toBank.PostingGroupCode}' not found.");

            var docNo = string.IsNullOrWhiteSpace(req.DocumentNo)
                ? await FoundationService.AllocateNextNoAsync(db, fromBank.NoSeriesCode, req.PostingDate, ct)
                : req.DocumentNo.Trim();
            var desc = string.IsNullOrWhiteSpace(req.Description) ? $"Transfer {fromBank.Code} -> {toBank.Code}" : req.Description.Trim();

            var posted = await GlPostingEngine.PostEntriesAsync(db, caller,
            [
                new PostingLineInput(10, fromPg.GlAccountId, req.PostingDate, req.PostingDate, docNo, -req.Amount, desc, SourceCode: "BANK", SystemCreated: true),
                new PostingLineInput(20, toPg.GlAccountId, req.PostingDate, req.PostingDate, docNo, req.Amount, desc, SourceCode: "BANK", SystemCreated: true)
            ], ct);

            var seq = await GlPostingEngine.NextSequenceAsync(db, "bank_entry_no", 2, ct);
            db.BankLedgerEntries.AddRange(
                new BankLedgerEntry
                {
                    EntryNo = seq,
                    TransactionNo = posted.TransactionNo,
                    BankAccountId = fromBank.Id,
                    PostingDate = req.PostingDate,
                    DocumentDate = req.PostingDate,
                    DocumentType = BankDocumentType.Transfer,
                    DocumentNo = docNo,
                    Description = desc,
                    CurrencyCode = fromBank.CurrencyCode,
                    Amount = -req.Amount,
                    AmountLcy = -req.Amount,
                    RemainingAmount = -req.Amount,
                    Open = true,
                    CreatedBy = caller.Email
                },
                new BankLedgerEntry
                {
                    EntryNo = seq + 1,
                    TransactionNo = posted.TransactionNo,
                    BankAccountId = toBank.Id,
                    PostingDate = req.PostingDate,
                    DocumentDate = req.PostingDate,
                    DocumentType = BankDocumentType.Transfer,
                    DocumentNo = docNo,
                    Description = desc,
                    CurrencyCode = toBank.CurrencyCode,
                    Amount = req.Amount,
                    AmountLcy = req.Amount,
                    RemainingAmount = req.Amount,
                    Open = true,
                    CreatedBy = caller.Email
                });
            await db.SaveChangesAsync(ct);
            return posted;
        }, ct);
    }

    public Task<PostedBatchResult> ReverseTransactionAsync(CallerContext caller, int transactionNo, ReverseBankTransactionRequest req, CancellationToken ct = default)
    {
        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var entries = await db.BankLedgerEntries.Where(x => x.TransactionNo == transactionNo).ToListAsync(ct);
            if (entries.Count == 0)
                throw new NotFoundDomainException($"Bank transaction #{transactionNo} not found.");
            if (entries.Any(x => x.Reversed))
                throw new ConflictDomainException($"Bank transaction #{transactionNo} is already reversed.");
            if (entries.Any(x => x.StatementStatus == StatementStatus.Closed || x.ReconciliationId.HasValue))
                throw new ConflictDomainException($"Bank transaction #{transactionNo} is already reconciled and cannot be reversed.");

            var rev = await GlReversalService.ReverseCoreAsync(db, caller, transactionNo, req.ReversalDate, req.ReasonCode, ct);
            foreach (var e in entries)
            {
                e.Reversed = true;
                e.ReversedByTransactionNo = rev.TransactionNo;
                e.Open = false;
                e.RemainingAmount = 0m;
            }
            await db.SaveChangesAsync(ct);
            return rev;
        }, ct);
    }

    // ---- Statement Import & Reconciliation ----

    public Task<BankReconciliation> GetReconciliationAsync(CallerContext caller, int id, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, async db =>
            await db.BankReconciliations.AsNoTracking().Include(x => x.Lines.OrderBy(l => l.LineNo)).FirstOrDefaultAsync(x => x.Id == id, ct)
            ?? throw new NotFoundDomainException($"Bank reconciliation #{id} not found."), ct);

    public Task<List<BankReconciliation>> ListReconciliationsAsync(CallerContext caller, int? bankAccountId = null, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
        {
            var q = db.BankReconciliations.AsNoTracking().Include(x => x.Lines.OrderBy(l => l.LineNo)).AsQueryable();
            if (bankAccountId.HasValue) q = q.Where(x => x.BankAccountId == bankAccountId.Value);
            return q.OrderByDescending(x => x.StatementDate).ThenByDescending(x => x.Id).ToListAsync(ct);
        }, ct);

    public Task<BankReconciliation> CreateReconciliationAsync(CallerContext caller, CreateReconciliationRequest req, CancellationToken ct = default)
    {
        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var bank = await db.BankAccounts.AsNoTracking().FirstOrDefaultAsync(x => x.Id == req.BankAccountId, ct)
                ?? throw new NotFoundDomainException($"Bank account #{req.BankAccountId} not found.");

            var recon = new BankReconciliation
            {
                BankAccountId = bank.Id,
                StatementNo = req.StatementNo.Trim(),
                StatementDate = req.StatementDate,
                BalanceLastStatement = bank.LastStatementBalance,
                StatementEndingBalance = req.StatementEndingBalance,
                ImportFormat = req.Format,
                SourceFileName = req.FileName,
                CreatedBy = caller.Email
            };

            if (!string.IsNullOrWhiteSpace(req.RawStatementContent))
            {
                var format = req.Format ?? BankFormatParsers.DetectFormat(req.RawStatementContent, req.FileName);
                var parsed = BankFormatParsers.Parse(req.RawStatementContent, format, bank.CurrencyCode);
                recon.ImportFormat = format;

                var existingFps = await db.BankReconciliationLines.AsNoTracking()
                    .Select(x => x.FingerprintSha256)
                    .ToHashSetAsync(StringComparer.Ordinal, ct);

                var lineNo = 10;
                foreach (var l in parsed.Lines)
                {
                    var fp = BankFormatParsers.ComputeFingerprint(
                        bank.Code, l.BookingDate, l.Amount,
                        string.IsNullOrWhiteSpace(l.Currency) ? bank.CurrencyCode : l.Currency,
                        l.ExternalId, l.Reference, l.Description);
                    if (!existingFps.Add(fp))
                        continue;
                    recon.Lines.Add(new BankReconciliationLine
                    {
                        LineNo = lineNo,
                        TransactionDate = DateOnly.FromDateTime(l.BookingDate),
                        ValueDate = l.ValueDate.HasValue ? DateOnly.FromDateTime(l.ValueDate.Value) : null,
                        Description = l.Description,
                        Reference = l.Reference,
                        Counterparty = l.Counterparty,
                        ExternalId = l.ExternalId,
                        FingerprintSha256 = fp,
                        StatementAmount = l.Amount
                    });
                    lineNo += 10;
                }
            }

            db.BankReconciliations.Add(recon);
            await db.SaveChangesAsync(ct);
            return recon;
        }, ct);
    }

    public Task<BankReconciliation> MatchLineAsync(CallerContext caller, int reconciliationId, MatchReconciliationLineRequest req, CancellationToken ct = default)
    {
        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            await EnsureBankModuleEnabledAsync(db, ct);
            var recon = await db.BankReconciliations.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == reconciliationId, ct)
                ?? throw new NotFoundDomainException($"Reconciliation #{reconciliationId} not found.");
            if (recon.Status == ReconciliationStatus.Posted)
                throw new ConflictDomainException("Posted reconciliation cannot be modified.");

            var line = recon.Lines.FirstOrDefault(x => x.Id == req.LineId)
                ?? throw new NotFoundDomainException($"Reconciliation line #{req.LineId} not found.");
            var entry = await db.BankLedgerEntries.FirstOrDefaultAsync(x => x.Id == req.BankLedgerEntryId && x.BankAccountId == recon.BankAccountId, ct)
                ?? throw new NotFoundDomainException($"Bank ledger entry #{req.BankLedgerEntryId} not found for this bank account.");
            if (entry.Reversed || entry.StatementStatus == StatementStatus.Closed)
                throw new ConflictDomainException("Selected bank ledger entry is not open for reconciliation.");

            line.MatchedBankEntryId = entry.Id;
            line.AppliedAmount = entry.Amount;
            line.IsMatched = true;
            recon.Version++;
            await db.SaveChangesAsync(ct);
            return recon;
        }, ct);
    }

    public Task<BankReconciliation> PostReconciliationAsync(CallerContext caller, int reconciliationId, CancellationToken ct = default)
    {
        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var recon = await db.BankReconciliations.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == reconciliationId, ct)
                ?? throw new NotFoundDomainException($"Reconciliation #{reconciliationId} not found.");
            if (recon.Status == ReconciliationStatus.Posted)
                throw new ConflictDomainException("Reconciliation is already posted.");

            var expectedEnd = recon.BalanceLastStatement + recon.Lines.Sum(x => x.StatementAmount);
            if (expectedEnd != recon.StatementEndingBalance)
                throw new ValidationDomainException($"Statement lines do not reconcile: last ({recon.BalanceLastStatement}) + lines = {expectedEnd}, expected ending {recon.StatementEndingBalance}.");

            if (recon.Lines.Any(x => !x.IsMatched || !x.MatchedBankEntryId.HasValue))
                throw new ValidationDomainException("All statement lines must be matched before posting reconciliation.");

            var entryIds = recon.Lines.Select(x => x.MatchedBankEntryId!.Value).Distinct().ToList();
            var entries = await db.BankLedgerEntries.Where(x => entryIds.Contains(x.Id)).ToListAsync(ct);
            foreach (var e in entries)
            {
                e.StatementStatus = StatementStatus.Closed;
                e.ReconciliationId = recon.Id;
                e.Open = false;
            }

            var bank = await db.BankAccounts.FirstAsync(x => x.Id == recon.BankAccountId, ct);
            bank.LastStatementNo = recon.StatementNo;
            bank.LastStatementBalance = recon.StatementEndingBalance;
            bank.Version++;

            recon.Status = ReconciliationStatus.Posted;
            recon.PostedBy = caller.Email;
            recon.PostedAt = DateTimeOffset.UtcNow;
            recon.Version++;

            await db.SaveChangesAsync(ct);
            return recon;
        }, ct);
    }

    // ---- Direct-to-G/L Bank Documents (Draft -> Post -> Reverse) ----

    public Task<BankDocument> GetDocumentAsync(CallerContext caller, int id, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, async db =>
            await db.BankDocuments.AsNoTracking().Include(x => x.Lines.OrderBy(l => l.LineNo)).FirstOrDefaultAsync(x => x.Id == id, ct)
            ?? throw new NotFoundDomainException($"Bank document #{id} not found."), ct);

    public Task<List<BankDocument>> ListDocumentsAsync(CallerContext caller, int? bankAccountId = null, BankDocStatus? status = null, CancellationToken ct = default) =>
        factory.ReadBookAsync(caller.BookSchema, db =>
        {
            var q = db.BankDocuments.AsNoTracking().Include(x => x.Lines.OrderBy(l => l.LineNo)).AsQueryable();
            if (bankAccountId.HasValue) q = q.Where(x => x.BankAccountId == bankAccountId.Value);
            if (status.HasValue) q = q.Where(x => x.Status == status.Value);
            return q.OrderByDescending(x => x.PostingDate).ThenByDescending(x => x.Id).Take(200).ToListAsync(ct);
        }, ct);

    public Task<BankDocument> CreateDocumentAsync(CallerContext caller, CreateBankDocumentRequest req, CancellationToken ct = default)
    {
        if (req.Lines.Count == 0)
            throw new ValidationDomainException("At least one bank document line is required.");
        if (req.Lines.All(l => l.Amount == 0m))
            throw new ValidationDomainException("Bank document lines cannot all be zero.");

        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var bank = await db.BankAccounts.AsNoTracking().FirstOrDefaultAsync(x => x.Id == req.BankAccountId, ct)
                ?? throw new NotFoundDomainException($"Bank account #{req.BankAccountId} not found.");
            if (bank.Blocked)
                throw new ValidationDomainException($"Bank account '{bank.Code}' is blocked.");

            var docNo = string.IsNullOrWhiteSpace(req.DocumentNo)
                ? await FoundationService.AllocateNextNoAsync(db, bank.NoSeriesCode, req.PostingDate, ct)
                : req.DocumentNo.Trim();

            var offsetTotal = req.Lines.Sum(l => l.Amount);
            var doc = new BankDocument
            {
                DocumentNo = docNo,
                BankAccountId = bank.Id,
                DocumentType = req.DocumentType,
                PostingDate = req.PostingDate,
                DocumentDate = req.DocumentDate ?? req.PostingDate,
                ExternalDocumentNo = req.ExternalDocumentNo.Trim(),
                Description = req.Description.Trim(),
                CurrencyCode = bank.CurrencyCode,
                TotalBankAmount = -offsetTotal,
                Status = BankDocStatus.Draft,
                CreatedBy = caller.Email
            };

            var lineNo = 10;
            foreach (var l in req.Lines)
            {
                if (l.Amount == 0m) continue;
                doc.Lines.Add(new BankDocumentLine
                {
                    LineNo = lineNo,
                    GlAccountId = l.GlAccountId,
                    Description = string.IsNullOrWhiteSpace(l.Description) ? doc.Description : l.Description.Trim(),
                    Amount = l.Amount
                });
                lineNo += 10;
            }

            db.BankDocuments.Add(doc);
            await db.SaveChangesAsync(ct);
            return doc;
        }, ct);
    }

    public Task<bool> DeleteDraftDocumentAsync(CallerContext caller, int id, CancellationToken ct = default)
    {
        return factory.WriteBookAsync(caller, lockBook: true, async db =>
        {
            var doc = await db.BankDocuments.FirstOrDefaultAsync(x => x.Id == id, ct)
                ?? throw new NotFoundDomainException($"Bank document #{id} not found.");
            if (doc.Status != BankDocStatus.Draft)
                throw new ConflictDomainException("Only draft bank documents can be deleted.");
            db.BankDocuments.Remove(doc);
            await db.SaveChangesAsync(ct);
            return true;
        }, ct);
    }

    public Task<BankDocument> PostDocumentAsync(CallerContext caller, int id, CancellationToken ct = default)
    {
        return factory.WriteBookAsync(caller, lockBook: true,
            async db => (await PostDocumentCoreAsync(db, caller, id, ct)).Doc, ct);
    }

    public Task<PostedBatchResult> PreviewPostDocumentAsync(CallerContext caller, int id, CancellationToken ct = default)
    {
        FoundationService.EnsureWritable(caller);
        return factory.PreviewBookAsync(caller.BookSchema,
            async db => (await PostDocumentCoreAsync(db, caller, id, ct)).Posted, ct);
    }

    private async Task<(BankDocument Doc, PostedBatchResult Posted)> PostDocumentCoreAsync(BookDbContext db, CallerContext caller, int id, CancellationToken ct)
    {
            await EnsureBankModuleEnabledAsync(db, ct);
            var doc = await db.BankDocuments.Include(x => x.Lines.OrderBy(l => l.LineNo)).FirstOrDefaultAsync(x => x.Id == id, ct)
                ?? throw new NotFoundDomainException($"Bank document #{id} not found.");
            if (doc.Status != BankDocStatus.Draft)
                throw new ConflictDomainException($"Bank document '{doc.DocumentNo}' is not in Draft status.");

            var bank = await db.BankAccounts.AsNoTracking().FirstOrDefaultAsync(x => x.Id == doc.BankAccountId, ct)
                ?? throw new NotFoundDomainException($"Bank account #{doc.BankAccountId} not found.");
            if (bank.Blocked)
                throw new ValidationDomainException($"Bank account '{bank.Code}' is blocked.");
            var pg = await db.BankPostingGroups.AsNoTracking().FirstOrDefaultAsync(x => x.Code == bank.PostingGroupCode, ct)
                ?? throw new NotFoundDomainException($"Bank posting group '{bank.PostingGroupCode}' not found.");

            var offsetTotal = doc.Lines.Sum(l => l.Amount);
            var bankAmount = -offsetTotal;
            if (bankAmount == 0m)
                throw new ValidationDomainException("Bank document net bank amount cannot be zero.");

            var glSetup = await db.GlSetups.AsNoTracking().FirstAsync(x => x.Id == 1, ct);
            var isForeign = !string.IsNullOrWhiteSpace(bank.CurrencyCode)
                && !string.Equals(bank.CurrencyCode, caller.BaseCurrency, StringComparison.OrdinalIgnoreCase);
            var lcyPrec = new RoundingPrecision(glSetup.AmountRoundingPrecision);
            var bankAmountLcy = isForeign
                ? await CurrencyService.ConvertToLcyAsync(db, bank.CurrencyCode, bankAmount, doc.PostingDate, lcyPrec, ct)
                : bankAmount;

            var postingLines = new List<PostingLineInput>
            {
                new(10, pg.GlAccountId, doc.PostingDate, doc.DocumentDate, doc.DocumentNo, bankAmountLcy,
                    string.IsNullOrWhiteSpace(doc.Description) ? $"{doc.DocumentType} {bank.Code}" : doc.Description,
                    ExternalDocumentNo: doc.ExternalDocumentNo, SourceCode: "BANK", SystemCreated: true)
            };
            var nextLineNo = 20;
            decimal offsetLcySum = 0m;
            for (int i = 0; i < doc.Lines.Count; i++)
            {
                var l = doc.Lines[i];
                decimal lineLcy;
                if (!isForeign)
                    lineLcy = l.Amount;
                else if (i == doc.Lines.Count - 1)
                    lineLcy = -bankAmountLcy - offsetLcySum;
                else
                    lineLcy = await CurrencyService.ConvertToLcyAsync(db, bank.CurrencyCode, l.Amount, doc.PostingDate, lcyPrec, ct);
                offsetLcySum += lineLcy;
                postingLines.Add(new PostingLineInput(nextLineNo, l.GlAccountId, doc.PostingDate, doc.DocumentDate,
                    doc.DocumentNo, lineLcy, l.Description,
                    ExternalDocumentNo: doc.ExternalDocumentNo, SourceCode: "BANK", SystemCreated: false));
                nextLineNo += 10;
            }

            var posted = await GlPostingEngine.PostEntriesAsync(db, caller, postingLines, ct);
            var entryNo = await GlPostingEngine.NextSequenceAsync(db, "bank_entry_no", 1, ct);

            db.BankLedgerEntries.Add(new BankLedgerEntry
            {
                EntryNo = entryNo,
                TransactionNo = posted.TransactionNo,
                BankAccountId = bank.Id,
                PostingDate = doc.PostingDate,
                DocumentDate = doc.DocumentDate,
                DocumentType = doc.DocumentType,
                DocumentNo = doc.DocumentNo,
                ExternalDocumentNo = doc.ExternalDocumentNo,
                Description = doc.Description,
                CurrencyCode = bank.CurrencyCode,
                Amount = bankAmount,
                AmountLcy = bankAmountLcy,
                RemainingAmount = bankAmount,
                Open = true,
                CreatedBy = caller.Email
            });

            doc.TotalBankAmount = bankAmount;
            doc.TransactionNo = posted.TransactionNo;
            doc.Status = BankDocStatus.Posted;
            doc.PostedBy = caller.Email;
            doc.PostedAt = DateTimeOffset.UtcNow;
            doc.Version++;

            await db.SaveChangesAsync(ct);
            return (doc, posted);
    }

    public Task<BankDocument> ReverseDocumentAsync(CallerContext caller, int id, ReverseBankTransactionRequest req, CancellationToken ct = default)
    {
        return factory.WriteBookAsync(caller, lockBook: true,
            async db => (await ReverseDocumentCoreAsync(db, caller, id, req, ct)).Doc, ct);
    }

    public Task<PostedBatchResult> PreviewReverseDocumentAsync(CallerContext caller, int id, ReverseBankTransactionRequest req, CancellationToken ct = default)
    {
        FoundationService.EnsureWritable(caller);
        return factory.PreviewBookAsync(caller.BookSchema,
            async db => (await ReverseDocumentCoreAsync(db, caller, id, req, ct)).Reversed, ct);
    }

    private async Task<(BankDocument Doc, PostedBatchResult Reversed)> ReverseDocumentCoreAsync(BookDbContext db, CallerContext caller, int id, ReverseBankTransactionRequest req, CancellationToken ct)
    {
            var doc = await db.BankDocuments.FirstOrDefaultAsync(x => x.Id == id, ct)
                ?? throw new NotFoundDomainException($"Bank document #{id} not found.");
            if (doc.Status != BankDocStatus.Posted || !doc.TransactionNo.HasValue)
                throw new ConflictDomainException($"Bank document '{doc.DocumentNo}' is not posted.");

            var entries = await db.BankLedgerEntries.Where(x => x.TransactionNo == doc.TransactionNo.Value).ToListAsync(ct);
            if (entries.Any(x => x.StatementStatus == StatementStatus.Closed || x.ReconciliationId.HasValue))
                throw new ConflictDomainException($"Bank document '{doc.DocumentNo}' is already reconciled and cannot be reversed.");

            var rev = await GlReversalService.ReverseCoreAsync(db, caller, doc.TransactionNo.Value, req.ReversalDate, req.ReasonCode, ct, req.NegativeReversal);
            var revDate = req.ReversalDate ?? doc.PostingDate;
            var bkRevSeq = entries.Count > 0 ? await GlPostingEngine.NextSequenceAsync(db, "bank_entry_no", entries.Count, ct) : 0;
            foreach (var e in entries)
            {
                e.Reversed = true;
                e.ReversedByTransactionNo = rev.TransactionNo;
                e.Open = false;
                e.RemainingAmount = 0m;
                db.BankLedgerEntries.Add(new BankLedgerEntry
                {
                    EntryNo = bkRevSeq++,
                    TransactionNo = rev.TransactionNo,
                    BankAccountId = e.BankAccountId,
                    PostingDate = revDate,
                    DocumentDate = revDate,
                    DocumentType = e.DocumentType,
                    DocumentNo = $"REV-{e.DocumentNo}",
                    ExternalDocumentNo = e.ExternalDocumentNo,
                    Description = $"Reversal of {e.DocumentNo}",
                    CurrencyCode = e.CurrencyCode,
                    Amount = -e.Amount,
                    AmountLcy = -e.AmountLcy,
                    RemainingAmount = 0m,
                    Open = false,
                    CreatedBy = caller.Email
                });
            }

            doc.Status = BankDocStatus.Reversed;
            doc.ReversalTransactionNo = rev.TransactionNo;
            doc.Version++;

            await db.SaveChangesAsync(ct);
            return (doc, rev);
    }

    public Task<BankGlReconciliationReport> GetGlReconciliationAsync(CallerContext caller, DateOnly? asOf = null, CancellationToken ct = default)
    {
        var cutoff = asOf ?? DateOnly.FromDateTime(DateTime.UtcNow);
        return factory.ReadBookAsync(caller.BookSchema, async db =>
        {
            var groups = await db.BankPostingGroups.AsNoTracking().OrderBy(x => x.Code).ToListAsync(ct);
            var banks = await db.BankAccounts.AsNoTracking().ToListAsync(ct);
            var glIds = groups.Select(g => g.GlAccountId).Distinct().ToList();
            var glAccts = await db.Set<GlAccount>().AsNoTracking()
                .Where(a => glIds.Contains(a.Id))
                .ToDictionaryAsync(a => a.Id, ct);

            var subByBank = await db.BankLedgerEntries.AsNoTracking()
                .Where(e => e.PostingDate <= cutoff)
                .GroupBy(e => e.BankAccountId)
                .Select(g => new { BankAccountId = g.Key, Balance = g.Sum(x => x.AmountLcy) })
                .ToDictionaryAsync(x => x.BankAccountId, x => x.Balance, ct);

            var glByAcct = glIds.Count == 0
                ? new Dictionary<int, decimal>()
                : await db.Set<GlEntry>().AsNoTracking()
                    .Where(e => glIds.Contains(e.AccountId) && e.PostingDate <= cutoff)
                    .GroupBy(e => e.AccountId)
                    .Select(g => new { AccountId = g.Key, Balance = g.Sum(x => x.Amount) })
                    .ToDictionaryAsync(x => x.AccountId, x => x.Balance, ct);

            var rows = new List<BankGlReconciliationRow>(groups.Count);
            foreach (var grp in groups)
            {
                var grpBanks = banks.Where(b => string.Equals(b.PostingGroupCode, grp.Code, StringComparison.OrdinalIgnoreCase)).ToList();
                var subBal = grpBanks.Sum(b => subByBank.GetValueOrDefault(b.Id, 0m));
                var glBal = glByAcct.GetValueOrDefault(grp.GlAccountId, 0m);
                glAccts.TryGetValue(grp.GlAccountId, out var acct);
                rows.Add(new BankGlReconciliationRow(
                    grp.Code,
                    grp.Description,
                    grp.GlAccountId,
                    acct?.Code ?? $"#{grp.GlAccountId}",
                    acct?.Name ?? "",
                    grpBanks.Count,
                    subBal,
                    glBal,
                    subBal - glBal));
            }

            var totalSub = rows.Sum(r => r.SubledgerBalance);
            var totalGl = rows.Sum(r => r.GlBalance);
            var totalVar = totalSub - totalGl;
            return new BankGlReconciliationReport(cutoff, totalSub, totalGl, totalVar, totalVar == 0m, rows);
        }, ct);
    }
}
