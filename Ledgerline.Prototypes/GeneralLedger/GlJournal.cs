namespace Ledgerline.Prototypes.GeneralLedger;

public enum JnlAccType { GL, Customer, Vendor, Bank }

public static class JnlAccTypeText
{
    public static string Text(this JnlAccType t) => t switch
    {
        JnlAccType.GL => "总账科目", JnlAccType.Customer => "客户", JnlAccType.Vendor => "供应商", _ => "银行账户"
    };

    public static JnlAccType Parse(string? s) => s switch
    {
        null or "" or "gl" or "总账科目" => JnlAccType.GL,
        "customer" or "客户" => JnlAccType.Customer,
        "vendor" or "供应商" => JnlAccType.Vendor,
        "bank" or "银行" or "银行账户" => JnlAccType.Bank,
        _ => throw new ArgumentException($"科目类型看不懂：{s}（gl / customer / vendor / bank）")
    };
}

/// 银行账户 (Bank Account card): posts to the G/L account of its 银行账户过账组; a foreign-currency bank keeps its ledger in that currency.
public class BankAccount
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    /// 银行账号 (Bank Account No.).
    public string BankAccountNo { get; set; } = "";
    /// 币种: blank = LCY.
    public string Currency { get; set; } = "";
    /// 银行账户过账组 (Bank Acc. Posting Group); AccountId is its G/L account.
    public string PostingGroup { get; set; } = "";
    public int AccountId { get; set; }
    /// 上次对账单号 / 上次对账单余额 (Last Statement No., Balance Last Statement).
    public string LastStatementNo { get; set; } = "";
    public decimal BalanceLastStatement { get; set; }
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
    /// 币种 (blank = LCY): the amount is in this currency; the G/L gets it at the posting date's rate.
    public string Currency { get; set; } = "";
    /// 核销到单据号 / 核销到分录 (Applies-to Doc. No., Applies-to ID: the marked entries).
    public string? AppliesToDocNo { get; set; }
    public List<int> AppliesToEntries { get; set; } = new();
    /// 到期日 for an invoice line (blank = from the customer's / vendor's payment terms).
    public DateTime? DueDate { get; set; }

    public bool HasBal => !string.IsNullOrEmpty(BalNo);
}

/// 一般日记账批 (General Journal Batch), with its number series.
public class JournalBatch
{
    public string Name { get; set; } = "";
    /// 日记账模板: 一般 / 收款 / 付款 / 采购 / 销售 (General, Cash Receipts, Payments, Purchases, Sales).
    public string Template { get; set; } = "一般";
    /// 编号规则 (No. Series): new lines' document numbers, checked at posting; null = a book saved before series (set on load).
    public string? NoSeries { get; set; }
    /// 过账编号规则 (Posting No. Series): blank = documents post with their own numbers; else they are renumbered from it at posting.
    public string PostingNoSeries { get; set; } = "";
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
    string? GenPostingType = null, string? VatBusPostingGroup = null, string? VatProdPostingGroup = null,
    string? CurrencyCode = null, string? AppliesToDocNo = null, List<int>? AppliesToEntries = null, DateTime? DueDate = null);

public partial class GlBook
{
    public const string JournalTemplate = "一般";
    public List<JournalBatch> Batches { get; } = new();
    public List<PostedJournalLine> PostedJournals { get; } = new();

    public static readonly string[] Templates = ["一般", "收款", "付款", "采购", "销售"];

    static string SourceOf(string t) => t switch
    {
        "收款" => "CASHRECJNL", "付款" => "PAYMENTJNL", "采购" => "PURCHJNL", "销售" => "SALESJNL", _ => "GENJNL"
    };

    public JournalBatch Batch(string name, bool create = false, string? template = null)
    {
        var b = Batches.FirstOrDefault(x => x.Name == name);
        if (b == null)
        {
            if (!create) throw new ArgumentException($"没有日记账批：{name}");
            var t = template ?? "一般";
            if (!Templates.Contains(t)) throw new ArgumentException($"日记账模板看不懂：{t}（{string.Join(" / ", Templates)}）");
            // BC: a new batch takes its template's No. Series.
            Batches.Add(b = new JournalBatch { Name = name, Template = t, NoSeries = M.NoSetup.GetValueOrDefault(NoSeriesSetup.TemplateKey(t)) ?? "" });
        }
        else if (template != null && template != b.Template) throw new ArgumentException($"日记账批 {name} 属于模板 {b.Template}");
        return b;
    }

    /// A new line's document no. (BC Gen. Journal Line SetUpNewLine): the first line of a batch peeks at the batch's series (the
    /// number is taken only at posting); after that the line before's number while its document is unbalanced, else that number + 1.
    public string NewLineDocNo(JournalBatch b, JournalLine? prev, DateTime date)
    {
        if (prev == null) return b.NoSeries is { Length: > 0 } s ? M.PeekNo(s, date) : "";
        if (Unbalanced(b.Lines.Where(x => x.DocNo == prev.DocNo && x.Date == prev.Date)) != 0) return prev.DocNo;
        return prev.DocNo.Any(char.IsDigit) ? IncStr(prev.DocNo) : prev.DocNo;
    }

    /// Posting's number check (BC Gen. Jnl.-Post Batch): with a 编号规则, each document in turn must carry the series' next number,
    /// which it then takes; another number needs 手工编号. With a 过账编号规则 the documents are renumbered from it (CheckDocumentNo).
    void ApplyJournalNoSeries(JournalBatch b)
    {
        if (b.NoSeries is { Length: > 0 } ns)
        {
            string? last = null;
            foreach (var l in b.Lines)
            {
                if (l.DocNo == last) continue;
                last = l.DocNo;
                if (l.DocNo == M.PeekNo(ns, l.Date)) TakeNo(ns, l.Date);
                else M.TestManual(ns, l.DocNo, l.Date);
            }
        }
        if (b.PostingNoSeries is { Length: > 0 } ps)
        {
            string? lastOld = null, lastNew = null;
            foreach (var l in b.Lines)
            {
                if (l.DocNo != lastOld) (lastOld, lastNew) = (l.DocNo, TakeNo(ps, l.Date));
                RenameJournalDoc(l, lastNew!);
            }
        }
    }

    /// A line's document no. changes; the entries it marked (Applies-to ID = its document no.) follow it.
    void RenameJournalDoc(JournalLine l, string no)
    {
        if (l.DocNo == no) return;
        var side = l.AccType == JnlAccType.Vendor ? CvSide.Vendor : CvSide.Customer;
        foreach (var e in CvOf(side).Where(e => l.AppliesToEntries.Contains(e.No) && e.AppliesToId == l.DocNo)) { Touch(e); e.AppliesToId = no; }
        Touch(l);
        l.DocNo = no;
    }

    /// 重新编号单据编号 (BC Gen. Journal Line RenumberDocumentNo): the batch's documents, in document no. order, get the series' numbers
    /// from its next one (not taken: posting takes them), so posting finds no gap. Returns how many lines changed.
    public int RenumberJournalDocs(JournalBatch b) => Atomic(() =>
    {
        if (b.NoSeries is not { Length: > 0 } ns) throw new ArgumentException($"日记账批 {b.Name} 的「编号规则」必须有值才能重新编号（BC：No. Series must have a value in Gen. Journal Batch）");
        var n = 0;
        string? no = null, prevOld = null;
        DateTime? prevDate = null;
        foreach (var l in b.Lines.Select((l, i) => (l, i)).OrderBy(x => x.l.DocNo, StringComparer.Ordinal).ThenBy(x => x.i).Select(x => x.l).ToList())
        {
            no = no == null ? M.PeekNo(ns, l.Date) : l.DocNo != prevOld || l.Date != prevDate ? IncStr(no) : no;
            (prevOld, prevDate) = (l.DocNo, l.Date);
            if (l.DocNo != no) { RenameJournalDoc(l, no); n++; }
        }
        return n;
    });

    /// Add a line. Without a document no.: keep the previous line's number while that document is still unbalanced, else the next number.
    public JournalLine AddJournalLine(string batch, JournalLineReq r)
    {
        var b = Batch(batch, create: true);
        var l = new JournalLine
        {
            LineNo = (b.LastLineNo += 10000), Date = r.Date, DocType = CvText.DocTypeText(r.DocType), ExtDocNo = r.ExtDocNo,
            AccType = JnlAccTypeText.Parse(r.AccountType), AccNo = r.AccountNo, Description = r.Description ?? "", Amount = r.Amount,
            BalType = r.BalAccountNo == null ? null : JnlAccTypeText.Parse(r.BalAccountType), BalNo = r.BalAccountNo,
            Dept = r.Dept, Project = r.Project, ReasonCode = r.ReasonCode,
            GenPostingType = VatText.ParsePostingType(r.GenPostingType), VatBus = r.VatBusPostingGroup, VatProd = r.VatProdPostingGroup,
            Currency = r.CurrencyCode ?? "", AppliesToDocNo = r.AppliesToDocNo, AppliesToEntries = r.AppliesToEntries ?? [], DueDate = r.DueDate
        };
        if (l.Currency != "")
        {
            Cur(l.Currency);
            if (l.GenPostingType != null) throw new ArgumentException("外币行不能带过账类型和增值税组（只在本位币日记账里拆增值税）");
        }
        // A customer / vendor line without a currency takes the card's.
        if (r.CurrencyCode == null && l.AccType is JnlAccType.Customer or JnlAccType.Vendor)
            l.Currency = M.Contacts.FirstOrDefault(x => x.Name == l.AccNo)?.Currency ?? "";
        if (r.ReasonCode != null && M.ReasonCodes.All(x => x.Code != r.ReasonCode)) throw new ArgumentException($"找不到原因代码：{r.ReasonCode}");
        if (l.GenPostingType != null)
        {
            if (l.AccType != JnlAccType.GL) throw new ArgumentException("只有总账科目行能带过账类型和增值税组");
            M.VatRow(l.VatBus ?? "", l.VatProd ?? "");
        }
        Resolve(l.AccType, l.AccNo); // fail early on an unknown account
        if (l.HasBal) Resolve(l.BalType!.Value, l.BalNo!);
        if (!string.IsNullOrWhiteSpace(r.DocNo)) l.DocNo = r.DocNo;
        else l.DocNo = NewLineDocNo(b, b.Lines.LastOrDefault(), l.Date);
        b.Lines.Add(l);
        return l;
    }

    public void DeleteJournalLine(string batch, int lineNo)
    {
        var b = Batch(batch);
        if (b.Lines.RemoveAll(l => l.LineNo == lineNo) == 0) throw new ArgumentException($"日记账批 {batch} 没有行 {lineNo}");
    }

    /// Lines with a balancing account balance themselves; the rest must add up to zero in LCY (BC: Balance (LCY) per document no. and
    /// posting date), each line at its currency's rate on its posting date, so a USD line and a CNY line can balance each other.
    /// A line whose currency has no rate that day counts at its amount (posting will refuse it anyway).
    public decimal Unbalanced(IEnumerable<JournalLine> lines) => lines.Where(l => !l.HasBal).Sum(LineLcy);

    decimal LineLcy(JournalLine l)
    {
        if (l.Currency == "") return l.Amount;
        try { return ToLcy(l.Amount, RateAt(l.Currency, l.Date)); } catch (ArgumentException) { return l.Amount; }
    }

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
            // A payment line without a balancing account keeps its WHT back from the other lines (WhtJournal.cs).
            decimal wht = 0;
            try { wht = WhtUnbalanced(g); } catch (ArgumentException e) { errors.Add(e.Message); }
            var diff = Unbalanced(g) - wht;
            if (diff != 0) errors.Add($"单据 {g.Key.DocNo} 在 {g.Key.Date:yyyy-MM-dd} 借贷不平，差额（本位币）{diff:N2}");
        }
        foreach (var d in b.Lines.Select(l => l.Date).Distinct())
            if (!InRange(d)) errors.Add($"过账日期 {d:yyyy-MM-dd} 不在允许过账期间 {AllowFrom:yyyy-MM-dd} ~ {AllowTo:yyyy-MM-dd}");
        foreach (var d in b.Lines.Where(l => l.GenPostingType != null).Select(l => l.Date).Distinct())
            try { CheckVatPeriod(d); } catch (ArgumentException e) { errors.Add(e.Message); }
        return errors;
    }

    /// What a draft G/L entry came from: its journal line, whether it is the balancing account, and its amount in the line's currency.
    record DraftInfo(JournalLine Line, bool Bal, JnlAccType Type, string No, decimal Amount);
    readonly Dictionary<GlEntry, DraftInfo> _draftInfo = new(ReferenceEqualityComparer.Instance);

    /// The G/L entries the batch would create (numbers not assigned), in LCY. Throws if it can't post.
    public List<GlEntry> PreviewJournal(string batch)
    {
        var b = Batch(batch);
        var preview = new List<GlEntry>();
        _vatDrafts.Clear();
        _draftInfo.Clear();
        var src = SourceOf(b.Template);
        foreach (var g in b.Lines.GroupBy(l => (l.DocNo, l.Date)))
            foreach (var l in g)
            {
                var rate = RateAt(l.Currency, l.Date);
                var lcy = ToLcy(l.Amount, rate);
                CheckCurrency(l.AccType, l.AccNo, l.Currency);
                var (acc, cid) = Resolve(l.AccType, l.AccNo);
                if (l.GenPostingType is { } pt)
                {
                    // Amount including VAT: base to the line's account, VAT to the VAT accounts (BC splits it at posting).
                    var v = M.VatRow(l.VatBus ?? "", l.VatProd ?? "");
                    var (gls, vats) = SplitJournalVat(acc, l.Amount, pt, v, l.Description);
                    var first = true;
                    foreach (var (a, amt, memo) in gls)
                    {
                        var e = Draft(l, a, cid, amt, memo, src);
                        if (first) { e.GenPostingType = pt; e.VatBus = v.VatBus; e.VatProd = v.VatProd; e.VatAmount = vats.Sum(x => x.Type == pt ? x.Amount + x.NonDeductible : 0); _vatDrafts[e] = vats; first = false; }
                        preview.Add(e);
                    }
                }
                else
                {
                    var e = Draft(l, acc, cid, lcy, l.Description, src);
                    _draftInfo[e] = new DraftInfo(l, false, l.AccType, l.AccNo, l.Amount);
                    preview.Add(e);
                }
                if (l.HasBal)
                {
                    CheckCurrency(l.BalType!.Value, l.BalNo!, l.Currency);
                    var (bal, bcid) = Resolve(l.BalType!.Value, l.BalNo!);
                    var e = Draft(l, bal, bcid, -lcy, l.Description, src);
                    _draftInfo[e] = new DraftInfo(l, true, l.BalType.Value, l.BalNo!, -l.Amount);
                    preview.Add(e);
                }
            }
        AddWhtDrafts(b, preview, src);   // 预扣税 on payments applied to invoices (WhtJournal.cs)
        return preview;

        static GlEntry Draft(JournalLine l, Cell acc, int contact, decimal dmc, string memo, string src) => new()
        {
            Date = l.Date, DocNo = l.DocNo, AccountId = acc.Id, Debit = dmc > 0 ? dmc : 0, Credit = dmc < 0 ? -dmc : 0,
            ContactId = contact, Memo = memo, Source = acc.Source, Dept = l.Dept, Project = l.Project,
            SourceCode = src, ReasonCode = l.ReasonCode
        };
    }

    /// A foreign-currency line: a bank account must be in that currency or in LCY; G/L accounts take the LCY amount.
    void CheckCurrency(JnlAccType t, string no, string currency)
    {
        if (t != JnlAccType.Bank) return;
        var b = Bank(no);
        if (b.Currency != "" && b.Currency != currency) throw new ArgumentException($"银行账户 {b.Code} 是 {b.Currency} 户，日记账行是 {Show(currency)}");
    }

    /// VAT entries to write for a previewed journal line (keyed by its first G/L draft).
    readonly Dictionary<GlEntry, List<VatDraft>> _vatDrafts = new(ReferenceEqualityComparer.Instance);

    /// Post the batch: one register for the batch, one transaction per document; customer / vendor lines write their ledger entries
    /// and apply (applies-to doc. no., applies-to entries, or apply-to-oldest); bank lines write bank ledger entries. Then the batch is emptied.
    public GlRegister PostJournal(string batch) => Atomic(() =>
    {
        var b = Batch(batch);
        if (JournalErrors(b) is { Count: > 0 } errs) throw new ArgumentException(string.Join("；", errs));
        var saved = b.Lines.ToList();
        OnUndo(() => { b.Lines.Clear(); b.Lines.AddRange(saved); });
        ApplyJournalNoSeries(b);
        var drafts = PreviewJournal(batch);
        var info = new Dictionary<GlEntry, DraftInfo>(_draftInfo, ReferenceEqualityComparer.Instance);
        var src = SourceOf(b.Template);
        var reg = Open($"过账日记账 {b.Template}/{batch}", src);
        foreach (var g in b.Lines.GroupBy(l => (l.DocNo, l.Date)))
        {
            var d = new GlDoc
            {
                Id = _id++, Kind = GlKind.Journal, No = g.Key.DocNo, Date = g.Key.Date, Posted = true, RegisterNo = reg.No,
                Origin = $"{b.Template}日记账 {b.Template}/{batch}",
                ContactId = drafts.FirstOrDefault(x => x.DocNo == g.Key.DocNo && x.Date == g.Key.Date && x.ContactId != 0)?.ContactId ?? 0
            };
            Docs.Add(d);
            NewTransaction();
            var parties = new List<(CvEntry E, JournalLine L)>();
            foreach (var e in drafts.Where(x => x.DocNo == g.Key.DocNo && x.Date == g.Key.Date))
            {
                d.Lines.Add(new GlLine { AccountId = e.AccountId, Debit = e.Debit, Credit = e.Credit, Memo = e.Memo, Dept = e.Dept, Project = e.Project, ReasonCode = e.ReasonCode });
                var line = d.Lines[^1];
                var before = Entries.Count;
                info.TryGetValue(e, out var di);
                (line.AccType, line.AccNo) = di != null ? (di.Type, di.No) : (JnlAccType.GL, M.Code(e.AccountId));
                if (di is { Type: JnlAccType.Bank })
                {
                    var bank = Bank(di.No);
                    _bankCtx = (bank.Code, bank.Currency == "" ? e.Debit - e.Credit : di.Amount, CvText.DocTypeText(di.Line.DocType));
                    line.BankCode = bank.Code; line.BankAmount = _bankCtx.Value.Amount;
                }
                Gl(d, d.Date, new Cell(e.AccountId, e.Source), e.Debit - e.Credit, e.Memo, 0, 0, line);
                _bankCtx = null;
                if (Entries.Count > before)
                {
                    var posted = Entries[^1];
                    posted.ContactId = e.ContactId;
                    posted.GenPostingType = e.GenPostingType; posted.VatBus = e.VatBus; posted.VatProd = e.VatProd; posted.VatAmount = e.VatAmount;
                }
                PostWhtDraft(d, e);   // a WHT draft writes its WHT entry (WhtJournal.cs)
                if (_vatDrafts.TryGetValue(e, out var vats))
                {
                    var docType = b.Lines.FirstOrDefault(x => x.DocNo == d.No && x.Date == d.Date)?.DocType is { Length: > 0 } t ? t : "日记账";
                    foreach (var v in vats) AddVatEntry(d, docType, v);
                }
                if (di is { Type: JnlAccType.Customer or JnlAccType.Vendor })
                {
                    var side = di.Type == JnlAccType.Customer ? CvSide.Customer : CvSide.Vendor;
                    var c = M.Contacts.First(x => x.Name == di.No);
                    // BC: a vendor blocked 全部 takes no postings; blocked 付款 takes no payments / refunds.
                    if (side == CvSide.Vendor && (c.Vend.Blocked == PartyBlocked.All
                        || c.Vend.Blocked == PartyBlocked.Payment && CvText.ParseDocType(di.Line.DocType) is CvDocType.Payment or CvDocType.Refund))
                        throw new ArgumentException($"供应商 {c.Name} 已冻结（{c.Vend.Blocked.Text()}），不能过账{(c.Vend.Blocked == PartyBlocked.All ? "" : "付款")}（BC：You cannot post this type of document when Vendor {c.Vend.No} is blocked with type {(c.Vend.Blocked == PartyBlocked.All ? "All" : "Payment")}）");
                    (d.Currency, d.Rate) = (di.Line.Currency, RateAt(di.Line.Currency, d.Date));
                    d.ExtDocNo = di.Line.ExtDocNo ?? "";
                    var type = CvText.ParseDocType(di.Line.DocType);
                    var (due, discDate, pct) = DueDates(c, d.Date, type, di.Line.DueDate);
                    var control = side == CvSide.Customer ? M.Receivables(c) : M.Payables(c);
                    parties.Add((NewCv(side, d, c, type, di.Amount, e.Debit - e.Credit, control, di.Line.Description, due, discDate, pct), di.Line));
                }
            }
            // Applications, after every line of the document has its entry.
            foreach (var (n, l) in parties)
            {
                if (!n.Open) continue;
                var c = M.ContactById(n.ContactId)!;
                var targets = l.AppliesToEntries.Count > 0 ? l.AppliesToEntries.Select(no => Cv(n.Side, no)).ToList()
                    : l.AppliesToDocNo is { Length: > 0 } adn ? CvEntries.Where(x => x.Side == n.Side && x.ContactId == n.ContactId && x.DocNo == adn && x.Open && x != n).ToList()
                    : c.ApplyToOldest && n.DocType is CvDocType.Payment or CvDocType.CreditMemo or CvDocType.Refund
                        ? CvEntries.Where(x => x.Side == n.Side && x.ContactId == n.ContactId && x.Open && x.Currency == n.Currency && x != n
                            && Math.Sign(x.Remaining) == -Math.Sign(n.Remaining) && x.Date <= d.Date).ToList()
                    : [];
                if (l.AppliesToDocNo is { Length: > 0 } && targets.Count == 0) throw new ArgumentException($"核销到单据号 {l.AppliesToDocNo}：{c.Name} 没有这张未结清的单据");
                // 核销 ID (Applies-to ID): each marked entry takes its 核销金额 (Amount to Apply; none = all), then the marks are cleared (BC).
                var byId = l.AppliesToEntries.Count > 0;
                if (targets.Count > 0) ApplySet(d, n, targets.Select(x => new ApplyTarget(x, byId && x.AppliesToId == l.DocNo && x.AmountToApply != 0 ? Math.Abs(x.AmountToApply) : null)).ToList(), d.Date, NextApplicationNo());
                if (byId)
                    foreach (var x in targets.Where(x => x.AppliesToId == l.DocNo)) { Touch(x); x.AppliesToId = null; x.AmountToApply = 0; }
            }
            (d.Currency, d.Rate) = ("", 1);
        }
        foreach (var l in b.Lines)
            PostedJournals.Add(new PostedJournalLine
            {
                Batch = batch, RegisterNo = reg.No, LineNo = l.LineNo, Date = l.Date, DocType = l.DocType, DocNo = l.DocNo, ExtDocNo = l.ExtDocNo,
                AccType = l.AccType, AccNo = l.AccNo, Description = l.Description, Amount = l.Amount, BalType = l.BalType, BalNo = l.BalNo,
                Dept = l.Dept, Project = l.Project, ReasonCode = l.ReasonCode, GenPostingType = l.GenPostingType, VatBus = l.VatBus, VatProd = l.VatProd,
                Currency = l.Currency, AppliesToDocNo = l.AppliesToDocNo, AppliesToEntries = l.AppliesToEntries
            });
        b.Lines.Clear();
        Close();
        return reg;
    });

    /// 到期日 / 付款折扣日期 / 折扣 % for an invoice from the contact's payment terms (a given due date wins); others are due at once.
    public (DateTime Due, DateTime? DiscDate, decimal Pct) DueDates(Contact c, DateTime date, CvDocType type, DateTime? given = null)
    {
        if (type is not (CvDocType.Invoice or CvDocType.FinanceChargeMemo or CvDocType.Reminder)) return (given ?? date, null, 0);
        var t = Terms(c.PaymentTerms);
        if (t == null) return (given ?? date, null, 0);
        var disc = t.DiscountPct != 0 ? DateFormula.Calc(t.DiscountDateCalc, date) : (DateTime?)null;
        return (given ?? DateFormula.Calc(t.DueDateCalc, date), type == CvDocType.Invoice ? disc : null, type == CvDocType.Invoice ? t.DiscountPct : 0);
    }
}
