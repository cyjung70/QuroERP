using System.Data;
using Dapper;
using QuroErp.Application.Bc.Items;
using QuroErp.Domain.Bc.Items;
using QuroErp.Infrastructure.Common.Persistence;

namespace QuroErp.Infrastructure.Bc.Items;

/// <summary>Items of an alternate item group's item groups on bc_item and mm_onhand (BC-UC-021).</summary>
internal sealed class AlternateItemListRepository : IAlternateItemListRepository
{
    // An item without item_group_cd is its own item group (MM-BR-808); stock is the sum of all warehouses (SD-BR-608)
    private const string SelectItems = """
        WITH grp AS (
            SELECT DISTINCT coalesce(i.item_group_cd, i.item_cd) AS item_group_cd
            FROM bc_item i
            WHERE i.company_id = @CompanyId AND i.alternate_item_group_id = @Id
        )
        SELECT coalesce(i.item_group_cd, i.item_cd) AS item_group_cd, i.item_cd, i.class AS item_class, i.plating, i.valid_flag,
               i.so_usd_prc,
               coalesce((SELECT sum(o.onhand_qty) FROM mm_onhand o WHERE o.company_id = @CompanyId AND o.item_id = i.id), 0) AS onhand_qty
        FROM bc_item i
        JOIN grp ON grp.item_group_cd = coalesce(i.item_group_cd, i.item_cd)
        WHERE i.company_id = @CompanyId
        """;

    private const string GroupExists = "SELECT EXISTS (SELECT 1 FROM bc_alternate_item_group WHERE company_id = @CompanyId AND id = @Id)";

    public Task<bool> GroupExistsAsync(long alternateItemGroupId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteScalarAsync<bool>(
            CompanySql.Command(GroupExists, companyId, new { Id = alternateItemGroupId }, transaction, cancellationToken));

    public async Task<IReadOnlyList<AlternateListItem>> FindItemsAsync(
        long alternateItemGroupId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        (await transaction.Connection!.QueryAsync<(string ItemGroupCd, string ItemCd, string? ItemClass, string? Plating, string? ValidFlag, decimal? SoUsdPrc, decimal OnhandQty)>(
            CompanySql.Command(SelectItems, companyId, new { Id = alternateItemGroupId }, transaction, cancellationToken)))
        .Select(r => new AlternateListItem(r.ItemGroupCd, r.ItemCd, r.ItemClass, r.Plating, r.ValidFlag, r.SoUsdPrc, r.OnhandQty))
        .ToList();
}
