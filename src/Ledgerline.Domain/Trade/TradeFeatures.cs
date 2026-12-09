using Ledgerline.Domain.Reporting;

namespace Ledgerline.Domain.GeneralLedger;

/// 往来与购销功能开关 (应收应付 + 销售采购): parts a book can leave off, from simple use (local currency, invoices straight
/// away, credit memos straight away) to the full set. Off = new use is refused; data already there stays.
/// A feature that data still uses can't be turned off.
public enum TradeFeature
{
    MultiCurrency, PaymentDiscount, PaymentTolerance, Reminders, Prepayment,
    Orders, PriceLists, ReturnOrders, BlanketOrders, Requisitions, DropShipment
}

public static class TradeFeatureText
{
    public static string Text(this TradeFeature f) => f switch
    {
        TradeFeature.MultiCurrency => "多币种",
        TradeFeature.PaymentDiscount => "付款折扣",
        TradeFeature.PaymentTolerance => "付款容差",
        TradeFeature.Reminders => "催款单与罚息单",
        TradeFeature.Prepayment => "预付款发票",
        TradeFeature.Orders => "订单与收发货",
        TradeFeature.PriceLists => "价格表与价格规则",
        TradeFeature.ReturnOrders => "退货订单",
        TradeFeature.BlanketOrders => "一揽子订单",
        TradeFeature.Requisitions => "采购申请",
        _ => "直运"
    };

    public static TradeFeature ParseFeature(string s) => FeatureSwitches.Parse<TradeFeature>(s, Text, "往来与购销");

    /// The features a level turns on. 简单: none. 标准: 多币种、付款折扣、催款、订单、价格表、退货订单. 完整: all.
    public static HashSet<TradeFeature> On(FeatureLevel l) => l switch
    {
        FeatureLevel.Simple => [],
        FeatureLevel.Standard => [TradeFeature.MultiCurrency, TradeFeature.PaymentDiscount, TradeFeature.Reminders,
            TradeFeature.Orders, TradeFeature.PriceLists, TradeFeature.ReturnOrders],
        _ => Enum.GetValues<TradeFeature>().ToHashSet()
    };
}

public partial class BcMaster
{
    /// 往来与购销功能开关: the features turned off in this book (none listed = all on).
    public List<TradeFeature> TradeFeaturesOff { get; set; } = new();
    public bool TradeFeatureOn(TradeFeature f) => !TradeFeaturesOff.Contains(f);

    /// Refuses when the feature is off.
    public void RequireTradeFeature(TradeFeature f, string? what = null)
    {
        if (!TradeFeatureOn(f))
            throw new Ledgerline.Domain.Platform.ValidationDomainException(
                $"没有开「{f.Text()}」{(what == null ? "" : $"：{what}")}（在设置 · 往来与购销功能开关里打开）");
    }

    public FeatureLevel CurrentTradeLevel => FeatureSwitches.LevelOf<TradeFeature>(TradeFeaturesOff, TradeFeatureText.On);

    /// Writes a level's switches with no checks: for a new book, before it has data.
    public void WriteTradeLevel(FeatureLevel l) => TradeFeaturesOff = FeatureSwitches.OffAt<TradeFeature>(l, TradeFeatureText.On);

    /// A currency other than the book's own ("" = the book's own).
    public bool IsForeign(string? currency) => !string.IsNullOrEmpty(currency) && !currency.Equals(Company.Currency, StringComparison.OrdinalIgnoreCase);

    /// 多币种 off: a contact, bank account or document can only be in the book's currency.
    public void CheckCurrency(string? currency, string what)
    {
        if (IsForeign(currency)) RequireTradeFeature(TradeFeature.MultiCurrency, $"{what}不能用外币 {currency}");
    }
}

public partial class GlBook
{
    /// What in this book still uses a feature (empty = nothing; it can be turned off). Blanket orders, requisitions and
    /// drop shipments live in the trade service, so its caller adds those.
    public List<string> TradeFeatureUse(TradeFeature f)
    {
        var m = M;
        var few = FeatureSwitches.Few;
        var s = m.SalesSetup;
        var p = m.PurchaseSetup;
        return f switch
        {
            TradeFeature.MultiCurrency => few(m.Contacts.Where(c => m.IsForeign(c.Currency)).Select(c => $"往来方 {c.Name}（{c.Currency}）")
                .Concat(m.BankAccounts.Where(b => m.IsForeign(b.Currency)).Select(b => $"银行账户 {b.Code}（{b.Currency}）"))
                .Concat(CvEntries.ScanAll().Any(e => e.Open && m.IsForeign(e.Currency)) ? ["还有未结清的外币往来分录"] : [])),
            TradeFeature.PaymentDiscount => few(m.PaymentTermsList.Where(t => t.DiscountPct != 0).Select(t => $"付款条件 {t.Code}（折扣 {t.DiscountPct:0.##}%）")),
            TradeFeature.PaymentTolerance => m.PaymentTolerancePct != 0 || m.MaxPaymentTolerance != 0
                ? [$"付款容差 {m.PaymentTolerancePct:0.##}% / 最多 {m.MaxPaymentTolerance:N2}（先改成 0）"] : [],
            TradeFeature.Reminders => few(Reminders.Concat(FinChargeMemos).Where(r => !r.Issued).Select(r => $"未发出的 {r.No}")),
            TradeFeature.Prepayment => few(m.Orders.Where(o => o.Status == OrderStatus.Open && o.PrepaymentPct > 0).Select(o => $"带预付款的未完成订单 {o.No}")),
            TradeFeature.Orders => few(m.Orders.Where(o => o.Status == OrderStatus.Open).Select(o => $"未完成订单 {o.No}")
                .Concat(!s.DefaultShipmentOnInvoice ? ["销售设置「开票时默认自动发货」是关的（关了订单就开不了发票）"] : [])
                .Concat(!p.ReceiptOnInvoice ? ["采购设置「开票时默认自动收货」是关的（关了订单就开不了发票）"] : [])),
            TradeFeature.PriceLists => m.PriceLines.Count > 0 ? [$"已有 {m.PriceLines.Count} 条价格"] : [],
            TradeFeature.ReturnOrders => few(m.ReturnOrders.Where(o => o.Status == ReturnOrderStatus.Open).Select(o => $"未完成退货订单 {o.No}")
                .Concat(!s.ReturnReceiptOnCreditMemo ? ["销售设置「贷项通知单时自动退货收货」是关的"] : [])
                .Concat(!p.ReturnShipmentOnCreditMemo ? ["采购设置「贷项通知单时自动退货发货」是关的"] : [])),
            _ => []
        };
    }

    /// Turn features on or off together; other: what the caller knows still uses a feature (blanket orders, requisitions, drop shipments).
    public void SetTradeFeatures(IReadOnlyDictionary<TradeFeature, bool> want, Func<TradeFeature, List<string>>? other = null) =>
        FeatureSwitches.Set(M, M.TradeFeaturesOff, want, f => [.. TradeFeatureUse(f), .. other?.Invoke(f) ?? []], TradeFeatureText.Text, "往来与购销功能开关");
}
