using System.Data;
using Dapper;
using FluentAssertions;
using QuroErp.Application.Bc.Items;
using QuroErp.Application.Common.Persistence;
using QuroErp.Application.Sd.Catalog;
using QuroErp.Domain.Sd.Catalog;
using QuroErp.Infrastructure.Tests.Common.Auth;
using QuroErp.Infrastructure.Tests.Common.Persistence;

namespace QuroErp.Infrastructure.Tests.Sd.Catalog;

/// <summary>
/// Item catalog SQL on real PostgreSQL (SD-UC-028, TASK-SD-033). Each test writes items under its own code start and reads with
/// that start or its own item class, in one transaction that is rolled back.
/// </summary>
[Collection(AuthSchemaDefinition.Name)]
public class ItemCatalogRepositoryTests(AuthSchemaFixture db)
{
    private static readonly CancellationToken None = CancellationToken.None;
    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 1];
    private static readonly byte[] OtherJpeg = [0xFF, 0xD8, 0xFF, 0xE0, 2];

    private IItemCatalogRepository Repository => db.Get<IItemCatalogRepository>();

    private long CompanyId => db.Company.CompanyId;

    private static string NewPrefix() => "ZC" + Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();

    [DatabaseFact, Trait("Id", "SD-UC-028-T02"), Trait("Id", "SD-UT-606"), Trait("Rule", "SD-BR-606")]
    public async Task FindGroupItems_GivesEveryItemOfAMatchingGroup_WithStockOfEveryWarehouse()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var p = NewPrefix();
        await ItemAsync(tx, p + "A1", null, "R", "Y", "Hex Bolt", p, soUsdPrc: 12.5m);
        await ItemAsync(tx, p + "A1G", p + "A1", "G", "Y", "Hex Bolt Gold", p, image: Jpeg);
        await ItemAsync(tx, p + "A1S", p + "A1", "S", "N", "Hex Bolt Silver", p);
        var stocked = await ItemAsync(tx, p + "B1", null, "R", "Y", "Nut", p);
        await ItemAsync(tx, p + "C1", null, "R", "N", "Washer", p);
        await StockAsync(tx, stocked, p, (5m, 0), (2.5m, 1));

        var items = await Repository.FindGroupItemsAsync(ItemCatalog.Filter(null, p, null, null), CompanyId, tx, None);

        items.OrderBy(i => i.ItemCd, StringComparer.Ordinal)
            .Select(i => (i.GroupCd, i.ItemCd, i.ItemName, i.Plating, i.ValidFlag, i.SoUsdPrc, i.OnhandQty, i.HasImage))
            .Should().Equal(
                (p + "A1", p + "A1", "Hex Bolt", "R", "Y", (decimal?)12.5m, 0m, false),
                (p + "A1", p + "A1G", "Hex Bolt Gold", "G", "Y", null, 0m, true),
                (p + "A1", p + "A1S", "Hex Bolt Silver", "S", "N", null, 0m, false),
                (p + "B1", p + "B1", "Nut", "R", "Y", null, 7.5m, false));
    }

    [DatabaseFact, Trait("Id", "SD-UT-606"), Trait("Rule", "SD-BR-606")]
    public async Task FindGroupItems_MatchesItemClassAndCodeStart_NameContained_WithoutCase_AndTheUseFlag()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var p = NewPrefix();
        await ItemAsync(tx, p + "A1", null, "R", "Y", "Hex Bolt", p + "X");
        await ItemAsync(tx, p + "A2", null, "R", "N", "Hex_Nut", p + "Y");
        await ItemAsync(tx, p + "B1", null, "R", "Y", "Washer", p + "X");

        async Task<IReadOnlyList<string>> Find(string? itemClass, string? itemCd, string? name, string? flag) =>
            [.. (await Repository.FindGroupItemsAsync(ItemCatalog.Filter(itemClass, itemCd, name, flag), CompanyId, tx, None))
                .Where(i => i.ItemCd.StartsWith(p, StringComparison.Ordinal)).Select(i => i.ItemCd[p.Length..]).Order(StringComparer.Ordinal)];

        (await Find(p.ToLowerInvariant() + "x", null, null, null)).Should().Equal("A1", "B1");
        (await Find(null, p.ToLowerInvariant() + "a", null, "ALL")).Should().Equal("A1", "A2");
        (await Find(null, p + "A", null, "N")).Should().Equal("A2");
        (await Find(null, p, "bolt", null)).Should().Equal("A1");
        (await Find(null, p, "x_n", "ALL")).Should().ContainSingle("the underscore is a character, not a wildcard").Which.Should().Be("A2");
        (await Find(null, p, "x%n", "ALL")).Should().BeEmpty();
    }

    [DatabaseFact, Trait("Id", "SD-UC-028-T03"), Trait("Id", "SD-UT-606"), Trait("Rule", "SD-BR-606")]
    public async Task FindGroupItems_AGroupMatchedByOneItem_BringsItsItemsNotInUse_AndOnlyTheCompanysItems()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var p = NewPrefix();
        await ItemAsync(tx, p + "A1", null, "R", "N", "Bolt", p);
        await ItemAsync(tx, p + "A1G", p + "A1", "G", "Y", "Bolt Gold", p);

        var items = await Repository.FindGroupItemsAsync(ItemCatalog.Filter(null, p, null, "Y"), CompanyId, tx, None);
        var other = await Repository.FindGroupItemsAsync(ItemCatalog.Filter(null, p, null, "ALL"), CompanyId + 1_000_000, tx, None);

        items.Select(i => (i.ItemCd, ItemCatalog.IsNotInUse(i))).Should().BeEquivalentTo(new[] { (p + "A1", true), (p + "A1G", false) });
        other.Should().BeEmpty();
    }

    [DatabaseFact, Trait("Id", "SD-UC-028-T04"), Trait("Id", "SD-UT-607"), Trait("Rule", "SD-BR-607")]
    public async Task CardImage_ByItemGroupCode_IsTheRItemsImage_ElseTheNextGroupItemsByCode_AlsoWithoutAnRItem()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var items = db.Get<IItemRepository>();
        var p = NewPrefix();
        await ItemAsync(tx, p + "A1", null, "R", "Y", "Bolt", p);
        await ItemAsync(tx, p + "A1G", p + "A1", "G", "Y", "Bolt Gold", p, image: OtherJpeg);
        await ItemAsync(tx, p + "A1B", p + "A1", "B", "Y", "Bolt Black", p, image: Jpeg);
        // A group whose plating R item was never made: the code is only a group code
        await ItemAsync(tx, p + "B1S", p + "B1", "S", "Y", "Nut Silver", p, image: OtherJpeg);
        await ItemAsync(tx, p + "B1B", p + "B1", "B", "Y", "Nut Black", p, image: Jpeg);

        var fromNextByCode = await items.FindImageAsync(p + "A1", CompanyId, tx, None);
        await tx.Connection!.ExecuteAsync("UPDATE bc_item SET img = @Img WHERE item_cd = @Code", new { Img = OtherJpeg, Code = p + "A1" }, tx);
        var own = await items.FindImageAsync(p + "A1", CompanyId, tx, None);
        var groupOnly = await items.FindImageAsync(p + "B1", CompanyId, tx, None);
        var otherCompany = await items.FindImageAsync(p + "B1", CompanyId + 1_000_000, tx, None);
        var none = await items.FindImageAsync(p + "Z9", CompanyId, tx, None);

        fromNextByCode.Should().Equal(Jpeg);
        own.Should().Equal(OtherJpeg);
        groupOnly.Should().Equal(Jpeg, "without an R item the group items go by item code");
        otherCompany.Should().BeNull();
        none.Should().BeNull();
    }

    private static Task<long> ItemAsync(
        IDbTransaction tx, string itemCd, string? groupCd, string? plating, string validFlag, string name, string itemClass,
        decimal? soUsdPrc = null, byte[]? image = null) =>
        tx.Connection!.QuerySingleAsync<long>(
            """
            INSERT INTO bc_item (item_cd, item_name, type, class, plating, item_group_cd, valid_flag, so_usd_prc, img, created_by, updated_by)
            VALUES (@itemCd, @name, 'INVENTORY', @itemClass, @plating, @groupCd, @validFlag, @soUsdPrc, @image, 't', 't')
            RETURNING id
            """,
            new { itemCd, name, itemClass, plating, groupCd, validFlag, soUsdPrc, image }, tx);

    // Stock of the item in new warehouses, one per (qty, warehouse number)
    private static async Task StockAsync(IDbTransaction tx, long item, string prefix, params (decimal Qty, int Warehouse)[] rows)
    {
        var connection = tx.Connection!;
        foreach (var (qty, number) in rows)
        {
            var warehouse = await connection.QuerySingleAsync<long>(
                """
                INSERT INTO bc_warehouse (warehouse_code, warehouse_name, use_yn, business_place_id, created_by, updated_by)
                SELECT @code, 'Catalog', true, id, 't', 't' FROM bc_business_place WHERE is_default
                RETURNING id
                """,
                new { code = $"{prefix}W{number}" }, tx);
            await connection.ExecuteAsync(StarKeys.Ensure("@Warehouse", "@Item"), new { Warehouse = warehouse, Item = item }, tx);
            await connection.ExecuteAsync(
                $"""
                INSERT INTO mm_onhand (item_id, warehouse_id, location_id, lot_id, onhand_qty, created_by, updated_by)
                VALUES (@Item, @Warehouse, {StarKeys.Location("@Warehouse")}, {StarKeys.Lot("@Item")}, @Qty, 't', 't')
                """,
                new { Item = item, Warehouse = warehouse, Qty = qty }, tx);
        }
    }
}
