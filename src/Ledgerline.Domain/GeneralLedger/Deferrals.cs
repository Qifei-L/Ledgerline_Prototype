using Ledgerline.Domain.Platform;
using Ledgerline.Domain.Reporting;

namespace Ledgerline.Domain.GeneralLedger;

// Deferrals (BC: Deferrals): income or expense is not all recognized on the posting day but recognized in monthly periods.
//   Deferral template: code, description, deferral account (sales side = prepayment, purchase side = prepaid), number of periods (months), start in the posting month or the next month.
//   The accountant picks a template on the lines of sales / purchase invoices and on the account lines of receipt / payment documents; the start date and number of periods can be changed on the line. Not picked = no deferral.
//   Posting (as BC): the document posts as it is (the line amount goes to the line's own income / expense account), and in the same write the whole deferral schedule is posted in one go:
//     posting date: the line's account -> the deferral account (the line amount moves into the deferral account);
//     each period: the deferral account -> the line's account, dated in its own month (first period = start date, later periods = the 1st of each month).
//   Each period has the same amount, with the rounding difference in the last period. It is not a task that runs once a month: the entries of future months are already recorded when the document posts,
//   so "allowed deferral posting from / to" is needed, so that entries with future dates pass the period check.
//   Reversal: when the document is reversed (PostedDocOps), its whole deferral schedule is reversed with it.
//   Deferral entries are not attached to the document's system id (DocId = 0, same document number): the document's existing reversal, credit and amount statistics all find entries by the document system id, and are not affected.

public enum DeferralStart { PostingMonth, NextMonth }

/// Deferral template.
public class DeferralTemplate
{
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string Description { get; set; } = "";
    /// Deferral account: on the sales side prepayment (liability), on the purchase side prepaid (asset).
    public int AccountId { get; set; }
    /// Number of periods (months).
    public int Periods { get; set; } = 12;
    public DeferralStart Start { get; set; }
}

/// One period of a deferral schedule: recognition date, amount (the same sign as DeferralSchedule.Amount).
public class DeferralPeriod
{
    public DateTime Date { get; set; }
    public decimal Amount { get; set; }
}

/// The deferral schedule of one line of a posted document. Amount = the amount the document recorded on the line's account (debit positive: expense positive, income negative), local currency, excluding tax.
public class DeferralSchedule
{
    public int Id { get; set; }
    /// 过账出的单据（单号、系统号）和草稿（表名、草稿号、第几行）。
    public string DocNo { get; set; } = "";
    public int DocId { get; set; }
    public string SourceTable { get; set; } = "";
    public string SourceNo { get; set; } = "";
    public int LineNo { get; set; }
    public int ContactId { get; set; }
    public string Description { get; set; } = "";
    public string TemplateCode { get; set; } = "";
    public int DeferralAccountId { get; set; }
    /// 行的收入 / 费用科目。
    public int AccountId { get; set; }
    public DateTime PostingDate { get; set; }
    public DateTime StartDate { get; set; }
    public decimal Amount { get; set; }
    public List<DeferralPeriod> Periods { get; set; } = new();
    /// 这张计划记下的总账分录号（转入递延科目的一对，加每期一对）。
    public List<int> EntryNos { get; set; } = new();
    /// 单据冲销时整张计划一起冲回。
    public bool Reversed { get; set; }

    /// 到某一天为止已经确认的金额（已冲销的计划为 0）。
    public decimal RecognizedAt(DateTime asOf) => Reversed ? 0 : Periods.Where(p => p.Date <= asOf).Sum(p => p.Amount);
}

public partial class BcMaster
{
    public List<DeferralTemplate> DeferralTemplates { get; set; } = new();
    [System.Text.Json.Serialization.JsonConverter(typeof(Ledgerline.Domain.Tables.RowTableJson))]
    public Ledgerline.Domain.Tables.IDeferralScheduleTable DeferralSchedules { get; set; } = new Ledgerline.Domain.Tables.MemDeferralScheduleTable();
    /// 科目的默认递延模板：科目系统号 → 模板代码。行上选了这个科目时带出来，会计可以改、可以清掉。
    public Dictionary<int, string> AccountDeferrals { get; set; } = new();
    /// 允许递延过账起 / 止（空 = 没设）：递延分录的日期在这个范围内就能过账，不受「允许过账起 / 止」限制；已关账的月份仍然不行。
    public DateTime? DeferralAllowFrom { get; set; }
    public DateTime? DeferralAllowTo { get; set; }

    public DeferralTemplate? DeferralTemplate(string? code) =>
        string.IsNullOrWhiteSpace(code) ? null : DeferralTemplates.FirstOrDefault(t => t.Code.Equals(code.Trim(), StringComparison.OrdinalIgnoreCase));
}

/// 递延模板保存：Start = posting（过账当月）/ next（下月）。
public record DeferralTemplateReq(string Code, string? Description, string Account, int Periods, string? Start = null);

/// 单据过账时一行要递延的：第几行、行的科目、单据记在这个科目上的金额（借方为正）、模板、行上改的开始日期和期数（空 = 按模板）。
public sealed record DeferralLine(int LineNo, int AccountId, decimal Amount, string Template, DateTime? Start, int? Periods, string Description);

public static class DeferralOps
{
    public const int MaxPeriods = 600;

    public static string Text(this DeferralStart s) => s == DeferralStart.NextMonth ? L.T("Next month") : L.T("Posting month");

    public static DeferralStart ParseStart(string? s) => L.Norm(s?.Trim().ToLowerInvariant()) switch
    {
        null or "" or "posting" or "postingmonth" or "Posting month" => DeferralStart.PostingMonth,
        "next" or "nextmonth" or "Next month" => DeferralStart.NextMonth,
        var x => throw new ArgumentException(L.T("Unknown start: {0} (posting month / next month)", x))
    };

    // ---------- 模板、科目默认模板、允许递延过账期间 ----------

    /// 新建或修改（按代码）。递延科目要是过账科目，不能是控制科目（应收、应付、银行、存货由子账过账）。
    public static DeferralTemplate PutTemplate(GlBook gl, DeferralTemplateReq r)
    {
        var m = gl.M;
        var code = r.Code?.Trim() ?? "";
        if (code == "") throw new ArgumentException(L.T("Enter a code"));
        if (string.IsNullOrWhiteSpace(r.Account)) throw new ArgumentException(L.T("Select a deferral account"));
        var acc = m.AccByCode(r.Account.Trim());
        if (gl.InfoOf(acc).Type != AccType.Posting) throw new ArgumentException(L.T("{0} is not a posting account", m.AccLabel(acc)));
        if (!gl.DirectPostingOf(acc)) throw new ArgumentException(L.T("{0} does not allow direct posting and cannot be a deferral account", m.AccLabel(acc)));
        if (r.Periods < 1 || r.Periods > MaxPeriods) throw new ArgumentException(L.T("Number of periods must be between 1 and {0}", MaxPeriods));
        var start = ParseStart(r.Start);
        var t = m.DeferralTemplate(code);
        if (t == null)
        {
            t = new DeferralTemplate { Id = m.NextId(), Code = code };
            m.DeferralTemplates.Add(t);
            m.Log(L.T("Deferral template"), code, L.T("Template"), null, code, L.T("Created"));
        }
        var desc = r.Description?.Trim() ?? "";
        if (t.Description != desc) m.Log(L.T("Deferral template"), t.Code, L.T("Description"), t.Description, desc);
        if (t.AccountId != acc) m.Log(L.T("Deferral template"), t.Code, L.T("Deferral account"), t.AccountId == 0 ? null : m.AccLabel(t.AccountId), m.AccLabel(acc));
        if (t.Periods != r.Periods) m.Log(L.T("Deferral template"), t.Code, L.T("Periods"), t.Periods.ToString(), r.Periods.ToString());
        if (t.Start != start) m.Log(L.T("Deferral template"), t.Code, L.T("Start"), t.Start.Text(), start.Text());
        (t.Description, t.AccountId, t.Periods, t.Start) = (desc, acc, r.Periods, start);
        return t;
    }

    /// 删除模板：还有未过账的单据行在用时不能删；科目上默认用它的一起清掉。已过账的递延计划不受影响。
    public static DeferralTemplate DeleteTemplate(GlBook gl, string code)
    {
        var m = gl.M;
        var t = m.DeferralTemplate(code) ?? throw new NotFoundDomainException(L.T("Deferral template not found: {0}", code));
        var used = m.InvoiceDrafts.ScanAll().Where(d => d.Status == InvoiceDraftStatus.Open && d.Lines.Any(l => l.DeferralCode == t.Code)).Select(d => d.No)
            .Concat(m.PaymentDocs.ScanAll().Where(d => d.Status == BankDocStatus.Open && d.Lines.Any(l => l.DeferralCode == t.Code)).Select(d => d.No)).ToList();
        if (used.Count > 0) throw new ArgumentException(L.T("Deferral template {0} is still used by unposted documents: {1}", t.Code, string.Join(L.T(" / "), used.Take(5))));
        foreach (var acc in m.AccountDeferrals.Where(kv => kv.Value == t.Code).Select(kv => kv.Key).ToList()) m.AccountDeferrals.Remove(acc);
        m.DeferralTemplates.Remove(t);
        m.Log(L.T("Deferral template"), t.Code, L.T("Template"), t.Code, null, L.T("Deleted"));
        return t;
    }

    /// 科目的默认递延模板（template 空 = 清掉）。
    public static void SetAccountTemplate(GlBook gl, string accountCode, string? template)
    {
        var m = gl.M;
        var acc = m.AccByCode(accountCode.Trim());
        var old = m.AccountDeferrals.GetValueOrDefault(acc);
        var t = string.IsNullOrWhiteSpace(template) ? null : m.DeferralTemplate(template) ?? throw new ArgumentException(L.T("Deferral template not found: {0}", template));
        if (t != null && gl.InfoOf(acc).Type != AccType.Posting) throw new ArgumentException(L.T("{0} is not a posting account", m.AccLabel(acc)));
        if (t != null && t.AccountId == acc) throw new ArgumentException(L.T("Account {0} is the deferral account of template {1}; it cannot use that template as its default", m.AccLabel(acc), t.Code));
        if (old == t?.Code) return;
        if (t == null) m.AccountDeferrals.Remove(acc); else m.AccountDeferrals[acc] = t.Code;
        m.Log(L.T("Account"), m.Code(acc) ?? "", L.T("Default deferral template"), old, t?.Code);
    }

    /// 允许递延过账起 / 止（都空 = 不另设，递延分录的日期按「允许过账起 / 止」查）。
    public static void SetPostingRange(GlBook gl, DateTime? from, DateTime? to)
    {
        var m = gl.M;
        (from, to) = (from?.Date, to?.Date);
        if (from is { } f && to is { } t && f > t) throw new ArgumentException(L.T("Allow deferral posting from cannot be later than to"));
        static string? D(DateTime? d) => d?.ToString("yyyy-MM-dd");
        if (m.DeferralAllowFrom != from) m.Log(L.T("General ledger setup"), L.T("Deferral"), L.T("Allow deferral posting from"), D(m.DeferralAllowFrom), D(from));
        if (m.DeferralAllowTo != to) m.Log(L.T("General ledger setup"), L.T("Deferral"), L.T("Allow deferral posting to"), D(m.DeferralAllowTo), D(to));
        (m.DeferralAllowFrom, m.DeferralAllowTo) = (from, to);
    }

    // ---------- 计划 ----------

    /// 模板给出的开始日期：过账当月 = 过账日期；下月 = 下月 1 日。
    public static DateTime StartOf(DeferralTemplate t, DateTime posting) =>
        t.Start == DeferralStart.NextMonth ? new DateTime(posting.Year, posting.Month, 1).AddMonths(1) : posting.Date;

    /// 分期：第一期在开始日期，以后每期在随后各月的 1 日；每期金额相等，尾差放最后一期。
    public static List<DeferralPeriod> Plan(DateTime start, int periods, decimal amount, int decimals)
    {
        if (periods < 1 || periods > MaxPeriods) throw new ArgumentException(L.T("Deferral periods must be between 1 and {0}", MaxPeriods));
        var list = new List<DeferralPeriod>();
        var each = Money.Round(amount / periods, decimals);
        var first = new DateTime(start.Year, start.Month, 1);
        decimal done = 0;
        for (var i = 0; i < periods; i++)
        {
            var a = i == periods - 1 ? amount - done : each;
            done += a;
            list.Add(new DeferralPeriod { Date = i == 0 ? start.Date : first.AddMonths(i), Amount = a });
        }
        return list;
    }

    /// 草稿行上填的递延（保存时查）：模板要存在，期数在范围内；没选模板时开始日期、期数一起清掉。
    public static (string? Code, DateTime? Start, int? Periods) LineChoice(BcMaster m, string? template, DateTime? start, int? periods, int lineNo)
    {
        if (string.IsNullOrWhiteSpace(template)) return (null, null, null);
        var t = m.DeferralTemplate(template) ?? throw new ArgumentException(L.T("Line {0}: deferral template not found: {1}", lineNo, template.Trim()));
        if (periods is < 1 or > MaxPeriods) throw new ArgumentException(L.T("Line {0}: deferral periods must be between 1 and {1}", lineNo, MaxPeriods));
        return (t.Code, start?.Date, periods);
    }

    // ---------- 单据行 → 要递延的行（单据过账以后，从过账出的单据行上取科目和金额） ----------

    /// 发票草稿选了递延的行。科目和金额取过账记下的：
    ///   销售发票的商品行 = 这一行记收入的科目、不含税金额（贷方）；
    ///   采购发票的科目行 = 行的科目、不含税金额；非库存商品 / 服务行 = 采购科目、不含税金额；
    ///   只有科目行的发票（费用发票 / 费用账单）= 行的科目、不含税金额。
    /// 不能递延的行（拒绝，整张不过账）：库存商品的采购行和从收货单带入的行（进存货）、附加费行（进商品成本）、全额税行（整行都是税）。
    public static List<DeferralLine> ForInvoice(GlBook gl, InvoiceDraft d, GlDoc posted)
    {
        var list = new List<DeferralLine>();
        if (d.Lines.All(l => l.DeferralCode == null)) return list;
        var m = gl.M;
        var sales = d.Side == OrderSide.Sales;
        DeferralLine Line(InvoiceDraftLine l, int acc, decimal amount)
        {
            if (acc == 0) throw new ArgumentException(L.T("Line {0} is not booked to a revenue / expense account and cannot be deferred", l.LineNo));
            if (amount == 0) throw new ArgumentException(L.T("Line {0} has no amount excluding tax (the whole line is tax, or the amount is 0) and cannot be deferred", l.LineNo));
            return new DeferralLine(l.LineNo, acc, amount, l.DeferralCode!, l.DeferralStart, l.DeferralPeriods, l.Description);
        }
        if (posted.Kind == GlKind.Journal)
        {
            // 费用发票 / 费用账单：第 i 行科目行就是过账凭证的第 i 行（最后一行是应收 / 应付）。
            var accounts = d.Lines.Where(l => l.LineType == "Account").ToList();
            for (var i = 0; i < accounts.Count && i < posted.Lines.Count; i++)
            {
                if (accounts[i].DeferralCode == null) continue;
                var g = posted.Lines[i];
                list.Add(Line(accounts[i], g.AccountId.Value, Math.Sign(g.Debit - g.Credit) * g.NetAmount));
            }
            return list;
        }
        // 销售 / 采购发票：草稿行按顺序对上过账单据的行；带批号 / 序列号的商品行过账时可能拆成几行（数量加起来等于这一行）。
        var contact = m.PostingContact(posted);
        var j = 0;
        foreach (var l in d.Lines)
        {
            var from = j;
            if (l.LineType == "Item" && l.SourceDocNo == null)
            {
                decimal q = 0;
                while (j < posted.Lines.Count && q < l.Qty && posted.Lines[j].ItemId.Value == l.ItemId) { q += Math.Abs(posted.Lines[j].Qty); j++; }
                if (j == from) j++;
            }
            else j++;
            if (l.DeferralCode == null) continue;
            var parts = posted.Lines.Skip(from).Take(j - from).ToList();
            if (parts.Count == 0) throw new ArgumentException(L.T("Line {0} does not match a posted document line and cannot be deferred", l.LineNo));
            var net = parts.Sum(p => p.NetAmount);
            if (l.LineType == "Charge") throw new ArgumentException(L.T("Line {0} is an item charge line (added to item cost) and cannot be deferred", l.LineNo));
            if (l.LineType == "Account")
            {
                if (parts[0].AccountId.Value != l.AccountId) throw new ArgumentException(L.T("Line {0} does not match a posted document line and cannot be deferred", l.LineNo));
                list.Add(Line(l, l.AccountId, net));
                continue;
            }
            if (parts.Any(p => p.ItemId.Value != l.ItemId)) throw new ArgumentException(L.T("Line {0} does not match a posted document line and cannot be deferred", l.LineNo));
            if (sales)
            {
                list.Add(Line(l, parts[0].SalesAccountId.Value, -net));
                continue;
            }
            var item = m.ItemById(l.ItemId) ?? throw new ArgumentException(L.T("Line {0}: select an item", l.LineNo));
            if (l.SourceDocNo != null) throw new ArgumentException(L.T("Line {0} was brought in from a receipt (already in inventory) and cannot be deferred", l.LineNo));
            if (item.Type == ItemType.Inventory) throw new ArgumentException(L.T("Line {0}: {1} is an inventory item (goes to inventory) and cannot be deferred", l.LineNo, item.Name));
            list.Add(Line(l, m.Purchase(item, contact).Id, net));
        }
        return list;
    }

    /// 收款单 / 付款单选了递延的科目行：第 i 行就是过账凭证的第 i 行（最后一行是银行）；金额 = 这一行记在科目上的本位币金额。
    public static List<DeferralLine> ForPayment(PaymentDoc d, GlDoc posted)
    {
        var list = new List<DeferralLine>();
        var lines = BankDocOps.LinesOf(d);
        for (var i = 0; i < lines.Count && i < posted.Lines.Count; i++)
        {
            var l = lines[i];
            if (l.DeferralCode == null) continue;
            if (l.Kind != PaymentLineKind.Account) throw new ArgumentException(L.T("Line {0}: only account lines can be deferred", l.LineNo));
            var g = posted.Lines[i];
            if (g.AccountId.Value != l.AccountId) throw new ArgumentException(L.T("Line {0} does not match a posted document line and cannot be deferred", l.LineNo));
            list.Add(new DeferralLine(l.LineNo, l.AccountId, g.Debit - g.Credit, l.DeferralCode, l.DeferralStart, l.DeferralPeriods, l.Description));
        }
        return list;
    }
}

public partial class GlBook
{
    bool InDeferralRange(DateTime d) =>
        (M.DeferralAllowFrom != null || M.DeferralAllowTo != null)
        && (M.DeferralAllowFrom is not { } f || d >= f) && (M.DeferralAllowTo is not { } t || d <= t);

    /// 递延分录的日期能不能过账：在允许过账期间内（和单据一样），或在「允许递延过账起 / 止」内；已关账的月份都不行。
    public bool DeferralDateOpen(DateTime d) => !IsMonthClosed(d) && (InRange(d) || InDeferralRange(d));

    void CheckDeferralDate(DateTime d)
    {
        if (DeferralDateOpen(d)) return;
        var ym = d.ToString("yyyy-MM");
        if (IsMonthClosed(d)) throw new PeriodClosedDomainException(L.T("Accounting period {0} is closed; the deferral entry cannot be posted on {1:yyyy-MM-dd}", ym, d), ym);
        if (M.DeferralAllowFrom == null && M.DeferralAllowTo == null)
            throw new PeriodClosedDomainException(
                L.T("The deferral entry date {0:yyyy-MM-dd} is outside the allowed posting period {1:yyyy-MM-dd} ~ {2:yyyy-MM-dd}: fill in \"Allow deferral posting from / to\" in general ledger setup", d, AllowFrom, AllowTo), ym);
        throw new PeriodClosedDomainException(
            L.T("The deferral entry date {0:yyyy-MM-dd} is outside the allowed deferral posting period {1:yyyy-MM-dd} ~ {2:yyyy-MM-dd}", d, M.DeferralAllowFrom, M.DeferralAllowTo), ym);
    }

    /// 一笔本位币金额在各平行币种里的金额（按单据过账那天的口径换算，和单据自己的行一样）；账套没有平行币种时为空。
    Dictionary<int, decimal>? DeferralParallel(GlDoc doc, decimal amount)
    {
        if (M.ParallelCurrencies.Count == 0) return null;
        var map = new Dictionary<int, decimal>();
        foreach (var p in M.ParallelCurrencies)
            map[p.Slot] = Translate(p, "", amount, amount, TranslationDate(p, doc, doc.Date), ParRateOf(doc, p)).Amount;
        return map;
    }

    /// 一对递延分录：debit 科目借、credit 科目贷同一金额（amount 为负时方向反过来），在打开的过账批次里。返回两条分录号。
    int[] DeferralPair(GlDoc doc, DateTime date, int toAcc, int fromAcc, decimal amount, Dictionary<int, decimal>? par, string memo, string? dept, string? project)
    {
        GlEntry Entry(int acc, decimal dmc, Dictionary<int, decimal>? p) => new()
        {
            No = Entries.Count + 1, Date = date, DocNo = doc.No, AccountId = AccountId.From(acc),
            Debit = dmc > 0 ? dmc : 0, Credit = dmc < 0 ? -dmc : 0, ContactId = doc.ContactId, Memo = memo, Source = L.T("Deferral"),
            RegisterNo = _reg!.No, TransactionNo = _txn, Dept = dept, Project = project, SourceCode = _reg.SourceCode, ReasonCode = doc.ReasonCode,
            AmountFcy = dmc, Parallel = Clean(p)
        };
        Entries.Add(Entry(toAcc, amount, par));
        Entries.Add(Entry(fromAcc, -amount, Neg(par)));
        return [Entries.Count - 1, Entries.Count];
    }

    /// 单据过账以后，把它选了递延的行的整张递延计划一次过完（一个过账批次）：
    /// 过账日期把行金额从行的科目转进递延科目，再每期从递延科目转回行的科目，日期在各自的月份。
    /// 在调用方的同一次写入里（Atomic / 预览）：这里失败，单据也不过账。
    internal void PostDeferrals(GlDoc doc, string table, string sourceNo, List<DeferralLine> lines)
    {
        if (lines.Count == 0) return;
        var decimals = M.Company.AmountDecimals;
        // 单据自己记在各行科目上的分录：递延分录跟它用同一个部门 / 项目。
        var own = Entries.OfDoc(doc.Id).Where(e => e.DocNo == doc.No).ToList();
        var taken = new HashSet<int>();
        var plans = new List<(DeferralLine Line, DeferralTemplate T, DateTime Start, List<DeferralPeriod> Periods)>();
        foreach (var l in lines)
        {
            var t = M.DeferralTemplate(l.Template) ?? throw new ArgumentException(L.T("Line {0}: deferral template not found: {1}", l.LineNo, l.Template));
            if (t.AccountId == l.AccountId) throw new ArgumentException(L.T("Line {0}: the account is the deferral account of template {1} and cannot be deferred", l.LineNo, t.Code));
            CheckPostable(t.AccountId);
            CheckPostable(l.AccountId);
            var start = l.Start?.Date ?? DeferralOps.StartOf(t, doc.Date);
            if (start < doc.Date) throw new ArgumentException(L.T("Line {0}: deferral start date {1:yyyy-MM-dd} cannot be earlier than the posting date {2:yyyy-MM-dd}", l.LineNo, start, doc.Date));
            var periods = DeferralOps.Plan(start, l.Periods ?? t.Periods, l.Amount, decimals);
            foreach (var p in periods) CheckDeferralDate(p.Date);
            plans.Add((l, t, start, periods));
        }
        Open(L.T("Deferral {0}", doc.No), "DEFERRAL");
        foreach (var (l, t, start, periods) in plans)
        {
            var src = own.FirstOrDefault(e => e.AccountId.Value == l.AccountId && e.Debit - e.Credit == l.Amount && taken.Add(e.No));
            var (dept, project) = src != null ? (src.Dept, src.Project) : (doc.Dept, doc.Project);
            var what = string.IsNullOrWhiteSpace(l.Description) ? L.T("{0} line {1}", doc.No, l.LineNo) : l.Description;
            var s = new DeferralSchedule
            {
                Id = M.NextId(), DocNo = doc.No, DocId = doc.Id, SourceTable = table, SourceNo = sourceNo, LineNo = l.LineNo,
                ContactId = doc.ContactId, Description = l.Description, TemplateCode = t.Code, DeferralAccountId = t.AccountId, AccountId = l.AccountId,
                PostingDate = doc.Date, StartDate = start, Amount = l.Amount, Periods = periods
            };
            // 平行币种：总额按单据的口径换算一次，再和本位币一样平均分到各期（尾差放最后一期），递延科目在每个币种里都正好转完。
            var par = DeferralParallel(doc, l.Amount);
            var parPeriods = par == null ? null : M.ParallelCurrencies.ToDictionary(p => p.Slot,
                p => DeferralOps.Plan(start, periods.Count, par.GetValueOrDefault(p.Slot), p.Decimals));
            s.EntryNos.AddRange(DeferralPair(doc, doc.Date, t.AccountId, l.AccountId, l.Amount, par, L.T("Transfer to deferral {0}", what), dept, project));
            for (var i = 0; i < periods.Count; i++)
            {
                var pp = parPeriods?.ToDictionary(kv => kv.Key, kv => kv.Value[i].Amount);
                s.EntryNos.AddRange(DeferralPair(doc, periods[i].Date, l.AccountId, t.AccountId, periods[i].Amount, pp,
                    L.T("Deferral recognition {0}/{1} {2}", i + 1, periods.Count, what), dept, project));
            }
            M.DeferralSchedules.Add(s);
            // 递延计划不在账本按长度截回的那些表里：过账失败或只是预览时，由这里拿掉。
            OnUndo(() => M.DeferralSchedules.Remove(s));
        }
        Close();
    }

    /// 单据冲销时：它还没冲销的递延计划整张冲回（每条递延分录记一条反方向的）。日期和原分录相同，各月的收入 / 费用正好冲平；
    /// 原分录的日期已经不能过账（月份关账了、不在允许期间内）的，记在冲销日期。没有递延计划 = 什么也不做。
    internal void ReverseDeferrals(GlDoc doc, DateTime date, string? reason)
    {
        var list = M.DeferralSchedules.ActiveOfDoc(doc.Id, doc.No).ToList();
        if (list.Count == 0) return;
        var es = list.SelectMany(s => s.EntryNos).Select(n => Entries.Find(n)!).ToList();
        foreach (var acc in es.Select(x => x.AccountId.Value).Distinct()) CheckPostable(acc);
        if (es.Any(x => !DeferralDateOpen(x.Date))) CheckDeferralDate(date);
        var reg = Open(L.T("Reverse deferral {0}", doc.No), "DEFERRAL");
        foreach (var x in es)
        {
            Entries.Add(new GlEntry
            {
                No = Entries.Count + 1, Date = DeferralDateOpen(x.Date) ? x.Date : date, DocNo = x.DocNo, AccountId = x.AccountId,
                Debit = x.Credit, Credit = x.Debit, ContactId = x.ContactId, Memo = L.T("Reverse {0}", x.Memo), Source = L.T("Reverse entry #{0}", x.No),
                RegisterNo = reg.No, TransactionNo = _txn, Dept = x.Dept, Project = x.Project, ReversalOfNo = x.No, Reversed = true,
                SourceCode = reg.SourceCode, ReasonCode = reason ?? x.ReasonCode, AmountFcy = -x.AmountFcy, Parallel = Neg(x.Parallel)
            });
            Touch(x);
            x.Reversed = true;
            x.ReversedByNo = Entries.Count;
        }
        Close();
        foreach (var s in list)
        {
            Touch(s);
            s.Reversed = true;
        }
    }
}
