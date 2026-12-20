using Chatter.CQRS.SourceGenerated;
using Chatter.MessageBrokers.Routing.Options;
using Chatter.MessageBrokers.Sending;
using Chatter.MessageBrokers.SourceGenerated;
using Chatter.Samples.AzureServiceBus.Aot;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

// Local-development-only: the emulator's fixed key. The emulator's AMQP port is mapped to 5673,
// so it does not collide with the RabbitMQ sample.
var connectionString = Environment.GetEnvironmentVariable("CHATTER_SAMPLES_ASB_CONNECTION_STRING")
    ?? "Endpoint=sb://localhost:5673;SharedAccessKeyName=RootManageSharedAccessKey;SharedAccessKey=SAS_KEY_VALUE;UseDevelopmentEmulator=true;";

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddSingleton<Signals>();

var chatterBuilder = builder.Services.AddChatterCqrsWithExplicitHandlers(builder.Configuration);
GeneratedHandlerRegistration.RegisterAll(chatterBuilder.Services);
chatterBuilder
    .AddMessageBrokersWithExplicitReceivers()
    .WithAotJsonSerialization(SampleJsonContext.Default);
// Register the generated receivers before AddAzureServiceBus, which folds the receivers registered so far
// into its own receiver registry.
GeneratedReceiverRegistration.RegisterAll(chatterBuilder.Services);
chatterBuilder.AddAzureServiceBus(asb => asb
    .WithConnectionString(connectionString)
    .AddTopicSubscription<OrderShipped>(Entities.ShipmentsTopic, Entities.AuditSubscription)
    .AddSessionQueueReceiver<UpdateCart>(Entities.CartsSessionQueue));

using var host = builder.Build();
await host.StartAsync();

using (var scope = host.Services.CreateScope())
{
    var dispatcher = scope.ServiceProvider.GetRequiredService<IBrokeredMessageDispatcher>();
    await dispatcher.Send(new PlaceOrder { OrderId = "order-1" }, Entities.OrdersQueue);
    await dispatcher.Publish(new OrderShipped { OrderId = "order-1" }, Entities.ShipmentsTopic);
    // The group id becomes the Service Bus SessionId.
    await dispatcher.Send(new UpdateCart { CartId = "cart-1" }, Entities.CartsSessionQueue, options: new SendOptions().WithGroupId("cart-1"));
    Console.WriteLine("[publish] sent to the queue, the topic and the session queue");
}

var signals = host.Services.GetRequiredService<Signals>();
try
{
    await Task.WhenAll(signals.Queue.Task, signals.Topic.Task, signals.Session.Task).WaitAsync(TimeSpan.FromSeconds(60));
    Console.WriteLine("[success] queue, topic subscription and session queue all received");
}
catch (TimeoutException)
{
    Console.Error.WriteLine($"[failure] timed out: queue={signals.Queue.Task.IsCompleted} topic={signals.Topic.Task.IsCompleted} session={signals.Session.Task.IsCompleted}");
    Environment.ExitCode = 1;
}

// Let the receivers settle the in-flight messages before the host closes the client.
await Task.Delay(TimeSpan.FromSeconds(1));
await host.StopAsync();
