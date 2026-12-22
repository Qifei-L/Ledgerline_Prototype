using System.Text.RegularExpressions;
using Xunit;
using Xunit.Abstractions;

namespace Ledgerline.Tests;

/// <summary>
/// Round-1 Red-Team Audit &amp; Accounting Integrity Tests (Con Judge 1: AccountingAudit).
/// Every [Fact] targets a concrete, verified, unpatched accounting/audit vulnerability in
/// src/Ledgerline.Modules/ using static source-code contract assertions.
/// All tests MUST FAIL RED until the underlying production defect is genuinely remediated.
/// </summary>
public sealed class AdversarialAuditRedTeamTests
{
    private readonly ITestOutputHelper _output;

    public AdversarialAuditRedTeamTests(ITestOutputHelper output) => _output = output;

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

    private static string ModulesRoot => Path.Combine(FindRepoRoot(), "src", "Ledgerline.Modules");

    private static string ReadModuleFile(params string[] relParts)
    {
        var fullPath = Path.Combine([ModulesRoot, .. relParts]);
        return File.ReadAllText(fullPath);
    }

    private static string SliceBetween(string text, string startMarker, string endMarker, string label)
    {
        var startIdx = text.IndexOf(startMarker, StringComparison.Ordinal);
        Assert.True(startIdx >= 0, $"[RED-TEAM LOCATOR ERROR] Could not find start marker '{startMarker}' in {label}.");
        var endIdx = text.IndexOf(endMarker, startIdx + startMarker.Length, StringComparison.Ordinal);
        return endIdx > startIdx
            ? text.Substring(startIdx, endIdx - startIdx)
            : text.Substring(startIdx);
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "AdversarialReview")]
    [Trait("Judge", "Con1_AccountingAudit")]
    [Trait("Area", "Reporting")]
    [Trait("Priority", "P0")]
    [Trait("Verdict", "Conceded")]
    public void SalesByItemReport_MustFilterPostedStatusAndSignCreditMemos()
    {
        var text = ReadModuleFile("Reporting", "ExtendedSqlReports.cs");
        var methodBody = SliceBetween(
            text,
            "GetSalesByItemAsync(",
            "GetPurchasesByVendorAsync(",
            "Reporting/ExtendedSqlReports.cs");

        var filtersStatus = Regex.IsMatch(
            methodBody,
            @"d\.""Status""\s*(?:=|IN)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        var filtersDocType = Regex.IsMatch(
            methodBody,
            @"d\.""DocumentType""\s*(?:=|IN|CASE)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        _output.WriteLine($"GetSalesByItemAsync: filtersStatus={filtersStatus}, filtersDocType={filtersDocType}");
        Assert.True(
            filtersStatus && filtersDocType,
            "[RED-TEAM FAIL | Reporting/ExtendedSqlReports.cs::GetSalesByItemAsync (lines 165-184)] " +
            "SQL query filters only `WHERE d.\"PostingDate\" BETWEEN @from AND @to` without filtering " +
            "`d.\"Status\"` or `d.\"DocumentType\"`. Draft/unposted documents, Reversed documents, and " +
            "Orders (double-counted with Invoices) are summed into SalesAmount, and CreditMemos are " +
            "added as positive sales instead of negative reductions.");
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "AdversarialReview")]
    [Trait("Judge", "Con1_AccountingAudit")]
    [Trait("Area", "Reporting")]
    [Trait("Priority", "P0")]
    [Trait("Verdict", "Conceded")]
    public void CashFlowStatement_MustNotHideUnreconciledDifferenceInForcedPlug()
    {
        var text = ReadModuleFile("Reporting", "CashFlowAndComparativeReports.cs");
        var methodBody = SliceBetween(
            text,
            "GetCashFlowStatementAsync(",
            "GetComparativePnlAsync(",
            "Reporting/CashFlowAndComparativeReports.cs");

        var hasForcedPlug = Regex.IsMatch(
            methodBody,
            @"otherWorkingCap\s*=\s*Math\.Round\(\s*netChange\s*-\s*\(\s*operating\s*\+\s*investing\s*\+\s*financing\s*\)",
            RegexOptions.Singleline | RegexOptions.CultureInvariant);
        var foldsPlugIntoOperating = Regex.IsMatch(
            methodBody,
            @"operating\s*=\s*Math\.Round\(\s*operating\s*\+\s*otherWorkingCap",
            RegexOptions.Singleline | RegexOptions.CultureInvariant);

        _output.WriteLine($"GetCashFlowStatementAsync: hasForcedPlug={hasForcedPlug}, foldsPlugIntoOperating={foldsPlugIntoOperating}");
        Assert.False(
            hasForcedPlug && foldsPlugIntoOperating,
            "[RED-TEAM FAIL | Reporting/CashFlowAndComparativeReports.cs::GetCashFlowStatementAsync (lines 146-147)] " +
            "Cash Flow Statement computes `otherWorkingCap = netChange - (operating + investing + financing)` " +
            "and silently folds it into `operating`. Any unclassified debt/loan proceeds, dividends, asset " +
            "disposals, FX translation differences, or posting imbalances are masked inside Operating Cash Flow.");
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "AdversarialReview")]
    [Trait("Judge", "Con1_AccountingAudit")]
    [Trait("Area", "Reporting")]
    [Trait("Priority", "P0")]
    [Trait("Verdict", "Conceded")]
    public void InventoryValuationVsExecutiveKpi_MustUseConsistentReversedFilter()
    {
        var extText = ReadModuleFile("Reporting", "ExtendedSqlReports.cs");
        var assetInvText = ReadModuleFile("Reporting", "AssetAndInventoryReports.cs");

        var kpiBody = SliceBetween(
            extText,
            "GetExecutiveKpisAsync(",
            "GetBudgetVsActualAsync(",
            "Reporting/ExtendedSqlReports.cs");
        var invValBody = SliceBetween(
            assetInvText,
            "GetInventoryValuationAsync(",
            "GetInventoryMovementsAsync(",
            "Reporting/AssetAndInventoryReports.cs");

        var kpiExcludesReversed = Regex.IsMatch(
            kpiBody,
            @"inv_value_entry\s+v\s+WHERE\s+NOT\s+v\.""Reversed""",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        var invValExcludesReversed = Regex.IsMatch(
            invValBody,
            @"WHERE\s+[^;]*NOT\s+v\.""Reversed""",
            RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.CultureInvariant);

        _output.WriteLine($"kpiExcludesReversed={kpiExcludesReversed}, invValExcludesReversed={invValExcludesReversed}");
        Assert.Equal(invValExcludesReversed, kpiExcludesReversed);
        Assert.True(
            !kpiExcludesReversed,
            "[RED-TEAM FAIL | Reporting/ExtendedSqlReports.cs::GetExecutiveKpisAsync (line 220) vs " +
            "Reporting/AssetAndInventoryReports.cs::GetInventoryValuationAsync (line 148)] " +
            "Executive KPI InventoryValue filters `NOT v.\"Reversed\"` while InventoryValuation sums all " +
            "inv_value_entry rows with `PostingDate <= @asOf`. Because InventoryService.ReverseInventoryTransactionAsync " +
            "marks BOTH original and reversing ItemValueEntry rows Reversed=true, the two reports diverge on " +
            "every cross-period inventory reversal and KPI InventoryValue retroactively erases historical stock.");
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "AdversarialReview")]
    [Trait("Judge", "Con1_AccountingAudit")]
    [Trait("Area", "Reporting")]
    [Trait("Priority", "P0")]
    [Trait("Verdict", "Conceded")]
    public void PeriodTrialBalanceAndGlDetail_MustPreserveCrossPeriodReversalCutoff()
    {
        var text = ReadModuleFile("Reporting", "ExtendedSqlReports.cs");
        var tbBody = SliceBetween(
            text,
            "GetTrialBalanceByPeriodAsync(",
            "GetGlDetailAsync(",
            "Reporting/ExtendedSqlReports.cs");
        var detailBody = SliceBetween(
            text,
            "GetGlDetailAsync(",
            "GetSalesByCustomerAsync(",
            "Reporting/ExtendedSqlReports.cs");

        var tbStripsReversed = Regex.IsMatch(
            tbBody,
            @"NOT\s+e\.""Reversed""",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        var detailStripsReversed = Regex.IsMatch(
            detailBody,
            @"NOT\s+(?:e\.)?""Reversed""",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        _output.WriteLine($"tbStripsReversed={tbStripsReversed}, detailStripsReversed={detailStripsReversed}");
        Assert.True(
            !tbStripsReversed && !detailStripsReversed,
            "[RED-TEAM FAIL | Reporting/ExtendedSqlReports.cs::GetTrialBalanceByPeriodAsync (line 105) & " +
            "GetGlDetailAsync (lines 121, 134)] Both historical cutoff SQL queries filter `NOT e.\"Reversed\"`. " +
            "In append-only cross-period reversals (GlReversalService.ReverseCoreAsync), the original entry is " +
            "marked Reversed=true while the offsetting reversal entry has Reversed=false — erasing prior-period " +
            "balances and leaving an orphaned negative reversal in the subsequent period.");
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "AdversarialReview")]
    [Trait("Judge", "Con1_AccountingAudit")]
    [Trait("Area", "Inventory")]
    [Trait("Priority", "P1")]
    [Trait("Verdict", "Conceded")]
    public void InventoryReversal_MustNotHardDeleteItemApplicationEntries()
    {
        var text = ReadModuleFile("Inventory", "InventoryService.cs");
        var methodBody = SliceBetween(
            text,
            "ReverseInventoryTransactionAsync(",
            "Internal Transfer Core",
            "Inventory/InventoryService.cs");

        var hardDeletesApps = Regex.IsMatch(
            methodBody,
            @"db\.ItemApplicationEntries\.Remove(?:Range)?\s*\(",
            RegexOptions.CultureInvariant);

        _output.WriteLine($"ReverseInventoryTransactionAsync hardDeletesApps={hardDeletesApps}");
        Assert.False(
            hardDeletesApps,
            "[RED-TEAM FAIL | Inventory/InventoryService.cs::ReverseInventoryTransactionAsync (line 1302)] " +
            "Reversing an outbound inventory transaction calls `db.ItemApplicationEntries.RemoveRange(apps)`, " +
            "permanently destroying the FIFO/Specific cost-layer application audit trail instead of appending " +
            "offsetting reversal application rows.");
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "AdversarialReview")]
    [Trait("Judge", "Con1_AccountingAudit")]
    [Trait("Area", "PeriodLock")]
    [Trait("Priority", "P1")]
    [Trait("Verdict", "Conceded")]
    public void SubledgerNonGlPostings_MustValidatePostingDateAndPeriodLock()
    {
        var invText = ReadModuleFile("Inventory", "InventoryService.cs");
        var invOutBody = SliceBetween(
            invText,
            "PostOutboundCoreAsync(",
            "AdjustCost",
            "Inventory/InventoryService.cs");

        var assetsText = ReadModuleFile("Assets", "AssetsService.cs");
        var faAcqBody = SliceBetween(
            assetsText,
            "AcquireAsync(",
            "Phase A1:",
            "Assets/AssetsService.cs");
        var faDeprBody = SliceBetween(
            assetsText,
            "PostDepreciationEntryCoreAsync(",
            "Phase A2:",
            "Assets/AssetsService.cs");

        var invValidatesDate = Regex.IsMatch(
            invOutBody,
            @"GlPostingEngine\.ValidatePostingDateAsync\s*\(",
            RegexOptions.CultureInvariant);
        var faAcqValidatesDate = Regex.IsMatch(
            faAcqBody,
            @"GlPostingEngine\.ValidatePostingDateAsync\s*\(",
            RegexOptions.CultureInvariant);
        var faDeprValidatesDate = Regex.IsMatch(
            faDeprBody,
            @"GlPostingEngine\.ValidatePostingDateAsync\s*\(",
            RegexOptions.CultureInvariant);

        _output.WriteLine($"invValidatesDate={invValidatesDate}, faAcqValidatesDate={faAcqValidatesDate}, faDeprValidatesDate={faDeprValidatesDate}");
        Assert.True(
            invValidatesDate && faAcqValidatesDate && faDeprValidatesDate,
            "[RED-TEAM FAIL | Inventory/InventoryService.cs::PostOutboundCoreAsync (line 853), " +
            "Assets/AssetsService.cs::AcquireAsync (line 405), PostDepreciationEntryCoreAsync (line 584)] " +
            "Period locks (`LockDate`, `AllowPostingFrom`, `AllowPostingTo`, `AccountingPeriod.Closed`) are " +
            "only enforced inside `GlPostingEngine.PostEntriesAsync`. When `AutomaticCostPosting == false`, " +
            "`PostToGl == false`, `absTotalCost == 0m`, or `book.IntegrationWithGl == false`, subledger entries " +
            "bypass all period-lock checks and post directly into closed/locked periods.");
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "AdversarialReview")]
    [Trait("Judge", "Con1_AccountingAudit")]
    [Trait("Area", "MultiCurrency")]
    [Trait("Priority", "P0")]
    [Trait("Verdict", "Conceded")]
    public void SalesAndBankPosting_MustConvertForeignCurrencyToLcy()
    {
        var bankText = ReadModuleFile("Bank", "BankService.cs");
        var bankPostBody = SliceBetween(
            bankText,
            "PostDocumentCoreAsync(",
            "ReverseDocumentAsync(",
            "Bank/BankService.cs");

        var salesText = ReadModuleFile("Sales", "SalesService.cs");
        var salesPostBody = SliceBetween(
            salesText,
            "PostDocumentCoreAsync(",
            "ReverseDocumentAsync(",
            "Sales/SalesService.cs");

        var bankHardcodesLcy = Regex.IsMatch(
            bankPostBody,
            @"AmountLcy\s*=\s*bankAmount\b",
            RegexOptions.CultureInvariant);
        var bankConvertsFx = Regex.IsMatch(
            bankPostBody,
            @"CurrencyService\.",
            RegexOptions.CultureInvariant);
        var salesConvertsFx = Regex.IsMatch(
            salesPostBody,
            @"CurrencyService\.",
            RegexOptions.CultureInvariant);

        _output.WriteLine($"bankHardcodesLcy={bankHardcodesLcy}, bankConvertsFx={bankConvertsFx}, salesConvertsFx={salesConvertsFx}");
        Assert.True(
            (!bankHardcodesLcy || bankConvertsFx) && salesConvertsFx,
            "[RED-TEAM FAIL | Bank/BankService.cs::PostDocumentCoreAsync (line 881) & " +
            "Sales/SalesService.cs::PostDocumentCoreAsync (lines 874-909)] " +
            "Bank posting hardcodes `AmountLcy = bankAmount` without FX conversion from `bank.CurrencyCode`, " +
            "and Sales posting posts `arSigned = sign * gross` directly as LCY into G/L and CustLedgerEntry " +
            "without invoking `CurrencyService` exchange-rate conversion from `doc.CurrencyCode`.");
    }

    [Fact]
    [Trait("Severity", "Fail")]
    [Trait("Source", "AdversarialReview")]
    [Trait("Judge", "Con1_AccountingAudit")]
    [Trait("Area", "Concurrency")]
    [Trait("Priority", "P2")]
    [Trait("Verdict", "Downgraded")]
    public void DraftDocumentDeletes_MustAcquireBookLockToPreventPostRace()
    {
        var checks = new (string FileLabel, string Text, string MethodMarker, string EndMarker)[]
        {
            ("Sales/SalesService.cs::DeleteDraftDocumentAsync", ReadModuleFile("Sales", "SalesService.cs"), "DeleteDraftDocumentAsync(", "ListDocumentsAsync("),
            ("Purchases/PurchasesService.cs::DeleteDraftDocumentAsync", ReadModuleFile("Purchases", "PurchasesService.cs"), "DeleteDraftDocumentAsync(", "ListDocumentsAsync("),
            ("Bank/BankService.cs::DeleteDraftDocumentAsync", ReadModuleFile("Bank", "BankService.cs"), "DeleteDraftDocumentAsync(", "PostDocumentAsync("),
            ("Journals/VoucherService.cs::DeleteDraftAsync", ReadModuleFile("Journals", "VoucherService.cs"), "DeleteDraftAsync(", "PreviewPostVoucherAsync(")
        };

        var unlocked = new List<string>();
        foreach (var (label, text, start, end) in checks)
        {
            var body = SliceBetween(text, start, end, label);
            var hasUnlockedWrite = Regex.IsMatch(
                body,
                @"lockBook\s*:\s*false",
                RegexOptions.CultureInvariant);
            if (hasUnlockedWrite)
                unlocked.Add(label);
        }

        _output.WriteLine($"Unlocked draft delete methods ({unlocked.Count}/4): {string.Join(", ", unlocked)}");
        Assert.True(
            unlocked.Count == 0,
            $"[RED-TEAM FAIL | Concurrency TOCTOU] {unlocked.Count}/4 draft-deletion methods execute with " +
            "`lockBook: false`, bypassing the exclusive book lock acquired by their corresponding posting " +
            $"methods: {string.Join(", ", unlocked)}.");
    }
}
