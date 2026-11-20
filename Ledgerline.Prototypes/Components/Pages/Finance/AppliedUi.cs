using Ledgerline.Prototypes.GeneralLedger;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;

namespace Ledgerline.Prototypes.Components.Pages.Finance;

/// 核销情况: what a customer / vendor ledger entry was applied to (or paid by), shown in lists without opening cards.
public static class AppliedUi
{
    /// How many counterparts a cell shows before "等 N 笔" (the full list is in the tooltip).
    const int Shown = 3;

    /// Payments, refunds and credit memos pay other entries; what is left on them is "未核销".
    public static bool IsPaying(CvEntry e) => e.DocType is CvDocType.Payment or CvDocType.Refund or CvDocType.CreditMemo;

    static string NoOf(AppliedPart p) => p.Other.DocNo != "" ? p.Other.DocNo : $"#{p.Other.No}";

    /// The full text, e.g. "SI-019 3,000.00; SI-020 1,240.00; 未核销 10,000.00" (amounts in the entry's currency).
    public static string Text(GlBook gl, CvEntry e)
    {
        var items = gl.AppliedOf(e).Select(p => $"{NoOf(p)} {Ui.Amt(gl, e.Currency, p.Amount)}").ToList();
        if (IsPaying(e) && e.Remaining != 0) items.Add($"未核销 {Ui.Amt(gl, e.Currency, Math.Abs(e.Remaining))}");
        return string.Join("; ", items);
    }

    /// The cell: the first few counterpart documents as links, "等 N 笔" for the rest, the unapplied rest last.
    public static RenderFragment Cell(GlBook gl, CvEntry e) => b => Write(b, gl, e);

    /// Several entries in one cell (a bank entry posted with more than one customer / vendor entry).
    public static RenderFragment Cell(GlBook gl, IReadOnlyList<CvEntry> entries) => b =>
    {
        for (var i = 0; i < entries.Count; i++)
        {
            if (i > 0) b.AddContent(0, "；");
            Write(b, gl, entries[i]);
        }
    };

    static void Write(RenderTreeBuilder b, GlBook gl, CvEntry e)
    {
        var parts = gl.AppliedOf(e);
        var full = Text(gl, e);
        if (full == "") return;
        b.OpenElement(0, "span");
        b.AddAttribute(1, "title", full);
        b.AddAttribute(2, "style", "white-space:nowrap");
        // 1. The first counterparts, each linked to its document (or its ledger entry when it has none).
        for (var i = 0; i < Math.Min(Shown, parts.Count); i++)
        {
            var p = parts[i];
            if (i > 0) b.AddContent(3, "; ");
            b.AddContent(4, Ui.Link(Ui.DocHref(gl, p.Other.DocNo, p.Other.DocId) ?? Ui.EntryLink(p.Other.Side, p.Other.No), NoOf(p)));
            b.AddContent(5, " " + Ui.Amt(gl, e.Currency, p.Amount));
        }
        // 2. The rest as a count; the tooltip has them all.
        if (parts.Count > Shown) b.AddContent(6, $" 等 {parts.Count} 笔");
        // 3. What a payment still has to apply.
        if (IsPaying(e) && e.Remaining != 0)
        {
            if (parts.Count > 0) b.AddContent(7, "; ");
            b.OpenElement(8, "span");
            b.AddAttribute(9, "style", "color:var(--mud-palette-warning-darken)");
            b.AddContent(10, $"未核销 {Ui.Amt(gl, e.Currency, Math.Abs(e.Remaining))}");
            b.CloseElement();
        }
        b.CloseElement();
    }
}
