namespace QuroErp.Domain.Mm.Inventory;

/// <summary>
/// The two balances of one item + warehouse (MM-BR-605): the on-hand qty (sum of the key's <c>mm_onhand</c> rows) and the ledger
/// balance (MM-BR-604: the last closed month's closing qty plus the movements after that month).
/// </summary>
public sealed record StockReconciliationBalance(
    long ItemId, string ItemCd, string? ItemName, long WarehouseId, string WarehouseCode, decimal OnhandQty, decimal LedgerQty);

/// <summary>An item's own on-hand qty (<c>bc_item.onhand_qty</c>) and the sum of its on-hand qty in every warehouse (MM-BR-605).</summary>
public sealed record StockReconciliationItem(long ItemId, string ItemCd, string? ItemName, decimal ItemOnhandQty, decimal WarehouseSumQty);

/// <summary>
/// A row of the stock reconciliation. Kind <see cref="StockReconciliationRules.WarehouseKind"/>: an item + warehouse with its on-hand
/// qty and ledger balance. Kind <see cref="StockReconciliationRules.ItemKind"/>: an item with <c>bc_item.onhand_qty</c> as OnhandQty
/// and the sum of every warehouse as LedgerQty (no warehouse). DiffQty = OnhandQty − LedgerQty.
/// </summary>
public sealed record StockReconciliationRow(
    string Kind, long ItemId, string ItemCd, string? ItemName, long? WarehouseId, string? WarehouseCode, decimal OnhandQty,
    decimal LedgerQty, decimal DiffQty)
{
    public bool HasDifference => DiffQty != 0;
}

/// <summary>Stock reconciliation (MM-UC-019): the on-hand and ledger balances compared per item + warehouse and per item.</summary>
public static class StockReconciliationRules
{
    /// <summary>An item + warehouse row: on-hand vs the ledger balance (MM-BR-605).</summary>
    public const string WarehouseKind = "WAREHOUSE";

    /// <summary>An item row: the item's on-hand vs the sum of every warehouse (MM-BR-605).</summary>
    public const string ItemKind = "ITEM";

    /// <summary>
    /// The rows ordered by item code: the item's warehouse rows by warehouse code, then its item row. onlyDifferences keeps the rows
    /// with a difference only (the screen's default).
    /// </summary>
    public static IReadOnlyList<StockReconciliationRow> Build(
        IEnumerable<StockReconciliationBalance> balances, IEnumerable<StockReconciliationItem> items, bool onlyDifferences)
    {
        var warehouseRows = balances.Select(b => new StockReconciliationRow(
            WarehouseKind, b.ItemId, b.ItemCd, b.ItemName, b.WarehouseId, b.WarehouseCode, b.OnhandQty, b.LedgerQty,
            b.OnhandQty - b.LedgerQty));
        var itemRows = items.Select(i => new StockReconciliationRow(
            ItemKind, i.ItemId, i.ItemCd, i.ItemName, null, null, i.ItemOnhandQty, i.WarehouseSumQty, i.ItemOnhandQty - i.WarehouseSumQty));
        return
        [
            .. warehouseRows.Concat(itemRows)
                .Where(r => !onlyDifferences || r.HasDifference)
                .OrderBy(r => r.ItemCd, StringComparer.Ordinal)
                .ThenBy(r => r.Kind == ItemKind ? 1 : 0)
                .ThenBy(r => r.WarehouseCode ?? string.Empty, StringComparer.Ordinal),
        ];
    }

    /// <summary>
    /// The month close check (MM-BR-408): the item + warehouse and item rows with a difference. The close runs only when this is
    /// empty; otherwise it shows these rows with MM-E-408 (item, warehouse, on-hand, ledger balance).
    /// </summary>
    public static IReadOnlyList<StockReconciliationRow> CloseBlockers(
        IEnumerable<StockReconciliationBalance> balances, IEnumerable<StockReconciliationItem> items) =>
        Build(balances, items, onlyDifferences: true);
}
