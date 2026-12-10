using FluentAssertions;
using QuroErp.Application.Common.Posting;
using QuroErp.Infrastructure.Tests.Common.Persistence;
using QuroErp.Infrastructure.Tests.Common.Posting;

namespace QuroErp.Infrastructure.Tests.Mm.VendorReturns;

/// <summary>Posting events of vendor returns and their Debit Memos (TASK-CORE-084, posting-events.md).</summary>
public partial class VendorReturnServiceTests
{
    [DatabaseFact, Trait("Id", "CORE-084-T04")]
    public async Task Events_PostTheIssueAndTheDebitMemo_AndAVoidReversesBoth()
    {
        var m = await MastersAsync();
        var gr = await ReceiveAsync(m, GrDt, (m.Item, 10m));
        await InvoiceAsync(m, "events", InvoiceDt, (gr.Lines[0], 10m, 110m));
        var created = await Service.CreateAsync(Request(gr, ReturnDt, (gr.Lines[0], 4m)), "kim", None);
        var saved = await Service.GetAsync(created.VendorReturnId, None);
        await Service.VoidAsync(saved.VendorReturnId, saved.UpdatedAt, "lee", None);

        var issue = await db.OutboxAsync("VR", created.VendorReturnId);
        var memo = await db.OutboxAsync("VI", created.DebitMemoId!.Value);

        issue.Select(e => (e.EventType, e.EventDt)).Should().Equal(
            (PostingEventTypes.GoodsIssuePosted, ReturnDt), (PostingEventTypes.GoodsIssueReversed, Today));
        issue[0].Array("movements").Single().GetProperty("qty").GetDecimal().Should().Be(-4m);
        issue[1].Array("movements").Single().GetProperty("qty").GetDecimal().Should().Be(4m);
        memo.Select(e => (e.EventType, e.EventDt, e.Decimal("totalAmt"))).Should().Equal(
            (PostingEventTypes.SupplierInvoicePosted, ReturnDt, (decimal?)-484m), (PostingEventTypes.SupplierInvoiceReversed, Today, (decimal?)-484m));
        memo[0].Array("movements").Single().GetProperty("amount").GetDecimal().Should().Be(-40m);
        memo.Should().OnlyContain(e => e.DocNo == created.DebitMemoNo);
    }
}
