using QuroErp.Contracts.Mm.Inventory;

namespace QuroErp.Web.Components.Pages.Mm.Models;

/// <summary>
/// The inventory closing cancel form (MM-UC-030): only the last closed month, which cancel reopens (MM-BR-403, MM-BR-406).
/// </summary>
public sealed class InventoryClosingCancelModel
{
    /// <summary>The last closed month YYYY-MM; null when no month is closed.</summary>
    public string? ClosedMonth { get; set; }

    /// <summary>The month as shown: YYYY-MM, or the "none" text when no month is closed.</summary>
    public string? LastClosedMonth { get; set; }

    /// <summary>The form for the closing state the API returned.</summary>
    public static InventoryClosingCancelModel From(InventoryClosingDto closing, string noneText) => new()
    {
        ClosedMonth = closing.LastClosedMonth,
        LastClosedMonth = closing.LastClosedMonth ?? noneText,
    };
}
