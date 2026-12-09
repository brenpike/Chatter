---
status: proposed
date: 2026-12-09
---

# A bound receiver filters the handlers the event dispatcher resolves for its delivery

`EventDispatcher` resolves every `IMessageHandler<TMessage>` registered for an Event and runs each one (ADR-0012). Two modules that consume one Event type through two subscriptions therefore cannot keep apart. Each delivery runs every handler, so the modules share delivery counts, retries, dead-lettering and failures. A Bound Receiver names the handlers it dispatches to, and a delivery it takes runs only those handlers. Binding is event-only and lives in the core `ReceiverOptions`, so every broker inherits it. Only Azure Service Bus gains convenience overloads. Initiative `modular-monolith-reliability`, issue #557.

The receiver installs a handler filter on the delivery's context at the start of each receive attempt, next to the Delivery Entry (ADR-0041). `EventDispatcher` applies the filter to the handlers it resolved for the first Event dispatch of the receiver's Event type in that attempt, and that dispatch spends it. An in-process publish of the Event, including one from inside a bound handler, finds no filter and reaches every handler. A filter that matches none of the resolved handlers fails the delivery through Recovery. It never acknowledges a delivery that ran nothing.

Startup refuses four binding mistakes, each naming the receiver and the handler: a handler bound to two receivers, a handler left unbound while every receiver of its Event type is bound, a binding on a Command receiver, and a bound handler type that is not a registered handler of the receiver's Event.

## Considered options

- **Filter the resolved handlers for the delivered Event only (chosen).** No handler registration changes, so an in-process publish still reaches every handler, and every broker gets binding through the core receiver options.
- **Keyed handler registrations per receiver.** Rejected: a keyed handler is no longer resolved by the normal handler lookup, so an in-process publish would stop reaching it.
- **A distinct Event type per module.** Rejected: it pushes the subscription split into the wire contract, and every publisher would have to know every subscriber.
- **Binding in each broker package.** Rejected: duplicated per broker, and RabbitMQ and SQL Service Broker would get none.
- **Binding Command receivers too.** Rejected: a Command has one handler, so there is nothing to choose between.

## Consequences

- Delivery counts, retries and dead-lettering are per subscription, because each subscription runs only its own handlers.
- Inside a bound set, ADR-0012's fan-out failure semantics are unchanged.
- A Bound Receiver's inbox entries use the Receiver-Scoped Inbox Key (ADR-0044), and a host that also configures a Cosmos inbox is refused (ADR-0044).
- `Chatter.CQRS` gains a public handler filter type that the dispatcher reads, `Chatter.MessageBrokers` a public binding member on `ReceiverOptions`, and `Chatter.MessageBrokers.AzureServiceBus` binding overloads. All are additive.
- The filter, the binding surface and the startup refusals are described in `docs/initiatives/modular-monolith-reliability/solution-design.md` (D4, D9).
