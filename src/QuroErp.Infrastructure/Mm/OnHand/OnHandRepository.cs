using System.Data;
using Dapper;
using QuroErp.Application.Mm.OnHand;
using QuroErp.Infrastructure.Common.Persistence;

namespace QuroErp.Infrastructure.Mm.OnHand;

internal sealed class OnHandRepository : IOnHandRepository
{
    // TASK-CORE-142: the company's mm_onhand keys whose on hand is not zero (mcp-server.md 3장)
    private const string Where = """
        FROM mm_onhand o
        WHERE o.company_id = @CompanyId AND o.onhand_qty <> 0
          AND (@ItemId::bigint IS NULL OR o.item_id = @ItemId)
          AND (@WarehouseId::bigint IS NULL OR o.warehouse_id = @WarehouseId)
        """;

    private const string Count = "SELECT count(*)::int " + Where;

    private const string SelectPage = """
        SELECT o.item_id, i.item_cd, i.item_name, i.unit, o.warehouse_id, w.warehouse_code, w.warehouse_name,
               o.location_id, c.location_code, o.lot_id, l.lot_no, l.expiry_dt, o.onhand_qty
        FROM mm_onhand o
        JOIN bc_item i ON i.id = o.item_id AND i.company_id = o.company_id
        JOIN bc_warehouse w ON w.id = o.warehouse_id AND w.company_id = o.company_id
        JOIN bc_location c ON c.id = o.location_id
        JOIN mm_lot l ON l.id = o.lot_id
        WHERE o.company_id = @CompanyId AND o.onhand_qty <> 0
          AND (@ItemId::bigint IS NULL OR o.item_id = @ItemId)
          AND (@WarehouseId::bigint IS NULL OR o.warehouse_id = @WarehouseId)
        ORDER BY i.item_cd, w.warehouse_code, c.location_code, l.lot_no
        OFFSET @Offset LIMIT @Limit
        """;

    public async Task<(IReadOnlyList<OnHandListRow> Rows, int Total)> SearchAsync(
        long? itemId, long? warehouseId, int offset, int limit, long companyId, IDbTransaction transaction,
        CancellationToken cancellationToken)
    {
        var args = new { ItemId = itemId, WarehouseId = warehouseId, Offset = offset, Limit = limit };
        var total = await transaction.Connection!.ExecuteScalarAsync<int>(CompanySql.Command(Count, companyId, args, transaction, cancellationToken));
        if (total == 0)
        {
            return ([], 0);
        }
        var rows = await transaction.Connection!.QueryAsync<OnHandListRow>(
            CompanySql.Command(SelectPage, companyId, args, transaction, cancellationToken));
        return ([.. rows], total);
    }
}
