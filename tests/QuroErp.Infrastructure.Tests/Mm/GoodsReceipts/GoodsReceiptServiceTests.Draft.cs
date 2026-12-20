using FluentAssertions;
using QuroErp.Contracts.Common;
using QuroErp.Contracts.Mm.GoodsReceipts;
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

    [DatabaseFact, Trait("Id", "BC-UT-604"), Trait("Id", "BC-TS-011"), Trait("Rule", "BC-BR-604"), Trait("Rule", "BC-BR-606")]
    public async Task DraftReceipt_WithoutAReceiptDate_Saves_AndItsConfirmationAsksForTheDate()
    {
        await ModesAsync("DENY", "DENY");
        var m = await MastersAsync();

        // A screen save without the receipt date is a required cell error on grDt; nothing is saved
        var refused = () => Service.CreateAsync(Request(m, Direct(m.Item, 2m)) with { GrDt = null }, "kim", None);
        var error = (await refused.Should().ThrowAsync<FieldErrorsException>()).Which;
        error.Errors.Select(e => (e.Row, e.Field, e.Code)).Should().Equal((0, "grDt", "Validation.Required"));

        // A draft saves without it, numbered in the month of the company's today
        var draft = await Service.CreateAsync(Request(m, Direct(m.Item, 2m)) with { GrDt = null, Draft = true }, "kim", None);
        draft.ConfirmStatus.Should().Be("DR");
        draft.GrDt.Should().BeNull();
        draft.GrNo.Should().StartWith($"GR{Today:yyMM}");
        (await Service.SearchAsync(new(draft.GrNo, m.Vendor, null, null), None))
            .Should().ContainSingle(s => s.Id == draft.Id && s.GrDt == null);

        // Its confirmation fails on the date as one result of a bulk confirm, and it stays a draft with no stock (BC-BR-606)
        var response = await Service.ConfirmManyAsync(new ConfirmDocumentsRequest([new(draft.Id, draft.UpdatedAt)]), "lee", None);
        var result = response.Results.Single();
        result.Ok.Should().BeFalse();
        result.Errors!.Select(e => (e.Row, e.Column, e.Reason)).Should().Equal((0, "grDt", "Validation.Required"));
        (await Service.GetAsync(draft.Id, None)).ConfirmStatus.Should().Be("DR");
        (await OnHandAsync(m.Item, m.Main)).Should().Be(0m);

        // With the date it is confirmed
        var dated = await Service.UpdateAsync(draft.Id, Request(m, draft.UpdatedAt, Direct(m.Item, 2m)) with { Draft = null }, "lee", None);
        dated.GrDt.Should().Be(GrDt);
        var confirmed = await Service.ConfirmAsync(draft.Id, new ConfirmGoodsReceiptRequest(dated.UpdatedAt), "lee", None);
        confirmed.ConfirmStatus.Should().Be("CF");
        confirmed.GrDt.Should().Be(GrDt);
        (await OnHandAsync(m.Item, m.Main)).Should().Be(2m);
    }
}
