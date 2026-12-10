using Ledgerline.Domain.Reporting;

namespace Ledgerline.Domain.GeneralLedger;

/// Party and trade feature switches (receivables and payables + sales and purchases): parts a book can leave off, from simple use (local currency, invoices straight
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
        TradeFeature.MultiCurrency => L.T("Multiple currencies"),
        TradeFeature.PaymentDiscount => L.T("Payment discount"),
        TradeFeature.PaymentTolerance => L.T("Payment tolerance"),
        TradeFeature.Reminders => L.T("Reminders and finance charge memos"),
        TradeFeature.Prepayment => L.T("Prepayment invoices"),
        TradeFeature.Orders => L.T("Orders and receipts/shipments"),
        TradeFeature.PriceLists => L.T("Price lists and price rules"),
        TradeFeature.ReturnOrders => L.T("Return order"),
        TradeFeature.BlanketOrders => L.T("Blanket orders"),
        TradeFeature.Requisitions => L.T("Purchase requisitions"),
        _ => L.T("Drop shipment")
    };

    public static TradeFeature ParseFeature(string s) => FeatureSwitches.Parse<TradeFeature>(s, Text, L.T("Customers/vendors and sales/purchases"));

    /// The features a level turns on. Simple: none. Standard: multiple currencies, payment discounts, reminders, orders, price lists, return orders. Full: all.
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
    /// Party and trade feature switches: the features turned off in this book (none listed = all on).
    public List<TradeFeature> TradeFeaturesOff { get; set; } = new();
    public bool TradeFeatureOn(TradeFeature f) => !TradeFeaturesOff.Contains(f);

    /// Refuses when the feature is off.
    public void RequireTradeFeature(TradeFeature f, string? what = null)
    {
        if (!TradeFeatureOn(f))
            throw new Ledgerline.Domain.Platform.ValidationDomainException(
                L.T("\"{0}\" {1} is not turned on (turn it on under Settings · Customer/vendor and sales/purchase feature switches)", f.Text(), (what == null ? "" : L.T(": {0}", what))));
    }

    public FeatureLevel CurrentTradeLevel => FeatureSwitches.LevelOf<TradeFeature>(TradeFeaturesOff, TradeFeatureText.On);

    /// Writes a level's switches with no checks: for a new book, before it has data.
    public void WriteTradeLevel(FeatureLevel l) => TradeFeaturesOff = FeatureSwitches.OffAt<TradeFeature>(l, TradeFeatureText.On);

    /// A currency other than the book's own ("" = the book's own).
    public bool IsForeign(string? currency) => !string.IsNullOrEmpty(currency) && !currency.Equals(Company.Currency, StringComparison.OrdinalIgnoreCase);

    /// Multiple currencies off: a contact, bank account or document can only be in the book's currency.
    public void CheckCurrency(string? currency, string what)
    {
        if (IsForeign(currency)) RequireTradeFeature(TradeFeature.MultiCurrency, L.T("{0} cannot use foreign currency {1}", what, currency));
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
            TradeFeature.MultiCurrency => few(m.Contacts.ScanAll().Where(c => m.IsForeign(c.Currency)).Select(c => L.T("Customer/vendor {0} ({1})", c.Name, c.Currency))
                .Concat(m.BankAccounts.Where(b => m.IsForeign(b.Currency)).Select(b => L.T("Bank account {0} ({1})", b.Code, b.Currency)))
                .Concat(CvEntries.OpenCurrencies().Any(c => m.IsForeign(c)) ? [L.T("There are still open foreign-currency customer/vendor entries")] : [])),
            TradeFeature.PaymentDiscount => few(m.PaymentTermsList.Where(t => t.DiscountPct != 0).Select(t => L.T("Payment terms {0} (discount {1:0.##}%)", t.Code, t.DiscountPct))),
            TradeFeature.PaymentTolerance => m.PaymentTolerancePct != 0 || m.MaxPaymentTolerance != 0
                ? [L.T("Payment tolerance {0:0.##}% / at most {1:N2} (change it to 0 first)", m.PaymentTolerancePct, m.MaxPaymentTolerance)] : [],
            TradeFeature.Reminders => few(Reminders.Unissued().Concat(FinChargeMemos.Unissued()).Select(r => L.T("Unissued {0}", r.No))),
            TradeFeature.Prepayment => few(m.Orders.ScanAll().Where(o => o.Status == OrderStatus.Open && o.PrepaymentPct > 0).Select(o => L.T("Open orders with prepayments {0}", o.No))),
            TradeFeature.Orders => few(m.Orders.Open().Select(o => L.T("Open orders {0}", o.No))
                .Concat(!s.DefaultShipmentOnInvoice ? [L.T("\"Ship automatically when invoicing\" is off in sales setup (orders cannot be invoiced while it is off)")] : [])
                .Concat(!p.ReceiptOnInvoice ? [L.T("\"Receive automatically when invoicing\" is off in purchase setup (orders cannot be invoiced while it is off)")] : [])),
            TradeFeature.PriceLists => m.PriceLines.Count > 0 ? [L.T("Already has {0} prices", m.PriceLines.Count)] : [],
            TradeFeature.ReturnOrders => few(m.ReturnOrders.Open().Select(o => L.T("Open return orders {0}", o.No))
                .Concat(!s.ReturnReceiptOnCreditMemo ? [L.T("\"Receive returns automatically on credit memos\" is off in sales setup")] : [])
                .Concat(!p.ReturnShipmentOnCreditMemo ? [L.T("\"Ship returns automatically on credit memos\" is off in purchase setup")] : [])),
            _ => []
        };
    }

    /// Turn features on or off together; other: what the caller knows still uses a feature (blanket orders, requisitions, drop shipments).
    public void SetTradeFeatures(IReadOnlyDictionary<TradeFeature, bool> want, Func<TradeFeature, List<string>>? other = null) =>
        FeatureSwitches.Set(M, M.TradeFeaturesOff, want, f => [.. TradeFeatureUse(f), .. other?.Invoke(f) ?? []], TradeFeatureText.Text, L.T("Customer/vendor and sales/purchase feature switches"));
}
