using System.Data;

namespace QuroErp.Application.Common.Posting;

/// <summary>sys_outbox_event. Events are only added: never changed or deleted (posting-events.md "규칙").</summary>
public interface IOutboxEventRepository
{
    /// <returns>The new event's id: events are numbered in the order they were written.</returns>
    Task<long> InsertAsync(
        PostingEvent postingEvent, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);
}

/// <summary>A sys_outbox_event row as an <see cref="IPostingHandler"/> receives it. Payload is the JSON text.</summary>
public sealed record OutboxEvent(
    long Id, long CompanyId, string EventType, string DocType, long DocId, string DocNo, DateOnly EventDt, string Payload,
    DateTimeOffset? ProcessedAt, DateTimeOffset CreatedAt, string CreatedBy);
