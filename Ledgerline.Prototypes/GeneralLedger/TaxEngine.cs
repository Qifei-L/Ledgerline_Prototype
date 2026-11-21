namespace Ledgerline.Prototypes.GeneralLedger;

// One tax system. BC's structure decides WHICH tax applies: VAT bus. posting group (customer / vendor) × VAT prod. posting group
// (item or line) → one VAT Posting Setup row (WHT the same way: WHT bus × WHT prod → WHT Posting Setup row).
// Odoo's repartition lines decide WHERE the tax goes: each line takes a % of the tax amount to an account (blank = the document
// line's own account, i.e. into the cost) and carries report tags. VAT entries (and WHT entries) are written per repartition line
// and carry its tags; the VAT statement adds them up by tag (or by BC's bus/prod filters) and by formulas.

/// 用途: sales documents or purchase documents.
public enum TaxUse { Sale, Purchase }
/// 单据: invoice or credit memo (a credit memo uses the invoice lines when it has none of its own).
public enum TaxDoc { Invoice, CreditMemo }
/// 未实现增值税类型 (Unrealized VAT Type): none; realized when the invoice is paid (Odoo: cash basis);
/// realized when a later tax-payment document is posted (e.g. Thai PP36: input VAT credited when the PP36 VAT is paid).
public enum UnrealizedType { None, Payment, TaxPayment }

public static class TaxText
{
    public static string Text(this TaxUse u) => u == TaxUse.Sale ? "销售" : "采购";
    public static string Text(this TaxDoc d) => d == TaxDoc.Invoice ? "发票" : "贷项通知单";
    public static string Text(this UnrealizedType t) => t switch
    {
        UnrealizedType.Payment => "收付款时实现", UnrealizedType.TaxPayment => "缴税时实现", _ => "无"
    };

    public static TaxUse ParseUse(string? s) => s switch
    {
        "sale" or "sales" or "销售" => TaxUse.Sale, "purchase" or "采购" => TaxUse.Purchase,
        _ => throw new ArgumentException($"用途看不懂：{s}（sale / purchase）")
    };
    public static TaxDoc ParseDoc(string? s) => s switch
    {
        null or "" or "invoice" or "发票" => TaxDoc.Invoice, "credit-memo" or "creditmemo" or "贷项通知单" => TaxDoc.CreditMemo,
        _ => throw new ArgumentException($"单据看不懂：{s}（invoice / credit-memo）")
    };
    public static UnrealizedType ParseUnrealized(string? s) => s switch
    {
        null or "" or "none" or "无" => UnrealizedType.None, "payment" or "收付款时实现" => UnrealizedType.Payment,
        "tax-payment" or "缴税时实现" => UnrealizedType.TaxPayment,
        _ => throw new ArgumentException($"未实现增值税类型看不懂：{s}（none / payment / tax-payment）")
    };
}

/// 分配行 (repartition line): a % of the tax amount → an account, with report tags.
/// Percent may be negative (reverse charge: +100% input VAT, −100% VAT owed). AccountId 0 = the document line's own account
/// (the tax becomes part of the cost: non-deductible). Unrealized: on a row with an unrealized VAT type, this line waits on the
/// unrealized account until it is realized.
public class TaxRep
{
    public TaxUse Use { get; set; }
    public TaxDoc Doc { get; set; }
    public decimal Percent { get; set; } = 100;
    public int AccountId { get; set; }
    /// 不可抵扣: the share is not reclaimable (posted to AccountId, or into the line's cost when AccountId is 0).
    public bool NonDeductible { get; set; }
    public bool Unrealized { get; set; }
    public List<string> Tags { get; set; } = new();

    public bool IsNonDeductible => Use == TaxUse.Purchase && (NonDeductible || AccountId == 0);
}

/// One repartition line's result. Base and Amount are positive for a normal invoice line and carry the sign of the line's %.
public record TaxPart(int Index, TaxRep Rep, decimal Base, decimal Amount)
{
    /// Which side of the VAT ledger it lands on: a positive purchase share is purchase VAT; a negative one is VAT owed (sale side).
    public VatEntryType EntryType => (Rep.Use == TaxUse.Purchase) == ((Negated ? Amount < 0 : Amount > 0) || (Amount == 0 && Rep.Percent >= 0)) ? VatEntryType.Purchase : VatEntryType.Sale;
    /// A share of a negative document line (a prepayment deduction, PurchaseDocs.cs): worked out on the positive amount and turned
    /// around, so it stays on its own side of the VAT ledger with a negative base and amount (BC).
    public bool Negated { get; init; }
}

/// What the engine works out for one document line on one setup row.
public record TaxCalc(TaxUse Use, TaxDoc Doc, decimal LineAmount, decimal Base, decimal Tax, List<TaxPart> Parts, bool FullVat)
{
    /// The same calculation for the negative amount (see TaxPart.Negated).
    public TaxCalc Negate() => this with
    {
        LineAmount = -LineAmount, Base = -Base, Tax = -Tax,
        Parts = Parts.Select(p => p with { Base = -p.Base, Amount = -p.Amount, Negated = true }).ToList()
    };
    /// What the customer pays / the vendor charges on top of the base (a reverse charge's +100% / −100% cancel out).
    public decimal Charged => Parts.Sum(p => p.Amount);
    /// The non-deductible share that goes into the line's own account (cost).
    public decimal IntoLine => Parts.Where(p => p.Rep.IsNonDeductible && p.Rep.AccountId == 0).Sum(p => p.Amount);
}

public static class TaxEngine
{
    /// Split a base and a tax over repartition lines. Each share is rounded (half away from zero); what rounding leaves over goes to
    /// the biggest line of the same sign, so the positive lines add up to exactly +base / +tax when their % add up to 100.
    public static List<TaxPart> Split(List<TaxRep> reps, decimal bas, decimal tax)
    {
        var parts = reps.Select((r, i) => new TaxPart(i, r, Money.Round(bas * r.Percent / 100), Money.Round(tax * r.Percent / 100))).ToList();
        foreach (var sign in new[] { 1, -1 })
        {
            var group = parts.Where(p => Math.Sign(p.Rep.Percent) == sign).ToList();
            if (group.Count < 2 || group.Sum(p => p.Rep.Percent) != sign * 100) continue;
            var big = group.OrderByDescending(p => Math.Abs(p.Rep.Percent)).First();
            var i = parts.IndexOf(big);
            parts[i] = big with { Base = big.Base + (sign * bas - group.Sum(p => p.Base)), Amount = big.Amount + (sign * tax - group.Sum(p => p.Amount)) };
        }
        return parts;
    }

    /// The tax on one line. amount = the line amount (qty × price). Price-included rows (or a journal line, whose amount
    /// always includes VAT) peel the tax off: tax = amount − amount ÷ (1 + rate), or with 倒算 (division) tax = amount × rate.
    /// fullVatBase: the base stated on a full-VAT line (the line amount is all VAT; the base is only reported on the VAT entries).
    public static TaxCalc Compute(VatSetup s, TaxUse use, TaxDoc doc, decimal amount, bool amountIncludesTax = false, decimal? fullVatBase = null)
    {
        var reps = s.Reps(use, doc);
        if (fullVatBase != null && s.CalcType != VatCalcType.FullVat)
            throw new ArgumentException($"增值税基数只能填在全额税的行上（{s.Code} 的计算类型是{s.CalcType.Text()}，基数由系统算）");
        if (s.CalcType == VatCalcType.FullVat)
            return new(use, doc, amount, fullVatBase ?? 0, amount, Split(reps, fullVatBase ?? 0, amount), true);
        // Reverse charge on a sale: the customer accounts for the VAT; the seller reports the base only.
        var rate = s.CalcType == VatCalcType.ReverseCharge && use == TaxUse.Sale ? 0 : s.Rate;
        decimal bas, tax;
        if (amountIncludesTax || s.PriceIncluded)
        {
            tax = s.Division ? Money.Round(amount * rate) : amount - Money.Round(amount / (1 + rate));
            bas = amount - tax;
        }
        else { bas = amount; tax = Money.Round(amount * rate); }
        if (rate == 0) tax = 0;
        var parts = Split(reps, bas, tax);
        // Reverse charge on a sale: one share carrying the base, no tax.
        if (rate == 0 && s.CalcType == VatCalcType.ReverseCharge) parts = parts.Where(p => p.Rep.Percent > 0).Take(1).ToList();
        return new(use, doc, amount, bas, tax, parts, false);
    }
}
