namespace QuroErp.Contracts.Mm.Reports;

/// <summary>Stock reconciliation routes (MM-UC-019).</summary>
public static class StockReconciliationRoutes
{
    public const string Base = "api/mm/reports/stock-reconciliations";

    public const string PdfSuffix = ".pdf";
}

/// <summary>
/// Stock reconciliation conditions (MM-UC-019). WarehouseId and ItemId limit the rows (null: all). OnlyDifferences (default true)
/// keeps the rows with a difference only.
/// </summary>
public sealed class StockReconciliationQuery
{
    public long? WarehouseId { get; init; }

    public long? ItemId { get; init; }

    public bool OnlyDifferences { get; init; } = true;
}

/// <summary>
/// A row of the stock reconciliation (MM-BR-605). Kind WAREHOUSE: an item + warehouse, OnhandQty = mm_onhand, LedgerQty = the ledger
/// balance (MM-BR-604). Kind ITEM: an item, OnhandQty = the item's on-hand, LedgerQty = the sum of every warehouse, no warehouse.
/// DiffQty = OnhandQty − LedgerQty.
/// </summary>
public sealed record StockReconciliationRowDto(
    string Kind, long ItemId, string ItemCd, string? ItemName, long? WarehouseId, string? WarehouseCode, decimal OnhandQty,
    decimal LedgerQty, decimal DiffQty);
