using Chatter.CQRS;
using Chatter.CQRS.Commands;
using Chatter.CQRS.Context;
using Chatter.MessageBrokers;
using System.Text.Json.Serialization;

namespace Chatter.Samples.RabbitMq.Aot;

public static class PingQueue
{
    public const string Name = "chatter-samples-ping-aot";
    public const string DeadLetterName = "chatter-samples-ping-aot-deadletter";
}

// No infrastructureType: BrokeredMessageAttribute's constructor argument must be a compile-time
// constant, and RabbitMqMessageContext.InfrastructureType is `static readonly`, not `const` — it
// can't be referenced here. ReceiverOptions.InfrastructureType falls back to whichever single
// infrastructure is registered when left unset, which is RabbitMQ in this sample.
[BrokeredMessage(sendingPath: PingQueue.Name, receivingPath: PingQueue.Name, deadletterQueueName: PingQueue.DeadLetterName)]
public sealed class PingSent : ICommand
{
    public required string Payload { get; init; }
}

// Source-generated type metadata for PingSent. WithAotJsonSerialization adds it to Chatter's
// serializer, ahead of Chatter's own context, so the RabbitMQ transport (de)serializes the message
// body without runtime reflection under Native AOT.
[JsonSerializable(typeof(PingSent))]
internal sealed partial class PingSentJsonContext : JsonSerializerContext;

public sealed class PingReceived
{
    public readonly TaskCompletionSource<string> Received = new();
}

public sealed class PingSentHandler(PingReceived signal) : IMessageHandler<PingSent>
{
    public Task Handle(PingSent message, IMessageHandlerContext context)
    {
        Console.WriteLine($"[received] PingSent: payload={message.Payload}");
        signal.Received.TrySetResult(message.Payload);
        return Task.CompletedTask;
    }
}
