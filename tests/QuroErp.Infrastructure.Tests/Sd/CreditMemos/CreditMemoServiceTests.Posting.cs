using FluentAssertions;
using QuroErp.Application.Common.Posting;
using QuroErp.Infrastructure.Tests.Common.Persistence;
using QuroErp.Infrastructure.Tests.Common.Posting;

namespace QuroErp.Infrastructure.Tests.Sd.CreditMemos;

/// <summary>Posting events of Credit Memos (TASK-CORE-084, posting-events.md).</summary>
public partial class CreditMemoServiceTests
{
    [DatabaseFact, Trait("Id", "CORE-084-T09")]
    public async Task Events_CarryTheStoredNegativeAmounts_AndAnEditVoidsBeforePosting_AndADeleteVoids()
    {
        var m = await MastersAsync();
        var cm = await Service.CreateAsync(Request(m, Line(m.Service, 1m, 30m, m.NoTax)), "kim", None);
        var saved = await Service.UpdateAsync(cm.Id, Saved(cm, Keep(cm.Lines[0]), Line(m.Service, 1m, 20m, m.NoTax)), "lee", None);
        await Service.DeleteAsync(cm.Id, saved.UpdatedAt, "park", None);

        var events = await db.OutboxAsync("CM", cm.Id);

        events.Select(e => (e.EventType, e.Decimal("totalAmt"), e.CreatedBy)).Should().Equal(
            (PostingEventTypes.SalesInvoicePosted, -30m, "kim"),
            (PostingEventTypes.SalesInvoiceVoided, -30m, "lee"),
            (PostingEventTypes.SalesInvoicePosted, -50m, "lee"),
            (PostingEventTypes.SalesInvoiceVoided, -50m, "park"));
        // posting-events.md 5.1: service item lines are SERVICE, and the tax of the one tax code is one TAX line on the negative supply
        events[2].Lines(PostingTxItems.Service).Select(l => l.GetProperty("amt").GetDecimal()).Should().Equal(-30m, -20m);
        events[2].Lines(PostingTxItems.Tax).Select(l => (l.Long("taxCodeId"), l.Decimal("taxBaseAmt"), l.Decimal("amt"))).Should().Equal(
            ((long?)m.NoTax, (decimal?)-50m, (decimal?)0m));
        events[2].Array("lines").Should().HaveCount(3);
        events.Should().OnlyContain(e => e.DocNo == cm.DnNo && e.EventDt == cm.DnDt && e.Array("movements").Count == 0);
    }
}
