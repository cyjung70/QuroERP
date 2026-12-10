using FluentAssertions;
using QuroErp.Application.Common.Posting;
using QuroErp.Contracts.Mm.StockTransfers;
using QuroErp.Infrastructure.Tests.Common.Persistence;
using QuroErp.Infrastructure.Tests.Common.Posting;

namespace QuroErp.Infrastructure.Tests.Mm.StockTransfers;

/// <summary>Posting events of stock transfers (TASK-CORE-084, posting-events.md).</summary>
public partial class StockTransferServiceTests
{
    [DatabaseFact, Trait("Id", "CORE-084-T01")]
    public async Task Events_CreatePosts_AnEditReversesThenPosts_ADeleteReverses_WithTheStoredMovements()
    {
        await ModeAsync(Deny);
        var m = await MastersAsync();
        await ReceiveAsync(m.Item, 5m, 10m);
        var dto = await Service.CreateAsync(Request(m, m.Second, new SaveStockTransferLineRequest(m.Item, 2m)), "kim", None);
        var updated = await Service.UpdateAsync(
            dto.Header.Id, Request(m, m.Second, new SaveStockTransferLineRequest(m.Item, 1m)) with { UpdatedAt = dto.Header.UpdatedAt }, "lee", None);
        await Service.DeleteAsync(dto.Header.Id, updated.Header.UpdatedAt, "park", None);

        var events = await db.OutboxAsync("TR", dto.Header.Id);

        events.Select(e => (e.EventType, e.EventDt, e.CreatedBy)).Should().Equal(
            (PostingEventTypes.StockTransferPosted, Day, "kim"),
            (PostingEventTypes.StockTransferReversed, Day, "lee"),
            (PostingEventTypes.StockTransferPosted, Day, "lee"),
            (PostingEventTypes.StockTransferReversed, Today, "park"));
        events.Should().OnlyContain(e => e.DocNo == dto.Header.TransferNo && e.ProcessedAt == null && e.CompanyId == db.Company.CompanyId);
        // Each event carries both sides at the stored cost: out of the sending warehouse and into the receiving one
        events.Select(e => (e.Array("movements").Count, e.MovementQty, e.MovementAmount)).Should().Equal(
            (2, 0m, 0m), (2, 0m, 0m), (2, 0m, 0m), (2, 0m, 0m));
        events[0].Array("movements").Select(x => x.GetProperty("qty").GetDecimal()).Should().BeEquivalentTo([-2m, 2m]);
        events[0].Array("movements").Select(x => x.GetProperty("amount").GetDecimal()).Should().BeEquivalentTo([-20m, 20m]);
        events[1].Array("movements").Select(x => x.GetProperty("qty").GetDecimal()).Should().BeEquivalentTo([2m, -2m], "the reversal of the first pair");
        events[2].Array("movements").Select(x => x.GetProperty("qty").GetDecimal()).Should().BeEquivalentTo([-1m, 1m]);
        events[0].Json.TryGetProperty("currencyCode", out _).Should().BeFalse("a transfer has no document currency");
    }

    [DatabaseFact, Trait("Id", "CORE-084-T02")]
    public async Task Events_ASaveThatFails_WritesNone()
    {
        await ModeAsync(Deny);
        var m = await MastersAsync();
        await ReceiveAsync(m.Item, 2m, 10m);
        var before = await CountAsync("SELECT count(*) FROM sys_outbox_event WHERE doc_type = 'TR' AND @Id = @Id", 0);

        await ShouldFailAsync(Request(m, m.Second, new SaveStockTransferLineRequest(m.Item, 3m)), "MM-E-001");

        (await CountAsync("SELECT count(*) FROM sys_outbox_event WHERE doc_type = 'TR' AND @Id = @Id", 0)).Should().Be(before);
    }
}
