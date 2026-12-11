using System.Globalization;

namespace QuroErp.Contracts.Mm.Reports;

/// <summary>Inventory aging routes (MM-UC-012 summary, MM-UC-013 detail).</summary>
public static class InventoryAgingRoutes
{
    public const string Summary = "api/mm/reports/inventory-aging";

    public const string Detail = "api/mm/reports/inventory-aging-detail";

    public const string PdfSuffix = ".pdf";
}

/// <summary>The term columns of the inventory aging report, shared by the screen and the PDF so both show the same titles.</summary>
public static class InventoryAgingTerms
{
    /// <summary>MM-BR-655: the column titles for N term days: 1~N, N+1~2N, …, 4N+1~5N, &gt;5N.</summary>
    public static IReadOnlyList<string> Titles(int terms) =>
    [
        .. Enumerable.Range(0, 5)
            .Select(i => string.Create(CultureInfo.InvariantCulture, $"{(long)i * terms + 1}~{(long)(i + 1) * terms}")),
        string.Create(CultureInfo.InvariantCulture, $">{5L * terms}"),
    ];
}

/// <summary>
/// Inventory aging conditions (MM-BR-655, MM-BR-656). CurDt is the report date (default today). Terms is the term days N (default
/// 15, 1 or more; 400 MM-E-655 otherwise). WarehouseId limits the quantities and the deliveries to one warehouse. The detail needs
/// ItemClass; the summary does not read it.
/// </summary>
public sealed class InventoryAgingQuery
{
    public DateOnly? CurDt { get; init; }

    public int? Terms { get; init; }

    public long? WarehouseId { get; init; }

    public string? ItemClass { get; init; }
}

/// <summary>
/// A row of the inventory aging report: an item class in the summary, an item in the detail (ItemId, ItemCd and ItemName set). The
/// qty at the report date sits in the term of the last delivery: 1~N, N+1~2N, …, 4N+1~5N, then over 5N or never delivered (Term6Qty).
/// </summary>
public sealed record InventoryAgingRowDto(
    string? ItemClass, long? ItemId, string? ItemCd, string? ItemName, decimal Term1Qty, decimal Term2Qty, decimal Term3Qty,
    decimal Term4Qty, decimal Term5Qty, decimal Term6Qty);
