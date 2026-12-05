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

/// <summary>The Community publisher: one sys_outbox_event row per event, in the signed-in company.</summary>
public sealed class OutboxPostingEventPublisher(IOutboxEventRepository outbox, ICompanyContext company) : IPostingEventPublisher
{
    public Task PublishAsync(PostingEvent postingEvent, string user, IDbTransaction transaction, CancellationToken cancellationToken) =>
        outbox.InsertAsync(postingEvent, user, company.CompanyId, transaction, cancellationToken);
}
