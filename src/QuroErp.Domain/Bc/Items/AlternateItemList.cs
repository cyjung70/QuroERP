namespace QuroErp.Domain.Bc.Items;

/// <summary>One stored item of an item group in an alternate item group, with its standard sales price and stock in all warehouses.</summary>
public sealed record AlternateListItem(
    string ItemGroupCd, string ItemCd, string? ItemClass, string? Plating, string? ValidFlag, decimal? SoUsdPrc, decimal OnhandQty);

/// <summary>The plating R or G item of a row; null fields when the item group has no such item.</summary>
public sealed record AlternateItemPlating(string ItemCd, decimal? SoUsdPrc, decimal OnhandQty);

/// <summary>One row of the alternate item list (SD-BR-608).</summary>
/// <param name="CanAddToCart">The item group has an active item with plating R or empty, which the cart takes (SD-BR-602).</param>
public sealed record AlternateItemListRow(
    string ItemGroupCd, string? ItemClass, AlternateItemPlating? RItem, AlternateItemPlating? GItem, bool CanAddToCart);

/// <summary>The alternate item list (BC-UC-021, SD-BR-608, SD-BR-602).</summary>
public static class AlternateItemListRules
{
    public const string GoldPlating = "G";

    /// <summary>
    /// SD-BR-608: one row per item group, except the current one, in item class then item group code order. The R column is the
    /// item with plating R or empty (MM-BR-808), the G column the item with plating G; with several, the first by item code.
    /// SD-BR-602: a row can open the cart only when its item group has an active item with plating R or empty.
    /// </summary>
    /// <param name="excludeItemGroupCd">The item group of the card the list was opened from; null keeps every group.</param>
    public static IReadOnlyList<AlternateItemListRow> Build(IEnumerable<AlternateListItem> items, string? excludeItemGroupCd) =>
        items
            .Where(i => excludeItemGroupCd is null || !string.Equals(i.ItemGroupCd, excludeItemGroupCd, StringComparison.Ordinal))
            .GroupBy(i => i.ItemGroupCd, StringComparer.Ordinal)
            .Select(ToRow)
            .OrderBy(r => r.ItemClass ?? string.Empty, StringComparer.Ordinal)
            .ThenBy(r => r.ItemGroupCd, StringComparer.Ordinal)
            .ToList();

    /// <summary>Plating R or empty is the item the item group is named after (MM-BR-808).</summary>
    public static bool IsBasePlating(string? plating) => string.IsNullOrEmpty(plating) || plating == Item.DefaultPlating;

    private static AlternateItemListRow ToRow(IGrouping<string, AlternateListItem> group)
    {
        var ordered = group.OrderBy(i => i.ItemCd, StringComparer.Ordinal).ToList();
        var r = ordered.FirstOrDefault(i => IsBasePlating(i.Plating));
        var g = ordered.FirstOrDefault(i => i.Plating == GoldPlating);
        var canAdd = ordered.Any(i => IsBasePlating(i.Plating) && i.ValidFlag != Item.ValidFlagNo);
        return new AlternateItemListRow(group.Key, (r ?? ordered[0]).ItemClass, ToPlating(r), ToPlating(g), canAdd);
    }

    private static AlternateItemPlating? ToPlating(AlternateListItem? item) =>
        item is null ? null : new AlternateItemPlating(item.ItemCd, item.SoUsdPrc, item.OnhandQty);
}
