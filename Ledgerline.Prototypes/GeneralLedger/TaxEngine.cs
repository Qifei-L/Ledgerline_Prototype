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
    public static string Text(this TaxAmountType t) => t switch { TaxAmountType.Fixed => "固定金额", TaxAmountType.Division => "倒算", _ => "百分比" };
    public static TaxAmountType ParseAmountType(string? s) => s switch
    {
        null or "" or "percent" or "百分比" => TaxAmountType.Percent, "fixed" or "固定金额" => TaxAmountType.Fixed, "division" or "倒算" => TaxAmountType.Division,
        _ => throw new ArgumentException($"计算方式看不懂：{s}（百分比 / 固定金额 / 倒算）")
    };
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

    public TaxRep Clone() => new() { Use = Use, Doc = Doc, Percent = Percent, AccountId = AccountId, NonDeductible = NonDeductible, Unrealized = Unrealized, Tags = Tags.ToList() };

    /// The lines for a document: its own lines, else the invoice lines (a credit memo's amounts carry the opposite sign).
    public static List<TaxRep> For(List<TaxRep> all, TaxUse use, TaxDoc doc)
    {
        var own = all.Where(r => r.Use == use && r.Doc == doc).ToList();
        return own.Count > 0 || doc == TaxDoc.Invoice ? own : all.Where(r => r.Use == use && r.Doc == TaxDoc.Invoice).ToList();
    }
}

/// 计算方式 of a tax in a group: 百分比 (base × rate), 固定金额 (rate per unit of quantity), 倒算 (Odoo's division:
/// base × rate ÷ (1 − rate), i.e. rate of the amount including that tax).
public enum TaxAmountType { Percent, Fixed, Division }

/// 税组里的一个税 (Odoo: one tax of a group of taxes). A VAT posting setup row may hold an ordered list of these instead of its own
/// single tax: document lines still pick one VAT prod. posting group (BC), the row computes the taxes in order. A tax that
/// 计入后续税的税基 (Odoo: Affects base of subsequent taxes) adds its amount to the base of every tax after it (PLT → VAT,
/// duty → consumption tax → VAT). Each tax has its own repartition lines (accounts and tags) and writes its own VAT entries,
/// marked with its 税种 (TaxType, e.g. VAT / PLT / CT).
public class GroupTax
{
    public string Name { get; set; } = "";
    /// 税种: what kind of tax the entries are (VAT, PLT, ST, CT, ...); the VAT entries carry it.
    public string TaxType { get; set; } = "VAT";
    /// 标识 (Odoo: tax name / BC: VAT Identifier) written on the VAT entries.
    public string Identifier { get; set; } = "";
    /// 百分比 / 倒算: a fraction (0.05 = 5%); 固定金额: an amount per unit of the line's quantity.
    public decimal Rate { get; set; }
    public TaxAmountType AmountType { get; set; }
    public bool AffectsBase { get; set; }
    public List<TaxRep> Repartition { get; set; } = new();

    public List<TaxRep> Reps(TaxUse use, TaxDoc doc) => TaxRep.For(Repartition, use, doc);
    public string RateText => AmountType == TaxAmountType.Fixed ? $"每单位 {Rate:0.####}" : $"{Rate * 100:0.##}%{(AmountType == TaxAmountType.Division ? "（倒算）" : "")}";
    public string Label => $"{(Name == "" ? TaxType : Name)} {RateText}";
    public GroupTax Clone() => new()
    {
        Name = Name, TaxType = TaxType, Identifier = Identifier, Rate = Rate, AmountType = AmountType, AffectsBase = AffectsBase,
        Repartition = Repartition.Select(r => r.Clone()).ToList()
    };
}

/// One repartition line's result. Base and Amount are positive for a normal invoice line and carry the sign of the line's %.
public record TaxPart(int Index, TaxRep Rep, decimal Base, decimal Amount)
{
    /// 税组: which tax of the row's group (1, 2, ...); 0 = the row's own single tax.
    public int TaxNo { get; init; }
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
    /// qty: the line's quantity (only a 固定金额 tax of a group uses it).
    public static TaxCalc Compute(VatSetup s, TaxUse use, TaxDoc doc, decimal amount, bool amountIncludesTax = false, decimal? fullVatBase = null, decimal qty = 0)
    {
        if (s.IsGroup)
        {
            if (fullVatBase != null) throw new ArgumentException($"增值税基数只能填在全额税的行上（{s.Code} 是税组）");
            return ComputeGroup(s, use, doc, amount, amountIncludesTax || s.PriceIncluded, qty);
        }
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

    /// 税组 (Odoo: group of taxes): the taxes in order. Each tax's base = the line's net amount + the taxes before it that
    /// 计入后续税的税基; each is rounded on its own (half away from zero) and split over its own repartition lines.
    /// Price included (the row's 价格含税, or a journal line): the net is solved from the gross (gross = net × k + fixed amounts,
    /// k from the rates and the order), rounded, and the last percentage tax takes what rounding leaves, so net + taxes = gross.
    static TaxCalc ComputeGroup(VatSetup s, TaxUse use, TaxDoc doc, decimal amount, bool included, decimal qty)
    {
        if (s.CalcType != VatCalcType.Normal) throw new ArgumentException($"{s.Code} 是税组：计算类型只能是普通");
        decimal Factor(GroupTax t) => t.AmountType switch
        {
            TaxAmountType.Percent => t.Rate,
            TaxAmountType.Division => t.Rate < 1 ? t.Rate / (1 - t.Rate) : throw new ArgumentException($"{s.Code} 的 {t.Label}：倒算的税率要小于 100%"),
            _ => 0
        };
        decimal Fixed(GroupTax t)
        {
            if (t.AmountType != TaxAmountType.Fixed) return 0;
            if (qty == 0 && t.Rate != 0) throw new ArgumentException($"{s.Code} 的 {t.Label} 按数量计税：这一行没有数量");
            return Money.Round(t.Rate * Math.Abs(qty));
        }
        var net = amount;
        if (included)
        {
            // Every amount as a·net + b, without rounding: base_i, tax_i, and the gross they add up to.
            decimal ba = 1, bb = 0, ta = 0, tb = 0;
            foreach (var t in s.Taxes)
            {
                var (a, b) = (Factor(t) * ba, Factor(t) * bb + Fixed(t));
                ta += a; tb += b;
                if (t.AffectsBase) { ba += a; bb += b; }
            }
            net = Money.Round((amount - tb) / (1 + ta));
        }
        var amounts = new List<(decimal Base, decimal Tax)>();
        var extra = 0m;
        foreach (var t in s.Taxes)
        {
            var bas = net + extra;
            var tax = t.AmountType == TaxAmountType.Fixed ? Fixed(t) : Money.Round(bas * Factor(t));
            amounts.Add((bas, tax));
            if (t.AffectsBase) extra += tax;
        }
        if (included && amount - net - amounts.Sum(x => x.Tax) is var left && left != 0)
        {
            var i = s.Taxes.FindLastIndex(t => t.AmountType != TaxAmountType.Fixed && t.Rate != 0);
            if (i < 0) net += left; else amounts[i] = (amounts[i].Base, amounts[i].Tax + left);
        }
        var parts = new List<TaxPart>();
        for (var i = 0; i < s.Taxes.Count; i++)
            parts.AddRange(Split(s.Taxes[i].Reps(use, doc), amounts[i].Base, amounts[i].Tax).Select(p => p with { TaxNo = i + 1 }));
        return new(use, doc, amount, net, amounts.Sum(x => x.Tax), parts, false);
    }
}

/// One tax of a group (setup request): percent = % for 百分比 / 倒算, the amount per unit for 固定金额 (amountType fixed).
public record GroupTaxReq(string Name, string TaxType, decimal Percent, List<TaxRepReq> Repartition, string? AmountType = null,
    bool AffectsBase = false, string? Identifier = null);

/// 税组 setup (Odoo's group of taxes on a BC VAT posting setup row): put, check, describe.
public static class TaxGroups
{
    /// Make the row (VAT bus × VAT prod) a group of these taxes, in order; the row is created when missing.
    public static VatSetup Put(BcMaster m, string bus, string prod, List<GroupTaxReq> taxes, string? identifier = null, string? clause = null)
    {
        if (taxes.Count == 0) throw new ArgumentException("税组至少要有一个税");
        var v = m.VatSetups.FirstOrDefault(x => x.VatBus == bus && x.VatProd == prod) ?? GlOps.PutVatSetup(m, new VatSetupReq(bus, prod, 0, VatIdentifier: identifier));
        var before = Text(m, v);
        var list = taxes.Select(t => new GroupTax
        {
            Name = t.Name, TaxType = t.TaxType, Identifier = t.Identifier ?? t.TaxType, AmountType = TaxText.ParseAmountType(t.AmountType),
            Rate = TaxText.ParseAmountType(t.AmountType) == TaxAmountType.Fixed ? t.Percent : t.Percent / 100, AffectsBase = t.AffectsBase,
            Repartition = GlOps.Reps(m, t.Repartition)
        }).ToList();
        var copy = new VatSetup { VatBus = v.VatBus, VatProd = v.VatProd, CalcType = v.CalcType, Unrealized = v.Unrealized, Taxes = list };
        Validate(copy);
        v.Taxes = list;
        v.Repartition = [];
        if (identifier != null) v.Identifier = identifier;
        if (clause != null) v.Clause = clause;
        Sync(v);
        m.Log("增值税过账设置", $"{bus} × {prod}", "税组", before == "" ? null : before, Text(m, v), before == "" ? "新增" : "修改");
        return v;
    }

    /// A group row's 增值税 % is the combined rate of its taxes (kept in step after every change).
    public static void Sync(VatSetup v)
    {
        if (v.IsGroup) v.Rate = v.GroupRate();
    }

    /// The rules a group keeps (on top of the row's own: unrealized accounts etc. are checked by the caller).
    public static void Validate(VatSetup v)
    {
        if (!v.IsGroup) return;
        if (v.CalcType != VatCalcType.Normal) throw new ArgumentException("税组的计算类型只能是普通（反向征收、全额税用单个税的行）");
        for (var i = 0; i < v.Taxes.Count; i++)
        {
            var t = v.Taxes[i];
            var n = $"税 {i + 1}（{t.Label}）";
            if (t.Rate < 0) throw new ArgumentException($"{n}：税率不能是负数");
            if (t.AmountType != TaxAmountType.Fixed && t.Rate >= 1) throw new ArgumentException($"{n}：税率要小于 100%");
            if (t.TaxType.Trim() == "") throw new ArgumentException($"{n}：要填税种（如 VAT、PLT、CT）");
            for (var j = 0; j < t.Repartition.Count; j++)
            {
                var x = t.Repartition[j];
                var rn = $"{n} 分配行 {j + 1}（{x.Use.Text()}{x.Doc.Text()}）";
                if (x.Percent < -100 || x.Percent > 100) throw new ArgumentException($"{rn}：税额 % 要在 −100 ~ 100");
                if (x.Use == TaxUse.Sale && x.AccountId == 0 && t.Rate != 0) throw new ArgumentException($"{rn}：销售的分配行要有科目（空科目 = 计入本行，只有采购能这样）");
                if (x.Use == TaxUse.Sale && x.NonDeductible) throw new ArgumentException($"{rn}：只有采购的分配行能不可抵扣");
                if (x.Unrealized && v.Unrealized == UnrealizedType.None) throw new ArgumentException($"{rn} 标了未实现：先把未实现增值税类型改成「收付款时实现」或「缴税时实现」");
            }
        }
    }

    public static string TaxText1(BcMaster m, GroupTax t, int no) =>
        $"{no}. {t.Name}（{t.TaxType}）{t.RateText}{(t.AffectsBase ? " · 计入后续税的税基" : "")}：{GlOps.RepText(m, t.Repartition)}";

    public static string Text(BcMaster m, VatSetup v) => string.Join(" ｜ ", v.Taxes.Select((t, i) => TaxText1(m, t, i + 1)));

    /// What a group's lines look like (shown, not enforced).
    public static string Check(VatSetup v)
    {
        var notes = new List<string>();
        for (var i = 0; i < v.Taxes.Count; i++)
        {
            var t = v.Taxes[i];
            foreach (var use in new[] { TaxUse.Sale, TaxUse.Purchase })
            {
                var g = t.Repartition.Where(r => r.Use == use && r.Doc == TaxDoc.Invoice).ToList();
                if (g.Count == 0) { notes.Add($"税 {i + 1} 没有{use.Text()}发票的分配行（{use.Text()}单据上这个税不收）"); continue; }
                if (g.Where(r => r.Percent > 0).Sum(r => r.Percent) is var plus && plus != 100) notes.Add($"税 {i + 1} {use.Text()}发票的正数行合计 {plus:0.##}%，不是 100%");
            }
        }
        if (v.Taxes.Count > 0 && v.Taxes[^1].AffectsBase) notes.Add("最后一个税标了「计入后续税的税基」，后面没有税");
        if (v.Division) notes.Add("税组里的倒算在每个税的计算方式上选；表头的「倒算」不起作用");
        return string.Join("；", notes);
    }
}
