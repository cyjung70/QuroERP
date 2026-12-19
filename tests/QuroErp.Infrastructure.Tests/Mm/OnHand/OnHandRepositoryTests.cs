using System.Data;
using Dapper;
using FluentAssertions;
using QuroErp.Application.Common.Persistence;
using QuroErp.Application.Mm.OnHand;
using QuroErp.Infrastructure.Tests.Common.Auth;
using QuroErp.Infrastructure.Tests.Common.Persistence;

namespace QuroErp.Infrastructure.Tests.Mm.OnHand;

/// <summary>
/// On-hand search on real PostgreSQL (TASK-CORE-142). Each test makes its own items and writes mm_onhand keys directly in one
/// transaction that is rolled back.
/// </summary>
[Collection(AuthSchemaDefinition.Name)]
public class OnHandRepositoryTests(AuthSchemaFixture db)
{
    private static readonly CancellationToken None = CancellationToken.None;

    private IOnHandRepository Repository => db.Get<IOnHandRepository>();

    [DatabaseFact, Trait("Id", "CORE-142-IT-06")]
    public async Task Keys_AreThoseNotZero_ByItemWarehouseLocationAndLot_WithTheirColumns()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var f = await FixtureAsync(tx);

        var (bolt, boltTotal) = await Repository.SearchAsync(f.Bolt, null, 0, 50, db.Company.CompanyId, tx, None);
        var (milk, _) = await Repository.SearchAsync(f.Milk, f.Main, 0, 50, db.Company.CompanyId, tx, None);
        var (page, pageTotal) = await Repository.SearchAsync(f.Milk, null, 1, 1, db.Company.CompanyId, tx, None);

        boltTotal.Should().Be(2);
        bolt.Select(r => (r.ItemCd, r.Unit, r.WarehouseId, r.LocationCode, r.LotNo, r.OnHandQty)).Should().BeEquivalentTo(new[]
        {
            (f.Key + "B", (string?)"EA", f.Main, "*", "*", 12m),
            (f.Key + "B", (string?)"EA", f.Consign, "*", "*", -1m),
        });
        milk.Select(r => (r.LotNo, r.ExpiryDt, r.OnHandQty)).Should().Equal(
            ("L1", (DateOnly?)new DateOnly(2027, 2, 1), 5m), ("L2", (DateOnly?)null, 3m));
        pageTotal.Should().Be(2);
        page.Select(r => r.LotNo).Should().Equal("L2");
    }

    [DatabaseFact, Trait("Id", "CORE-142-IT-07")]
    public async Task AnotherCompany_ReadsNoneOfTheKeys()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var f = await FixtureAsync(tx);
        var other = await tx.Connection!.QuerySingleAsync<long>(
            """
            INSERT INTO bc_company (company_code, name, country_code, base_currency_code, default_lang_code, time_zone, tax_calc_mode,
                                    created_by, updated_by)
            VALUES ('OH-KR', 'On hand KR', 'KR', 'KRW', 'ko', 'Asia/Seoul', 'LINE', 't', 't') RETURNING id
            """,
            transaction: tx);

        var (rows, total) = await Repository.SearchAsync(f.Bolt, null, 0, 50, other, tx, None);

        rows.Should().BeEmpty();
        total.Should().Be(0);
    }

    private sealed record Fixture(string Key, long Main, long Consign, long Bolt, long Milk);

    // BOLT: 12 in the default warehouse, -1 in CONSIGN and 0 on a second key. MILK: Lot L1 (expiry 2027-02-01) 5 and L2 3 in the default warehouse
    private async Task<Fixture> FixtureAsync(IDbTransaction tx)
    {
        var key = "OH" + Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        var company = db.Company.CompanyId;
        var (main, consign) = await tx.Connection!.QuerySingleAsync<(long, long)>(
            """
            SELECT (SELECT id FROM bc_warehouse WHERE is_default AND company_id = @company),
                   (SELECT id FROM bc_warehouse WHERE warehouse_code = 'CONSIGN' AND company_id = @company)
            """,
            new { company }, tx);
        var bolt = await ItemAsync(tx, key + "B", company);
        var milk = await ItemAsync(tx, key + "M", company);
        await tx.Connection!.ExecuteAsync(StarKeys.Ensure("@Main, @Consign", "@Bolt, @Milk"), new { Main = main, Consign = consign, Bolt = bolt, Milk = milk }, tx);
        await tx.Connection!.ExecuteAsync(
            $"""
            INSERT INTO mm_lot (company_id, item_id, lot_no, expiry_dt, created_by, updated_by)
            VALUES (@company, @Milk, 'L1', DATE '2027-02-01', 't', 't'), (@company, @Milk, 'L2', NULL, 't', 't');
            INSERT INTO bc_location (company_id, warehouse_id, location_code, created_by, updated_by)
            VALUES (@company, @Main, @Loc, 't', 't');
            INSERT INTO mm_onhand (company_id, item_id, warehouse_id, location_id, lot_id, onhand_qty, created_by, updated_by)
            VALUES (@company, @Bolt, @Main, {StarKeys.Location("@Main")}, {StarKeys.Lot("@Bolt")}, 12, 't', 't'),
                   (@company, @Bolt, @Consign, {StarKeys.Location("@Consign")}, {StarKeys.Lot("@Bolt")}, -1, 't', 't'),
                   (@company, @Bolt, @Main, (SELECT id FROM bc_location WHERE warehouse_id = @Main AND location_code = @Loc),
                    {StarKeys.Lot("@Bolt")}, 0, 't', 't'),
                   (@company, @Milk, @Main, {StarKeys.Location("@Main")},
                    (SELECT id FROM mm_lot WHERE item_id = @Milk AND lot_no = 'L1'), 5, 't', 't'),
                   (@company, @Milk, @Main, {StarKeys.Location("@Main")},
                    (SELECT id FROM mm_lot WHERE item_id = @Milk AND lot_no = 'L2'), 3, 't', 't');
            """,
            new { company, Main = main, Consign = consign, Bolt = bolt, Milk = milk, Loc = key }, tx);
        return new Fixture(key, main, consign, bolt, milk);
    }

    private static Task<long> ItemAsync(IDbTransaction tx, string itemCd, long company) =>
        tx.Connection!.QuerySingleAsync<long>(
            """
            INSERT INTO bc_item (company_id, item_cd, item_name, type, unit, valid_flag, created_by, updated_by)
            VALUES (@company, @itemCd, 'On hand item', 'INVENTORY', 'EA', 'Y', 't', 't') RETURNING id
            """,
            new { company, itemCd }, tx);
}
