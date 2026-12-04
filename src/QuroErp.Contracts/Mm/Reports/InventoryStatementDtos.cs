namespace QuroErp.Contracts.Mm.Reports;

/// <summary>Inventory statement routes (MM-UC-014 summary, MM-UC-015 detail).</summary>
public static class InventoryStatementRoutes
{
    public const string Summary = "api/mm/reports/inventory-statement";

    public const string Detail = "api/mm/reports/inventory-statement-detail";

    public const string PdfSuffix = ".pdf";

    public const string XlsxSuffix = ".xlsx";
}

/// <summary>
/// Inventory statement conditions (MM-BR-657, MM-BR-658). CurDt is the report date (default today); the period is the 1st of its
/// month to it. ValidFlag Y or N filters by the item's use flag (DISPLAY_OPTIONS); anything else gives every item. WarehouseId
/// limits the quantities to one warehouse; amounts stay per item. The detail needs ItemClass; ItemCd is the start of the item code.
/// </summary>
public sealed class InventoryStatementQuery
{
    public DateOnly? CurDt { get; init; }

    public string? ItemType { get; init; }

    public string? ItemClass { get; init; }

    public string? ValidFlag { get; init; }

    public long? WarehouseId { get; init; }

    public string? ItemCd { get; init; }
}

/// <summary>
/// A row of the inventory statement: an item class in the summary, an item in the detail (ItemId, ItemCd and ItemName set).
/// OnhandQty is the closing balance at the report date (MM-BR-657, MM-BR-659).
/// </summary>
public sealed record InventoryStatementRowDto(
    string? ItemClass, long? ItemId, string? ItemCd, string? ItemName, decimal CarryOverQty, decimal PurchaseQty,
    decimal SalesQty, decimal DiffQty, decimal OnhandQty, decimal FobAmt, decimal StockAmt, decimal SalesAmt);
