namespace Ledgerline.Prototypes.Components.Shared;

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
