namespace Ledgerline.Web.Shared;

/// <summary>How prominent a field is on a card, like BC's Importance property.</summary>
public enum Importance
{
    /// <summary>Shown always, and its value is repeated in the FastTab header when the tab is collapsed.</summary>
    Promoted,
    /// <summary>Shown always.</summary>
    Standard,
    /// <summary>Hidden until the user clicks "Show more" on the FastTab.</summary>
    Additional,
}

/// <summary>Lightweight book context surfaced at the right end of the top BC command bar.</summary>
public sealed record PageContextMeta(string BaseCurrency, string BookSchema, DateOnly? LockDate, bool ReadOnly);
