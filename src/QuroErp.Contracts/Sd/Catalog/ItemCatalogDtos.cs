namespace QuroErp.Contracts.Sd.Catalog;

/// <summary>Item catalog API routes (SD-UC-028).</summary>
public static class ItemCatalogRoutes
{
    /// <summary>
    /// GET with <see cref="ItemCatalogQuery"/>: one page of item group cards (SD-BR-606). The card image is
    /// GET api/bc/items/{itemGroupCd}/image (SD-BR-607).
    /// </summary>
    public const string Base = "api/sd/item-catalog";
}

/// <summary>
/// Item catalog conditions (SD-BR-606). ItemClass and ItemCd are the start of the item class and item code, ItemNm a part of the
/// item name; all are compared in upper case. CvalidFlag is Y (default), N or ALL (DISPLAY_OPTIONS). Page starts at 1 (default).
/// </summary>
public sealed class ItemCatalogQuery
{
    public string? ItemClass { get; init; }

    public string? ItemCd { get; init; }

    public string? ItemNm { get; init; }

    public string? CvalidFlag { get; init; }

    public int? Page { get; init; }
}

/// <summary>
/// One page of the catalog: its cards (at most PageSize), the page number, how many cards there are in all and the pages, each
/// named by its first and last item group code.
/// </summary>
public sealed record ItemCatalogPageDto(
    int Page, int PageSize, int TotalCount, IReadOnlyList<ItemCatalogPageRangeDto> Pages, IReadOnlyList<ItemCatalogCardDto> Cards);

/// <summary>A page of the page list: from FirstGroupCd to LastGroupCd.</summary>
public sealed record ItemCatalogPageRangeDto(int Page, string FirstGroupCd, string LastGroupCd);

/// <summary>
/// The card of an item group (SD-BR-606, SD-BR-607). HasImage false: the screen shows an empty image; true: the image is at
/// api/bc/items/{ItemGroupCd}/image. CartItemCd is the item an add to cart takes; null when the group has no item in use with
/// plating R or empty, so add to cart is off (SD-BR-602). AlternateItemGroupId opens the alternate item list (SD-BR-608).
/// </summary>
public sealed record ItemCatalogCardDto(
    string ItemGroupCd, string? ItemClass, bool HasImage, string? CartItemCd, long? AlternateItemGroupId,
    IReadOnlyList<ItemCatalogItemDto> Items);

/// <summary>
/// An item of a card: the standard sales price (bc_item.so_usd_prc) and the stock of every warehouse. NotInUse items are shown
/// red (SD-BR-606).
/// </summary>
public sealed record ItemCatalogItemDto(
    long Id, string ItemCd, string? ItemName, string? ItemClass, string? Plating, decimal? SoUsdPrc, decimal OnhandQty, bool NotInUse);
