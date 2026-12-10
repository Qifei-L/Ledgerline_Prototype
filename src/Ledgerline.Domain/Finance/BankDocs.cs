namespace Ledgerline.Domain.GeneralLedger;

// Bank transactions: receipt document / payment document / transfer voucher, saved as drafts (Unposted) first like the voucher document, edited, then posted.
// Receipt documents / payment documents have lines (customer or vendor payments, or amounts straight to G/L accounts) against one bank account and post
// as one document through PostPaymentVoucher (next to PostDirectPayment). A party line may name the open entries it pays
// (apply to, BC Applies-to): posting applies the line's payment entry to them in the same posting; anything left, or a line
// without them, is applied later on the application document. A transfer voucher posts money from one bank account to another (PostBankTransfer below) as one
// ordinary voucher through the same posting pipeline (Post), with a bank ledger entry on each bank account.

public enum BankDocStatus { Open, Posted }

/// Receipt document (money in) or payment document (money out).
public enum PaymentDirection { Receipt, Payment }

/// What a receipt / payment document line is: a customer (receipt document only), a vendor (payment document only) or a G/L account (both).
/// The direct payment takes money in from customers and pays vendors only, so each direction has one party side.
public enum PaymentLineKind { Customer, Vendor, Account }

/// Receipt document / payment document: date, bank account, currency, description, external document no., reason code, and lines. Total = the lines' amounts.
public class PaymentDoc
{
    /// Version: new = 1, add 1 on every save (for the concurrent-change check).
    public int Version { get; set; } = 1;
    public int Id { get; set; }
    public string No { get; set; } = "";
    public PaymentDirection Direction { get; set; }
    public DateTime Date { get; set; }
    /// Document date (blank = the posting date).
    public DateTime? DocumentDate { get; set; }
    /// 0 while not chosen.
    public int BankAccountId { get; set; }
    /// The document's currency (blank = LCY); every line is in it. A foreign-currency bank account only takes its own currency.
    public string Currency { get; set; } = "";
    /// Exchange rate typed on the document (null = the rate table's on the posting date).
    public decimal? CurrencyRate { get; set; }
    public string Description { get; set; } = "";
    public string ExtDocNo { get; set; } = "";
    public string? ReasonCode { get; set; }
    public BankDocStatus Status { get; set; }
    /// The ordinary voucher it posted (blank while open).
    public string PostedDocNo { get; set; } = "";
    /// Corrected from: the posted document this draft corrects (its posting reverses it first); null = an ordinary draft.
    public string? CorrectsDocNo { get; set; }
    public List<PaymentLine> Lines { get; set; } = new();

    // A draft saved before receipt / payment documents had lines kept one party and amount on the document itself. Read as its one line
    // (BankDocOps.LinesOf); cleared when the draft is saved or posted again.
    public int ContactId { get; set; }
    public decimal Amount { get; set; }
    public string? Dept { get; set; }
    public string? Project { get; set; }
    public int PostedEntryNo { get; set; }
}

/// A receipt / payment document line: the customer / vendor (ContactId) or the G/L account (AccountId), description, department, project, amount.
public class PaymentLine
{
    public int LineNo { get; set; }
    public PaymentLineKind Kind { get; set; }
    /// 0 while not chosen / on an account line.
    public int ContactId { get; set; }
    /// 0 while not chosen / on a party line.
    public int AccountId { get; set; }
    public string Description { get; set; } = "";
    public decimal Amount { get; set; }
    public string? Dept { get; set; }
    public string? Project { get; set; }
    /// The customer / vendor ledger entry the line wrote when posted (0 otherwise).
    public int PostedEntryNo { get; set; }
    /// Apply to: the party's open ledger entries the line's payment entry is applied to when the document posts (empty = left
    /// unapplied, as before). Kept as chosen after posting.
    public List<PaymentApply> Applies { get; set; } = new();
    /// Deferral (account lines): the deferral template code picked by the accountant (empty = no deferral), and the start date and number of periods changed on the line (empty = per template). At posting the whole deferral schedule is posted in one go.
    public string? DeferralCode { get; set; }
    public DateTime? DeferralStart { get; set; }
    public int? DeferralPeriods { get; set; }
}

/// One "apply to" choice on a receipt / payment document line: the customer / vendor ledger entry and how much of it (blank = all of it, as
/// far as the line's payment reaches). Applied by the application engine (ApplySet) when the document posts.
public class PaymentApply
{
    public int EntryNo { get; set; }
    public decimal? Amount { get; set; }
}

/// Transfer voucher: money from one bank account to another. Amount is what leaves the transfer-out account (its currency); AmountIn is
/// what arrives on the transfer-in account when the two accounts are in different currencies (blank when the same).
public class BankTransferDoc
{
    /// Version: new = 1, add 1 on every save (for the concurrent-change check).
    public int Version { get; set; } = 1;
    public int Id { get; set; }
    public string No { get; set; } = "";
    public DateTime Date { get; set; }
    /// Document date (blank = the posting date).
    public DateTime? DocumentDate { get; set; }
    public int FromBankAccountId { get; set; }
    public int ToBankAccountId { get; set; }
    public decimal Amount { get; set; }
    public decimal? AmountIn { get; set; }
    public string Description { get; set; } = "";
    public string? ReasonCode { get; set; }
    public string? Dept { get; set; }
    public string? Project { get; set; }
    public BankDocStatus Status { get; set; }
    public string PostedDocNo { get; set; } = "";
    /// Corrected from: the posted document this draft corrects (its posting reverses it first); null = an ordinary draft.
    public string? CorrectsDocNo { get; set; }
}

public partial class BcMaster
{
    [System.Text.Json.Serialization.JsonConverter(typeof(Ledgerline.Domain.Tables.RowTableJson))]
    public Ledgerline.Domain.Tables.IPaymentDocTable PaymentDocs { get; set; } = new Ledgerline.Domain.Tables.MemPaymentDocTable();
    [System.Text.Json.Serialization.JsonConverter(typeof(Ledgerline.Domain.Tables.RowTableJson))]
    public Ledgerline.Domain.Tables.ITransferDocTable TransferDocs { get; set; } = new Ledgerline.Domain.Tables.MemTransferDocTable();
}

/// A line to save: Type "customer" / "vendor" / "account" (customer / vendor / account; blank = account when Account is given, else
/// the direction's party), Contact = code or name, Account = account code. Anything may still be missing on a draft.
/// AppliesTo (party lines only): apply to, the open entries the line is applied to when it posts (amount blank = all).
/// Deferral (account lines): deferral template code (empty = no deferral); DeferralStart / DeferralPeriods: the start date and number of periods changed on the line (empty = per template).
public record PaymentLineReq(string? Type = null, string? Contact = null, string? Account = null, decimal? Amount = null,
    string? Description = null, string? Dept = null, string? Project = null, List<ApplyEntryReq>? AppliesTo = null,
    string? Deferral = null, DateTime? DeferralStart = null, int? DeferralPeriods = null);

public record PaymentDocReq(DateTime Date, string? Bank = null, string? Currency = null, string? Description = null,
    string? ExtDocNo = null, string? ReasonCode = null, List<PaymentLineReq>? Lines = null, DateTime? DocumentDate = null,
    decimal? CurrencyRate = null, int? Version = null);

public record TransferDocReq(DateTime Date, string? FromBank = null, string? ToBank = null, decimal? Amount = null, decimal? AmountIn = null,
    string? Description = null, string? ReasonCode = null, string? Dept = null, string? Project = null, DateTime? DocumentDate = null, int? Version = null);

/// Transfer voucher posting: from one bank account to another on a date.
public record BankTransferReq(string FromBank, string ToBank, DateTime Date, decimal Amount, decimal? AmountIn = null,
    string? Description = null, string? DocNo = null, string? ReasonCode = null, string? Dept = null, string? Project = null,
    DateTime? DocumentDate = null);

public static class BankDocOps
{
    static string ReceiptTable => L.T("Receipt document");
    static string PaymentTable => L.T("Payment document");
    static string TransferTable => L.T("Transfer voucher");
    const string ReceiptPrefix = "BR";
    const string PaymentPrefix = "BP";
    const string TransferPrefix = "BT";

    static int NextNo(IEnumerable<string> nos, string prefix) =>
        nos.Where(x => x.StartsWith(prefix + "-"))
            .Select(x => int.TryParse(x[(prefix.Length + 1)..], out var n) ? n : 0).DefaultIfEmpty(0).Max() + 1;

    public static string StatusText(this BankDocStatus s) => s == BankDocStatus.Open ? L.T("Not posted") : L.T("Posted");
    public static string TableOf(PaymentDirection d) => d == PaymentDirection.Receipt ? ReceiptTable : PaymentTable;
    public static CvSide SideOf(PaymentDirection d) => d == PaymentDirection.Receipt ? CvSide.Customer : CvSide.Vendor;

    /// The direction a receipt document / payment document number belongs to (each has its own prefix); null for any other number.
    public static PaymentDirection? DirectionOf(string no) =>
        no.StartsWith(ReceiptPrefix + "-") ? PaymentDirection.Receipt : no.StartsWith(PaymentPrefix + "-") ? PaymentDirection.Payment : null;

    static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    static void CheckReason(BcMaster m, string? code)
    {
        if (code != null && m.ReasonCodes.All(x => x.Code != code)) throw new ArgumentException(L.T("Reason code not found: {0}", code));
    }

    static BankAccount? BankOf(BcMaster m, string? code) =>
        Blank(code) is not { } c ? null
            : m.BankAccounts.FirstOrDefault(b => b.Code == c) ?? throw new ArgumentException(L.T("Bank account not found: {0}", c));

    // ---------- Receipt documents / Payment documents ----------

    public static string KindText(this PaymentLineKind k) => k switch
    {
        PaymentLineKind.Customer => L.T("Customer"), PaymentLineKind.Vendor => L.T("Vendor"), _ => L.T("Account")
    };

    /// The value the API uses for a line type.
    public static string KindCode(this PaymentLineKind k) => k switch
    {
        PaymentLineKind.Customer => "customer", PaymentLineKind.Vendor => "vendor", _ => "account"
    };

    /// The party a direction's party lines are: customers on a receipt document, vendors on a payment document.
    public static PaymentLineKind PartyKind(PaymentDirection d) => d == PaymentDirection.Receipt ? PaymentLineKind.Customer : PaymentLineKind.Vendor;

    /// A saved line's type: as given, else an account line when an account is given, else the direction's party.
    public static PaymentLineKind KindOf(PaymentLineReq l, PaymentDirection dir) => L.Norm(Blank(l.Type)?.ToLowerInvariant()) switch
    {
        null => Blank(l.Account) != null ? PaymentLineKind.Account : PartyKind(dir),
        "customer" or "Customer" => PaymentLineKind.Customer,
        "vendor" or "Vendor" => PaymentLineKind.Vendor,
        "account" or ("Account" or "Account (alias)") => PaymentLineKind.Account,
        var t => throw new ArgumentException(L.T("Line type can only be customer, vendor or account: {0}", t))
    };

    /// The draft's lines. A draft saved before receipt / payment documents had lines reads as one line with its party, amount, department and project.
    public static List<PaymentLine> LinesOf(PaymentDoc d) =>
        d.Lines.Count > 0 || (d.ContactId == 0 && d.Amount == 0 && d.Dept == null && d.Project == null) ? d.Lines
            : [new PaymentLine { LineNo = 1, Kind = PartyKind(d.Direction), ContactId = d.ContactId, Amount = d.Amount, Dept = d.Dept, Project = d.Project, PostedEntryNo = d.PostedEntryNo }];

    public static decimal TotalOf(PaymentDoc d) => LinesOf(d).Sum(l => l.Amount);

    /// Whether a saved draft has a G/L account line (posting it also needs the right to post to the general ledger).
    public static bool HasAccountLines(BcMaster m, string no) =>
        m.PaymentDocs.ByNo(no) is { } d && LinesOf(d).Any(l => l.Kind == PaymentLineKind.Account);

    static List<PaymentLine> PaymentLines(BcMaster m, PaymentDirection dir, List<PaymentLineReq> req)
    {
        var party = PartyKind(dir);
        var lines = new List<PaymentLine>();
        foreach (var (l, n) in req.Select((l, i) => (l, i + 1)))
        {
            var kind = KindOf(l, dir);
            if (kind != PaymentLineKind.Account && kind != party)
                throw new ArgumentException(L.T("Line {0}: lines of a {1} can only be {2} or account", n, TableOf(dir), party.KindText()));
            if (l.Amount is < 0) throw new ArgumentException(L.T("Line {0}: amount cannot be negative", n));
            var line = new PaymentLine
            {
                LineNo = n, Kind = kind, Amount = l.Amount ?? 0, Description = l.Description?.Trim() ?? "",
                Dept = Blank(l.Dept), Project = Blank(l.Project)
            };
            // A draft may leave the party or account unpicked and the amount unfilled; they are checked at posting (PaymentReq).
            if (kind == PaymentLineKind.Account)
            {
                if (Blank(l.Account) is { } acc) line.AccountId = m.AccByCode(acc);
                (line.DeferralCode, line.DeferralStart, line.DeferralPeriods) = DeferralOps.LineChoice(m, l.Deferral, l.DeferralStart, l.DeferralPeriods, n);
            }
            else if (Blank(l.Deferral) != null) throw new ArgumentException(L.T("Line {0}: only account lines can be deferred", n));
            else if (Blank(l.Contact) is { } cn)
            {
                var c = m.Contacts.ByCode(cn) ?? m.Contacts.ByName(cn)
                    ?? throw new ArgumentException(L.T("Line {0}: {1} not found: {2}", n, kind.KindText(), cn));
                if (kind == PaymentLineKind.Customer && !c.IsCustomer) throw new ArgumentException(L.T("Line {0}: {1} is not a customer", n, c.Name));
                if (kind == PaymentLineKind.Vendor && !c.IsVendor) throw new ArgumentException(L.T("Line {0}: {1} is not a vendor", n, c.Name));
                line.ContactId = c.Id;
            }
            // Apply to: kept as chosen; whether each entry is this party's, open and in the document's currency is checked when
            // it posts (the application engine). Here only what makes the choice itself unreadable.
            foreach (var a in l.AppliesTo ?? [])
            {
                if (kind == PaymentLineKind.Account) throw new ArgumentException(L.T("Line {0}: account lines cannot be applied", n));
                if (a.Amount is < 0) throw new ArgumentException(L.T("Line {0}: amount of application entry #{1} cannot be negative", n, a.EntryNo));
                if (line.Applies.Any(x => x.EntryNo == a.EntryNo)) throw new ArgumentException(L.T("Line {0}: application entry #{1} selected twice", n, a.EntryNo));
                line.Applies.Add(new PaymentApply { EntryNo = a.EntryNo, Amount = a.Amount });
            }
            lines.Add(line);
        }
        return lines;
    }

    /// Save a draft: a new one when no is blank, else replace the open draft's header and lines. Bank, parties, accounts and
    /// amounts may still be missing (the page saves while the accountant types); they are checked when it posts.
    public static PaymentDoc SavePayment(BcMaster m, PaymentDirection dir, string? no, PaymentDocReq r)
    {
        var reason = Blank(r.ReasonCode);
        CheckReason(m, reason);
        var bank = BankOf(m, r.Bank);
        var lines = PaymentLines(m, dir, r.Lines ?? []);
        // Currency: as given; otherwise a foreign-currency bank account's own, else the first party's.
        var party = lines.FirstOrDefault(l => l.ContactId != 0) is { } pl ? m.ContactById(pl.ContactId) : null;
        var cur = r.Currency != null ? r.Currency.Trim()
            : bank is { Currency.Length: > 0 } ? bank.Currency : party?.Currency ?? "";
        if (cur != "" && m.Currencies.All(x => x.Code != cur)) throw new ArgumentException(L.T("Currency not found: {0}", cur));

        PaymentDoc d;
        Dictionary<string, string?>? before = null;
        if (string.IsNullOrWhiteSpace(no))
        {
            var prefix = dir == PaymentDirection.Receipt ? ReceiptPrefix : PaymentPrefix;
            d = new PaymentDoc { Id = m.NextId(), Direction = dir, No = $"{prefix}-{m.PaymentDocs.NextSeq(prefix):000}" };
            m.PaymentDocs.Add(d);
        }
        else
        {
            d = OpenPayment(m, no);
            DraftVersion.Check(d.Version, r.Version);
            if (d.Direction != dir) throw new ArgumentException(L.T("{0} is {1}", no, TableOf(d.Direction)));
            before = DraftLog.Snap(m, d);
        }
        d.Date = r.Date.Date;
        d.DocumentDate = GlBook.DocDate(r.DocumentDate, r.Date);
        d.BankAccountId = bank?.Id ?? 0;
        d.Currency = cur;
        d.CurrencyRate = GlBook.EnteredRate(r.CurrencyRate, cur);
        d.Description = r.Description?.Trim() ?? "";
        d.ExtDocNo = r.ExtDocNo?.Trim() ?? "";
        d.ReasonCode = reason;
        d.Lines = lines;
        // An old one-line draft: its party and amount are in the lines now.
        (d.ContactId, d.Amount, d.Dept, d.Project) = (0, 0, null, null);
        if (before == null) DraftLog.Created(m, TableOf(dir), d.No);
        else { d.Version++; DraftLog.Changed(m, TableOf(dir), d.No, before, d); }
        return d;
    }

    static PaymentDoc OpenPayment(BcMaster m, string no)
    {
        var d = m.PaymentDocs.ByNo(no) ?? throw new ArgumentException(L.T("Payment/receipt document not found: {0}", no));
        if (d.Status != BankDocStatus.Open) throw new ArgumentException(L.T("{0} is already posted", no));
        return d;
    }

    public static PaymentDoc DeletePayment(BcMaster m, string no)
    {
        var d = OpenPayment(m, no);
        m.PaymentDocs.Remove(d);
        DraftLog.Deleted(m, TableOf(d.Direction), d.No);
        return d;
    }

    /// What an open draft posts as, with each party line's apply to. Used for the preview and the posting itself. The rest (party is a
    /// customer / vendor, the account takes direct postings and is no bank account's, bank currency, posting window) is
    /// checked by PostPaymentVoucher.
    public static PaymentVoucherReq PaymentReq(BcMaster m, string no)
    {
        var d = OpenPayment(m, no);
        if (d.BankAccountId == 0) throw new ArgumentException(L.T("Select a bank account"));
        var b = m.BankById(d.BankAccountId) ?? throw new ArgumentException(L.T("Bank account #{0} not found", d.BankAccountId));
        var lines = LinesOf(d);
        if (lines.Count == 0) throw new ArgumentException(L.T("At least one line is required"));
        var req = new List<PaymentVoucherLine>();
        foreach (var (l, n) in lines.Select((l, i) => (l, i + 1)))
        {
            string code;
            if (l.Kind == PaymentLineKind.Account)
            {
                if (l.AccountId == 0) throw new ArgumentException(L.T("Line {0}: select an account", n));
                code = m.Code(l.AccountId) ?? throw new ArgumentException(L.T("Line {0}: account #{1} not found", n, l.AccountId));
            }
            else
            {
                if (l.ContactId == 0) throw new ArgumentException(L.T("Line {0}: select a {1}", n, l.Kind.KindText()));
                var c = m.ContactById(l.ContactId) ?? throw new ArgumentException(L.T("Line {0}: {1} #{2} not found", n, l.Kind.KindText(), l.ContactId));
                code = c.Code != "" ? c.Code : c.Name;
            }
            if (l.Amount <= 0) throw new ArgumentException(L.T("Line {0}: amount has to be greater than 0", n));
            CvSide? side = l.Kind switch { PaymentLineKind.Customer => CvSide.Customer, PaymentLineKind.Vendor => CvSide.Vendor, _ => null };
            req.Add(new PaymentVoucherLine(side, code, l.Amount, l.Description == "" ? null : l.Description, l.Dept, l.Project,
                l.Applies.Count == 0 ? null : l.Applies.Select(a => new ApplyEntryReq(a.EntryNo, a.Amount)).ToList()));
        }
        return new PaymentVoucherReq(d.Direction == PaymentDirection.Receipt, d.Date, b.Code, d.Currency, req,
            d.Description == "" ? null : d.Description, d.ExtDocNo == "" ? null : d.ExtDocNo, ReasonCode: d.ReasonCode, DocumentDate: d.DocumentDate,
            CurrencyRate: d.CurrencyRate);
    }

    /// Post as one document; the draft keeps the posted document and, on each party line, the ledger entry it wrote.
    public static PaymentDoc PostPayment(GlBook gl, string no)
    {
        var m = gl.M;
        var d = OpenPayment(m, no);
        if (d.CorrectsDocNo is { } fix && !gl.InCorrection) return PostedDocOps.PostCorrection(gl, fix, () => PostPayment(gl, no));
        var posted = PostWithDeferrals(gl, no);
        posted.Doc.Origin = $"{TableOf(d.Direction)} {d.No}";
        d.Lines = LinesOf(d);
        (d.ContactId, d.Amount, d.Dept, d.Project, d.PostedEntryNo) = (0, 0, null, null, 0);
        for (var i = 0; i < d.Lines.Count; i++) d.Lines[i].PostedEntryNo = posted.EntryNos[i];
        d.PostedDocNo = posted.Doc.No;
        d.Status = BankDocStatus.Posted;
        return d;
    }

    /// Post one document from the draft (PostPaymentVoucher unchanged), then post in one go the whole deferral schedule of account lines that picked a deferral (GlBook.PostDeferrals);
    /// they succeed together or none is posted. Posting and the preview before posting both go through here, so the deferral entries can be seen in the preview.
    public static PaymentVoucherPosted PostWithDeferrals(GlBook gl, string no) => gl.Atomic(() =>
    {
        var d = OpenPayment(gl.M, no);
        var posted = gl.PostPaymentVoucher(PaymentReq(gl.M, no));
        gl.PostDeferrals(posted.Doc, TableOf(d.Direction), d.No, DeferralOps.ForPayment(d, posted.Doc));
        return posted;
    });

    // ---------- Transfer vouchers ----------

    /// Save a draft: a new one when no is blank, else replace the open draft's fields. Accounts and amounts may still be
    /// missing; they are checked when it posts.
    public static BankTransferDoc SaveTransfer(BcMaster m, string? no, TransferDocReq r)
    {
        var reason = Blank(r.ReasonCode);
        CheckReason(m, reason);
        var from = BankOf(m, r.FromBank);
        var to = BankOf(m, r.ToBank);
        if (r.Amount is < 0 || r.AmountIn is < 0) throw new ArgumentException(L.T("Amount cannot be negative"));

        BankTransferDoc d;
        Dictionary<string, string?>? before = null;
        if (string.IsNullOrWhiteSpace(no))
        {
            d = new BankTransferDoc { Id = m.NextId(), No = $"{TransferPrefix}-{m.TransferDocs.NextSeq(TransferPrefix):000}" };
            m.TransferDocs.Add(d);
        }
        else
        {
            d = OpenTransfer(m, no);
            DraftVersion.Check(d.Version, r.Version);
            before = DraftLog.Snap(m, d);
        }
        d.Date = r.Date.Date;
        d.DocumentDate = GlBook.DocDate(r.DocumentDate, r.Date);
        d.FromBankAccountId = from?.Id ?? 0;
        d.ToBankAccountId = to?.Id ?? 0;
        d.Amount = r.Amount ?? 0;
        // Transfer-in amount only means something between accounts of different currencies.
        d.AmountIn = from != null && to != null && from.Currency == to.Currency ? null : r.AmountIn;
        d.Description = r.Description?.Trim() ?? "";
        d.ReasonCode = reason;
        d.Dept = Blank(r.Dept);
        d.Project = Blank(r.Project);
        if (before == null) DraftLog.Created(m, TransferTable, d.No);
        else { d.Version++; DraftLog.Changed(m, TransferTable, d.No, before, d); }
        return d;
    }

    static BankTransferDoc OpenTransfer(BcMaster m, string no)
    {
        var d = m.TransferDocs.ByNo(no) ?? throw new ArgumentException(L.T("Transfer voucher not found: {0}", no));
        if (d.Status != BankDocStatus.Open) throw new ArgumentException(L.T("{0} is already posted", no));
        return d;
    }

    public static BankTransferDoc DeleteTransfer(BcMaster m, string no)
    {
        var d = OpenTransfer(m, no);
        m.TransferDocs.Remove(d);
        DraftLog.Deleted(m, TransferTable, d.No);
        return d;
    }

    /// The transfer an open draft posts as. Used for the approval check, the preview and the posting itself.
    public static BankTransferReq TransferReq(BcMaster m, string no)
    {
        var d = OpenTransfer(m, no);
        if (d.FromBankAccountId == 0) throw new ArgumentException(L.T("Select the bank account to transfer from"));
        if (d.ToBankAccountId == 0) throw new ArgumentException(L.T("Select the bank account to transfer to"));
        var from = m.BankById(d.FromBankAccountId) ?? throw new ArgumentException(L.T("Bank account #{0} not found", d.FromBankAccountId));
        var to = m.BankById(d.ToBankAccountId) ?? throw new ArgumentException(L.T("Bank account #{0} not found", d.ToBankAccountId));
        return new BankTransferReq(from.Code, to.Code, d.Date, d.Amount, d.AmountIn, d.Description == "" ? null : d.Description,
            ReasonCode: d.ReasonCode, Dept: d.Dept, Project: d.Project, DocumentDate: d.DocumentDate);
    }

    public static BankTransferDoc PostTransfer(GlBook gl, string no)
    {
        var m = gl.M;
        var d = OpenTransfer(m, no);
        if (d.CorrectsDocNo is { } fix && !gl.InCorrection) return PostedDocOps.PostCorrection(gl, fix, () => PostTransfer(gl, no));
        var posted = gl.PostBankTransfer(TransferReq(m, no));
        posted.Origin = $"{TransferTable} {d.No}";
        d.PostedDocNo = posted.No;
        d.Status = BankDocStatus.Posted;
        return d;
    }
}

public partial class GlBook
{
    /// Transfer voucher: money leaves one bank account and arrives on another, as one ordinary voucher through Post: debit the transfer-in account's
    /// G/L account, credit the transfer-out one, each line a bank line so both accounts get their bank ledger entry.
    /// Same currency: one amount. Different currencies: the amount out and the amount in are both entered. The transfer is
    /// valued in LCY at the transfer-out side (its exchange rate on the date); the transfer-in side takes that value, except an LCY transfer-in
    /// account, which takes what actually arrived: the difference is a realized exchange gain or loss on the transfer-out currency's
    /// accounts (the accounts its currency card names, the same the customer / vendor applications use).
    public GlDoc PostBankTransfer(BankTransferReq r) => Atomic(() =>
    {
        if (r.Amount <= 0) throw new ArgumentException(L.T("Amount transferred out must be greater than 0"));
        var from = Bank(r.FromBank);
        var to = Bank(r.ToBank);
        if (from.Id == to.Id) throw new ArgumentException(L.T("Source and destination cannot be the same bank account"));
        if (r.ReasonCode != null && M.ReasonCodes.All(x => x.Code != r.ReasonCode)) throw new ArgumentException(L.T("Reason code not found: {0}", r.ReasonCode));
        if (from.Currency != "" && RateRow(from.Currency, r.Date) == null) throw new ArgumentException(L.T("Currency {0} has no exchange rate on {1:yyyy-MM-dd}", from.Currency, r.Date));

        var outAmt = RoundIn(from.Currency, r.Amount);
        decimal inAmt;
        if (from.Currency == to.Currency)
        {
            if (r.AmountIn is { } same && RoundIn(to.Currency, same) != outAmt) throw new ArgumentException(L.T("Both accounts have the same currency: the amount in must equal the amount out"));
            inAmt = outAmt;
        }
        else
        {
            if (r.AmountIn is not { } given || given <= 0)
                throw new ArgumentException(L.T("{0} ({1}) and {2} ({3}) are in different currencies: enter the amount in", from.Code, Show(from.Currency), to.Code, Show(to.Currency)));
            inAmt = RoundIn(to.Currency, given);
        }

        var d = NewDoc(GlKind.Journal, r.Date);
        if (r.DocNo != null) d.No = r.DocNo;
        d.Origin = L.T("Transfer voucher");
        d.DocumentDate = DocDate(r.DocumentDate, r.Date);
        d.Dept = r.Dept;
        d.Project = r.Project;
        d.ReasonCode = r.ReasonCode;

        var outLcy = ToLcy(outAmt, RateAt(from.Currency, r.Date));
        var inLcy = to.Currency == "" ? inAmt : outLcy;
        var diff = inLcy - outLcy;   // > 0 gain, < 0 loss (only when an LCY account receives foreign money)
        var memo = r.Description ?? L.T("Transfer {0} → {1}", from.Code, to.Code);

        d.Lines.Add(new GlLine
        {
            AccountId = AccountId.From(to.AccountId), Debit = inLcy, Credit = 0,
            Memo = memo, Dept = r.Dept, Project = r.Project, ReasonCode = r.ReasonCode,
            BankAccountId = BankAccountId.From(to.Id), BankCode = to.Code, BankAmount = inAmt,
            AccType = LineAccountType.Bank, AccNo = to.Code
        });
        d.Lines.Add(new GlLine
        {
            AccountId = AccountId.From(from.AccountId), Debit = 0, Credit = outLcy,
            Memo = memo, Dept = r.Dept, Project = r.Project, ReasonCode = r.ReasonCode,
            BankAccountId = BankAccountId.From(from.Id), BankCode = from.Code, BankAmount = -outAmt,
            AccType = LineAccountType.Bank, AccNo = from.Code
        });
        if (diff != 0)
        {
            // Worked out by the posting, not entered: like the realized gain / loss of an application, it does not go
            // through the direct posting check of the accountant's own lines.
            var acc = GainAcc(from.Currency, true, diff > 0);
            d.Lines.Add(new GlLine
            {
                AccountId = AccountId.From(acc), Debit = diff < 0 ? -diff : 0, Credit = diff > 0 ? diff : 0,
                Memo = L.T("{0} (exchange {1})", memo, (diff > 0 ? L.T("gain") : L.T("loss"))), Dept = r.Dept, Project = r.Project, ReasonCode = r.ReasonCode
            });
        }
        if (Post(d) is { } err) throw new ArgumentException(err);
        return d;
    });
}
