using Microsoft.AspNetCore.Components;

namespace Ledgerline.Prototypes.Components.Shared;

/// One column of a LedgerGrid: plain text (also the tooltip and the detail panel value), or a cell with links.
/// Num = right-aligned tabular figures; Default = shown until the user picks columns.
public record GridCol<T>(string Key, string Title, Func<T, string> Text, bool Num = false, bool Default = true, int MinWidth = 70,
    int MaxWidth = 280, Func<T, RenderFragment>? Cell = null);
