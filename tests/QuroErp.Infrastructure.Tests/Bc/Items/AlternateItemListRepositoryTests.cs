using Dapper;
using FluentAssertions;
using QuroErp.Application.Bc.Items;
using QuroErp.Application.Common.Persistence;
using QuroErp.Domain.Bc.Items;
using QuroErp.Infrastructure.Tests.Common.Auth;
using QuroErp.Infrastructure.Tests.Common.Persistence;

namespace QuroErp.Infrastructure.Tests.Bc.Items;

/// <summary>Items of an alternate item group's item groups against PostgreSQL (BC-UC-021). Each test rolls back by not committing.</summary>
[Collection(AuthSchemaDefinition.Name)]
public class AlternateItemListRepositoryTests(AuthSchemaFixture db)
{
    private static readonly CancellationToken None = CancellationToken.None;

    [DatabaseFact, Trait("Id", "BC-UC-021-IT-01"), Trait("Id", "BC-UC-021-T02"), Trait("Rule", "SD-BR-608")]
    public async Task FindItems_ReturnsEveryItemOfTheGroupsItemGroups_WithStockSummedOverAllWarehouses()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var connection = uow.Transaction.Connection!;
        var group = await connection.QuerySingleAsync<long>(
            "INSERT INTO bc_alternate_item_group (alt_item_group_cd, alt_item_group_name, class, created_by, updated_by) VALUES ('ZALT1', 'Alt', 'ZZCLS', 't', 't') RETURNING id",
            transaction: uow.Transaction);
        // ZAL1 is in the group; its G item ZAL1G is not, but belongs to the same item group. ZAL3 is in no group.
        await connection.ExecuteAsync(
            """
            INSERT INTO bc_item (item_cd, class, plating, item_group_cd, valid_flag, so_usd_prc, alternate_item_group_id, created_by, updated_by)
            VALUES ('ZAL1', 'ZZCLS', 'R', 'ZAL1', 'Y', 10, @Group, 't', 't'),
                   ('ZAL1G', 'ZZCLS', 'G', 'ZAL1', 'Y', 12, NULL, 't', 't'),
                   ('ZAL2', 'ZZCLS', NULL, NULL, 'N', NULL, @Group, 't', 't'),
                   ('ZAL3', 'ZZCLS', 'R', 'ZAL3', 'Y', 1, NULL, 't', 't')
            """,
            new { Group = group },
            uow.Transaction);
        await connection.ExecuteAsync(
            """
            INSERT INTO bc_warehouse (warehouse_code, warehouse_name, use_yn, business_place_id, created_by, updated_by)
            SELECT w.code, w.code, w.use_yn, p.id, 't', 't'
            FROM (VALUES ('ZALW1', true), ('ZALW2', false)) w (code, use_yn)
            CROSS JOIN bc_business_place p WHERE p.is_default
            """,
            transaction: uow.Transaction);
        var item = await connection.QuerySingleAsync<long>("SELECT id FROM bc_item WHERE item_cd = 'ZAL1'", transaction: uow.Transaction);
        await connection.ExecuteAsync(
            StarKeys.Ensure("SELECT id FROM bc_warehouse WHERE warehouse_code IN ('ZALW1', 'ZALW2')", "@Item"), new { Item = item }, uow.Transaction);
        await connection.ExecuteAsync(
            $"""
            INSERT INTO mm_onhand (item_id, warehouse_id, location_id, lot_id, onhand_qty, created_by, updated_by)
            SELECT @Item, w.id, {StarKeys.Location("w.id")}, {StarKeys.Lot("@Item")}, v.qty, 't', 't'
            FROM (VALUES ('ZALW1', 5), ('ZALW2', 2.5)) v (code, qty)
            JOIN bc_warehouse w ON w.warehouse_code = v.code
            """,
            new { Item = item },
            uow.Transaction);

        var items = await db.Get<IAlternateItemListRepository>().FindItemsAsync(group, db.Company.CompanyId, uow.Transaction, None);
        var unknown = await db.Get<IAlternateItemListRepository>().FindItemsAsync(-1, db.Company.CompanyId, uow.Transaction, None);

        items.OrderBy(i => i.ItemCd, StringComparer.Ordinal).Should().Equal(
            new AlternateListItem("ZAL1", "ZAL1", "ZZCLS", "R", "Y", 10m, 7.5m),
            new AlternateListItem("ZAL1", "ZAL1G", "ZZCLS", "G", "Y", 12m, 0m),
            new AlternateListItem("ZAL2", "ZAL2", "ZZCLS", null, "N", null, 0m));
        unknown.Should().BeEmpty();
    }

    [DatabaseFact, Trait("Id", "BC-UC-021-IT-02"), Trait("Id", "BC-UC-021-T04"), Trait("Rule", "SD-BR-608")]
    public async Task GroupExists_OnlyForAGroupOfTheCompany()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var connection = uow.Transaction.Connection!;
        var group = await connection.QuerySingleAsync<long>(
            "INSERT INTO bc_alternate_item_group (alt_item_group_cd, alt_item_group_name, class, created_by, updated_by) VALUES ('ZALT2', 'Alt', 'ZZCLS', 't', 't') RETURNING id",
            transaction: uow.Transaction);
        var other = await connection.QuerySingleAsync<long>(
            """
            INSERT INTO bc_company (company_code, name, country_code, base_currency_code, default_lang_code, time_zone, tax_calc_mode,
                                    created_by, updated_by)
            VALUES ('ZALOC', 'Other company', 'US', 'USD', 'en', 'America/New_York', 'DOCUMENT', 't', 't') RETURNING id
            """,
            transaction: uow.Transaction);
        var repository = db.Get<IAlternateItemListRepository>();

        (await repository.GroupExistsAsync(group, db.Company.CompanyId, uow.Transaction, None)).Should().BeTrue();
        (await repository.GroupExistsAsync(group, other, uow.Transaction, None)).Should().BeFalse("another company's group is unknown");
        (await repository.GroupExistsAsync(-1, db.Company.CompanyId, uow.Transaction, None)).Should().BeFalse();
    }
}
