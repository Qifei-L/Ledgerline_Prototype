using Ledgerline.Core.Persistence;
using Ledgerline.Core.Primitives;
using Ledgerline.Modules.Inventory;

namespace Ledgerline.Modules.Reporting;

/// <summary>
/// Pure read-only L5 Reporting facade powered exclusively by parameterized PostgreSQL SQL
/// via IBookContextFactory.ReadSqlAsync (zero EF Core change tracking or full-table in-memory loads).
/// </summary>
public sealed class ReportingService(IBookContextFactory factory)
{
    public List<DatasetSchemaInfo> ListDatasets() => SqlDatasetEngine.ListDatasets();

    public Task<DatasetPageResult> QueryDatasetAsync(CallerContext caller, string code, DatasetQuery query, CancellationToken ct = default) =>
        factory.ReadSqlAsync(caller.BookSchema, (conn, _) => SqlDatasetEngine.QueryAsync(conn, code, query, ct), ct);

    public Task<VatReturnReport> GetVatReturnReportAsync(CallerContext caller, DateOnly from, DateOnly to, CancellationToken ct = default) =>
        factory.ReadSqlAsync(caller.BookSchema, (conn, _) => TaxReports.GetVatReturnAsync(conn, from, to, ct), ct);

    public Task<List<WhtSummaryRow>> GetWhtSummaryReportAsync(CallerContext caller, DateOnly from, DateOnly to, CancellationToken ct = default) =>
        factory.ReadSqlAsync(caller.BookSchema, (conn, _) => TaxReports.GetWhtSummaryAsync(conn, from, to, ct), ct);

    public Task<List<AgingRow>> GetArAgingAsync(CallerContext caller, DateOnly asOf, CancellationToken ct = default) =>
        factory.ReadSqlAsync(caller.BookSchema, (conn, _) => SubledgerReports.GetArAgingAsync(conn, asOf, ct), ct);

    public Task<List<AgingRow>> GetApAgingAsync(CallerContext caller, DateOnly asOf, CancellationToken ct = default) =>
        factory.ReadSqlAsync(caller.BookSchema, (conn, _) => SubledgerReports.GetApAgingAsync(conn, asOf, ct), ct);

    public Task<List<BankPositionRow>> GetBankPositionAsync(CallerContext caller, DateOnly asOf, CancellationToken ct = default) =>
        factory.ReadSqlAsync(caller.BookSchema, (conn, _) => SubledgerReports.GetBankPositionAsync(conn, asOf, ct), ct);

    public Task<List<AssetRegisterRow>> GetAssetRegisterAsync(CallerContext caller, DateOnly asOf, string bookCode = "COMPANY", CancellationToken ct = default) =>
        factory.ReadSqlAsync(caller.BookSchema, (conn, _) => AssetAndInventoryReports.GetAssetRegisterAsync(conn, asOf, bookCode, ct), ct);

    public Task<List<AssetRollforwardRow>> GetAssetRollforwardAsync(CallerContext caller, DateOnly from, DateOnly to, string bookCode = "COMPANY", CancellationToken ct = default) =>
        factory.ReadSqlAsync(caller.BookSchema, (conn, _) => AssetAndInventoryReports.GetAssetRollforwardAsync(conn, from, to, bookCode, ct), ct);

    public Task<List<ItemBalanceRow>> GetInventoryValuationAsync(CallerContext caller, DateOnly asOf, CancellationToken ct = default) =>
        factory.ReadSqlAsync(caller.BookSchema, (conn, _) => AssetAndInventoryReports.GetInventoryValuationAsync(conn, asOf, ct), ct);

    public Task<CashFlowStatementReport> GetCashFlowStatementAsync(CallerContext caller, DateOnly from, DateOnly to, CancellationToken ct = default) =>
        factory.ReadSqlAsync(caller.BookSchema, (conn, _) => CashFlowAndComparativeReports.GetCashFlowStatementAsync(conn, from, to, ct), ct);

    public Task<ComparativePnlReport> GetComparativePnlAsync(CallerContext caller, DateOnly p1From, DateOnly p1To, DateOnly p2From, DateOnly p2To, CancellationToken ct = default) =>
        factory.ReadSqlAsync(caller.BookSchema, (conn, _) => CashFlowAndComparativeReports.GetComparativePnlAsync(conn, p1From, p1To, p2From, p2To, ct), ct);

    public Task<List<InventoryMovementRow>> GetInventoryMovementsAsync(
        CallerContext caller,
        DateOnly from,
        DateOnly to,
        int? itemId = null,
        string? locationCode = null,
        CancellationToken ct = default) =>
        factory.ReadSqlAsync(caller.BookSchema, (conn, _) => AssetAndInventoryReports.GetInventoryMovementsAsync(conn, from, to, itemId, locationCode, ct), ct);

    // ── BC & SAP Audit, Reconciliation, Historical Cutoff & Cost Reports ──────
    public Task<SubledgerGlReconReport> GetArGlReconciliationAsync(CallerContext caller, DateOnly asOf, CancellationToken ct = default) =>
        factory.ReadSqlAsync(caller.BookSchema, (conn, _) => AuditAndCostReports.GetArGlReconciliationAsync(conn, asOf, ct), ct);

    public Task<SubledgerGlReconReport> GetApGlReconciliationAsync(CallerContext caller, DateOnly asOf, CancellationToken ct = default) =>
        factory.ReadSqlAsync(caller.BookSchema, (conn, _) => AuditAndCostReports.GetApGlReconciliationAsync(conn, asOf, ct), ct);

    public Task<SubledgerGlReconReport> GetFaGlReconciliationAsync(CallerContext caller, DateOnly asOf, string bookCode = "COMPANY", CancellationToken ct = default) =>
        factory.ReadSqlAsync(caller.BookSchema, (conn, _) => AuditAndCostReports.GetFaGlReconciliationAsync(conn, asOf, bookCode, ct), ct);

    public Task<List<TradeAccrualCutoffRow>> GetShippedNotInvoicedAsync(CallerContext caller, DateOnly asOf, CancellationToken ct = default) =>
        factory.ReadSqlAsync(caller.BookSchema, (conn, _) => AuditAndCostReports.GetShippedNotInvoicedAsync(conn, asOf, ct), ct);

    public Task<List<TradeAccrualCutoffRow>> GetReceivedNotInvoicedAsync(CallerContext caller, DateOnly asOf, CancellationToken ct = default) =>
        factory.ReadSqlAsync(caller.BookSchema, (conn, _) => AuditAndCostReports.GetReceivedNotInvoicedAsync(conn, asOf, ct), ct);

    public Task<List<SubledgerTrialBalanceRow>> GetCustomerTrialBalanceAsync(CallerContext caller, DateOnly from, DateOnly to, CancellationToken ct = default) =>
        factory.ReadSqlAsync(caller.BookSchema, (conn, _) => AuditAndCostReports.GetCustomerTrialBalanceAsync(conn, from, to, ct), ct);

    public Task<List<SubledgerTrialBalanceRow>> GetVendorTrialBalanceAsync(CallerContext caller, DateOnly from, DateOnly to, CancellationToken ct = default) =>
        factory.ReadSqlAsync(caller.BookSchema, (conn, _) => AuditAndCostReports.GetVendorTrialBalanceAsync(conn, from, to, ct), ct);

    public Task<List<VatStatementRow>> GetVatStatementAsync(CallerContext caller, DateOnly from, DateOnly to, CancellationToken ct = default) =>
        factory.ReadSqlAsync(caller.BookSchema, (conn, _) => AuditAndCostReports.GetVatStatementAsync(conn, from, to, ct), ct);

    public Task<List<FaProjectedValueRow>> GetProjectedValueAsync(CallerContext caller, DateOnly asOf, DateOnly projectTo, string bookCode = "COMPANY", CancellationToken ct = default) =>
        factory.ReadSqlAsync(caller.BookSchema, (conn, _) => AuditAndCostReports.GetProjectedValueAsync(conn, asOf, projectTo, bookCode, ct), ct);

    public Task<List<ProductionCostVarianceRow>> GetProductionCostVarianceAsync(CallerContext caller, DateOnly from, DateOnly to, CancellationToken ct = default) =>
        factory.ReadSqlAsync(caller.BookSchema, (conn, _) => AuditAndCostReports.GetProductionCostVarianceAsync(conn, from, to, ct), ct);

    public Task<List<DimensionBudgetVarianceRow>> GetDimensionBudgetVarianceAsync(CallerContext caller, string budgetName, string dimensionCode, DateOnly from, DateOnly to, CancellationToken ct = default) =>
        factory.ReadSqlAsync(caller.BookSchema, (conn, _) => AuditAndCostReports.GetDimensionBudgetVarianceAsync(conn, budgetName, dimensionCode, from, to, ct), ct);

    public Task<List<GrossMarginAnalysisRow>> GetGrossMarginAnalysisAsync(CallerContext caller, DateOnly from, DateOnly to, CancellationToken ct = default) =>
        factory.ReadSqlAsync(caller.BookSchema, (conn, _) => AuditAndCostReports.GetGrossMarginAnalysisAsync(conn, from, to, ct), ct);

    public Task<List<HistoricalOpenItemRow>> GetOpenItemsAsOfAsync(CallerContext caller, string subledger, DateOnly asOf, CancellationToken ct = default) =>
        factory.ReadSqlAsync(caller.BookSchema, (conn, _) => AuditAndCostReports.GetOpenItemsAsOfAsync(conn, subledger, asOf, ct), ct);

    public Task<List<CompactDocumentJournalRow>> GetDocumentJournalAsync(CallerContext caller, DateOnly from, DateOnly to, CancellationToken ct = default) =>
        factory.ReadSqlAsync(caller.BookSchema, (conn, _) => AuditAndCostReports.GetDocumentJournalAsync(conn, from, to, ct), ct);

    public Task<List<StockRollforwardRow>> GetStockRollforwardAsync(CallerContext caller, DateOnly from, DateOnly to, CancellationToken ct = default) =>
        factory.ReadSqlAsync(caller.BookSchema, (conn, _) => AuditAndCostReports.GetStockRollforwardAsync(conn, from, to, ct), ct);

    public Task<List<FxRevaluationAuditRow>> GetFxRevaluationReportAsync(CallerContext caller, DateOnly from, DateOnly to, CancellationToken ct = default) =>
        factory.ReadSqlAsync(caller.BookSchema, (conn, _) => AuditAndCostReports.GetFxRevaluationReportAsync(conn, from, to, ct), ct);
}
