using Ledgerline.Domain.BcConfig;
using Ledgerline.Domain.GeneralLedger;

namespace Ledgerline.Application.Seeding;

/// The switch values a company template writes into a new book: G/L / Sales and receivables / Purchases and payables / Inventory setup.
/// Every switch is written here, so a book never depends on a value appearing later. docs/setup-switches.md lists them.
public static class SetupSwitches
{
    /// SME values. unrealizedVat: the country's VAT has codes recognised on payment / tax payment.
    /// bankRec: the Bank reconciliation module is on (off by default). invLevel / tradeLevel / moduleLevel:
    /// inventory / party and trade / module feature levels (Standard by default). moduleOn: module features turned on on top of the level.
    public static Action<BcMaster> Sme(bool unrealizedVat = false, bool bankRec = false,
        FeatureLevel invLevel = FeatureLevel.Standard, FeatureLevel tradeLevel = FeatureLevel.Standard,
        FeatureLevel moduleLevel = FeatureLevel.Standard, ModuleFeature[]? moduleOn = null) => m =>
    {
        var g = m.GlSetup;
        g.RegisterTime = false;
        g.CheckGlAccountUsage = true;
        g.InvoiceRoundingPrecision = 1m / (decimal)Math.Pow(10, Math.Clamp(m.Company.AmountDecimals, 0, 6));
        g.InvRoundingType = VatRoundingType.Nearest;
        g.UnrealizedVatEnabled = unrealizedVat;
        g.VatRoundingType = VatRoundingType.Nearest;

        var s = m.SalesSetup;
        s.ExactCostReversingMandatory = true;
        s.CreditLimitWarning = true;
        s.BlockOverCreditLimit = false;
        s.OverdueWarning = true;
        s.StockoutWarning = true;
        s.InvoiceRounding = true;
        s.DefaultShipmentOnInvoice = true;
        s.ReturnReceiptOnCreditMemo = true;
        s.AllowDirectCreditMemo = true;
        s.AllowDirectDebitNote = true;
        s.CopyCommentsToInvoice = true;
        s.ExtDocNoMandatory = false;
        s.CheckPrepmtWhenPosting = false;
        s.DefaultQtyToShip = DefaultQtyMode.Remainder;

        var p = m.PurchaseSetup;
        p.ExactCostReversingMandatory = true;
        p.ExtDocNoMandatory = true;
        p.ReceiptOnInvoice = true;
        p.ReturnShipmentOnCreditMemo = true;
        p.AllowDirectCreditMemo = true;
        p.AllowDirectDebitNote = true;
        p.StrictPurchasePricing = false;
        p.InvoiceRounding = true;
        p.CopyCommentsToInvoice = true;
        p.CheckPrepmtWhenPosting = false;
        p.DefaultQtyToReceive = DefaultQtyMode.Remainder;

        var i = m.InvSetup;
        i.LocationMandatory = false;
        i.PreventNegativeInventory = false;
        i.DefaultCostingMethod = CostingMethod.Average;
        i.VariantMandatoryIfExists = false;
        m.WriteInvLevel(invLevel);
        m.WriteTradeLevel(tradeLevel);
        m.WriteModuleLevel(moduleLevel);
        foreach (var f in moduleOn ?? []) m.ModuleFeaturesOff.Remove(f);

        // Module switches: Bank reconciliation off unless the template asks for it.
        m.ModulesOff.Remove(BookModule.BankRec);
        if (!bankRec) m.ModulesOff.Add(BookModule.BankRec);

        m.SetupsWritten = true;
    };
}
