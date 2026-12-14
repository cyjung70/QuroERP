using System.Globalization;
using Quro.Grid.Definition;
using QuroErp.Contracts.Mm.PurchaseSimulations;
using QuroErp.Web.Components.Screens;

namespace QuroErp.Web.Components.Pages.Mm.Models;

/// <summary>A source list row of the purchase simulation (MM-BR-502~506), read only except its check.</summary>
public sealed class PurchaseSimulationSourceRow : IQuroPickRow
{
    public bool Picked { get; set; }
    public long ItemId { get; set; }
    public string ItemCd { get; set; } = "";
    public string? ItemName { get; set; }
    public decimal M2Qty { get; set; }
    public decimal M1Qty { get; set; }
    public decimal M0Qty { get; set; }
    public decimal SalesTotalQty { get; set; }
    public decimal OpenSoQty { get; set; }
    public decimal OpenPoQty { get; set; }
    public decimal RopQty { get; set; }
    public decimal OffsetRopQty { get; set; }
    public decimal OnhandQty { get; set; }
    public decimal DiffQty { get; set; }
    public decimal EstimatedPoQty { get; set; }

    public static PurchaseSimulationSourceRow From(PurchaseSimulationSourceDto dto) => new()
    {
        ItemId = dto.ItemId,
        ItemCd = dto.ItemCd,
        ItemName = dto.ItemName,
        M2Qty = dto.M2Qty,
        M1Qty = dto.M1Qty,
        M0Qty = dto.M0Qty,
        SalesTotalQty = dto.SalesTotalQty,
        OpenSoQty = dto.OpenSoQty,
        OpenPoQty = dto.OpenPoQty,
        RopQty = dto.RopQty,
        OffsetRopQty = dto.OffsetRopQty,
        OnhandQty = dto.OnhandQty,
        DiffQty = dto.DiffQty,
        EstimatedPoQty = dto.EstimatedPoQty,
    };
}

/// <summary>
/// A target row: an item to order or to save with the simulation. Sent from the source list it takes the recommended quantity as
/// its order quantity (MM-BR-506, MM-BR-507); opened from a saved simulation it has the saved line id and values (MM-BR-511).
/// Its column ids differ from the source list's: a screen definition has one id namespace.
/// </summary>
public sealed class PurchaseSimulationTargetRow
{
    /// <summary>The saved line id; null for a row sent from the source list.</summary>
    public long? LineId { get; set; }
    public long ItemId { get; set; }
    public string LineItemCd { get; set; } = "";
    public string? LineItemName { get; set; }

    /// <summary>The recommended order quantity (MM-BR-506).</summary>
    public decimal RecommendedQty { get; set; }
    public decimal? OrderQty { get; set; }

    public static PurchaseSimulationTargetRow From(PurchaseSimulationSourceRow source) => new()
    {
        ItemId = source.ItemId,
        LineItemCd = source.ItemCd,
        LineItemName = source.ItemName,
        RecommendedQty = source.EstimatedPoQty,
        OrderQty = source.EstimatedPoQty,
    };

    public static PurchaseSimulationTargetRow From(PurchaseSimulationLineDto line) => new()
    {
        LineId = line.Id,
        ItemId = line.ItemId,
        LineItemCd = line.ItemCd ?? "",
        LineItemName = line.ItemName,
        RecommendedQty = line.EstimatedPoQty,
        OrderQty = line.OrderQty,
    };
}

/// <summary>The purchase simulation grids: quantities show the MM qty decimals (BC-BR-421).</summary>
public static class PurchaseSimulationGrid
{
    private static readonly HashSet<string> QtyColumns = new(StringComparer.OrdinalIgnoreCase)
    {
        "m2Qty", "m1Qty", "m0Qty", "salesTotalQty", "openSoQty", "openPoQty", "ropQty", "offsetRopQty", "onhandQty", "diffQty",
        "estimatedPoQty", "recommendedQty", "orderQty",
    };

    public static GridDef Adjust(GridDef grid, int qtyDecimals) => grid with
    {
        Columns =
        [
            .. grid.Columns.Select(c => QtyColumns.Contains(c.Id)
                ? c with { Fmt = "N" + qtyDecimals.ToString(CultureInfo.InvariantCulture) }
                : c),
        ],
    };
}
