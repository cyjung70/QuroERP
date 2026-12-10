using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using QuroErp.Application;
using QuroErp.Application.Common.Posting;

namespace QuroErp.Infrastructure.Tests.Common.Posting;

/// <summary>posting-events.md: the Community handler does nothing, and a handler registered later replaces it (TASK-CORE-084).</summary>
public class PostingRegistrationTests
{
    [Fact, Trait("Id", "CORE-084-T14")]
    public void TheCommunityHandler_IsTheNoOp_AndDoesNothing()
    {
        using var provider = new ServiceCollection().AddApplication().BuildServiceProvider();

        var handler = provider.GetRequiredService<IPostingHandler>();

        handler.Should().BeOfType<NoOpPostingHandler>();
        handler.HandleAsync(Row(), CancellationToken.None).IsCompletedSuccessfully.Should().BeTrue();
    }

    [Fact, Trait("Id", "CORE-084-T14")]
    public void AnotherHandlerOrPublisher_RegisteredLater_IsTheOneUsed()
    {
        using var provider = new ServiceCollection().AddApplication()
            .AddSingleton<IPostingHandler, CountingHandler>()
            .AddScoped<IPostingEventPublisher, NoPublisher>()
            .BuildServiceProvider();
        using var scope = provider.CreateScope();

        provider.GetRequiredService<IPostingHandler>().Should().BeOfType<CountingHandler>();
        scope.ServiceProvider.GetRequiredService<IPostingEventPublisher>().Should().BeOfType<NoPublisher>();
    }

    private static OutboxEvent Row() =>
        new(1, 1, PostingEventTypes.MonthClosed, "CL", 1, "202611", new DateOnly(2026, 11, 30), "{}", null, DateTimeOffset.UnixEpoch, "kim");

    private sealed class CountingHandler : IPostingHandler
    {
        public int Count { get; private set; }

        public Task HandleAsync(OutboxEvent outboxEvent, CancellationToken cancellationToken)
        {
            Count++;
            return Task.CompletedTask;
        }
    }

    private sealed class NoPublisher : IPostingEventPublisher
    {
        public Task PublishAsync(PostingEvent postingEvent, string user, System.Data.IDbTransaction transaction, CancellationToken cancellationToken) =>
            Task.CompletedTask;
    }
}
