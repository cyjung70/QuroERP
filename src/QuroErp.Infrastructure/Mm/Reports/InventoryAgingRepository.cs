using System.Data;
using Dapper;
using QuroErp.Application.Mm.Reports;
using QuroErp.Domain.Mm.Inventory;
using QuroErp.Infrastructure.Common.Persistence;

namespace QuroErp.Infrastructure.Mm.Reports;

/// <summary>
/// Reads of the inventory aging report (MM-UC-012, MM-UC-013). Quantities and deliveries are per item + warehouse (all warehouses or
/// the chosen one). Every read is the signed-in company's.
/// </summary>
internal sealed class InventoryAgingRepository : IInventoryAgingRepository
{
    private const string SelectCloseYearMonth = """
        SELECT close_year_month FROM bc_company WHERE id = @CompanyId
        """;

    private const string SelectWarehouseCode = """
        SELECT warehouse_code FROM bc_warehouse WHERE id = @WarehouseId AND company_id = @CompanyId
        """;

    // Inventory, Service and Set items (Kit left out, inventory-report.md). MM-BR-604: balance = the base month's closing qty + the
    // movements after it up to the report date. MM-BR-655: the last delivery (DN) up to the report date; an original delivery reversed
    // by then and the reversal itself are left out
    private const string SelectItems = """
        WITH items AS (
          SELECT i.id, i.item_cd, i.item_name, i.class FROM bc_item i
           WHERE i.company_id = @CompanyId
             AND i.type IN ('INVENTORY', 'SERVICE', 'SET')
             AND (@ItemClass::varchar IS NULL OR i.class = @ItemClass)
        ), base AS (
          SELECT m.item_id, sum(m.bal_qty) AS qty
            FROM mm_monthly_inventory m JOIN items ON items.id = m.item_id
           WHERE m.company_id = @CompanyId AND m.year_month = @BaseYearMonth
             AND (@WarehouseId::bigint IS NULL OR m.warehouse_id = @WarehouseId)
           GROUP BY m.item_id
        ), moved AS (
          SELECT g.item_id, sum(g.qty) AS qty
            FROM mm_goods_movement g JOIN items ON items.id = g.item_id
           WHERE g.company_id = @CompanyId AND g.document_dt > @BaseMonthEnd AND g.document_dt <= @ToDt
             AND (@WarehouseId::bigint IS NULL OR g.warehouse_id = @WarehouseId)
           GROUP BY g.item_id
        ), issued AS (
          SELECT g.item_id, max(g.document_dt) AS last_issue_dt
            FROM mm_goods_movement g JOIN items ON items.id = g.item_id
           WHERE g.company_id = @CompanyId AND g.mov_type = 'DN' AND g.parent_movement_id IS NULL AND g.document_dt <= @ToDt
             AND (@WarehouseId::bigint IS NULL OR g.warehouse_id = @WarehouseId)
             AND NOT EXISTS (SELECT 1 FROM mm_goods_movement r
                              WHERE r.company_id = g.company_id AND r.parent_movement_id = g.id AND r.document_dt <= @ToDt)
           GROUP BY g.item_id
        )
        SELECT items.id AS item_id, items.item_cd, items.item_name, items.class AS item_class,
               coalesce(base.qty, 0) + coalesce(moved.qty, 0) AS qty,
               issued.last_issue_dt
          FROM items
          LEFT JOIN base ON base.item_id = items.id
          LEFT JOIN moved ON moved.item_id = items.id
          LEFT JOIN issued ON issued.item_id = items.id
        """;

    public async Task<string?> FindCloseYearMonthAsync(long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        await transaction.Connection!.QuerySingleOrDefaultAsync<string?>(
            CompanySql.Command(SelectCloseYearMonth, companyId, null, transaction, cancellationToken));

    public async Task<string?> FindWarehouseCodeAsync(
        long warehouseId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        await transaction.Connection!.QuerySingleOrDefaultAsync<string?>(
            CompanySql.Command(SelectWarehouseCode, companyId, new { WarehouseId = warehouseId }, transaction, cancellationToken));

    public async Task<IReadOnlyList<InventoryAgingItem>> FindAsync(
        InventoryAgingFilter filter, InventoryStatementPeriod period, long companyId, IDbTransaction transaction,
        CancellationToken cancellationToken)
    {
        var args = new
        {
            filter.ItemClass,
            filter.WarehouseId,
            ToDt = period.To,
            period.BaseYearMonth,
            // No closed month: every movement counts
            BaseMonthEnd = period.BaseMonthEnd ?? DateOnly.MinValue,
        };
        return
        [
            .. (await transaction.Connection!.QueryAsync<ItemRow>(
                    CompanySql.Command(SelectItems, companyId, args, transaction, cancellationToken)))
                .Select(r => new InventoryAgingItem(r.ItemId, r.ItemCd, r.ItemName, r.ItemClass, r.Qty, r.LastIssueDt)),
        ];
    }

    private sealed record ItemRow(long ItemId, string ItemCd, string? ItemName, string? ItemClass, decimal Qty, DateOnly? LastIssueDt);
}
