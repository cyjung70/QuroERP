using System.Data;
using QuroErp.Application.Common.Posting;

namespace QuroErp.Application.Tests.Common.Posting;

/// <summary>Keeps the posting events a service writes, in order, without a database.</summary>
internal sealed class RecordingPostingPublisher : IPostingEventPublisher
{
    public List<PostingEvent> Events { get; } = [];

    public Task PublishAsync(PostingEvent postingEvent, string user, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        Events.Add(postingEvent);
        return Task.CompletedTask;
    }
}
