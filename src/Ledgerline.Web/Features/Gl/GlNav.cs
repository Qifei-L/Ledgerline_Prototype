using Ledgerline.Web.Shell;
using MudBlazor;

namespace Ledgerline.Web.Features.Gl;

public sealed class GlNav : INavContributor
{
    public IEnumerable<NavModuleDef> Modules =>
    [
        new("General Ledger", "General Ledger", "/gl/vouchers", Order: 10),
        new("Reports", "Reports", "/gl/reports/trial-balance", Order: 20),
        new("Setup", "Setup", "/gl/setup", Order: 90),
    ];

    public IEnumerable<NavPageItem> Pages =>
    [
        new("gl.vouchers.new", "General Ledger", "Daily Entry", "New Journal Voucher", "/gl/vouchers/new", Icons.Material.Outlined.NoteAdd, "new voucher journal entry jv 新建凭证 记账凭证 录入", ShowInWorkspace: false),
        new("gl.vouchers", "General Ledger", "Daily Entry", "Journal Vouchers", "/gl/vouchers", Icons.Material.Outlined.ReceiptLong, "vouchers journal list jv 凭证列表 凭证 草稿"),
        new("gl.coa", "General Ledger", "Ledgers & Master", "Chart of Accounts", "/gl/coa", Icons.Material.Outlined.AccountTree, "coa chart accounts gl 科目表 会计科目 科目"),
        new("gl.entries", "General Ledger", "Ledgers & Master", "G/L Entries", "/gl/entries", Icons.Material.Outlined.ListAlt, "entries ledger gl 分录 总账分录 明细"),
        new("gl.registers", "General Ledger", "Ledgers & Master", "G/L Registers", "/gl/registers", Icons.Material.Outlined.MenuBook, "registers batch 登记簿 过账记录"),
        new("gl.close", "General Ledger", "Period End", "Close Income Statement", "/gl/close", Icons.Material.Outlined.LockClock, "close year end closing 年结 结转损益 期末"),

        new("rep.tb", "Reports", "Financial Statements", "Trial Balance", "/gl/reports/trial-balance", Icons.Material.Outlined.Balance, "tb trial balance 试算表 试算平衡表"),
        new("rep.stmt", "Reports", "Financial Statements", "Income & Balance Sheet", "/gl/reports/statements", Icons.Material.Outlined.Assessment, "is bs income statement balance sheet profit loss 利润表 资产负债表 损益表 财务报表"),
        new("rep.detail", "Reports", "Analytical Ledgers", "Account Detail Ledger", "/gl/reports/detail-ledger", Icons.Material.Outlined.Toc, "detail ledger account running 明细账 科目明细账"),
        new("rep.dim", "Reports", "Analytical Ledgers", "Balance by Dimension", "/gl/reports/by-dimension", Icons.Material.Outlined.GridView, "dimension analysis dept 维度余额 按维度"),

        new("setup.gl", "Setup", "Core Setup", "Company & G/L Setup", "/gl/setup", Icons.Material.Outlined.Settings, "company setup periods no series source reason lock 公司设置 总账设置 锁账 期间 编号"),
        new("setup.ccy", "Setup", "Master Rules", "Currencies & Exchange Rates", "/gl/currencies", Icons.Material.Outlined.CurrencyExchange, "currency currencies fx exchange rate khr usd 币种 外币 汇率"),
        new("setup.dim", "Setup", "Master Rules", "Dimensions & Rules", "/gl/dimensions", Icons.Material.Outlined.Category, "dimensions values default 维度 维度值 核算项目"),
    ];
}
