using Ledgerline.Domain.GeneralLedger;
using Ledgerline.Domain.Reporting;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;

namespace Ledgerline.Prototypes.Components.Pages.Finance;

/// Application status: what a customer / vendor ledger entry was applied to (or paid by), shown in lists without opening cards.
/// First arrange the application status fetched by the application layer with Of (document links and amounts all worked out), then draw it with Cell; drawing no longer touches the ledger.
public static class AppliedUi
{
    /// How many counterparts a cell shows before "and N more" (the full list is in the tooltip).
    const int Shown = 3;

    /// One counterpart: its link (document, or ledger entry when it has none), its number and the amount applied.
    public sealed record Part(string Href, string No, string Amount);

    /// What an entry was applied to, worked out in the book lock.
    public sealed record Applied(List<Part> Parts, string? Unapplied, string Full)
    {
        public static readonly Applied None = new([], null, "");
    }

    /// Payments, refunds and credit memos pay other entries; what is left on them is "Unapplied".
    public static bool IsPaying(CvEntry e) => e.DocType is CvDocType.Payment or CvDocType.Refund or CvDocType.CreditMemo;

    static string NoOf(AppliedPart p) => p.Other.DocNo != "" ? p.Other.DocNo : $"#{p.Other.No}";

    /// The counterparts, their links and amounts (in the entry's currency). The applied parts come from FinanceApp,
    /// the document links from LedgerApp.DocRefs, the currency decimals from FinanceApp.CurrencyDecimals.
    public static Applied Of(IReadOnlyList<AppliedPart> applied, CvEntry e, Ledgerline.Application.Ledger.DocRefsView refs,
        IReadOnlyDictionary<string, int> decimals)
    {
        var parts = applied.Select(p => new Part(
            Ui.DocHref(refs, p.Other.DocNo, p.Other.DocId) ?? Ui.EntryLink(p.Other.Side, p.Other.No),
            NoOf(p),
            Ui.Amt(decimals, e.Currency, p.Amount))).ToList();
        var unapplied = IsPaying(e) && e.Remaining != 0 ? L.T("Unapplied of {0}", Ui.Amt(decimals, e.Currency, Math.Abs(e.Remaining))) : null;
        var items = parts.Select(p => $"{p.No} {p.Amount}").ToList();
        if (unapplied != null) items.Add(unapplied);
        return new Applied(parts, unapplied, string.Join("; ", items));
    }

    /// The full text, e.g. "SI-019 3,000.00; SI-020 1,240.00; Unapplied 10,000.00".
    public static string Text(Applied a) => a.Full;

    /// The cell: the first few counterpart documents as links, "and N more" for the rest, the unapplied rest last.
    public static RenderFragment Cell(Applied a) => b => Write(b, a);

    /// Several entries in one cell (a bank entry posted with more than one customer / vendor entry).
    public static RenderFragment Cell(IReadOnlyList<Applied> all) => b =>
    {
        for (var i = 0; i < all.Count; i++)
        {
            if (i > 0) b.AddContent(0, L.T("; "));
            Write(b, all[i]);
        }
    };

    static void Write(RenderTreeBuilder b, Applied a)
    {
        if (a.Full == "") return;
        b.OpenElement(0, "span");
        b.AddAttribute(1, "title", a.Full);
        b.AddAttribute(2, "style", "white-space:nowrap");
        // 1. The first counterparts, each linked to its document (or its ledger entry when it has none).
        for (var i = 0; i < Math.Min(Shown, a.Parts.Count); i++)
        {
            var p = a.Parts[i];
            if (i > 0) b.AddContent(3, "; ");
            b.AddContent(4, Ui.Link(p.Href, p.No));
            b.AddContent(5, " " + p.Amount);
        }
        // 2. The rest as a count; the tooltip has them all.
        if (a.Parts.Count > Shown) b.AddContent(6, L.T(" and {0} more items", a.Parts.Count));
        // 3. What a payment still has to apply.
        if (a.Unapplied != null)
        {
            if (a.Parts.Count > 0) b.AddContent(7, "; ");
            b.OpenElement(8, "span");
            b.AddAttribute(9, "style", "color:var(--mud-palette-warning-darken)");
            b.AddContent(10, a.Unapplied);
            b.CloseElement();
        }
        b.CloseElement();
    }
}
