using System.Data;
using System.Globalization;
using Dapper;
using QuroErp.Application.Mm.Reports;
using QuroErp.Domain.Mm.Inventory;
using QuroErp.Infrastructure.Common.Persistence;

namespace QuroErp.Infrastructure.Mm.Reports;

/// <summary>Reads of the stock reconciliation (MM-UC-019, MM-BR-605). Every read is the signed-in company's.</summary>
internal sealed class StockReconciliationRepository : IStockReconciliationRepository
{
    private const string SelectCloseYearMonth = """
        SELECT close_year_month FROM bc_company WHERE id = @CompanyId
        """;

    // MM-BR-604: ledger balance = the base month's closing qty + the movements after the base month (item + warehouse). Every
    // movement after it counts, also one dated after today: mm_onhand has it too (decision of TASK-MM-029)
    private const string SelectBalances = """
        WITH base AS (
          SELECT item_id, warehouse_id, sum(bal_qty) AS qty
            FROM mm_monthly_inventory
           WHERE company_id = @CompanyId AND year_month = @BaseYearMonth
             AND (@ItemId::bigint IS NULL OR item_id = @ItemId) AND (@WarehouseId::bigint IS NULL OR warehouse_id = @WarehouseId)
           GROUP BY item_id, warehouse_id
        ), moved AS (
          SELECT item_id, warehouse_id, sum(qty) AS qty
            FROM mm_goods_movement
           WHERE company_id = @CompanyId AND document_dt > @BaseMonthEnd
             AND (@ItemId::bigint IS NULL OR item_id = @ItemId) AND (@WarehouseId::bigint IS NULL OR warehouse_id = @WarehouseId)
           GROUP BY item_id, warehouse_id
        ), onhand AS (
          SELECT item_id, warehouse_id, sum(onhand_qty) AS qty
            FROM mm_onhand
           WHERE company_id = @CompanyId
             AND (@ItemId::bigint IS NULL OR item_id = @ItemId) AND (@WarehouseId::bigint IS NULL OR warehouse_id = @WarehouseId)
           GROUP BY item_id, warehouse_id
        ), keys AS (
          SELECT item_id, warehouse_id FROM base
          UNION SELECT item_id, warehouse_id FROM moved
          UNION SELECT item_id, warehouse_id FROM onhand
        )
        SELECT k.item_id, i.item_cd, i.item_name, k.warehouse_id, w.warehouse_code,
               coalesce(o.qty, 0) AS onhand_qty, coalesce(b.qty, 0) + coalesce(g.qty, 0) AS ledger_qty
          FROM keys k
          JOIN bc_item i ON i.id = k.item_id
          JOIN bc_warehouse w ON w.id = k.warehouse_id
          LEFT JOIN base b ON b.item_id = k.item_id AND b.warehouse_id = k.warehouse_id
          LEFT JOIN moved g ON g.item_id = k.item_id AND g.warehouse_id = k.warehouse_id
          LEFT JOIN onhand o ON o.item_id = k.item_id AND o.warehouse_id = k.warehouse_id
        """;

    // MM-BR-605: bc_item.onhand_qty = the sum of every warehouse's mm_onhand
    private const string SelectItems = """
        WITH sums AS (
          SELECT item_id, sum(onhand_qty) AS qty
            FROM mm_onhand
           WHERE company_id = @CompanyId AND (@ItemId::bigint IS NULL OR item_id = @ItemId)
           GROUP BY item_id
        )
        SELECT i.id AS item_id, i.item_cd, i.item_name, coalesce(i.onhand_qty, 0) AS item_onhand_qty,
               coalesce(s.qty, 0) AS warehouse_sum_qty
          FROM bc_item i
          LEFT JOIN sums s ON s.item_id = i.id
         WHERE i.company_id = @CompanyId
           AND (@ItemId::bigint IS NULL OR i.id = @ItemId)
           AND (coalesce(i.onhand_qty, 0) <> 0 OR s.item_id IS NOT NULL)
           AND (@WarehouseId::bigint IS NULL
                OR EXISTS (SELECT 1 FROM mm_onhand o
                            WHERE o.company_id = @CompanyId AND o.item_id = i.id AND o.warehouse_id = @WarehouseId))
        """;

    private const string SelectWarehouseCode = """
        SELECT warehouse_code FROM bc_warehouse WHERE id = @WarehouseId AND company_id = @CompanyId
        """;

    private const string SelectItemCode = """
        SELECT item_cd FROM bc_item WHERE id = @ItemId AND company_id = @CompanyId
        """;

    public async Task<IReadOnlyList<StockReconciliationBalance>> FindBalancesAsync(
        long? warehouseId, long? itemId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var closeYearMonth = await transaction.Connection!.QuerySingleOrDefaultAsync<string?>(
            CompanySql.Command(SelectCloseYearMonth, companyId, null, transaction, cancellationToken));
        var (baseYearMonth, baseMonthEnd) = BaseOf(closeYearMonth);
        var rows = await transaction.Connection!.QueryAsync<BalanceRow>(CompanySql.Command(
            SelectBalances, companyId,
            new { WarehouseId = warehouseId, ItemId = itemId, BaseYearMonth = baseYearMonth, BaseMonthEnd = baseMonthEnd },
            transaction, cancellationToken));
        return [.. rows.Select(r => new StockReconciliationBalance(
            r.ItemId, r.ItemCd, r.ItemName, r.WarehouseId, r.WarehouseCode, r.OnhandQty, r.LedgerQty))];
    }

    public async Task<IReadOnlyList<StockReconciliationItem>> FindItemsAsync(
        long? warehouseId, long? itemId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var rows = await transaction.Connection!.QueryAsync<ItemRow>(CompanySql.Command(
            SelectItems, companyId, new { WarehouseId = warehouseId, ItemId = itemId }, transaction, cancellationToken));
        return [.. rows.Select(r => new StockReconciliationItem(r.ItemId, r.ItemCd, r.ItemName, r.ItemOnhandQty, r.WarehouseSumQty))];
    }

    public async Task<string?> FindWarehouseCodeAsync(
        long warehouseId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        await transaction.Connection!.QuerySingleOrDefaultAsync<string?>(
            CompanySql.Command(SelectWarehouseCode, companyId, new { WarehouseId = warehouseId }, transaction, cancellationToken));

    public async Task<string?> FindItemCodeAsync(long itemId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        await transaction.Connection!.QuerySingleOrDefaultAsync<string?>(
            CompanySql.Command(SelectItemCode, companyId, new { ItemId = itemId }, transaction, cancellationToken));

    /// <summary>
    /// The last closed month (yyyyMM) and its last day: its closing rows are the base of the ledger balance (MM-BR-604). Without a
    /// closed month there is no base and every movement counts.
    /// </summary>
    internal static (string? YearMonth, DateOnly MonthEnd) BaseOf(string? closeYearMonth)
    {
        if (string.IsNullOrWhiteSpace(closeYearMonth)
            || !DateOnly.TryParseExact(
                closeYearMonth.Trim() + "01", "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var month))
        {
            return (null, DateOnly.MinValue);
        }
        return (closeYearMonth.Trim(), month.AddMonths(1).AddDays(-1));
    }

    private sealed record BalanceRow(
        long ItemId, string ItemCd, string? ItemName, long WarehouseId, string WarehouseCode, decimal OnhandQty, decimal LedgerQty);

    private sealed record ItemRow(long ItemId, string ItemCd, string? ItemName, decimal ItemOnhandQty, decimal WarehouseSumQty);
}
