using Chatter.Aot.Smoke.Tests.Fakes;
using Chatter.CQRS;
using Chatter.CQRS.Commands;
using Chatter.CQRS.Context;
using Chatter.MessageBrokers;
using Chatter.MessageBrokers.Context;
using Chatter.MessageBrokers.Receiving;
using Chatter.MessageBrokers.Routing.Options;
using Chatter.MessageBrokers.Routing.Slips;
using Chatter.MessageBrokers.Sending;
using Chatter.CQRS.Pipeline;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Chatter.Aot.Smoke.Tests;

public sealed class RoutingSlipBehaviorCommand : ICommand
{
}

internal sealed class RecordingBrokeredMessageDispatcher : IBrokeredMessageDispatcher
{
    public string? LastDestination { get; private set; }

    public Task Send<TMessage>(TMessage message, string destinationPath, TransactionContext transactionContext = null!, SendOptions options = null!) where TMessage : ICommand
    {
        LastDestination = destinationPath;
        return Task.CompletedTask;
    }

    public Task Send<TMessage>(TMessage message, TransactionContext transactionContext = null!, SendOptions options = null!) where TMessage : ICommand
        => throw new NotImplementedException();

    public Task Send<TMessage>(TMessage message, string destinationPath, IMessageHandlerContext messageHandlerContext, SendOptions options = null!) where TMessage : ICommand
        => throw new NotImplementedException();

    public Task Send<TMessage>(TMessage message, IMessageHandlerContext messageHandlerContext, SendOptions options = null!) where TMessage : ICommand
        => throw new NotImplementedException();

    public Task Publish<TMessage>(TMessage message, string destinationPath, TransactionContext transactionContext = null!, PublishOptions options = null!) where TMessage : CQRS.Events.IEvent
        => throw new NotImplementedException();

    public Task Publish<TMessage>(TMessage message, TransactionContext transactionContext = null!, PublishOptions options = null!) where TMessage : CQRS.Events.IEvent
        => throw new NotImplementedException();

    public Task Publish<TMessage>(IEnumerable<TMessage> messages, TransactionContext transactionContext = null!, PublishOptions options = null!) where TMessage : CQRS.Events.IEvent
        => throw new NotImplementedException();

    public Task Publish<TMessage>(TMessage message, string destinationPath, IMessageHandlerContext messageHandlerContext, PublishOptions options = null!) where TMessage : CQRS.Events.IEvent
        => throw new NotImplementedException();

    public Task Publish<TMessage>(TMessage message, IMessageHandlerContext messageHandlerContext, PublishOptions options = null!) where TMessage : CQRS.Events.IEvent
        => throw new NotImplementedException();

    public Task Publish<TMessage>(IEnumerable<TMessage> messages, IMessageHandlerContext messageHandlerContext, PublishOptions options = null!) where TMessage : CQRS.Events.IEvent
        => throw new NotImplementedException();

    public Task Forward(InboundBrokeredMessage inboundBrokeredMessage, string forwardDestination, TransactionContext transactionContext)
        => throw new NotImplementedException();

    public Task Forward(string forwardDestination, IMessageBrokerContext context)
        => throw new NotImplementedException();
}

public class RoutingSlipBehaviorAotTests
{
    [Fact]
    public async Task RoutingSlipBehavior_ResolvedThroughWithRoutingSlipBehavior_SendsToNextDestination()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddChatterCqrsWithExplicitHandlers(new ConfigurationBuilder().Build(), pipeline => pipeline.WithRoutingSlipBehavior());
        using var provider = services.BuildServiceProvider();
        var behavior = provider.GetServices<ICommandBehavior<RoutingSlipBehaviorCommand>>().OfType<RoutingSlipBehavior<RoutingSlipBehaviorCommand>>().Single();

        var slip = RoutingSlipBuilder.NewRoutingSlip(Guid.NewGuid())
            .WithRoute("next-destination")
            .Build();
        var sendOptions = new SendOptions().WithRoutingSlip(slip);
        var messageContext = new Dictionary<string, object>
        {
            [MessageContext.RoutingSlip] = sendOptions.MessageContext[MessageContext.RoutingSlip],
        };
        var context = new MessageBrokerContext("message-id", new byte[] { 1 }, messageContext, "receiver-path",
            CancellationToken.None, new JsonBodyConverter());

        var dispatcher = new RecordingBrokeredMessageDispatcher();
        context.Container.Include<IExternalDispatcher>(dispatcher);

        var nextCalled = false;
        Task Next()
        {
            nextCalled = true;
            return Task.CompletedTask;
        }

        await behavior.Handle(new RoutingSlipBehaviorCommand(), context, Next);

        Assert.True(nextCalled);
        Assert.Equal("next-destination", dispatcher.LastDestination);
    }
}
