using System.Data;
using QuroErp.Domain.Mm.Inventory;

namespace QuroErp.Application.Common.Posting;

/// <summary>Helpers the business services share to write their posting events (posting-events.md).</summary>
public static class PostingEvents
{
    /// <summary>Writes the events in the given order, skipping nulls: a reversal comes before the new event (posting-events.md "규칙").</summary>
    public static async Task PublishAllAsync(
        this IPostingEventPublisher publisher, IEnumerable<PostingEvent?> events, string user, IDbTransaction transaction,
        CancellationToken cancellationToken)
    {
        foreach (var postingEvent in events.OfType<PostingEvent>())
        {
            await publisher.PublishAsync(postingEvent, user, transaction, cancellationToken);
        }
    }

    /// <summary>
    /// The business date of a reversal: the date of its reversal movements (an edit reverses on the original dates, a delete or
    /// void on today or the document date, MM-BR-601), or the document date when no stock moved.
    /// </summary>
    public static DateOnly ReversalDt(IReadOnlyList<GoodsMovement> reversals, DateOnly documentDt) =>
        reversals.Count == 0 ? documentDt : reversals.Max(m => m.DocumentDt);

    /// <summary>The business date of a delete or void: today, or the document date when that is later (like its stock reversal).</summary>
    public static DateOnly ReversalDt(DateOnly today, DateOnly documentDt) => today < documentDt ? documentDt : today;
}
