using System.Data;
using Dapper;
using QuroErp.Application.Sd.Catalog;
using QuroErp.Domain.Sd.Catalog;
using QuroErp.Infrastructure.Common.Persistence;

namespace QuroErp.Infrastructure.Sd.Catalog;

/// <summary>Reads of the item catalog (SD-UC-028). Every read is the signed-in company's.</summary>
internal sealed class ItemCatalogRepository : IItemCatalogRepository
{
    // SD-BR-606: the item groups (MM-BR-808; an item without one is its own group) with an item matching the conditions, then
    // every item of those groups. Stock is the sum of every warehouse, Location and Lot; the image is only checked, not read
    private const string SelectGroupItems = """
        WITH matched AS (
            SELECT DISTINCT coalesce(item_group_cd, item_cd) AS group_cd
            FROM bc_item
            WHERE company_id = @CompanyId
              AND (@ItemClassPattern::varchar IS NULL OR upper(class) LIKE @ItemClassPattern)
              AND (@ItemCdPattern::varchar IS NULL OR upper(item_cd) LIKE @ItemCdPattern)
              AND (@NamePattern::varchar IS NULL OR upper(item_name) LIKE @NamePattern)
              AND (@ValidFlag::varchar IS NULL OR valid_flag = @ValidFlag)
        )
        SELECT i.id, coalesce(i.item_group_cd, i.item_cd) AS group_cd, i.item_cd, i.item_name, i.class AS item_class, i.plating,
               i.valid_flag, i.so_usd_prc, coalesce(o.onhand_qty, 0) AS onhand_qty, coalesce(octet_length(i.img), 0) > 0 AS has_image,
               i.alternate_item_group_id
        FROM bc_item i
        JOIN matched m ON m.group_cd = coalesce(i.item_group_cd, i.item_cd)
        LEFT JOIN LATERAL (SELECT sum(h.onhand_qty) AS onhand_qty FROM mm_onhand h
                           WHERE h.company_id = @CompanyId AND h.item_id = i.id) o ON true
        WHERE i.company_id = @CompanyId
        """;

    public async Task<IReadOnlyList<ItemCatalogItem>> FindGroupItemsAsync(
        ItemCatalogFilter filter, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var parameters = new
        {
            ItemClassPattern = filter.ItemClassPrefix is { } itemClass ? EscapeLike(itemClass) + "%" : null,
            ItemCdPattern = filter.ItemCdPrefix is { } itemCd ? EscapeLike(itemCd) + "%" : null,
            NamePattern = filter.ItemNameContains is { } name ? "%" + EscapeLike(name) + "%" : null,
            filter.ValidFlag,
        };
        return [.. await transaction.Connection!.QueryAsync<ItemCatalogItem>(
            CompanySql.Command(SelectGroupItems, companyId, parameters, transaction, cancellationToken))];
    }

    private static string EscapeLike(string value) => value.Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_");
}
