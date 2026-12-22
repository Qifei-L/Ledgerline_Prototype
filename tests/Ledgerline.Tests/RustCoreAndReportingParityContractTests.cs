using System.Text.RegularExpressions;
using Xunit;

namespace Ledgerline.Tests;

/// <summary>
/// Strict Red-Light Contract &amp; TDD Tests comparing Rust crates
/// <c>crates/{foundation,ledger,reporting,flows,system}</c> against <c>Ledgerline_Prototype/src/</c>.
///
/// One [Fact] per concrete missing feature/gap so each item can be cleared independently.
/// Every test inspects live C# and SQL files under <c>src/</c>, fails RED while unimplemented,
/// and turns GREEN automatically once the corresponding capability is added.
/// </summary>
public sealed class RustCoreAndReportingParityContractTests
{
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

    private static IEnumerable<(string RelPath, string Text)> ReadSrcFiles(string[] extensions, params string[] subDirs)
    {
        var roots = subDirs.Length > 0
            ? subDirs.Select(d => Path.Combine(SrcRoot, d)).Where(Directory.Exists)
            : [SrcRoot];

        var extSet = new HashSet<string>(extensions, StringComparer.OrdinalIgnoreCase);

        foreach (var root in roots)
        {
            foreach (var file in Directory.EnumerateFiles(root, "*.*", SearchOption.AllDirectories)
                         .OrderBy(p => p, StringComparer.Ordinal))
            {
                if (!extSet.Contains(Path.GetExtension(file)))
                    continue;

                var rel = Path.GetRelativePath(SrcRoot, file);
                if (rel.StartsWith("obj" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                    || rel.StartsWith("bin" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                    || rel.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                    || rel.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                yield return (rel, File.ReadAllText(file));
            }
        }
    }

    private static bool AnySrcMatch(string pattern, string[] extensions, params string[] subDirs)
    {
        var regex = new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        return ReadSrcFiles(extensions, subDirs).Any(f => regex.IsMatch(f.Text));
    }

    private static bool AnyCsMatch(string pattern, params string[] subDirs)
        => AnySrcMatch(pattern, [".cs"], subDirs);

    private static bool AnyCsOrSqlMatch(string pattern, params string[] subDirs)
        => AnySrcMatch(pattern, [".cs", ".sql"], subDirs);

    // ══════════════════════════════════════════════════════════════════════════
    // Tier 1 — Subledger / Detailed Ledger / Allocations
    // ══════════════════════════════════════════════════════════════════════════

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "RustParity")]
    [Trait("Tier", "Tier1")]
    [Trait("Area", "Subledger")]
    public void Tier1_Subledger_DetailedCustomerLedgerEntries_MustExist()
    {
        var found = AnyCsOrSqlMatch(
            @"\b(DetailedCustLedgEntry|DetailedCustomerLedgerEntry|DetailedArLedgerEntry|detailed_cust_ledg_entr(?:y|ies))\b",
            "Ledgerline.Modules", "Ledgerline.Core");

        Assert.True(
            found,
            "[RUST PARITY FAIL] Missing Detailed Customer Ledger Entry table/entity. "
            + "Rust ref: crates/ledger/customers/src/detailed/types.rs (DetailedCustLedgEntry, DetailedEntryType, append_detailed). "
            + "Expected C# entity/table tracking initial entries, applications, FX adjustments, and payment discounts per AR ledger entry.");
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "RustParity")]
    [Trait("Tier", "Tier1")]
    [Trait("Area", "Subledger")]
    public void Tier1_Subledger_DetailedVendorLedgerEntries_MustExist()
    {
        var found = AnyCsOrSqlMatch(
            @"\b(DetailedVendorLedgEntry|DetailedVendLedgEntry|DetailedVendorLedgerEntry|DetailedApLedgerEntry|detailed_vend(?:or)?_ledg_entr(?:y|ies))\b",
            "Ledgerline.Modules", "Ledgerline.Core");

        Assert.True(
            found,
            "[RUST PARITY FAIL] Missing Detailed Vendor Ledger Entry table/entity. "
            + "Rust ref: crates/ledger/vendors/src/detailed/types.rs (DetailedVendorLedgEntry, DetailedEntryType, append_detailed). "
            + "Expected C# entity/table tracking initial entries, applications, FX adjustments, and payment discounts per AP ledger entry.");
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "RustParity")]
    [Trait("Tier", "Tier1")]
    [Trait("Area", "Subledger")]
    public void Tier1_Subledger_GlEntrySubledgerColumn_MustExist()
    {
        var found = AnyCsOrSqlMatch(
            @"\b(gl_entry_subledger)\b|ADD\s+COLUMN\s+(?:IF\s+NOT\s+EXISTS\s+)?subledger\b|public\s+string\??\s+Subledger\b",
            "Ledgerline.Modules/Gl", "Ledgerline.Core");

        Assert.True(
            found,
            "[RUST PARITY FAIL] Missing G/L Entry subledger provenance column/property. "
            + "Rust ref: crates/system/book/migrations/0050_gl_entry_subledger.sql (flat_gl_entries.subledger). "
            + "Expected GlEntry to record which subledger originated the entry (e.g. bank_accounts, customers, vendors).");
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "RustParity")]
    [Trait("Tier", "Tier1")]
    [Trait("Area", "Subledger")]
    public void Tier1_Subledger_CustomerApplicationVoucher_MustExist()
    {
        var found = AnyCsOrSqlMatch(
            @"\b(CustomerApplicationVoucher|ArApplicationVoucher|ApplicationVoucher)\b",
            "Ledgerline.Modules/Sales");

        Assert.True(
            found,
            "[RUST PARITY FAIL] Missing Customer Application Voucher document workflow in Sales/. "
            + "Rust ref: crates/ledger/customers/src/application_voucher.rs (ApplicationVoucher, ApplicationVoucherLine, CreateApplicationVoucherRequest). "
            + "Expected draft/update/delete/post/void AR application voucher lifecycle.");
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "RustParity")]
    [Trait("Tier", "Tier1")]
    [Trait("Area", "Subledger")]
    public void Tier1_Subledger_VendorApplicationVoucher_MustExist()
    {
        var found = AnyCsOrSqlMatch(
            @"\b(VendorApplicationVoucher|ApApplicationVoucher|ApplicationVoucher)\b",
            "Ledgerline.Modules/Purchases");

        Assert.True(
            found,
            "[RUST PARITY FAIL] Missing Vendor Application Voucher document workflow in Purchases/. "
            + "Rust ref: crates/ledger/vendors/src/application_voucher.rs (ApplicationVoucher, ApplicationVoucherLine, CreateApplicationVoucherRequest). "
            + "Expected draft/update/delete/post/void AP application voucher lifecycle.");
    }

    // ══════════════════════════════════════════════════════════════════════════
    // Tier 1 — Reversal & Correction
    // ══════════════════════════════════════════════════════════════════════════

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "RustParity")]
    [Trait("Tier", "Tier1")]
    [Trait("Area", "Reversal")]
    public void Tier1_Reversal_GlReversalLinksAndPairs_MustExist()
    {
        var found = AnyCsOrSqlMatch(
            @"\b(GlReversalLink|GlReversalPair|flat_gl_reversal_links|gl_reversal_pairs)\b",
            "Ledgerline.Modules", "Ledgerline.Core");

        Assert.True(
            found,
            "[RUST PARITY FAIL] Missing G/L reversal link table and reversal-pairs view. "
            + "Rust ref: crates/system/book/migrations/0034_gl_reversal_links.sql & 0035_gl_reversal_pairs.sql. "
            + "Expected persistent original-to-reversal transaction linkage table/view.");
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "RustParity")]
    [Trait("Tier", "Tier1")]
    [Trait("Area", "Reversal")]
    public void Tier1_Reversal_GlCorrectionDraftAndPreview_MustExist()
    {
        var found = AnyCsMatch(
            @"\b(PreviewGlReversalAsync|CreateGlCorrectionDraftAsync|PostGlCorrectionDraftAsync|GlReversalPreview)\b",
            "Ledgerline.Modules/Gl", "Ledgerline.Modules/Journals");

        Assert.True(
            found,
            "[RUST PARITY FAIL] Missing G/L reversal preview and correction-draft workflow. "
            + "Rust ref: crates/flows/src/gl_correct.rs (preview_gl_reversal, reverse_voucher_with_mode, create_gl_correction_draft, post_gl_correction_draft). "
            + "Expected preview and draft-based G/L correction operations in Gl/ or Journals/.");
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "RustParity")]
    [Trait("Tier", "Tier1")]
    [Trait("Area", "Reversal")]
    public void Tier1_Reversal_CrossAreaReversalJobs_MustExist()
    {
        var found = AnyCsMatch(
            @"\b(ReversalJob|AreaOwner|ReverseOwnedAsync|DetectReversalBlockersAsync)\b",
            "Ledgerline.Modules", "Ledgerline.Core");

        Assert.True(
            found,
            "[RUST PARITY FAIL] Missing cross-area reversal orchestration / ownership detection. "
            + "Rust ref: crates/flows/src/reversal_jobs.rs (AreaOwner, detect, reverse_owned, blockers). "
            + "Expected unified blocker detection and owning-module dispatch for reversing posted transactions.");
    }

    // ══════════════════════════════════════════════════════════════════════════
    // Tier 1 — DB Triggers & Integrity Guards
    // ══════════════════════════════════════════════════════════════════════════

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "RustParity")]
    [Trait("Tier", "Tier1")]
    [Trait("Area", "DbGuards")]
    public void Tier1_DbGuards_BankEntryInsertGuardTrigger_MustExist()
    {
        var found = AnyCsOrSqlMatch(
            @"\b(flat_bank_entries_insert_guard|trg_bank_entry_insert_guard|BankEntryInsertGuard)\b",
            "Ledgerline.Modules", "Ledgerline.Core");

        Assert.True(
            found,
            "[RUST PARITY FAIL] Missing DB trigger guarding BankEntry inserts require a linked G/L entry. "
            + "Rust ref: crates/system/book/migrations/0051_bank_entry_insert_guard.sql (flat_bank_entries_insert_guard). "
            + "Expected SQL trigger rejecting non-reversal bank entries without a G/L entry link.");
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "RustParity")]
    [Trait("Tier", "Tier1")]
    [Trait("Area", "DbGuards")]
    public void Tier1_DbGuards_BankStatementNoGuardTrigger_MustExist()
    {
        var found = AnyCsOrSqlMatch(
            @"\b(flat_bank_statement_no_taken|trg_bank_statement_no_guard|BankStatementNoGuard)\b",
            "Ledgerline.Modules", "Ledgerline.Core");

        Assert.True(
            found,
            "[RUST PARITY FAIL] Missing DB trigger enforcing unique active Bank Statement numbers across posted statements, open drafts, and recon journals. "
            + "Rust ref: crates/system/book/migrations/0053_bank_statement_no_guard.sql (flat_bank_statement_no_taken).");
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "RustParity")]
    [Trait("Tier", "Tier1")]
    [Trait("Area", "DbGuards")]
    public void Tier1_DbGuards_BankTransferNoGuardTrigger_MustExist()
    {
        var found = AnyCsOrSqlMatch(
            @"\b(flat_gl_bank_transfer_no_guard|trg_bank_transfer_no_guard|BankTransferNoGuard)\b",
            "Ledgerline.Modules", "Ledgerline.Core");

        Assert.True(
            found,
            "[RUST PARITY FAIL] Missing DB trigger preventing duplicate document numbers on bank_transfer G/L transactions. "
            + "Rust ref: crates/system/book/migrations/0054_bank_transfer_no_guard.sql (flat_gl_bank_transfer_no_guard).");
    }

    // ══════════════════════════════════════════════════════════════════════════
    // Tier 1 — Tax Controls & Tie-Out
    // ══════════════════════════════════════════════════════════════════════════

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "RustParity")]
    [Trait("Tier", "Tier1")]
    [Trait("Area", "Tax")]
    public void Tier1_Tax_CheckTaxTiesToGl_MustExist()
    {
        var found = AnyCsMatch(
            @"\b(CheckTaxTiesToGl|VerifyTaxGlTieAsync|TaxGlTie)\b",
            "Ledgerline.Modules/Tax", "Ledgerline.Modules/Gl");

        Assert.True(
            found,
            "[RUST PARITY FAIL] Missing tax-to-G/L tie-out verification helper. "
            + "Rust ref: crates/ledger/tax/src/gl_tie.rs (check_tax_ties_to_gl). "
            + "Expected invariant check reconciling posted VAT/WHT ledger entries against corresponding G/L control accounts.");
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "RustParity")]
    [Trait("Tier", "Tier1")]
    [Trait("Area", "Tax")]
    public void Tier1_Tax_VatStatementCalculation_MustExist()
    {
        var found = AnyCsMatch(
            @"\b(CalculateVatStatementAsync|CalculateStatementAsync|VatStmtLine|VatStmtRowType|VatEntrySelection)\b",
            "Ledgerline.Modules/Tax");

        Assert.True(
            found,
            "[RUST PARITY FAIL] Missing VAT statement template calculation engine. "
            + "Rust ref: crates/ledger/tax/src/statement.rs (VatStmtLine, VatStmtRowType, AmountType, VatEntrySelection) and modules/tax/core/src/statement.rs (calculate_vat_statement). "
            + "Expected server-side evaluation of TaxStatementTemplate rows against VAT ledger entries.");
    }

    // ══════════════════════════════════════════════════════════════════════════
    // Tier 1 — Parallel Currencies & FX Revaluation
    // ══════════════════════════════════════════════════════════════════════════

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "RustParity")]
    [Trait("Tier", "Tier1")]
    [Trait("Area", "Currency")]
    public void Tier1_Currency_AdjustmentRateTable_MustExist()
    {
        var found = AnyCsOrSqlMatch(
            @"\b(AdjustmentRateTable|AdjustmentRateRow|FxAdjustmentRate)\b",
            "Ledgerline.Modules", "Ledgerline.Core");

        Assert.True(
            found,
            "[RUST PARITY FAIL] Missing FX Adjustment Rate Table for period-end exchange rate adjustments. "
            + "Rust ref: crates/ledger/accounting/src/currency/adjustment.rs (AdjustmentRateTable, AdjustmentRateRow). "
            + "Expected upsert/remove/list support for period adjustment rates distinct from spot rates.");
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "RustParity")]
    [Trait("Tier", "Tier1")]
    [Trait("Area", "Currency")]
    public void Tier1_Currency_FxValuationRevaluationJob_MustExist()
    {
        var found = AnyCsMatch(
            @"\b(RunFxValuationAsync|AdjustExchangeRatesAsync|FxValuationRun|ValuationDraft)\b",
            "Ledgerline.Modules/Gl", "Ledgerline.Modules/Bank", "Ledgerline.Modules/Sales", "Ledgerline.Modules/Purchases");

        Assert.True(
            found,
            "[RUST PARITY FAIL] Missing batch FX Valuation / Unrealized Revaluation job. "
            + "Rust ref: crates/flows/src/fx_valuation.rs (run_fx_valuation) and crates/ledger/accounting/src/currency/revaluation.rs (ValuationRun, valuation_draft). "
            + "Expected batch revaluation across open AR/AP/Bank foreign-currency items with G/L posting.");
    }

    // ══════════════════════════════════════════════════════════════════════════
    // Tier 2 — Reporting
    // ══════════════════════════════════════════════════════════════════════════

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "RustParity")]
    [Trait("Tier", "Tier2")]
    [Trait("Area", "Reporting")]
    public void Tier2_Reporting_DetailTrialBalance_MustExist()
    {
        var found = AnyCsMatch(
            @"\b(DetailTrialBalance|GetDetailTrialBalanceAsync|detail-trial-balance)\b",
            "Ledgerline.Modules/Reporting", "Ledgerline.Modules/Gl");

        Assert.True(
            found,
            "[RUST PARITY FAIL] Missing Detail Trial Balance report (account opening/closing + line-level transactions). "
            + "Rust ref: crates/reporting/data/src/detail_trial_balance.rs (DetailTrialBalanceRequest, Side, Entry, Account, build).");
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "RustParity")]
    [Trait("Tier", "Tier2")]
    [Trait("Area", "Reporting")]
    public void Tier2_Reporting_TaxRegistersReport_MustExist()
    {
        var found = AnyCsMatch(
            @"\b(TaxRegisterReport|TaxRegisterKind|BuildTaxRegisterAsync|GetTaxRegisterAsync|tax-register)\b",
            "Ledgerline.Modules/Reporting", "Ledgerline.Modules/Tax");

        Assert.True(
            found,
            "[RUST PARITY FAIL] Missing formal Tax Registers report with subtotals and company header. "
            + "Rust ref: crates/flows/src/tax_registers.rs (TaxRegisterKind, TaxRegisterQuery, TaxRegisterReport, build_tax_register).");
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "RustParity")]
    [Trait("Tier", "Tier2")]
    [Trait("Area", "Reporting")]
    public void Tier2_Reporting_FormalStatementsLayout_MustExist()
    {
        var found = AnyCsMatch(
            @"\b(FormalStatement|FormalReport|FormalStatementRow|formal-statement)\b",
            "Ledgerline.Modules/Reporting");

        Assert.True(
            found,
            "[RUST PARITY FAIL] Missing Formal Financial Statements layout model (multi-section printable table/row spec). "
            + "Rust ref: crates/reporting/data/src/formal.rs (Details, Row, Table, Report, trial_balance_by_period).");
    }

    // ══════════════════════════════════════════════════════════════════════════
    // Tier 2 — Output (Amount-in-Words, Templates, PDF Renderer, Report Inbox)
    // ══════════════════════════════════════════════════════════════════════════

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "RustParity")]
    [Trait("Tier", "Tier2")]
    [Trait("Area", "Output")]
    public void Tier2_Output_AmountInWordsAndUiWords_MustExist()
    {
        var found = AnyCsMatch(
            @"\b(AmountInWords|NumberToWords|UiWords|ToWords)\b",
            "Ledgerline.Modules", "Ledgerline.Core");

        Assert.True(
            found,
            "[RUST PARITY FAIL] Missing localized UI words / amount-in-words formatter for printed documents and reports. "
            + "Rust ref: crates/reporting/data/src/words.rs (UiWords, in_language) and crates/reporting/data/src/i18n.rs.");
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "RustParity")]
    [Trait("Tier", "Tier2")]
    [Trait("Area", "Output")]
    public void Tier2_Output_CompanyReportTemplates_MustExist()
    {
        var found = AnyCsMatch(
            @"\b(CompanyTemplate|CompanyTemplates|ReportTemplateVersion|TemplateVersionId)\b",
            "Ledgerline.Modules", "Ledgerline.Core");

        Assert.True(
            found,
            "[RUST PARITY FAIL] Missing versioned company report templates store (distinct from basic DocumentTemplate CRUD). "
            + "Rust ref: crates/reporting/templates/src/company.rs (CompanyTemplates, CompanyTemplate, VersionId, NewLayout, Choice).");
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "RustParity")]
    [Trait("Tier", "Tier2")]
    [Trait("Area", "Output")]
    public void Tier2_Output_PdfPrintRenderer_MustExist()
    {
        var found = AnyCsMatch(
            @"\b(PdfRenderer|RenderPdf|GeneratePdf|PrintLayout|QuestPDF|PdfSharp|SkiaSharp|iText)\b",
            "Ledgerline.Modules", "Ledgerline.Core", "Ledgerline.Web");

        Assert.True(
            found,
            "[RUST PARITY FAIL] Missing PDF print renderer for documents and financial reports. "
            + "Rust ref: crates/reporting/print/src/lib.rs (Printable, render, pdf_pages, pdf_text, chinese).");
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "RustParity")]
    [Trait("Tier", "Tier2")]
    [Trait("Area", "Output")]
    public void Tier2_Output_ReportInboxStorage_MustExist()
    {
        var found = AnyCsOrSqlMatch(
            @"\b(ReportInbox|ReportInboxEntry|RunReportIntoInboxAsync|report_inbox)\b",
            "Ledgerline.Modules", "Ledgerline.Core");

        Assert.True(
            found,
            "[RUST PARITY FAIL] Missing Report Inbox storage for asynchronous/persisted report runs. "
            + "Rust ref: crates/flows/src/report_inbox.rs (ReportInboxEntry, list_inbox, get_inbox_entry, delete_inbox_entry, run_report_into_inbox).");
    }
}
