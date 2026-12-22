using Ledgerline.Web.Shell;
using MudBlazor;

namespace Ledgerline.Web.Features.Iam;

public sealed class IamNav : INavContributor
{
    public IEnumerable<NavPageItem> Pages =>
    [
        new("console", "Setup", "Organization & Core", "Organization Console", "/console", Icons.Material.Outlined.AdminPanelSettings, "console books users tenants admin 控制台 多账套 用户 权限", OrgAdminOnly: true),
    ];
}
