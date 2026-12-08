using Ledgerline.Application.Platform;
using Ledgerline.Domain.Abstractions;
using Ledgerline.Domain.BcConfig;
using Ledgerline.Prototypes.GeneralLedger;

namespace Ledgerline.Prototypes.Components.Shared;

/// Shared helpers for MudUI Showcase pages calling BcConfigService, NoteOps, and ReturnOrderOps.
public static class BcUiHelper
{
    /// Resolves the active MultiBookManager BookId matching the live GlBook company (falling back to default DEMO book).
    public static int ResolveBookId(GlBook gl, MultiBookManager books) =>
        books.FindRecordByCode(gl.Company.Code)?.Id ?? books.GetDefaultBookRecord().Id;

    /// Resolves the default active admin user Id so MudUI Showcase works seamlessly without forcing login.
    public static int ResolveAdminUserId(IUserStore users) =>
        users.FindByUsernameOrEmail("admin")?.Id
        ?? users.List().FirstOrDefault(u => u.IsSuperAdmin && u.IsActive)?.Id
        ?? users.List().FirstOrDefault(u => u.IsActive)?.Id
        ?? 1;

    /// Picks a valid open posting date inside the current book's allowed posting range.
    public static DateTime DefaultPostDate(GlBook gl)
    {
        var work = gl.WorkDate.Date;
        if (gl.InRange(work)) return work;
        var today = gl.Today();
        if (gl.InRange(today)) return today;
        return gl.AllowTo.Date;
    }

    public static string RoleLabel(string roleCode) => roleCode switch
    {
        RoleCenterCodes.CFO => "财务主管",
        RoleCenterCodes.Accountant => "会计",
        RoleCenterCodes.SalesClerk => "销售内勤",
        RoleCenterCodes.PurchasingAgent => "采购员",
        RoleCenterCodes.WarehouseManager => "仓管",
        RoleCenterCodes.Admin => "管理员",
        _ => roleCode
    };

    /// Maps backend Role Center routes (which may use Ledgerline.Web paths) to live MudUI routes.
    public static string MapMudRoute(string? route)
    {
        if (string.IsNullOrWhiteSpace(route)) return "/";
        var clean = route.Trim();
        var qIdx = clean.IndexOf('?');
        var path = qIdx >= 0 ? clean[..qIdx] : clean;
        var query = qIdx >= 0 ? clean[qIdx..] : "";

        return path.ToLowerInvariant() switch
        {
            "/gl/documents" => "/gl",
            "/gl/journal/new" => "/gl/entries",
            "/gl/periods" => "/settings/bc-config",
            "/banking/reconciliation" => "/bank/reconciliations",
            "/banking/accounts" => "/bank/accounts",
            "/inventory/costing" => "/gl/adjust",
            "/inventory/items" => "/gl/items",
            "/ar/ledger" => "/ar/entries",
            "/ar/invoices/new" => "/trade/credit-memos",
            "/ap/ledger" => "/ap/entries",
            "/ap/invoices/new" => "/trade/debit-notes",
            "/trade/sales-orders" or "/trade/sales-orders/new" => "/trade/return-orders",
            "/trade/purchase-orders" or "/trade/purchase-orders/new" => "/trade/return-orders",
            "/trade/requisitions/new" => "/trade/debit-notes",
            "/trade/pricing" => "/gl/items",
            "/wms/activities" or "/wms/transfers" => "/gl/ile",
            "/reports/financial" => "/gl/financial-reports",
            "/reports/trial-balance" => "/gl/tb",
            "/governance/approvals" => "/gl",
            "/admin/audit" => "/gl/change-log",
            "/admin/members" => "/settings/bc-config?tab=users",
            _ => path + query
        };
    }
}
