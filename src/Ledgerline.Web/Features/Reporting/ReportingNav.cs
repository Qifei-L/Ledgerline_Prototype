using Ledgerline.Web.Shell;
using MudBlazor;

namespace Ledgerline.Web.Features.Reporting;

public sealed class ReportingNav : INavContributor
{
    public IEnumerable<NavModuleDef> Modules => [];

    public IEnumerable<NavPageItem> Pages =>
    [
        new("rep.center", "Reports", "Financial Statements", "Report Center", "/reports", Icons.Material.Outlined.Assessment, "report center 报表中心 财务报表 审计对账"),
        new("rep.cashflow", "Reports", "Financial Statements", "Cash Flow & Comparative P&L", "/reports/cash-flow", Icons.Material.Outlined.AccountBalanceWallet, "cash flow indirect comparative pnl 现金流量表 比较利润表"),
        new("rep.subledger", "Reports", "Statutory & Subledger", "Subledger, Tax & Inventory Reports", "/reporting/subledger", Icons.Material.Outlined.Summarize, "ar ap aging bank vat asset register inventory valuation 账龄 增值税 资产台账 库存估值 银行余额"),
        new("rep.custom", "Reports", "Analytical & Self-Service", "Custom Reports & COGS Split", "/reporting/custom", Icons.Material.Outlined.Assessment, "custom report definition cogs split csv 自定义报表 成本拆分"),
        new("rep.datasets", "Reports", "Analytical & Self-Service", "SQL Dataset Explorer", "/reporting/datasets", Icons.Material.Outlined.TableChart, "sql dataset query explorer dapper filter group 数据集 查询 报表 筛选 分组"),
    ];
}
