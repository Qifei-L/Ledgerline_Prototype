using Ledgerline.Web.Shell;
using MudBlazor;

namespace Ledgerline.Web.Features.Foundation;

public sealed class FoundationNav : INavContributor
{
    public IEnumerable<NavPageItem> Pages =>
    [
        new("setup.log", "Setup", "Audit", "Change Log", "/gl/changelog", Icons.Material.Outlined.History, "changelog audit history 变更日志 审计日志"),
    ];
}
