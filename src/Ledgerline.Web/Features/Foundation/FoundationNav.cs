using Ledgerline.Web.Shell;
using MudBlazor;

namespace Ledgerline.Web.Features.Foundation;

public sealed class FoundationNav : INavContributor
{
    public IEnumerable<NavPageItem> Pages =>
    [
        new("setup.platform", "Setup", "Platform, Audit & AI", "Bulk Import, Config & Jobs", "/setup/platform", Icons.Material.Outlined.CloudUpload, "csv bulk import config package job scheduler fx email 批量导入 配置包 定时任务 邮件"),
        new("setup.tpl", "Setup", "Platform, Audit & AI", "Templates, Units & Backups", "/setup/templates-backups", Icons.Material.Outlined.Description, "templates uom units backup snapshot 模板 计量单位 备份"),
        new("setup.gateway", "Setup", "Platform, Audit & AI", "API Keys, Events & AI Gateway", "/setup/gateway", Icons.Material.Outlined.Key, "api key webhook sse events mcp ai gateway 密钥 事件 网关"),
        new("setup.log", "Setup", "Platform, Audit & AI", "Change Log", "/gl/changelog", Icons.Material.Outlined.History, "changelog audit history 变更日志 审计日志"),
    ];
}
