using Ledgerline.Web.Shell;
using MudBlazor;

namespace Ledgerline.Web.Features.Gl;

public sealed class GlNav : INavContributor
{
    public IEnumerable<NavModuleDef> Modules =>
    [
        new("General Ledger", "General Ledger", "/gl/vouchers", Order: 10),
        new("Reports", "Reports", "/reports", Order: 60),
        new("Setup", "Setup", "/gl/setup", Order: 90),
    ];

    public IEnumerable<NavPageItem> Pages =>
    [
        new("gl.vouchers", "General Ledger", "Documents", "Journal Vouchers", "/gl/vouchers", Icons.Material.Outlined.ReceiptLong, "vouchers journal list jv 凭证列表 凭证 草稿"),
        new("gl.deferrals", "General Ledger", "Documents", "Deferral Schedules", "/gl/deferrals", Icons.Material.Outlined.EventRepeat, "deferral template schedule 递延 摊销 预付 递延收益"),

        new("gl.coa", "General Ledger", "Ledgers & Master", "Chart of Accounts", "/gl/coa", Icons.Material.Outlined.AccountTree, "coa chart accounts gl 科目表 会计科目 科目"),
        new("gl.entries", "General Ledger", "Ledgers & Master", "G/L Entries", "/gl/entries", Icons.Material.Outlined.ListAlt, "entries ledger gl 分录 总账分录 明细"),
        new("gl.registers", "General Ledger", "Ledgers & Master", "G/L Registers", "/gl/registers", Icons.Material.Outlined.MenuBook, "registers batch 登记簿 过账记录"),
        new("gl.find", "General Ledger", "Ledgers & Master", "Find Entries", "/gl/find-entries", Icons.Material.Outlined.FindInPage, "find entries navigate trace audit 穿透 查找分录 追踪"),

        new("gl.close", "General Ledger", "Setup & Tools", "Close Income Statement", "/gl/close", Icons.Material.Outlined.LockClock, "close year end closing 年结 结转损益 期末"),

        new("rep.tb", "Reports", "Financial Statements", "Trial Balance", "/reports/trial-balance", Icons.Material.Outlined.Balance, "tb trial balance 试算表 试算平衡表"),
        new("rep.stmt", "Reports", "Financial Statements", "Income & Balance Sheet", "/reports/statements", Icons.Material.Outlined.Assessment, "is bs income statement balance sheet profit loss 利润表 资产负债表 损益表 财务报表"),
        new("rep.detail", "Reports", "Statutory & Subledger", "Account Detail Ledger", "/reports/detail-ledger", Icons.Material.Outlined.Toc, "detail ledger account running 明细账 科目明细账"),
        new("rep.dim", "Reports", "Analytical & Self-Service", "Balance by Dimension", "/reports/by-dimension", Icons.Material.Outlined.GridView, "dimension analysis dept 维度余额 按维度"),
        new("gl.analysis", "Reports", "Analytical & Self-Service", "Analysis Views & Schedules", "/gl/analysis", Icons.Material.Outlined.Analytics, "analysis view account schedule fin report 分析视图 自定义报表"),

        new("setup.gl", "Setup", "Organization & Core", "Company & G/L Setup", "/gl/setup", Icons.Material.Outlined.Settings, "company setup periods no series source reason lock 公司设置 总账设置 锁账 期间 编号"),
        new("setup.ccy", "Setup", "Master Rules & Workflow", "Currencies & Exchange Rates", "/gl/currencies", Icons.Material.Outlined.CurrencyExchange, "currency currencies fx exchange rate khr usd 币种 外币 汇率"),
        new("setup.dim", "Setup", "Master Rules & Workflow", "Dimensions & Rules", "/gl/dimensions", Icons.Material.Outlined.Category, "dimensions values default 维度 维度值 核算项目"),
    ];
}
