using Ledgerline.Application.Governance;
using Ledgerline.Application.Platform;
using Ledgerline.Domain.Platform;
using Ledgerline.Domain.GeneralLedger;

namespace Ledgerline.Application.Ledger;

public sealed record GeneralSetupView(string GenBusPostingGroup, string GenProdPostingGroup, string? Sales, string? Cogs, string? Purchase,
    string? InventoryAdjustment, string? DirectCostApplied, string? OverheadApplied, string? InvtAccrualInterim, string? CogsInterim,
    string? PurchaseVariance, string? InventoryVariance, string? MfgVariance);

/// The setup application layer: parties (G/L card fields), posting setup table, posting groups.
public sealed class SetupApp(BookCommandExecutor exec)
{
    // ---------- Parties ----------

    public ContactView AddContact(Caller c, ContactReq r) =>
        exec.Write(c, ContactWritePermission(r), ApprovalRequirement.Exempt(L.T("Master data maintenance")), AuditAction.SetupContactCreated, gl =>
        {
            var x = GlOps.AddContact(gl.M, r);
            if (r.Dept != null || r.Project != null) gl.ContactDims.Set(x.Id, (r.Dept, r.Project));
            return LedgerViews.Contact(gl, x);
        }, v => $"{v.Code} {v.Name}");

    public ContactView RenameContactCode(Caller c, int id, RenameCodeReq r) =>
        exec.Write(c, Permissions.SettingsManage, ApprovalRequirement.Exempt(L.T("Master data maintenance")), AuditAction.SetupContactCodeChanged,
            gl => LedgerViews.Contact(gl, GlOps.RenameContactCode(gl.M, id, r.Code)), v => $"#{v.Id} {v.Code}");

    public ContactView SetContact(Caller c, string name, ContactReq r) =>
        exec.Write(c, ContactWritePermission(r), ApprovalRequirement.Exempt(L.T("Master data maintenance")), AuditAction.SetupContactSaved, gl =>
        {
            var x = GlOps.Named(gl.M.Contacts.ScanAll(), k => k.Name, name, L.T("Customer/vendor"));
            GlOps.SetContact(gl.M, x, r);
            return LedgerViews.Contact(gl, x);
        }, v => $"{v.Code} {v.Name}");

    /// The customer / vendor name in the breadcrumb: number + name; null when there is no such party.
    public string? ContactTitle(Caller c, int id, CvSide side) =>
        exec.Read(c, side == CvSide.Customer ? Permissions.ArRead : Permissions.ApRead, gl => gl.M.ContactById(id) is { } x
            ? $"{(side == CvSide.Customer ? x.Cust.No : x.Vend.No)} {x.Name}".Trim()
            : null);

    static string ContactWritePermission(ContactReq r) =>
        r.Customer == true && r.Vendor != true ? Permissions.ArWrite
        : r.Vendor == true && r.Customer != true ? Permissions.ApWrite
        : Permissions.SettingsManage;

    // ---------- Posting setup table (one row per combination; PUT creates or replaces) ----------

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

    /// Returns the current number of rows of the setup table.
    public int PutGeneralSetup(Caller c, GeneralSetupReq r) =>
        exec.Write(c, Permissions.SettingsManage, ApprovalRequirement.Exempt(L.T("Setup change")), AuditAction.SetupGeneralSetupSaved, gl =>
        {
            GlOps.PutGeneralSetup(gl.M, r);
            return gl.M.GeneralSetups.Count;
        }, _ => $"{r.GenBusPostingGroup} / {r.GenProdPostingGroup}");

    public GroupCode PutGroup(Caller c, GroupReq r) =>
        exec.Write(c, Permissions.SettingsManage, ApprovalRequirement.Exempt(L.T("Setup change")), AuditAction.SetupPostingGroupSaved,
            gl => Snapshot.Copy(GlOps.PutGroup(gl.M, r)), v => v.Code);

    // ---------- General business / General product / Inventory posting groups (code + description) ----------

    /// The posting groups page: each group's code, description and where it is used.
    public IReadOnlyList<PostingGroupRow> PostingGroups(Caller c, PostingGroupKind k) =>
        exec.Read(c, Permissions.SettingsRead, gl => GlOps.Groups(gl.M, k).OrderBy(g => g.Code, StringComparer.Ordinal)
            .Select(g => new PostingGroupRow(g.Code, g.Description, GlOps.GroupUses(gl, k, g.Code))).ToList());

    public string AddPostingGroup(Caller c, PostingGroupKind k, string code, string? description) =>
        exec.Write(c, Permissions.SettingsManage, ApprovalRequirement.Exempt(L.T("Setup change")), AuditAction.SetupPostingGroupCreated,
            gl => GlOps.AddGroup(gl.M, k, code, description).Code, v => $"{GlOps.GroupKindName(k)} {v}");

    public string SetPostingGroupDescription(Caller c, PostingGroupKind k, string code, string? description) =>
        exec.Write(c, Permissions.SettingsManage, ApprovalRequirement.Exempt(L.T("Setup change")), AuditAction.SetupPostingGroupSaved,
            gl => GlOps.SetGroupDescription(gl.M, k, code, description).Code, v => $"{GlOps.GroupKindName(k)} {v}");

    public string DeletePostingGroup(Caller c, PostingGroupKind k, string code) =>
        exec.Write(c, Permissions.SettingsManage, ApprovalRequirement.Exempt(L.T("Setup change")), AuditAction.SetupPostingGroupDeleted,
            gl => GlOps.DeleteGroup(gl, k, code).Code, v => $"{GlOps.GroupKindName(k)} {v}");

    public string PutCustomerGroup(Caller c, PartyGroupReq r) =>
        exec.Write(c, Permissions.SettingsManage, ApprovalRequirement.Exempt(L.T("Setup change")), AuditAction.SetupCustomerGroupSaved,
            gl =>
            {
                gl.RequireKind(r.Account, AccKind.Receivable, L.T("Receivables account of the customer posting group"));
                return GlOps.PutPartyGroup(gl.M, gl.M.CustomerGroups, r).Code;
            }, v => v);

    public string PutVendorGroup(Caller c, PartyGroupReq r) =>
        exec.Write(c, Permissions.SettingsManage, ApprovalRequirement.Exempt(L.T("Setup change")), AuditAction.SetupVendorGroupSaved,
            gl =>
            {
                gl.RequireKind(r.Account, AccKind.Payable, L.T("Payables account of the vendor posting group"));
                return GlOps.PutPartyGroup(gl.M, gl.M.VendorGroups, r).Code;
            }, v => v);

    /// The description and alternative groups of a customer / vendor posting group.
    public string PutPartyGroupAlternatives(Caller c, CvSide side, PartyGroupAltReq r) =>
        exec.Write(c, Permissions.SettingsManage, ApprovalRequirement.Exempt(L.T("Setup change")),
            side == CvSide.Customer ? AuditAction.SetupCustomerGroupSaved : AuditAction.SetupVendorGroupSaved,
            gl => GlOps.PutPartyGroupAlternatives(gl.M, side == CvSide.Customer, r).Code, v => v);

    // ---------- UI ----------

    /// The customer / vendor posting groups page: posting groups (read-only for the UI), each group's account names and the names of the parties in the group (by group code).
    public PartyGroupListData PartyGroupList(Caller c, CvSide side) =>
        exec.Read(c, Permissions.SettingsRead, gl =>
        {
            var groups = (side == CvSide.Customer ? gl.M.CustomerGroups : gl.M.VendorGroups).ToList();
            return new PartyGroupListData(groups,
                groups.Select(g => (int)g.AccountId).Distinct().ToDictionary(a => a, a => gl.M.AccLabel(a)),
                groups.Select(g => g.Code).Distinct().ToDictionary(code => code, code => string.Join(L.T(" · "),
                    gl.M.Contacts.ScanAll().Where(x => (side == CvSide.Customer ? x.CustomerGroup : x.VendorGroup) == code).Select(x => x.Name))));
        });

    /// The general posting setup page: setup rows (sorted by business group, product group, read-only for the UI), general business / product posting groups, the name table (account names and codes).
    public GeneralSetupListData GeneralSetupList(Caller c) =>
        exec.Read(c, Permissions.SettingsRead, gl => new GeneralSetupListData(
            gl.M.GeneralSetups.OrderBy(x => x.GenBus).ThenBy(x => x.GenProd).ToList(), gl.M.GenBusGroups.ToList(), gl.M.GenProdGroups.ToList(), NamesView.OfSetup(gl)));

    /// The payment terms / bank account posting groups page (read-only for the UI): bank posting groups and bank accounts, payment / reminder / finance charge terms, payment tolerance, customer and vendor posting groups,
    /// the names of the parties that use each payment term (by term code), the name table (account names and codes).
    public TermsPageData TermsPage(Caller c) =>
        exec.Read(c, Permissions.SettingsRead, gl => new TermsPageData(gl.M.BankGroups.ToList(), gl.M.BankAccounts.ToList(),
            gl.M.PaymentTermsList.ToList(), gl.M.ReminderTermsList.ToList(), gl.M.FinChargeTermsList.ToList(),
            gl.M.PaymentTolerancePct, gl.M.MaxPaymentTolerance, gl.M.CustomerGroups.ToList(), gl.M.VendorGroups.ToList(),
            gl.M.PaymentTermsList.Select(t => t.Code).Distinct().ToDictionary(code => code,
                code => string.Join(L.T(" · "), gl.M.Contacts.ScanAll().Where(x => x.PaymentTerms == code).Select(x => x.Name))),
            NamesView.OfSetup(gl)));
}

/// The payment terms / bank account posting groups page (read-only for the UI): bank posting groups, bank accounts, payment / reminder / finance charge terms, payment tolerance % and maximum amount,
/// customer / vendor posting groups, party names by payment term code, the name table.
public sealed record TermsPageData(List<PartyGroup> BankGroups, List<BankAccount> BankAccounts, List<PaymentTerms> PaymentTerms,
    List<ReminderTerms> ReminderTerms, List<FinChargeTerms> FinChargeTerms, decimal PaymentTolerancePct, decimal MaxPaymentTolerance,
    List<PartyGroup> CustomerGroups, List<PartyGroup> VendorGroups, IReadOnlyDictionary<string, string> TermsUsers, NamesView Names);

/// The general posting setup page (read-only for the UI): setup rows, general business / product posting groups, the name table.
public sealed record GeneralSetupListData(List<GeneralSetup> Rows, List<GroupCode> GenBusGroups, List<GroupCode> GenProdGroups, NamesView Names);

/// One row of the general business / general product / inventory posting groups page: code, description, where used (not used = empty, can be deleted).
public sealed record PostingGroupRow(string Code, string Description, IReadOnlyList<GroupUse> Uses);

/// The posting groups page (read-only for the UI): posting groups, account names by account system id, member names by group code.
public sealed record PartyGroupListData(IReadOnlyList<PartyGroup> Groups, IReadOnlyDictionary<int, string> Accounts, IReadOnlyDictionary<string, string> Members);
