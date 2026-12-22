using Microsoft.AspNetCore.Components;

namespace Ledgerline.Web.Shared;

/// <summary>
/// Unified Scheme A status pill renderer for DataTable Status columns across all Ledgerline list pages.
/// </summary>
public static class UiBadges
{
    public static RenderFragment Status(string? status) => builder =>
    {
        var label = string.IsNullOrWhiteSpace(status) ? "—" : status.Trim();
        var css = ResolveClass(label);
        builder.OpenElement(0, "span");
        builder.AddAttribute(1, "class", $"ll-count-tag {css}");
        builder.AddContent(2, label);
        builder.CloseElement();
    };

    private static string ResolveClass(string status) => status.ToLowerInvariant() switch
    {
        "posted" or "active" or "open" or "approved" or "completed" or "released" or "finished" or "paid" or "reconciled" or "certified" or "invoiced" => "st-posted",
        "reversed" or "void" or "voided" or "blocked" or "revoked" or "rejected" or "canceled" or "cancelled" or "disposed" or "overdue" or "closed" => "st-reversed",
        "draft" or "new" or "pending" or "planned" or "firmplanned" or "simulated" or "underdevelopment" or "inactive" => "st-draft",
        _ => "st-info"
    };
}
