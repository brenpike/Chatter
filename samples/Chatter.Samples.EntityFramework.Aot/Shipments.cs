using Chatter.CQRS;
using Chatter.CQRS.Commands;
using Chatter.CQRS.Context;
using Chatter.MessageBrokers.Reliability.EntityFramework;
using Chatter.MessageBrokers.Routing.Options;
using Chatter.MessageBrokers.SqlServiceBroker;
using Microsoft.EntityFrameworkCore;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Serialization;

namespace Chatter.Samples.EntityFramework.Aot;

// The Service Broker objects in samples/sqlserver-init.sql.
public static class Broker
{
    public const string Queue = "Samples_Shipments_Queue";
    public const string Service = "Samples_Shipments_Service";
    public const string NotifyQueue = "Samples_Orders_Queue";
    public const string NotifyService = "Samples_Orders_Service";
    public const string InitiatorService = "Samples_Orders_Initiator_Service";
    public const string DeadLetterService = "Samples_Orders_DeadLetter_Service";

    public static SendOptions SendOptions()
    {
        var options = new SendOptions();
        options.WithMessageContext(SSBMessageContext.ServiceName, InitiatorService);
        options.WithMessageContext(SSBMessageContext.ServiceContractName, ServicesMessageTypes.ChatterServiceContract);
        options.WithMessageContext(SSBMessageContext.MessageTypeName, ServicesMessageTypes.ChatterBrokeredMessageType);
        return options;
    }
}

public sealed class Shipment
{
    public Guid Id { get; set; }
    public string OrderId { get; set; } = "";
}

public sealed class SamplesDbContext : DbContext
{
    // EF Core marks every DbContext constructor RequiresUnreferencedCode and RequiresDynamicCode. The csproj sets
    // EFOptimizeContext, so the publish generates the compiled model and precompiled queries that Native AOT needs.
    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Compiled model and precompiled queries are generated on publish.")]
    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Compiled model and precompiled queries are generated on publish.")]
    public SamplesDbContext(DbContextOptions<SamplesDbContext> options) : base(options)
    {
    }

    public DbSet<Shipment> Shipments => Set<Shipment>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfiguration(new InboxMessageConfiguration());
        modelBuilder.ApplyConfiguration(new OutboxMessageConfiguration());
    }
}

public sealed class CreateShipment : ICommand
{
    public required Guid ShipmentId { get; init; }
    public required string OrderId { get; init; }
}

public sealed class NotifyCustomer : ICommand
{
    public required Guid ShipmentId { get; init; }
}

// Counts only this run's shipment, so a message left from an earlier run does not change the result.
public sealed class Counters
{
    public Guid Shipment;
    public int ShipmentsHandled;
    public int NotificationsHandled;
}

[JsonSerializable(typeof(CreateShipment))]
[JsonSerializable(typeof(NotifyCustomer))]
internal sealed partial class SamplesJsonContext : JsonSerializerContext;

// Runs inside the Inbox and the Unit of Work: no SaveChangesAsync here. The Unit of Work saves the Shipment, the
// Inbox marker and the NotifyCustomer Outbox row in one transaction when the handler returns.
public sealed class CreateShipmentHandler(SamplesDbContext db, Counters counters) : IMessageHandler<CreateShipment>
{
    public async Task Handle(CreateShipment message, IMessageHandlerContext context)
    {
        if (message.ShipmentId == counters.Shipment)
        {
            Interlocked.Increment(ref counters.ShipmentsHandled);
        }
        db.Shipments.Add(new Shipment { Id = message.ShipmentId, OrderId = message.OrderId });
        Console.WriteLine($"[inbox] CreateShipment handled: shipment={message.ShipmentId}");
        await context.Send(new NotifyCustomer { ShipmentId = message.ShipmentId }, Broker.NotifyService, Broker.SendOptions());
    }
}

public sealed class NotifyCustomerHandler(Counters counters) : IMessageHandler<NotifyCustomer>
{
    public Task Handle(NotifyCustomer message, IMessageHandlerContext context)
    {
        if (message.ShipmentId == counters.Shipment)
        {
            Interlocked.Increment(ref counters.NotificationsHandled);
        }
        Console.WriteLine($"[outbox] NotifyCustomer received: shipment={message.ShipmentId}");
        return Task.CompletedTask;
    }
}
