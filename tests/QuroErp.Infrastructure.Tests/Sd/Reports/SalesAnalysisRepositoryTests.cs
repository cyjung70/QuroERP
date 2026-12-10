using System.Data;
using Dapper;
using FluentAssertions;
using QuroErp.Application.Common.Persistence;
using QuroErp.Application.Sd.Reports;
using QuroErp.Infrastructure.Tests.Common.Auth;
using QuroErp.Infrastructure.Tests.Common.Persistence;

namespace QuroErp.Infrastructure.Tests.Sd.Reports;

/// <summary>
/// Sales analysis reads on real PostgreSQL (SD-UC-011 to SD-UC-018, TASK-SD-016). Each test writes its own customers and item, under
/// a new name prefix that is also the item class, with invoices, Credit Memos and orders in one transaction that is rolled back,
/// then reads them with the repository.
/// </summary>
[Collection(AuthSchemaDefinition.Name)]
public class SalesAnalysisRepositoryTests(AuthSchemaFixture db)
{
    private static readonly CancellationToken None = CancellationToken.None;
    private static readonly DateOnly Day = new(2026, 11, 20);

    private ISalesAnalysisRepository Repository => db.Get<ISalesAnalysisRepository>();

    [DatabaseFact, Trait("Id", "SD-UT-951"), Trait("Id", "SD-UT-981"), Trait("Rule", "SD-BR-951")]
    public async Task Lines_AreTheInvoicesAndCreditMemosOfThePeriod_NotVoid_WithTheInvoicesRep()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var m = await SeedAsync(tx);

        var lines = await Repository.FindLinesAsync(new(Day.AddDays(-7), Day, CNamePrefix: m.Key), db.Company.CompanyId, tx, None);

        lines.Select(l => (l.CustomerName, l.Type, l.Rep, l.CustomerRep, l.ItemCd, l.ItemClass, l.Qty, l.ReportSupplyAmt)).Should().Equal(
            (m.Key + "A", "IV", "KIM", "PARK", m.Key, m.Key, 10m, 90m),
            (m.Key + "A", "CM", "KIM", "PARK", m.Key, m.Key, -2m, -20m),
            (m.Key + "B", "IV", null, null, m.Key, m.Key, 1m, 30m));
    }

    [DatabaseFact, Trait("Id", "SD-UT-953"), Trait("Id", "SD-UT-957"), Trait("Id", "SD-UT-959")]
    public async Task TheCustomers_TheItemConditions_AndTheItem_LimitTheLines()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var m = await SeedAsync(tx);
        var period = (From: Day.AddDays(-7), To: Day);

        var customerB = await Repository.FindLinesAsync(new(period.From, period.To, CustomerIds: [m.B]), db.Company.CompanyId, tx, None);
        var byClass = await Repository.FindLinesAsync(
            new(period.From, period.To, ItemType: "INVENTORY", ItemClass: m.Key, Valid: "Y", ItemCdPrefix: m.Key), db.Company.CompanyId, tx, None);
        var notUsed = await Repository.FindLinesAsync(new(period.From, period.To, ItemClass: m.Key, Valid: "N"), db.Company.CompanyId, tx, None);
        var byItem = await Repository.FindLinesAsync(new(period.From, period.To, ItemId: m.Item), db.Company.CompanyId, tx, None);
        var otherCompany = await Repository.FindLinesAsync(new(period.From, period.To, ItemId: m.Item), db.Company.CompanyId + 1_000_000, tx, None);

        customerB.Select(l => l.CustomerId).Should().Equal(m.B);
        byClass.Should().HaveCount(3);
        notUsed.Should().BeEmpty();
        byItem.Should().HaveCount(3);
        otherCompany.Should().BeEmpty();
        (await Repository.FindCustomerNamesAsync([m.B, m.A], db.Company.CompanyId, tx, None)).Should().Equal(m.Key + "A", m.Key + "B");
        (await Repository.FindItemCodeAsync(m.Item, db.Company.CompanyId, tx, None)).Should().Be(m.Key);
    }

    [DatabaseFact, Trait("Id", "SD-UT-956"), Trait("Id", "SD-UT-957")]
    public async Task OrderLines_AndItems_FollowTheItemConditions_WithTheCurrentStock()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var m = await SeedAsync(tx);
        var filter = new SalesLineFilter(Day.AddDays(-7), Day, ItemClass: m.Key);

        var orders = await Repository.FindOrderLinesAsync(filter, db.Company.CompanyId, tx, None);
        var items = await Repository.FindItemsAsync(filter, db.Company.CompanyId, tx, None);

        orders.Select(o => (o.ItemClass, o.Qty, o.ReportSupplyAmt)).Should().Equal((m.Key, 12m, 120m));
        items.Select(i => (i.ItemCd, i.ItemClass, i.ValidFlag, i.OnhandQty)).Should().Equal((m.Key, m.Key, "Y", 7m));
    }

    private sealed record Seeded(string Key, long A, long B, long Item);

    private sealed record Keys(long Item, long Main, long NoTax, long Place);

    // Customer A (rep PARK): invoice 10 × 10 (supply 90, VAT included, rep KIM) and Credit Memo −2 × 10; customer B: invoice 1 × 30.
    // Left out: a void invoice and an invoice before the period. An order of 12 × 10 in the period, and 7 on hand.
    private static async Task<Seeded> SeedAsync(IDbTransaction tx)
    {
        var key = "SA" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        var ids = await tx.Connection!.QuerySingleAsync<(long A, long B, long Item, long Main, long NoTax, long Place)>(
            """
            WITH a AS (INSERT INTO bc_customer (c_name, rep, created_by, updated_by) VALUES (@key || 'A', 'PARK', 't', 't') RETURNING id),
                 b AS (INSERT INTO bc_customer (c_name, created_by, updated_by) VALUES (@key || 'B', 't', 't') RETURNING id),
                 i AS (INSERT INTO bc_item (item_cd, item_name, type, class, valid_flag, created_by, updated_by)
                       VALUES (@key, 'Sales item', 'INVENTORY', @key, 'Y', 't', 't') RETURNING id)
            SELECT (SELECT id FROM a), (SELECT id FROM b), (SELECT id FROM i), (SELECT id FROM bc_warehouse WHERE is_default),
                   (SELECT id FROM bc_tax_code WHERE tax_code = 'NONE'), (SELECT id FROM bc_business_place WHERE is_default)
            """,
            new { key }, tx);
        await tx.Connection!.ExecuteAsync(StarKeys.Ensure("@Main", "@Item"), new { ids.Main, ids.Item }, tx);
        var m = new Keys(ids.Item, ids.Main, ids.NoTax, ids.Place);

        await InvoiceAsync(tx, m, ids.A, "IV", "OP", "KIM", Day.AddDays(-1), 10m, 10m, 100m, 90m);
        await InvoiceAsync(tx, m, ids.A, "CM", "OP", "KIM", Day, -2m, 10m, -20m, -20m);
        await InvoiceAsync(tx, m, ids.B, "IV", "OP", null, Day.AddDays(-2), 1m, 30m, 30m, 30m);
        await InvoiceAsync(tx, m, ids.B, "IV", "VO", null, Day.AddDays(-2), 1m, 50m, 50m, 50m);
        await InvoiceAsync(tx, m, ids.B, "IV", "OP", null, Day.AddDays(-30), 1m, 70m, 70m, 70m);

        var order = await tx.Connection!.QuerySingleAsync<long>(
            """
            INSERT INTO sd_sales_order (so_no, status, customer_id, so_dt, currency_code, exchange_rate, business_place_id, created_by, updated_by)
            VALUES ('SO' || @Key, 'SO', @Customer, @Day, 'USD', 1, @Place, 't', 't') RETURNING id
            """,
            new { Key = key, Customer = ids.A, Day = Day.AddDays(-3), ids.Place }, tx);
        await tx.Connection!.ExecuteAsync(
            """
            INSERT INTO sd_sales_order_line (sales_order_id, seq, item_id, so_qty, so_prc, so_amt, supply_amt, tax_code_id, created_by, updated_by)
            VALUES (@Order, 1, @Item, 12, 10, 120, 120, @NoTax, 't', 't')
            """,
            new { Order = order, ids.Item, ids.NoTax }, tx);
        await tx.Connection!.ExecuteAsync(
            $"""
            INSERT INTO mm_onhand (item_id, warehouse_id, location_id, lot_id, onhand_qty, created_by, updated_by)
            VALUES (@Item, @Main, {StarKeys.Location("@Main")}, {StarKeys.Lot("@Item")}, 7, 't', 't')
            """,
            new { ids.Item, ids.Main }, tx);
        return new Seeded(key, ids.A, ids.B, ids.Item);
    }

    private static async Task InvoiceAsync(
        IDbTransaction tx, Keys m, long customer, string type, string status, string? rep, DateOnly day, decimal qty, decimal price,
        decimal amount, decimal supply)
    {
        var id = await tx.Connection!.QuerySingleAsync<long>(
            """
            INSERT INTO sd_sales_invoice (dn_no, customer_id, dn_dt, tot_dn_amt, bal_amt, type, status, rep, currency_code, exchange_rate,
                                          supply_amt, warehouse_id, business_place_id, created_by, updated_by)
            VALUES (@No, @Customer, @Day, @Amount, @Amount, @Type, @Status, @Rep, 'USD', 1, @Supply, @Main, @Place, 't', 't') RETURNING id
            """,
            new
            {
                No = type + Guid.NewGuid().ToString("N")[..10].ToUpperInvariant(),
                Customer = customer,
                Day = day,
                Amount = amount,
                Type = type,
                Status = status,
                Rep = rep,
                Supply = supply,
                m.Main,
                m.Place,
            },
            tx);
        await tx.Connection!.ExecuteAsync(
            $"""
            INSERT INTO sd_sales_invoice_line (sales_invoice_id, seq, item_id, dn_qty, dn_prc, dn_amt, supply_amt, warehouse_id, location_id,
                                               lot_id, tax_code_id, created_by, updated_by)
            VALUES (@Id, 1, @Item, @Qty, @Price, @Amount, @Supply, @Main, {StarKeys.Location("@Main")}, {StarKeys.Lot("@Item")}, @NoTax, 't', 't')
            """,
            new { Id = id, m.Item, Qty = qty, Price = price, Amount = amount, Supply = supply, m.Main, m.NoTax },
            tx);
    }
}
