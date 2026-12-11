using System.Globalization;
using Quro.Grid.Definition;
using QuroErp.Contracts.Bc.Items;

namespace QuroErp.Web.Components.Pages.Bc.Models;

/// <summary>A row of the alternate item list (bc.alternate-item-list.list, SD-BR-608): one item group.</summary>
public sealed class AlternateItemListRow
{
    /// <summary>The row key of the grid: the item group code.</summary>
    public string Key => ItemGroupCd;

    public string ItemGroupCd { get; set; } = "";

    /// <summary>The item class's name, or its code when it has no name.</summary>
    public string? ItemClass { get; set; }
    public decimal? RSoUsdPrc { get; set; }
    public decimal? ROnhandQty { get; set; }
    public decimal? GSoUsdPrc { get; set; }
    public decimal? GOnhandQty { get; set; }

    /// <summary>The row opens the cart (SD-BR-602).</summary>
    public bool CanAddToCart { get; set; }

    public static AlternateItemListRow From(AlternateItemListRowDto row, IReadOnlyDictionary<string, string> classNames) => new()
    {
        ItemGroupCd = row.ItemGroupCd,
        ItemClass = row.ItemClass is { } code ? classNames.GetValueOrDefault(code, code) : null,
        RSoUsdPrc = row.RSoUsdPrc,
        ROnhandQty = row.ROnhandQty,
        GSoUsdPrc = row.GSoUsdPrc,
        GOnhandQty = row.GOnhandQty,
        CanAddToCart = row.CanAddToCart,
    };
}

/// <summary>The alternate item list grid: prices and stock with the decimals of the localization settings.</summary>
public static class AlternateItemListGrid
{
    public static GridDef Adjust(GridDef grid, int priceDecimals, int qtyDecimals) => grid with
    {
        Columns =
        [
            .. grid.Columns.Select(c => c.Id switch
            {
                "rSoUsdPrc" or "gSoUsdPrc" => c with { Fmt = Number(priceDecimals) },
                "rOnhandQty" or "gOnhandQty" => c with { Fmt = Number(qtyDecimals) },
                _ => c,
            }),
        ],
    };

    private static string Number(int decimals) => "N" + decimals.ToString(CultureInfo.InvariantCulture);
}
