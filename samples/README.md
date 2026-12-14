# Chatter samples

Real, runnable demonstrations of the Chatter libraries — not unit tests, not synthetic AOT smoke fixtures. Each sample is built and run against real infrastructure before being considered working.

## Registration paths, in general

Chatter now has three ways to wire up handlers/behaviors, demonstrated across these samples:

1. **Scan** (`AddChatterCqrs`/`AddMessageBrokers`) — reflection-based assembly scanning, the original default. Not AOT-safe.
2. **Manual explicit** (`AddChatterCqrsWithExplicitHandlers` + `AddCommandHandler<T,H>()`/`AddEventHandler`/`AddQueryHandler`/`AddCommandBehavior`, `AddMessageBrokersWithExplicitReceivers` + `AddQueueReceiver<T>`) — AOT-safe, zero reflection, but one call to write per handler/receiver.
3. **Source-generated** (`Chatter.CQRS.SourceGenerated.GeneratedHandlerRegistration.RegisterAll(services)` / `Chatter.MessageBrokers.SourceGenerated.GeneratedReceiverRegistration.RegisterAll(services)`) — same AOT safety as manual explicit, but the calls are generated for you at build time. Referencing `Chatter.CQRS` at all is enough — the generator ships embedded as an analyzer inside `Chatter.CQRS.nupkg`, no extra `PackageReference`. Handler discovery needs no marker attribute; receiver discovery needs `[BrokeredMessage(...)]` on the message type itself (the exact attribute the reflection-based scan already keys off) — see `Chatter.Samples.RabbitMq.Aot`'s `PingSent`. Only the `InfrastructureType` isn't attribute-driven, since `BrokeredMessageAttribute`'s constructor arguments must be compile-time constants and infrastructure marker constants (e.g. `RabbitMqMessageContext.InfrastructureType`) are `static readonly`, not `const` — leave it unset and it falls back to whichever single infrastructure is registered, which is what `Chatter.Samples.RabbitMq.Aot` does.

A behavior for every command needs no generator: `AddOpenGenericCommandBehavior(typeof(MyBehavior<>))` registers the open generic once, and DI closes it per command (see `Chatter.Samples.Cqrs`'s `LoggingCommandBehavior<TCommand>`).

## Chatter.Samples.Cqrs

`Chatter.CQRS` used standalone, no broker: a command, a query, an event, and a pipeline behavior — wired up via the **source-generated** registration path (path 3 above). `GeneratedHandlerRegistration.RegisterAll` registers the command/query/event handlers; `AddOpenGenericCommandBehavior(typeof(LoggingCommandBehavior<>))` wraps every command. Verified: a real run shows the behavior wrapping the command, the handler running, the event firing, and the query reading back the result.

```bash
dotnet run --project samples/Chatter.Samples.Cqrs
```

## Chatter.Samples.RabbitMq

A real publish → RabbitMQ → receive round trip, demonstrating both of Chatter's registration paths side by side:

- `scan` — the default, reflection-based assembly-scanning registration (`AddChatterCqrs`). JIT only; scanning is not AOT-safe.
- `explicit` (default) — the AOT-safe, reflection-free explicit registration API (`AddChatterCqrsWithExplicitHandlers` + `AddCommandHandler`), combined with the AOT-safe JSON path (`WithAotJsonSerialization`) needed for message-body (de)serialization under Native AOT. This is the mode published and run as a real Native AOT binary.

### Run the infrastructure

```bash
cd samples
docker compose up -d
```

RabbitMQ provisions no topology itself — `rabbitmq-definitions.json` declares the work queue, dead-letter queue, and the `guest` user/permissions (the management plugin's `load_definitions` mechanism bypasses the image's normal env-var-driven default-user bootstrap, so the user must be declared here too), imported via `rabbitmq.conf` mounted into `conf.d/` — not as a standalone `/etc/rabbitmq/rabbitmq.conf`, which would replace rather than extend the image's own generated config.

### Run it — JIT, either mode

```bash
dotnet run --project samples/Chatter.Samples.RabbitMq -- scan
dotnet run --project samples/Chatter.Samples.RabbitMq -- explicit
```

### Run it — Native AOT

```bash
dotnet publish samples/Chatter.Samples.RabbitMq -c Release -r linux-x64
samples/Chatter.Samples.RabbitMq/bin/Release/net10.0/linux-x64/publish/Chatter.Samples.RabbitMq explicit
```

A successful run prints `[success] round trip complete, payload=...` and exits `0`.

Because this project compiles *both* modes into the same binary (picked at runtime via a CLI argument), a `dotnet publish -r linux-x64` on it is **not** warning-free — the trim/AOT analyzer correctly flags the `scan` branch's genuinely unsafe calls even though only `explicit` is ever meant to run under AOT. That's expected and useful: it's a real side-by-side comparison of what the analyzer actually reports for each path. See `Chatter.Samples.RabbitMq.Aot` below for what a publish that only ever compiles the AOT-safe path looks like.

## Chatter.Samples.RabbitMq.Aot

The same publish → RabbitMQ → receive round trip as above, but this project contains **zero** reflection-based Chatter API calls at all — no `AddChatterCqrs`, no runtime mode switch, `PublishAot=true` set directly in the csproj. What changes versus the default reflection-based path, concretely:

1. **`AddChatterCqrsWithExplicitHandlers` + `GeneratedHandlerRegistration.RegisterAll(services)`** instead of `AddChatterCqrs` — no assembly scan, and no hand-written `AddCommandHandler<T,H>()` either; the source generator finds `PingSentHandler` and emits the registration call at build time.
2. **`AddMessageBrokersWithExplicitReceivers` instead of `AddMessageBrokers`** — the latter unconditionally scans for `[BrokeredMessage]`-decorated types as part of its own default behavior, even when every receiver is otherwise registered explicitly; the former carries neither `RequiresUnreferencedCode` nor `RequiresDynamicCode` at all.
3. **`GeneratedReceiverRegistration.RegisterAll(services)` instead of a hand-written `AddQueueReceiver<TMessage>()` call** — `PingSent` carries `[BrokeredMessage(sendingPath: PingQueue.Name, receivingPath: PingQueue.Name, deadletterQueueName: PingQueue.DeadLetterName)]` instead, the exact attribute the reflection-based scan already keys off, and the generator discovers it at build time. `InfrastructureType` is deliberately left off the attribute — `BrokeredMessageAttribute`'s constructor arguments must be compile-time constants, and `RabbitMqMessageContext.InfrastructureType` is `static readonly`, not `const`, so it can't be referenced there. Left unset, `ReceiverOptions.InfrastructureType` falls back to whichever single infrastructure is registered — verified directly (both JIT and this Native AOT publish log `Setting default IMessagingInfrastructure to 'Chatter.Infrastructure.RabbitMQ'` and complete a real round trip).
4. **`WithAotJsonSerialization(consumerContext)` with a `[JsonSerializable]`-decorated `JsonSerializerContext`** for every message DTO. This isn't optional polish — without it, the receiver throws at runtime the first time it tries to deserialize a real message under a full AOT publish (hit directly while building `Chatter.Samples.RabbitMq`'s `explicit` mode, before this project existed).

```bash
dotnet publish samples/Chatter.Samples.RabbitMq.Aot -c Release -r linux-x64
samples/Chatter.Samples.RabbitMq.Aot/bin/Release/net10.0/linux-x64/publish/Chatter.Samples.RabbitMq.Aot
```

The Native AOT publish of this sample produces no trim or AOT warnings: Chatter's serializer selects its source-generated option set whenever reflection-based serialization is off, as it is under Native AOT, so no reflection path is reachable.

## Runner script

`./run.sh <cqrs|rabbitmq-scan|rabbitmq-explicit|rabbitmq-aot|down>` brings up the shared RabbitMQ infra automatically for the broker demos and runs the requested one.
