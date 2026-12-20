using Chatter.CQRS.Context;
using Chatter.CQRS.DependencyInjection;
using Chatter.CQRS.Queries;
using Chatter.CQRS.SourceGenerated;
using Chatter.MessageBrokers.RabbitMQ;
using Chatter.MessageBrokers.RabbitMQ.Configuration;
using Chatter.MessageBrokers.Routing.Options;
using Chatter.MessageBrokers.Routing.Slips;
using Chatter.MessageBrokers.Sending;
using Chatter.MessageBrokers.SourceGenerated;
using Chatter.Samples.RabbitMq.Aot;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using RabbitMQ.Client;

// Only AOT-safe Chatter registration: no assembly scan anywhere. See samples/README.md.
var amqpUri = Environment.GetEnvironmentVariable("CHATTER_SAMPLES_AMQP_URI") ?? "amqp://guest:guest@localhost:5672/";
var signals = new Signals();
using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));

// Chatter's RabbitMQ transport allows one queue receiver per host (brenpike/Chatter#195),
// so each receiver gets its own host. All hosts share the process and the Signals instance.
async Task<IHost> StartHost(Action<RabbitMqOptionsBuilder> receiver, bool generatedReceivers = false)
{
    var builder = Host.CreateApplicationBuilder(args);
    builder.Services.AddSingleton(signals);

    var chatter = builder.Services.AddChatterCqrsWithExplicitHandlers(builder.Configuration, pipeline => pipeline.WithRoutingSlipBehavior());
    GeneratedHandlerRegistration.RegisterAll(chatter.Services);
    chatter.Services.AddCommandBehavior<PingSent, PingAuditBehavior>();
    chatter
        .AddMessageBrokersWithExplicitReceivers()
        .WithAotJsonSerialization(SampleJsonContext.Default);
    // Generated receivers must be registered before AddRabbitMq, which reads the receivers registered so far.
    if (generatedReceivers)
    {
        GeneratedReceiverRegistration.RegisterAll(chatter.Services);
    }
    chatter.AddRabbitMq(rmq => receiver(rmq.AddRabbitMqOptions(uri: amqpUri)));

    var host = builder.Build();
    await host.StartAsync(timeout.Token);
    // Let the receiver start consuming before anything is sent to it.
    await Task.Delay(TimeSpan.FromSeconds(2), timeout.Token);
    return host;
}

static async Task Dispatch(IHost host, Func<IBrokeredMessageDispatcher, Task> send)
{
    using var scope = host.Services.CreateScope();
    await send(scope.ServiceProvider.GetRequiredService<IBrokeredMessageDispatcher>());
}

var hosts = new List<IHost>();
try
{
    // 1. A command sent through a named exchange. PingSent's receiver comes from the source generator.
    var ping = await StartHost(_ => { }, generatedReceivers: true);
    hosts.Add(ping);
    await Dispatch(ping, d => d.Send(new PingSent { Payload = "hello" }, Queues.Ping,
        options: new SendOptions().WithRabbitMqRouting(Queues.Exchange, "ping")));
    await signals.Ping.Task.WaitAsync(timeout.Token);

    // 2. An event received once and handled by two handlers.
    var orders = await StartHost(rmq => rmq.AddQueueReceiver<OrderPlaced>(Queues.Orders, deadLetterQueuePath: Queues.DeadLetter));
    hosts.Add(orders);
    await Dispatch(orders, d => d.Publish(new OrderPlaced { OrderId = "order-1" }, Queues.Orders));
    await Task.WhenAll(signals.Billing.Task, signals.Warehouse.Task).WaitAsync(timeout.Token);

    // 3. A routing slip across two hosts: pack, then label.
    var pack = await StartHost(rmq => rmq.AddQueueReceiver<PackShipment>(Queues.Pack, deadLetterQueuePath: Queues.DeadLetter));
    var label = await StartHost(rmq => rmq.AddQueueReceiver<PackShipment>(Queues.Label, deadLetterQueuePath: Queues.DeadLetter));
    hosts.AddRange([pack, label]);
    var slip = RoutingSlipBuilder.NewRoutingSlip(Guid.NewGuid()).WithRoute(Queues.Pack).WithRoute(Queues.Label).Build();
    await Dispatch(pack, d => d.Send(new PackShipment { OrderId = "order-1" }, slip));
    await signals.ShipmentDone.Task.WaitAsync(timeout.Token);

    // 4. An in-process query.
    var steps = await ping.Services.GetRequiredService<IQueryDispatcher>().Query(new GetShipmentSteps());
    Console.WriteLine($"[query] GetShipmentSteps = {steps}");
    if (steps != 2)
    {
        throw new InvalidOperationException($"Expected 2 shipment steps, got {steps}.");
    }

    // 5. A command whose handler always throws must reach its dead-letter queue after maxReceiveAttempts.
    var poison = await StartHost(rmq => rmq.AddQueueReceiver<PoisonPill>(Queues.Poison, deadLetterQueuePath: Queues.PoisonDeadLetter, maxReceiveAttempts: 2));
    hosts.Add(poison);
    await Dispatch(poison, d => d.Send(new PoisonPill { Reason = "always fails" }, Queues.Poison));
    await using var connection = await new ConnectionFactory { Uri = new Uri(amqpUri) }.CreateConnectionAsync(timeout.Token);
    await using var channel = await connection.CreateChannelAsync(cancellationToken: timeout.Token);
    while (await channel.BasicGetAsync(Queues.PoisonDeadLetter, autoAck: true, timeout.Token) is null)
    {
        await Task.Delay(250, timeout.Token);
    }
    Console.WriteLine($"[deadletter] PoisonPill dead-lettered after {signals.PoisonAttempts} attempts");

    Console.WriteLine("[success] all RabbitMQ scenarios complete");
}
catch (OperationCanceledException)
{
    Console.Error.WriteLine("[failure] timed out");
    Environment.ExitCode = 1;
}
catch (Exception e)
{
    Console.Error.WriteLine($"[failure] {e.Message}");
    Environment.ExitCode = 1;
}

// Let in-flight acks finish before the connections close.
await Task.Delay(TimeSpan.FromSeconds(1));
foreach (var host in hosts)
{
    await host.StopAsync();
    host.Dispose();
}
