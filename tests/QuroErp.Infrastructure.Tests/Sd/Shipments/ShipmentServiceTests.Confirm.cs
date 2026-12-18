using FluentAssertions;
using QuroErp.Application.Common;
using QuroErp.Application.Common.Posting;
using QuroErp.Contracts.Common;
using QuroErp.Contracts.Sd.Shipments;
using QuroErp.Domain.Common;
using QuroErp.Domain.Sd.SalesOrders;
using QuroErp.Infrastructure.Tests.Common.Persistence;
using QuroErp.Infrastructure.Tests.Common.Posting;

namespace QuroErp.Infrastructure.Tests.Sd.Shipments;

/// <summary>Confirming draft shipments one by one and in bulk (TASK-CORE-113, BC-BR-605·606).</summary>
public partial class ShipmentServiceTests
{
    [DatabaseFact, Trait("Id", "BC-UT-605"), Trait("Rule", "BC-BR-605")]
    public async Task Confirm_IssuesTheStock_TakesTheOrderQty_BillsAndPostsOnce_AndASecondConfirmIsBcE601()
    {
        await ModeAsync("DENY");
        var m = await MastersAsync(ShipAndBill);
        await ReceiveAsync(m.Item, m.Main, 20m);
        var so = await OrderAsync(m, ShipAndBill, (m.Item, 10m, 100m, 0m, m.NoTax));
        var draft = await Service.CreateAsync(Request(m, OrderLine(so.Lines[0], m.Item, 4m)) with { Draft = true }, "kim", None);
        (await OnHandAsync(m.Item, m.Main)).Should().Be(20m);

        var stale = () => Service.ConfirmAsync(draft.Id, new ConfirmShipmentRequest(draft.UpdatedAt.AddSeconds(-1)), "lee", None);
        await stale.Should().ThrowAsync<ConcurrencyException>();
        var confirmed = await Service.ConfirmAsync(draft.Id, new ConfirmShipmentRequest(draft.UpdatedAt), "lee", None);

        (confirmed.ShipNo, confirmed.ConfirmStatus, confirmed.Status).Should().Be((draft.ShipNo, "CF", "BL"));
        confirmed.Lines.Select(l => (l.Seq, l.ShipQty, l.ShipPrc, l.SalesOrderLineId)).Should().Equal((1, 4m, 100m, (long?)so.Lines[0]));
        (await OnHandAsync(m.Item, m.Main)).Should().Be(16m);
        (await MovementsAsync(draft.ShipNo)).Should().Equal(("DN", 1, -4m, -200m, (DateOnly?)null));
        (await OrderLineAsync(so.Lines[0])).Should().Be((4m, 4m));
        (await InvoiceAsync(confirmed.SalesInvoiceId!.Value)).TotDnAmt.Should().Be(400m);
        (await db.OutboxAsync("SH", draft.Id)).Select(e => e.EventType).Should().Equal(PostingEventTypes.GoodsIssuePosted);
        (await db.OutboxAsync("DN", confirmed.SalesInvoiceId!.Value)).Select(e => e.EventType).Should().Equal(PostingEventTypes.SalesInvoicePosted);
        (await QueryAsync<(string, string, bool)>(
                "SELECT confirm_status, confirmed_by, confirmed_at IS NOT NULL FROM sd_shipment WHERE id = @Id", new { draft.Id }))
            .Single().Should().Be(("CF", "lee", true));

        // BC-BR-605: a confirmed shipment is not confirmed again, and nothing moves twice
        var again = () => Service.ConfirmAsync(draft.Id, new ConfirmShipmentRequest(confirmed.UpdatedAt), "lee", None);
        var conflict = (await again.Should().ThrowAsync<ConflictException>()).Which;
        (conflict.Code, conflict.Args[0]).Should().Be((DocumentConfirmStatus.AlreadyConfirmedCode, (object)draft.ShipNo));
        (await OnHandAsync(m.Item, m.Main)).Should().Be(16m);
    }

    [DatabaseFact, Trait("Id", "BC-UT-606"), Trait("Rule", "BC-BR-606")]
    public async Task ConfirmMany_ConfirmsEachShipmentOnItsOwn_AndAFailureLeavesOnlyThatOneADraft()
    {
        await ModeAsync("DENY");
        var m = await MastersAsync(ShipThenBill);
        await ReceiveAsync(m.Item, m.Main, 20m);
        var good = await Service.CreateAsync(Request(m, Direct(m.Item, 2m, 120m, m.NoTax)) with { Draft = true }, "kim", None);
        // A draft keeps a zero qty; its confirmation checks it as a screen save does
        var bad = await Service.CreateAsync(Request(m, Direct(m.Item, 0m, 120m, m.NoTax)) with { Draft = true }, "kim", None);

        var response = await Service.ConfirmManyAsync(
            new ConfirmDocumentsRequest([new(good.Id, good.UpdatedAt), new(bad.Id, bad.UpdatedAt)]), "lee", None);

        response.Results.Select(r => (r.Id, r.Ok)).Should().Equal((good.Id, true), (bad.Id, false));
        response.Results[1].Code.Should().NotBeNullOrEmpty();
        (await Service.GetAsync(good.Id, None)).ConfirmStatus.Should().Be("CF");
        (await Service.GetAsync(bad.Id, None)).ConfirmStatus.Should().Be("DR");
        (await OnHandAsync(m.Item, m.Main)).Should().Be(18m);
        (await MovementsAsync(bad.ShipNo)).Should().BeEmpty();
        (await db.OutboxAsync("SH", bad.Id)).Should().BeEmpty();
    }

    [DatabaseFact, Trait("Id", "BC-UT-606"), Trait("Rule", "BC-BR-606")]
    public async Task ConfirmMany_WithoutConfirmWarnings_KeepsAShipmentWithACreditLimitWarningADraft_AndWithThemConfirmsIt()
    {
        await ModeAsync("DENY");
        var m = await MastersAsync(ShipAndBill);
        await ReceiveAsync(m.Item, m.Main, 20m);
        await ExecuteAsync("UPDATE bc_customer SET credit_limit = 100 WHERE id = @Id", m.Customer);
        var draft = await Service.CreateAsync(Request(m, Direct(m.Item, 3m, 100m, m.NoTax)) with { Draft = true }, "kim", None);

        var held = await Service.ConfirmManyAsync(new ConfirmDocumentsRequest([new(draft.Id, draft.UpdatedAt)]), "lee", None);

        var result = held.Results.Single();
        (result.Ok, result.Code).Should().Be((false, SalesOrderEntryRules.CreditLimitWarningCode));
        result.Warnings!.Select(w => w.Code).Should().Equal(SalesOrderEntryRules.CreditLimitWarningCode);
        (await Service.GetAsync(draft.Id, None)).ConfirmStatus.Should().Be("DR");
        (await OnHandAsync(m.Item, m.Main)).Should().Be(20m);

        var confirmed = await Service.ConfirmManyAsync(
            new ConfirmDocumentsRequest([new(draft.Id, draft.UpdatedAt)], ConfirmWarnings: true), "lee", None);
        confirmed.Results.Single().Should().Be(new ConfirmDocumentResult(draft.Id, true));
        (await OnHandAsync(m.Item, m.Main)).Should().Be(17m);
    }
}
