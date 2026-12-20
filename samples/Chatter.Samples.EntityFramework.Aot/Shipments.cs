using Chatter.CQRS;
using Chatter.CQRS.Commands;
using Chatter.CQRS.Context;
using Microsoft.EntityFrameworkCore;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Serialization;

namespace Chatter.Samples.EntityFramework.Aot;

// The Service Broker objects in samples/sqlserver-init.sql.
public static class Broker
{
    public const string Queue = "Samples_Shipments_Queue";
    public const string Service = "Samples_Shipments_Service";
    public const string InitiatorService = "Samples_Orders_Initiator_Service";
    public const string DeadLetterService = "Samples_Orders_DeadLetter_Service";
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
}

public sealed class CreateShipment : ICommand
{
    public required Guid ShipmentId { get; init; }
    public required string OrderId { get; init; }
}

[JsonSerializable(typeof(CreateShipment))]
internal sealed partial class SamplesJsonContext : JsonSerializerContext;

// Runs inside the Unit of Work: no SaveChangesAsync here. The Unit of Work saves and commits when the handler returns.
public sealed class CreateShipmentHandler(SamplesDbContext db) : IMessageHandler<CreateShipment>
{
    public Task Handle(CreateShipment message, IMessageHandlerContext context)
    {
        db.Shipments.Add(new Shipment { Id = message.ShipmentId, OrderId = message.OrderId });
        Console.WriteLine($"[service broker] CreateShipment received: shipment={message.ShipmentId} order={message.OrderId}");
        return Task.CompletedTask;
    }
}
