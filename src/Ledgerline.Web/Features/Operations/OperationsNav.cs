using Ledgerline.Web.Shell;
using MudBlazor;

namespace Ledgerline.Web.Features.Operations;

public sealed class OperationsNav : INavContributor
{
    public IEnumerable<NavModuleDef> Modules => [];

    public IEnumerable<NavPageItem> Pages =>
    [
        new("ops.approvals", "Setup", "Master Rules & Workflow", "Approval Workflows", "/ops/approvals", Icons.Material.Outlined.FactCheck, "approval workflow inbox rules delegates 审批 流程 待办"),
    ];
}
