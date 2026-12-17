using FluentAssertions;
using QuroErp.Application.Common;
using QuroErp.Application.Sd.Shipments;
using QuroErp.Domain.Common;
using QuroErp.Infrastructure.Tests.Common.Persistence;
using QuroErp.Infrastructure.Tests.Common.Posting;

namespace QuroErp.Infrastructure.Tests.Sd.Shipments;

/// <summary>Draft shipments and draft sales orders picked by a shipment (TASK-CORE-112, BC-BR-601·602·603).</summary>
public partial class ShipmentServiceTests
{
    [DatabaseFact, Trait("Id", "BC-UT-602"), Trait("Rule", "BC-BR-602"), Trait("Rule", "BC-BR-603")]
    public async Task DraftOrder_IsNotOpenToShip_AndShippingItsLineIsBcE604()
    {
        await ModeAsync("DENY");
        var m = await MastersAsync(ShipThenBill);
        await ReceiveAsync(m.Item, m.Main, 20m);
        var so = await OrderAsync(m, ShipThenBill, (m.Item, 10m, 100m, 0m, m.Vat10));
        await ExecuteAsync("UPDATE sd_sales_order SET confirm_status = 'DR' WHERE id = @Id", so.Id);

        (await Service.OpenOrderLinesAsync(m.Customer, None)).Should().NotContain(o => o.SalesOrderId == so.Id);
        var ship = () => Service.CreateAsync(Request(m, OrderLine(so.Lines[0], m.Item, 4m)), "kim", None);
        var error = (await ship.Should().ThrowAsync<DomainException>()).Which;
        (error.Code, error.Args[0]).Should().Be((DocumentConfirmStatus.DraftPickedCode, (object)so.SoNo));
        (await OnHandAsync(m.Item, m.Main)).Should().Be(20m);
        (await OrderLineAsync(so.Lines[0])).Should().Be((0m, 0m));
    }

    [DatabaseFact, Trait("Id", "BC-UT-601"), Trait("Id", "BC-UT-604"), Trait("Rule", "BC-BR-601")]
    public async Task DraftShipment_SavesWithoutStockOrEvents_IsEditableAndDeletable_AndAScreenSaveIsConfirmed()
    {
        await ModeAsync("DENY");
        var m = await MastersAsync(ShipAndBill);
        await ReceiveAsync(m.Item, m.Main, 20m);

        // A draft accepts a zero qty and price and issues nothing
        var draft = await Service.CreateAsync(Request(m, Direct(m.Item, 0m, 0m, m.NoTax)) with { Draft = true }, "kim", None);
        (draft.ConfirmStatus, draft.SalesInvoiceId).Should().Be(("DR", null));
        (await OnHandAsync(m.Item, m.Main)).Should().Be(20m);
        (await MovementsAsync(draft.ShipNo)).Should().BeEmpty();
        (await db.OutboxAsync("SH", draft.Id)).Should().BeEmpty();
        (await Service.SearchAsync(new(draft.ShipNo, m.Customer, null, ShipDt, ShipDt), None))
            .Should().ContainSingle(s => s.Id == draft.Id && s.ConfirmStatus == "DR");

        // Still a draft after an edit; a void is refused and a delete removes it
        var edited = await Service.UpdateAsync(draft.Id, Saved(draft, Direct(m.Item, 3m, 120m, m.NoTax)), "lee", None);
        (edited.ConfirmStatus, edited.Lines.Single().ShipQty).Should().Be(("DR", 3m));
        (await OnHandAsync(m.Item, m.Main)).Should().Be(20m);
        var @void = () => Service.VoidAsync(edited.Id, edited.UpdatedAt, "lee", None);
        (await @void.Should().ThrowAsync<ConflictException>()).Which.Code.Should().Be(ShipmentService.DraftCode);
        await Service.DeleteAsync(edited.Id, edited.UpdatedAt, None);
        (await CountAsync("SELECT count(*)::int FROM sd_shipment WHERE ship_no = @No", draft.ShipNo)).Should().Be(0);

        // A screen save without draft is confirmed and issues as before; it cannot be deleted
        var confirmed = await Service.CreateAsync(Request(m, Direct(m.Item, 2m, 120m, m.NoTax)), "kim", None);
        confirmed.ConfirmStatus.Should().Be("CF");
        (await OnHandAsync(m.Item, m.Main)).Should().Be(18m);
        var delete = () => Service.DeleteAsync(confirmed.Id, confirmed.UpdatedAt, None);
        (await delete.Should().ThrowAsync<ConflictException>()).Which.Code.Should().Be(DocumentConfirmStatus.AlreadyConfirmedCode);
    }
}
