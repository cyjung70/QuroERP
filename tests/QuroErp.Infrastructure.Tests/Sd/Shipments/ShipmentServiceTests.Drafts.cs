using FluentAssertions;
using QuroErp.Domain.Common;
using QuroErp.Infrastructure.Tests.Common.Persistence;
using QuroErp.Infrastructure.Tests.Common.Posting;

namespace QuroErp.Infrastructure.Tests.Sd.Shipments;

/// <summary>Draft shipments and draft orders a shipment names (TASK-CORE-112, document-state.md, BC-BR-601~604).</summary>
public partial class ShipmentServiceTests
{
    [DatabaseFact, Trait("Id", "BC-UT-601"), Trait("Id", "BC-UT-602")]
    public async Task Draft_SavesItsRowsOnly_WithoutStockOrderQtyInvoiceOrEvent_AndAScreenSaveConfirms()
    {
        await ModeAsync("DENY");
        var m = await MastersAsync(ShipAndBill);
        await ReceiveAsync(m.Item, m.Main, 20m);
        var so = await OrderAsync(m, ShipAndBill, (m.Item, 10m, 100m, 0m, m.Vat10));

        var draft = await Service.CreateAsync(Request(m, OrderLine(so.Lines[0], m.Item, 4m)) with { Draft = true }, "kim", None);

        (draft.ConfirmStatus, draft.Status, draft.SalesInvoiceId).Should().Be(("DR", "OP", (long?)null));
        draft.Lines.Single().BilledQty.Should().Be(0m);
        (await OnHandAsync(m.Item, m.Main)).Should().Be(20m);
        (await MovementsAsync(draft.ShipNo)).Should().BeEmpty();
        (await OrderLineAsync(so.Lines[0])).Should().Be((0m, 0m));
        (await db.OutboxAsync("SH", draft.Id)).Should().BeEmpty();
        (await Service.SearchAsync(new(draft.ShipNo, m.Customer, null, null, null), None)).Single().ConfirmStatus.Should().Be("DR");

        var screen = await Service.CreateAsync(Request(m, OrderLine(so.Lines[0], m.Item, 4m)), "kim", None);
        (screen.ConfirmStatus, screen.Status).Should().Be(("CF", "BL"));
        (await OnHandAsync(m.Item, m.Main)).Should().Be(16m);
    }

    [DatabaseFact, Trait("Id", "BC-UT-604")]
    public async Task Draft_TakesAnEmptyZipCodeQtyAndPrice_StaysADraftWhenSaved_AndIsVoidedWithoutStock()
    {
        await ModeAsync("DENY");
        var m = await MastersAsync(ShipThenBill);

        var draft = await Service.CreateAsync(
            Request(m, Direct(m.Item, 0m, 0m, m.NoTax)) with { ShipZipCode = null, Draft = true }, "kim", None);
        var saved = await Service.UpdateAsync(draft.Id, Saved(draft, Keep(draft.Lines[0]), Direct(m.Item, 3m, 0m, m.NoTax)), "lee", None);
        var voided = await Service.VoidAsync(saved.Id, saved.UpdatedAt, "lee", None);

        (draft.ConfirmStatus, draft.ShipZipCode).Should().Be(("DR", (string?)null));
        saved.ConfirmStatus.Should().Be("DR");
        saved.Lines.Select(l => (l.ShipQty, l.ShipPrc)).Should().Equal((0m, 0m), (3m, 0m));
        voided.Status.Should().Be("VO");
        (await MovementsAsync(draft.ShipNo)).Should().BeEmpty("a draft issues no stock, so 3 can be drafted with none on hand");
    }

    [DatabaseFact, Trait("Id", "BC-UT-603")]
    public async Task AShipment_RefusesTheLinesOfADraftOrder_WhichTheOrderListLeavesOut()
    {
        await ModeAsync("DENY");
        var m = await MastersAsync(ShipAndBill);
        await ReceiveAsync(m.Item, m.Main, 20m);
        var so = await OrderAsync(m, ShipAndBill, (m.Item, 10m, 100m, 0m, m.Vat10));
        await ExecuteAsync("UPDATE sd_sales_order SET confirm_status = 'DR' WHERE id = @Id", so.Id);

        var act = () => Service.CreateAsync(Request(m, OrderLine(so.Lines[0], m.Item, 4m)) with { Draft = true }, "kim", None);

        var error = (await act.Should().ThrowAsync<DomainException>()).Which;
        (error.Code, error.Args.Single()).Should().Be((DocumentConfirmRules.DraftReferencedCode, (object)so.SoNo));
        (await Service.OpenOrderLinesAsync(m.Customer, None)).Should().NotContain(o => o.SalesOrderId == so.Id);
        (await OrderLineAsync(so.Lines[0])).Should().Be((0m, 0m));
    }
}
