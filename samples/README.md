# Chatter samples

Runnable samples of the Chatter libraries against real infrastructure. Each `*.Aot` sample, and `Chatter.Samples.Cqrs`, publishes as a Native AOT binary and uses only AOT-safe registration. CI publishes each of them and fails on any trim or AOT warning.

## Contents

- [Registration paths](#registration-paths)
- [Run a sample](#run-a-sample)
- [Chatter.Samples.Cqrs](#chattersamplescqrs)
- [Chatter.Samples.RabbitMq](#chattersamplesrabbitmq)
- [Chatter.Samples.RabbitMq.Aot](#chattersamplesrabbitmqaot)
- [Chatter.Samples.AzureServiceBus.Aot](#chattersamplesazureservicebusaot)
- [SQL Server infrastructure](#sql-server-infrastructure)
- [Chatter.Samples.SqlServer.Aot](#chattersamplessqlserveraot)
- [Chatter.Samples.EntityFramework.Aot](#chattersamplesentityframeworkaot)

## Registration paths

Chatter has three ways to register handlers and receivers:

1. **Scan.** `AddChatterCqrs` and `AddMessageBrokers` scan assemblies with reflection. Not AOT-safe.
2. **Explicit.** `AddChatterCqrsWithExplicitHandlers` with `AddCommandHandler`, `AddEventHandler`, `AddQueryHandler` and `AddCommandBehavior`. `AddMessageBrokersWithExplicitReceivers` with a transport's `AddQueueReceiver<T>` (or `AddTopicSubscription<T>`, `AddSessionQueueReceiver<T>`, and so on). AOT-safe.
3. **Source-generated.** `GeneratedHandlerRegistration.RegisterAll(services)` registers every handler in the compilation. `GeneratedReceiverRegistration.RegisterAll(services)` registers a receiver for every message type with `[BrokeredMessage(...)]`. AOT-safe. The generator ships inside `Chatter.CQRS`.

Paths 2 and 3 mix. Under Native AOT, also:

- Call `WithAotJsonSerialization(context)` with a `JsonSerializerContext` that declares every message body type. Without it, the host fails at start.
- Call `GeneratedReceiverRegistration.RegisterAll` before the transport call (`AddRabbitMq`, `AddAzureServiceBus`). The transport reads the receivers registered before it.
- A message type uses one receiver route. The explicit `AddQueueReceiver<T>` rejects a type that has `[BrokeredMessage]`.
- `AddOpenGenericCommandBehavior(typeof(MyBehavior<>))` registers one behavior for every command. Under Native AOT the commands must be reference types.

## Run a sample

`./run.sh <demo>` starts the infrastructure the demo needs, then publishes and runs it. `./run.sh` with no argument lists the demos. `./run.sh down` stops the infrastructure.

The infrastructure in `docker-compose.yml` is for local development only. It uses the RabbitMQ `guest` user, fixed SQL Server and emulator passwords, and `TrustServerCertificate=true`.

## Chatter.Samples.Cqrs

`Chatter.CQRS` without a broker. A command, an event and a query, with handlers from the source generator and a behavior for every command from `AddOpenGenericCommandBehavior`. Needs no infrastructure. CI runs it as a native binary.

```bash
./run.sh cqrs
```

## Chatter.Samples.RabbitMq

The same RabbitMQ round trip in two modes, to compare the paths:

- `explicit` (default): explicit registration. AOT-safe.
- `scan`: reflection scan. Run it under the JIT only.

The project compiles both modes into one binary, so a Native AOT publish reports warnings for the `scan` code. `Chatter.Samples.RabbitMq.Aot` compiles only AOT-safe code.

```bash
./run.sh rabbitmq-explicit
./run.sh rabbitmq-scan
```

## Chatter.Samples.RabbitMq.Aot

Native AOT against RabbitMQ. It runs these scenarios in order:

1. **Command through an exchange.** `PingSent` has `[BrokeredMessage]`, so its receiver comes from the source generator. The sender sets `new SendOptions().WithRabbitMqRouting(exchange, routingKey)`. `AddCommandBehavior<PingSent, PingAuditBehavior>` wraps its handler.
2. **Event with two handlers.** `Publish` sends `OrderPlaced`. One receiver gets it, and both event handlers run.
3. **Routing slip.** `WithRoutingSlipBehavior()` in the command pipeline. `PackShipment` goes to the pack queue, then to the label queue.
4. **Query.** `IQueryDispatcher.Query` in process.
5. **Dead letter.** The `PoisonPill` handler always throws. After `maxReceiveAttempts: 2` the receiver sends it to its dead-letter queue, and the sample reads it from there.

The RabbitMQ transport supports one queue receiver per host ([#195](https://github.com/brenpike/Chatter/issues/195)). The sample runs one host per receiver, in one process.

RabbitMQ provisions no topology. `rabbitmq-definitions.json` declares the queues, the `chatter-samples-aot` exchange and its binding.

```bash
./run.sh rabbitmq-aot
```

A successful run prints `[success] all RabbitMQ scenarios complete` and exits `0`.

## Chatter.Samples.AzureServiceBus.Aot

Native AOT against the Azure Service Bus emulator. It covers three receiver kinds:

1. **Queue, source-generated.** `PlaceOrder` has `[BrokeredMessage(...)]`.
2. **Topic subscription, explicit.** `AddTopicSubscription<OrderShipped>("chatter-samples-shipments", "audit")`.
3. **Session queue, explicit.** `AddSessionQueueReceiver<UpdateCart>("chatter-samples-carts")`. The sender sets the session with `new SendOptions().WithGroupId("cart-1")`.

`asb-emulator-config.json` declares the entities. The emulator and its SQL Server start only when `ACCEPT_EULA=Y` is set, which accepts their license terms. `run.sh` sets it. The emulator's AMQP port is host port 5673, so it can run next to RabbitMQ. Override the connection string with `CHATTER_SAMPLES_ASB_CONNECTION_STRING`.

```bash
./run.sh asb-aot
```

A successful run prints `[success] queue, topic subscription and session queue all received` and exits `0`.

## SQL Server infrastructure

The SQL Server samples share one container, in the `sqlserver` compose profile. `sqlserver-init.sql` creates the `ChatterSamples` database, enables Service Broker, and creates the message type, contract, queues, services and tables. Chatter.MessageBrokers.SqlServiceBroker provisions nothing itself. The script is safe to run again. Set `CHATTER_SAMPLES_SQL` to use another server.

The `//Chatter` contract lists `[DEFAULT]` as well as `[//Chatter/BrokeredMessage]`. The change feed uses an existing `//Chatter` contract, and its trigger sends `DEFAULT` messages.

When a host stops during a Service Broker receive, the receiver logs the cancelled receive as an error. The samples print `[success]` before they stop.

## Chatter.Samples.SqlServer.Aot

SQL Server Service Broker and the SQL change feed in one Native AOT binary:

1. **Service Broker.** `PlaceOrder` goes through `IBrokeredMessageDispatcher` to `Samples_Orders_Service`. `SendOptions` sets the initiator service, the `//Chatter` contract and the Chatter message type. `AddQueueReceiver<PlaceOrder>` receives it from `Samples_Orders_Queue`.
2. **Change feed.** `AddSqlChangeFeed<OrderRow>` watches `dbo.Orders`. `UseChangeFeedSqlMigrationsAsync<OrderRow>()` creates its queue, service, trigger and stored procedures at startup. The sample inserts a row and receives `RowInsertedEvent<OrderRow>`.

The `JsonSerializerContext` declares `PlaceOrder` and `ProcessChangeFeedCommand<OrderRow>`, the change feed's message body. A host has one Service Broker transport, so `AddSqlServiceBrokerOptions` uses the change feed's conversation lifetime (`int.MaxValue`). The transport refuses other values as divergent options.

```bash
./run.sh sqlserver-aot
```

A successful run prints `[success] Service Broker round trip and change feed event complete` and exits `0`.

## Chatter.Samples.EntityFramework.Aot

The Chatter.MessageBrokers.Reliability.EntityFramework Outbox, Inbox, Unit of Work and retention purge under Native AOT.

- The sample sends `CreateShipment` twice with the same message id. `WithOutboxProcessingBehavior<SamplesDbContext>()` stores both in the outbox, and the outbox polling processor sends them over Service Broker.
- `WithInboxBehavior<SamplesDbContext>()` handles the first delivery and skips the duplicate.
- The handler adds a `Shipment` and sends `NotifyCustomer` through the outbox. It does not call `SaveChangesAsync`: the Unit of Work saves and commits both.
- `WithReliabilityRetention<SamplesDbContext>()` then purges the processed outbox rows.

Under Native AOT, EF Core needs a compiled model and precompiled queries:

- The csproj sets `EFOptimizeContext`, which generates both on publish.
- The csproj adds `Microsoft.EntityFrameworkCore.GeneratedInterceptors` to `InterceptorsNamespaces`.
- EF Core marks the `DbContext` constructor `RequiresUnreferencedCode` and `RequiresDynamicCode`, so `SamplesDbContext` suppresses both on its constructor.

EF Core's Native AOT support is experimental.

```bash
./run.sh ef-aot
```

A successful run prints `[success] Outbox, Inbox, Unit of Work and purge complete: shipment=...` and exits `0`.

> **Important:** EF Core precompiles only the queries in the application it publishes, not the queries inside Chatter.MessageBrokers.Reliability.EntityFramework. Under Native AOT the package runs its Inbox, Outbox and purge queries as SQL built from your model. That SQL uses `TOP` on SQL Server and `LIMIT` on other relational providers, so a provider that supports neither, such as Oracle, does not work under Native AOT.
