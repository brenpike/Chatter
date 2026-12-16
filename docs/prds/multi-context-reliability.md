# PRD: Multi-context relational reliability

**UI:** no

## Problem Statement

A modular monolith runs several modules in one host. Each module owns its own SQL database, with no foreign keys, transactions or distributed transaction across modules. Chatter cannot serve such a host today: the relational reliability pipeline (Unit of Work, Brokered Message Inbox, Brokered Message Outbox, Retention Purge) binds exactly one `DbContext` per host. Only one module can be made reliable; the rest would need a hand-written unit of work, inbox and outbox. (#556)

A downstream system needs this outcome to adopt Chatter. Seed issue #562.

## Solution

Chatter supports several modules in one host, each with its own `DbContext`, chosen per command.

- **Multi-context reliability.** A host registers reliability per module: the module's `DbContext` and the commands it handles. This fills the Relational Reliability Registry. Before each handler runs, the reliability behaviours look up the command and open the Unit of Work, Inbox and Outbox on that module's context. Each command runs against exactly one context. Each context has its own outbox drain and its own retention.
- **Reliability Exemption.** A module declares commands that need no reliability. Any handled command neither mapped nor exempted is refused at startup.
- **Ports follow the open Unit of Work.** A handler that injects a reliability port gets the one for the running command's context. Code outside any handler uses the Context-Typed Unit of Work to choose its database.
- **No Cross-Context Dispatch.** An in-process dispatch of another module's command while a Unit of Work is open is refused. Modules exchange such work as messages through the outbox (ADR-0045).
- **Delivery Entry per context.** The Delivery Entry is keyed by receive attempt and context, so each module's first command in a receive attempt is gated in its own inbox.
- **Unchanged by default.** Single-context hosts behave as today, with no schema change. Three changes reach them. First, a nested Unit of Work on a new DI scope puts back the transaction entry it overwrote and leaves its own transaction id as the current one. Second, the relational outbox stamps each row with the id of the transaction its own context holds open, so a row's batch id is the id of the transaction that commits it, and a send inside an open transaction with no transaction context now carries that transaction's id and gets the outbox behaviour's first attempt. Third, a command dispatched in process through the caller's DI scope no longer has its outbox batch processed before the caller commits (#561). One exception follows from it: when a transaction that no handled command's Unit of Work began is open on a single-context host's context when a command's Unit of Work starts, for example one begun by host code or by a host behaviour registered outside the reliability behaviours, that command's behaviour no longer publishes the outbox rows, and only the outbox drain does. A command dispatched through the caller's DI scope shares the caller's command transaction and gets the caller's first attempt, so it is outside the exception. Such a host migrates by turning the outbox drain on, and the drain must be in effect: a configuration value for `EnableOutboxPollingProcessor` is applied over `WithOutboxPollingProcessor`, so a host whose configuration sets it to false has no drain even after calling `WithOutboxPollingProcessor`.

## User Stories

1. As a host developer, I want each module's commands to run their unit of work, inbox and outbox against that module's own `DbContext`, so that writes, inbox markers and outgoing messages land in that module's database in one local transaction.
2. As a host developer, I want to register reliability per module (a context and its commands, by assembly or one by one), so that I do not list every command by hand.
3. As a host developer, I want startup to refuse a handled command that is neither mapped nor exempted, and a command mapped to two contexts, so that a setup mistake shows up before the first message.
4. As a host developer, I want to exempt commands from reliability in the registration, so that commands needing none can run.
5. As a handler author, I want an injected `IUnitOfWork`, inbox or outbox to follow the running command's context, so that existing handlers work unchanged.
6. As a developer writing an endpoint or a background job, I want a Context-Typed Unit of Work, so that I can send through a chosen module's outbox outside any handler.
7. As a host developer, I want an in-process dispatch to another module's command refused, so that each command runs against one module's database and modules exchange such work as messages through the outbox.
8. As an operator, I want each module's outbox drained and purged on its own, with the existing drain claim arbitration per context, so that each drain claims a row inside its own context's transaction before it publishes it (ADR-0035).
9. As a host developer, I want a delivery whose handlers dispatch one command into each of two modules to gate each module's command in that module's own inbox.
10. As an existing user with one `DbContext`, I want no change in behaviour or schema, so that upgrading is safe.
11. As a module owner, I want to move a module to its own host later without changing its messaging.

## Acceptance Criteria

- Two contexts, A and B, registered in one host: a command mapped to A commits its writes, inbox marker and outbox rows in A's database only, and the same holds for B.
- A command mapped to B is claimed in B's inbox and never looked up in A's.
- Rows staged in A's and B's outboxes are drained per context, with the drain claim arbitration applied per context: each drain claims a row inside its own context's transaction before it publishes it (ADR-0035).
- A command mapped to two contexts is refused at registration, naming the command type and both contexts.
- In multi-context mode, a handled command neither mapped nor exempted is refused at startup; a command both mapped and exempted is refused at registration.
- A host that uses the single-context registration and the multi-context registration together is refused at registration, and the refusal changes nothing in the service collection.
- An exempted command runs with no Unit of Work of its own; dispatched through the caller's DI scope inside an open Unit of Work, its sends are staged in that Unit of Work's outbox.
- A handler injecting `IUnitOfWork`, `IBrokeredMessageInbox`, `IBrokeredMessageOutbox` or `IRouteBrokeredMessages` reaches the running command's context; used with no Unit of Work open while more than one context is registered, each refuses and names the registered contexts.
- A Context-Typed Unit of Work opened on A outside any handler commits its writes and its outbox sends in A's database.
- In multi-context mode, a send outside any Unit of Work is refused, whatever the number of registered contexts.
- An in-process dispatch, inside A's open Unit of Work, of a command mapped to B is refused; one mapped to A and dispatched through the caller's DI scope adopts the caller's transaction as today, and one dispatched through a new DI scope opens its own transaction as today.
- A command mapped to A and dispatched through a new DI scope inside A's open Unit of Work has the sends its handler makes through the caller's handler context staged in the caller's outbox within the caller's transaction, and those sends carry the caller's batch id. Outbox dispatch in the solution design says how a batch's rows are published.
- A delivered event whose handlers dispatch one command to A and one to B gates both, each in its own context's inbox.
- Retention is configured and applied per context.
- A single-context host behaves exactly as today, and its existing tests pass unchanged; no schema change is required of it. Three changes reach it. First, a nested Unit of Work on a new DI scope puts back the transaction entry it overwrote and leaves its own transaction id as the current one. Second, the relational outbox stamps each row with the id of the transaction its own context holds open, so a row's batch id is the id of the transaction that commits it, and a send inside an open transaction with no transaction context now carries that transaction's id and gets the outbox behaviour's first attempt. Third, a command dispatched in process through the caller's DI scope no longer has its outbox batch processed before the caller commits (#561). One exception follows from it: when a transaction that no handled command's Unit of Work began is open on a single-context host's context when a command's Unit of Work starts, for example one begun by host code or by a host behaviour registered outside the reliability behaviours, that command's behaviour no longer publishes the outbox rows, and only the outbox drain does. A command dispatched through the caller's DI scope shares the caller's command transaction and gets the caller's first attempt, so it is outside the exception. Such a host migrates by turning the outbox drain on, and the drain must be in effect: a configuration value for `EnableOutboxPollingProcessor` is applied over `WithOutboxPollingProcessor`, so a host whose configuration sets it to false has no drain even after calling `WithOutboxPollingProcessor`.

## Implementation Decisions

- **Selection inside the behaviours.** The command pipeline cannot register a behaviour conditionally (ADR-0008), so each reliability behaviour selects its context per command from the Relational Reliability Registry at handle time, as the document tier does with its container registry.
- **Registry shape.** A command type maps to exactly one context, or is exempted. The host fills it per module; the command type is only the lookup key and the command carries nothing. The registry's key is designed so that a receiver can later be mapped to a context the same way, for the delivery boundary of #539, but this initiative maps commands only.
- **Registration surface.** One multi-context registration entry, grouped per context, offering selection by assembly (handled commands only) and by individual command type, plus an exemption list. It is mutually exclusive with the single-context entry points, and its refusals are staged so that a refusal changes nothing (ADR-0032).
- **Ports.** The non-generic reliability ports forward to the Unit of Work open for the running command. A new public Context-Typed Unit of Work selects a database explicitly outside handlers.
- **Outbox routing.** A send or publish inside a Unit of Work is staged in that Unit of Work's context's outbox, reached through the transaction context it opened. A staged row's batch id is the id of the transaction its own context commits it under.
- **Cross-Context Dispatch refused** (ADR-0045). Adoption of the caller's transaction stays within one context and the caller's DI scope (ADR-0006's "Clarifying amendment — per-invocation commit ownership on the unit of work"; ADR-0047).
- **Delivery Entry** (ADR-0041) is keyed by receive attempt and context.
- **Dispatch and retention per context.** One outbox drain per registered context, each claiming and stamping its rows inside its own context's transaction (ADR-0035); retention configured per context.
- **Ordering.** This initiative lands before bound receivers (#557), which builds on it.

## Testing Decisions

- Unit tests pin every registration and startup refusal, each naming what it refuses, and that a staged refusal leaves the service collection unchanged.
- Behaviour-level tests pin context selection, port forwarding, outbox routing, the exemption, the Cross-Context Dispatch refusal and the per-context Delivery Entry over in-memory or SQLite contexts.
- Integration tests over SQL Server with two databases prove per-database commit, per-database inbox records, and per-context drain claim arbitration.
- The existing single-context tests stay unchanged and green, as the regression oracle for "unchanged by default".

## Success Metrics

- The downstream modular monolith runs two or more modules, each with its own database, on Chatter's relational reliability with no hand-written unit of work, inbox or outbox.
- No existing single-context host needs a code or schema change to upgrade, with one exception: a host that has a transaction that no handled command's Unit of Work began open on its context when a command's Unit of Work starts, for example one begun by host code or by a host behaviour registered outside the reliability behaviours, turns the outbox drain on, because that command's behaviour no longer publishes the outbox rows and only the outbox drain does. A command dispatched through the caller's DI scope is outside that exception. The drain is in effect only when `EnableOutboxPollingProcessor` resolves true: a configuration value of false is applied over `WithOutboxPollingProcessor`, and that host has no drain.

## Out of Scope

- Bound receivers (#557), a separate initiative (#563): binding an event receiver to its own handlers so that two subscriptions for one event type in one host stay apart, the inbox key such a receiver records its deliveries under, and the Message Brokers README's statement about several receivers per message type.
- #539: moving the unit of work, inbox and outbox to the delivery boundary. The design keeps it possible but does not build it.
- Mapping receivers to contexts. The registry admits it later, for #539.
- Delivering an outbox row in process to another module's handler, skipping the broker.
- Multi-context support for the Cosmos tier, which already has its per-command container registry.
- Distributed or cross-database transactions.
- #264: which inbound message context values an outbound message inherits.
- Changing ADR-0012's event fan-out failure semantics.
- What happens after a failure in multi-context mode, handed to initiative multi-context-failure-outcomes (#569): which commands a retry or redelivery reruns or skips, one context committing while another fails, rollback under an adopted transaction, outbox publication after a failure or cancellation, shutdown cancellation, and the Error Queue forward after settlement.
- Migrating or rewriting existing inbox rows.

## Further Notes

- **Versioning.** Expected additive (minor) bumps for `Chatter.MessageBrokers.Reliability.EntityFramework` and `Chatter.MessageBrokers`; the solution design confirms. `Chatter.MessageBrokers`' minor release also carries the behaviour change in the third change under "Unchanged by default", under the 0.x rule that a minor release may carry a breaking change.
- **Downstream design notes.** The downstream system's own documents overstate ADR-0006's amendment as having rejected multiple contexts on cost; it rejected hoisting `TContext` to one entry point. Not a Chatter change.
