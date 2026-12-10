# PRD: Bound receivers

**UI:** no

## Problem Statement

A modular monolith runs several modules in one host, each with its own subscriptions. Chatter cannot keep two modules' subscriptions to one event type apart today:

- Event dispatch is keyed by message type alone. Two modules consuming one event type cannot keep their subscriptions apart: every handler runs for every delivery, so the modules share delivery counts, retries, dead-lettering and failures, or each handler runs twice. (#557)
- The relational inbox keys on the message id alone, so two subscriptions sharing an inbox store would read each other's delivery of the same message as a duplicate and silently skip the second module's command.
- The Message Brokers README says one receiver runs per message type, while the code allows several.

A downstream system needs these outcomes to adopt Chatter. Seed issue #563.

## Solution

Chatter lets an event receiver be bound to its own handlers, in a host with one `DbContext` or several.

- **Bound Receivers.** An event receiver can name the handlers it dispatches to. A delivery it takes runs only those handlers, and its inbox entries use the Receiver-Scoped Inbox Key (ADR-0044).
- **In-process publish unchanged.** An in-process publish of a bound event type still reaches every handler (ADR-0049).
- **Single-context hosts too.** Binding does not need multi-context reliability: a single-context host binds receivers with no other change.
- **Unchanged by default.** Unbound receivers behave as today, with no schema change.
- **README accuracy.** The README states what the code does about several receivers per message type.

## User Stories

1. As a host developer with two modules consuming one event type, I want each subscription bound to its own handlers, so that delivery counts, retries, dead-lettering and failures stay separate per module.
2. As a host developer, I want two bound subscriptions sharing one inbox store never to treat each other's delivery as a duplicate.
3. As a host developer, I want binding mistakes refused at startup: a handler bound twice, a handler left with no receiver, or a binding on a command receiver.
4. As a host developer with one `DbContext`, I want to bind receivers, so that I can keep two subscriptions apart without registering several contexts.
5. As an existing user with unbound receivers, I want no change in behaviour or schema, so that upgrading is safe.
6. As a README reader, I want the README to describe what the code does about several receivers per message type.
7. As a module owner, I want to move a module to its own host later without changing its messaging.

## Acceptance Criteria

- Two subscriptions for one event type in one host, each bound to one handler: a delivery on each subscription runs only its own handler, once.
- A handler that throws on one bound subscription neither skips nor re-runs the handler bound to the other; delivery counts and dead-lettering are per subscription.
- Two bound subscriptions on one topic, one shared inbox store, one event with one message id: each bound handler's command runs once, and neither is skipped as the other's duplicate. The same holds for the in-memory inbox.
- A receiving path too long for the Receiver-Scoped Inbox Key to fit the inbox key is refused at startup.
- A host that configures a Bound Receiver alongside a Cosmos inbox, standalone or document-tier, is refused at startup, naming both.
- A handler bound to two receivers, a handler unbound while every receiver of its type is bound, and a binding on a command receiver are each refused.
- An in-process publish of a bound event type still reaches every handler.
- The criteria above hold in a single-context host.
- An unbound receiver behaves exactly as today, and its existing tests pass unchanged; no schema change is required of it.
- The Message Brokers README describes several receivers per message type as the code behaves.

## Implementation Decisions

- **Binding is event-only and broker-neutral** (ADR-0049). It lives in the core receiver options, so every broker inherits it; only Azure Service Bus gains binding methods. A bound receiver filters the event dispatcher's resolved handlers to its bound set. Keyed service registration was rejected because a keyed handler is no longer resolved by the normal handler lookup, which would stop an in-process publish from reaching it.
- **Inbox key** (ADR-0044). A Bound Receiver's deliveries are recorded under the Receiver-Scoped Inbox Key, `<receiving path>|<MessageId>`, in the existing key; unbound receivers keep the bare message id. No schema change.
- **Fan-out semantics.** ADR-0012 is amended to confine its separate-endpoint-or-host caller obligation to unbound receivers; its fan-out failure semantics are unchanged inside a bound set.
- **Ordering.** This initiative lands after multi-context reliability (#562), and builds on it in a multi-context host. The README correction is independent of both.

## Testing Decisions

- Unit tests pin every binding startup refusal, each naming what it refuses.
- Dispatcher-level tests pin bound and unbound dispatch, the in-process publish reaching every handler, and the Receiver-Scoped Inbox Key on the in-memory and relational inboxes.
- An Azure Service Bus emulator test covers two subscriptions on one topic with one event type, bound to different handlers.
- The existing unbound-receiver tests stay unchanged and green, as the regression oracle for "unchanged by default".

## Success Metrics

- Two modules consume one event type through separate subscriptions with independent delivery counts and dead-letter queues.
- No existing host with unbound receivers needs a code or schema change to upgrade.
- No duplicate dispatch and no lost reaction is observed in the two-subscription integration tests.

## Out of Scope

- Multi-context relational reliability (#556), a separate initiative (#562) that lands first: running each module's unit of work, inbox and outbox against that module's own `DbContext` in one host.
- Binding methods for RabbitMQ and SQL Service Broker; they get binding through the core receiver options only.
- Scoping the Cosmos tier's inbox marker by receiver; its markers are per container. A host that configures a Bound Receiver alongside a Cosmos inbox is refused at startup instead.
- Changing ADR-0012's event fan-out failure semantics.
- Migrating or rewriting existing inbox rows.

## Further Notes

- **ADR-0044 and the Cosmos tier.** The Cosmos tier does not derive the Receiver-Scoped Inbox Key in this initiative. Two bound receivers of one event can reach one Cosmos container, or the standalone Cosmos inbox, and would collide on the marker id, so a host that configures a Bound Receiver alongside a Cosmos inbox, standalone or document-tier, is refused at startup, naming both (ADR-0044).
- **Length rule.** The exact length limit for the Receiver-Scoped Inbox Key, and the receiving-path length it implies, are for the solution design.
- **Renaming a bound receiver's path** starts a new key space (ADR-0044); the README needs to say so in the detailed section on binding.
- **Multi-context hosts.** In a host that registers several contexts, which depends on the multi-context-reliability initiative (#562), each context's inbox gates its own first command of a receive attempt (ADR-0048, proposed in the multi-context-reliability initiative). A Bound Receiver's deliveries then use the Receiver-Scoped Inbox Key in each such inbox, and the length rule applies to each registered context's inbox key.
- **Versioning.** Expected additive (minor) bumps for `Chatter.MessageBrokers`, `Chatter.MessageBrokers.AzureServiceBus`, `Chatter.CQRS` and `Chatter.MessageBrokers.Reliability.EntityFramework`, and a bump for `Chatter.MessageBrokers.Reliability.Cosmos`, which gains the Bound Receiver refusal; the solution design confirms.
