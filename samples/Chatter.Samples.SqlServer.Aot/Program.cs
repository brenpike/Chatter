using Chatter.CQRS.SourceGenerated;
using Chatter.MessageBrokers.Routing.Options;
using Chatter.MessageBrokers.Sending;
using Chatter.MessageBrokers.SqlServiceBroker;
using Chatter.Samples.SqlServer.Aot;
using Chatter.SqlChangeFeed.DependencyInjection;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

// Two SQL Server flows in one Native AOT binary:
//   1. Service Broker: send PlaceOrder through IBrokeredMessageDispatcher, receive it with AddQueueReceiver.
//   2. Change feed: insert a row into dbo.Orders, receive RowInsertedEvent<OrderRow>.
// The default connection string is for the local docker-compose SQL Server only (sa, TrustServerCertificate).
var connectionString = Environment.GetEnvironmentVariable("CHATTER_SAMPLES_SQL")
    ?? "Server=localhost,1433;Database=ChatterSamples;User Id=sa;Password=Chatter_Samples1;TrustServerCertificate=true";

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddSingleton<Signals>();

var chatterBuilder = builder.Services.AddChatterCqrsWithExplicitHandlers(builder.Configuration);
GeneratedHandlerRegistration.RegisterAll(chatterBuilder.Services);
chatterBuilder
    .AddMessageBrokersWithExplicitReceivers()
    .WithAotJsonSerialization(SamplesJsonContext.Default)
    // One Service Broker transport per host: these options must match the change feed's, so the
    // conversation lifetime is set to the change feed's default.
    .AddSqlServiceBroker(ssb => ssb
        .AddSqlServiceBrokerOptions(connectionString, conversationLifetimeInSeconds: int.MaxValue)
        .AddQueueReceiver<PlaceOrder>(Broker.Queue, deadLetterServicePath: Broker.DeadLetterService))
    .AddSqlChangeFeed<OrderRow>(connectionString, databaseName: null, tableName: "Orders");

using var host = builder.Build();

// Creates the change feed's queue, service, trigger and stored procedures. Safe to run on every start.
await host.Services.UseChangeFeedSqlMigrationsAsync<OrderRow>();
await host.StartAsync();

Console.WriteLine("[startup] SQL Server Native AOT sample");
var signals = host.Services.GetRequiredService<Signals>();
var customerId = signals.CustomerId;

using (var scope = host.Services.CreateScope())
{
    var options = new SendOptions();
    options.WithMessageContext(SSBMessageContext.ServiceName, Broker.InitiatorService);
    options.WithMessageContext(SSBMessageContext.ServiceContractName, ServicesMessageTypes.ChatterServiceContract);
    options.WithMessageContext(SSBMessageContext.MessageTypeName, ServicesMessageTypes.ChatterBrokeredMessageType);

    var dispatcher = scope.ServiceProvider.GetRequiredService<IBrokeredMessageDispatcher>();
    Console.WriteLine($"[send] PlaceOrder: customer={customerId}");
    await dispatcher.Send(new PlaceOrder { CustomerId = customerId }, Broker.Service, options: options);
}

await using (var connection = new SqlConnection(connectionString))
{
    await connection.OpenAsync();
    await using var insert = new SqlCommand("INSERT INTO dbo.Orders (CustomerId, Total) VALUES (@customerId, 42.50)", connection);
    insert.Parameters.AddWithValue("@customerId", customerId);
    Console.WriteLine($"[insert] dbo.Orders: customer={customerId}");
    await insert.ExecuteNonQueryAsync();
}

using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
await using var registration = timeout.Token.Register(() =>
{
    signals.OrderReceived.TrySetCanceled();
    signals.RowInserted.TrySetCanceled();
});

try
{
    await Task.WhenAll(signals.OrderReceived.Task, signals.RowInserted.Task);
    Console.WriteLine("[success] Service Broker round trip and change feed event complete");
}
catch (TaskCanceledException)
{
    Console.Error.WriteLine($"[failure] timed out: service broker={signals.OrderReceived.Task.Status} change feed={signals.RowInserted.Task.Status}");
    Environment.ExitCode = 1;
}

// Let the receivers commit their receives before the host stops, so nothing is redelivered on the next run.
await Task.Delay(TimeSpan.FromSeconds(1));
await host.StopAsync();
