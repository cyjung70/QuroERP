using System.Data;
using Dapper;
using QuroErp.Application.Mm.Reports;
using QuroErp.Domain.Mm.Inventory;
using QuroErp.Infrastructure.Common.Persistence;

namespace QuroErp.Infrastructure.Mm.Reports;

/// <summary>
/// Reads of the item stock list (MM-UC-009). On hand and the month's sales qty are per item + warehouse (all warehouses or the
/// chosen one); prices, location and bar code are the item's. Every read is the signed-in company's.
/// </summary>
internal sealed class ItemListRepository : IItemListRepository
{
    // MM-BR-651: the item conditions and the on-hand range (codes.md: the stock option comes as bounds), item class then code.
    // MM-BR-652: on hand from mm_onhand; sales qty = the month's invoice line qty, Void left out (Credit Memos are stored negative)
    private const string Select = """
        WITH items AS (
          SELECT i.id, i.item_cd, i.item_name, i.class, i.valid_flag, i.reorder_point, i.so_usd_prc, i.usd_prc, i.location, i.upc_code,
                 -- MM-BR-820: the image to view is the item's own or its item group's
                 EXISTS (SELECT 1 FROM bc_item g
                          WHERE g.company_id = @CompanyId AND octet_length(g.img) > 0
                            AND (g.id = i.id OR coalesce(g.item_group_cd, g.item_cd) = coalesce(i.item_group_cd, i.item_cd))) AS has_image
            FROM bc_item i
           WHERE i.company_id = @CompanyId
             AND i.type = @ItemType
             AND (@ItemClass::varchar IS NULL OR i.class = @ItemClass)
             AND (@ValidFlag::varchar IS NULL OR coalesce(i.valid_flag, 'Y') = @ValidFlag)
             AND (@ItemCdPattern::varchar IS NULL OR i.item_cd LIKE @ItemCdPattern ESCAPE '\')
        ), onhand AS (
          SELECT o.item_id, sum(o.onhand_qty) AS qty
            FROM mm_onhand o JOIN items ON items.id = o.item_id
           WHERE o.company_id = @CompanyId AND (@WarehouseId::bigint IS NULL OR o.warehouse_id = @WarehouseId)
           GROUP BY o.item_id
        ), sales AS (
          SELECT l.item_id, sum(l.dn_qty) AS qty
            FROM sd_sales_invoice s
            JOIN sd_sales_invoice_line l ON l.sales_invoice_id = s.id
            JOIN items ON items.id = l.item_id
           WHERE s.company_id = @CompanyId AND coalesce(s.status, '') <> 'VO' AND s.dn_dt BETWEEN @SalesFrom AND @SalesTo
             AND (@WarehouseId::bigint IS NULL OR l.warehouse_id = @WarehouseId)
           GROUP BY l.item_id
        )
        SELECT items.id AS item_id, items.item_cd, items.item_name, items.class AS item_class,
               coalesce(items.valid_flag, 'Y') = 'N' AS unused,
               coalesce(onhand.qty, 0) AS onhand_qty, items.reorder_point, items.so_usd_prc, items.usd_prc, coalesce(sales.qty, 0) AS sales_qty,
               items.location, items.upc_code, items.has_image
          FROM items
          LEFT JOIN onhand ON onhand.item_id = items.id
          LEFT JOIN sales ON sales.item_id = items.id
         WHERE (@AtLeast::numeric IS NULL OR coalesce(onhand.qty, 0) >= @AtLeast)
           AND (@AtMost::numeric IS NULL OR coalesce(onhand.qty, 0) <= @AtMost)
           AND (@Below::numeric IS NULL OR coalesce(onhand.qty, 0) < @Below)
         ORDER BY coalesce(items.class, '') COLLATE "C", items.item_cd COLLATE "C"
         LIMIT @Rows
        """;

    // MM-BR-654: a screen page of the same list (at most @Rows) in the same order, and the row count of that list
    private const string SelectPage = $"""
        SELECT * FROM ({Select}) listed
         ORDER BY coalesce(item_class, '') COLLATE "C", item_cd COLLATE "C"
        OFFSET @Offset LIMIT @Limit
        """;

    private const string Count = $"""
        SELECT count(*)::int FROM ({Select}) listed
        """;

    public async Task<IReadOnlyList<ItemStockListRow>> FindAsync(
        ItemListFilter filter, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var rows = await transaction.Connection!.QueryAsync<Row>(
            CompanySql.Command(Select, companyId, Args(filter, 0, 0), transaction, cancellationToken));
        return [.. rows.Select(ToRow)];
    }

    public async Task<ItemStockListPage> FindPageAsync(
        ItemListFilter filter, int offset, int limit, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var args = Args(filter, offset, limit);
        var total = await transaction.Connection!.ExecuteScalarAsync<int>(CompanySql.Command(Count, companyId, args, transaction, cancellationToken));
        if (limit <= 0 || total == 0)
        {
            return new ItemStockListPage([], total);
        }
        var rows = await transaction.Connection!.QueryAsync<Row>(CompanySql.Command(SelectPage, companyId, args, transaction, cancellationToken));
        return new ItemStockListPage([.. rows.Select(ToRow)], total);
    }

    private static object Args(ItemListFilter filter, int offset, int limit) => new
    {
        filter.ItemType,
        filter.ItemClass,
        ValidFlag = filter.Valid,
        ItemCdPattern = filter.ItemCdPrefix is null ? null : EscapeLike(filter.ItemCdPrefix) + "%",
        filter.WarehouseId,
        filter.SalesFrom,
        filter.SalesTo,
        filter.Stock.AtLeast,
        filter.Stock.AtMost,
        filter.Stock.Below,
        filter.Rows,
        Offset = offset,
        Limit = limit,
    };

    private static ItemStockListRow ToRow(Row r) => new(
        r.ItemId, r.ItemCd, r.ItemName, r.ItemClass, r.Unused, r.OnhandQty, r.ReorderPoint, r.SoUsdPrc, r.UsdPrc, r.SalesQty, r.Location,
        r.UpcCode, r.HasImage);

    private static string EscapeLike(string value) => value.Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_");

    private sealed record Row(
        long ItemId, string ItemCd, string? ItemName, string? ItemClass, bool Unused, decimal OnhandQty, decimal? ReorderPoint,
        decimal? SoUsdPrc, decimal? UsdPrc, decimal SalesQty, string? Location, string? UpcCode, bool HasImage);
}
