using Dapper;
using FluentAssertions;
using Npgsql;
using QuroErp.Contracts.Sd.SalesOrders;
using QuroErp.Domain.Common;
using QuroErp.Domain.Sd.SalesOrders;
using QuroErp.Infrastructure.Tests.Common.Persistence;

namespace QuroErp.Infrastructure.Tests.Sd.SalesOrders;

/// <summary>Cart lines on a sales order (SD-UC-002 basic flow 4, SD-BR-011, SD-BR-601) on real PostgreSQL.</summary>
public partial class SalesOrderServiceTests
{
    [DatabaseFact, Trait("Id", "SD-UT-601"), Trait("Rule", "SD-BR-601"), Trait("Id", "SD-UC-002-T01")]
    public async Task CartLines_AreMyOwn_WithTheCustomersPrice_AndSkipItemsNotInUse()
    {
        var m = await MastersAsync();
        var cart = await CartAsync(m);

        var one = await Service.GetCartLinesAsync(cart.UserA, new SalesOrderCartLinesQuery(m.Customer, 1, null, SoDt), None);
        var all = await Service.GetCartLinesAsync(cart.UserA, new SalesOrderCartLinesQuery(m.Customer, null, null, SoDt), None);

        // Cart 1: the item with the customer's price level price (SD-BR-401) and discount (SD-BR-405), the cart quantity
        one.Lines.Select(l => (l.CartItemId, l.CartNo, l.Line.ItemId, l.Line.SoQty, l.Line.SoPrc, l.Line.DcCd))
            .Should().Equal((cart.AItem, 1, m.Item, 3m, 95m, m.Discount));
        one.Skipped.Should().ContainSingle().Which.Should().Be(new SalesOrderCartSkipDto(1, 2, "X" + m.Key, SalesOrderLineFile.NotInUseReason));
        // Every cart number, in cart number and sequence order; user B's line never comes in (SD-BR-601)
        all.Lines.Select(l => l.CartItemId).Should().Equal(cart.AItem, cart.AService);
        all.Lines.Should().NotContain(l => l.CartItemId == cart.BItem);
    }

    [DatabaseFact, Trait("Id", "SD-UT-601")]
    public async Task CartLines_WithACartNumberThatIsNotACode_Fail()
    {
        var m = await MastersAsync();
        var cart = await CartAsync(m);

        var act = () => Service.GetCartLinesAsync(cart.UserA, new SalesOrderCartLinesQuery(m.Customer, 987, null, SoDt), None);

        (await act.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be("Common-E-002");
    }

    [DatabaseFact, Trait("Id", "SD-UT-011"), Trait("Rule", "SD-BR-011"), Trait("Rule", "SD-BR-601")]
    public async Task Create_DeletesTheImportedCartLines_OnlyOfTheSignedInUser()
    {
        var m = await MastersAsync();
        var cart = await CartAsync(m);

        var so = await Service.CreateAsync(
            Request(m, FromCart(m.Item, cart.AItem), FromCart(m.Item, cart.BItem)), "kim", cart.UserA, None);

        so.Lines.Should().HaveCount(2);
        // A's imported line is gone; A's other lines and B's line stay (SD-BR-601)
        (await CartIdsAsync(cart)).Should().BeEquivalentTo([cart.ANotInUse, cart.AService, cart.BItem]);
    }

    [DatabaseFact, Trait("Id", "SD-UT-011"), Trait("Rule", "SD-BR-011")]
    public async Task Create_ThatFails_KeepsTheCart()
    {
        var m = await MastersAsync();
        var cart = await CartAsync(m);

        // Quantity 0 is rejected (SD-BR-001): nothing is saved and the cart line stays
        var act = () => Service.CreateAsync(Request(m, FromCart(m.Item, cart.AItem, qty: 0m)), "kim", cart.UserA, None);

        await act.Should().ThrowAsync<DomainException>();
        (await CartIdsAsync(cart)).Should().Contain(cart.AItem);
    }

    [DatabaseFact, Trait("Id", "SD-UT-011"), Trait("Rule", "SD-BR-011")]
    public async Task Update_DeletesTheCartLinesOfNewLines()
    {
        var m = await MastersAsync();
        var cart = await CartAsync(m);
        var so = await Service.CreateAsync(Request(m, Line(m.Item)), "kim", cart.UserA, None);

        var saved = await Service.UpdateAsync(so.Id, Saved(so, [.. Keep(so), FromCart(m.Service, cart.AService, taxCode: m.NoTax)]), "kim", cart.UserA, None);

        saved.Lines.Should().HaveCount(2);
        (await CartIdsAsync(cart)).Should().BeEquivalentTo([cart.AItem, cart.ANotInUse, cart.BItem]);
    }

    private static SaveSalesOrderLineRequest FromCart(long item, long cartItemId, decimal qty = 3m, long? taxCode = null) =>
        new(null, item, null, qty, null, null, taxCode, null, cartItemId);

    private sealed record CartRows(long UserA, long UserB, long AItem, long ANotInUse, long AService, long BItem);

    // User A: cart 1 = the item (qty 3) and an item not in use, cart 2 = the service item; user B: cart 1 = the item (qty 9)
    private async Task<CartRows> CartAsync(Masters m)
    {
        await using var connection = new NpgsqlConnection(db.ConnectionString);
        var ids = await connection.QuerySingleAsync<(long UserA, long UserB, long NotInUse)>(
            """
            WITH a AS (INSERT INTO sys_app_user (userid, password_hash, created_by, updated_by) VALUES ('a' || lower(@Key), 'x', 't', 't') RETURNING id),
                 b AS (INSERT INTO sys_app_user (userid, password_hash, created_by, updated_by) VALUES ('b' || lower(@Key), 'x', 't', 't') RETURNING id),
                 x AS (INSERT INTO bc_item (item_cd, item_name, type, valid_flag, so_usd_prc, created_by, updated_by)
                       VALUES ('X' || @Key, 'Old', 'INVENTORY', 'N', 1, 't', 't') RETURNING id)
            SELECT (SELECT id FROM a), (SELECT id FROM b), (SELECT id FROM x)
            """,
            new { m.Key });
        async Task<long> AddAsync(long user, int cartNo, int seq, long item, decimal qty) =>
            await connection.ExecuteScalarAsync<long>(
                """
                INSERT INTO bc_cart_item (app_user_id, cart_no, seq, item_id, qty, created_by, updated_by)
                VALUES (@User, @CartNo, @Seq, @Item, @Qty, 't', 't') RETURNING id
                """,
                new { User = user, CartNo = cartNo, Seq = seq, Item = item, Qty = qty });
        return new CartRows(
            ids.UserA, ids.UserB, await AddAsync(ids.UserA, 1, 1, m.Item, 3m), await AddAsync(ids.UserA, 1, 2, ids.NotInUse, 1m),
            await AddAsync(ids.UserA, 2, 1, m.Service, 2m), await AddAsync(ids.UserB, 1, 1, m.Item, 9m));
    }

    private Task<List<long>> CartIdsAsync(CartRows cart) =>
        QueryAsync<long>("SELECT id FROM bc_cart_item WHERE app_user_id IN (@UserA, @UserB)", new { cart.UserA, cart.UserB });
}
