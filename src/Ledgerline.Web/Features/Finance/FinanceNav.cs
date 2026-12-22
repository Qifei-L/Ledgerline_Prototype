using Ledgerline.Web.Shell;
using MudBlazor;

namespace Ledgerline.Web.Features.Finance;

public sealed class FinanceNav : INavContributor
{
    public IEnumerable<NavModuleDef> Modules =>
    [
        new("Finance", "Finance", "/finance/bank/payments", Order: 40),
    ];

    public IEnumerable<NavPageItem> Pages =>
    [
        new("fin.bank.receipts", "Finance", "Documents", "Bank Receipts", "/finance/bank/receipts", Icons.Material.Outlined.CallReceived, "bank receipt cash in 银行收款 收款单"),
        new("fin.bank.payments", "Finance", "Documents", "Bank Payments", "/finance/bank/payments", Icons.Material.Outlined.CallMade, "bank payment cash out 银行付款 付款单"),

        new("fin.bank.accounts", "Finance", "Ledgers & Master", "Bank Accounts", "/finance/bank/accounts", Icons.Material.Outlined.AccountBalance, "bank accounts cash 银行账户"),
        new("fin.bank.ledger", "Finance", "Ledgers & Master", "Bank Ledger", "/finance/bank/entries", Icons.Material.Outlined.ListAlt, "bank ledger entries 银行流水 银行账"),
        new("fin.assets.list", "Finance", "Ledgers & Master", "Fixed Assets", "/finance/assets/list", Icons.Material.Outlined.PrecisionManufacturing, "fixed assets fa 固定资产"),
        new("fin.assets.ledger", "Finance", "Ledgers & Master", "FA Ledger", "/finance/assets/entries", Icons.Material.Outlined.MenuBook, "fixed asset ledger depreciation 固定资产账 折旧明细"),

        new("fin.bank.recons", "Finance", "Setup & Tools", "Bank Reconciliations", "/finance/bank/recons", Icons.Material.Outlined.FactCheck, "bank reconciliation statement 银行对账"),
        new("fin.payrecon", "Finance", "Setup & Tools", "Payment Reconciliation", "/finance/payment-recon", Icons.Material.Outlined.AutoFixHigh, "payment reconciliation auto match 付款核销"),
        new("fin.bank.pg", "Finance", "Setup & Tools", "Bank Posting & Methods", "/finance/bank/posting-groups", Icons.Material.Outlined.Tune, "bank posting group payment methods 银行过账组 付款方式"),
        new("fin.assets.setup", "Finance", "Setup & Tools", "FA Books & Posting Setup", "/finance/assets/posting-groups", Icons.Material.Outlined.Settings, "depreciation books fa posting groups 折旧账簿 固定资产过账组"),
        new("fin.tax", "Finance", "Setup & Tools", "Tax Engine (VAT & WHT)", "/finance/tax", Icons.Material.Outlined.Percent, "tax vat wht withholding 税务 增值税 预提税"),
    ];
}
