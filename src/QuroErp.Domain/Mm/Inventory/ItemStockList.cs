namespace QuroErp.Domain.Mm.Inventory;

/// <summary>The on-hand condition of the item stock list (MM-BR-651, codes.md "Inventory View Options").</summary>
public enum StockViewOption
{
    /// <summary>On hand below zero.</summary>
    Minus,

    /// <summary>On hand exactly zero.</summary>
    Zero,

    /// <summary>On hand zero or below.</summary>
    MinusZero,

    /// <summary>No on-hand condition.</summary>
    All,
}

/// <summary>
/// The on-hand range of a <see cref="StockViewOption"/>: each bound is left out when null. The repository passes the bounds as
/// parameters (codes.md).
/// </summary>
/// <param name="AtLeast">On hand ≥ this.</param>
/// <param name="AtMost">On hand ≤ this.</param>
/// <param name="Below">On hand &lt; this.</param>
public sealed record StockRange(decimal? AtLeast, decimal? AtMost, decimal? Below)
{
    public bool Contains(decimal qty) =>
        (AtLeast is not { } atLeast || qty >= atLeast) && (AtMost is not { } atMost || qty <= atMost) && (Below is not { } below || qty < below);
}

/// <summary>
/// A row of the item stock list (MM-BR-652). OnhandQty and SalesQty are of the chosen warehouse or of all warehouses; the prices,
/// location and bar code are the item's.
/// </summary>
/// <param name="SoUsdPrc">The sales price (<c>bc_item.so_usd_prc</c>).</param>
/// <param name="UsdPrc">The purchase price, F.O.B (<c>bc_item.usd_prc</c>).</param>
/// <param name="SalesQty">The invoice qty of the month of the search day, Void left out, Credit Memos negative.</param>
/// <param name="UpcCode">The item bar code (<c>bc_item.upc_code</c>).</param>
/// <param name="HasImage">The item has an image to view.</param>
public sealed record ItemStockListRow(
    long ItemId, string ItemCd, string? ItemName, string? ItemClass, bool Unused, decimal OnhandQty, decimal? SoUsdPrc, decimal? UsdPrc,
    decimal SalesQty, string? Location, string? UpcCode, bool HasImage);

/// <summary>Item stock list (MM-UC-009): the defaults and the on-hand condition (MM-BR-651, MM-BR-652).</summary>
public static class ItemStockListRules
{
    /// <summary>MM-BR-651: the item type when none is given.</summary>
    public const string DefaultItemType = "INVENTORY";

    /// <summary>MM-BR-651: the use flag when none is given.</summary>
    public const string DefaultValidFlag = "Y";

    /// <summary>MM-BR-651: the most rows when no number is given.</summary>
    public const int DefaultRows = 2000;

    /// <summary>
    /// MM-BR-651: Minus on hand &lt; 0, Zero = 0, MinusZero ≤ 0, All no condition (AS IS read All as &lt; 100000 — defect fixed).
    /// </summary>
    public static StockRange RangeOf(StockViewOption option) => option switch
    {
        StockViewOption.Minus => new StockRange(null, null, 0m),
        StockViewOption.Zero => new StockRange(0m, 0m, null),
        StockViewOption.MinusZero => new StockRange(null, 0m, null),
        _ => new StockRange(null, null, null),
    };

    /// <summary>The use flag to filter by: Y or N, the default Y when none is given, null (every item) for anything else (ALL).</summary>
    public static string? ValidFlagOf(string? flag)
    {
        if (string.IsNullOrWhiteSpace(flag))
        {
            return DefaultValidFlag;
        }
        var upper = flag.Trim().ToUpperInvariant();
        return upper is "Y" or "N" ? upper : null;
    }

    /// <summary>The most rows: the given number when above zero, else <see cref="DefaultRows"/>.</summary>
    public static int RowsOf(int? rows) => rows is > 0 ? rows.Value : DefaultRows;

    /// <summary>MM-BR-652: the month of the search day whose invoices give the sales qty, first to last day.</summary>
    public static (DateOnly From, DateOnly To) SalesMonthOf(DateOnly today)
    {
        var from = new DateOnly(today.Year, today.Month, 1);
        return (from, from.AddMonths(1).AddDays(-1));
    }

    /// <summary>MM-BR-651: item class, then item code.</summary>
    public static IReadOnlyList<ItemStockListRow> Order(IEnumerable<ItemStockListRow> rows) =>
        [.. rows.OrderBy(r => r.ItemClass ?? string.Empty, StringComparer.Ordinal).ThenBy(r => r.ItemCd, StringComparer.Ordinal)];
}
