using Chatter.CQRS.SourceGenerated;
using Chatter.MessageBrokers.Reliability.EntityFramework;
using Chatter.MessageBrokers.Reliability.Outbox;
using Chatter.MessageBrokers.Sending;
using Chatter.MessageBrokers.SqlServiceBroker;
using Chatter.Samples.EntityFramework.Aot;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

// Chatter.MessageBrokers.Reliability.EntityFramework under Native AOT: the Outbox, its polling processor, the Inbox,
// the Unit of Work and the retention purge.
// The default connection string is for the local docker-compose SQL Server only (sa, TrustServerCertificate).
var connectionString = Environment.GetEnvironmentVariable("CHATTER_SAMPLES_SQL")
    ?? "Server=localhost,1433;Database=ChatterSamples;User Id=sa;Password=Chatter_Samples1;TrustServerCertificate=true";

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddDbContext<SamplesDbContext>(o => o.UseSqlServer(connectionString));
builder.Services.AddSingleton<Counters>();

var chatterBuilder = builder.Services.AddChatterCqrsWithExplicitHandlers(builder.Configuration, pipeline => pipeline
    .WithOutboxProcessingBehavior<SamplesDbContext>()
    .WithInboxBehavior<SamplesDbContext>()
    .WithReliabilityRetention<SamplesDbContext>(retention =>
    {
        retention.InboxDeduplicationWindow = TimeSpan.FromHours(1);
        retention.ProcessedOutboxRetention = TimeSpan.FromMilliseconds(1);
        retention.PurgeInterval = TimeSpan.FromSeconds(1);
    }));
GeneratedHandlerRegistration.RegisterAll(chatterBuilder.Services);
chatterBuilder
    .AddMessageBrokersWithExplicitReceivers(mb => mb.AddReliabilityOptions(r => r.WithOutboxPollingProcessor(500)))
    .WithAotJsonSerialization(SamplesJsonContext.Default)
    .AddSqlServiceBroker(ssb => ssb
        .AddSqlServiceBrokerOptions(connectionString)
        .AddQueueReceiver<CreateShipment>(Broker.Queue, deadLetterServicePath: Broker.DeadLetterService)
        .AddQueueReceiver<NotifyCustomer>(Broker.NotifyQueue, deadLetterServicePath: Broker.DeadLetterService));

using var host = builder.Build();
await host.StartAsync();
Console.WriteLine("[startup] EF Core reliability Native AOT sample");

var shipmentId = Guid.NewGuid();
var messageId = $"shipment-{shipmentId:N}";
var counters = host.Services.GetRequiredService<Counters>();
counters.Shipment = shipmentId;

// Two sends with one message id. The Outbox stores both, the polling processor dispatches both, and the Inbox
// handles the message id once.
using (var scope = host.Services.CreateScope())
{
    var dispatcher = scope.ServiceProvider.GetRequiredService<IBrokeredMessageDispatcher>();
    for (var i = 0; i < 2; i++)
    {
        var options = Broker.SendOptions();
        options.MessageId = messageId;
        await dispatcher.Send(new CreateShipment { ShipmentId = shipmentId, OrderId = $"order-{shipmentId:N}" }, Broker.Service, options: options);
    }
    await scope.ServiceProvider.GetRequiredService<SamplesDbContext>().SaveChangesAsync();
    Console.WriteLine($"[outbox] CreateShipment stored twice: message id={messageId}");
}

// Done when the shipment is committed and the purge has removed every processed Outbox row.
// These queries are in the application, so EF Core precompiles them on publish.
var done = false;
var deadline = DateTime.UtcNow.AddSeconds(60);
while (!done && DateTime.UtcNow < deadline)
{
    await Task.Delay(TimeSpan.FromMilliseconds(500));
    using var scope = host.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<SamplesDbContext>();
    done = counters.NotificationsHandled == 1
        && await db.Shipments.AnyAsync(s => s.Id == shipmentId)
        && !await db.Set<OutboxMessage>().AnyAsync();
}

if (done && counters.ShipmentsHandled == 1)
{
    Console.WriteLine($"[success] Outbox, Inbox, Unit of Work and purge complete: shipment={shipmentId}");
}
else
{
    Console.Error.WriteLine($"[failure] done={done} shipmentsHandled={counters.ShipmentsHandled} notificationsHandled={counters.NotificationsHandled}");
    Environment.ExitCode = 1;
}

// Let the receivers commit their receives before the host stops, so nothing is redelivered on the next run.
await Task.Delay(TimeSpan.FromSeconds(1));
await host.StopAsync();
