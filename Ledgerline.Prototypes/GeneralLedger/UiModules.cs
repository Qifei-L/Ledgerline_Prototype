namespace Ledgerline.Prototypes.GeneralLedger;

/// The one list of the desktop's modules: each registers its data sources (UiData*.cs: UiData.Register<Module>) and its writes and
/// runs (UiWrite*.cs: UiWrite<Module>.Register, or UiData.Register<Module>Writes where the handlers share UiData's row helpers).
/// An editable setup list (SetupTable, UiWriteSetupTable.cs) is a source and a write of the same name and registers both at once.
/// Called once from MapUiWrite. The order matters only where a module wraps a source an earlier one registered (it reads the
/// registered source and adds fields): item (purchase tracking, assembly, planning, item card), vendor (vendor card, WHT), customer
/// and journal-batch-lines / journal-lines (WHT), customer-entries (receivables), setup-codes (vendor card base, item card, WHT, 设置).
public static class UiModules
{
    static readonly Action[] All =
    [
        // The base sources others wrap.
        UiData.RegisterItems,
        // 总账
        UiData.RegisterGl, UiData.RegisterJournals, UiWriteJournals.Register, UiData.RegisterNavigate, UiData.RegisterGlHistory,
        UiData.RegisterFinReport, UiData.RegisterFinReportWrites, UiWriteFx.Register,
        // 应收 and sales
        UiData.RegisterReceivables, UiData.RegisterReceivablesWrites, UiData.RegisterSales, UiWriteSales.Register,
        // 应付 and purchasing
        UiData.RegisterPurchasing, UiData.RegisterVendorReports, UiData.RegisterPurchDrafts, UiData.RegisterApprovals,
        UiWritePurchasing.Register, UiWriteApprovals.Register, UiData.RegisterVendorApply, UiWriteVendorApply.Register,
        UiData.RegisterPurchTracking, UiWritePurchTracking.Register, UiWriteVendorEntries.Register,
        UiData.RegisterVendorCard, UiWriteVendorCard.Register, UiData.RegisterPurchPricing, UiData.RegisterPurchPricingWrites,
        // 存货
        UiData.RegisterInventory, UiWriteInventory.Register, UiData.RegisterItemUoms, UiData.RegisterItemUomWrites,
        UiData.RegisterRevaluation, UiWriteRevaluation.Register, UiData.RegisterAssembly, UiWriteAssembly.Register,
        UiData.RegisterWarehouse, UiWriteWarehouse.Register, UiData.RegisterPlanning, UiWritePlanning.Register,
        UiData.RegisterInventoryTracing, UiData.RegisterInventoryPeriodEnd, UiData.RegisterInventoryPeriodEndWrites,
        UiData.RegisterItemCard, UiWriteItemCard.Register,
        // 银行
        UiData.RegisterBank, UiWriteBank.Register, UiData.RegisterCashReceipts, UiWriteCashReceipts.Register,
        // 税务
        UiData.RegisterVat, UiData.RegisterVatWrites, UiData.RegisterWht, UiData.RegisterWhtWrites,
        // 设置 and the shell
        UiData.RegisterSetupPostingWrites, UiData.RegisterSetupInventoryWrites, UiData.RegisterSetupFinanceWrites,
        UiData.RegisterSetup, UiData.RegisterSetupGlWrites, UiData.RegisterSetupCodes, UiData.RegisterNoSeries,
        UiData.RegisterCompanies, UiData.RegisterCompaniesWrites,
    ];

    public static void RegisterAll()
    {
        foreach (var r in All) r();
    }
}
