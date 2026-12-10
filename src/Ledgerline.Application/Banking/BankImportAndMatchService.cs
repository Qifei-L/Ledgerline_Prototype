using System.Globalization;
using Ledgerline.Application.Governance;
using Ledgerline.Application.Platform;
using Ledgerline.Domain.Banking;
using Ledgerline.Domain.Platform;
using Ledgerline.Domain.Abstractions.BookStore;
using Ledgerline.Domain.GeneralLedger;

namespace Ledgerline.Application.Banking;

/// Request payload for importing a multi-format bank statement (CSV / MT940 / OFX / CAMT.053).
public sealed record ImportBankStatementReq(
    string BankAccountCode,
    string Content,
    string? Format = null,
    string? FileName = null,
    string? Currency = null);

/// Summary returned after parsing, SHA-256 deduplicating, and persisting a bank statement batch.
public sealed record ImportBankStatementResult(
    int BatchId,
    int BookId,
    string BankAccountCode,
    BankStatementFormat Format,
    string FileName,
    DateTime ImportedAtUtc,
    int ImportedByUserId,
    int TotalLines,
    int ImportedLines,
    int DuplicateSkipped,
    decimal? OpeningBalance,
    decimal? ClosingBalance,
    IReadOnlyList<ImportedStatementLine> Lines);

/// Request payload for creating or updating an automatic payment matching rule.
public sealed record UpsertMatchRuleReq(
    int? Id = null,
    int Priority = 100,
    string Name = "",
    string Direction = "Both",
    string? KeywordContains = null,
    string? CounterpartyContains = null,
    decimal? MinAmount = null,
    decimal? MaxAmount = null,
    string TargetAccountCode = "",
    string? TargetTaxCode = null,
    string? MemoTemplate = null,
    bool Active = true);

/// Request payload for running the automatic payment matching engine on unmatched statement lines.
public sealed record RunPaymentMatchReq(
    string? BankAccountCode = null,
    List<int>? LineIds = null,
    int? DateToleranceDays = null);

/// Request payload for applying proposals from a payment matching session into GlBook.
public sealed record ApplyProposalsReq(
    List<int>? LineIds = null);

public sealed record AppliedProposalItem(
    int LineId,
    string MatchKind,
    string DocNo,
    int? CvEntryNo,
    decimal Amount);

public sealed record ApplyProposalError(
    int LineId,
    string Error);

public sealed record ApplyProposalsResult(
    int SessionId,
    int AppliedCount,
    int SkippedCount,
    IReadOnlyList<AppliedProposalItem> Applied,
    IReadOnlyList<ApplyProposalError> Errors);

/// Application service orchestrating multi-format bank statement import (with SHA-256 deduplication),
/// payment matching rules, automated scoring against live GlBook open AR/AP entries, and voucher posting.
/// Every method goes through BookCommandExecutor (permissions, this book's lock, saving, audit); what is returned is a copy.
public sealed class BankImportAndMatchService(
    IBankImportStore importStore,
    IPaymentMatchStore matchStore,
    BookCommandExecutor exec)
{
    static ApprovalRequirement NoPosting => L.Cached<ApprovalRequirement>(() => ApprovalRequirement.Exempt(L.T("Only stores statements, matching rules or match proposals; nothing is posted")));
    static ApprovalRequirement MatchPosting => L.Cached<ApprovalRequirement>(() => ApprovalRequirement.Exempt(L.T("Bank-statement application voucher; keeps the original no-approval behavior")));

    public ImportBankStatementResult ImportStatement(Caller caller, ImportBankStatementReq req) =>
        exec.Write(caller, Permissions.BankReconcile, NoPosting, AuditAction.BankStatementImported, gl =>
    {
        // Module switch "Bank reconciliation": statement import, match rules and payment matching belong to it.
        gl.M.RequireModule(BookModule.BankRec);
        var bookId = caller.BookId;

        if (string.IsNullOrWhiteSpace(req.BankAccountCode))
            throw new ArgumentException(L.T("Bank account code cannot be empty"));
        if (string.IsNullOrWhiteSpace(req.Content))
            throw new ArgumentException(L.T("The statement content cannot be empty"));

        var bank = gl.Bank(req.BankAccountCode.Trim());
        var bankCode = bank.Code;
        var bankCurrency = bank.Currency;
        var companyCurrency = gl.M.Company.Currency;

        var format = BankFormatParsers.ParseFormat(req.Format, req.Content, req.FileName);
        var defaultCcy = !string.IsNullOrWhiteSpace(req.Currency)
            ? req.Currency.Trim().ToUpperInvariant()
            : (!string.IsNullOrWhiteSpace(bankCurrency) ? bankCurrency : companyCurrency);

        var parsed = BankFormatParsers.Parse(req.Content, format, defaultCcy);

        // Deduplicate against previously imported lines for this book + bank account
        var existingFpCounts = importStore.GetFingerprintCounts(bookId, bankCode);
        var seenExternalIds = importStore.GetExternalIds(bookId, bankCode);

        var uniqueLines = new List<ImportedStatementLine>();
        var duplicateSkipped = 0;

        foreach (var line in parsed.Lines)
        {
            var fp = BankFormatParsers.ComputeFingerprint(
                bankCode,
                line.BookingDate,
                line.Amount,
                line.Currency,
                line.ExternalId,
                line.Reference,
                line.Description);

            var isDuplicate = false;
            if (!string.IsNullOrWhiteSpace(line.ExternalId))
            {
                if (!seenExternalIds.Add(line.ExternalId.Trim().ToUpperInvariant()))
                    isDuplicate = true;
            }

            if (!isDuplicate && existingFpCounts.TryGetValue(fp, out var existingCount) && existingCount > 0)
            {
                existingFpCounts[fp] = existingCount - 1;
                isDuplicate = true;
            }

            if (isDuplicate)
            {
                duplicateSkipped++;
                continue;
            }

            uniqueLines.Add(new ImportedStatementLine
            {
                BookId = bookId,
                BankAccountCode = bankCode,
                BookingDate = line.BookingDate,
                ValueDate = line.ValueDate,
                Amount = line.Amount,
                Currency = line.Currency,
                Reference = line.Reference,
                Counterparty = line.Counterparty,
                Description = line.Description,
                ExternalId = line.ExternalId,
                FingerprintSha256 = fp,
                IsMatched = false
            });
        }

        var batch = new StatementImportBatch
        {
            BookId = bookId,
            BankAccountCode = bankCode,
            Format = format,
            FileName = string.IsNullOrWhiteSpace(req.FileName)
                ? $"statement.{format.ToString().ToLowerInvariant()}"
                : req.FileName.Trim(),
            ImportedAtUtc = DateTime.UtcNow,
            ImportedByUserId = caller.UserId,
            TotalLines = parsed.Lines.Count,
            DuplicateSkipped = duplicateSkipped,
            OpeningBalance = parsed.OpeningBalance,
            ClosingBalance = parsed.ClosingBalance,
            Lines = uniqueLines
        };

        var saved = importStore.SaveBatch(batch);

        return Snapshot.Copy(new ImportBankStatementResult(
            saved.Id,
            saved.BookId,
            saved.BankAccountCode,
            saved.Format,
            saved.FileName,
            saved.ImportedAtUtc,
            saved.ImportedByUserId,
            saved.TotalLines,
            saved.Lines.Count,
            saved.DuplicateSkipped,
            saved.OpeningBalance,
            saved.ClosingBalance,
            saved.Lines));
    }, r => L.T("{0} batch {1}: {2} lines, {3} duplicates skipped", r.BankAccountCode, r.BatchId, r.ImportedLines, r.DuplicateSkipped));

    public IReadOnlyList<StatementImportBatch> ListBatches(Caller caller, string? bankCode = null) =>
        exec.Read(caller, Permissions.BankRead, gl => Snapshot.CopyAll(importStore.ListBatches(caller.BookId, bankCode)));

    public IReadOnlyList<ImportedStatementLine> ListLines(Caller caller, string? bankCode = null, bool unmatchedOnly = false) =>
        exec.Read(caller, Permissions.BankRead, gl => Snapshot.CopyAll(importStore.ListLines(caller.BookId, bankCode, unmatchedOnly)));

    public IReadOnlyList<PaymentMatchRule> ListRules(Caller caller) =>
        exec.Read(caller, Permissions.BankRead, gl => Snapshot.CopyAll(matchStore.ListRules(caller.BookId)));

    public PaymentMatchRule UpsertRule(Caller caller, UpsertMatchRuleReq req) =>
        exec.Write(caller, Permissions.BankReconcile, NoPosting, AuditAction.BankMatchRuleSaved, gl =>
    {
        gl.M.RequireModule(BookModule.BankRec);
        var bookId = caller.BookId;

        var name = req.Name?.Trim() ?? "";
        if (name.Length == 0)
            throw new ArgumentException(L.T("Rule name cannot be empty"));

        var targetAcc = req.TargetAccountCode?.Trim() ?? "";
        if (targetAcc.Length == 0)
            throw new ArgumentException(L.T("Target account code (TargetAccountCode) cannot be empty"));

        var keyword = req.KeywordContains?.Trim() ?? "";
        var counterparty = req.CounterpartyContains?.Trim() ?? "";
        if (keyword.Length == 0 && counterparty.Length == 0 && req.MinAmount == null && req.MaxAmount == null)
            throw new ArgumentException(L.T("A rule needs at least one match condition: keyword, counterparty name or amount range"));

        if (req.MinAmount is < 0)
            throw new ArgumentException(L.T("Minimum amount cannot be less than 0"));
        if (req.MaxAmount is < 0)
            throw new ArgumentException(L.T("Maximum amount cannot be less than 0"));
        if (req.MinAmount != null && req.MaxAmount != null && req.MinAmount > req.MaxAmount)
            throw new ArgumentException(L.T("Minimum amount cannot be greater than the maximum amount"));

        var direction = ParseDirection(req.Direction);
        var taxCode = string.IsNullOrWhiteSpace(req.TargetTaxCode) ? null : req.TargetTaxCode.Trim();

        // Validate target G/L account and optional tax code against live GlBook
        var accId = gl.M.AccByCode(targetAcc);
        if (gl.InfoOf(accId).Type != AccType.Posting)
            throw new ArgumentException(L.T("Account {0} is not a posting account", targetAcc));
        if (taxCode != null)
            _ = gl.M.TaxByCode(taxCode);

        if (req.Id is int existingId && existingId > 0 && matchStore.FindRule(bookId, existingId) == null)
            throw new NotFoundDomainException(L.T("Matching rule does not exist: #{0}", existingId));

        var rule = new PaymentMatchRule
        {
            Id = req.Id ?? 0,
            BookId = bookId,
            Priority = req.Priority,
            Name = name,
            Direction = direction,
            KeywordContains = keyword,
            CounterpartyContains = counterparty,
            MinAmount = req.MinAmount,
            MaxAmount = req.MaxAmount,
            TargetAccountCode = targetAcc,
            TargetTaxCode = taxCode,
            MemoTemplate = string.IsNullOrWhiteSpace(req.MemoTemplate) ? null : req.MemoTemplate.Trim(),
            Active = req.Active
        };

        return Snapshot.Copy(matchStore.UpsertRule(rule));
    }, r => $"#{r.Id} {r.Name}");

    public void DeleteRule(Caller caller, int ruleId) =>
        exec.Write(caller, Permissions.BankReconcile, NoPosting, AuditAction.BankMatchRuleDeleted, gl =>
    {
        gl.M.RequireModule(BookModule.BankRec);
        if (!matchStore.DeleteRule(caller.BookId, ruleId))
            throw new NotFoundDomainException(L.T("Matching rule does not exist: #{0}", ruleId));
        return ruleId;
    }, id => $"#{id}");

    public PaymentMatchSession RunMatch(Caller caller, RunPaymentMatchReq req) =>
        exec.Write(caller, Permissions.BankReconcile, NoPosting, AuditAction.BankMatchRun, gl =>
    {
        gl.M.RequireModule(BookModule.BankRec);
        var bookId = caller.BookId;

        string? normalizedBankCode = null;
        if (!string.IsNullOrWhiteSpace(req.BankAccountCode))
            normalizedBankCode = gl.Bank(req.BankAccountCode.Trim()).Code;

        var lines = importStore.ListLines(bookId, normalizedBankCode, unmatchedOnly: true);
        if (req.LineIds is { Count: > 0 } filterIds)
        {
            var filterSet = filterIds.ToHashSet();
            lines = lines.Where(l => filterSet.Contains(l.Id)).ToList();
        }

        var activeRules = matchStore.ListRules(bookId)
            .Where(r => r.Active)
            .OrderBy(r => r.Priority)
            .ThenBy(r => r.Id)
            .ToList();

        var proposals = new List<PaymentMatchProposal>(lines.Count);
        var usedCvKeys = new HashSet<(CvSide Side, int EntryNo)>();

        {
            var openCv = gl.CvEntries.OpenWithBalance().ToList();
            var contacts = gl.M.Contacts.ScanAll().ToDictionary(c => c.Id);
            var bankByCode = gl.M.BankAccounts.ToDictionary(b => b.Code, StringComparer.OrdinalIgnoreCase);
            var companyCcy = gl.M.Company.Currency;

            foreach (var line in lines)
            {
                var proposal = ScoreLine(gl, line, openCv, contacts, bankByCode, companyCcy, activeRules, usedCvKeys, req.DateToleranceDays);
                proposals.Add(proposal);
            }
        }

        var session = new PaymentMatchSession
        {
            BookId = bookId,
            BankAccountCode = normalizedBankCode ?? lines.FirstOrDefault()?.BankAccountCode ?? "",
            CreatedAtUtc = DateTime.UtcNow,
            Proposals = proposals
        };

        return Snapshot.Copy(matchStore.SaveSession(session));
    }, r => L.T("Session {0}: {1} lines", r.Id, r.Proposals.Count));

    public ApplyProposalsResult ApplyProposals(Caller caller, int sessionId, List<int>? lineIds) =>
        exec.Write(caller, Permissions.BankReconcile, MatchPosting, AuditAction.BankMatchApplied, gl =>
    {
        gl.M.RequireModule(BookModule.BankRec);
        var bookId = caller.BookId;

        var session = matchStore.FindSession(bookId, sessionId)
            ?? throw new NotFoundDomainException(L.T("Payment match session does not exist: #{0}", sessionId));

        var filterSet = lineIds is { Count: > 0 } ? lineIds.ToHashSet() : null;
        var rulesById = matchStore.ListRules(bookId).ToDictionary(r => r.Id);

        var applied = new List<AppliedProposalItem>();
        var errors = new List<ApplyProposalError>();
        var skippedCount = 0;

        {
            foreach (var proposal in session.Proposals)
            {
                if (filterSet != null && !filterSet.Contains(proposal.LineId))
                    continue;

                if (proposal.Applied || proposal.Confidence == MatchConfidence.None)
                {
                    skippedCount++;
                    continue;
                }

                var line = importStore.FindLine(bookId, proposal.LineId);
                if (line == null)
                {
                    errors.Add(new ApplyProposalError(proposal.LineId, L.T("Imported statement line #{0} not found", proposal.LineId)));
                    continue;
                }

                if (line.IsMatched)
                {
                    proposal.Applied = true;
                    skippedCount++;
                    continue;
                }

                try
                {
                    if (proposal.MatchKind is "CustomerCv" or "VendorCv")
                    {
                        if (string.IsNullOrWhiteSpace(proposal.SuggestedContactName))
                            throw new ArgumentException(L.T("The match proposal has no customer/vendor name"));

                        var side = proposal.MatchKind == "CustomerCv" ? CvSide.Customer : CvSide.Vendor;
                        var bank = gl.Bank(line.BankAccountCode);
                        var entryCurrency = bank.Currency;
                        if (proposal.SuggestedCvEntryNo is int cvNo)
                        {
                            var cvEntry = gl.Cv(side, cvNo);
                            entryCurrency = cvEntry.Currency;
                        }

                        var memo = !string.IsNullOrWhiteSpace(line.Description)
                            ? line.Description
                            : L.T("Bank statement auto application {0}", line.Reference).Trim();

                        var doc = gl.PostDirectPayment(new DirectPaymentReq(
                            Side: side == CvSide.Customer ? "customer" : "vendor",
                            Contact: proposal.SuggestedContactName,
                            Date: line.BookingDate,
                            Amount: Math.Abs(line.Amount),
                            Bank: bank.Code,
                            Description: memo,
                            CurrencyCode: entryCurrency,
                            AppliesToEntries: proposal.SuggestedCvEntryNo is int targetNo ? [targetNo] : null));

                        importStore.MarkLineMatched(bookId, line.Id, doc.No, proposal.SuggestedCvEntryNo);
                        proposal.Applied = true;
                        applied.Add(new AppliedProposalItem(line.Id, proposal.MatchKind, doc.No, proposal.SuggestedCvEntryNo, line.Amount));
                    }
                    else if (proposal.MatchKind == "GlRule")
                    {
                        if (string.IsNullOrWhiteSpace(proposal.SuggestedAccountCode))
                            throw new ArgumentException(L.T("The rule match proposal has no target G/L account code"));

                        var bank = gl.Bank(line.BankAccountCode);
                        var rule = proposal.RuleId is int rid && rulesById.TryGetValue(rid, out var r) ? r : null;
                        var memo = FormatRuleMemo(rule, line);
                        var inflow = line.Amount > 0m;
                        var amtAbs = Math.Abs(line.Amount);

                        var bankLine = new LineReq(
                            Item: null, Qty: 0, Price: 0, Tax: null, Account: null,
                            Debit: inflow ? amtAbs : 0m,
                            Credit: inflow ? 0m : amtAbs,
                            Memo: memo,
                            Bank: bank.Code);

                        var hasTax = !string.IsNullOrWhiteSpace(proposal.SuggestedTaxCode);
                        var offsetLine = new LineReq(
                            Item: null, Qty: 0, Price: 0,
                            Tax: hasTax ? proposal.SuggestedTaxCode : null,
                            Account: proposal.SuggestedAccountCode,
                            Debit: inflow ? 0m : amtAbs,
                            Credit: inflow ? amtAbs : 0m,
                            Memo: memo,
                            GenPostingType: hasTax ? (inflow ? "sale" : "purchase") : null);

                        var doc = GlOps.Post(gl, new DocReq(
                            Type: "manual",
                            Date: line.BookingDate,
                            Contact: null,
                            Location: null,
                            ToLocation: null,
                            Lines: [bankLine, offsetLine],
                            ExternalDocNo: string.IsNullOrWhiteSpace(line.Reference) ? null : line.Reference));

                        importStore.MarkLineMatched(bookId, line.Id, doc.No, null);
                        proposal.Applied = true;
                        applied.Add(new AppliedProposalItem(line.Id, proposal.MatchKind, doc.No, null, line.Amount));
                    }
                    else
                    {
                        skippedCount++;
                    }
                }
                catch (Exception ex) when (ex is ArgumentException or DomainException)
                {
                    errors.Add(new ApplyProposalError(proposal.LineId, ex.Message));
                }
            }
        }

        matchStore.UpdateSession(session);

        return Snapshot.Copy(new ApplyProposalsResult(
            session.Id,
            applied.Count,
            skippedCount,
            applied,
            errors));
    }, r => L.T("Session {0}: applied {1}, skipped {2}, failed {3}", r.SessionId, r.AppliedCount, r.SkippedCount, r.Errors.Count));

    // =========================================================================
    // Scoring Engine Helpers
    // =========================================================================

    static PaymentMatchProposal ScoreLine(
        GlBook gl,
        ImportedStatementLine line,
        List<CvEntry> openCv,
        Dictionary<int, Contact> contacts,
        Dictionary<string, BankAccount> bankByCode,
        string companyCurrency,
        List<PaymentMatchRule> activeRules,
        HashSet<(CvSide Side, int EntryNo)> usedCvKeys,
        int? dateToleranceDays)
    {
        var baseProposal = new PaymentMatchProposal
        {
            LineId = line.Id,
            LineDate = line.BookingDate,
            Amount = line.Amount,
            Counterparty = line.Counterparty,
            Reference = line.Reference,
            Confidence = MatchConfidence.None,
            Score = 0,
            MatchKind = "Unmatched",
            Reason = L.T("No matching open customer/vendor entry or automatic rule found")
        };

        if (line.Amount == 0m)
        {
            baseProposal.Reason = L.T("Transaction amount is 0; matching skipped");
            return baseProposal;
        }

        var combinedText = $"{line.Reference} {line.Counterparty} {line.Description} {line.ExternalId}";
        var absAmt = Math.Abs(line.Amount);
        var side = line.Amount > 0m ? CvSide.Customer : CvSide.Vendor;
        var expectedSign = side == CvSide.Customer ? 1 : -1;

        var bankCcy = bankByCode.TryGetValue(line.BankAccountCode, out var bAcc) ? bAcc.Currency : "";

        // Filter open AR/AP entries by side, expected sign, availability, and currency compatibility
        var candidates = openCv
            .Where(e => e.Side == side
                && Math.Sign(e.Remaining) == expectedSign
                && !usedCvKeys.Contains((e.Side, e.No))
                && IsCurrencyCompatible(e.Currency, bankCcy, line.Currency, companyCurrency))
            .ToList();

        bool MatchesAmount(CvEntry e) =>
            Math.Abs(e.Remaining) == absAmt || gl.DueOn(e, line.BookingDate) == absAmt;

        // Tier 1: Exact doc / external ref match + matching amount -> score 100 (Exact)
        var exactHit = candidates
            .Where(e => MatchesDocOrExtRef(e, combinedText) && MatchesAmount(e))
            .OrderBy(e => Math.Abs((line.BookingDate - e.Date).Days))
            .ThenBy(e => e.No)
            .FirstOrDefault();

        if (exactHit != null)
        {
            usedCvKeys.Add((exactHit.Side, exactHit.No));
            var contactName = contacts.TryGetValue(exactHit.ContactId, out var c) ? c.Name : "";
            baseProposal.Confidence = MatchConfidence.Exact;
            baseProposal.Score = 100;
            baseProposal.MatchKind = side == CvSide.Customer ? "CustomerCv" : "VendorCv";
            baseProposal.SuggestedContactName = contactName;
            baseProposal.SuggestedDocNo = exactHit.DocNo;
            baseProposal.SuggestedCvEntryNo = exactHit.No;
            baseProposal.Reason = L.T("Matched by document/external reference ({0}) with the exact same amount", exactHit.DocNo);
            return baseProposal;
        }

        // Tier 2: Exact remaining amount + counterparty match -> score 90 (High)
        var highHit = candidates
            .Where(e => MatchesAmount(e)
                && contacts.TryGetValue(e.ContactId, out var c)
                && MatchesCounterparty(c, line.Counterparty, combinedText))
            .OrderBy(e => Math.Abs((line.BookingDate - e.DueDate).Days))
            .ThenBy(e => e.Date)
            .ThenBy(e => e.No)
            .FirstOrDefault();

        if (highHit != null)
        {
            usedCvKeys.Add((highHit.Side, highHit.No));
            var contactName = contacts.TryGetValue(highHit.ContactId, out var c) ? c.Name : "";
            baseProposal.Confidence = MatchConfidence.High;
            baseProposal.Score = 90;
            baseProposal.MatchKind = side == CvSide.Customer ? "CustomerCv" : "VendorCv";
            baseProposal.SuggestedContactName = contactName;
            baseProposal.SuggestedDocNo = highHit.DocNo;
            baseProposal.SuggestedCvEntryNo = highHit.No;
            baseProposal.Reason = L.T("Name ({0}) matches the open amount exactly", contactName);
            return baseProposal;
        }

        // Tier 3: Active PaymentMatchRule match (keyword / counterparty / amount range) -> score 80 (Rule)
        var matchedRule = activeRules.FirstOrDefault(r => RuleMatchesLine(r, line, combinedText));
        if (matchedRule != null)
        {
            baseProposal.Confidence = MatchConfidence.Rule;
            baseProposal.Score = 80;
            baseProposal.MatchKind = "GlRule";
            baseProposal.SuggestedAccountCode = matchedRule.TargetAccountCode;
            baseProposal.SuggestedTaxCode = matchedRule.TargetTaxCode;
            baseProposal.RuleId = matchedRule.Id;
            baseProposal.Reason = L.T("Hit automatic rule \"{0}\" (priority {1}) → account {2}", matchedRule.Name, matchedRule.Priority, matchedRule.TargetAccountCode);
            return baseProposal;
        }

        // Tier 4: Exact remaining amount alone -> score 75 (Medium)
        var amountHits = candidates
            .Where(e => MatchesAmount(e)
                && (dateToleranceDays == null || Math.Abs((line.BookingDate - e.Date).Days) <= dateToleranceDays.Value
                    || Math.Abs((line.BookingDate - e.DueDate).Days) <= dateToleranceDays.Value))
            .OrderBy(e => Math.Abs((line.BookingDate - e.DueDate).Days))
            .ThenBy(e => e.Date)
            .ThenBy(e => e.No)
            .ToList();

        if (amountHits.Count > 0)
        {
            var mediumHit = amountHits[0];
            usedCvKeys.Add((mediumHit.Side, mediumHit.No));
            var contactName = contacts.TryGetValue(mediumHit.ContactId, out var c) ? c.Name : "";
            baseProposal.Confidence = MatchConfidence.Medium;
            baseProposal.Score = 75;
            baseProposal.MatchKind = side == CvSide.Customer ? "CustomerCv" : "VendorCv";
            baseProposal.SuggestedContactName = contactName;
            baseProposal.SuggestedDocNo = mediumHit.DocNo;
            baseProposal.SuggestedCvEntryNo = mediumHit.No;
            baseProposal.Reason = amountHits.Count == 1
                ? L.T("The open amount matches uniquely ({0})", mediumHit.DocNo)
                : L.T("The open amount matches exactly ({0}, {1} candidates, recommended by nearest due date)", mediumHit.DocNo, amountHits.Count);
            return baseProposal;
        }

        return baseProposal;
    }

    static bool IsCurrencyCompatible(string entryCurrency, string bankCurrency, string lineCurrency, string companyCurrency)
    {
        if (!string.IsNullOrEmpty(bankCurrency))
            return entryCurrency.Equals(bankCurrency, StringComparison.OrdinalIgnoreCase);

        if (string.IsNullOrEmpty(entryCurrency))
            return string.IsNullOrEmpty(lineCurrency) || lineCurrency.Equals(companyCurrency, StringComparison.OrdinalIgnoreCase);

        return entryCurrency.Equals(lineCurrency, StringComparison.OrdinalIgnoreCase);
    }

    static bool MatchesDocOrExtRef(CvEntry e, string text)
    {
        if (!string.IsNullOrWhiteSpace(e.DocNo) && ContainsWholeWord(text, e.DocNo))
            return true;
        if (!string.IsNullOrWhiteSpace(e.ExtDocNo) && ContainsWholeWord(text, e.ExtDocNo))
            return true;
        return false;
    }

    static bool ContainsWholeWord(string text, string needle)
    {
        var n = needle.Trim();
        if (n.Length == 0) return false;
        var from = 0;
        while (from < text.Length)
        {
            var idx = text.IndexOf(n, from, StringComparison.OrdinalIgnoreCase);
            if (idx < 0) return false;
            var end = idx + n.Length;
            var beforeOk = idx == 0 || !char.IsLetterOrDigit(text[idx - 1]);
            var afterOk = end >= text.Length || !char.IsLetterOrDigit(text[end]);
            if (beforeOk && afterOk) return true;
            from = idx + Math.Max(1, n.Length);
        }
        return false;
    }

    static bool MatchesCounterparty(Contact contact, string lineCounterparty, string combinedText)
    {
        if (!string.IsNullOrWhiteSpace(contact.Name))
        {
            if (combinedText.Contains(contact.Name, StringComparison.OrdinalIgnoreCase))
                return true;
            if (!string.IsNullOrWhiteSpace(lineCounterparty)
                && contact.Name.Contains(lineCounterparty.Trim(), StringComparison.OrdinalIgnoreCase)
                && lineCounterparty.Trim().Length >= 2)
                return true;

            // Prefix/token match (e.g. "Acme Corp (US)" vs "ACME CORP")
            var firstPart = contact.Name.Split([' ', '\uFF08', '('], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
            if (firstPart.Length >= 4 && combinedText.Contains(firstPart, StringComparison.OrdinalIgnoreCase))
                return true;

            var nameTokens = TokenizeWords(contact.Name);
            if (nameTokens.Count > 0)
            {
                var textTokens = TokenizeWords(combinedText);
                var hits = nameTokens.Count(t => textTokens.Contains(t));
                if (hits == nameTokens.Count || (nameTokens.Count >= 2 && hits * 2 >= nameTokens.Count))
                    return true;
            }
        }

        if (!string.IsNullOrWhiteSpace(contact.SearchName)
            && combinedText.Contains(contact.SearchName, StringComparison.OrdinalIgnoreCase))
            return true;

        if (!string.IsNullOrWhiteSpace(contact.Code) && contact.Code.Length >= 3
            && ContainsWholeWord(combinedText, contact.Code))
            return true;

        return false;
    }

    static HashSet<string> TokenizeWords(string s)
    {
        var tokens = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var start = -1;
        for (var i = 0; i <= s.Length; i++)
        {
            var isAlnum = i < s.Length && char.IsLetterOrDigit(s[i]);
            if (isAlnum && start < 0) start = i;
            else if (!isAlnum && start >= 0)
            {
                var tok = s[start..i];
                if (tok.Length >= 2) tokens.Add(tok);
                start = -1;
            }
        }
        return tokens;
    }

    static bool RuleMatchesLine(PaymentMatchRule rule, ImportedStatementLine line, string combinedText)
    {
        if (!rule.Active || line.Amount == 0m) return false;

        var dirOk = rule.Direction switch
        {
            MatchDirection.Both => true,
            MatchDirection.Credit => line.Amount > 0m,
            MatchDirection.Debit => line.Amount < 0m,
            _ => false
        };
        if (!dirOk) return false;

        var absAmt = Math.Abs(line.Amount);
        if (rule.MinAmount is decimal min && absAmt < min) return false;
        if (rule.MaxAmount is decimal max && absAmt > max) return false;

        if (!string.IsNullOrWhiteSpace(rule.KeywordContains)
            && !combinedText.Contains(rule.KeywordContains.Trim(), StringComparison.OrdinalIgnoreCase))
            return false;

        if (!string.IsNullOrWhiteSpace(rule.CounterpartyContains))
        {
            var needle = rule.CounterpartyContains.Trim();
            var matchCp = line.Counterparty.Contains(needle, StringComparison.OrdinalIgnoreCase)
                || combinedText.Contains(needle, StringComparison.OrdinalIgnoreCase);
            if (!matchCp) return false;
        }

        return true;
    }

    static MatchDirection ParseDirection(string? raw) => L.Norm((raw?.Trim().ToLowerInvariant())) switch
    {
        null or "" or "both" or "any" or "Two-way" => MatchDirection.Both,
        "credit" or "inflow" or "receipt" or "crdt" or "Payment received" or ("Income" or "Revenue") or "Credit" => MatchDirection.Credit,
        "debit" or "outflow" or "payment" or "dbit" or "Payment" or "Expenditure" or "Debit" => MatchDirection.Debit,
        _ => throw new ArgumentException(L.T("Invalid direction: {0} (supported: Both / Credit / Debit)", raw))
    };

    static string FormatRuleMemo(PaymentMatchRule? rule, ImportedStatementLine line)
    {
        if (!string.IsNullOrWhiteSpace(rule?.MemoTemplate))
        {
            return rule.MemoTemplate
                .Replace("{description}", line.Description, StringComparison.OrdinalIgnoreCase)
                .Replace("{counterparty}", line.Counterparty, StringComparison.OrdinalIgnoreCase)
                .Replace("{reference}", line.Reference, StringComparison.OrdinalIgnoreCase)
                .Replace("{date}", line.BookingDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), StringComparison.OrdinalIgnoreCase)
                .Replace("{amount}", Math.Abs(line.Amount).ToString("0.##", CultureInfo.InvariantCulture), StringComparison.OrdinalIgnoreCase)
                .Trim();
        }

        if (!string.IsNullOrWhiteSpace(line.Description)) return line.Description;
        if (!string.IsNullOrWhiteSpace(rule?.Name)) return $"{rule.Name} {line.Reference}".Trim();
        return L.T("Bank auto-match posting {0}", line.Reference).Trim();
    }
}
