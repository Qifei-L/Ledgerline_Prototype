using Ledgerline.Application.Platform;
using Ledgerline.Domain.Platform;
using Ledgerline.Prototypes.GeneralLedger;

namespace Ledgerline.Application.Ledger;

public sealed record GeneralSetupView(string GenBusPostingGroup, string GenProdPostingGroup, string? Sales, string? Cogs, string? Purchase,
    string? InventoryAdjustment, string? DirectCostApplied, string? OverheadApplied, string? InvtAccrualInterim, string? CogsInterim,
    string? PurchaseVariance, string? InventoryVariance, string? MfgVariance);

/// 设置应用层：往来方（总账卡片字段）、过账设置表、过账组。
public sealed class SetupApp(BookCommandExecutor exec)
{
    // ---------- 往来方 ----------

    public ContactView AddContact(Caller c, ContactReq r) =>
        exec.Write(c, ContactWritePermission(r), ApprovalRequirement.Exempt("主数据维护"), AuditAction.SetupContactCreated, gl =>
        {
            var x = GlOps.AddContact(gl.M, r);
            if (r.Dept != null || r.Project != null) gl.ContactDims[x.Id] = (r.Dept, r.Project);
            return LedgerViews.Contact(gl, x);
        }, v => $"{v.Code} {v.Name}");

    public ContactView RenameContactCode(Caller c, int id, RenameCodeReq r) =>
        exec.Write(c, Permissions.SettingsManage, ApprovalRequirement.Exempt("主数据维护"), AuditAction.SetupContactCodeChanged,
            gl => LedgerViews.Contact(gl, GlOps.RenameContactCode(gl.M, id, r.Code)), v => $"#{v.Id} {v.Code}");

    public ContactView SetContact(Caller c, string name, ContactReq r) =>
        exec.Write(c, ContactWritePermission(r), ApprovalRequirement.Exempt("主数据维护"), AuditAction.SetupContactSaved, gl =>
        {
            var x = GlOps.Named(gl.M.Contacts, k => k.Name, name, "往来方");
            GlOps.SetContact(gl.M, x, r);
            return LedgerViews.Contact(gl, x);
        }, v => $"{v.Code} {v.Name}");

    static string ContactWritePermission(ContactReq r) =>
        r.Customer == true && r.Vendor != true ? Permissions.ArWrite
        : r.Vendor == true && r.Customer != true ? Permissions.ApWrite
        : Permissions.SettingsManage;

    // ---------- 过账设置表（一行一个组合；PUT 新建或替换） ----------

    public IReadOnlyList<GeneralSetupView> GeneralSetups(Caller c) =>
        exec.Read(c, Permissions.SettingsRead, gl => gl.M.GeneralSetups
            .OrderBy(g => g.GenBus, StringComparer.Ordinal).ThenBy(g => g.GenProd, StringComparer.Ordinal)
            .Select(g => new GeneralSetupView(g.GenBus, g.GenProd,
                gl.M.Code(g.SalesAccountId), gl.M.Code(g.CogsAccountId), gl.M.Code(g.PurchaseAccountId),
                gl.M.Code(g.InvAdjAccountId), gl.M.Code(g.DirectCostAppliedAccountId),
                gl.M.Code(g.OverheadAppliedAccountId), gl.M.Code(g.InvtAccrualInterimAccountId),
                gl.M.Code(g.CogsInterimAccountId), gl.M.Code(g.PurchaseVarianceAccountId),
                gl.M.Code(g.InventoryVarianceAccountId), gl.M.Code(g.MfgVarianceAccountId)))
            .ToList());

    /// 返回设置表现在的行数。
    public int PutGeneralSetup(Caller c, GeneralSetupReq r) =>
        exec.Write(c, Permissions.SettingsManage, ApprovalRequirement.Exempt("设置变更"), AuditAction.SetupGeneralSetupSaved, gl =>
        {
            GlOps.PutGeneralSetup(gl.M, r);
            return gl.M.GeneralSetups.Count;
        }, _ => $"{r.GenBusPostingGroup} / {r.GenProdPostingGroup}");

    public GroupCode PutGroup(Caller c, GroupReq r) =>
        exec.Write(c, Permissions.SettingsManage, ApprovalRequirement.Exempt("设置变更"), AuditAction.SetupPostingGroupSaved,
            gl => Snapshot.Copy(GlOps.PutGroup(gl.M, r)), v => v.Code);

    public string PutCustomerGroup(Caller c, PartyGroupReq r) =>
        exec.Write(c, Permissions.SettingsManage, ApprovalRequirement.Exempt("设置变更"), AuditAction.SetupCustomerGroupSaved,
            gl => GlOps.PutPartyGroup(gl.M, gl.M.CustomerGroups, r).Code, v => v);

    public string PutVendorGroup(Caller c, PartyGroupReq r) =>
        exec.Write(c, Permissions.SettingsManage, ApprovalRequirement.Exempt("设置变更"), AuditAction.SetupVendorGroupSaved,
            gl => GlOps.PutPartyGroup(gl.M, gl.M.VendorGroups, r).Code, v => v);
}
