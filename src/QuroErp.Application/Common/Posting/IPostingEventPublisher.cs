using System.Data;
using QuroErp.Application.Common.Auth;

namespace QuroErp.Application.Common.Posting;

/// <summary>
/// Writes posting events (posting-events.md). A business service calls it inside its save transaction, so an event exists only
/// when the save commits. The Community implementation adds a row to sys_outbox_event; Community screens, APIs and reports never
/// read it.
/// </summary>
public interface IPostingEventPublisher
{
    Task PublishAsync(PostingEvent postingEvent, string user, IDbTransaction transaction, CancellationToken cancellationToken);
}

/// <summary>
/// The Community publisher: one sys_outbox_event row per event, in the signed-in company. Before writing it finishes the lines
/// (posting-events.md 5.1): SERVICE items, source headers, partner and base currency amounts.
/// </summary>
public sealed class OutboxPostingEventPublisher(
    IOutboxEventRepository outbox, IPostingReferenceRepository references, ICompanyContext company) : IPostingEventPublisher
{
    public async Task PublishAsync(PostingEvent postingEvent, string user, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(postingEvent);
        var companyId = company.CompanyId;
        var read = await references.ReadAsync(PostingLines.Query(postingEvent.Payload), companyId, transaction, cancellationToken);
        await outbox.InsertAsync(
            postingEvent with { Payload = PostingLines.Complete(postingEvent.Payload, read) }, user, companyId, transaction, cancellationToken);
    }
}

/// <summary>What the publisher reads to finish the payload lines, in the company and the caller's transaction.</summary>
public interface IPostingReferenceRepository
{
    Task<PostingReferences> ReadAsync(PostingReferenceQuery query, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);
}
