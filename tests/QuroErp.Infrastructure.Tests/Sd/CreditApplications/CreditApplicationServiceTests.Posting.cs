using FluentAssertions;
using QuroErp.Application.Common.Posting;
using QuroErp.Infrastructure.Tests.Common.Persistence;
using QuroErp.Contracts.Sd.CreditApplications;
using QuroErp.Infrastructure.Tests.Common.Posting;

namespace QuroErp.Infrastructure.Tests.Sd.CreditApplications;

/// <summary>Posting events of Credit Memo applications (TASK-CORE-084, posting-events.md).</summary>
public partial class CreditApplicationServiceTests
{
    [DatabaseFact, Trait("Id", "CORE-084-T11")]
    public async Task Events_ASavePostsTheApplication_ASaveWithoutChangesWritesNone_AndTakingALineBackReversesThenPostsWhatStays()
    {
        var m = await MastersAsync();
        var invoice = await InvoiceAsync(m, 100m);
        var first = await CreditMemoAsync(m, 30m);
        var second = await CreditMemoAsync(m, 20m);
        var window = await Service.GetAsync(invoice, C, None);

        var applied = await Service.SaveAsync(invoice, C, Save(window, Line(first.Id, 30m), Line(second.Id, 20m)), "kim", None);
        var same = await Service.SaveAsync(
            invoice, C, Save(applied, [.. applied.Lines.Select(l => new SaveCreditApplicationLineRequest(l.Id, l.CreditMemoId, l.ClsAmt))]), "kim", None);
        await Service.SaveAsync(
            invoice, C, Save(same, new SaveCreditApplicationLineRequest(applied.Lines[0].Id, applied.Lines[0].CreditMemoId, applied.Lines[0].ClsAmt)),
            "lee", None);

        var events = await db.OutboxAsync("DN", invoice);

        events.Select(e => (e.EventType, e.Decimal("totalAmt"), e.CreatedBy)).Should().Equal(
            (PostingEventTypes.ClearingPosted, 50m, "kim"),
            (PostingEventTypes.ClearingReversed, 50m, "lee"),
            (PostingEventTypes.ClearingPosted, 30m, "lee"));
        events[0].Array("lines").Select(l => (l.GetProperty("documentId").GetInt64(), l.GetProperty("amt").GetDecimal()))
            .Should().Equal((first.Id, 30m), (second.Id, 20m));
        events.Should().OnlyContain(e => e.Json.GetProperty("partnerId").GetInt64() == m.Customer);
    }
}
