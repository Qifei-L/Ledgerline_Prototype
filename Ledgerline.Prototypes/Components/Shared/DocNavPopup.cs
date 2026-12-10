namespace Ledgerline.Prototypes.Components.Shared;

/// Opens Find entries as a large popup over the current page (one per browser tab), so looking up a document's entries needs no page jump.
public sealed class DocNavPopup
{
    public string? Doc { get; private set; }
    public DateTime? Date { get; private set; }
    public bool Visible { get; private set; }
    public event Action? Changed;

    public void Open(string? doc, DateTime? date = null)
    {
        Doc = string.IsNullOrWhiteSpace(doc) ? null : doc.Trim();
        Date = date;
        Visible = true;
        Changed?.Invoke();
    }

    public void Close()
    {
        if (!Visible) return;
        Visible = false;
        Changed?.Invoke();
    }
}
