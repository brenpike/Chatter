using Chatter.CQRS.SourceGenerated;
using Chatter.MessageBrokers.Routing.Options;
using Chatter.MessageBrokers.Sending;
using Chatter.MessageBrokers.SqlServiceBroker;
using Chatter.Samples.EntityFramework.Aot;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

// Chatter.MessageBrokers.Reliability.EntityFramework's Unit of Work under Native AOT: CreateShipment is sent over
// Service Broker, received by this process, and its handler adds a Shipment that the Unit of Work commits.
// The Inbox, Outbox and retention purge are not used: they fail under Native AOT (see samples/README.md).
// The default connection string is for the local docker-compose SQL Server only (sa, TrustServerCertificate).
var connectionString = Environment.GetEnvironmentVariable("CHATTER_SAMPLES_SQL")
    ?? "Server=localhost,1433;Database=ChatterSamples;User Id=sa;Password=Chatter_Samples1;TrustServerCertificate=true";

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddDbContext<SamplesDbContext>(o => o.UseSqlServer(connectionString));

var chatterBuilder = builder.Services.AddChatterCqrsWithExplicitHandlers(builder.Configuration,
    pipeline => pipeline.WithUnitOfWorkBehavior<SamplesDbContext>());
GeneratedHandlerRegistration.RegisterAll(chatterBuilder.Services);
chatterBuilder
    .AddMessageBrokersWithExplicitReceivers()
    .WithAotJsonSerialization(SamplesJsonContext.Default)
    .AddSqlServiceBroker(ssb => ssb
        .AddSqlServiceBrokerOptions(connectionString)
        .AddQueueReceiver<CreateShipment>(Broker.Queue, deadLetterServicePath: Broker.DeadLetterService));

using var host = builder.Build();
await host.StartAsync();
Console.WriteLine("[startup] EF Core Unit of Work Native AOT sample");

var shipmentId = Guid.NewGuid();
var orderId = $"order-{Guid.NewGuid():N}";

using (var scope = host.Services.CreateScope())
{
    var options = new SendOptions();
    options.WithMessageContext(SSBMessageContext.ServiceName, Broker.InitiatorService);
    options.WithMessageContext(SSBMessageContext.ServiceContractName, ServicesMessageTypes.ChatterServiceContract);
    options.WithMessageContext(SSBMessageContext.MessageTypeName, ServicesMessageTypes.ChatterBrokeredMessageType);

    var dispatcher = scope.ServiceProvider.GetRequiredService<IBrokeredMessageDispatcher>();
    Console.WriteLine($"[send] CreateShipment: shipment={shipmentId}");
    await dispatcher.Send(new CreateShipment { ShipmentId = shipmentId, OrderId = orderId }, Broker.Service, options: options);
}

// Poll until the Unit of Work has committed. This query is precompiled on publish.
var committed = false;
var deadline = DateTime.UtcNow.AddSeconds(30);
while (!committed && DateTime.UtcNow < deadline)
{
    await Task.Delay(TimeSpan.FromMilliseconds(250));
    using var scope = host.Services.CreateScope();
    committed = await scope.ServiceProvider.GetRequiredService<SamplesDbContext>().Shipments
        .AnyAsync(s => s.Id == shipmentId && s.OrderId == orderId);
}

if (committed)
{
    Console.WriteLine($"[success] Unit of Work committed shipment={shipmentId}");
}
else
{
    Console.Error.WriteLine("[failure] timed out waiting for the Unit of Work to commit the shipment");
    Environment.ExitCode = 1;
}

// Let the receiver commit its receive before the host stops, so nothing is redelivered on the next run.
await Task.Delay(TimeSpan.FromSeconds(1));
await host.StopAsync();
