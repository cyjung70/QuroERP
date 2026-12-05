using FluentAssertions;
using QuroErp.Application.Common.Posting;
using QuroErp.Infrastructure.Tests.Common.Persistence;
using QuroErp.Infrastructure.Tests.Common.Posting;
using QuroErp.Contracts.Sd.Assemblies;

namespace QuroErp.Infrastructure.Tests.Sd.Assemblies;

/// <summary>Posting events of assemblies (TASK-CORE-084): the components as a goods issue, the set as a goods receipt.</summary>
public partial class AssemblyServiceTests
{
    [DatabaseFact, Trait("Id", "CORE-084-T10")]
    public async Task Events_AnAssemblyIssuesTheComponentsAndReceivesTheSetAtTheSameCost_AndAVoidReversesBoth()
    {
        await ModeAsync(Deny);
        var m = await MastersAsync();
        await ReceiveAsync(m.C1, 20m, 50m);
        await ReceiveAsync(m.C2, 10m, 30m);
        var assembly = await Service.AssembleAsync(new SaveAssemblyRequest(m.Set, 3m, Day, m.Main, null), "kim", None);
        await Service.VoidAsync(assembly.Id, new VoidAssemblyRequest(await UpdatedAtAsync(assembly.Id)), "lee", None);

        var events = await db.OutboxAsync("AS", assembly.Id);

        events.Select(e => e.EventType).Should().Equal(
            PostingEventTypes.GoodsIssuePosted, PostingEventTypes.GoodsReceiptPosted, PostingEventTypes.GoodsIssueReversed,
            PostingEventTypes.GoodsReceiptReversed);
        var (issue, receipt) = (events[0].MovementAmount, events[1].MovementAmount);
        (issue, receipt).Should().Be((-receipt, receipt), "the set takes the cost of its components");
        receipt.Should().BePositive();
        events[1].Array("movements").Single().GetProperty("itemId").GetInt64().Should().Be(m.Set);
        (events[2].MovementAmount, events[3].MovementAmount).Should().Be((receipt, -receipt));
        events.Should().OnlyContain(e => e.DocNo == assembly.AssemblyNo);
    }
}
