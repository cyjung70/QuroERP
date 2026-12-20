using FluentAssertions;
using QuroErp.Application.Common;
using QuroErp.Contracts.Sd.Shipments;
using QuroErp.Infrastructure.Tests.Common.Persistence;

namespace QuroErp.Infrastructure.Tests.Sd.Shipments;

/// <summary>
/// Ship-to of a shipment (item 14 of the shipment entry): the zip code is required (400 cell error, BC-BR-683); a new shipment
/// whose ship-to is all empty takes its order's, else the customer's, so its SHIP_AND_BILL invoice always has one.
/// </summary>
public partial class ShipmentServiceTests
{
    [DatabaseFact, Trait("Id", "BC-UT-683")]
    public async Task Create_WithoutShipZipCode_Is400CellError_AndSavesNoShipmentOrInvoice()
    {
        await ModeAsync("ALLOW_IN_MONTH");
        var m = await MastersAsync(ShipAndBill);
        await ReceiveAsync(m.Item, m.Main, 5m);

        var save = () => Service.CreateAsync(Request(m, Direct(m.Item, 1m)) with { ShipZipCode = "  " }, "kim", None);

        var error = (await save.Should().ThrowAsync<RowErrorsException>()).Which;
        error.Code.Should().Be("Validation.Required");
        error.Errors.Should().ContainSingle().Which.Should().BeEquivalentTo(new ShipmentFieldErrorDto(0, "shipZipCode", null, "Validation.Required", []));
        (await QueryAsync<long>("SELECT count(*) FROM sd_shipment WHERE customer_id = @Id", new { Id = m.Customer }))
            .Single().Should().Be(0);
        (await QueryAsync<long>("SELECT count(*) FROM sd_sales_invoice WHERE customer_id = @Id", new { Id = m.Customer }))
            .Single().Should().Be(0);
        (await OnHandAsync(m.Item, m.Main)).Should().Be(5m);
    }

    [DatabaseFact, Trait("Id", "BC-UT-683")]
    public async Task Create_WithEmptyShipTo_TakesTheCustomersShipTo_AndItsInvoiceHasTheZipCode()
    {
        await ModeAsync("ALLOW_IN_MONTH");
        var m = await MastersAsync(ShipAndBill);
        await ReceiveAsync(m.Item, m.Main, 5m);
        await ExecuteAsync(
            "UPDATE bc_customer SET ship_name = 'Dock 7', ship_city = 'Austin', ship_state = 'TX', ship_zip_code = '73301' WHERE id = @Id",
            m.Customer);

        var sh = await Service.CreateAsync(Request(m, Direct(m.Item, 1m)) with
        {
            ShipName = null,
            ShipAddr1 = null,
            ShipCity = null,
            ShipState = null,
            ShipZipCode = null,
            ShipCountry = null,
        }, "kim", None);

        (sh.ShipName, sh.ShipCity, sh.ShipState, sh.ShipZipCode).Should().Be(("Dock 7", "Austin", "TX", "73301"));
        (await QueryAsync<string>("SELECT ship_zip_code FROM sd_sales_invoice WHERE id = @Id", new { Id = sh.SalesInvoiceId }))
            .Should().Equal("73301");
    }

    [DatabaseFact, Trait("Id", "BC-UT-683")]
    public async Task Create_WithEmptyShipTo_TakesTheOrdersShipTo()
    {
        await ModeAsync("ALLOW_IN_MONTH");
        var m = await MastersAsync(ShipAndBill);
        await ReceiveAsync(m.Item, m.Main, 5m);
        await ExecuteAsync("UPDATE bc_customer SET ship_zip_code = '73301' WHERE id = @Id", m.Customer);
        var so = await OrderAsync(m, ShipAndBill, (m.Item, 2m, 100m, 0m, m.NoTax));
        await ExecuteAsync("UPDATE sd_sales_order SET ship_name = 'Order Dock', ship_zip_code = '10001' WHERE id = @Id", so.Id);

        var sh = await Service.CreateAsync(Request(m, OrderLine(so.Lines[0], m.Item, 1m)) with
        {
            ShipName = null,
            ShipAddr1 = null,
            ShipCity = null,
            ShipState = null,
            ShipZipCode = null,
            ShipCountry = null,
        }, "kim", None);

        (sh.ShipName, sh.ShipZipCode).Should().Be(("Order Dock", "10001"));
    }
}
