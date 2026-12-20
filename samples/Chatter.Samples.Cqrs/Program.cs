using Chatter.CQRS;
using Chatter.CQRS.DependencyInjection;
using Chatter.CQRS.Queries;
using Chatter.CQRS.SourceGenerated;
using Chatter.Samples.Cqrs;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

// Demonstrates Chatter.CQRS's source-generated registration: referencing Chatter.CQRS at all
// pulls in its embedded analyzer, which discovers every IMessageHandler<>/IQueryHandler<,>
// implementation in this compilation at build time (no marker attribute needed) and emits explicit,
// reflection-free registration calls for each into GeneratedHandlerRegistration.RegisterAll.
// LoggingCommandBehavior<T> is added once as an open generic with AddOpenGenericCommandBehavior.
// Same AOT safety as writing AddCommandHandler<T,H>() by hand (see Chatter.Samples.RabbitMq.Aot),
// with zero per-type registration code to maintain.
var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddSingleton<OrderLedger>();

var chatterBuilder = builder.Services.AddChatterCqrsWithExplicitHandlers(builder.Configuration);
GeneratedHandlerRegistration.RegisterAll(chatterBuilder.Services);
chatterBuilder.Services.AddOpenGenericCommandBehavior(typeof(LoggingCommandBehavior<>));

using var host = builder.Build();
await host.StartAsync();

var dispatcher = host.Services.GetRequiredService<IMessageDispatcher>();
var queries = host.Services.GetRequiredService<IQueryDispatcher>();

await dispatcher.Dispatch(new CreateOrder { CustomerId = "customer-1", Total = 42.50m });

var total = await queries.Query(new GetOrderTotal { CustomerId = "customer-1" });
Console.WriteLine($"[query] GetOrderTotal(customer-1) = {total:0.00}");
Console.WriteLine(total == 42.50m ? "[success] command, event and query complete" : "[failure] unexpected total");
Environment.ExitCode = total == 42.50m ? 0 : 1;

await host.StopAsync();
