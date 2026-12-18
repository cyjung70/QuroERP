using Dapper;
using FluentAssertions;
using Npgsql;
using QuroErp.Application.Common;
using QuroErp.Application.Common.Posting;
using QuroErp.Application.Mm.Inventory;
using QuroErp.Contracts.Common;
using QuroErp.Contracts.Mm.GoodsReceipts;
using QuroErp.Domain.Common;
using QuroErp.Domain.Mm.Inventory;
using QuroErp.Infrastructure.Tests.Common.Persistence;
using QuroErp.Infrastructure.Tests.Common.Posting;

namespace QuroErp.Infrastructure.Tests.Mm.GoodsReceipts;

/// <summary>Taking confirmed goods receipts back to drafts (TASK-CORE-114, BC-BR-607·608·610).</summary>
public partial class GoodsReceiptServiceTests
{
    [DatabaseFact, Trait("Id", "BC-UT-608"), Trait("Id", "BC-UT-610"), Trait("Rule", "BC-BR-608"), Trait("Rule", "BC-BR-610")]
    public async Task Unconfirm_TakesBackTheStockAndPoQty_PairsTheEvents_AndADraftIsBcE602()
    {
        await ModesAsync("DENY", "DENY");
        var m = await MastersAsync();
        var po = await ApprovedPoAsync(m, (m.Item, 10m, 100m, m.Vat10));
        var gr = await Service.CreateAsync(Request(m, PoLine(po.Lines[0], 4m, m.Vat10)), "kim", None);
        gr.CanUnconfirm.Should().BeTrue();

        var stale = () => Service.UnconfirmAsync(gr.Id, new UnconfirmDocumentRequest(gr.UpdatedAt.AddSeconds(-1)), "lee", None);
        await stale.Should().ThrowAsync<ConcurrencyException>();
        var draft = await Service.UnconfirmAsync(gr.Id, new UnconfirmDocumentRequest(gr.UpdatedAt), "lee", None);

        (draft.GrNo, draft.ConfirmStatus, draft.CanUnconfirm).Should().Be((gr.GrNo, "DR", false));
        draft.Lines.Select(l => (l.Seq, l.GrQty)).Should().Equal((1, 4m));
        (await OnHandAsync(m.Item, m.Main)).Should().Be(0m);
        // BC-BR-608: reversed on the receipt's own date
        (await MovementsAsync(gr.GrNo)).Select(x => (x.MovType, x.Qty, x.ReversalDt))
            .Should().Equal(("GR", 4m, (DateOnly?)null), ("GR", -4m, (DateOnly?)GrDt));
        (await Service.OpenPoLinesAsync(m.Vendor, None)).Where(l => l.PoNo == po.PoNo).Select(l => l.RemainingQty).Should().Equal(10m);
        (await db.OutboxAsync("GR", gr.Id)).Select(e => e.EventType)
            .Should().Equal(PostingEventTypes.GoodsReceiptPosted, PostingEventTypes.GoodsReceiptReversed);
        (await CountAsync(
                "SELECT count(*) FROM mm_goods_receipt WHERE id = @Id AND confirm_status = 'DR' AND confirmed_at IS NULL AND confirmed_by IS NULL",
                gr.Id))
            .Should().Be(1);

        // BC-BR-608: a draft is not unconfirmed
        var again = () => Service.UnconfirmAsync(gr.Id, new UnconfirmDocumentRequest(draft.UpdatedAt), "lee", None);
        var conflict = (await again.Should().ThrowAsync<ConflictException>()).Which;
        (conflict.Code, conflict.Args[0]).Should().Be((DocumentConfirmStatus.DraftCode, (object)gr.GrNo));

        // The draft is confirmed again with new lines and receives its stock once more
        var confirmed = await Service.ConfirmAsync(gr.Id, new ConfirmGoodsReceiptRequest(draft.UpdatedAt), "lee", None);
        (confirmed.ConfirmStatus, confirmed.CanUnconfirm).Should().Be(("CF", true));
        (await OnHandAsync(m.Item, m.Main)).Should().Be(4m);
    }

    [DatabaseFact, Trait("Id", "BC-UT-608"), Trait("Rule", "BC-BR-608")]
    public async Task Unconfirm_OfAReceiptWhoseStockWasIssued_IsRefusedByTheNegativeStockCheck_AndChangesNothing()
    {
        await ModesAsync("DENY", "DENY");
        var m = await MastersAsync();
        var gr = await Service.CreateAsync(Request(m, Direct(m.Item, 4m)), "kim", None);
        await PostAsync(new StockMovementRequest(MovementType.Delivery, GrDt.AddDays(1), m.Item, m.Main, -3m, null, "DN-TEST", 1));

        var unconfirm = () => Service.UnconfirmAsync(gr.Id, new UnconfirmDocumentRequest(gr.UpdatedAt), "lee", None);

        await unconfirm.Should().ThrowAsync<DomainException>();
        (await Service.GetAsync(gr.Id, None)).ConfirmStatus.Should().Be("CF");
        (await OnHandAsync(m.Item, m.Main)).Should().Be(1m);
        (await db.OutboxAsync("GR", gr.Id)).Select(e => e.EventType).Should().Equal(PostingEventTypes.GoodsReceiptPosted);
    }

    [DatabaseFact, Trait("Id", "BC-UT-608"), Trait("Id", "BC-UT-610"), Trait("Rule", "BC-BR-608"), Trait("Rule", "BC-BR-610")]
    public async Task Unconfirm_InAClosedInventoryMonth_IsMmE002_AndCanUnconfirmIsFalse()
    {
        await ModesAsync("DENY", "DENY");
        var m = await MastersAsync();
        var gr = await Service.CreateAsync(Request(m, Direct(m.Item, 4m)), "kim", None);
        await using var connection = new NpgsqlConnection(db.ConnectionString);
        var close = await connection.ExecuteScalarAsync<string?>(
            "SELECT close_year_month FROM bc_company WHERE id = @Id", new { Id = db.Company.CompanyId });
        // November (the receipt's month) is closed: December is the first open month
        await connection.ExecuteAsync(
            "UPDATE bc_company SET close_year_month = '202612' WHERE id = @Id", new { Id = db.Company.CompanyId });
        try
        {
            (await Service.GetAsync(gr.Id, None)).CanUnconfirm.Should().BeFalse();
            var unconfirm = () => Service.UnconfirmAsync(gr.Id, new UnconfirmDocumentRequest(gr.UpdatedAt), "lee", None);
            (await unconfirm.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be(InventoryClosing.ClosedMonth);
            (await Service.GetAsync(gr.Id, None)).ConfirmStatus.Should().Be("CF");
        }
        finally
        {
            await connection.ExecuteAsync(
                "UPDATE bc_company SET close_year_month = @Close WHERE id = @Id", new { Close = close, Id = db.Company.CompanyId });
        }
        (await OnHandAsync(m.Item, m.Main)).Should().Be(4m);
    }
}
