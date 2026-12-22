using System.Text.RegularExpressions;
using Xunit;
using Xunit.Abstractions;

namespace Ledgerline.Tests;

/// <summary>
/// Strict Red-Light TDD Contract Tests covering verified feature gaps between the
/// 13 Rust module crates under <c>crates/modules/</c> and the C# port under
/// <c>src/Ledgerline.Modules/</c> (and <c>src/Ledgerline.Core/</c>).
///
/// Every <c>[Fact]</c> represents one individual missing capability, inspects real C#
/// source files, fails RED today, and turns GREEN automatically once implemented.
/// </summary>
public sealed class RustModulesParityContractTests
{
    private readonly ITestOutputHelper _output;

    public RustModulesParityContractTests(ITestOutputHelper output) => _output = output;

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Ledgerline.slnx")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new InvalidOperationException("Could not locate Ledgerline.slnx from test base directory.");
    }

    private static string SrcRoot => Path.Combine(FindRepoRoot(), "src");
    private static string ModulesRoot => Path.Combine(SrcRoot, "Ledgerline.Modules");
    private static string CoreRoot => Path.Combine(SrcRoot, "Ledgerline.Core");

    private static List<(string RelPath, string Text)> ReadSourceCsFiles(params string[] moduleNames)
    {
        var results = new List<(string RelPath, string Text)>();
        var dirs = moduleNames.Length > 0
            ? moduleNames.Select(m => Path.Combine(ModulesRoot, m)).Where(Directory.Exists).ToList()
            : [ModulesRoot, CoreRoot];

        foreach (var dir in dirs)
        {
            foreach (var file in Directory.EnumerateFiles(dir, "*.cs", SearchOption.AllDirectories)
                         .OrderBy(p => p, StringComparer.Ordinal))
            {
                var rel = Path.GetRelativePath(SrcRoot, file);
                if (rel.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)
                    || rel.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                results.Add((rel, File.ReadAllText(file)));
            }
        }

        return results;
    }

    private void AssertParityPatternPresent(string rustRef, string expectedCSharp, string pattern, params string[] moduleNames)
    {
        var regex = new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        var files = ReadSourceCsFiles(moduleNames);
        var hit = files.FirstOrDefault(f => regex.IsMatch(f.Text));
        if (!string.IsNullOrEmpty(hit.RelPath))
        {
            _output.WriteLine($"PASS [{rustRef}] matched in {hit.RelPath}");
            return;
        }

        Assert.Fail(
            $"MISSING RUST PARITY: Rust `{rustRef}` has no matching C# implementation. " +
            $"Expected: {expectedCSharp} (pattern: `{pattern}`).");
    }

    // -------------------------------------------------------------------------
    // Tier 1: Critical Audit / Duplicate-Document / Bank-Draft Integrity Guards
    // -------------------------------------------------------------------------

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "RustParity")]
    [Trait("Tier", "Tier1")]
    [Trait("Area", "Bank")]
    public void Bank_ClaimsInOtherOpenDrafts_GuardMustExist()
        => AssertParityPatternPresent(
            "crates/modules/bank/core/src/worksheet/draft.rs::claims_in_other_open_drafts",
            "Guard checking whether bank ledger entries are already claimed in another open reconciliation draft",
            @"ClaimsInOtherOpenDrafts|claims_in_other_open_drafts|claimed.*other.*draft",
            "Bank");

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "RustParity")]
    [Trait("Tier", "Tier1")]
    [Trait("Area", "Bank")]
    public void Bank_CheckStatementPrecision_GuardMustExist()
        => AssertParityPatternPresent(
            "crates/modules/bank/core/src/format/precision.rs::check_statement_precision",
            "Statement line decimal precision check rejecting over-precision bank statement amounts",
            @"CheckStatementPrecision|check_statement_precision",
            "Bank");

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "RustParity")]
    [Trait("Tier", "Tier1")]
    [Trait("Area", "Sales")]
    public void Sales_CheckDuplicateExternalDocNo_GuardMustExist()
        => AssertParityPatternPresent(
            "crates/modules/sales/core/src/setup/lookup.rs::check_duplicate_external_doc_no",
            "Duplicate external document number validation on sales document posting",
            @"CheckDuplicateExternalDocNo|duplicate.*external.*doc",
            "Sales");

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "RustParity")]
    [Trait("Tier", "Tier1")]
    [Trait("Area", "Purchases")]
    public void Purchases_CheckDuplicateExternalDocNo_GuardMustExist()
        => AssertParityPatternPresent(
            "crates/modules/purchases/core/src/setup/lookup.rs::check_duplicate_external_doc_no",
            "Duplicate external document number validation on purchase document posting",
            @"CheckDuplicateExternalDocNo|duplicate.*external.*doc",
            "Purchases");

    // -------------------------------------------------------------------------
    // Tier 3: Assets
    // -------------------------------------------------------------------------

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "RustParity")]
    [Trait("Tier", "Tier3")]
    [Trait("Area", "Assets")]
    public void Assets_MainAssetComponents_AndTotalsMustExist()
        => AssertParityPatternPresent(
            "crates/modules/assets/core/src/fa_books/planning.rs::set_component_of_main_asset / main_asset_totals",
            "Main-asset component assignment and aggregated main-asset book totals",
            @"ComponentOfMainAsset|MainAssetTotals",
            "Assets");

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "RustParity")]
    [Trait("Tier", "Tier3")]
    [Trait("Area", "Assets")]
    public void Assets_CountSheet_GenerateAndPostScrapMustExist()
        => AssertParityPatternPresent(
            "crates/modules/assets/core/src/fa_books/documents.rs::generate_fa_count_sheet / post_fa_count_scrap",
            "Fixed asset physical count sheet generation and scrap posting workflow",
            @"FaCountSheet|GenerateFaCountSheet|PostFaCountScrap",
            "Assets");

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "RustParity")]
    [Trait("Tier", "Tier3")]
    [Trait("Area", "Assets")]
    public void Assets_Days360Calendar_HelpersMustExist()
        => AssertParityPatternPresent(
            "crates/modules/assets/core/src/fa_books/calendar.rs::days_360 / calculate_date_360",
            "30/360 depreciation calendar date arithmetic helpers",
            @"Days360|CalculateDate360|Yesterday360|Tomorrow360",
            "Assets");

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "RustParity")]
    [Trait("Tier", "Tier3")]
    [Trait("Area", "Assets")]
    public void Assets_IndexFixedAsset_RevaluationMustExist()
        => AssertParityPatternPresent(
            "crates/modules/assets/core/src/fa_books/custom.rs::index_fixed_asset",
            "Fixed asset indexation posting method",
            @"IndexFixedAsset|index_fixed_asset",
            "Assets");

    // -------------------------------------------------------------------------
    // Tier 3: Bank
    // -------------------------------------------------------------------------

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "RustParity")]
    [Trait("Tier", "Tier3")]
    [Trait("Area", "Bank")]
    public void Bank_DeduplicateAgainstLedger_MustExist()
        => AssertParityPatternPresent(
            "crates/modules/bank/core/src/format/dedup.rs::deduplicate_against_ledger",
            "Deduplication of imported statement lines against already posted bank ledger entries",
            @"DeduplicateAgainstLedger|deduplicate_against_ledger",
            "Bank");

    // -------------------------------------------------------------------------
    // Tier 3: Inventory
    // -------------------------------------------------------------------------

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "RustParity")]
    [Trait("Tier", "Tier3")]
    [Trait("Area", "Inventory")]
    public void Inventory_TransferRoute_ManagementMustExist()
        => AssertParityPatternPresent(
            "crates/modules/inventory/core/src/transfer_order/route.rs::put_transfer_route / transfer_routes",
            "Transfer route setup mapping from-location/to-location/in-transit/shipping-agent defaults",
            @"TransferRoute|put_transfer_route|GetTransferRoute",
            "Inventory");

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "RustParity")]
    [Trait("Tier", "Tier3")]
    [Trait("Area", "Inventory")]
    public void Inventory_UndoTransferShipmentOrReceipt_MustExist()
        => AssertParityPatternPresent(
            "crates/modules/inventory/core/src/transfer_order/undo.rs::undo_transfer_shipment / undo_transfer_receipt",
            "Reversal/undo operations for posted transfer shipments and receipts",
            @"UndoTransferShipment|UndoTransferReceipt",
            "Inventory");

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "RustParity")]
    [Trait("Tier", "Tier3")]
    [Trait("Area", "Inventory")]
    public void Inventory_BinReplenishment_AndPutAwaySuggestionMustExist()
        => AssertParityPatternPresent(
            "crates/modules/inventory/core/src/wms/bins.rs::suggest_put_away_bin / calculate_bin_replenishment",
            "WMS bin replenishment calculation and put-away bin suggestion",
            @"CalculateBinReplenishment|SuggestPutAwayBin",
            "Inventory", "Wms");

    // -------------------------------------------------------------------------
    // Tier 3: Mfg
    // -------------------------------------------------------------------------

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "RustParity")]
    [Trait("Tier", "Tier3")]
    [Trait("Area", "Mfg")]
    public void Mfg_SubcontractWorksheet_AndSettlementMustExist()
        => AssertParityPatternPresent(
            "crates/modules/mfg/core/src/subcontract/ops.rs::calculate_subcontract_worksheet / post_subcontract_receipt",
            "Subcontracting worksheet calculation, receipt posting, and invoice settlement",
            @"SubcontractWorksheet|PostSubcontractReceipt|PostSubcontractInvoice",
            "Mfg");

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "RustParity")]
    [Trait("Tier", "Tier3")]
    [Trait("Area", "Mfg")]
    public void Mfg_PhantomBom_ExplosionMustExist()
        => AssertParityPatternPresent(
            "crates/modules/mfg/core/src/bom_ext.rs::explode_bom_with_phantoms",
            "Phantom BOM flag and recursive explosion through phantom sub-assemblies",
            @"PhantomBom|IsPhantom|ExplodeBomWithPhantoms",
            "Mfg");

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "RustParity")]
    [Trait("Tier", "Tier3")]
    [Trait("Area", "Mfg")]
    public void Mfg_CarryOutPlanningMessages_MustExist()
        => AssertParityPatternPresent(
            "crates/modules/mfg/core/src/planning/carry_out.rs::carry_out_planning_messages",
            "Execution engine converting MRP planning action messages into orders",
            @"CarryOutPlanningMessages|carry_out_planning_messages",
            "Mfg");

    // -------------------------------------------------------------------------
    // Tier 3: PaymentRecon
    // -------------------------------------------------------------------------

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "RustParity")]
    [Trait("Tier", "Tier3")]
    [Trait("Area", "PaymentRecon")]
    public void PaymentRecon_OpenDocumentCandidates_MustExist()
        => AssertParityPatternPresent(
            "crates/modules/payment_recon/core/src/post.rs::open_document_candidates",
            "Candidate lookup returning open AR/AP documents eligible for payment reconciliation",
            @"OpenDocumentCandidates|open_document_candidates",
            "PaymentRecon");

    // -------------------------------------------------------------------------
    // Tier 3: Pricing
    // -------------------------------------------------------------------------

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "RustParity")]
    [Trait("Tier", "Tier3")]
    [Trait("Area", "Pricing")]
    public void Pricing_FindBestPriceInUom_MustExist()
        => AssertParityPatternPresent(
            "crates/modules/pricing/core/src/calc.rs::find_best_price_in_uom",
            "Unit-of-measure-aware best price resolver",
            @"FindBestPriceInUom|find_best_price_in_uom",
            "Pricing");

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "RustParity")]
    [Trait("Tier", "Tier3")]
    [Trait("Area", "Pricing")]
    public void Pricing_FindBestLineDiscount_MustExist()
        => AssertParityPatternPresent(
            "crates/modules/pricing/core/src/calc.rs::find_best_line_discount",
            "Best line discount resolver matching item/customer/group/date/qty tiers",
            @"FindBestLineDiscount|find_best_line_discount",
            "Pricing");

    // -------------------------------------------------------------------------
    // Tier 3: Projects
    // -------------------------------------------------------------------------

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "RustParity")]
    [Trait("Tier", "Tier3")]
    [Trait("Area", "Projects")]
    public void Projects_IndentProjectTasks_HierarchyMustExist()
        => AssertParityPatternPresent(
            "crates/modules/projects/core/src/project_full/tasks.rs::indent_project_tasks",
            "Project task WBS indentation/hierarchy recalculation and roll-up totals",
            @"IndentProjectTasks|indent_project_tasks",
            "Projects");

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "RustParity")]
    [Trait("Tier", "Tier3")]
    [Trait("Area", "Projects")]
    public void Projects_CalculatedWipPlan_PostingMustExist()
        => AssertParityPatternPresent(
            "crates/modules/projects/core/src/project_full/wip_plan.rs::calculate_project_wip_plan / post_calculated_wip_to_gl",
            "Structured WIP calculation plan preview and posting to GL",
            @"CalculateProjectWipPlan|PostCalculatedWipToGl",
            "Projects");

    // -------------------------------------------------------------------------
    // Tier 3: Purchases
    // -------------------------------------------------------------------------

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "RustParity")]
    [Trait("Tier", "Tier3")]
    [Trait("Area", "Purchases")]
    public void Purchases_RequisitionWorksheet_LowStockAndCarryOutMustExist()
        => AssertParityPatternPresent(
            "crates/modules/purchases/core/src/procurement/requisition.rs::populate_requisition_from_low_stock / carry_out_requisition_lines",
            "Requisition worksheet auto-population from low stock and carry-out to POs",
            @"PopulateRequisitionFromLowStock|CarryOutRequisitionLines",
            "Purchases");

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "RustParity")]
    [Trait("Tier", "Tier3")]
    [Trait("Area", "Purchases")]
    public void Purchases_GenerateVendorRemittances_MustExist()
        => AssertParityPatternPresent(
            "crates/modules/purchases/payables/core/src/payment_journal/suggest.rs::generate_remittance_advice / generate_vendor_remittances",
            "Vendor remittance advice generation for suggested/posted payment batches",
            @"GenerateRemittanceAdvice|generate_vendor_remittances",
            "Purchases");

    // -------------------------------------------------------------------------
    // Tier 3: Resources
    // -------------------------------------------------------------------------

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "RustParity")]
    [Trait("Tier", "Tier3")]
    [Trait("Area", "Resources")]
    public void Resources_CapacityOnDate_AndPriceProfitRecalcMustExist()
        => AssertParityPatternPresent(
            "crates/modules/resources/core/src/resource.rs::resource_capacity_on / set_resource_capacity / recalculate_price_profit",
            "Date-based resource capacity tracking and unit price/profit recalculation",
            @"ResourceCapacityOn|SetResourceCapacity|RecalculatePriceProfit",
            "Resources");

    // -------------------------------------------------------------------------
    // Tier 3: Sales
    // -------------------------------------------------------------------------

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "RustParity")]
    [Trait("Tier", "Tier3")]
    [Trait("Area", "Sales")]
    public void Sales_CombineShipmentsBatch_MustExist()
        => AssertParityPatternPresent(
            "crates/modules/sales/core/src/fulfillment/combine.rs::list_uninvoiced_shipment_lines / combine_shipments_batch",
            "Batch combining of uninvoiced sales shipments into consolidated sales invoices",
            @"CombineShipmentsBatch|ListUninvoicedShipmentLines|PostCombinedInvoice",
            "Sales");

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "RustParity")]
    [Trait("Tier", "Tier3")]
    [Trait("Area", "Sales")]
    public void Sales_VatRateChange_UtilityMustExist()
        => AssertParityPatternPresent(
            "crates/modules/sales/core/src/vat_rate_change.rs::run_vat_rate_change",
            "Bulk VAT rate change conversion utility for open sales documents",
            @"RunVatRateChange|vat_rate_change",
            "Sales");

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "RustParity")]
    [Trait("Tier", "Tier3")]
    [Trait("Area", "Sales")]
    public void Sales_AssembleToOrder_ShipmentAndUndoMustExist()
        => AssertParityPatternPresent(
            "crates/modules/sales/core/src/fulfillment/ato.rs::init_or_sync_ato_for_sales_order / post_sales_shipment_with_ato",
            "Assemble-to-Order (ATO) linkage syncing sales order shipments and undo reversals",
            @"InitOrSyncAtoForSalesOrder|PostSalesShipmentWithAto|UndoSalesShipmentWithAto",
            "Sales");

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "RustParity")]
    [Trait("Tier", "Tier3")]
    [Trait("Area", "Sales")]
    public void Sales_CreateReturnRelatedDocuments_MustExist()
        => AssertParityPatternPresent(
            "crates/modules/sales/core/src/negative_lines.rs::create_return_related_documents",
            "Automated generation of return-related credit/replacement documents from negative lines",
            @"CreateReturnRelatedDocuments|create_return_related_documents",
            "Sales");

    // -------------------------------------------------------------------------
    // Tier 3: Service
    // -------------------------------------------------------------------------

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "RustParity")]
    [Trait("Tier", "Tier3")]
    [Trait("Area", "Service")]
    public void Service_SlaDeadlineBoard_EvaluationMustExist()
        => AssertParityPatternPresent(
            "crates/modules/service/core/src/dispatch/sla.rs::compute_sla_response_deadline / evaluate_sla_board",
            "SLA response deadline calculation and breach evaluation board",
            @"ComputeSlaResponseDeadline|EvaluateSlaBoard|SlaBoard",
            "Service");

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "RustParity")]
    [Trait("Tier", "Tier3")]
    [Trait("Area", "Service")]
    public void Service_TroubleshootingGuide_AndFaultDiagnosisMustExist()
        => AssertParityPatternPresent(
            "crates/modules/service/core/src/equipment/warranty.rs::register_troubleshooting_guide / record_fault_diagnosis",
            "Troubleshooting guides and fault-resolution diagnosis recording on service orders",
            @"TroubleshootingGuide|RecordFaultDiagnosis",
            "Service");

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "RustParity")]
    [Trait("Tier", "Tier3")]
    [Trait("Area", "Service")]
    public void Service_PrepaidContractRevenueDeferral_MustExist()
        => AssertParityPatternPresent(
            "crates/modules/service/core/src/contract_ext/deferral.rs::post_prepaid_contract_invoice / recognize_prepaid_revenue_month",
            "Prepaid service contract invoicing and monthly deferred revenue recognition",
            @"PostPrepaidContractInvoice|RecognizePrepaidRevenueMonth",
            "Service");

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "RustParity")]
    [Trait("Tier", "Tier3")]
    [Trait("Area", "Service")]
    public void Service_ChangeContractCustomer_WorkflowMustExist()
        => AssertParityPatternPresent(
            "crates/modules/service/core/src/contract_ext/customer_change.rs::change_contract_customer",
            "Workflow transferring an active service contract to a new customer",
            @"ChangeContractCustomer|change_contract_customer",
            "Service");

    // -------------------------------------------------------------------------
    // Tier 3: Tax
    // -------------------------------------------------------------------------

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "RustParity")]
    [Trait("Tier", "Tier3")]
    [Trait("Area", "Tax")]
    public void Tax_TurnoverTax_CalculationMustExist()
        => AssertParityPatternPresent(
            "crates/modules/tax/core/src/turnover.rs::calc_turnover_tax",
            "Turnover/gross-receipts tax calculation helper",
            @"CalcTurnoverTax|turnover_tax",
            "Tax");

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "RustParity")]
    [Trait("Tier", "Tier3")]
    [Trait("Area", "Tax")]
    public void Tax_ChangeVatDate_WorkflowMustExist()
        => AssertParityPatternPresent(
            "crates/modules/tax/core/src/vat_date.rs::change_vat_date",
            "Controlled VAT reporting date change workflow on posted VAT entries",
            @"ChangeVatDate|change_vat_date",
            "Tax");

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "RustParity")]
    [Trait("Tier", "Tier3")]
    [Trait("Area", "Tax")]
    public void Tax_DetectAffectedPeriods_OnFilingMustExist()
        => AssertParityPatternPresent(
            "crates/modules/tax/core/src/filing/ops.rs::detect_affected_periods",
            "Detection of prior/overlapping tax filing periods affected by late postings or date changes",
            @"DetectAffectedPeriods|detect_affected_periods",
            "Tax");

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "RustParity")]
    [Trait("Tier", "Tier3")]
    [Trait("Area", "Tax")]
    public void Tax_BuildVatListing_ReportMustExist()
        => AssertParityPatternPresent(
            "crates/modules/tax/core/src/listing.rs::build_vat_listing / build_vat_listing_with_gl",
            "Statutory VAT listing builder with GL tie-out and filtering",
            @"BuildVatListing|build_vat_listing",
            "Tax");
}
