namespace QuroErp.Domain.Sd.Catalog;

/// <summary>
/// The item catalog conditions after normalizing (SD-BR-606): item class and item code are starts, item name is contained, all
/// upper case and compared without case. ValidFlag is Y or N; null means every item (DISPLAY_OPTIONS ALL).
/// </summary>
public sealed record ItemCatalogFilter(string? ItemClassPrefix, string? ItemCdPrefix, string? ItemNameContains, string? ValidFlag);

/// <summary>
/// An item of a group that has at least one item matching the catalog conditions. GroupCd is the item group (MM-BR-808), or the
/// item code when the item has none.
/// </summary>
public sealed record ItemCatalogItem(
    long Id, string GroupCd, string ItemCd, string? ItemName, string? ItemClass, string? Plating, string? ValidFlag,
    decimal? SoUsdPrc, decimal OnhandQty, bool HasImage, long? AlternateItemGroupId);

/// <summary>One page of the catalog: the first and last item group code of its cards (SD-UC-028 step 2).</summary>
public sealed record ItemCatalogPageRange(int Page, string FirstGroupCd, string LastGroupCd);

/// <summary>
/// One card per item group (SD-BR-606, SD-BR-607). ItemClass is the class of the card item. CartItemCd is the item an add to
/// cart takes, null when the group has none (SD-BR-602). AlternateItemGroupId opens the alternate item list when set
/// (SD-BR-608). Items are every item of the group; an item not in use is shown red.
/// </summary>
public sealed record ItemCatalogCard(
    string ItemGroupCd, string? ItemClass, bool HasImage, string? CartItemCd, long? AlternateItemGroupId,
    IReadOnlyList<ItemCatalogItem> Items);

/// <summary>Item catalog rules (SD-UC-028): conditions, the card of an item group, its order and its pages.</summary>
public static class ItemCatalog
{
    /// <summary>Cards on one page (SD-BR-606).</summary>
    public const int PageSize = 18;

    /// <summary>Used (Y), the default of the use flag condition (SD-BR-606).</summary>
    public const string InUse = "Y";

    public const string NotInUse = "N";

    /// <summary>
    /// SD-BR-606: the conditions as given. Blank text is no condition; text is trimmed and upper case. The use flag is Y by
    /// default; N keeps N, any other value (ALL) is every item.
    /// </summary>
    public static ItemCatalogFilter Filter(string? itemClass, string? itemCd, string? itemName, string? validFlag)
    {
        var flag = validFlag?.Trim().ToUpperInvariant();
        return new ItemCatalogFilter(
            Text(itemClass), Text(itemCd), Text(itemName),
            string.IsNullOrEmpty(flag) || flag == InUse ? InUse : flag == NotInUse ? NotInUse : null);
    }

    /// <summary>The page asked for, 1 when none or below 1.</summary>
    public static int PageOf(int? page) => page is > 0 ? page.Value : 1;

    /// <summary>SD-BR-602, SD-BR-607: plating R or empty — the item the group is named after (MM-BR-808).</summary>
    public static bool IsBasePlating(string? plating) => string.IsNullOrWhiteSpace(plating) || plating.Trim() == "R";

    /// <summary>SD-BR-606: an item not in use is shown red. Only N is not in use; a migrated empty flag counts as used.</summary>
    public static bool IsNotInUse(ItemCatalogItem item) => item.ValidFlag?.Trim() == NotInUse;

    /// <summary>
    /// SD-BR-602: the item an add to cart takes from the group — an item in use with plating R or empty, the first by item code.
    /// Null when the group has none, so the add is refused (SD-E-602).
    /// </summary>
    public static ItemCatalogItem? CartItem(IEnumerable<ItemCatalogItem> groupItems) =>
        groupItems.Where(i => IsBasePlating(i.Plating) && !IsNotInUse(i))
            .OrderBy(i => i.ItemCd, StringComparer.Ordinal)
            .FirstOrDefault();

    /// <summary>
    /// SD-BR-607: the card item, whose image and item class the card shows: plating R or empty first, then by item code. The
    /// image is that item's, else the next item's in this order that has one.
    /// </summary>
    public static IReadOnlyList<ItemCatalogItem> CardOrder(IEnumerable<ItemCatalogItem> groupItems) =>
        [.. groupItems.OrderByDescending(i => IsBasePlating(i.Plating)).ThenBy(i => i.ItemCd, StringComparer.Ordinal)];

    /// <summary>
    /// SD-BR-606: the cards of the given items, one per item group, by item class (none first), item group and item code. The
    /// items of a card are every item of the group by item code; its stock is the sum over every warehouse (read per item).
    /// </summary>
    public static IReadOnlyList<ItemCatalogCard> Cards(IEnumerable<ItemCatalogItem> items) =>
        [.. items.GroupBy(i => i.GroupCd, StringComparer.Ordinal)
            .Select(Card)
            .OrderBy(c => c.ItemClass is not null)
            .ThenBy(c => c.ItemClass, StringComparer.Ordinal)
            .ThenBy(c => c.ItemGroupCd, StringComparer.Ordinal)];

    /// <summary>The cards of one page; empty after the last page.</summary>
    public static IReadOnlyList<ItemCatalogCard> Page(IReadOnlyList<ItemCatalogCard> cards, int page) =>
        [.. cards.Skip((PageOf(page) - 1) * PageSize).Take(PageSize)];

    /// <summary>The pages of the cards, each named by its first and last item group code (SD-UC-028 step 2).</summary>
    public static IReadOnlyList<ItemCatalogPageRange> Pages(IReadOnlyList<ItemCatalogCard> cards) =>
        [.. cards.Chunk(PageSize).Select((c, i) => new ItemCatalogPageRange(i + 1, c[0].ItemGroupCd, c[^1].ItemGroupCd))];

    private static ItemCatalogCard Card(IGrouping<string, ItemCatalogItem> group)
    {
        var ordered = CardOrder(group);
        return new ItemCatalogCard(
            group.Key,
            ordered[0].ItemClass,
            ordered.Any(i => i.HasImage),
            CartItem(group)?.ItemCd,
            ordered.Select(i => i.AlternateItemGroupId).FirstOrDefault(a => a is not null),
            [.. group.OrderBy(i => i.ItemCd, StringComparer.Ordinal)]);
    }

    private static string? Text(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim().ToUpperInvariant();
}
