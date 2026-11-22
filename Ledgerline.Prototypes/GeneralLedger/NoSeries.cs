using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Ledgerline.Prototypes.GeneralLedger;

// 编号规则 (No. Series), as Business Central's Business Foundation app does it:
// - table "No. Series" (NoSeriesDef) and "No. Series Line" (NoSeriesLine): code, 默认编号 / 手工编号 / 日期顺序; lines with 起始日期,
//   起始编号, 结束编号, 警告编号, 增量, 上次使用编号, 上次使用日期, 未结.
// - codeunit "No. Series" / "No. Series - Impl." / "No. Series - Stateless Impl.": GetNextNo, PeekNextNo, TestManual, the line for a
//   date (GetNoSeriesLine: the latest starting date on or before the date, its first open line), Date Order, the range check
//   (EnsureLastNoUsedIsWithinValidRange) and the warning when the last number used reaches the warning no.
// - codeunit "No. Series - Setup Impl." CalculateOpen: a line is open until its last number used reaches the ending no.
// - the setup fields that name a series (Sales & Receivables Setup, Purchases & Payables Setup, Inventory Setup, Assembly Setup,
//   Gen. Journal Template): NoSeriesSetup.Fields; which series they name is data (BcMaster.NoSetup), filled at book setup
//   (Demo/NoSeriesStarter.cs).

/// 编号规则行 (No. Series Line).
public class NoSeriesLine
{
    public int LineNo { get; set; }
    /// 起始日期: blank = from the beginning.
    public DateTime? StartingDate { get; set; }
    public string StartingNo { get; set; } = "";
    public string EndingNo { get; set; } = "";
    public string WarningNo { get; set; } = "";
    public int IncrementBy { get; set; } = 1;
    public string LastNoUsed { get; set; } = "";
    public DateTime? LastDateUsed { get; set; }
    public bool Open { get; set; } = true;
}

/// 编号规则 (No. Series).
public class NoSeriesDef
{
    public string Code { get; set; } = "";
    public string Description { get; set; } = "";
    /// 默认编号 (Default Nos.): numbers are given automatically.
    public bool DefaultNos { get; set; } = true;
    /// 手工编号 (Manual Nos.): a number may be typed instead.
    public bool ManualNos { get; set; }
    /// 日期顺序 (Date Order): no number for a date before the line's last date used.
    public bool DateOrder { get; set; }
    public List<NoSeriesLine> Lines { get; set; } = new();
    /// Books saved before series had lines: one starting no. and last no. used, moved into a line on load.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? StartingNo { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? LastNoUsed { get; set; }
}

/// A setup field that names a number series (BC: the "... Nos." fields of the setup tables).
public record NoSeriesSetupField(string Key, string Table, string Title, string BcName);

public static class NoSeriesSetup
{
    public static readonly NoSeriesSetupField[] Fields =
    [
        new("customerNos", "销售和应收设置", "客户编号", "Sales & Receivables Setup › Customer Nos."),
        new("salesQuoteNos", "销售和应收设置", "报价编号", "Sales & Receivables Setup › Quote Nos."),
        new("salesOrderNos", "销售和应收设置", "订单编号", "Sales & Receivables Setup › Order Nos."),
        new("salesInvoiceNos", "销售和应收设置", "发票编号", "Sales & Receivables Setup › Invoice Nos."),
        new("salesCreditMemoNos", "销售和应收设置", "贷项通知单编号", "Sales & Receivables Setup › Credit Memo Nos."),
        new("salesReturnOrderNos", "销售和应收设置", "退货订单编号", "Sales & Receivables Setup › Return Order Nos."),
        new("postedSalesInvoiceNos", "销售和应收设置", "已过账发票编号", "Sales & Receivables Setup › Posted Invoice Nos."),
        new("postedSalesCreditMemoNos", "销售和应收设置", "已过账贷项通知单编号", "Sales & Receivables Setup › Posted Credit Memo Nos."),
        new("postedShipmentNos", "销售和应收设置", "已过账发货编号", "Sales & Receivables Setup › Posted Shipment Nos."),
        new("postedReturnReceiptNos", "销售和应收设置", "已过账退货收货编号", "Sales & Receivables Setup › Posted Return Receipt Nos."),
        new("vendorNos", "采购和应付设置", "供应商编号", "Purchases & Payables Setup › Vendor Nos."),
        new("purchQuoteNos", "采购和应付设置", "报价编号", "Purchases & Payables Setup › Quote Nos."),
        new("blanketPurchOrderNos", "采购和应付设置", "一揽子订单编号", "Purchases & Payables Setup › Blanket Order Nos."),
        new("purchOrderNos", "采购和应付设置", "订单编号", "Purchases & Payables Setup › Order Nos."),
        new("purchInvoiceNos", "采购和应付设置", "发票编号", "Purchases & Payables Setup › Invoice Nos."),
        new("purchCreditMemoNos", "采购和应付设置", "贷项通知单编号", "Purchases & Payables Setup › Credit Memo Nos."),
        new("purchReturnOrderNos", "采购和应付设置", "退货订单编号", "Purchases & Payables Setup › Return Order Nos."),
        new("postedPurchInvoiceNos", "采购和应付设置", "已过账发票编号", "Purchases & Payables Setup › Posted Invoice Nos."),
        new("postedPurchCreditMemoNos", "采购和应付设置", "已过账贷项通知单编号", "Purchases & Payables Setup › Posted Credit Memo Nos."),
        new("postedReceiptNos", "采购和应付设置", "已过账收货编号", "Purchases & Payables Setup › Posted Receipt Nos."),
        new("postedReturnShptNos", "采购和应付设置", "已过账退货发货编号", "Purchases & Payables Setup › Posted Return Shpt. Nos."),
        new("postedTransferShptNos", "存货设置", "已过账调拨发货编号", "Inventory Setup › Posted Transfer Shpt. Nos."),
        new("postedTransferRcptNos", "存货设置", "已过账调拨收货编号", "Inventory Setup › Posted Transfer Rcpt. Nos."),
        new("itemTransferNos", "存货设置", "调拨单据编号（原型直接过账的调拨）", "原型：直接过账的调拨单"),
        new("itemAdjustmentNos", "存货设置", "存货调整单编号", "原型：直接过账的存货调整单"),
        new("postedAssemblyOrderNos", "组装设置", "已过账组装单编号", "Assembly Setup › Posted Assembly Order Nos."),
        new("journalVoucherNos", "总账设置", "凭证编号（原型直接过账的凭证）", "原型：直接过账的总账凭证"),
        new("genJnlNos", "一般日记账模板", "一般", "Gen. Journal Template GENERAL › No. Series"),
        new("cashReceiptJnlNos", "一般日记账模板", "收款", "Gen. Journal Template CASHRCPT › No. Series"),
        new("paymentJnlNos", "一般日记账模板", "付款", "Gen. Journal Template PAYMENT › No. Series"),
        new("purchaseJnlNos", "一般日记账模板", "采购", "Gen. Journal Template PURCH › No. Series"),
        new("salesJnlNos", "一般日记账模板", "销售", "Gen. Journal Template SALES › No. Series"),
    ];

    public static NoSeriesSetupField Field(string key) =>
        Fields.FirstOrDefault(f => f.Key == key) ?? throw new ArgumentException($"没有这个编号设置字段：{key}");

    /// The setup field a posted document of a kind takes its number from.
    public static string SeriesKey(this GlKind k) => k switch
    {
        GlKind.SalesInvoice => "postedSalesInvoiceNos", GlKind.SalesCreditMemo => "postedSalesCreditMemoNos",
        GlKind.SalesShipment => "postedShipmentNos", GlKind.SalesReturnReceipt => "postedReturnReceiptNos",
        GlKind.PurchaseInvoice => "postedPurchInvoiceNos", GlKind.PurchaseCreditMemo => "postedPurchCreditMemoNos",
        GlKind.PurchaseReceipt => "postedReceiptNos", GlKind.ReturnShipment => "postedReturnShptNos",
        GlKind.TransferShipment => "postedTransferShptNos", GlKind.TransferReceipt => "postedTransferRcptNos",
        GlKind.Assembly => "postedAssemblyOrderNos", GlKind.Journal => "journalVoucherNos", GlKind.Transfer => "itemTransferNos",
        _ => "itemAdjustmentNos"
    };

    public static string SeriesKey(this PurchDocType t) => t switch
    {
        PurchDocType.Quote => "purchQuoteNos", PurchDocType.BlanketOrder => "blanketPurchOrderNos", PurchDocType.Order => "purchOrderNos",
        PurchDocType.Invoice => "purchInvoiceNos", PurchDocType.CreditMemo => "purchCreditMemoNos", _ => "purchReturnOrderNos"
    };

    public static string SeriesKey(this SalesDocType t) => t switch
    {
        SalesDocType.Quote => "salesQuoteNos", SalesDocType.Order => "salesOrderNos", SalesDocType.Invoice => "salesInvoiceNos",
        SalesDocType.CreditMemo => "salesCreditMemoNos", _ => "salesReturnOrderNos"
    };

    /// Gen. Journal Template "No. Series": a new batch of the template takes it.
    public static string TemplateKey(string template) => template switch
    {
        "收款" => "cashReceiptJnlNos", "付款" => "paymentJnlNos", "采购" => "purchaseJnlNos", "销售" => "salesJnlNos", _ => "genJnlNos"
    };
}

public partial class BcMaster
{
    /// 编号规则 (No. Series).
    public List<NoSeriesDef> NoSeries { get; set; } = new();
    /// Which series each setup field names (NoSeriesSetup.Fields key → series code).
    public Dictionary<string, string> NoSetup { get; set; } = new();
    /// Warnings of numbers taken past a line's warning no. since the caller last read them (BC shows them as a message).
    [JsonIgnore] public List<string> NoSeriesWarnings { get; } = new();

    public NoSeriesDef Series(string code) =>
        NoSeries.FirstOrDefault(s => s.Code == code) ?? throw new ArgumentException($"找不到编号规则：{code}");

    /// The series a setup field names; blank → BC's "must have a value" error.
    public string SetupSeries(string key) => NoSetup.GetValueOrDefault(key) is { Length: > 0 } c ? c
        : throw new ArgumentException($"{NoSeriesSetup.Field(key).Table}的「{NoSeriesSetup.Field(key).Title}」没有编号规则（BC：{NoSeriesSetup.Field(key).BcName} must have a value）");

    /// BC GetNoSeriesLine: among the lines starting on or before the date, those with the latest starting date; the first open one.
    /// With 日期顺序, the date may not be before that line's last date used.
    public NoSeriesLine SeriesLine(string code, DateTime date)
    {
        if (string.IsNullOrEmpty(code)) throw new ArgumentException("编号规则代码为空，取不到编号规则行");
        var s = Series(code);
        var started = s.Lines.Where(l => (l.StartingDate ?? DateTime.MinValue) <= date).ToList();
        var line = started.Count == 0 ? null
            : started.Where(l => l.StartingDate == started.Max(x => x.StartingDate) && l.Open).OrderBy(l => l.LineNo).FirstOrDefault();
        if (line == null)
            throw new ArgumentException(s.Lines.Count > 0 ? $"编号规则 {code} 在 {date:yyyy-MM-dd} 不能分配新编号：这天在用的编号规则行已用完或还没开始（加一行新的编号规则行）"
                : $"编号规则 {code} 不能分配新编号（没有编号规则行）");
        if (s.DateOrder && line.LastDateUsed is { } last && date < last)
            throw new ArgumentException($"编号规则 {code} 要求日期顺序：不能分配早于 {last:yyyy-MM-dd} 的编号（BC：Date Order）");
        return line;
    }

    /// The number the line gives next (not taken): the starting no., then the last no. used plus the increment; BC's range check.
    static string NextOf(string code, NoSeriesLine l)
    {
        string no;
        if (l.LastNoUsed == "")
        {
            if (l.StartingNo == "") throw new ArgumentException($"编号规则 {code} 的行没有起始编号");
            no = l.StartingNo;
        }
        else no = GlBook.IncStr(l.LastNoUsed, Math.Max(1, l.IncrementBy));
        if (!InRange(no, l.StartingNo, l.EndingNo))
            throw new ArgumentException(l.EndingNo != "" && string.CompareOrdinal(no, l.EndingNo) > 0
                ? $"编号规则 {code} 不能分配大于 {l.EndingNo} 的编号，要分配的编号是 {no}（编号用完了：加一行新的编号规则行）"
                : $"编号 {no} 不在编号规则 {code} 的范围内（起始 {l.StartingNo}，结束 {(l.EndingNo == "" ? "无" : l.EndingNo)}）");
        return no;
    }

    /// BC NoIsWithinValidRange: compared as text, same non-digit characters as the starting no., not shorter / longer.
    static bool InRange(string no, string start, string end)
    {
        if (no == "") return false;
        if (start != "" && (string.CompareOrdinal(no, start) < 0 || no.Length < start.Length)) return false;
        if (end != "" && (string.CompareOrdinal(no, end) > 0 || no.Length > end.Length)) return false;
        return start == "" || Regex.Replace(start, @"\d", "") == Regex.Replace(no, @"\d", "");
    }

    /// BC CalculateOpen: open while the next number would still be within the ending no.
    public static bool CalcOpen(NoSeriesLine l)
    {
        if (l.EndingNo == "" || l.LastNoUsed == "") return true;
        if (string.CompareOrdinal(l.LastNoUsed, l.EndingNo) >= 0 || l.LastNoUsed.Length > l.EndingNo.Length) return false;
        if (l.IncrementBy > 1)
        {
            var next = GlBook.IncStr(l.LastNoUsed, l.IncrementBy);
            if (string.CompareOrdinal(next, l.EndingNo) > 0 || next.Length > l.EndingNo.Length) return false;
        }
        return true;
    }

    /// BC PeekNextNo: the number the series would give on the date, without taking it.
    public string PeekNo(string code, DateTime date) => NextOf(code, SeriesLine(code, date));

    /// BC GetNextNo: take the next number (the line's last no. used and last date used move on). `touch` remembers the line first
    /// (GlBook.Touch: a failed or previewed posting gives the number back).
    public string TakeNo(string code, DateTime date, Action<NoSeriesLine>? touch = null)
    {
        var l = SeriesLine(code, date);
        var no = NextOf(code, l);
        touch?.Invoke(l);
        l.LastNoUsed = no;
        l.LastDateUsed = date;
        l.Open = CalcOpen(l);
        if (l.EndingNo != "" && l.WarningNo != "" && string.CompareOrdinal(no, l.WarningNo) >= 0)
            NoSeriesWarnings.Add($"编号规则 {code} 快用完了：当前编号 {no}，最后可用编号 {l.EndingNo}");
        return no;
    }

    /// BC TestManual: a typed number needs 手工编号. With a document no. it is the posting check's wording.
    public void TestManual(string code, string? documentNo = null, DateTime? date = null)
    {
        if (string.IsNullOrEmpty(code) || Series(code).ManualNos) return;
        throw new ArgumentException(documentNo == null
            ? $"不能手工输入编号。要手工输入，请在编号规则 {code} 上勾选「手工编号」（BC：Manual Nos.）"
            : $"按编号规则 {code} 的设置，过账单据 {documentNo} 之前还有单据要先过账：单据编号要接着编号规则的下一个编号 {PeekOrBlank(code, date ?? Clock ?? DateTime.Today)}（或在编号规则上勾选「手工编号」，或用「重新编号」）");
    }

    string PeekOrBlank(string code, DateTime date)
    {
        try { return PeekNo(code, date); } catch (ArgumentException) { return "（取不到）"; }
    }

    /// The number of a new record (BC InitSeries / TestManual on the No. field): a typed number needs 手工编号 and must be free;
    /// otherwise the series' next number, which needs 默认编号.
    public string NewNo(string key, DateTime date, string? typed, Func<string, bool> exists, Action<NoSeriesLine>? touch = null)
    {
        var code = SetupSeries(key);
        if (!string.IsNullOrWhiteSpace(typed))
        {
            TestManual(code);
            var no = typed.Trim();
            if (exists(no)) throw new ArgumentException($"编号 {no} 已经存在");
            return no;
        }
        if (!Series(code).DefaultNos)
            throw new ArgumentException($"不能自动分配编号。要自动分配，请在编号规则 {code} 上勾选「默认编号」（BC：Default Nos.）");
        var next = TakeNo(code, date, touch);
        if (exists(next)) throw new ArgumentException($"编号规则 {code} 的下一个编号 {next} 已经被用了：把编号规则行的「上次使用编号」改到已用编号之后");
        return next;
    }
}

public partial class GlBook
{
    /// BC's IncStr: the last group of digits in the text, plus by, keeping its width ("VIN0999" + 1 = "VIN1000").
    public static string IncStr(string s, int by = 1)
    {
        var m = Regex.Match(s, @"(\d+)(?!.*\d)");
        if (!m.Success) throw new ArgumentException($"「{s}」里没有数字，不能递增（BC：IncStr 要求编号里有数字）");
        var n = System.Numerics.BigInteger.Parse(m.Value) + by;
        if (n < 0) throw new ArgumentException($"「{s}」不能再减");
        var digits = n.ToString().PadLeft(m.Value.Length, '0');
        return s[..m.Index] + digits + s[(m.Index + m.Length)..];
    }

    /// Take a number inside a posting / unit of work: a rollback (failed write, preview) gives it back.
    public string TakeNo(string code, DateTime date) => M.TakeNo(code, date, l => Touch(l));

    public string? TryPeekNo(string? code, DateTime date)
    {
        if (string.IsNullOrEmpty(code)) return null;
        try { return M.PeekNo(code, date); } catch (ArgumentException) { return null; }
    }
}
