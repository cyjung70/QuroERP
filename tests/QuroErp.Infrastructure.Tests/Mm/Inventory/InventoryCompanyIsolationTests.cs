using System.Data;
using Dapper;
using FluentAssertions;
using QuroErp.Application.Common.Auth;
using QuroErp.Application.Common.Codes;
using QuroErp.Application.Common.DocumentNumbers;
using QuroErp.Application.Common.Persistence;
using QuroErp.Application.Mm.Inventory;
using QuroErp.Application.Mm.Lots;
using QuroErp.Domain.Common;
using QuroErp.Domain.Mm.Inventory;
using QuroErp.Infrastructure.Tests.Common.Auth;
using QuroErp.Infrastructure.Tests.Common.Persistence;

namespace QuroErp.Infrastructure.Tests.Mm.Inventory;

/// <summary>
/// Two companies in one database: stock, cost, Lot balances, the reconciliation and codes of one company never show in the
/// other, and a movement cannot use the other company's warehouse or Location (TASK-CORE-091, database.md "회사 키"). Item and
/// warehouse codes stay unique across companies until TASK-CORE-095/096, so the second company uses its own codes. Every test
/// rolls back.
/// </summary>
[Collection(AuthSchemaDefinition.Name)]
public class InventoryCompanyIsolationTests(AuthSchemaFixture db)
{
    private static readonly DateOnly Day = new(2026, 10, 10);
    private static readonly CancellationToken None = CancellationToken.None;

    [DatabaseFact, Trait("Id", "CORE-091-IT-01")]
    public async Task StockAndCost_StayWithTheirCompany_AndEachReconciliationSeesOnlyItsOwnKeys()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var (a, b) = await TwoCompaniesAsync(tx);

        await Service(a.Company).PostAsync([new StockMovementRequest("GR", Day, a.Item, a.Warehouse, 4, Price: 2.5m)], "kim", tx, None);
        await Service(b.Company).PostAsync([new StockMovementRequest("GR", Day, b.Item, b.Warehouse, 10, Price: 7m)], "lee", tx, None);

        var movements = await tx.Connection!.QueryAsync<(long CompanyId, long ItemId, decimal Amount)>(
            "SELECT company_id, item_id, amount FROM mm_goods_movement WHERE item_id IN (@A, @B) ORDER BY company_id",
            new { A = a.Item, B = b.Item }, tx);
        var onHand = await tx.Connection!.QueryAsync<(long CompanyId, long ItemId, decimal Qty)>(
            "SELECT company_id, item_id, onhand_qty FROM mm_onhand WHERE item_id IN (@A, @B) ORDER BY company_id",
            new { A = a.Item, B = b.Item }, tx);
        var costs = await tx.Connection!.QueryAsync<(long Id, decimal MvgCost)>(
            "SELECT id, mvg_cost FROM bc_item WHERE id IN (@A, @B) ORDER BY company_id", new { A = a.Item, B = b.Item }, tx);
        var lots = db.Get<ILotRepository>();

        movements.Should().Equal((a.Company, a.Item, 10m), (b.Company, b.Item, 70m));
        onHand.Should().Equal((a.Company, a.Item, 4m), (b.Company, b.Item, 10m));
        costs.Should().Equal((a.Item, 2.5m), (b.Item, 7m));
        (await lots.FindBalancesAsync(a.Item, a.Warehouse, Day, false, a.Company, tx, None)).Sum(x => x.Qty).Should().Be(4);
        (await lots.FindBalancesAsync(a.Item, a.Warehouse, Day, false, b.Company, tx, None)).Should().BeEmpty("the Lot search of B does not see A's stock");
        await tx.Connection!.ExecuteAsync("UPDATE mm_onhand SET onhand_qty = onhand_qty + 1 WHERE item_id = @B", new { B = b.Item }, tx);
        (await lots.FindOnHandMismatchesAsync(a.Company, tx, None)).Should().NotContain(m => m.ItemId == b.Item);
        (await lots.FindOnHandMismatchesAsync(b.Company, tx, None)).Should().Contain(m => m.ItemId == b.Item);
    }

    [DatabaseTheory, Trait("Id", "CORE-091-IT-02")]
    [InlineData("Item")]
    [InlineData("Warehouse")]
    [InlineData("Location")]
    public async Task Movement_WithTheOtherCompanysReference_IsRefusedAndWritesNothing(string reference)
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var (a, b) = await TwoCompaniesAsync(tx);
        await Service(b.Company).PostAsync([new StockMovementRequest("GR", Day, b.Item, b.Warehouse, 1, Price: 1)], "lee", tx, None);
        var bLocation = await tx.Connection!.QuerySingleAsync<long>(
            "SELECT id FROM bc_location WHERE warehouse_id = @Warehouse AND location_code = '*'", new { b.Warehouse }, tx);
        var request = reference switch
        {
            "Item" => new StockMovementRequest("GR", Day, b.Item, a.Warehouse, 1, Price: 1),
            "Warehouse" => new StockMovementRequest("GR", Day, a.Item, b.Warehouse, 1, Price: 1),
            _ => new StockMovementRequest("GR", Day, a.Item, a.Warehouse, 1, Price: 1, LocationId: bLocation),
        };

        var act = () => Service(a.Company).PostAsync([request], "kim", tx, None);

        if (reference == "Location")
        {
            // Another company's Location is not a Location of the warehouse: the usual unknown-Location error
            (await act.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be(StockKeyRules.LocationCode);
        }
        else
        {
            await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("*not exist*");
        }
        (await tx.Connection!.ExecuteScalarAsync<int>(
            "SELECT count(*)::int FROM mm_goods_movement WHERE company_id = @Company AND item_id IN (@A, @B)",
            new { a.Company, A = a.Item, B = b.Item }, tx)).Should().Be(0);
    }

    [DatabaseFact, Trait("Id", "CORE-091-IT-03")]
    public async Task Codes_AreReadInTheSignedInCompanyOnly()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var (a, b) = await TwoCompaniesAsync(tx);
        await tx.Connection!.ExecuteAsync(
            """
            WITH m AS (INSERT INTO sys_code_major (company_id, major_code, created_by, updated_by) VALUES (@Company, 'ISO_B', 't', 't') RETURNING id)
            INSERT INTO sys_code_minor (company_id, major_id, minor_code, sort_order, created_by, updated_by)
            SELECT @Company, id, 'X', 10, 't', 't' FROM m
            """, new { b.Company }, tx);
        var codes = db.Get<ICodeRepository>();

        (await codes.FindActiveMinorsAsync("ISO_B", b.Company, tx, None))!.Select(m => m.MinorCode).Should().Equal("X");
        (await codes.FindActiveMinorsAsync("ISO_B", a.Company, tx, None)).Should().BeNull();
        (await codes.ExistsActiveAsync("ISO_B", "X", a.Company, tx, None)).Should().BeFalse();
        (await codes.FindActiveMinorsAsync("VALID_FLAG", a.Company, tx, None)).Should().NotBeNull();
        (await codes.FindActiveMinorsAsync("VALID_FLAG", b.Company, tx, None)).Should().BeNull("B has not got the seed codes");
    }

    [DatabaseFact, Trait("Id", "CORE-091-IT-04"), Trait("Rule", "MM-BR-003"), Trait("Rule", "SD-BR-906")]
    public async Task InventorySettingAndExchangeRates_ArePerCompany()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var (a, b) = await TwoCompaniesAsync(tx);
        var settings = db.Get<IInventorySettingRepository>();
        await tx.Connection!.ExecuteAsync(
            """
            INSERT INTO bc_exchange_rate (company_id, rate_dt, currency_code, rate, created_by, updated_by)
            VALUES (@A, DATE '2026-10-10', 'KRW', 0.00075, 't', 't'), (@B, DATE '2026-10-10', 'KRW', 0.00074, 't', 't')
            """, new { A = a.Company, B = b.Company }, tx);
        var twice = () => tx.Connection!.ExecuteAsync(
            """
            INSERT INTO bc_exchange_rate (company_id, rate_dt, currency_code, rate, created_by, updated_by)
            VALUES (@B, DATE '2026-10-10', 'KRW', 1, 't', 't');
            SET CONSTRAINTS ALL IMMEDIATE;
            """, new { B = b.Company }, tx);

        (await settings.GetAsync(a.Company, tx, None))!.NegativeStockMode.Should().Be("DENY");
        (await settings.GetAsync(b.Company, tx, None))!.NegativeStockMode.Should().Be("ALLOW_IN_MONTH");
        (await twice.Should().ThrowAsync<Npgsql.PostgresException>()).Which.ConstraintName
            .Should().Be("uq_bc_exchange_rate_company_id_rate_dt_currency_code");
    }

    private InventoryService Service(long company) => new(
        db.Get<IInventoryRepository>(),
        db.Get<IInventorySettingRepository>(),
        db.Get<ISetComponentRepository>(),
        new DocumentNumberService(db.Get<IDocumentNumberRepository>(), new FixedCompany(company)),
        db.Get<ICompanyReferenceRepository>(),
        new FixedCompany(company));

    /// <summary>Company A is the first company with the default warehouse; company B is new, with its own business place, warehouse and inventory setting.</summary>
    private async Task<(Side A, Side B)> TwoCompaniesAsync(IDbTransaction tx)
    {
        var connection = tx.Connection!;
        var a = db.Company.CompanyId;
        var b = await connection.QuerySingleAsync<long>(
            """
            INSERT INTO bc_company (company_code, name, country_code, base_currency_code, default_lang_code, time_zone, created_by, updated_by)
            VALUES ('ISO-B', 'Isolation B', 'KR', 'KRW', 'ko', 'Asia/Seoul', 't', 't') RETURNING id
            """, transaction: tx);
        await connection.ExecuteAsync(
            "INSERT INTO mm_inventory_setting (company_id, negative_stock_mode, created_by, updated_by) VALUES (@b, 'ALLOW_IN_MONTH', 't', 't')",
            new { b }, tx);
        var bPlace = await connection.QuerySingleAsync<long>(
            """
            INSERT INTO bc_business_place (company_id, business_place_code, business_place_name, created_by, updated_by)
            VALUES (@b, 'ISO-B', 'Isolation B', 't', 't') RETURNING id
            """, new { b }, tx);
        var bWarehouse = await connection.QuerySingleAsync<long>(
            """
            INSERT INTO bc_warehouse (company_id, warehouse_code, warehouse_name, business_place_id, created_by, updated_by)
            VALUES (@b, 'ISO-B', 'Isolation B', @bPlace, 't', 't') RETURNING id
            """, new { b, bPlace }, tx);
        var aWarehouse = await connection.QuerySingleAsync<long>(
            "SELECT id FROM bc_warehouse WHERE is_default AND company_id = @a", new { a }, tx);
        return (new(a, await InsertItemAsync(tx, a), aWarehouse), new(b, await InsertItemAsync(tx, b), bWarehouse));
    }

    // item_cd is unique across companies until TASK-CORE-095, so each item has its own code
    private static async Task<long> InsertItemAsync(IDbTransaction tx, long company)
    {
        var id = await tx.Connection!.QuerySingleAsync<long>(
            """
            INSERT INTO bc_item (company_id, item_cd, type, created_by, updated_by)
            VALUES (@company, gen_random_uuid()::text, 'INVENTORY', 't', 't') RETURNING id
            """, new { company }, tx);
        await tx.Connection!.ExecuteAsync("UPDATE bc_item SET item_cd = 'ISO-' || id WHERE id = @id", new { id }, tx);
        return id;
    }

    private sealed record Side(long Company, long Item, long Warehouse);

    private sealed class FixedCompany(long companyId) : ICompanyContext
    {
        public long CompanyId { get; } = companyId;
    }
}
