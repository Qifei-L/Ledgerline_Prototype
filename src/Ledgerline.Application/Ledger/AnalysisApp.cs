using Ledgerline.Application.Governance;
using Ledgerline.Application.Platform;
using Ledgerline.Domain.Platform;
using Ledgerline.Domain.GeneralLedger;
using Ledgerline.Domain.Reporting;

namespace Ledgerline.Application.Ledger;

public sealed record SavedViewRow(string Name, bool Predefined, Dictionary<string, string> Filters);
public sealed record AnaFieldView(string Name, bool Numeric);
public sealed record AnalysisView(long Ms, int RowsIn, AnaLayout Layout, IReadOnlyList<string> Values, IReadOnlyList<string> Columns, bool ColumnsCut,
    int Groups, int GroupsShown, IReadOnlyList<AnalysisRowView> Rows);
public sealed record AnalysisRowView(IReadOnlyList<string> Path, int Depth, Dictionary<string, IReadOnlyList<decimal?>> Cells, IReadOnlyList<decimal?> Total);

/// Saved views of list pages (named filters) and analysis mode (pivots of rows / columns / values / filters).
public sealed class AnalysisApp(BookCommandExecutor exec)
{
    // ---------- Saved views ----------

    public IReadOnlyList<SavedViewRow> Views(Caller c, string? page) =>
        exec.Read(c, Permissions.ReportsRead, gl =>
        {
            var p = page ?? "items";
            return (p == "items" ? ItemFilter.Predefined.Select(x => new SavedViewRow(x.Name, true, new Dictionary<string, string>(x.Filters))) : [])
                .Concat(gl.Views.Where(v => v.Page == p).Select(v => new SavedViewRow(v.Name, false, new Dictionary<string, string>(v.Filters)))).ToList();
        });

    public SavedView SaveView(Caller c, ViewReq r) =>
        exec.Write(c, Permissions.SettingsManage, ApprovalRequirement.Exempt(L.T("Setup change")), AuditAction.AnalysisViewSaved,
            gl => Snapshot.Copy(gl.SaveView(r.Page ?? "items", r.Name, r.Filters ?? new())), v => $"{v.Page} / {v.Name}");

    public DeletedView<int> DeleteView(Caller c, string page, string name) =>
        exec.Write(c, Permissions.SettingsManage, ApprovalRequirement.Exempt(L.T("Setup change")), AuditAction.AnalysisViewDeleted,
            gl => new DeletedView<int>(gl.Views.RemoveAll(v => v.Page == page && v.Name == name)), _ => $"{page} / {name}");

    // ---------- Column choice and row height of lists (UI tables are remembered in the ledger) ----------

    /// The columns (or row height) remembered for one list; null if none was remembered.
    public IReadOnlyList<string>? ColumnPrefs(Caller c, string key) =>
        exec.Read(c, Permissions.ReportsRead, gl => gl.ColumnPrefs.TryGetValue(key, out var v) ? v.ToList() : null);

    /// Remember the columns (or row height) of one list; when keys is null forget it and return to the default.
    public string SetColumnPrefs(Caller c, string key, List<string>? keys) =>
        exec.Write(c, Permissions.SettingsManage, ApprovalRequirement.Exempt(L.T("Setup change")), AuditAction.AnalysisColumnsSaved, gl =>
        {
            if (keys == null) gl.ColumnPrefs.Remove(key);
            else gl.ColumnPrefs[key] = keys.ToList();
            return key;
        }, v => v);

    // ---------- UI preferences (the columns and row spacing that page tables remember; not accounting data, no audit written) ----------

    /// Read one UI preference; returns null if there is none.
    public List<string>? UiPref(Caller c, string key) =>
        exec.Read(c, Permissions.BooksRead, gl => gl.ColumnPrefs.TryGetValue(key, out var v) ? v.ToList() : null);

    /// Change one UI preference (null = delete): locked and saved through the unified entry, with no audit.
    public void SetUiPref(Caller c, string key, List<string>? value) =>
        exec.Write(c.UserId, c.BookId, Permissions.BooksRead, ApprovalRequirement.Exempt(L.T("UI preference; nothing is posted")), c.Channel, gl =>
        {
            if (value == null) gl.ColumnPrefs.Remove(key);
            else gl.ColumnPrefs[key] = value;
            return 0;
        });

    // ---------- Analysis mode ----------

    public IReadOnlyList<AnaFieldView> Fields(Caller c, string page) =>
        exec.Read(c, Permissions.ReportsRead, gl => Analysis.For(gl, page).Fields.Select(f => new AnaFieldView(f.Name, f.Numeric)).ToList());

    public AnalysisView Analyse(Caller c, AnalysisReq r) =>
        exec.Read(c, Permissions.ReportsRead, gl =>
        {
            var set = Analysis.For(gl, r.Page);
            var layout = r.Saved != null
                ? (gl.Analyses.FirstOrDefault(a => a.Page == r.Page && a.Name == r.Saved) ?? throw new ArgumentException(L.T("No saved analysis: {0}", r.Saved))).Layout
                : r.Layout ?? new AnaLayout();
            var res = Analysis.Pivot(Analysis.RowsOf(gl, r.Page, r.Filters), set, layout);
            var vals = layout.Values.Count > 0 ? layout.Values : [new AnaValue { Field = set.Fields[0].Name, Agg = "count" }];
            IReadOnlyList<decimal?> Cells(Acc[]? a) => vals.Select((v, k) => a?[k].Get(v.Agg)).ToList();
            return new AnalysisView(res.Ms, res.RowCount, Snapshot.Copy(layout),
                vals.Select(v => L.T("{0} ({1})", v.Field, Analysis.AggText(v.Agg))).ToList(),
                res.ColumnKeys.ToList(), res.ColumnsCut, res.Nodes.Count, Math.Min(res.Nodes.Count, 2000),
                res.Nodes.Take(2000).Select(n => new AnalysisRowView(n.Path.ToList(), n.Depth,
                    res.ColumnKeys.ToDictionary(k => k, k => Cells(n.Cells.GetValueOrDefault(k))),
                    Cells(n.Cells.GetValueOrDefault("")))).ToList());
        });

    /// The analysis fields given to the UI: for each field, the text and value for these rows are worked out inside the lock first, and the fields handed out no longer touch the ledger.
    internal static AnaSet Materialized(AnaSet set, IReadOnlyCollection<object> rows) => new()
    {
        Page = set.Page,
        Fields = set.Fields.Select(f =>
        {
            var distinct = rows.Distinct(ReferenceEqualityComparer.Instance).ToList();
            var text = distinct.ToDictionary(r => r!, f.Text, ReferenceEqualityComparer.Instance);
            var num = f.Number == null ? null : distinct.ToDictionary(r => r!, f.Number, ReferenceEqualityComparer.Instance);
            return new AnaField(f.Name, r => text[r], num == null ? null : r => num[r]);
        }).ToList()
    };

    public IReadOnlyList<SavedAnalysis> Analyses(Caller c, string? page) =>
        exec.Read(c, Permissions.ReportsRead, gl => Snapshot.CopyAll(gl.Analyses.Where(a => page == null || a.Page == page)));

    public SavedAnalysis SaveAnalysis(Caller c, SaveAnalysisReq r) =>
        exec.Write(c, Permissions.SettingsManage, ApprovalRequirement.Exempt(L.T("Setup change")), AuditAction.AnalysisAnalysisSaved,
            gl => Snapshot.Copy(gl.SaveAnalysis(r.Page, r.Name, r.Layout)), v => $"{v.Page} / {v.Name}");

    public DeletedView<int> DeleteAnalysis(Caller c, string page, string name) =>
        exec.Write(c, Permissions.SettingsManage, ApprovalRequirement.Exempt(L.T("Setup change")), AuditAction.AnalysisAnalysisDeleted,
            gl => new DeletedView<int>(gl.Analyses.RemoveAll(a => a.Page == page && a.Name == name)), _ => $"{page} / {name}");
}
