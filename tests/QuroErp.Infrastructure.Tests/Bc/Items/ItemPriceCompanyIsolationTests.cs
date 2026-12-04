using System.Data;
using Dapper;
using FluentAssertions;
using Npgsql;
using QuroErp.Application.Bc.Items;
using QuroErp.Application.Bc.PurchasePrices;
using QuroErp.Application.Bc.SalesPrices;
using QuroErp.Application.Bc.SetItems;
using QuroErp.Application.Common.Persistence;
using QuroErp.Domain.Bc.Items;
using QuroErp.Infrastructure.Tests.Common.Auth;
using QuroErp.Infrastructure.Tests.Common.Persistence;

namespace QuroErp.Infrastructure.Tests.Bc.Items;

/// <summary>
/// Two companies in one database: each has its own items, barcodes, system lots, alternate item groups, prices and set
/// components, the same codes may be used in both, and neither reads or changes the other's rows (TASK-CORE-095, item.md,
/// item-barcode.md, alternate-item.md, set-item.md, sales-price.md, purchase-price.md, database.md "회사 키"). Every test rolls back.
/// </summary>
[Collection(AuthSchemaDefinition.Name)]
public class ItemPriceCompanyIsolationTests(AuthSchemaFixture db)
{
    private const string Code = "ISO-ITEM";
    private const string Barcode = "9900000001";

    private static readonly CancellationToken None = CancellationToken.None;

    // A class of its own, so the barcode list holds only this test's items
    private static readonly ItemFields Fields = new(
        "HEX BOLT", "M8", null, "INVENTORY", "EA", "ISOCL", "Y", 2.5m, 4m, Barcode, "A-1", 10, null, null, null, null, null, null, false,
        "EXEMPT");

    [DatabaseFact, Trait("Id", "CORE-095-IT-01"), Trait("Rule", "MM-BR-363"), Trait("Rule", "MM-BR-817")]
    public async Task BothCompanies_UseTheSameCodeAndBarcode_EachWithItsOwnSystemLot_ButNotTwiceInOneCompany()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var (us, kr) = await TwoCompaniesAsync(tx);
        var items = db.Get<IItemRepository>();

        var usItem = await items.InsertAsync(Item.Create(Code, Fields), "t", us, tx, None);
        var krItem = await items.InsertAsync(Item.Create(Code, Fields), "t", kr, tx, None);

        usItem.Should().NotBe(krItem);
        (await items.CodeExistsAsync(Code, kr, tx, None)).Should().BeTrue();
        (await tx.Connection!.QueryAsync<string>(
            "SELECT concat_ws(' ', item_id, company_id) FROM mm_lot WHERE item_id IN (@usItem, @krItem) AND lot_no = '*' ORDER BY item_id",
            new { usItem, krItem }, tx)).Should().Equal($"{usItem} {us}", $"{krItem} {kr}");

        (await RefusedAsync(tx, () => items.InsertAsync(Item.Create(Code, Fields with { UpcCode = null }), "t", kr, tx, None)))
            .Should().Be("uq_bc_item_company_id_item_cd");
        (await RefusedAsync(tx, () => items.InsertAsync(Item.Create("ISO-OTHER", Fields), "t", kr, tx, None)))
            .Should().Be("ux_bc_item_company_id_upc_code");
    }

    [DatabaseFact, Trait("Id", "CORE-095-IT-02")]
    public async Task OneCompany_CannotReadChangeOrDeleteTheOthersItems()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var (us, kr) = await TwoCompaniesAsync(tx);
        var items = db.Get<IItemRepository>();
        var usItem = await items.InsertAsync(Item.Create(Code, Fields), "t", us, tx, None);
        var krItem = await items.InsertAsync(Item.Create(Code, Fields), "t", kr, tx, None);
        var usRow = (await items.FindAsync(usItem, false, us, tx, None))!;
        var image = new byte[] { 1, 2, 3 };
        await items.SaveImageAsync(Code, image, us, tx, None);

        (await items.FindAsync(usItem, false, kr, tx, None)).Should().BeNull();
        (await items.FindAdjacentAsync(usItem, true, kr, tx, None)).Should().BeNull();
        (await items.SearchAsync(new ItemSearch(Code, null, null, null, 0, 10), kr, tx, None)).Items.Select(i => i.Id).Should().Equal(krItem);
        (await items.FindImageAsync(Code, kr, tx, None)).Should().BeNull();
        (await items.FindImageAsync(Code, us, tx, None)).Should().Equal(image);
        (await items.ListForBarcodeAsync("ISOCL", null, false, kr, tx, None)).Select(r => r.Id).Should().Equal(krItem);
        (await items.FindBarcodeOwnersAsync([Barcode], [], kr, tx, None)).Should().ContainSingle();

        var changed = Item.Restore(usItem, Code, Fields with { ItemName = "CHANGED" }, usRow.Plating, usRow.MvgCost!.Value, 0, 0);
        (await items.UpdateAsync(changed, usRow.UpdatedAt, "t", kr, tx, None)).Should().BeFalse();
        await items.SaveBarcodesAsync([(usItem, "9900000002")], "t", kr, tx, None);
        (await items.DeleteAsync(usItem, usRow.UpdatedAt, kr, tx, None)).Should().BeFalse();

        var after = (await items.FindAsync(usItem, false, us, tx, None))!;
        (after.ItemName, after.UpcCode, after.UpdatedAt).Should().Be((usRow.ItemName, Barcode, usRow.UpdatedAt));
    }

    [DatabaseFact, Trait("Id", "CORE-095-IT-03"), Trait("Rule", "MM-BR-810")]
    public async Task BothCompanies_UseTheSameAlternateGroupCode_AndOnlyTheirOwnItemsJoin()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var (us, kr) = await TwoCompaniesAsync(tx);
        var items = db.Get<IItemRepository>();
        var groups = db.Get<IAlternateItemGroupRepository>();
        var alternates = db.Get<IAlternateItemRepository>();
        var usItem = await items.InsertAsync(Item.Create(Code, Fields), "t", us, tx, None);
        var krItem = await items.InsertAsync(Item.Create(Code, Fields), "t", kr, tx, None);

        await groups.InsertAsync([new("ISO-ALT", "Bolts")], "ISOCL", "t", us, tx, None);
        await groups.InsertAsync([new("ISO-ALT", "Bolts")], "ISOCL", "t", kr, tx, None);
        var usGroup = (await alternates.FindGroupByCodeAsync("ISO-ALT", us, tx, None))!.Id;
        var krGroup = (await alternates.FindGroupByCodeAsync("ISO-ALT", kr, tx, None))!.Id;

        usGroup.Should().NotBe(krGroup);
        (await groups.SearchAsync("ISOCL", null, 50, kr, tx, None)).Select(g => g.Id).Should().Equal(krGroup);
        (await alternates.FindGroupAsync(usGroup, false, kr, tx, None)).Should().BeNull();
        (await alternates.FindCandidatesAsync([Code], kr, tx, None)).Select(c => c.Id).Should().Equal(krItem);

        await alternates.SaveAsync(krGroup, [usItem, krItem], [], "t", kr, tx, None);
        await groups.DeleteAsync([usGroup], kr, tx, None);

        (await alternates.FindMembersAsync(krGroup, kr, tx, None)).Select(m => m.Id).Should().Equal(krItem);
        (await alternates.FindMembersAsync(krGroup, us, tx, None)).Should().BeEmpty();
        (await alternates.FindGroupAsync(usGroup, false, us, tx, None)).Should().NotBeNull();
        (await tx.Connection!.ExecuteScalarAsync<long?>(
            "SELECT alternate_item_group_id FROM bc_item WHERE id = @usItem", new { usItem }, tx)).Should().BeNull();
    }

    [DatabaseFact, Trait("Id", "CORE-095-IT-04")]
    public async Task PricesAndSetComponents_UseOnlyTheCompanysItems_AndStayWithIt()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var (us, kr) = await TwoCompaniesAsync(tx);
        var items = db.Get<IItemRepository>();
        var sales = db.Get<ISalesPriceRepository>();
        var purchases = db.Get<IPurchasePriceRepository>();
        var sets = db.Get<ISetItemRepository>();
        var usItem = await items.InsertAsync(Item.Create(Code, Fields), "t", us, tx, None);
        var usPart = await items.InsertAsync(Item.Create("ISO-PART", Fields with { UpcCode = null }), "t", us, tx, None);
        var krItem = await items.InsertAsync(Item.Create(Code, Fields), "t", kr, tx, None);

        (await sales.FindItemsAsync([Code], kr, tx, None)).Select(i => i.Id).Should().Equal(krItem);
        (await purchases.FindItemsAsync([Code], kr, tx, None)).Select(i => i.Id).Should().Equal(krItem);
        (await sets.FindItemAsync(Code, false, kr, tx, None))!.Id.Should().Be(krItem);
        (await sets.FindItemsAsync(["ISO-PART"], kr, tx, None)).Should().BeEmpty();

        await sales.InsertAsync("ISO-L", new SalesPriceWrite(null, usItem, 10m), "t", us, tx, None);
        await purchases.InsertAsync("ISO-G", new PurchasePriceWrite(null, usItem, 5m), "t", us, tx, None);
        await sets.InsertAsync(usItem, 1, usPart, 2m, "t", us, tx, None);
        var sale = (await sales.FindByLevelAsync("ISO-L", us, tx, None)).Single();
        var purchase = (await purchases.FindByGroupAsync("ISO-G", us, tx, None)).Single();
        var component = (await sets.FindComponentsAsync(usItem, us, tx, None)).Single();

        (await sales.FindByLevelAsync("ISO-L", kr, tx, None)).Should().BeEmpty();
        (await purchases.FindByGroupAsync("ISO-G", kr, tx, None)).Should().BeEmpty();
        (await sets.FindComponentsAsync(usItem, kr, tx, None)).Should().BeEmpty();
        (await sales.UpdateAsync(new SalesPriceWrite(sale.Id, usItem, 99m), sale.UpdatedAt, "t", kr, tx, None)).Should().BeFalse();
        (await purchases.UpdateAsync(new PurchasePriceWrite(purchase.Id, usItem, 99m), purchase.UpdatedAt, "t", kr, tx, None)).Should().BeFalse();
        (await sets.UpdateAsync(component.Id, usPart, 9m, component.UpdatedAt, "t", kr, tx, None)).Should().BeFalse();
        (await sales.DeleteAsync(sale.Id, sale.UpdatedAt, kr, tx, None)).Should().BeFalse();
        (await purchases.DeleteAsync(purchase.Id, purchase.UpdatedAt, kr, tx, None)).Should().BeFalse();
        (await sets.DeleteAsync(component.Id, component.UpdatedAt, kr, tx, None)).Should().BeFalse();
        (await items.IsInUseAsync(usItem, kr, tx, None)).Should().BeFalse();
        (await items.IsInUseAsync(usItem, us, tx, None)).Should().BeTrue();
        (await items.IsTypeLockedAsync(usItem, us, tx, None)).Should().BeTrue();
        (await items.IsTypeLockedAsync(usItem, kr, tx, None)).Should().BeFalse();
    }

    // The fixture company and a second one; the transaction rolls both back
    private async Task<(long Us, long Kr)> TwoCompaniesAsync(IDbTransaction tx)
    {
        var kr = await tx.Connection!.QuerySingleAsync<long>(
            """
            INSERT INTO bc_company (company_code, name, country_code, base_currency_code, default_lang_code, time_zone, tax_calc_mode,
                                    created_by, updated_by)
            VALUES ('ISO-KR', 'Isolation KR', 'KR', 'KRW', 'ko', 'Asia/Seoul', 'LINE', 't', 't') RETURNING id
            """,
            transaction: tx);
        return (db.Company.CompanyId, kr);
    }

    // Runs a write that a unique key refuses inside a savepoint, so the test transaction goes on
    private static async Task<string?> RefusedAsync(IDbTransaction tx, Func<Task> write)
    {
        await tx.Connection!.ExecuteAsync("SAVEPOINT refused", transaction: tx);
        try
        {
            await write();
            return null;
        }
        catch (PostgresException e)
        {
            return e.ConstraintName;
        }
        finally
        {
            await tx.Connection!.ExecuteAsync("ROLLBACK TO SAVEPOINT refused", transaction: tx);
        }
    }
}
