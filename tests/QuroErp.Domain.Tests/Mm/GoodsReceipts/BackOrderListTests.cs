using FluentAssertions;
using QuroErp.Domain.Mm.GoodsReceipts;

namespace QuroErp.Domain.Tests.Mm.GoodsReceipts;

/// <summary>Back order list rules (MM-UC-007, MM-BR-151, MM-BR-152).</summary>
public class BackOrderListTests
{
    private static readonly DateOnly Day = new(2026, 12, 1);

    private static BackOrderOrderLine Order(
        long item, long customer, string name, long order, string soNo, decimal soQty, decimal shipQty, string? status = "SO") =>
        new(item, customer, name, order, soNo, Day, status, soQty, shipQty);

    [Fact, Trait("Id", "MM-UT-151"), Trait("Rule", "MM-BR-151")]
    public void Build_ShowsTheOpenOrdersOfEachReceivedInventoryItem_ByItemCustomerAndOrder()
    {
        BackOrderReceiptLine[] receipt =
        [
            new(2, "NUT", "Nut", "INVENTORY", 5m),
            new(1, "BOLT", "Hex Bolt", "INVENTORY", 10m),
            new(1, "BOLT", "Hex Bolt", "INVENTORY", 4m),
        ];
        BackOrderOrderLine[] orders =
        [
            Order(1, 20, "BETA", 200, "SO0002", 3m, 1m),
            Order(1, 10, "ALPHA", 102, "SO0005", 6m, 0m, "RE"),
            Order(1, 10, "ALPHA", 101, "SO0001", 8m, 2m),
            Order(2, 10, "ALPHA", 101, "SO0001", 1m, 0m),
        ];

        var rows = BackOrderList.Build(receipt, orders);

        // The bolt's two receipt lines count together; an item's rows sit together, by customer name, then order number
        rows.Select(r => (r.ItemCd, r.GrQty, r.CustomerName, r.SoNo, r.BoQty)).Should().Equal(
            ("BOLT", 14m, "ALPHA", "SO0001", 6m),
            ("BOLT", 14m, "ALPHA", "SO0005", 6m),
            ("BOLT", 14m, "BETA", "SO0002", 2m),
            ("NUT", 5m, "ALPHA", "SO0001", 1m));
        rows[0].Should().BeEquivalentTo(new { ItemId = 1L, ItemName = "Hex Bolt", CustomerId = 10L, SalesOrderId = 101L, SoDt = (DateOnly?)Day });
    }

    [Fact, Trait("Id", "MM-UT-151"), Trait("Rule", "MM-BR-151")]
    public void Build_LeavesOut_ClosedOrders_NothingLeftToShip_ItemsNotReceived_AndItemsNotInventory()
    {
        BackOrderReceiptLine[] receipt =
        [
            new(1, "BOLT", "Hex Bolt", "INVENTORY", 10m),
            new(3, "FEE", "Handling", "SERVICE", 1m),
            new(4, "KIT1", "Kit", "KIT", 1m),
        ];
        BackOrderOrderLine[] orders =
        [
            Order(1, 10, "ALPHA", 101, "SO0001", 5m, 1m, "CL"),
            Order(1, 10, "ALPHA", 102, "SO0002", 5m, 5m),
            Order(1, 10, "ALPHA", 103, "SO0003", 2m, 3m),
            Order(9, 10, "ALPHA", 104, "SO0004", 5m, 0m),
            Order(3, 10, "ALPHA", 105, "SO0005", 5m, 0m),
            Order(4, 10, "ALPHA", 106, "SO0006", 5m, 0m),
            Order(1, 20, "BETA", 107, "SO0007", 1m, 0m, null),
        ];

        var rows = BackOrderList.Build(receipt, orders);

        // Only the open order with qty left; an order without a status is not closed
        rows.Select(r => r.SoNo).Should().Equal("SO0007");
    }

    [Fact, Trait("Id", "MM-UT-151"), Trait("Rule", "MM-BR-151")]
    public void Build_SumsTheRemainingQty_OfAnOrdersLinesOfTheItem_AndKeepsTheOrderWhenTheTotalIsAbove0()
    {
        BackOrderReceiptLine[] receipt = [new(1, "BOLT", "Hex Bolt", "INVENTORY", 10m)];
        BackOrderOrderLine[] orders =
        [
            Order(1, 10, "ALPHA", 101, "SO0001", 4m, 4m),
            Order(1, 10, "ALPHA", 101, "SO0001", 3m, 1m),
            Order(1, 20, "BETA", 102, "SO0002", 2m, 0m),
            Order(1, 20, "BETA", 102, "SO0002", 1m, 3m),
        ];

        var rows = BackOrderList.Build(receipt, orders);

        // SO0001: 0 + 2 = 2 remains; SO0002: 2 − 2 = 0, so it is left out
        rows.Select(r => (r.SoNo, r.BoQty)).Should().Equal(("SO0001", 2m));
    }

    [Fact, Trait("Id", "MM-UT-151"), Trait("Rule", "MM-BR-151")]
    public void Build_WithoutReceiptLines_IsEmpty()
    {
        BackOrderList.Build([], [Order(1, 10, "ALPHA", 101, "SO0001", 4m, 0m)]).Should().BeEmpty();
    }

    [Theory, Trait("Id", "MM-UC-007-T03")]
    [InlineData(" gr0001 ", "GR0001")]
    [InlineData("GR0001", "GR0001")]
    [InlineData("  ", null)]
    [InlineData(null, null)]
    public void NormalizeGrNo_TrimsAndUpperCases_EmptyIsNull(string? input, string? expected)
    {
        BackOrderList.NormalizeGrNo(input).Should().Be(expected);
    }

    [Fact, Trait("Id", "MM-UT-152"), Trait("Rule", "MM-BR-152")]
    public void EachRow_LinksToItsSalesOrderScreen_ByOrderNumber()
    {
        var rows = BackOrderList.Build(
            [new(1, "BOLT", "Hex Bolt", "INVENTORY", 10m)], [Order(1, 10, "ALPHA", 101, "SO0001", 4m, 0m)]);

        rows.Single().SalesOrderPath.Should().Be("/sd/sales-order/SO0001");
        BackOrderList.SalesOrderPath("SO 1/2").Should().Be("/sd/sales-order/SO%201%2F2");
    }
}
