using System.Text;
using Dapper;
using FluentAssertions;
using Npgsql;
using QuroErp.Application.Common;
using QuroErp.Application.Common.Persistence;
using QuroErp.Application.Mm.UnplannedReceipts;
using QuroErp.Application.Mm.Warehouses;
using QuroErp.Contracts.Mm.UnplannedReceipts;
using QuroErp.Domain.Common;
using QuroErp.Infrastructure.Tests.Common.Auth;
using QuroErp.Infrastructure.Tests.Common.Persistence;

namespace QuroErp.Infrastructure.Tests.Mm.UnplannedReceipts;

/// <summary>Own schema for unplanned receipt line file tests, so their items and warehouses do not reach other test classes.</summary>
[CollectionDefinition(Name)]
public sealed class UnplannedReceiptLineUploadSchemaDefinition : ICollectionFixture<AuthSchemaFixture>
{
    public const string Name = "UnplannedReceiptLineUploadSchema";
}

/// <summary>
/// UnplannedReceiptLineUploadService with the Dapper repositories on real PostgreSQL (MM-UC-024). Each test makes its own items:
/// an inventory, a Kit, a Service and an item not in use, and a warehouse not in use.
/// </summary>
[Collection(UnplannedReceiptLineUploadSchemaDefinition.Name)]
public class UnplannedReceiptLineUploadServiceTests(AuthSchemaFixture db)
{
    private static readonly CancellationToken None = CancellationToken.None;

    private UnplannedReceiptLineUploadService Service => new(
        db.Get<IUnplannedReceiptLineUploadRepository>(), db.Get<IWarehouseRepository>(), db.Get<IUnitOfWorkFactory>(), db.Company);

    [DatabaseFact, Trait("Id", "MM-UC-024-T01"), Trait("Id", "MM-UC-024-T04"), Trait("Id", "MM-UT-211")]
    public async Task Upload_ReturnsEveryRowInFileOrder_WithTheHeaderWarehouse()
    {
        var m = await MastersAsync();

        var result = await ReadAsync(m.Main, $"{m.Key.ToLowerInvariant()}I,2,10.5\n\nK{m.Key},1,0\n{m.ItemCd},3,30\n");

        result.Errors.Should().BeEmpty();
        result.Code.Should().BeNull();
        result.RowCount.Should().Be(3);
        result.Lines.Select(l => (l.LineNo, l.ItemId, l.UrQty, l.UrAmt, l.WarehouseId))
            .Should().Equal((1, m.Item, 2m, 10.5m, m.Main), (3, m.Kit, 1m, 0m, m.Main), (4, m.Item, 3m, 30m, m.Main));
        result.Lines[0].Should().Match<UnplannedReceiptUploadLineDto>(l => l.ItemCd == m.ItemCd && l.ItemName == "Bolt" && l.ItemType == "INVENTORY");
    }

    [DatabaseFact, Trait("Id", "MM-UC-024-T02"), Trait("Id", "MM-UC-024-T03"), Trait("Id", "MM-UT-210"), Trait("Id", "MM-UT-202")]
    public async Task Upload_AnyWrongRow_AddsNothing_AndListsTheErrorRows()
    {
        var m = await MastersAsync();
        var text = $"{m.ItemCd},1,1\n{m.ItemCd},2\n{m.ItemCd},x,1\n{m.ItemCd},1,-1\nNOPE{m.Key},1,1\nS{m.Key},1,1\nN{m.Key},1,1\n";

        var result = await ReadAsync(m.Main, text);

        result.Lines.Should().BeEmpty();
        result.RowCount.Should().Be(7);
        result.Code.Should().Be("MM-E-210");
        result.Errors.Select(e => (e.Row, e.Column, e.Value, e.Reason)).Should().Equal(
            (2, null, $"{m.ItemCd},2", "FORMAT"), (3, "urQty", "x", "QTY"), (4, "urAmt", "-1", "AMOUNT"),
            (5, "itemCd", $"NOPE{m.Key}", "NOT_FOUND"), (6, "itemCd", $"S{m.Key}", "NOT_STOCK"), (7, "itemCd", $"N{m.Key}", "NOT_IN_USE"));
    }

    [DatabaseFact, Trait("Id", "MM-UC-024-T02"), Trait("Id", "MM-UC-024-T04"), Trait("Id", "MM-UT-210")]
    public async Task Upload_MissingItemTextQtyAndServiceItem_ReturnsThreeErrorRows_AndMmE210()
    {
        var m = await MastersAsync();

        var result = await ReadAsync(m.Main, $"{m.ItemCd},1,1\nNOPE{m.Key},1,1\n\n{m.ItemCd},abc,1\nS{m.Key},2,2\n");

        result.Lines.Should().BeEmpty();
        result.RowCount.Should().Be(4);
        result.Code.Should().Be("MM-E-210");
        result.Errors.Select(e => (e.Row, e.Column, e.Value)).Should().Equal(
            (2, "itemCd", $"NOPE{m.Key}"), (4, "urQty", "abc"), (5, "itemCd", $"S{m.Key}"));
    }

    [DatabaseFact, Trait("Id", "MM-UC-024-T05"), Trait("Id", "MM-UT-211")]
    public async Task Upload_SavesNothing_AndMovesNoStock()
    {
        var m = await MastersAsync();

        await ReadAsync(m.Main, $"{m.ItemCd},5,50\n");

        await using var connection = new NpgsqlConnection(db.ConnectionString);
        (await connection.QuerySingleAsync<(long Movements, decimal OnHand)>(
            "SELECT (SELECT count(*) FROM mm_goods_movement WHERE item_id = @Item), coalesce((SELECT onhand_qty FROM bc_item WHERE id = @Item), 0)",
            new { m.Item })).Should().Be((0L, 0m));
    }

    [DatabaseFact, Trait("Id", "MM-UT-211")]
    public async Task Upload_NeedsAWarehouseInUse_ThatIsNotTheConsignmentWarehouse()
    {
        var m = await MastersAsync();

        var none = () => ReadAsync(null, $"{m.ItemCd},1,1\n");
        var inactive = () => ReadAsync(m.Inactive, $"{m.ItemCd},1,1\n");
        var unknown = () => ReadAsync(-1, $"{m.ItemCd},1,1\n");
        var consignment = () => ReadAsync(m.Consignment, $"{m.ItemCd},1,1\n");

        (await none.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be("Common-E-005");
        (await inactive.Should().ThrowAsync<NotFoundException>()).Which.Code.Should().Be("Common-E-006");
        (await unknown.Should().ThrowAsync<NotFoundException>()).Which.Code.Should().Be("Common-E-006");
        (await consignment.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be("MM-E-710");
    }

    private Task<UnplannedReceiptLineUploadResult> ReadAsync(long? warehouseId, string text) =>
        Service.ReadAsync(new(warehouseId), text, Encoding.UTF8.GetByteCount(text), None);

    private sealed record Masters(long Item, long Kit, long Main, long Inactive, long Consignment, string Key)
    {
        public string ItemCd => Key + "I";
    }

    private async Task<Masters> MastersAsync()
    {
        var key = Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        await using var connection = new NpgsqlConnection(db.ConnectionString);
        var ids = await connection.QuerySingleAsync<(long Item, long Kit, long Main, long Inactive, long Consignment)>(
            """
            WITH i AS (INSERT INTO bc_item (item_cd, item_name, type, created_by, updated_by)
                       VALUES (@Key || 'I', 'Bolt', 'INVENTORY', 't', 't') RETURNING id),
                 k AS (INSERT INTO bc_item (item_cd, item_name, type, created_by, updated_by)
                       VALUES ('K' || @Key, 'Bolt kit', 'KIT', 't', 't') RETURNING id),
                 s AS (INSERT INTO bc_item (item_cd, item_name, type, created_by, updated_by)
                       VALUES ('S' || @Key, 'Freight', 'SERVICE', 't', 't') RETURNING id),
                 n AS (INSERT INTO bc_item (item_cd, item_name, type, valid_flag, created_by, updated_by)
                       VALUES ('N' || @Key, 'Old nut', 'INVENTORY', 'N', 't', 't') RETURNING id),
                 w AS (INSERT INTO bc_warehouse (warehouse_code, warehouse_name, use_yn, business_place_id, created_by, updated_by)
                       SELECT 'X' || substr(@Key, 1, 6), 'Closed', false, id, 't', 't' FROM bc_business_place WHERE is_default RETURNING id)
            SELECT (SELECT id FROM i), (SELECT id FROM k), (SELECT id FROM bc_warehouse WHERE is_default), (SELECT id FROM w),
                   (SELECT id FROM bc_warehouse WHERE warehouse_type = 'CONSIGNMENT')
            """,
            new { Key = key });
        return new Masters(ids.Item, ids.Kit, ids.Main, ids.Inactive, ids.Consignment, key);
    }
}
