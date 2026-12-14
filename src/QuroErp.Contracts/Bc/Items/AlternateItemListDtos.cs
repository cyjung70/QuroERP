namespace QuroErp.Contracts.Bc.Items;

/// <summary>Alternate item list API routes (BC-UC-021), under <see cref="AlternateItemGroupRoutes.Base"/>.</summary>
public static class AlternateItemListRoutes
{
    /// <summary>GET {alternate item group id}/item-groups?excludeItemGroup=</summary>
    public const string ItemGroups = "{id:long}/item-groups";

    public static string For(long alternateItemGroupId, string? excludeItemGroup = null) =>
        $"{AlternateItemGroupRoutes.Base}/{alternateItemGroupId}/item-groups"
        + (excludeItemGroup is null ? string.Empty : "?excludeItemGroup=" + Uri.EscapeDataString(excludeItemGroup));
}

/// <summary>
/// One item group of the alternate item group (SD-BR-608). R and G columns are null when the item group has no item with that
/// plating. Price is the item's standard sales price; stock is the sum of all warehouses.
/// </summary>
/// <param name="CanAddToCart">The row opens the cart: the item group has an active item with plating R or empty (SD-BR-602).</param>
public sealed record AlternateItemListRowDto(
    string ItemGroupCd,
    string? ItemClass,
    string? RItemCd,
    decimal? RSoUsdPrc,
    decimal? ROnhandQty,
    string? GItemCd,
    decimal? GSoUsdPrc,
    decimal? GOnhandQty,
    bool CanAddToCart);
