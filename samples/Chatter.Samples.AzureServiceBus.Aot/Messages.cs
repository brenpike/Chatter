using Chatter.CQRS;
using Chatter.CQRS.Commands;
using Chatter.CQRS.Context;
using Chatter.CQRS.Events;
using Chatter.MessageBrokers;
using System.Text.Json.Serialization;

namespace Chatter.Samples.AzureServiceBus.Aot;

// Entity names match samples/asb-emulator-config.json.
public static class Entities
{
    public const string OrdersQueue = "chatter-samples-orders";
    public const string CartsSessionQueue = "chatter-samples-carts";
    public const string ShipmentsTopic = "chatter-samples-shipments";
    public const string AuditSubscription = "audit";
}

// Source-generated receiver: GeneratedReceiverRegistration reads this attribute at build time.
[BrokeredMessage(sendingPath: Entities.OrdersQueue, receivingPath: Entities.OrdersQueue)]
public sealed class PlaceOrder : ICommand
{
    public required string OrderId { get; init; }
}

// Explicit receivers: AddTopicSubscription<T> and AddSessionQueueReceiver<T> in Program.cs.
// AddReceiver rejects a type that also carries [BrokeredMessage], so these carry none.
public sealed class OrderShipped : IEvent
{
    public required string OrderId { get; init; }
}

public sealed class UpdateCart : ICommand
{
    public required string CartId { get; init; }
}

[JsonSerializable(typeof(PlaceOrder))]
[JsonSerializable(typeof(OrderShipped))]
[JsonSerializable(typeof(UpdateCart))]
internal sealed partial class SampleJsonContext : JsonSerializerContext;

public sealed class Signals
{
    public readonly TaskCompletionSource Queue = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public readonly TaskCompletionSource Topic = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public readonly TaskCompletionSource Session = new(TaskCreationOptions.RunContinuationsAsynchronously);
}

public sealed class PlaceOrderHandler(Signals signals) : IMessageHandler<PlaceOrder>
{
    public Task Handle(PlaceOrder message, IMessageHandlerContext context)
    {
        Console.WriteLine($"[queue] PlaceOrder: order={message.OrderId}");
        signals.Queue.TrySetResult();
        return Task.CompletedTask;
    }
}

public sealed class OrderShippedHandler(Signals signals) : IMessageHandler<OrderShipped>
{
    public Task Handle(OrderShipped message, IMessageHandlerContext context)
    {
        Console.WriteLine($"[topic] OrderShipped: order={message.OrderId}");
        signals.Topic.TrySetResult();
        return Task.CompletedTask;
    }
}

public sealed class UpdateCartHandler(Signals signals) : IMessageHandler<UpdateCart>
{
    public Task Handle(UpdateCart message, IMessageHandlerContext context)
    {
        Console.WriteLine($"[session] UpdateCart: cart={message.CartId}");
        signals.Session.TrySetResult();
        return Task.CompletedTask;
    }
}
