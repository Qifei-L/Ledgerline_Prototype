namespace Ledgerline.Prototypes.GeneralLedger;

/// Local JSON API for receivables, payables, bank and currencies. Same rules as GlApi: one lock, errors as { "error": "..." },
/// every write saves the book.
public static partial class FinanceApi
{
    static IResult Do(GlBook gl, Func<object> f)
    {
        lock (gl)
        {
            try { return Results.Ok(f()); }
            catch (ArgumentException e) { return Results.BadRequest(new { error = e.Message }); }
            catch (FormatException e) { return Results.BadRequest(new { error = e.Message }); }
        }
    }

    static IResult W(GlBook gl, Func<object> f)
    {
        lock (gl)
        {
            var r = Do(gl, f);
            GlStore.Save(gl);
            return r;
        }
    }

    static string D(DateTime d) => d.ToString("yyyy-MM-dd");
    static string? D(DateTime? d) => d?.ToString("yyyy-MM-dd");

    public static object CvOut(GlBook gl, CvEntry e) => new
    {
        entryNo = e.No, side = e.Side.Text(), postingDate = D(e.Date), documentType = e.DocType.Text(), documentNo = e.DocNo, externalDocumentNo = e.ExtDocNo,
        name = gl.M.ContactById(e.ContactId)?.Name, description = e.Description, currency = e.Currency == "" ? null : e.Currency,
        originalAmount = e.Amount, originalAmountLcy = e.AmountLcy, remainingAmount = e.Remaining, remainingAmountLcy = e.RemainingLcy,
        originalRate = e.Rate, adjustedRate = e.AdjustedRate, dueDate = D(e.DueDate), paymentTerms = e.PaymentTerms == "" ? null : e.PaymentTerms,
        pmtDiscountDate = D(e.PmtDiscDate), originalPmtDiscPossible = e.OrigPmtDiscPossible, remainingPmtDiscPossible = e.RemPmtDiscPossible,
        maxPaymentTolerance = e.MaxPaymentTolerance, open = e.Open, closedByEntryNo = e.ClosedByNo == 0 ? (int?)null : e.ClosedByNo,
        closedAtDate = D(e.ClosedAt), closedByAmount = e.ClosedByAmount, postingGroup = e.PostingGroup, account = gl.M.AccLabel(e.AccountId),
        lastReminderLevel = e.LastReminderLevel, reversed = e.Reversed, transaction = e.TransactionNo
    };

    public static object DtlOut(GlBook gl, DtlEntry x) => new
    {
        no = x.No, entryNo = x.EntryNo, entryType = x.Type.Text(), postingDate = D(x.Date), documentType = x.DocType.Text(), documentNo = x.DocNo,
        currency = x.Currency == "" ? null : x.Currency, amount = x.Amount, amountLcy = x.AmountLcy, appliedEntryNo = x.AppliedEntryNo == 0 ? (int?)null : x.AppliedEntryNo,
        application = x.ApplicationNo == 0 ? (int?)null : x.ApplicationNo, unapplied = x.Unapplied, unappliedByEntryNo = x.UnappliedByNo == 0 ? (int?)null : x.UnappliedByNo,
        account = x.OffsetAccountId == 0 ? null : gl.M.AccLabel(x.OffsetAccountId), transaction = x.TransactionNo
    };

    static object BankEntryOut(BankEntry e) => new
    {
        entryNo = e.No, bank = e.Bank, postingDate = D(e.Date), documentType = e.DocType, documentNo = e.DocNo, description = e.Description,
        currency = e.Currency == "" ? null : e.Currency, amount = e.Amount, amountLcy = e.AmountLcy, open = e.Open, statementStatus = e.StatementStatus.ToString(),
        statementNo = e.StatementNo == "" ? null : e.StatementNo, statementLineNo = e.StatementLineNo == 0 ? (int?)null : e.StatementLineNo, reversed = e.Reversed
    };

    static object RecOut(GlBook gl, BankRec r) => new
    {
        type = r.Type == BankRecType.BankRec ? "银行账户对账" : "付款对账日记账", bank = r.Bank, statementNo = r.StatementNo, statementDate = D(r.StatementDate),
        balanceLastStatement = r.BalanceLastStatement, statementEndingBalance = r.EndingBalance, totalLines = r.Lines.Sum(l => l.Amount), posted = r.Posted,
        errors = r.Posted ? [] : gl.RecErrors(r),
        lines = r.Lines.Select(l => new
        {
            lineNo = l.LineNo, date = D(l.Date), description = l.Description, amount = l.Amount, reference = l.Reference, name = l.Name,
            bankEntries = l.BankEntryNos, accountType = l.AccountType == "" ? null : l.AccountType, accountNo = l.AccountNo == "" ? null : l.AccountNo,
            appliesToEntries = l.AppliesTo, matchConfidence = l.Confidence == "" ? null : l.Confidence, matchRule = l.MatchRule == "" ? null : l.MatchRule,
            difference = gl.LineDifference(r, l)
        })
    };

    static object ReminderOut(GlBook gl, ReminderDoc r) => new
    {
        no = r.No, issuedNo = r.IssuedNo == "" ? null : r.IssuedNo, kind = r.FinCharge ? "财务费用通知单" : "催款单", customer = gl.M.ContactById(r.ContactId)?.Name,
        currency = r.Currency == "" ? null : r.Currency, postingDate = D(r.PostingDate), dueDate = D(r.DueDate), terms = r.Terms, level = r.FinCharge ? (int?)null : r.Level,
        issued = r.Issued, total = r.Total, customerEntryNo = r.EntryNo == 0 ? (int?)null : r.EntryNo,
        lines = r.Lines.Select(l => new { type = l.Type, entryNo = l.EntryNo == 0 ? (int?)null : l.EntryNo, documentNo = l.DocNo, dueDate = D(l.DueDate),
            originalAmount = l.OriginalAmount, remainingAmount = l.RemainingAmount, days = l.Days, amount = l.Amount, description = l.Description })
    };

    static object ApplnSetupOut(GlBook gl) => new
    {
        salesApplnBetweenCurrencies = GlBook.ApplnBetweenText(gl.M.SalesApplnBetweenCurrencies),
        purchApplnBetweenCurrencies = GlBook.ApplnBetweenText(gl.M.PurchApplnBetweenCurrencies),
        applnRoundingPrecision = gl.M.ApplnRoundingPrecision, emuCurrency = gl.M.LcyEmuCurrency
    };

    static object AddCurrOut(GlBook gl, AddCurrResult r) => new
    {
        currency = r.Currency, entriesFilled = r.EntriesFilled, residualEntries = r.ResidualEntries, residualTotal = r.ResidualTotal,
        trialBalance = r.Balances.Select(b => new { code = b.Code, name = b.Name, balance = b.Lcy, additionalCurrencyBalance = b.Acy })
    };

    static object PreviewOut(GlBook gl, PostingPreview p) => new
    {
        what = p.What, error = p.Error,
        glEntries = p.Entries.Select(e => new { date = D(e.Date), doc = e.DocNo, account = gl.M.AccLabel(e.AccountId), debit = e.Debit, credit = e.Credit,
            contact = gl.M.ContactById(e.ContactId)?.Name, memo = e.Memo, additionalCurrencyAmount = e.AddCurrAmount }),
        detailedEntries = p.Dtl.Select(x => DtlOut(gl, x)), ledgerEntries = p.Cv.Select(x => CvOut(gl, x)), bankEntries = p.Bank.Select(BankEntryOut),
        vatEntries = p.Vat.Select(v => new { type = v.Type.Text(), @base = v.Base, amount = v.Amount, account = gl.M.AccLabel(v.AccountId), unrealizedEntryNo = v.UnrealizedEntryNo })
    };

    static Contact Party(GlBook gl, string name, CvSide side) =>
        gl.M.Contacts.FirstOrDefault(c => c.Name == name && (side == CvSide.Customer ? c.IsCustomer : c.IsVendor))
        ?? throw new ArgumentException($"找不到{side.Text()}：{name}");

    static object PartyOut(GlBook gl, Contact c, CvSide side)
    {
        var s = gl.Stats(side, c.Id, DateTime.MaxValue.Date);
        return new
        {
            name = c.Name, currency = c.Currency == "" ? null : c.Currency, paymentTerms = c.PaymentTerms == "" ? null : c.PaymentTerms,
            reminderTerms = c.ReminderTerms == "" ? null : c.ReminderTerms, finChargeTerms = c.FinChargeTerms == "" ? null : c.FinChargeTerms,
            postingGroup = side == CvSide.Customer ? c.CustomerGroup : c.VendorGroup, creditLimitLcy = c.CreditLimit,
            applicationMethod = c.ApplyToOldest ? "核销到最早" : "手动", balanceLcy = s.Balance, openInvoices = s.OpenInvoices
        };
    }

    public static void MapFinanceApi(this WebApplication app)
    {
        var api = app.MapGroup("/api");

        // ---------- 币种 / 汇率 ----------
        api.MapGet("/currencies", (GlBook gl) => Do(gl, () => gl.M.Currencies.Select(c => new
        {
            code = c.Code, description = c.Description, decimals = c.Decimals, unrealizedGainsAccount = gl.M.Code(c.UnrealizedGainsAccId),
            realizedGainsAccount = gl.M.Code(c.RealizedGainsAccId), unrealizedLossesAccount = gl.M.Code(c.UnrealizedLossesAccId),
            realizedLossesAccount = gl.M.Code(c.RealizedLossesAccId),
            applnRoundingPrecision = c.ApplnRoundingPrecision, emuCurrency = c.EmuCurrency,
            residualGainsAccount = gl.M.Code(c.ResidualGainsAccId), residualLossesAccount = gl.M.Code(c.ResidualLossesAccId),
            rates = gl.M.ExchRates.Where(r => r.Currency == c.Code).Select(r => new { startingDate = D(r.StartingDate), rate = r.Rate, adjustmentRate = r.AdjustmentRate })
        }).ToList()));
        api.MapPut("/currencies/{code}", (GlBook gl, string code, CurrencyReq r) => W(gl, () => FinanceOps.PutCurrency(gl.M, code, r).Code));
        api.MapPut("/currencies/{code}/rates", (GlBook gl, string code, List<ExchRateReq> r) => W(gl, () =>
            FinanceOps.PutRates(gl.M, code, r).Select(x => new { startingDate = D(x.StartingDate), rate = x.Rate, adjustmentRate = x.AdjustmentRate }).ToList()));

        // ---------- 条件 / 设置 ----------
        api.MapGet("/payment-terms", (GlBook gl) => Do(gl, () => gl.M.PaymentTermsList));
        api.MapPut("/payment-terms/{code}", (GlBook gl, string code, PaymentTermsReq r) => W(gl, () => FinanceOps.PutPaymentTerms(gl.M, code, r)));
        api.MapGet("/reminder-terms", (GlBook gl) => Do(gl, () => gl.M.ReminderTermsList));
        api.MapPut("/reminder-terms/{code}", (GlBook gl, string code, ReminderTermsReq r) => W(gl, () => FinanceOps.PutReminderTerms(gl.M, code, r)));
        api.MapGet("/finance-charge-terms", (GlBook gl) => Do(gl, () => gl.M.FinChargeTermsList));
        api.MapPut("/finance-charge-terms/{code}", (GlBook gl, string code, FinChargeTermsReq r) => W(gl, () => FinanceOps.PutFinChargeTerms(gl.M, code, r)));
        api.MapPut("/setup/payment-tolerance", (GlBook gl, PaymentToleranceReq r) => W(gl, () =>
        {
            FinanceOps.SetTolerance(gl.M, r);
            return new { percent = gl.M.PaymentTolerancePct, maxAmount = gl.M.MaxPaymentTolerance };
        }));
        // 币种间核销 / 核销舍入精度 / 欧洲货币联盟货币 (Sales & Receivables, Purchases & Payables, General Ledger Setup).
        api.MapGet("/setup/currency-application", (GlBook gl) => Do(gl, () => ApplnSetupOut(gl)));
        api.MapPut("/setup/currency-application", (GlBook gl, ApplnCurrencySetupReq r) => W(gl, () => { FinanceOps.SetApplnCurrencies(gl.M, r); return ApplnSetupOut(gl); }));
        // 附加报告币种 (AddCurrency.cs): the batch 调整附加报告币种 sets it; preview = the same batch inside DryRun.
        api.MapGet("/setup/additional-reporting-currency", (GlBook gl) => Do(gl, () => new { additionalReportingCurrency = gl.Arc }));
        api.MapPost("/additional-reporting-currency/preview", (GlBook gl, AddCurrReq r) => Do(gl, () =>
        {
            object? res = null;
            var p = gl.DryRun($"调整附加报告币种 {r.Currency}", () => res = AddCurrOut(gl, gl.AdjustAddReportingCurrency(r)));
            return new { result = res, posting = PreviewOut(gl, p) };
        }));
        api.MapPost("/additional-reporting-currency", (GlBook gl, AddCurrReq r) => W(gl, () => AddCurrOut(gl, gl.AdjustAddReportingCurrency(r))));
        api.MapPut("/setup/customer-posting-groups", (GlBook gl, PartyGroupFullReq r) => W(gl, () => FinanceOps.PutGroup(gl.M, true, r)));
        api.MapPut("/setup/vendor-posting-groups", (GlBook gl, PartyGroupFullReq r) => W(gl, () => FinanceOps.PutGroup(gl.M, false, r)));
        api.MapPut("/contacts/{name}/finance", (GlBook gl, string name, PartyFinanceReq r) => W(gl, () =>
        {
            var c = gl.M.Contacts.FirstOrDefault(x => x.Name == name) ?? throw new ArgumentException($"找不到往来方：{name}");
            FinanceOps.SetFinance(gl.M, c, r);
            return PartyOut(gl, c, c.IsCustomer ? CvSide.Customer : CvSide.Vendor);
        }));

        // ---------- 客户 / 供应商 ----------
        foreach (var (side, path) in new[] { (CvSide.Customer, "customer"), (CvSide.Vendor, "vendor") })
        {
            api.MapGet($"/{path}s", (GlBook gl) => Do(gl, () => gl.M.Contacts.Where(c => side == CvSide.Customer ? c.IsCustomer : c.IsVendor).Select(c => PartyOut(gl, c, side)).ToList()));
            api.MapGet($"/{path}-ledger-entries", (GlBook gl, string? name, bool? open, DateTime? from, DateTime? to) => Do(gl, () => gl.CvOf(side)
                .Where(e => (name == null || gl.M.ContactById(e.ContactId)?.Name == name) && (open == null || e.Open == open)
                    && (from == null || e.Date >= from) && (to == null || e.Date <= to))
                .Select(e => CvOut(gl, e)).ToList()));
            api.MapGet($"/{path}-ledger-entries/{{no:int}}", (GlBook gl, int no) => Do(gl, () =>
            {
                var e = gl.Cv(side, no);
                return new
                {
                    entry = CvOut(gl, e), detailedEntries = gl.DtlOf(e).Select(x => DtlOut(gl, x)),
                    appliedEntries = gl.DtlOf(e).Where(x => x.Type == DtlType.Application && !x.Unapplied).Select(x => CvOut(gl, gl.Cv(side, x.AppliedEntryNo))).Distinct()
                };
            }));
            api.MapGet($"/detailed-{path}-ledger-entries", (GlBook gl, int? entry) => Do(gl, () =>
                gl.DtlEntries.Where(x => x.Side == side && (entry == null || x.EntryNo == entry)).Select(x => DtlOut(gl, x)).ToList()));
            api.MapPost($"/{path}-ledger-entries/{{no:int}}/unapply", (GlBook gl, int no, UnapplyReq? r) => W(gl, () =>
                new { unappliedApplication = gl.Unapply(side, no, r), entry = CvOut(gl, gl.Cv(side, no)) }));
            api.MapPost($"/{path}-ledger-entries/{{no:int}}/unapply/preview", (GlBook gl, int no, UnapplyReq? r) => Do(gl, () =>
                PreviewOut(gl, gl.DryRun($"撤销核销（分录 #{no}）", () => gl.Unapply(side, no, r)))));
            api.MapGet($"/aged-{(side == CvSide.Customer ? "receivables" : "payables")}", (GlBook gl, DateTime? asOf, int? periodDays) => Do(gl, () =>
            {
                var rows = gl.Aging(side, asOf ?? DateTime.Today, periodDays ?? 30);
                var days = periodDays ?? 30;
                return new
                {
                    asOf = D(asOf ?? DateTime.Today), periodDays = days,
                    columns = new[] { "未到期", $"1-{days} 天", $"{days + 1}-{2 * days} 天", $"{2 * days + 1}-{3 * days} 天", $"超过 {3 * days} 天" },
                    rows = rows.Select(r => new { name = r.Contact.Name, buckets = r.Buckets, totalLcy = r.Total, currency = r.Currency == "" ? null : r.Currency, totalFcy = r.TotalFcy }),
                    totals = Enumerable.Range(0, 5).Select(i => rows.Sum(r => r.Buckets[i]))
                };
            }));
            api.MapGet($"/{path}s/{{name}}/statement", (GlBook gl, string name, DateTime from, DateTime to) => Do(gl, () =>
                gl.Statements(side, Party(gl, name, side).Id, from, to).Select(s => new
                {
                    currency = s.Currency == "" ? null : s.Currency, from = D(s.From), to = D(s.To), openingBalance = s.Opening, closingBalance = s.Closing,
                    lines = s.Lines.Select(l => new { date = D(l.Date), type = l.DocType, documentNo = l.DocNo, description = l.Description, dueDate = D(l.Due), amount = l.Amount, balance = l.Balance }),
                    overdue = s.Overdue.Select(o => new { documentNo = o.Entry.DocNo, dueDate = D(o.Entry.DueDate), remaining = o.Remaining, daysOverdue = o.DaysOverdue })
                }).ToList()));
        }
        api.MapPost("/applications", (GlBook gl, ApplyReq r) => W(gl, () =>
        {
            var app = gl.PostApplication(r);
            var side = CvText.ParseSide(r.Side);
            return new { application = app, detailedEntries = gl.DtlEntries.Where(x => x.Side == side && x.ApplicationNo == app).Select(x => DtlOut(gl, x)) };
        }));
        api.MapPost("/applications/preview", (GlBook gl, ApplyReq r) => Do(gl, () => PreviewOut(gl, gl.DryRun($"核销分录 #{r.EntryNo}", () => gl.PostApplication(r)))));
        api.MapPost("/payments/preview", (GlBook gl, WhtPaymentReq r) => Do(gl, () => PreviewOut(gl, gl.DryRun($"付款 {r.Invoice}", () => gl.PostPayment(r)))));

        // ---------- 催款单 / 财务费用通知单 ----------
        api.MapGet("/reminders", (GlBook gl) => Do(gl, () => gl.Reminders.Select(r => ReminderOut(gl, r)).ToList()));
        api.MapPost("/reminders/create", (GlBook gl, CreateRemindersReq r) => W(gl, () => gl.CreateReminders(r).Select(x => ReminderOut(gl, x)).ToList()));
        api.MapGet("/finance-charge-memos", (GlBook gl) => Do(gl, () => gl.FinChargeMemos.Select(r => ReminderOut(gl, r)).ToList()));
        api.MapPost("/finance-charge-memos/create", (GlBook gl, CreateRemindersReq r) => W(gl, () => gl.CreateFinChargeMemos(r).Select(x => ReminderOut(gl, x)).ToList()));
        api.MapPost("/reminders/{no}/issue", (GlBook gl, string no, IssueReq? r) => W(gl, () => ReminderOut(gl, gl.Issue(no, r))));
        api.MapPost("/finance-charge-memos/{no}/issue", (GlBook gl, string no, IssueReq? r) => W(gl, () => ReminderOut(gl, gl.Issue(no, r))));

        // ---------- 日记账批 / 建议供应商付款 ----------
        api.MapPut("/journal-batches/{name}", (GlBook gl, string name, BatchReq r) => W(gl, () =>
        {
            var b = gl.Batch(name, create: true, template: r.Template);
            return new { name = b.Name, template = b.Template, lines = b.Lines.Count };
        }));
        api.MapPost("/journals/{batch}/suggest-vendor-payments", (GlBook gl, string batch, SuggestReq r) => W(gl, () =>
            gl.SuggestVendorPayments(batch, r).Select(l => new
            {
                lineNo = l.LineNo, date = D(l.Date), docNo = l.DocNo, vendor = l.AccNo, amount = l.Amount, currency = l.Currency == "" ? null : l.Currency,
                bank = l.BalNo, appliesToEntries = l.AppliesToEntries, description = l.Description
            }).ToList()));

        // ---------- 银行 ----------
        api.MapGet("/bank-accounts", (GlBook gl) => Do(gl, () => gl.M.BankAccounts.Select(b => new
        {
            code = b.Code, name = b.Name, bankAccountNo = b.BankAccountNo, currency = b.Currency == "" ? null : b.Currency, postingGroup = b.PostingGroup,
            account = gl.M.AccLabel(b.AccountId), balance = gl.BankBalance(b.Code), balanceLcy = gl.BankBalanceLcy(b.Code),
            lastStatementNo = b.LastStatementNo, balanceLastStatement = b.BalanceLastStatement
        }).ToList()));
        api.MapPut("/bank-accounts/{code}", (GlBook gl, string code, BankReq r) => W(gl, () => FinanceOps.PutBank(gl, code, r).Code));
        api.MapPut("/setup/bank-posting-groups", (GlBook gl, BankGroupReq r) => W(gl, () => FinanceOps.PutBankGroup(gl.M, r).Code));
        api.MapGet("/bank-ledger-entries", (GlBook gl, string? bank, bool? open) => Do(gl, () =>
            gl.BankEntries.Where(e => (bank == null || e.Bank == bank) && (open == null || e.Open == open)).Select(BankEntryOut).ToList()));
        api.MapGet("/bank-reconciliations", (GlBook gl) => Do(gl, () => gl.BankRecs.Select(r => RecOut(gl, r)).ToList()));
        api.MapPost("/bank-reconciliations", (GlBook gl, BankRecReq r) => W(gl, () => RecOut(gl, gl.NewRec(r))));
        api.MapGet("/bank-reconciliations/{bank}/{no}", (GlBook gl, string bank, string no) => Do(gl, () => RecOut(gl, gl.Rec(bank, no))));
        api.MapPut("/bank-reconciliations/{bank}/{no}", (GlBook gl, string bank, string no, BankRecReq r) => W(gl, () =>
        {
            var rec = gl.Rec(bank, no);
            if (rec.Posted) throw new ArgumentException("对账单已过账");
            if (r.StatementDate is { } sd) rec.StatementDate = sd;
            if (r.EndingBalance is { } eb) rec.EndingBalance = eb;
            return RecOut(gl, rec);
        }));
        api.MapPost("/bank-reconciliations/{bank}/{no}/import", async (GlBook gl, string bank, string no, HttpRequest req) =>
        {
            var body = await new StreamReader(req.Body).ReadToEndAsync();
            return W(gl, () => RecOut(gl, gl.ImportStatement(bank, no, body)));
        });
        api.MapPost("/bank-reconciliations/{bank}/{no}/match", (GlBook gl, string bank, string no, MatchReq? r) => W(gl, () =>
        {
            var rec = gl.Rec(bank, no);
            var n = rec.Type == BankRecType.BankRec ? gl.MatchBankRec(bank, no, r ?? new()) : gl.MatchPaymentRec(bank, no);
            return new { matched = n, reconciliation = RecOut(gl, rec) };
        }));
        api.MapPost("/bank-reconciliations/{bank}/{no}/lines/{line:int}/match", (GlBook gl, string bank, string no, int line, ManualMatchReq r) =>
            W(gl, () => { gl.MatchLine(bank, no, line, r); return RecOut(gl, gl.Rec(bank, no)); }));
        api.MapPost("/bank-reconciliations/{bank}/{no}/preview", (GlBook gl, string bank, string no) => Do(gl, () =>
            PreviewOut(gl, gl.DryRun($"过账对账单 {bank} {no}", () => gl.PostRec(bank, no)))));
        api.MapPost("/bank-reconciliations/{bank}/{no}/post", (GlBook gl, string bank, string no) => W(gl, () => RecOut(gl, gl.PostRec(bank, no))));

        // ---------- 汇率调整 ----------
        api.MapPost("/exch-rate-adjustments/preview", (GlBook gl, ExchAdjReq r) => Do(gl, () => new
        {
            lines = gl.ExchAdjLines(r).Select(l => new
            {
                accountType = l.AccountType, group = l.Group, name = l.Name, currency = l.Currency, documentNo = l.DocNo, entryNo = l.EntryNo == 0 ? (int?)null : l.EntryNo,
                remaining = l.Remaining, remainingLcy = l.RemainingLcy, rate = l.Rate, newLcy = l.NewLcy, difference = l.Diff
            }),
            posting = PreviewOut(gl, gl.PreviewExchAdj(r))
        }));
        api.MapPost("/exch-rate-adjustments", (GlBook gl, ExchAdjReq r) => W(gl, () => gl.AdjustExchRates(r)));
        api.MapGet("/exch-rate-adjustment-registers", (GlBook gl) => Do(gl, () => gl.ExchAdjRegisters));
    }
}
