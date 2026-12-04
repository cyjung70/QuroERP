using System.Data;
using Dapper;
using QuroErp.Application.Mm.Reports;
using QuroErp.Domain.Mm.Inventory;
using QuroErp.Infrastructure.Common.Persistence;

namespace QuroErp.Infrastructure.Mm.Reports;

/// <summary>
/// Reads of the inventory statement (MM-UC-014, MM-UC-015). Quantities are per item + warehouse (all warehouses or the chosen
/// one); stock and sales amounts are per item. Every read is the signed-in company's.
/// </summary>
internal sealed class InventoryStatementRepository : IInventoryStatementRepository
{
    private const string SelectCloseYearMonth = """
        SELECT close_year_month FROM bc_company WHERE id = @CompanyId
        """;

    private const string SelectWarehouseCode = """
        SELECT warehouse_code FROM bc_warehouse WHERE id = @WarehouseId AND company_id = @CompanyId
        """;

    // The items of the conditions, used by both statements below
    private const string Items = """
        WITH items AS (
          SELECT i.id, i.item_cd, i.item_name, i.class, i.usd_prc FROM bc_item i
           WHERE i.company_id = @CompanyId
             AND (@ItemType::varchar IS NULL OR i.type = @ItemType)
             AND (@ItemClass::varchar IS NULL OR i.class = @ItemClass)
             AND (@ValidFlag::varchar IS NULL OR coalesce(i.valid_flag, 'Y') = @ValidFlag)
             AND (@ItemCdPattern::varchar IS NULL OR i.item_cd LIKE @ItemCdPattern ESCAPE '\')
        )
        """;

    // MM-BR-604: opening = the base month's closing qty + the movements after it and before the period (item + warehouse).
    // MM-BR-657: stock amount = the base month's closing amount + the movement amounts up to the report date; sales amount = the
    // invoice line supply amounts in the base currency in the period, Void left out (Credit Memos are stored negative)
    private const string SelectItems = Items + """
        , base AS (
          SELECT m.item_id,
                 sum(m.bal_qty) FILTER (WHERE @WarehouseId::bigint IS NULL OR m.warehouse_id = @WarehouseId) AS qty,
                 sum(m.bal_amt) AS amt
            FROM mm_monthly_inventory m JOIN items ON items.id = m.item_id
           WHERE m.company_id = @CompanyId AND m.year_month = @BaseYearMonth
           GROUP BY m.item_id
        ), moved AS (
          SELECT g.item_id,
                 sum(g.qty) FILTER (WHERE g.document_dt < @FromDt
                                      AND (@WarehouseId::bigint IS NULL OR g.warehouse_id = @WarehouseId)) AS qty,
                 sum(g.amount) AS amt
            FROM mm_goods_movement g JOIN items ON items.id = g.item_id
           WHERE g.company_id = @CompanyId AND g.document_dt > @BaseMonthEnd AND g.document_dt <= @ToDt
           GROUP BY g.item_id
        ), sales AS (
          SELECT l.item_id, sum(l.supply_amt * s.exchange_rate) AS amt
            FROM sd_sales_invoice s
            JOIN sd_sales_invoice_line l ON l.sales_invoice_id = s.id
            JOIN items ON items.id = l.item_id
           WHERE s.company_id = @CompanyId AND coalesce(s.status, '') <> 'VO' AND s.dn_dt BETWEEN @FromDt AND @ToDt
           GROUP BY l.item_id
        )
        SELECT items.id AS item_id, items.item_cd, items.item_name, items.class AS item_class,
               coalesce(base.qty, 0) + coalesce(moved.qty, 0) AS opening_qty,
               coalesce(base.amt, 0) + coalesce(moved.amt, 0) AS stock_amt,
               coalesce(sales.amt, 0) AS sales_amt,
               items.usd_prc AS fob_price
          FROM items
          LEFT JOIN base ON base.item_id = items.id
          LEFT JOIN moved ON moved.item_id = items.id
          LEFT JOIN sales ON sales.item_id = items.id
        """;

    // The net qty per item and movement type in the period; a reversal has the type of its original and the opposite sign
    private const string SelectMovements = Items + """
        SELECT g.item_id, g.mov_type, sum(g.qty) AS qty
          FROM mm_goods_movement g JOIN items ON items.id = g.item_id
         WHERE g.company_id = @CompanyId AND g.document_dt BETWEEN @FromDt AND @ToDt
           AND (@WarehouseId::bigint IS NULL OR g.warehouse_id = @WarehouseId)
         GROUP BY g.item_id, g.mov_type
        """;

    public async Task<string?> FindCloseYearMonthAsync(long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        await transaction.Connection!.QuerySingleOrDefaultAsync<string?>(
            CompanySql.Command(SelectCloseYearMonth, companyId, null, transaction, cancellationToken));

    public async Task<string?> FindWarehouseCodeAsync(
        long warehouseId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        await transaction.Connection!.QuerySingleOrDefaultAsync<string?>(
            CompanySql.Command(SelectWarehouseCode, companyId, new { WarehouseId = warehouseId }, transaction, cancellationToken));

    public async Task<(IReadOnlyList<InventoryStatementItem> Items, IReadOnlyList<InventoryStatementMovement> Movements)> FindAsync(
        InventoryStatementFilter filter, InventoryStatementPeriod period, long companyId, IDbTransaction transaction,
        CancellationToken cancellationToken)
    {
        var args = new
        {
            filter.ItemType,
            filter.ItemClass,
            ValidFlag = filter.Valid,
            filter.WarehouseId,
            ItemCdPattern = filter.ItemCdPrefix is null ? null : EscapeLike(filter.ItemCdPrefix) + "%",
            FromDt = period.From,
            ToDt = period.To,
            period.BaseYearMonth,
            // No closed month: every movement counts
            BaseMonthEnd = period.BaseMonthEnd ?? DateOnly.MinValue,
        };
        var items = (await transaction.Connection!.QueryAsync<ItemRow>(
                CompanySql.Command(SelectItems, companyId, args, transaction, cancellationToken)))
            .Select(r => new InventoryStatementItem(r.ItemId, r.ItemCd, r.ItemName, r.ItemClass, r.OpeningQty, r.StockAmt, r.SalesAmt, r.FobPrice))
            .ToList();
        var movements = (await transaction.Connection!.QueryAsync<MovementRow>(
                CompanySql.Command(SelectMovements, companyId, args, transaction, cancellationToken)))
            .Select(r => new InventoryStatementMovement(r.ItemId, r.MovType, r.Qty))
            .ToList();
        return (items, movements);
    }

    private static string EscapeLike(string value) => value.Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_");

    private sealed record ItemRow(
        long ItemId, string ItemCd, string? ItemName, string? ItemClass, decimal OpeningQty, decimal StockAmt, decimal SalesAmt, decimal? FobPrice);

    private sealed record MovementRow(long ItemId, string MovType, decimal Qty);
}
