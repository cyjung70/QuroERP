using FluentAssertions;
using QuroErp.Domain.Common;
using QuroErp.Infrastructure.Tests.Common.Persistence;
using QuroErp.Infrastructure.Tests.Common.Posting;

namespace QuroErp.Infrastructure.Tests.Mm.GoodsReceipts;

/// <summary>Draft goods receipts (TASK-CORE-112, BC-BR-601·602).</summary>
public partial class GoodsReceiptServiceTests
{
    [DatabaseFact, Trait("Id", "BC-UT-603"), Trait("Id", "BC-UT-601"), Trait("Rule", "BC-BR-601")]
    public async Task DraftReceipt_WithEmptyRequiredValues_Saves_WithoutStockPoQtyOrEvents_AndIsEditableAndDeletable()
    {
        await ModesAsync("DENY", "DENY");
        var m = await MastersAsync();
        var po = await ApprovedPoAsync(m, (m.Item, 10m, 100m, m.Vat10));

        // A screen save refuses a zero qty; a draft keeps it and a PO line with nothing received
        var refused = () => Service.CreateAsync(Request(m, Direct(m.Item, 0m, 0m)), "kim", None);
        await refused.Should().ThrowAsync<DomainException>();
        var draft = await Service.CreateAsync(
            Request(m, Direct(m.Item, 0m, 0m), PoLine(po.Lines[0], 4m, m.Vat10)) with { Draft = true }, "kim", None);

        draft.ConfirmStatus.Should().Be("DR");
        draft.Lines.Select(l => l.GrQty).Should().Equal(0m, 4m);
        (await OnHandAsync(m.Item, m.Main)).Should().Be(0m);
        (await MovementsAsync(draft.GrNo)).Should().BeEmpty();
        (await db.OutboxAsync("GR", draft.Id)).Should().BeEmpty();
        (await Service.OpenPoLinesAsync(m.Vendor, None)).Where(l => l.PoNo == po.PoNo).Select(l => l.RemainingQty).Should().Equal(10m);
        (await Service.SearchAsync(new(draft.GrNo, m.Vendor, GrDt, GrDt), None))
            .Should().ContainSingle(s => s.Id == draft.Id && s.ConfirmStatus == "DR");

        var edited = await Service.UpdateAsync(draft.Id, Request(m, draft.UpdatedAt, [.. draft.Lines.Skip(1).Select(Keep)]), "lee", None);
        (edited.ConfirmStatus, edited.Lines.Count).Should().Be(("DR", 1));
        (await OnHandAsync(m.Item, m.Main)).Should().Be(0m);
        await Service.DeleteAsync(edited.Id, edited.UpdatedAt, "lee", None);
        (await CountAsync("SELECT count(*)::int FROM mm_goods_receipt WHERE id = @Id", edited.Id)).Should().Be(0);

        // A screen save is confirmed and receives as before
        var confirmed = await Service.CreateAsync(Request(m, Direct(m.Item, 2m)), "kim", None);
        confirmed.ConfirmStatus.Should().Be("CF");
        (await OnHandAsync(m.Item, m.Main)).Should().Be(2m);
    }
}
