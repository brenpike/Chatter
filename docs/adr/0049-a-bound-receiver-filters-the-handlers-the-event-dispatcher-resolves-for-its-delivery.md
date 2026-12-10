---
status: proposed
date: 2026-12-09
---

# A bound receiver filters the handlers the event dispatcher resolves for its delivery

`EventDispatcher` resolves every `IMessageHandler<TMessage>` registered for an Event and runs each one (ADR-0012). Two modules that consume one Event type through two subscriptions therefore cannot keep apart. Each delivery runs every handler, so the modules share delivery counts, retries, dead-lettering and failures. A Bound Receiver names the handlers it dispatches to, and a delivery it takes runs only those handlers. Binding is event-only and lives in the core `ReceiverOptions`, so every broker inherits it. Only Azure Service Bus gains binding methods. Initiative `bound-receivers`, issue #557.

The receiver installs a handler filter on the delivery's context at the start of each receive attempt, next to the Delivery Entry (ADR-0041). `EventDispatcher` applies the filter to the handlers it resolved for the first Event dispatch of the receiver's Event type in that attempt, and that dispatch spends it before it runs any handler. An in-process publish of the Event, including one from inside a bound handler, finds no unspent filter and reaches every handler. A filter that matches none of the resolved handlers fails the delivery through Recovery. It never acknowledges a delivery that ran nothing.

Startup refuses six binding mistakes. Each refusal names what it refuses:

- **A handler bound to two receivers**, naming the handler and both receivers. Each delivery of the Event would run it twice.
- **A handler left unbound while every receiver of its Event type is bound**, naming the handler and the Event type. No delivery would ever run it.
- **A binding on a Command receiver**, naming the receiver and its Command type. A Command has one handler, so there is nothing to choose between.
- **A bound type that is not a registered handler of the receiver's Event**, naming the receiver, the type and the Event type. The filter would match a handler the dispatcher never resolves.
- **An Event type that has both bound and unbound receivers**, naming the Event type and each of its receivers. An unbound receiver runs every handler of the type, so each bound handler would also run on the unbound receiver's deliveries.
- **Two receivers with the same started receiving path when either is bound**, naming the path and both receivers. They would take deliveries from one source and share one Receiver-Scoped Inbox Key space (ADR-0044). Paths compare case-insensitively (`StringComparison.OrdinalIgnoreCase`), because Azure Service Bus entity names are case-insensitive, so two receivers whose paths differ only in case are refused when either is bound.

## Considered options

- **Filter the resolved handlers for the delivered Event only (chosen).** No handler registration changes, so an in-process publish still reaches every handler, and every broker gets binding through the core receiver options.
- **Keyed handler registrations per receiver.** Rejected: a keyed handler is no longer resolved by the normal handler lookup, so an in-process publish would stop reaching it.
- **A distinct Event type per module.** Rejected: it pushes the subscription split into the wire contract, and every publisher would have to know every subscriber.
- **Binding in each broker package.** Rejected: duplicated per broker, and RabbitMQ and SQL Service Broker would get none.
- **Binding Command receivers too.** Rejected: a Command has one handler, so there is nothing to choose between.

## Consequences

- Delivery counts, retries and dead-lettering are per subscription, because each subscription runs only its own handlers.
- ADR-0012 gains an amendment (*Amendment: Bound Receivers*). A subscriber whose subscription's receiver is bound to it runs apart from its siblings in the same host, so ADR-0012's separate-endpoint-or-host caller obligation and its revisit trigger apply to unbound receivers only. An in-process publish still reaches every handler, and inside a bound set ADR-0012's fan-out failure semantics are unchanged.
- A Bound Receiver's inbox entries use the Receiver-Scoped Inbox Key (ADR-0044), and a host that also configures a Cosmos inbox is refused (ADR-0044).
- Binding does not depend on how many `DbContext`s a host registers: a single-context host binds receivers with no other change. A multi-context host depends on the multi-context-reliability initiative (#562); there the filter is unchanged, and the commands the bound handlers dispatch are gated per context (ADR-0048, proposed in the multi-context-reliability initiative).
- `Chatter.CQRS` gains a public handler filter type that the dispatcher reads, `Chatter.MessageBrokers` a public binding member on `ReceiverOptions`, which only its binding methods set, and `Chatter.MessageBrokers.AzureServiceBus` binding methods. All are additive.
- The filter, the binding surface and the startup refusals are described in the initiative's solution design, `docs/initiatives/bound-receivers/solution-design.md`.
