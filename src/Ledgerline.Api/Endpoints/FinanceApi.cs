using Ledgerline.Api;
using Ledgerline.Application.BcConfig;
using Ledgerline.Application.Platform;
using Ledgerline.Domain.Approval;
using Ledgerline.Domain.Platform;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
namespace Ledgerline.Prototypes.GeneralLedger;

/// Local JSON API for receivables, payables, bank and currencies.
public static partial class FinanceApi
{
    static IResult Do(HttpContext http, string perm, Func<GlBook, object?> f) => ApiExecutor.Read(http, perm, f);
    static IResult W(HttpContext http, string perm, Func<GlBook, PostingApprovalCheck?> approval, Func<GlBook, object?> f) =>
        ApiExecutor.Write(http, perm, ApprovalRequirement.Check(approval), f);
    static IResult WExempt(HttpContext http, string perm, string reason, Func<GlBook, object?> f) =>
        ApiExecutor.Write(http, perm, ApprovalRequirement.Exempt(reason), f);

    static bool IsCustomerSide(string? side) =>
        string.Equals(side, "customer", StringComparison.OrdinalIgnoreCase) || side == "客户";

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

    static object BankEntryOut(GlBook gl, BankEntry e) => new
    {
        entryNo = e.No, bankAccountId = e.BankAccountId, bank = gl.BankCodeOf(e), postingDate = D(e.Date), documentType = e.DocType, documentNo = e.DocNo, description = e.Description,
        currency = e.Currency == "" ? null : e.Currency, amount = e.Amount, amountLcy = e.AmountLcy, open = e.Open, statementStatus = e.StatementStatus.ToString(),
        statementNo = e.StatementNo == "" ? null : e.StatementNo, statementLineNo = e.StatementLineNo == 0 ? (int?)null : e.StatementLineNo, reversed = e.Reversed
    };

    static object RecOut(GlBook gl, BankRec r) => new
    {
        type = r.Type == BankRecType.BankRec ? "银行账户对账" : "付款对账", bankAccountId = r.BankAccountId, bank = gl.BankCodeOf(r), statementNo = r.StatementNo, statementDate = D(r.StatementDate),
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

    static object PreviewOut(GlBook gl, PostingPreview p) => new
    {
        what = p.What, error = p.Error,
        glEntries = p.Entries.Select(e => new { date = D(e.Date), doc = e.DocNo, account = gl.M.AccLabel(e.AccountId), debit = e.Debit, credit = e.Credit,
            contact = gl.M.ContactById(e.ContactId)?.Name, memo = e.Memo }),
        detailedEntries = p.Dtl.Select(x => DtlOut(gl, x)), ledgerEntries = p.Cv.Select(x => CvOut(gl, x)), bankEntries = p.Bank.Select(e => BankEntryOut(gl, e)),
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
            id = c.Id, code = c.Code, name = c.Name, currency = c.Currency == "" ? null : c.Currency, paymentTerms = c.PaymentTerms == "" ? null : c.PaymentTerms,
            reminderTerms = c.ReminderTerms == "" ? null : c.ReminderTerms, finChargeTerms = c.FinChargeTerms == "" ? null : c.FinChargeTerms,
            postingGroup = side == CvSide.Customer ? c.CustomerGroup : c.VendorGroup, creditLimitLcy = c.CreditLimit,
            applicationMethod = c.ApplyToOldest ? "核销到最早" : "手动", balanceLcy = s.Balance, openInvoices = s.OpenInvoices
        };
    }

    public static void MapFinanceApi(this WebApplication app)
    {
        var api = app.MapGroup("/api");

        // ---------- 币种 / 汇率 ----------
        api.MapGet("/currencies", (HttpContext http) => Do(http, Permissions.SettingsRead, gl => gl.M.Currencies.Select(c => new
        {
            id = c.Id, code = c.Code, description = c.Description, decimals = c.Decimals, unrealizedGainsAccount = gl.M.Code(c.UnrealizedGainsAccId),
            realizedGainsAccount = gl.M.Code(c.RealizedGainsAccId), unrealizedLossesAccount = gl.M.Code(c.UnrealizedLossesAccId),
            realizedLossesAccount = gl.M.Code(c.RealizedLossesAccId),
            rates = gl.M.ExchRates.Where(r => r.Currency == c.Code).Select(r => new { startingDate = D(r.StartingDate), rate = r.Rate, adjustmentRate = r.AdjustmentRate })
        }).ToList()));
        api.MapPut("/currencies/{code}", (HttpContext http, string code, CurrencyReq r) => WExempt(http, Permissions.SettingsManage, "主数据维护", gl => FinanceOps.PutCurrency(gl.M, code, r).Code));
        api.MapPut("/currencies/{code}/rates", (HttpContext http, string code, List<ExchRateReq> r) => WExempt(http, Permissions.SettingsManage, "设置变更", gl =>
            FinanceOps.PutRates(gl.M, code, r).Select(x => new { startingDate = D(x.StartingDate), rate = x.Rate, adjustmentRate = x.AdjustmentRate }).ToList()));

        // ---------- 平行币种 ----------
        static object ParallelOut(GlBook gl, ParallelCurrency p) => new
        {
            slot = p.Slot, currency = p.Currency, decimals = p.Decimals, source = p.Source.Text(), date = p.Date.Text(),
            roundingGainAccount = gl.M.Code(p.RoundingGainAccountId), roundingLossAccount = gl.M.Code(p.RoundingLossAccountId)
        };
        api.MapGet("/parallel-currencies", (HttpContext http) => Do(http, Permissions.SettingsRead, gl => gl.M.ParallelCurrencies.Select(p => ParallelOut(gl, p)).ToList()));
        // Adding one gives the whole history its amounts in it (translated, rounding lines, closings): it cannot be taken out again.
        api.MapPost("/parallel-currencies", (HttpContext http, ParallelCurrencyReq r) => WExempt(http, Permissions.SettingsManage, "设置变更", gl =>
            ParallelOut(gl, gl.AddParallelCurrency(r))));
        api.MapGet("/parallel-currencies/{currency}/trial-balance", (HttpContext http, string currency, DateTime? from, DateTime? to) => Do(http, Permissions.ReportsRead, gl =>
        {
            var p = gl.ParallelOf(currency.ToUpperInvariant());
            var t = to ?? gl.WorkDate;
            var f = from ?? new DateTime(t.Year, 1, 1);
            var rows = gl.ParallelTrialBalance(p.Slot, f, t);
            return new
            {
                currency = p.Currency, from = D(f), to = D(t), rows,
                total = new { opening = rows.Sum(x => x.Opening), debit = rows.Sum(x => x.Debit), credit = rows.Sum(x => x.Credit), closing = rows.Sum(x => x.Closing) }
            };
        }));

        // ---------- 条件 / 设置 ----------
        api.MapGet("/payment-terms", (HttpContext http) => Do(http, Permissions.SettingsRead, gl => gl.M.PaymentTermsList));
        api.MapPut("/payment-terms/{code}", (HttpContext http, string code, PaymentTermsReq r) => WExempt(http, Permissions.SettingsManage, "设置变更", gl => FinanceOps.PutPaymentTerms(gl.M, code, r)));
        api.MapGet("/reminder-terms", (HttpContext http) => Do(http, Permissions.SettingsRead, gl => gl.M.ReminderTermsList));
        api.MapPut("/reminder-terms/{code}", (HttpContext http, string code, ReminderTermsReq r) => WExempt(http, Permissions.SettingsManage, "设置变更", gl => FinanceOps.PutReminderTerms(gl.M, code, r)));
        api.MapGet("/finance-charge-terms", (HttpContext http) => Do(http, Permissions.SettingsRead, gl => gl.M.FinChargeTermsList));
        api.MapPut("/finance-charge-terms/{code}", (HttpContext http, string code, FinChargeTermsReq r) => WExempt(http, Permissions.SettingsManage, "设置变更", gl => FinanceOps.PutFinChargeTerms(gl.M, code, r)));
        api.MapPut("/setup/payment-tolerance", (HttpContext http, PaymentToleranceReq r) => WExempt(http, Permissions.SettingsManage, "设置变更", gl =>
        {
            FinanceOps.SetTolerance(gl.M, r);
            return new { percent = gl.M.PaymentTolerancePct, maxAmount = gl.M.MaxPaymentTolerance };
        }));
        api.MapPut("/setup/customer-posting-groups", (HttpContext http, PartyGroupFullReq r) => WExempt(http, Permissions.SettingsManage, "设置变更", gl => FinanceOps.PutGroup(gl.M, true, r)));
        api.MapPut("/setup/vendor-posting-groups", (HttpContext http, PartyGroupFullReq r) => WExempt(http, Permissions.SettingsManage, "设置变更", gl => FinanceOps.PutGroup(gl.M, false, r)));
        api.MapPut("/contacts/{name}/finance", (HttpContext http, string name, PartyFinanceReq r) => WExempt(http, Permissions.SettingsManage, "主数据维护", gl =>
        {
            var c = gl.M.Contacts.FirstOrDefault(x => x.Name == name) ?? throw new ArgumentException($"找不到往来方：{name}");
            FinanceOps.SetFinance(gl.M, c, r);
            return PartyOut(gl, c, c.IsCustomer ? CvSide.Customer : CvSide.Vendor);
        }));

        // ---------- 客户 / 供应商 ----------
        foreach (var (side, path) in new[] { (CvSide.Customer, "customer"), (CvSide.Vendor, "vendor") })
        {
            var readPerm = side == CvSide.Customer ? Permissions.ArRead : Permissions.ApRead;
            var applyPerm = side == CvSide.Customer ? Permissions.ArApply : Permissions.ApApply;
            api.MapGet($"/{path}s", (HttpContext http) => Do(http, readPerm, gl => gl.M.Contacts.Where(c => side == CvSide.Customer ? c.IsCustomer : c.IsVendor).Select(c => PartyOut(gl, c, side)).ToList()));
            api.MapGet($"/{path}-ledger-entries", (HttpContext http, string? name, bool? open, DateTime? from, DateTime? to) => Do(http, readPerm, gl => gl.CvOf(side)
                .Where(e => (name == null || gl.M.ContactById(e.ContactId)?.Name == name) && (open == null || e.Open == open)
                    && (from == null || e.Date >= from) && (to == null || e.Date <= to))
                .Select(e => CvOut(gl, e)).ToList()));
            api.MapGet($"/{path}-ledger-entries/{{no:int}}", (HttpContext http, int no) => Do(http, readPerm, gl =>
            {
                var e = gl.Cv(side, no);
                return new
                {
                    entry = CvOut(gl, e), detailedEntries = gl.DtlOf(e).Select(x => DtlOut(gl, x)),
                    appliedEntries = gl.DtlOf(e).Where(x => x.Type == DtlType.Application && !x.Unapplied).Select(x => CvOut(gl, gl.Cv(side, x.AppliedEntryNo))).Distinct()
                };
            }));
            api.MapGet($"/detailed-{path}-ledger-entries", (HttpContext http, int? entry) => Do(http, readPerm, gl =>
                gl.DtlEntries.Where(x => x.Side == side && (entry == null || x.EntryNo == entry)).Select(x => DtlOut(gl, x)).ToList()));
            api.MapPost($"/{path}-ledger-entries/{{no:int}}/unapply", (HttpContext http, int no, UnapplyReq? r) => WExempt(http, applyPerm, "核销/对账", gl =>
                new { unappliedApplication = gl.Unapply(side, no, r), entry = CvOut(gl, gl.Cv(side, no)) }));
            api.MapPost($"/{path}-ledger-entries/{{no:int}}/unapply/preview", (HttpContext http, int no, UnapplyReq? r) => Do(http, readPerm, gl =>
                PreviewOut(gl, gl.DryRun($"撤销核销（分录 #{no}）", () => gl.Unapply(side, no, r)))));
            api.MapGet($"/aged-{(side == CvSide.Customer ? "receivables" : "payables")}", (HttpContext http, DateTime? asOf, int? periodDays) => Do(http, readPerm, gl =>
            {
                var asOfDate = asOf ?? gl.Today();
                var rows = gl.Aging(side, asOfDate, periodDays ?? 30);
                var days = periodDays ?? 30;
                return new
                {
                    asOf = D(asOfDate), periodDays = days,
                    columns = new[] { "未到期", $"1-{days} 天", $"{days + 1}-{2 * days} 天", $"{2 * days + 1}-{3 * days} 天", $"超过 {3 * days} 天" },
                    rows = rows.Select(r => new { name = r.Contact.Name, buckets = r.Buckets, totalLcy = r.Total, currency = r.Currency == "" ? null : r.Currency, totalFcy = r.TotalFcy }),
                    totals = Enumerable.Range(0, 5).Select(i => rows.Sum(r => r.Buckets[i]))
                };
            }));
            api.MapGet($"/{path}s/{{name}}/statement", (HttpContext http, string name, DateTime from, DateTime to) => Do(http, readPerm, gl =>
                gl.Statements(side, Party(gl, name, side).Id, from, to).Select(s => new
                {
                    currency = s.Currency == "" ? null : s.Currency, from = D(s.From), to = D(s.To), openingBalance = s.Opening, closingBalance = s.Closing,
                    lines = s.Lines.Select(l => new { date = D(l.Date), type = l.DocType, documentNo = l.DocNo, description = l.Description, dueDate = D(l.Due), amount = l.Amount, balance = l.Balance }),
                    overdue = s.Overdue.Select(o => new { documentNo = o.Entry.DocNo, dueDate = D(o.Entry.DueDate), remaining = o.Remaining, daysOverdue = o.DaysOverdue })
                }).ToList()));
        }
        // 信用额度检查: the customer's balance + an amount about to be invoiced (LCY) against the card's credit limit, and the overdue
        // balance on the date (default today). warn = Sales Setup 信用额度提醒 applies (show it, posting goes on); block = 超信用额度禁止过账
        // will refuse the posting; overdueWarn = 逾期余额提醒 applies.
        api.MapGet("/customers/{name}/credit-check", (HttpContext http, string name, decimal? amount, DateTime? date) => Do(http, Permissions.ArRead, gl =>
        {
            var r = BcConfigService.CreditCheck(gl, Party(gl, name, CvSide.Customer), amount ?? 0m, (date ?? DateTime.Today).Date);
            return new
            {
                customer = r.Customer, creditLimitLcy = r.CreditLimit == 0 ? (decimal?)null : r.CreditLimit, balanceLcy = r.Balance, amountLcy = r.Amount,
                totalLcy = r.Total, overLimit = r.Over, warn = r.Warn, block = r.Block, overdueLcy = r.Overdue, overdueWarn = r.OverdueWarn
            };
        }));
        // 缺货检查: an item's stock at a warehouse against a quantity about to be sold; warn = Sales Setup 缺货提醒 applies.
        api.MapGet("/items/{name}/stock-check", (HttpContext http, string name, decimal? qty, string? location) => Do(http, Permissions.ArRead, gl =>
        {
            var item = GlOps.FindItem(gl.M, name);
            var loc = gl.M.RequireLocationId(location, "缺货检查");
            var onHand = gl.OnHand(item.Id, loc.Value);
            var short_ = item.Type == ItemType.Inventory && onHand < (qty ?? 0m);
            return new
            {
                item = item.Name, location = gl.M.LocName(loc.Value), onHand, qty = qty ?? 0m,
                shortQty = short_ ? (qty ?? 0m) - onHand : 0m, warn = short_ && gl.M.SalesSetup.StockoutWarning,
                blockedByNegativeStock = short_ && gl.M.InvSetup.PreventNegativeInventory
            };
        }));
        api.MapPost("/applications", (HttpContext http, ApplyReq r) => WExempt(http, IsCustomerSide(r.Side) ? Permissions.ArApply : Permissions.ApApply, "核销/对账", gl =>
        {
            var app = gl.PostApplication(r);
            var side = CvText.ParseSide(r.Side);
            return new { application = app, detailedEntries = gl.DtlEntries.Where(x => x.Side == side && x.ApplicationNo == app).Select(x => DtlOut(gl, x)) };
        }));
        api.MapPost("/applications/preview", (HttpContext http, ApplyReq r) => Do(http, IsCustomerSide(r.Side) ? Permissions.ArRead : Permissions.ApRead, gl =>
            PreviewOut(gl, gl.DryRun($"核销分录 #{r.EntryNo}", () => gl.PostApplication(r)))));
        api.MapPost("/payments/preview", (HttpContext http, WhtPaymentReq r) => Do(http, Permissions.GlRead, gl => PreviewOut(gl, gl.DryRun($"付款 {r.Invoice}", () => gl.PostPayment(r)))));

        // ---------- 催款单 / 财务费用通知单 ----------
        api.MapGet("/reminders", (HttpContext http) => Do(http, Permissions.ArRead, gl => gl.Reminders.Select(r => ReminderOut(gl, r)).ToList()));
        api.MapPost("/reminders/create", (HttpContext http, CreateRemindersReq r) => WExempt(http, Permissions.ArApply, "催款与计息", gl => gl.CreateReminders(r).Select(x => ReminderOut(gl, x)).ToList()));
        api.MapGet("/finance-charge-memos", (HttpContext http) => Do(http, Permissions.ArRead, gl => gl.FinChargeMemos.Select(r => ReminderOut(gl, r)).ToList()));
        api.MapPost("/finance-charge-memos/create", (HttpContext http, CreateRemindersReq r) => WExempt(http, Permissions.ArApply, "催款与计息", gl => gl.CreateFinChargeMemos(r).Select(x => ReminderOut(gl, x)).ToList()));
        api.MapPost("/reminders/{no}/issue", (HttpContext http, string no, IssueReq? r) => WExempt(http, Permissions.ArApply, "催款与计息", gl => ReminderOut(gl, gl.Issue(no, r))));
        api.MapPost("/finance-charge-memos/{no}/issue", (HttpContext http, string no, IssueReq? r) => WExempt(http, Permissions.ArApply, "催款与计息", gl => ReminderOut(gl, gl.Issue(no, r))));

        // ---------- 直接收付款单 / 费用账单 ----------
        api.MapPost("/payments/direct", (HttpContext http, DirectPaymentReq r) => W(http,
            IsCustomerSide(r.Side) ? Permissions.ArWrite : Permissions.ApWrite,
            gl => new PostingApprovalCheck(
                ApprovalDocType.DirectPayment,
                r.DocNo ?? r.Description ?? "",
                r.Amount,
                string.IsNullOrWhiteSpace(r.CurrencyCode) ? gl.M.Company.Currency : r.CurrencyCode),
            gl =>
            {
                var d = gl.PostDirectPayment(r);
                return new { id = d.Id, no = d.No, date = D(d.Date), register = d.RegisterNo };
            }));
        api.MapPost("/payments/direct/preview", (HttpContext http, DirectPaymentReq r) => Do(http, IsCustomerSide(r.Side) ? Permissions.ArRead : Permissions.ApRead, gl =>
            PreviewOut(gl, gl.DryRun($"收付款单 {r.Contact}", () => gl.PostDirectPayment(r)))));
        api.MapPost("/bills/direct", (HttpContext http, DirectBillReq r) => W(http,
            IsCustomerSide(r.Side) ? Permissions.ArWrite : Permissions.ApWrite,
            gl => new PostingApprovalCheck(
                IsCustomerSide(r.Side) ? ApprovalDocType.SalesInvoice : ApprovalDocType.VendorBill,
                r.DocNo ?? r.ExternalDocNo ?? r.Description ?? "",
                r.Amount,
                string.IsNullOrWhiteSpace(r.CurrencyCode) ? gl.M.Company.Currency : r.CurrencyCode),
            gl =>
            {
                var d = gl.PostDirectBill(r);
                return new { id = d.Id, no = d.No, date = D(d.Date), register = d.RegisterNo };
            }));

        // ---------- 银行 ----------
        api.MapGet("/bank-accounts", (HttpContext http) => Do(http, Permissions.BankRead, gl => gl.M.BankAccounts.Select(b => new
        {
            id = b.Id, code = b.Code, name = b.Name, bankAccountNo = b.BankAccountNo, currency = b.Currency == "" ? null : b.Currency, postingGroup = b.PostingGroup,
            account = gl.M.AccLabel(b.AccountId), balance = gl.BankBalance(b.Id), balanceLcy = gl.BankBalanceLcy(b.Id),
            lastStatementNo = b.LastStatementNo, balanceLastStatement = b.BalanceLastStatement
        }).ToList()));
        api.MapPut("/bank-accounts/{code}", (HttpContext http, string code, BankReq r) => WExempt(http, Permissions.BankWrite, "主数据维护", gl => { var b = FinanceOps.PutBank(gl, code, r); return new { id = b.Id, code = b.Code, name = b.Name }; }));
        api.MapPut("/bank-accounts/{id:int}/code", (HttpContext http, int id, RenameCodeReq r) => WExempt(http, Permissions.BankWrite, "主数据维护", gl => { var b = FinanceOps.RenameBankCode(gl, id, r.Code); return new { id = b.Id, code = b.Code, name = b.Name }; }));
        api.MapPut("/setup/bank-posting-groups", (HttpContext http, BankGroupReq r) => WExempt(http, Permissions.BankWrite, "设置变更", gl => FinanceOps.PutBankGroup(gl.M, r).Code));
        api.MapGet("/bank-ledger-entries", (HttpContext http, string? bank, bool? open) => Do(http, Permissions.BankRead, gl =>
        {
            var bankId = bank == null ? (int?)null : gl.Bank(bank).Id;
            return gl.BankEntries.Where(e => (bankId == null || e.BankAccountId == bankId) && (open == null || e.Open == open)).Select(e => BankEntryOut(gl, e)).ToList();
        }));
        api.MapGet("/bank-reconciliations", (HttpContext http) => Do(http, Permissions.BankRead, gl => gl.BankRecs.Select(r => RecOut(gl, r)).ToList()));
        api.MapPost("/bank-reconciliations", (HttpContext http, BankRecReq r) => WExempt(http, Permissions.BankReconcile, "核销/对账", gl => RecOut(gl, gl.NewRec(r))));
        api.MapGet("/bank-reconciliations/{bank}/{no}", (HttpContext http, string bank, string no) => Do(http, Permissions.BankRead, gl => RecOut(gl, gl.Rec(bank, no))));
        api.MapPut("/bank-reconciliations/{bank}/{no}", (HttpContext http, string bank, string no, BankRecReq r) => WExempt(http, Permissions.BankReconcile, "核销/对账", gl =>
        {
            var rec = gl.Rec(bank, no);
            if (rec.Posted) throw new ArgumentException("对账单已过账");
            if (r.StatementDate is { } sd) rec.StatementDate = sd;
            if (r.EndingBalance is { } eb) rec.EndingBalance = eb;
            return RecOut(gl, rec);
        }));
        api.MapPost("/bank-reconciliations/{bank}/{no}/import", async (HttpContext http, string bank, string no) =>
        {
            var body = await new StreamReader(http.Request.Body).ReadToEndAsync();
            return WExempt(http, Permissions.BankReconcile, "核销/对账", gl => RecOut(gl, gl.ImportStatement(bank, no, body)));
        });
        api.MapPost("/bank-reconciliations/{bank}/{no}/match", (HttpContext http, string bank, string no, MatchReq? r) => WExempt(http, Permissions.BankReconcile, "核销/对账", gl =>
        {
            var rec = gl.Rec(bank, no);
            var n = rec.Type == BankRecType.BankRec ? gl.MatchBankRec(bank, no, r ?? new()) : gl.MatchPaymentRec(bank, no);
            return new { matched = n, reconciliation = RecOut(gl, rec) };
        }));
        api.MapPost("/bank-reconciliations/{bank}/{no}/lines/{line:int}/match", (HttpContext http, string bank, string no, int line, ManualMatchReq r) =>
            WExempt(http, Permissions.BankReconcile, "核销/对账", gl => { gl.MatchLine(bank, no, line, r); return RecOut(gl, gl.Rec(bank, no)); }));
        api.MapPost("/bank-reconciliations/{bank}/{no}/preview", (HttpContext http, string bank, string no) => Do(http, Permissions.BankRead, gl =>
            PreviewOut(gl, gl.DryRun($"过账对账单 {bank} {no}", () => gl.PostRec(bank, no)))));
        api.MapPost("/bank-reconciliations/{bank}/{no}/post", (HttpContext http, string bank, string no) => WExempt(http, Permissions.BankReconcile, "核销/对账", gl => RecOut(gl, gl.PostRec(bank, no))));

        // ---------- 汇率调整 ----------
        api.MapPost("/exch-rate-adjustments/preview", (HttpContext http, ExchAdjReq r) => Do(http, Permissions.SettingsRead, gl => new
        {
            lines = gl.ExchAdjLinesAll(r).Select(l => new
            {
                valuedIn = l.Slot == 0 ? gl.M.Company.Currency : gl.ParallelOf(l.Slot).Currency,
                accountType = l.AccountType, group = l.Group, name = l.Name, currency = l.Currency, documentNo = l.DocNo, entryNo = l.EntryNo == 0 ? (int?)null : l.EntryNo,
                remaining = l.Remaining, remainingLcy = l.RemainingLcy, rate = l.Rate, newLcy = l.NewLcy, difference = l.Diff
            }),
            posting = PreviewOut(gl, gl.PreviewExchAdj(r))
        }));
        api.MapPost("/exch-rate-adjustments", (HttpContext http, ExchAdjReq r) => WExempt(http, Permissions.SettingsManage, "期末汇兑调整", gl => gl.AdjustExchRates(r)));
        api.MapGet("/exch-rate-adjustment-registers", (HttpContext http) => Do(http, Permissions.SettingsRead, gl => gl.ExchAdjRegisters));
    }
}
