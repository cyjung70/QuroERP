using FluentAssertions;
using QuroErp.Application.Common.Persistence;
using QuroErp.Application.Common.Posting;
using QuroErp.Infrastructure.Tests.Common.Auth;
using QuroErp.Infrastructure.Tests.Common.Persistence;

namespace QuroErp.Infrastructure.Tests.Common.Posting;

/// <summary>sys_outbox_event through the Community publisher on real PostgreSQL (TASK-CORE-084, posting-events.md).</summary>
public class OutboxEventRepositoryTests(AuthSchemaFixture db) : IClassFixture<AuthSchemaFixture>
{
    private static readonly CancellationToken None = CancellationToken.None;

    private static PostingEvent Event(long docId) => new(
        PostingEventTypes.ReceiptPosted, "CR", docId, "CR2612000001", new DateOnly(2026, 12, 5), new PostingPayload(
            7, "USD", 1m, null, null, 12.5m, null, [new PostingLine(1, null, 9, null, null, 12.5m, DcAmt: 0.5m)], []));

    [DatabaseFact, Trait("Id", "CORE-084-T12")]
    public async Task AnEvent_IsWrittenInTheCompany_OnlyWhenTheTransactionCommits()
    {
        await using (var rolledBack = await db.Get<IUnitOfWorkFactory>().BeginAsync(None))
        {
            await db.Publisher().PublishAsync(Event(-1), "kim", rolledBack.Transaction, None);
        }
        await using (var committed = await db.Get<IUnitOfWorkFactory>().BeginAsync(None))
        {
            await db.Publisher().PublishAsync(Event(-2), "kim", committed.Transaction, None);
            await committed.CommitAsync(None);
        }

        (await db.OutboxAsync("CR", -1)).Should().BeEmpty("the save rolled back");
        var row = (await db.OutboxAsync("CR", -2)).Single();
        (row.CompanyId, row.EventType, row.DocNo, row.EventDt, row.CreatedBy, row.ProcessedAt)
            .Should().Be((db.Company.CompanyId, PostingEventTypes.ReceiptPosted, "CR2612000001", new DateOnly(2026, 12, 5), "kim", (DateTime?)null));
    }

    [DatabaseFact, Trait("Id", "CORE-084-T13")]
    public async Task ThePayload_IsCamelCaseJson_WithoutTheValuesTheDocumentDoesNotHave()
    {
        await using (var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None))
        {
            await db.Publisher().PublishAsync(Event(-3), "kim", uow.Transaction, None);
            await uow.CommitAsync(None);
        }

        var json = (await db.OutboxAsync("CR", -3)).Single().Json;

        json.EnumerateObject().Select(p => p.Name).Should().BeEquivalentTo(["partnerId", "currencyCode", "exchangeRate", "totalAmt", "lines", "movements"], "jsonb keeps keys in its own order");
        json.GetProperty("lines")[0].EnumerateObject().Select(p => p.Name).Should().BeEquivalentTo(
            ["seq", "documentId", "amt", "dcAmt", "sourceLineId", "partnerId", "baseAmt"],
            "a line without a source line still names it (null); the publisher adds the payload's partner and the base amount");
        json.GetProperty("totalAmt").GetDecimal().Should().Be(12.5m);
    }
}
