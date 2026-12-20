using Chatter.CQRS;
using Chatter.CQRS.Commands;
using Chatter.CQRS.Context;
using Chatter.SqlChangeFeed;
using System.Text.Json.Serialization;

namespace Chatter.Samples.SqlServer.Aot;

// The Service Broker objects in samples/sqlserver-init.sql.
public static class Broker
{
    public const string Queue = "Samples_Orders_Queue";
    public const string Service = "Samples_Orders_Service";
    public const string InitiatorService = "Samples_Orders_Initiator_Service";
    public const string DeadLetterService = "Samples_Orders_DeadLetter_Service";
}

public sealed class PlaceOrder : ICommand
{
    public required string CustomerId { get; init; }
}

// Maps to dbo.Orders. The change feed requires a public parameterless constructor and settable properties.
public sealed class OrderRow : IMessage
{
    public int Id { get; set; }
    public string CustomerId { get; set; } = "";
    public decimal Total { get; set; }
}

// Every message body the transport (de)serializes: the sent command and the change feed's batch.
[JsonSerializable(typeof(PlaceOrder))]
[JsonSerializable(typeof(ProcessChangeFeedCommand<OrderRow>))]
internal sealed partial class SamplesJsonContext : JsonSerializerContext;

// Completes when this run's order arrives. A message left from an earlier run does not complete it.
public sealed class Signals
{
    public string CustomerId { get; } = $"customer-{Guid.NewGuid():N}";
    public readonly TaskCompletionSource<string> OrderReceived = new();
    public readonly TaskCompletionSource<string> RowInserted = new();
}

public sealed class PlaceOrderHandler(Signals signals) : IMessageHandler<PlaceOrder>
{
    public Task Handle(PlaceOrder message, IMessageHandlerContext context)
    {
        Console.WriteLine($"[service broker] PlaceOrder received: customer={message.CustomerId}");
        if (message.CustomerId == signals.CustomerId)
        {
            signals.OrderReceived.TrySetResult(message.CustomerId);
        }
        return Task.CompletedTask;
    }
}

public sealed class OrderInsertedHandler(Signals signals) : IMessageHandler<RowInsertedEvent<OrderRow>>
{
    public Task Handle(RowInsertedEvent<OrderRow> message, IMessageHandlerContext context)
    {
        Console.WriteLine($"[change feed] row inserted: id={message.Inserted.Id} customer={message.Inserted.CustomerId} total={message.Inserted.Total}");
        if (message.Inserted.CustomerId == signals.CustomerId)
        {
            signals.RowInserted.TrySetResult(message.Inserted.CustomerId);
        }
        return Task.CompletedTask;
    }
}
