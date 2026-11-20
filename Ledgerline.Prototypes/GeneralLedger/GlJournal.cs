namespace Ledgerline.Prototypes.GeneralLedger;

public enum JnlAccType { GL, Customer, Vendor, Bank }

public static class JnlAccTypeText
{
    public static string Text(this JnlAccType t) => t switch
    {
        JnlAccType.GL => "总账科目", JnlAccType.Customer => "客户", JnlAccType.Vendor => "供应商", _ => "银行"
    };

    public static JnlAccType Parse(string? s) => s switch
    {
        null or "" or "gl" or "总账科目" => JnlAccType.GL,
        "customer" or "客户" => JnlAccType.Customer,
        "vendor" or "供应商" => JnlAccType.Vendor,
        "bank" or "银行" => JnlAccType.Bank,
        _ => throw new ArgumentException($"科目类型看不懂：{s}（gl / customer / vendor / bank）")
    };
}

/// 银行账户: a bank account card that posts to a G/L account.
public class BankAccount
{
    public string Code { get; set; } = "";
    public int AccountId { get; set; }
}

/// One unposted line in a general journal batch.
public class JournalLine
{
    public int LineNo { get; set; }
    public DateTime Date { get; set; }
    /// 凭证类型: "", 付款, 发票, 退款, 贷项.
    public string DocType { get; set; } = "";
    public string DocNo { get; set; } = "";
    public string? ExtDocNo { get; set; }
    public JnlAccType AccType { get; set; }
    public string AccNo { get; set; } = "";
    public string Description { get; set; } = "";
    /// + debit, − credit.
    public decimal Amount { get; set; }
    public JnlAccType? BalType { get; set; }
    public string? BalNo { get; set; }
    public string? Dept { get; set; }
    public string? Project { get; set; }
    public string? ReasonCode { get; set; }
    /// 过账类型 and VAT groups: the amount includes VAT, which posting splits off (G/L account lines only).
    public VatEntryType? GenPostingType { get; set; }
    public string? VatBus { get; set; }
    public string? VatProd { get; set; }

    public bool HasBal => !string.IsNullOrEmpty(BalNo);
}

/// 一般日记账批 (General Journal Batch) of the template "一般", with its own number series.
public class JournalBatch
{
    public string Name { get; set; } = "";
    public string Prefix { get; set; } = "GJ";
    public int LastNo { get; set; }
    public int LastLineNo { get; set; }
    public List<JournalLine> Lines { get; set; } = new();
}

/// A posted journal line, kept as history (已过账日记账).
public class PostedJournalLine : JournalLine
{
    public string Batch { get; set; } = "";
    public int RegisterNo { get; set; }
}

public record JournalLineReq(DateTime Date, string? DocType = null, string? DocNo = null, string? ExtDocNo = null,
    string? AccountType = null, string AccountNo = "", string? Description = null, decimal Amount = 0,
    string? BalAccountType = null, string? BalAccountNo = null, string? Dept = null, string? Project = null, string? ReasonCode = null,
    string? GenPostingType = null, string? VatBusPostingGroup = null, string? VatProdPostingGroup = null);

public partial class GlBook
{
    public const string JournalTemplate = "一般";
    public List<JournalBatch> Batches { get; } = new();
    public List<PostedJournalLine> PostedJournals { get; } = new();

    public JournalBatch Batch(string name, bool create = false)
    {
        var b = Batches.FirstOrDefault(x => x.Name == name);
        if (b == null)
        {
            if (!create) throw new ArgumentException($"没有日记账批：{name}");
            Batches.Add(b = new JournalBatch { Name = name, Prefix = "GJ" });
        }
        return b;
    }

    /// Next number from the shared "GJ" series (all batches share it, as a BC number series can).
    string NextJournalNo()
    {
        var used = Batches.Select(b => b.LastNo).DefaultIfEmpty(0).Max();
        foreach (var b in Batches) b.LastNo = used + 1;
        return $"GJ{used + 1:00000}";
    }

    /// Add a line. Without a document no.: keep the previous line's number while that document is still unbalanced, else the next number.
    public JournalLine AddJournalLine(string batch, JournalLineReq r)
    {
        var b = Batch(batch, create: true);
        var l = new JournalLine
        {
            LineNo = (b.LastLineNo += 10000), Date = r.Date, DocType = r.DocType ?? "", ExtDocNo = r.ExtDocNo,
            AccType = JnlAccTypeText.Parse(r.AccountType), AccNo = r.AccountNo, Description = r.Description ?? "", Amount = r.Amount,
            BalType = r.BalAccountNo == null ? null : JnlAccTypeText.Parse(r.BalAccountType), BalNo = r.BalAccountNo,
            Dept = r.Dept, Project = r.Project, ReasonCode = r.ReasonCode,
            GenPostingType = VatText.ParsePostingType(r.GenPostingType), VatBus = r.VatBusPostingGroup, VatProd = r.VatProdPostingGroup
        };
        if (r.ReasonCode != null && M.ReasonCodes.All(x => x.Code != r.ReasonCode)) throw new ArgumentException($"找不到原因代码：{r.ReasonCode}");
        if (l.GenPostingType != null)
        {
            if (l.AccType != JnlAccType.GL) throw new ArgumentException("只有总账科目行能带过账类型和增值税组");
            M.VatRow(l.VatBus ?? "", l.VatProd ?? "");
        }
        Resolve(l.AccType, l.AccNo); // fail early on an unknown account
        if (l.HasBal) Resolve(l.BalType!.Value, l.BalNo!);
        if (!string.IsNullOrWhiteSpace(r.DocNo)) l.DocNo = r.DocNo;
        else
        {
            var last = b.Lines.LastOrDefault();
            l.DocNo = last != null && Unbalanced(b.Lines.Where(x => x.DocNo == last.DocNo && x.Date == last.Date)) != 0 ? last.DocNo : NextJournalNo();
        }
        b.Lines.Add(l);
        return l;
    }

    public void DeleteJournalLine(string batch, int lineNo)
    {
        var b = Batch(batch);
        if (b.Lines.RemoveAll(l => l.LineNo == lineNo) == 0) throw new ArgumentException($"日记账批 {batch} 没有行 {lineNo}");
    }

    /// Lines with a balancing account balance themselves; the rest must add up to zero.
    public static decimal Unbalanced(IEnumerable<JournalLine> lines) => lines.Where(l => !l.HasBal).Sum(l => l.Amount);

    /// The account a journal line posts to, and the contact it concerns (customer / vendor).
    (Cell Acc, int ContactId) Resolve(JnlAccType t, string no)
    {
        switch (t)
        {
            case JnlAccType.GL:
                var id = M.AccByCode(no);
                if (InfoOf(id).Type != AccType.Posting) throw new ArgumentException($"{no} 不是过账科目");
                return (new Cell(id, $"总账科目 {no}"), 0);
            case JnlAccType.Customer:
                var c = M.Contacts.FirstOrDefault(x => x.Name == no && x.IsCustomer) ?? throw new ArgumentException($"找不到客户：{no}");
                return (M.Receivables(c), c.Id);
            case JnlAccType.Vendor:
                var v = M.Contacts.FirstOrDefault(x => x.Name == no && x.IsVendor) ?? throw new ArgumentException($"找不到供应商：{no}");
                return (M.Payables(v), v.Id);
            default:
                var bank = M.BankAccounts.FirstOrDefault(x => x.Code == no) ?? throw new ArgumentException($"找不到银行账户：{no}");
                return (new Cell(bank.AccountId, $"银行账户 {bank.Code}"), 0);
        }
    }

    /// Everything that would stop posting, in BC's words.
    public List<string> JournalErrors(JournalBatch b)
    {
        var errors = new List<string>();
        if (b.Lines.Count == 0) errors.Add("日记账批是空的");
        foreach (var g in b.Lines.GroupBy(l => (l.DocNo, l.Date)))
        {
            var diff = Unbalanced(g);
            if (diff != 0) errors.Add($"单据 {g.Key.DocNo} 在 {g.Key.Date:yyyy-MM-dd} 借贷不平，差额 {diff:N2}");
        }
        foreach (var d in b.Lines.Select(l => l.Date).Distinct())
            if (!InRange(d)) errors.Add($"过账日期 {d:yyyy-MM-dd} 不在允许过账期间 {AllowFrom:yyyy-MM-dd} ~ {AllowTo:yyyy-MM-dd}");
        foreach (var d in b.Lines.Where(l => l.GenPostingType != null).Select(l => l.Date).Distinct())
            try { CheckVatPeriod(d); } catch (ArgumentException e) { errors.Add(e.Message); }
        return errors;
    }

    /// The G/L entries the batch would create (numbers not assigned). Throws if it can't post.
    public List<GlEntry> PreviewJournal(string batch)
    {
        var b = Batch(batch);
        var preview = new List<GlEntry>();
        _vatDrafts.Clear();
        foreach (var g in b.Lines.GroupBy(l => (l.DocNo, l.Date)))
            foreach (var l in g)
            {
                var (acc, cid) = Resolve(l.AccType, l.AccNo);
                if (l.GenPostingType is { } pt)
                {
                    // Amount including VAT: base to the line's account, VAT to the VAT accounts (BC splits it at posting).
                    var v = M.VatRow(l.VatBus ?? "", l.VatProd ?? "");
                    var (gls, vats) = SplitJournalVat(acc, l.Amount, pt, v, l.Description);
                    var first = true;
                    foreach (var (a, amt, memo) in gls)
                    {
                        var e = Draft(l, a, cid, amt, memo);
                        if (first) { e.GenPostingType = pt; e.VatBus = v.VatBus; e.VatProd = v.VatProd; e.VatAmount = vats.Sum(x => x.Type == pt ? x.Amount + x.NonDeductible : 0); _vatDrafts[e] = vats; first = false; }
                        preview.Add(e);
                    }
                }
                else preview.Add(Draft(l, acc, cid, l.Amount, l.Description));
                if (l.HasBal)
                {
                    var (bal, bcid) = Resolve(l.BalType!.Value, l.BalNo!);
                    preview.Add(Draft(l, bal, bcid, -l.Amount, l.Description));
                }
            }
        return preview;

        static GlEntry Draft(JournalLine l, Cell acc, int contact, decimal dmc, string memo) => new()
        {
            Date = l.Date, DocNo = l.DocNo, AccountId = acc.Id, Debit = dmc > 0 ? dmc : 0, Credit = dmc < 0 ? -dmc : 0,
            ContactId = contact, Memo = memo, Source = acc.Source, Dept = l.Dept, Project = l.Project,
            SourceCode = "GENJNL", ReasonCode = l.ReasonCode
        };
    }

    /// VAT entries to write for a previewed journal line (keyed by its first G/L draft).
    readonly Dictionary<GlEntry, List<VatDraft>> _vatDrafts = new(ReferenceEqualityComparer.Instance);

    /// Post the batch: one register for the batch, one transaction per document; then the batch is emptied.
    public GlRegister PostJournal(string batch)
    {
        var b = Batch(batch);
        if (JournalErrors(b) is { Count: > 0 } errs) throw new ArgumentException(string.Join("；", errs));
        var drafts = PreviewJournal(batch);
        var reg = Open($"过账日记账 {JournalTemplate}/{batch}", "GENJNL");
        foreach (var g in b.Lines.GroupBy(l => (l.DocNo, l.Date)))
        {
            var d = new GlDoc
            {
                Id = _id++, Kind = GlKind.Journal, No = g.Key.DocNo, Date = g.Key.Date, Posted = true, RegisterNo = reg.No,
                Origin = $"一般日记账 {JournalTemplate}/{batch}",
                ContactId = drafts.FirstOrDefault(x => x.DocNo == g.Key.DocNo && x.Date == g.Key.Date && x.ContactId != 0)?.ContactId ?? 0
            };
            NewTransaction();
            foreach (var e in drafts.Where(x => x.DocNo == g.Key.DocNo && x.Date == g.Key.Date))
            {
                d.Lines.Add(new GlLine { AccountId = e.AccountId, Debit = e.Debit, Credit = e.Credit, Memo = e.Memo, Dept = e.Dept, Project = e.Project, ReasonCode = e.ReasonCode });
                var line = d.Lines[^1];
                var before = Entries.Count;
                Gl(d, d.Date, new Cell(e.AccountId, e.Source), e.Debit - e.Credit, e.Memo, 0, 0, line);
                if (Entries.Count > before)
                {
                    var posted = Entries[^1];
                    posted.ContactId = e.ContactId;
                    posted.GenPostingType = e.GenPostingType; posted.VatBus = e.VatBus; posted.VatProd = e.VatProd; posted.VatAmount = e.VatAmount;
                }
                if (_vatDrafts.TryGetValue(e, out var vats))
                {
                    var docType = b.Lines.FirstOrDefault(x => x.DocNo == d.No && x.Date == d.Date)?.DocType is { Length: > 0 } t ? t : "日记账";
                    foreach (var v in vats) AddVatEntry(d, docType, v);
                }
            }
            Docs.Add(d);
        }
        foreach (var l in b.Lines)
            PostedJournals.Add(new PostedJournalLine
            {
                Batch = batch, RegisterNo = reg.No, LineNo = l.LineNo, Date = l.Date, DocType = l.DocType, DocNo = l.DocNo, ExtDocNo = l.ExtDocNo,
                AccType = l.AccType, AccNo = l.AccNo, Description = l.Description, Amount = l.Amount, BalType = l.BalType, BalNo = l.BalNo,
                Dept = l.Dept, Project = l.Project, ReasonCode = l.ReasonCode, GenPostingType = l.GenPostingType, VatBus = l.VatBus, VatProd = l.VatProd
            });
        b.Lines.Clear();
        Close();
        return reg;
    }
}
