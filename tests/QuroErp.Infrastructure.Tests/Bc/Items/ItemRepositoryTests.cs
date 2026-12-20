using Dapper;
using FluentAssertions;
using QuroErp.Application.Bc.Items;
using QuroErp.Application.Common.Persistence;
using QuroErp.Domain.Bc.Items;
using QuroErp.Infrastructure.Tests.Common.Auth;
using QuroErp.Infrastructure.Tests.Common.Persistence;

namespace QuroErp.Infrastructure.Tests.Bc.Items;

/// <summary>Item master reads and writes (BC-UC-009) on real PostgreSQL. Each test rolls back.</summary>
[Collection(AuthSchemaDefinition.Name)]
public class ItemRepositoryTests(AuthSchemaFixture db)
{
    private static readonly CancellationToken None = CancellationToken.None;

    // No barcode: tests insert several items and barcodes are unique (MM-BR-817)
    private static readonly ItemFields Fields = new(
        "HEX BOLT", "M8", null, "INVENTORY", "EA", "PART", "Y", 2.5m, 4m, null, "A-1", 10, "m1", null, null, null, "m5", null, false, "EXEMPT");

    [DatabaseFact, Trait("Id", "BC-UC-009-IT-01")]
    public async Task Insert_ThenFind_StoresValuesCostAndGroup()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var repository = db.Get<IItemRepository>();

        var id = await repository.InsertAsync(Item.Create("IT-B100", Fields), "kim", db.Company.CompanyId, uow.Transaction, None);
        var row = await repository.FindAsync(id, forUpdate: true, db.Company.CompanyId, uow.Transaction, None);

        row.Should().BeEquivalentTo(new
        {
            ItemCd = "IT-B100",
            ItemName = "HEX BOLT",
            ItemType = "INVENTORY",
            ItemClass = "PART",
            UsdPrc = 2.5m,
            SoUsdPrc = 4m,
            ReorderPoint = 10m,
            Memo5 = "m5",
            Taxable = false,
            VatKind = "EXEMPT",
            Plating = "R",
            ItemGroupCd = "IT-B100",
            MvgCost = 2.5m,
            OnhandQty = 0m,
            StkVal = 0m,
        });
        (await repository.CodeExistsAsync("IT-B100", db.Company.CompanyId, uow.Transaction, None)).Should().BeTrue();
        (await repository.CodeExistsAsync("IT-B101", db.Company.CompanyId, uow.Transaction, None)).Should().BeFalse();
    }

    [DatabaseFact, Trait("Id", "BC-UC-009-IT-02")]
    public async Task Update_ChecksUpdatedAt_AndKeepsCost()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var repository = db.Get<IItemRepository>();
        var id = await repository.InsertAsync(Item.Create("IT-B100", Fields), "kim", db.Company.CompanyId, uow.Transaction, None);
        var row = (await repository.FindAsync(id, forUpdate: false, db.Company.CompanyId, uow.Transaction, None))!;
        var item = Item.Restore(id, row.ItemCd, Fields, row.Plating, row.MvgCost!.Value, 0, 0);
        item.Change(Fields with { ItemName = "NUT", UsdPrc = 9m }, typeLocked: false);

        var stale = await repository.UpdateAsync(item, row.UpdatedAt.AddSeconds(-1), "lee", db.Company.CompanyId, uow.Transaction, None);
        var saved = await repository.UpdateAsync(item, row.UpdatedAt, "lee", db.Company.CompanyId, uow.Transaction, None);
        var after = await repository.FindAsync(id, forUpdate: false, db.Company.CompanyId, uow.Transaction, None);

        stale.Should().BeFalse();
        saved.Should().BeTrue();
        after!.ItemName.Should().Be("NUT");
        after.UsdPrc.Should().Be(9m);
        after.MvgCost.Should().Be(2.5m);
    }

    [DatabaseFact, Trait("Id", "CORE-050-IT-11")]
    public async Task Find_ReturnsTheFourAuditColumns_UpdateChangesOnlyTheUpdatedPair()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var repository = db.Get<IItemRepository>();
        var id = await repository.InsertAsync(Item.Create("IT-AUD1", Fields), "kim", db.Company.CompanyId, uow.Transaction, None);
        var row = (await repository.FindAsync(id, forUpdate: false, db.Company.CompanyId, uow.Transaction, None))!;
        var item = Item.Restore(id, row.ItemCd, Fields, row.Plating, row.MvgCost!.Value, 0, 0);
        item.Change(Fields with { ItemName = "NUT" }, typeLocked: false);

        await repository.UpdateAsync(item, row.UpdatedAt, "lee", db.Company.CompanyId, uow.Transaction, None);
        var after = (await repository.FindAsync(id, forUpdate: false, db.Company.CompanyId, uow.Transaction, None))!;

        (row.CreatedBy, row.UpdatedBy).Should().Be(("kim", "kim"));
        row.CreatedAt.Should().NotBe(default).And.Be(row.UpdatedAt);
        (after.CreatedAt, after.CreatedBy, after.UpdatedBy).Should().Be((row.CreatedAt, "kim", "lee"));
    }

    [DatabaseFact, Trait("Id", "CORE-020-IT-01")]
    public async Task FindAdjacent_FollowsClassThenCode_WithoutClassFirst()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var repository = db.Get<IItemRepository>();
        // Item class is required now (MM-E-802); a row without one can still come from migrated data
        var noClass = await repository.InsertAsync(Item.Create("ZZZZ0", Fields), "kim", db.Company.CompanyId, uow.Transaction, None);
        await uow.Transaction.Connection!.ExecuteAsync(
            "UPDATE bc_item SET class = NULL WHERE id = @Id", new { Id = noClass }, transaction: uow.Transaction);
        var a = await repository.InsertAsync(Item.Create("NAV2", Fields with { ItemClass = "ZZZQ1" }), "kim", db.Company.CompanyId, uow.Transaction, None);
        var b = await repository.InsertAsync(Item.Create("NAV1", Fields with { ItemClass = "ZZZQ2" }), "kim", db.Company.CompanyId, uow.Transaction, None);

        (await repository.FindAdjacentAsync(a, forward: true, db.Company.CompanyId, uow.Transaction, None))!.Id.Should().Be(b);
        (await repository.FindAdjacentAsync(b, forward: false, db.Company.CompanyId, uow.Transaction, None))!.Id.Should().Be(a);
        (await repository.FindAdjacentAsync(b, forward: true, db.Company.CompanyId, uow.Transaction, None)).Should().BeNull();
        (await repository.FindAdjacentAsync(noClass, forward: true, db.Company.CompanyId, uow.Transaction, None))!.ItemClass.Should().NotBeNull();
        (await repository.FindAdjacentAsync(-1, forward: true, db.Company.CompanyId, uow.Transaction, None)).Should().BeNull();
    }

    [DatabaseFact, Trait("Id", "BC-UC-009-IT-03")]
    public async Task Search_FiltersByCodePrefixNameClassAndFlag_PagesInClassCodeOrder()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var repository = db.Get<IItemRepository>();
        await repository.InsertAsync(Item.Create("ITX_2", Fields with { ItemClass = "B" }), "kim", db.Company.CompanyId, uow.Transaction, None);
        await repository.InsertAsync(Item.Create("ITX_1", Fields with { ItemClass = "B" }), "kim", db.Company.CompanyId, uow.Transaction, None);
        await repository.InsertAsync(Item.Create("ITX_3", Fields with { ItemClass = "A", ItemName = "WASHER" }), "kim", db.Company.CompanyId, uow.Transaction, None);
        await repository.InsertAsync(Item.Create("ITXA9", Fields with { ValidFlag = "N" }), "kim", db.Company.CompanyId, uow.Transaction, None);

        var all = await repository.SearchAsync(new ItemSearch("itx_", null, null, null, 0, 2), db.Company.CompanyId, uow.Transaction, None);
        var second = await repository.SearchAsync(new ItemSearch("ITX_", null, null, null, 2, 2), db.Company.CompanyId, uow.Transaction, None);
        var byName = await repository.SearchAsync(new ItemSearch("ITX", "wash", null, null, 0, 50), db.Company.CompanyId, uow.Transaction, None);
        var byClassAndFlag = await repository.SearchAsync(new ItemSearch("ITX", null, "PART", "N", 0, 50), db.Company.CompanyId, uow.Transaction, None);

        all.Total.Should().Be(3);
        all.Items.Select(i => i.ItemCd).Should().Equal("ITX_3", "ITX_1");
        second.Items.Select(i => i.ItemCd).Should().Equal("ITX_2");
        byName.Items.Select(i => i.ItemCd).Should().Equal("ITX_3");
        byClassAndFlag.Items.Select(i => i.ItemCd).Should().Equal("ITXA9");
    }

    [DatabaseFact, Trait("Id", "BC-UT-693")]
    public async Task Search_QueryMatchesCodeOrName_ItemTypeIsExact()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var repository = db.Get<IItemRepository>();
        await repository.InsertAsync(Item.Create("QRY_1", Fields with { ItemName = "PLAIN" }), "kim", db.Company.CompanyId, uow.Transaction, None);
        await repository.InsertAsync(Item.Create("ZZ_2", Fields with { ItemName = "THE QRY_ NUT" }), "kim", db.Company.CompanyId, uow.Transaction, None);
        await repository.InsertAsync(Item.Create("ZZ_3", Fields with { ItemName = "OTHER", ItemType = "SERVICE" }), "kim", db.Company.CompanyId, uow.Transaction, None);

        var byQuery = await repository.SearchAsync(new ItemSearch(null, null, null, null, 0, 50, Query: "qry_"), db.Company.CompanyId, uow.Transaction, None);
        var byType = await repository.SearchAsync(new ItemSearch("ZZ_", null, null, null, 0, 50, ItemType: "SERVICE"), db.Company.CompanyId, uow.Transaction, None);

        byQuery.Items.Select(i => i.ItemCd).Should().BeEquivalentTo("QRY_1", "ZZ_2");
        byType.Items.Select(i => i.ItemCd).Should().Equal("ZZ_3");
    }

    [DatabaseFact, Trait("Id", "BC-UC-009-IT-04")]
    public async Task IsTypeLocked_ByStockMovementOrSetStructure()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var repository = db.Get<IItemRepository>();
        var free = await repository.InsertAsync(Item.Create("IT-FREE", Fields), "kim", db.Company.CompanyId, uow.Transaction, None);
        var parent = await repository.InsertAsync(Item.Create("IT-SET", Fields with { ItemType = "SET" }), "kim", db.Company.CompanyId, uow.Transaction, None);
        var child = await repository.InsertAsync(Item.Create("IT-PART", Fields), "kim", db.Company.CompanyId, uow.Transaction, None);
        await uow.Transaction.Connection!.ExecuteAsync(
            "INSERT INTO sd_bom (parent_item_id, seq, child_item_id, child_qty, created_by, updated_by) VALUES (@Parent, 1, @Child, 1, 's', 's')",
            new { Parent = parent, Child = child }, uow.Transaction);

        (await repository.IsTypeLockedAsync(free, db.Company.CompanyId, uow.Transaction, None)).Should().BeFalse();
        (await repository.IsTypeLockedAsync(parent, db.Company.CompanyId, uow.Transaction, None)).Should().BeTrue();
        (await repository.IsTypeLockedAsync(child, db.Company.CompanyId, uow.Transaction, None)).Should().BeTrue();
    }

    [DatabaseFact, Trait("Id", "BC-UC-009-IT-05")]
    public async Task IsInUse_ByDocumentLine_DeleteRemovesUnusedItem()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var repository = db.Get<IItemRepository>();
        var used = await repository.InsertAsync(Item.Create("IT-USED", Fields), "kim", db.Company.CompanyId, uow.Transaction, None);
        var unused = await repository.InsertAsync(Item.Create("IT-UNUSED", Fields), "kim", db.Company.CompanyId, uow.Transaction, None);
        await uow.Transaction.Connection!.ExecuteAsync(
            """
            WITH po AS (
                INSERT INTO mm_purchase_order (po_no, currency_code, exchange_rate, business_place_id, created_by, updated_by)
                VALUES ('PO-IT', 'USD', 1, (SELECT id FROM bc_business_place WHERE is_default), 's', 's') RETURNING id)
            INSERT INTO mm_purchase_order_line (purchase_order_id, seq, item_id, tax_code_id, created_by, updated_by)
            SELECT id, 1, @Item, (SELECT id FROM bc_tax_code WHERE tax_code = 'NONE'), 's', 's' FROM po
            """,
            new { Item = used }, uow.Transaction);
        var row = (await repository.FindAsync(unused, forUpdate: false, db.Company.CompanyId, uow.Transaction, None))!;

        (await repository.IsInUseAsync(used, db.Company.CompanyId, uow.Transaction, None)).Should().BeTrue();
        (await repository.IsInUseAsync(unused, db.Company.CompanyId, uow.Transaction, None)).Should().BeFalse();
        (await repository.DeleteAsync(unused, row.UpdatedAt.AddSeconds(-1), db.Company.CompanyId, uow.Transaction, None)).Should().BeFalse();
        (await repository.DeleteAsync(unused, row.UpdatedAt, db.Company.CompanyId, uow.Transaction, None)).Should().BeTrue();
        (await repository.FindAsync(unused, forUpdate: false, db.Company.CompanyId, uow.Transaction, None)).Should().BeNull();
    }

    [DatabaseFact, Trait("Id", "MM-UT-363"), Trait("Rule", "MM-BR-363")]
    public async Task Insert_GivesTheItemItsSystemLotStar_WhichNeitherKeepsItInUseNorBlocksADelete()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var repository = db.Get<IItemRepository>();
        var id = await repository.InsertAsync(Item.Create("IT-STAR", Fields), "kim", db.Company.CompanyId, uow.Transaction, None);

        (await uow.Transaction.Connection!.QueryAsync<string>(
            "SELECT lot_no FROM mm_lot WHERE item_id = @Id", new { Id = id }, uow.Transaction)).Should().Equal("*");
        (await repository.IsInUseAsync(id, db.Company.CompanyId, uow.Transaction, None)).Should().BeFalse();
        var row = (await repository.FindAsync(id, forUpdate: false, db.Company.CompanyId, uow.Transaction, None))!;
        (await repository.DeleteAsync(id, row.UpdatedAt.AddSeconds(-1), db.Company.CompanyId, uow.Transaction, None)).Should().BeFalse();
        (await uow.Transaction.Connection!.ExecuteScalarAsync<long>(
            "SELECT count(*) FROM mm_lot WHERE item_id = @Id", new { Id = id }, uow.Transaction)).Should().Be(1, "a stale delete keeps the lot too");
        (await repository.DeleteAsync(id, row.UpdatedAt, db.Company.CompanyId, uow.Transaction, None)).Should().BeTrue();
        (await uow.Transaction.Connection!.ExecuteScalarAsync<long>(
            "SELECT count(*) FROM mm_lot WHERE item_id = @Id", new { Id = id }, uow.Transaction)).Should().Be(0);
    }

    [DatabaseFact, Trait("Id", "BC-UC-010-T01"), Trait("Id", "BC-UC-010-T03"), Trait("Id", "BC-UC-022-T02"), Trait("Id", "BC-UC-022-T04"), Trait("Id", "MM-UT-820"), Trait("Id", "MM-UT-822"), Trait("Id", "MM-UT-823"), Trait("Id", "SD-UT-607")]
    public async Task Image_ReplacedWhole_FallsBackToTheItemGroupInPlatingThenCodeOrder_AndKeepsUpdatedAt()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var repository = db.Get<IItemRepository>();
        byte[] large = [0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3, 4, 5, 6];
        byte[] small = [0xFF, 0xD8, 0xFF, 0xDB];
        byte[] other = [0xFF, 0xD8, 0xFF, 0xE1, 7];
        // Plating other than R puts the item in the group of its code without the last letter (MM-BR-808)
        var cover = await repository.InsertAsync(Item.Create("IMGG", Fields), "kim", db.Company.CompanyId, uow.Transaction, None);
        await repository.InsertAsync(Item.Restore(0, "IMGGX", Fields, "X", 1m, 0, 0), "kim", db.Company.CompanyId, uow.Transaction, None);
        await repository.InsertAsync(Item.Restore(0, "IMGGA", Fields, "A", 1m, 0, 0), "kim", db.Company.CompanyId, uow.Transaction, None);
        var before = (await repository.FindAsync(cover, forUpdate: false, db.Company.CompanyId, uow.Transaction, None))!;

        await repository.SaveImageAsync("IMGG", large, db.Company.CompanyId, uow.Transaction, None);
        await repository.SaveImageAsync("IMGG", small, db.Company.CompanyId, uow.Transaction, None);
        await repository.SaveImageAsync("IMGGA", other, db.Company.CompanyId, uow.Transaction, None);
        var own = await repository.FindImageAsync("IMGG", db.Company.CompanyId, uow.Transaction, None);
        var fromCover = await repository.FindImageAsync("IMGGX", db.Company.CompanyId, uow.Transaction, None);
        // The legacy Clear left an empty image, which counts as none
        await uow.Transaction.Connection!.ExecuteAsync("UPDATE bc_item SET img = ''::bytea WHERE item_cd = 'IMGG'", transaction: uow.Transaction);
        var fromNextByCode = await repository.FindImageAsync("IMGGX", db.Company.CompanyId, uow.Transaction, None);
        var coverFromMember = await repository.FindImageAsync("IMGG", db.Company.CompanyId, uow.Transaction, None);
        await repository.SaveImageAsync("IMGGA", null, db.Company.CompanyId, uow.Transaction, None);
        var none = await repository.FindImageAsync("IMGGX", db.Company.CompanyId, uow.Transaction, None);
        var after = (await repository.FindAsync(cover, forUpdate: false, db.Company.CompanyId, uow.Transaction, None))!;

        own.Should().Equal(small);
        fromCover.Should().Equal(small);
        fromNextByCode.Should().Equal(other);
        coverFromMember.Should().Equal(other);
        none.Should().BeNull();
        after.UpdatedAt.Should().Be(before.UpdatedAt);
        (await repository.SaveImageAsync("IMG-NONE", small, db.Company.CompanyId, uow.Transaction, None)).Should().BeFalse();
        (await repository.FindImageAsync("IMG-NONE", db.Company.CompanyId, uow.Transaction, None)).Should().BeNull();
    }

    [DatabaseFact, Trait("Id", "BC-UC-011-T01"), Trait("Id", "MM-UT-815")]
    public async Task ListForBarcode_ItemClassAndValidFlag_InOrdinalItemCodeOrder()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var repository = db.Get<IItemRepository>();
        var barcodeFields = Fields with { ItemClass = "ZZBC1" };
        await repository.InsertAsync(Item.Create("ZBC2", barcodeFields), "kim", db.Company.CompanyId, uow.Transaction, None);
        await repository.InsertAsync(Item.Create("ZBC10", barcodeFields with { UpcCode = "9100000001" }), "kim", db.Company.CompanyId, uow.Transaction, None);
        await repository.InsertAsync(Item.Create("ZBC-1", barcodeFields), "kim", db.Company.CompanyId, uow.Transaction, None);
        await repository.InsertAsync(Item.Create("ZBC3", barcodeFields with { ValidFlag = "N" }), "kim", db.Company.CompanyId, uow.Transaction, None);
        await repository.InsertAsync(Item.Create("ZBC4", Fields with { ItemClass = "ZZBC2" }), "kim", db.Company.CompanyId, uow.Transaction, None);

        var inUse = await repository.ListForBarcodeAsync("ZZBC1", "Y", forUpdate: true, db.Company.CompanyId, uow.Transaction, None);
        var all = await repository.ListForBarcodeAsync("ZZBC1", null, forUpdate: false, db.Company.CompanyId, uow.Transaction, None);

        inUse.Select(r => r.ItemCd).Should().Equal("ZBC-1", "ZBC10", "ZBC2");
        inUse[1].Should().BeEquivalentTo(new { ItemName = "HEX BOLT", SoUsdPrc = 4m, UpcCode = "9100000001" });
        all.Select(r => r.ItemCd).Should().Equal("ZBC-1", "ZBC10", "ZBC2", "ZBC3");
    }

    [DatabaseFact, Trait("Id", "BC-UC-011-T02"), Trait("Id", "MM-UT-817")]
    public async Task SaveBarcodes_MovesBarcodesBetweenTheGivenItems_AndOwnersSkipTheExceptedItems()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var repository = db.Get<IItemRepository>();
        var a = await repository.InsertAsync(Item.Create("ZBCA", Fields with { UpcCode = "9200000001" }), "kim", db.Company.CompanyId, uow.Transaction, None);
        var b = await repository.InsertAsync(Item.Create("ZBCB", Fields with { UpcCode = "9200000002" }), "kim", db.Company.CompanyId, uow.Transaction, None);

        await repository.SaveBarcodesAsync([(a, "9200000002"), (b, "9200000001")], "lee", db.Company.CompanyId, uow.Transaction, None);

        (await repository.FindAsync(a, forUpdate: false, db.Company.CompanyId, uow.Transaction, None))!.UpcCode.Should().Be("9200000002");
        (await repository.FindAsync(b, forUpdate: false, db.Company.CompanyId, uow.Transaction, None))!.UpcCode.Should().Be("9200000001");
        (await repository.FindBarcodeOwnersAsync(["9200000001", "9200000002", "9200000003"], [a], db.Company.CompanyId, uow.Transaction, None))
            .Should().Equal(new ItemBarcodeOwner("9200000001", "ZBCB"));
        (await repository.FindBarcodeOwnersAsync(["9200000001"], [a, b], db.Company.CompanyId, uow.Transaction, None)).Should().BeEmpty();
    }

    [DatabaseFact, Trait("Id", "BC-UC-011-T05"), Trait("Id", "MM-UT-818")]
    public async Task SaveBarcodes_OneBarcodeTakenByAnotherItem_ChangesNothing()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var repository = db.Get<IItemRepository>();
        var a = await repository.InsertAsync(Item.Create("ZBCC", Fields with { UpcCode = "9300000001" }), "kim", db.Company.CompanyId, uow.Transaction, None);
        var b = await repository.InsertAsync(Item.Create("ZBCD", Fields), "kim", db.Company.CompanyId, uow.Transaction, None);
        await repository.InsertAsync(Item.Create("ZBCE", Fields with { UpcCode = "9300000003" }), "kim", db.Company.CompanyId, uow.Transaction, None);
        await uow.Transaction.Connection!.ExecuteAsync("SAVEPOINT barcodes", transaction: uow.Transaction);

        var save = () => repository.SaveBarcodesAsync([(a, "9300000002"), (b, "9300000003")], "lee", db.Company.CompanyId, uow.Transaction, None);

        (await save.Should().ThrowAsync<Npgsql.PostgresException>()).Which.ConstraintName.Should().Be("ux_bc_item_company_id_upc_code");
        await uow.Transaction.Connection!.ExecuteAsync("ROLLBACK TO SAVEPOINT barcodes", transaction: uow.Transaction);
        (await repository.FindAsync(a, forUpdate: false, db.Company.CompanyId, uow.Transaction, None))!.UpcCode.Should().Be("9300000001");
        (await repository.FindAsync(b, forUpdate: false, db.Company.CompanyId, uow.Transaction, None))!.UpcCode.Should().BeNull();
    }
}
