using FluentAssertions;
using QuroErp.Application.Common;
using QuroErp.Application.Common.Posting;
using QuroErp.Contracts.Common;
using QuroErp.Contracts.Mm.GoodsReceipts;
using QuroErp.Domain.Common;
using QuroErp.Domain.Mm.GoodsReceipts;
using QuroErp.Infrastructure.Tests.Common.Persistence;
using QuroErp.Infrastructure.Tests.Common.Posting;

namespace QuroErp.Infrastructure.Tests.Mm.GoodsReceipts;

/// <summary>Confirming draft goods receipts (TASK-CORE-113, BC-BR-605·606).</summary>
public partial class GoodsReceiptServiceTests
{
    [DatabaseFact, Trait("Id", "BC-UT-605"), Trait("Rule", "BC-BR-605")]
    public async Task Confirm_ReceivesTheStock_AddsThePoQty_PostsTheEvent_AndASecondConfirmIsBcE601()
    {
        await ModesAsync("DENY", "DENY");
        var m = await MastersAsync();
        var po = await ApprovedPoAsync(m, (m.Item, 10m, 100m, m.Vat10));
        var draft = await Service.CreateAsync(Request(m, PoLine(po.Lines[0], 4m, m.Vat10)) with { Draft = true }, "kim", None);

        var confirmed = await Service.ConfirmAsync(draft.Id, new ConfirmGoodsReceiptRequest(draft.UpdatedAt), "lee", None);

        (confirmed.GrNo, confirmed.ConfirmStatus).Should().Be((draft.GrNo, "CF"));
        confirmed.Lines.Select(l => (l.Seq, l.GrQty, l.PoReceivedQty)).Should().Equal((1, 4m, (decimal?)4m));
        (await OnHandAsync(m.Item, m.Main)).Should().Be(4m);
        (await MovementsAsync(draft.GrNo)).Select(x => (x.MovType, x.Qty)).Should().Equal(("GR", 4m));
        (await Service.OpenPoLinesAsync(m.Vendor, None)).Where(l => l.PoNo == po.PoNo).Select(l => l.RemainingQty).Should().Equal(6m);
        (await db.OutboxAsync("GR", draft.Id)).Select(e => e.EventType).Should().Equal(PostingEventTypes.GoodsReceiptPosted);

        var again = () => Service.ConfirmAsync(draft.Id, new ConfirmGoodsReceiptRequest(confirmed.UpdatedAt), "lee", None);
        (await again.Should().ThrowAsync<ConflictException>()).Which.Code.Should().Be(DocumentConfirmStatus.AlreadyConfirmedCode);
        // BC-TS-010: the same request again, with its old version, is told the status before the version
        var sameRequest = () => Service.ConfirmAsync(draft.Id, new ConfirmGoodsReceiptRequest(draft.UpdatedAt), "lee", None);
        (await sameRequest.Should().ThrowAsync<ConflictException>()).Which.Code.Should().Be(DocumentConfirmStatus.AlreadyConfirmedCode);
        (await OnHandAsync(m.Item, m.Main)).Should().Be(4m);
    }

    [DatabaseFact, Trait("Id", "BC-UT-606"), Trait("Rule", "BC-BR-606")]
    public async Task ConfirmMany_HoldsAnOverReceiptWarning_ConfirmsTheOthers_AndConfirmsItWithConfirmWarnings()
    {
        await ModesAsync("DENY", "WARN");
        var m = await MastersAsync();
        var po = await ApprovedPoAsync(m, (m.Item, 5m, 100m, m.Vat10));
        var over = await Service.CreateAsync(Request(m, PoLine(po.Lines[0], 6m, m.Vat10)) with { Draft = true }, "kim", None);
        var direct = await Service.CreateAsync(Request(m, Direct(m.Item, 2m)) with { Draft = true }, "kim", None);

        var held = await Service.ConfirmManyAsync(
            new ConfirmDocumentsRequest([new(over.Id, over.UpdatedAt), new(direct.Id, direct.UpdatedAt)]), "lee", None);

        held.Results.Select(r => (r.Id, r.Ok, r.Code)).Should().Equal(
            (over.Id, false, GoodsReceiptRules.OverReceiptWarningCode), (direct.Id, true, (string?)null));
        held.Results[0].Warnings!.Single().Code.Should().Be(GoodsReceiptRules.OverReceiptWarningCode);
        (await Service.GetAsync(over.Id, None)).ConfirmStatus.Should().Be("DR");
        (await OnHandAsync(m.Item, m.Main)).Should().Be(2m);

        var confirmed = await Service.ConfirmManyAsync(
            new ConfirmDocumentsRequest([new(over.Id, over.UpdatedAt)], ConfirmWarnings: true), "lee", None);
        confirmed.Results.Single().Ok.Should().BeTrue();
        (await OnHandAsync(m.Item, m.Main)).Should().Be(8m);
    }
}
