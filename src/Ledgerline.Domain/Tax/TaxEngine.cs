namespace Ledgerline.Prototypes.GeneralLedger;

// Purely configurable tax engine:
// 1. Tax is a first-class master entity (immutable Id, editable Code): defines rate, amount type (Percent / Division / Fixed / FullTax),
//    price-included, compound (IncludeBaseAmount), trigger (Invoice / Payment / TaxPayment), and Repartition lines (account + report tags).
// 2. FiscalPosition maps an item's default taxes for specific counterparties (e.g., Export -> 0%, Foreign vendor -> PP36 + PND54).
// 3. Document lines carry a list of Tax Ids (multi-tax + compound tax evaluated in Sequence order). Zero 2D posting-group matrices.

public enum TaxUse { Sale, Purchase }
public enum TaxDoc { Invoice, CreditMemo }
public enum TaxScope { Both, Sale, Purchase }
public enum TaxCategory { Vat, Wht, Other }
public enum TaxAmountType { Percent, Division, Fixed, FullTax }
public enum TaxTrigger { Invoice, Payment, TaxPayment }

public static class TaxText
{
    public static string Text(this TaxUse u) => u == TaxUse.Sale ? "销售" : "采购";
    public static string Text(this TaxDoc d) => d == TaxDoc.Invoice ? "发票" : "贷项通知单";
    public static string Text(this TaxScope s) => s switch { TaxScope.Sale => "销售", TaxScope.Purchase => "采购", _ => "通用" };
    public static string Text(this TaxCategory c) => c switch { TaxCategory.Wht => "预扣税", TaxCategory.Other => "其他税", _ => "增值税" };
    public static string Text(this TaxAmountType t) => t switch
    {
        TaxAmountType.Division => "倒算比例", TaxAmountType.Fixed => "固定税额", TaxAmountType.FullTax => "全额税", _ => "百分比"
    };
    public static string Text(this TaxTrigger t) => t switch
    {
        TaxTrigger.Payment => "收付款时实现", TaxTrigger.TaxPayment => "缴税时实现", _ => "开票时实现"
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
    public static TaxScope ParseScope(string? s) => s switch
    {
        null or "" or "both" or "通用" => TaxScope.Both, "sale" or "sales" or "销售" => TaxScope.Sale, "purchase" or "采购" => TaxScope.Purchase,
        _ => throw new ArgumentException($"适用范围看不懂：{s}（both / sale / purchase）")
    };
    public static TaxCategory ParseCategory(string? s) => s switch
    {
        null or "" or "vat" or "增值税" => TaxCategory.Vat, "wht" or "预扣税" => TaxCategory.Wht, "other" or "其他" or "其他税" => TaxCategory.Other,
        _ => throw new ArgumentException($"税种分类看不懂：{s}（vat / wht / other）")
    };
    public static TaxAmountType ParseAmountType(string? s) => s switch
    {
        null or "" or "percent" or "normal" or "百分比" or "普通" => TaxAmountType.Percent,
        "division" or "倒算" or "倒算比例" => TaxAmountType.Division,
        "fixed" or "固定" or "固定税额" => TaxAmountType.Fixed,
        "full" or "full-tax" or "full-vat" or "全额税" => TaxAmountType.FullTax,
        _ => throw new ArgumentException($"计税方式看不懂：{s}（percent / division / fixed / full-tax）")
    };
    public static TaxTrigger ParseTrigger(string? s) => s switch
    {
        null or "" or "invoice" or "none" or "开票" or "开票时实现" or "无" => TaxTrigger.Invoice,
        "payment" or "收付款" or "收付款时实现" => TaxTrigger.Payment,
        "tax-payment" or "缴税" or "缴税时实现" => TaxTrigger.TaxPayment,
        _ => throw new ArgumentException($"实现时机看不懂：{s}（invoice / payment / tax-payment）")
    };
}

/// 分配行 (Repartition Line): a % of the tax amount → G/L account, with report tags.
/// Negative % implements reverse charge purely via data (+100% input VAT, −100% VAT owed).
/// AccountId == 0 means post into the line's own account (non-deductible tax into cost).
public class TaxRep
{
    public TaxUse Use { get; set; }
    public TaxDoc Doc { get; set; }
    public decimal Percent { get; set; } = 100;
    public int AccountId { get; set; }
    public bool NonDeductible { get; set; }
    public bool Unrealized { get; set; }
    public List<string> Tags { get; set; } = new();

    public bool IsNonDeductible => Use == TaxUse.Purchase && (NonDeductible || AccountId == 0);
}

/// Purely configurable Tax master record (replaces BC's VAT/WHT Posting Setup matrices).
public class Tax : IMasterEntity
{
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public TaxScope Scope { get; set; } = TaxScope.Both;
    public TaxCategory Category { get; set; } = TaxCategory.Vat;
    public TaxAmountType AmountType { get; set; } = TaxAmountType.Percent;
    /// Decimal rate (e.g. 0.13 for 13%), or fixed amount per unit when AmountType == Fixed.
    public decimal Rate { get; set; }
    public bool PriceIncluded { get; set; }
    /// Compound tax (税上加税): when true, this tax's amount is added to the base for subsequent taxes in Sequence order.
    public bool IncludeBaseAmount { get; set; }
    public int Sequence { get; set; } = 10;
    public TaxTrigger Trigger { get; set; } = TaxTrigger.Invoice;
    public int UnrealizedSalesAccountId { get; set; }
    public int UnrealizedPurchAccountId { get; set; }
    /// Tax-payment form (e.g. PP36) that realizes Trigger == TaxPayment entries.
    public string TaxPaymentForm { get; set; } = "";
    /// Reporting metadata for WHT certificates / schedules (e.g. PND53, PND3, FCT, WHT-R).
    public string ReturnForm { get; set; } = "";
    public string RevenueType { get; set; } = "";
    public List<TaxRep> Repartition { get; set; } = new();
    public string Clause { get; set; } = "";
    public bool Blocked { get; set; }

    public string Label => string.IsNullOrEmpty(Name) ? Code : $"{Code} {Name}";
    public bool IsWithholding => Category == TaxCategory.Wht;
    public bool IsReverseCharge => Repartition.Any(r => r.Percent < 0);

    public List<TaxRep> Reps(TaxUse use, TaxDoc doc)
    {
        var own = Repartition.Where(r => r.Use == use && r.Doc == doc).ToList();
        return own.Count > 0 || doc == TaxDoc.Invoice ? own : Repartition.Where(r => r.Use == use && r.Doc == TaxDoc.Invoice).ToList();
    }

    public int SalesAccountId => Reps(TaxUse.Sale, TaxDoc.Invoice).FirstOrDefault(r => r.Percent > 0)?.AccountId ?? 0;
    public int PurchaseAccountId => Reps(TaxUse.Purchase, TaxDoc.Invoice).FirstOrDefault(r => r.Percent > 0 && !r.IsNonDeductible)?.AccountId ?? 0;
    public int ReverseChargeAccountId => Reps(TaxUse.Purchase, TaxDoc.Invoice).FirstOrDefault(r => r.Percent < 0)?.AccountId ?? 0;
    public decimal NonDeductiblePercent => Reps(TaxUse.Purchase, TaxDoc.Invoice).Where(r => r.IsNonDeductible).Sum(r => r.Percent);
    public int PayableAccountId => Repartition.FirstOrDefault(r => r.Use == TaxUse.Purchase)?.AccountId ?? 0;
    public int PrepaidAccountId => Repartition.FirstOrDefault(r => r.Use == TaxUse.Sale)?.AccountId ?? 0;
}

/// One mapping rule inside a FiscalPosition: maps a source Tax (or wildcard SourceTaxId == 0 for a category) to DestTaxId (null = drop tax).
public class FiscalPositionTaxMap
{
    public int SourceTaxId { get; set; }
    public TaxCategory? SourceCategory { get; set; }
    public int? DestTaxId { get; set; }
}

/// 税务映射规则 (Fiscal Position): automatically transforms default item taxes for export customers, foreign vendors, individuals, customs, etc.
public class FiscalPosition : IMasterEntity
{
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public List<FiscalPositionTaxMap> TaxMaps { get; set; } = new();

    public List<Tax> MapTaxes(IEnumerable<Tax> sourceTaxes, BcMaster m)
    {
        var result = new List<Tax>();
        foreach (var src in sourceTaxes)
        {
            var map = TaxMaps.FirstOrDefault(x => x.SourceTaxId == src.Id)
                   ?? TaxMaps.FirstOrDefault(x => x.SourceTaxId == 0 && (x.SourceCategory == null || x.SourceCategory == src.Category));
            if (map == null)
            {
                if (result.All(x => x.Id != src.Id)) result.Add(src);
                continue;
            }
            if (map.DestTaxId is int destId && m.Tax(destId) is { } dest && result.All(x => x.Id != dest.Id))
                result.Add(dest);
        }
        return result;
    }
}

/// One repartition line's result. Base and Amount are positive for a normal invoice line and carry the sign of the line's %.
public record TaxPart(int Index, TaxRep Rep, decimal Base, decimal Amount)
{
    public VatEntryType EntryType => (Rep.Use == TaxUse.Purchase) == (Amount > 0 || (Amount == 0 && Rep.Percent >= 0)) ? VatEntryType.Purchase : VatEntryType.Sale;
}

/// What the engine works out for one tax on a line.
public record TaxCalc(Tax Tax, TaxUse Use, TaxDoc Doc, decimal LineAmount, decimal Base, decimal TaxAmount, List<TaxPart> Parts, bool FullTax)
{
    /// Net tax charged to customer / payable to vendor on top of base (a reverse charge's +100% / −100% cancels to 0).
    public decimal Charged => Parts.Sum(p => p.Amount);
    /// Non-deductible share that posts into the line's own cost account.
    public decimal IntoLine => Parts.Where(p => p.Rep.IsNonDeductible && p.Rep.AccountId == 0).Sum(p => p.Amount);
}

/// Combined result of evaluating all invoice-time taxes on one line (supports multi-tax + compound tax).
public record LineTaxResult(decimal NetAmount, List<TaxCalc> Calcs)
{
    public decimal Charged => Calcs.Sum(c => c.Charged);
    public decimal IntoLine => Calcs.Sum(c => c.IntoLine);
    public bool FullTax => Calcs.Any(c => c.FullTax);
}

public static class TaxEngine
{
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

    /// Compute a single tax on an amount.
    public static TaxCalc Compute(Tax t, TaxUse use, TaxDoc doc, decimal amount, decimal qty = 1, bool amountIncludesTax = false, decimal? fullTaxBase = null)
    {
        var reps = t.Reps(use, doc);
        if (fullTaxBase != null && t.AmountType != TaxAmountType.FullTax)
            throw new ArgumentException($"计税基数只能填在全额税的行上（{t.Code} 的计税方式是{t.AmountType.Text()}，基数由系统算）");
        if (t.AmountType == TaxAmountType.FullTax)
            return new(t, use, doc, amount, fullTaxBase ?? 0, amount, Split(reps, fullTaxBase ?? 0, amount), true);
        if (t.AmountType == TaxAmountType.Fixed)
        {
            var fxTax = Money.VatRound(Math.Abs(qty) * t.Rate);
            var fxBase = amountIncludesTax || t.PriceIncluded ? amount - fxTax : amount;
            return new(t, use, doc, amount, fxBase, fxTax, Split(reps, fxBase, fxTax), false);
        }
        // Reverse charge on a sale: buyer accounts for VAT; seller reports base only.
        var rate = t.IsReverseCharge && use == TaxUse.Sale ? 0 : t.Rate;
        decimal bas, tax;
        if (t.AmountType == TaxAmountType.Division)
        {
            tax = Money.VatRound(amount * rate);
            bas = amountIncludesTax || t.PriceIncluded ? amount - tax : amount;
        }
        else if ((amountIncludesTax || t.PriceIncluded) && !t.IsReverseCharge)
        {
            // 四舍五入 rounds the base (the tax is what's left); 向上 / 向下 round the tax itself.
            var exact = amount * rate / (1 + rate);
            tax = Money.VatNearest ? amount - Money.Round(amount / (1 + rate)) : Money.VatRound(exact);
            bas = amount - tax;
        }
        else
        {
            bas = amount;
            tax = Money.VatRound(amount * rate);
        }
        if (rate == 0) tax = 0;
        var parts = Split(reps, bas, tax);
        if (rate == 0 && t.IsReverseCharge) parts = parts.Where(p => p.Rep.Percent > 0).Take(1).ToList();
        return new(t, use, doc, amount, bas, tax, parts, false);
    }

    /// Compute a list of invoice-time taxes on a line in Sequence order (supports multi-tax + compound tax).
    public static LineTaxResult ComputeAll(IEnumerable<Tax> taxes, TaxUse use, TaxDoc doc, decimal amount, decimal qty = 1,
        bool amountIncludesTax = false, decimal? fullTaxBase = null)
    {
        var ordered = taxes.Where(t => !t.IsWithholding).OrderBy(t => t.Sequence).ThenBy(t => t.Id).ToList();
        if (ordered.Count == 0)
        {
            if (fullTaxBase != null) throw new ArgumentException("计税基数只能填在有全额税的行上");
            return new(amount, []);
        }
        if (ordered.Count == 1)
        {
            var c = Compute(ordered[0], use, doc, amount, qty, amountIncludesTax, fullTaxBase);
            return new(c.FullTax ? 0 : c.Base, [c]);
        }
        // Multi-tax: peel price-included taxes first to find the net base, then evaluate in Sequence order (compound taxes add to running base).
        var baseAmt = amount;
        var inclPct = ordered.Where(t => (amountIncludesTax || t.PriceIncluded) && !t.IsReverseCharge && t.AmountType == TaxAmountType.Percent).Sum(t => t.Rate);
        var inclFix = ordered.Where(t => (amountIncludesTax || t.PriceIncluded) && t.AmountType == TaxAmountType.Fixed).Sum(t => Money.Round(Math.Abs(qty) * t.Rate));
        if (inclPct > 0 || inclFix > 0) baseAmt = Money.Round((amount - inclFix) / (1 + inclPct));

        var runningBase = baseAmt;
        var calcs = new List<TaxCalc>();
        foreach (var t in ordered)
        {
            var c = Compute(t, use, doc, runningBase, qty, amountIncludesTax: false, fullTaxBase: t.AmountType == TaxAmountType.FullTax ? fullTaxBase : null);
            calcs.Add(c);
            if (t.IncludeBaseAmount) runningBase += c.TaxAmount;
        }
        return new(calcs.Any(c => c.FullTax) ? 0 : baseAmt, calcs);
    }
}
