using Chatter.CQRS.Commands;
using Chatter.CQRS.Events;
using Chatter.CQRS.Queries;
using Chatter.MessageBrokers;
using System.Text.Json.Serialization;

namespace Chatter.Samples.RabbitMq.Aot;

public static class Queues
{
    public const string Exchange = "chatter-samples-aot";
    public const string Ping = "chatter-samples-ping-aot";
    public const string PingDeadLetter = "chatter-samples-ping-aot-deadletter";
    public const string Orders = "chatter-samples-orders-aot";
    public const string Pack = "chatter-samples-pack-aot";
    public const string Label = "chatter-samples-label-aot";
    public const string Poison = "chatter-samples-poison-aot";
    public const string PoisonDeadLetter = "chatter-samples-poison-aot-deadletter";
    public const string DeadLetter = "chatter-samples-aot-deadletter";
}

// The source generator registers this receiver from the attribute.
[BrokeredMessage(sendingPath: Queues.Ping, receivingPath: Queues.Ping, deadletterQueueName: Queues.PingDeadLetter)]
public sealed class PingSent : ICommand
{
    public required string Payload { get; init; }
}

public sealed class OrderPlaced : IEvent
{
    public required string OrderId { get; init; }
}

public sealed class PackShipment : ICommand
{
    public required string OrderId { get; init; }
}

public sealed class PoisonPill : ICommand
{
    public required string Reason { get; init; }
}

public sealed class GetShipmentSteps : IQuery<int>
{
}

// Every message body that goes on the wire must be declared here for Native AOT.
[JsonSerializable(typeof(PingSent))]
[JsonSerializable(typeof(OrderPlaced))]
[JsonSerializable(typeof(PackShipment))]
[JsonSerializable(typeof(PoisonPill))]
internal sealed partial class SampleJsonContext : JsonSerializerContext;
