using FluentAssertions;
using QuroErp.Infrastructure.Tests.Common.Persistence;
using QuroErp.Infrastructure.Tests.Common.Posting;

namespace QuroErp.Infrastructure.Tests.Mm.GoodsReceipts;

/// <summary>Draft goods receipts (TASK-CORE-112, document-state.md, BC-BR-601~604).</summary>
public partial class GoodsReceiptServiceTests
{
    [DatabaseFact, Trait("Id", "BC-UT-602"), Trait("Id", "BC-UT-604")]
    public async Task Draft_WithAnEmptyPrice_IsSaved_WithoutStockPoQtyStandardPriceOrEvent_AndIsDeletedForGood()
    {
        await ModesAsync("DENY", "DENY");
        var m = await MastersAsync();
        var po = await ApprovedPoAsync(m, (m.Item, 10m, 100m, m.Vat10));
        var priceBefore = await StandardPriceAsync(m.Item);

        var draft = await Service.CreateAsync(
            Request(m, PoLine(po.Lines[0], 12m, m.Vat10), Direct(m.Item, 0m, 0m)) with { Draft = true }, "kim", None);

        (draft.ConfirmStatus, draft.Lines.Count).Should().Be(("DR", 2));
        draft.Lines.Select(l => (l.GrQty, l.GrPrc)).Should().Equal((12m, 100m), (0m, 0m));
        (await OnHandAsync(m.Item, m.Main)).Should().Be(0m);
        (await MovementsAsync(draft.GrNo)).Should().BeEmpty();
        (await CountAsync("SELECT count(*) FROM mm_purchase_order_line WHERE id = @Id AND coalesce(receipt_qty, 0) = 0", po.Lines[0].Id))
            .Should().Be(1, "a draft receives nothing, so over-receipt is not asked either");
        (await StandardPriceAsync(m.Item)).Should().Be(priceBefore);
        (await db.OutboxAsync("GR", draft.Id)).Should().BeEmpty();

        var saved = await Service.UpdateAsync(draft.Id, Request(m, draft.UpdatedAt, Keep(draft.Lines[0])), "lee", None);
        saved.ConfirmStatus.Should().Be("DR");
        await Service.DeleteAsync(saved.Id, saved.UpdatedAt, "lee", None);
        (await CountAsync("SELECT count(*) FROM mm_goods_receipt WHERE id = @Id", draft.Id)).Should().Be(0);
    }

    [DatabaseFact, Trait("Id", "BC-UT-601")]
    public async Task AScreenSave_IsConfirmed()
    {
        await ModesAsync("DENY", "DENY");
        var m = await MastersAsync();

        var gr = await Service.CreateAsync(Request(m, Direct(m.Item, 2m)), "kim", None);

        gr.ConfirmStatus.Should().Be("CF");
        (await Service.SearchAsync(new(gr.GrNo, m.Vendor, null, null), None)).Single().ConfirmStatus.Should().Be("CF");
    }
}
