namespace QuroErp.Contracts.Mm.Reports;

/// <summary>Item stock list routes (MM-UC-009).</summary>
public static class ItemListRoutes
{
    public const string Base = "api/mm/reports/item-list";

    public const string PdfSuffix = ".pdf";

    public const string XlsxSuffix = ".xlsx";

    /// <summary>MM-BR-654: the rows of one page of GET {Base}?page= (the PDF and XLSX give every row).</summary>
    public const int PageSize = 100;
}

/// <summary>The on-hand condition of the item stock list (MM-BR-651, codes.md "Inventory View Options").</summary>
public enum StockViewOption
{
    /// <summary>On hand below zero.</summary>
    Minus,

    /// <summary>On hand exactly zero.</summary>
    Zero,

    /// <summary>On hand zero or below.</summary>
    MinusZero,

    /// <summary>No on-hand condition (default).</summary>
    All,
}

/// <summary>
/// Item stock list conditions (MM-BR-651). ItemType defaults to INVENTORY. ItemCd is the start of the item code. ValidFlag Y or N
/// filters by the item's use flag, default Y; any other value (ALL) gives every item. StockOption filters by on hand (default All).
/// WarehouseId limits on hand and sales qty to one warehouse. Rows is the most rows (default 2000). Page is the screen page of
/// <see cref="ItemListRoutes.PageSize"/> rows inside the most rows (default 1, MM-BR-654); the PDF and XLSX ignore it.
/// </summary>
public sealed class ItemListQuery
{
    public string? ItemType { get; init; }

    public string? ItemClass { get; init; }

    public string? ItemCd { get; init; }

    public string? ValidFlag { get; init; }

    public StockViewOption? StockOption { get; init; }

    public long? WarehouseId { get; init; }

    public int? Rows { get; init; }

    public int? Page { get; init; }
}

/// <summary>
/// A row of the item stock list (MM-BR-652, MM-BR-654): use flag N shown as Unused, item class, code and name, on hand, reorder
/// point, sales price (SoUsdPrc), F.O.B (UsdPrc), the sales qty of this month, location, bar code (UpcCode) and whether the item has
/// an image.
/// </summary>
public sealed record ItemListRowDto(
    long ItemId, string ItemCd, string? ItemName, string? ItemClass, bool Unused, decimal OnhandQty, decimal? ReorderPoint, decimal? SoUsdPrc,
    decimal? UsdPrc, decimal SalesQty, string? Location, string? UpcCode, bool HasImage);

/// <summary>One page of the item stock list (MM-BR-654) and the row count of the conditions, at most the most rows.</summary>
public sealed record ItemListPageDto(IReadOnlyList<ItemListRowDto> Rows, int Total);
