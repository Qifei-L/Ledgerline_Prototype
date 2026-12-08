using Ledgerline.Application.Platform;
using Ledgerline.Domain.Platform;
using Ledgerline.Prototypes.GeneralLedger;

namespace Ledgerline.Application.Ledger;

public sealed record SavedViewRow(string Name, bool Predefined, Dictionary<string, string> Filters);
public sealed record AnaFieldView(string Name, bool Numeric);
public sealed record AnalysisView(long Ms, int RowsIn, AnaLayout Layout, IReadOnlyList<string> Values, IReadOnlyList<string> Columns, bool ColumnsCut,
    int Groups, int GroupsShown, IReadOnlyList<AnalysisRowView> Rows);
public sealed record AnalysisRowView(IReadOnlyList<string> Path, int Depth, Dictionary<string, IReadOnlyList<decimal?>> Cells, IReadOnlyList<decimal?> Total);

/// 列表页的保存视图（命名筛选）和分析模式（行 / 列 / 值 / 筛选 的透视）。
public sealed class AnalysisApp(BookCommandExecutor exec)
{
    // ---------- 保存视图 ----------

    public IReadOnlyList<SavedViewRow> Views(Caller c, string? page) =>
        exec.Read(c, Permissions.ReportsRead, gl =>
        {
            var p = page ?? "items";
            return (p == "items" ? ItemFilter.Predefined.Select(x => new SavedViewRow(x.Name, true, new Dictionary<string, string>(x.Filters))) : [])
                .Concat(gl.Views.Where(v => v.Page == p).Select(v => new SavedViewRow(v.Name, false, new Dictionary<string, string>(v.Filters)))).ToList();
        });

    public SavedView SaveView(Caller c, ViewReq r) =>
        exec.Write(c, Permissions.SettingsManage, ApprovalRequirement.Exempt("设置变更"), AuditAction.AnalysisViewSaved,
            gl => Snapshot.Copy(gl.SaveView(r.Page ?? "items", r.Name, r.Filters ?? new())), v => $"{v.Page} / {v.Name}");

    public DeletedView<int> DeleteView(Caller c, string page, string name) =>
        exec.Write(c, Permissions.SettingsManage, ApprovalRequirement.Exempt("设置变更"), AuditAction.AnalysisViewDeleted,
            gl => new DeletedView<int>(gl.Views.RemoveAll(v => v.Page == page && v.Name == name)), _ => $"{page} / {name}");

    // ---------- 分析模式 ----------

    public IReadOnlyList<AnaFieldView> Fields(Caller c, string page) =>
        exec.Read(c, Permissions.ReportsRead, gl => Analysis.For(gl, page).Fields.Select(f => new AnaFieldView(f.Name, f.Numeric)).ToList());

    public AnalysisView Analyse(Caller c, AnalysisReq r) =>
        exec.Read(c, Permissions.ReportsRead, gl =>
        {
            var set = Analysis.For(gl, r.Page);
            var layout = r.Saved != null
                ? (gl.Analyses.FirstOrDefault(a => a.Page == r.Page && a.Name == r.Saved) ?? throw new ArgumentException($"没有保存的分析：{r.Saved}")).Layout
                : r.Layout ?? new AnaLayout();
            var res = Analysis.Pivot(Analysis.RowsOf(gl, r.Page, r.Filters), set, layout);
            var vals = layout.Values.Count > 0 ? layout.Values : [new AnaValue { Field = set.Fields[0].Name, Agg = "count" }];
            IReadOnlyList<decimal?> Cells(Acc[]? a) => vals.Select((v, k) => a?[k].Get(v.Agg)).ToList();
            return new AnalysisView(res.Ms, res.RowCount, Snapshot.Copy(layout),
                vals.Select(v => $"{v.Field}（{Analysis.AggText(v.Agg)}）").ToList(),
                res.ColumnKeys.ToList(), res.ColumnsCut, res.Nodes.Count, Math.Min(res.Nodes.Count, 2000),
                res.Nodes.Take(2000).Select(n => new AnalysisRowView(n.Path.ToList(), n.Depth,
                    res.ColumnKeys.ToDictionary(k => k, k => Cells(n.Cells.GetValueOrDefault(k))),
                    Cells(n.Cells.GetValueOrDefault("")))).ToList());
        });

    public IReadOnlyList<SavedAnalysis> Analyses(Caller c, string? page) =>
        exec.Read(c, Permissions.ReportsRead, gl => Snapshot.CopyAll(gl.Analyses.Where(a => page == null || a.Page == page)));

    public SavedAnalysis SaveAnalysis(Caller c, SaveAnalysisReq r) =>
        exec.Write(c, Permissions.SettingsManage, ApprovalRequirement.Exempt("设置变更"), AuditAction.AnalysisAnalysisSaved,
            gl => Snapshot.Copy(gl.SaveAnalysis(r.Page, r.Name, r.Layout)), v => $"{v.Page} / {v.Name}");

    public DeletedView<int> DeleteAnalysis(Caller c, string page, string name) =>
        exec.Write(c, Permissions.SettingsManage, ApprovalRequirement.Exempt("设置变更"), AuditAction.AnalysisAnalysisDeleted,
            gl => new DeletedView<int>(gl.Analyses.RemoveAll(a => a.Page == page && a.Name == name)), _ => $"{page} / {name}");
}
