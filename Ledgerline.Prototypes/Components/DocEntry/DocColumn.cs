using Microsoft.AspNetCore.Components;

namespace Ledgerline.Prototypes.Components.DocEntry;

/// One column of a DocLines table, declared by the page. The page decides which columns exist (a column with Visible = false is left out) and
/// renders the cell contents; DocLines renders the header and the cell elements (MudTh / MudTd) around them.
public sealed class DocColumn<TLine>
{
    /// Header text ("" for a column without a caption, such as the remove button column).
    public string Header { get; init; } = "";
    /// CSS class of the header cell (column width classes ll-lc-*, ll-dt-num for numbers).
    public string? HeaderClass { get; init; }
    /// CSS class of the body cell, the same whether the row is shown or being edited.
    public string? CellClass { get; init; }
    /// Whether the column is in the table at the moment (the columns follow the line types).
    public bool Visible { get; init; } = true;
    /// The cell content of a row that is shown as text.
    public RenderFragment<TLine>? Display { get; init; }
    /// The cell content of the row being edited (input controls); when null the display content is used.
    public RenderFragment<TLine>? Edit { get; init; }
}
