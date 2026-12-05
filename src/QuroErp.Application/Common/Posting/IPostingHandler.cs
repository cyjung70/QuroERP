namespace QuroErp.Application.Common.Posting;

/// <summary>
/// Where an outbox event is handled (posting-events.md): an edition with accounting registers its own handler, which replaces the
/// Community one. Community never handles events and leaves processed_at empty.
/// </summary>
public interface IPostingHandler
{
    Task HandleAsync(OutboxEvent outboxEvent, CancellationToken cancellationToken);
}

/// <summary>The Community handler: does nothing.</summary>
public sealed class NoOpPostingHandler : IPostingHandler
{
    public Task HandleAsync(OutboxEvent outboxEvent, CancellationToken cancellationToken) => Task.CompletedTask;
}
